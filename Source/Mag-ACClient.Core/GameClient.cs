using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

using Microsoft.Extensions.Logging;

using ACE.DatLoader.FileTypes;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Client;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameActions;
using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.GameMessages;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Core.Movement;
using Mag_ACClient.Core.Networking;
using Mag_ACClient.Core.Routes;

using CharacterOption = ACE.Entity.Enum.CharacterOption;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// A client in the game: a session with a server, and what the client knows of the world from it.
    /// It is the part the three clients share.<para />
    /// The session does what the protocol asks: logging in, entering the world, and what a client must send and when.
    /// This follows the session's messages and keeps the state of the world from them, on the thread that receives them.
    /// </summary>
    public sealed class GameClient : IAsyncDisposable
    {
        private readonly TimeProvider timeProvider;
        private readonly long startTimestamp;
        private readonly ArrivedMessageHandler handler;
        private readonly Channel<InboundMessage> messages = Channel.CreateUnbounded<InboundMessage>(new UnboundedChannelOptions { SingleWriter = true });
        private readonly Task ending;

        // The appraisals asked for and not yet answered, by the object examined.
        private readonly Lock appraisalGate = new Lock();
        private readonly Dictionary<uint, TaskCompletionSource<GameEventIdentifyObjectResponse>> appraisals = new Dictionary<uint, TaskCompletionSource<GameEventIdentifyObjectResponse>>();

        private volatile StayInWorld stay;

        // The first byte of a palette's ID.
        private const uint PaletteFiles = 0x04;

        /// <param name="timeProvider">
        /// The clock, which tests replace.
        /// By default, the system's.
        /// </param>
        /// <param name="logger">
        /// Where the session and its connection log.
        /// By default, a logger named after the account, from ACE's <c>LogManager</c>.
        /// </param>
        /// <param name="handler">
        /// Given each message in place of <see cref="Messages"/>, after the client's state has taken it in.
        /// That saves a copy of each message, and the hop to the thread that reads them.
        /// <see cref="ArrivedMessageHandler"/> says what it mustn't do.
        /// </param>
        public GameClient(GameClientOptions options, TimeProvider timeProvider = null, ILogger logger = null, ArrivedMessageHandler handler = null)
        {
            ArgumentNullException.ThrowIfNull(options);

            this.timeProvider = timeProvider ?? TimeProvider.System;
            startTimestamp = this.timeProvider.GetTimestamp();
            this.handler = handler;

            Objects = new ObjectTable(options.ObjectTracking);
            Character = new CharacterState(this.timeProvider);
            MaximumVitals = new MaximumVitals(Character, options.Physics?.Data.PortalDat.SecondaryAttributeTable);
            Social = new SocialState();

            CharacterWorld world = null;
            Session = new ClientSession(options.Session, OnMessage, this.timeProvider, logger, session =>
                options.Physics == null ? null : world = new CharacterWorld(session, options.Physics, Character, Objects, this.timeProvider, options.ManualPhysicsTick));

            Chat = new Chat(Session, Character, this.timeProvider);
            Trade = new Trade(Session, Objects, world, this.timeProvider);
            Fellowship = new Fellowship(Session, Objects, Character);
            Allegiance = new Allegiance(Session, Objects, Character);
            AllegianceCommands = new AllegianceCommands(Session);
            Friends = new Friends(Session);
            Squelches = new Squelches(Session);
            Titles = new Titles(Session, options.Physics?.Titles);
            Combat = new Combat(Session, Objects, Character, world, this.timeProvider);
            Inventory = new Inventory(Session, Objects, Character, Combat, Trade, world, this.timeProvider);
            Salvaging = new Salvaging(Session, Objects, Character, Trade, this.timeProvider);
            Advancement = new Advancement(Session, Character, options.Physics?.Experience, options.Physics?.Skills);
            Motion = new Motion(world);
            Combat.Motion = Motion;

            if (world != null)
                world.Combat = Combat;

            Container = new GroundContainer(Session, Objects, Inventory, world, this.timeProvider);
            ItemUse = new ItemUse(Session, Objects, Inventory, Combat, Container, Trade, this.timeProvider);
            Container.Use = ItemUse.UseAsync;
            IdlePeace = new IdlePeace(Combat, ItemUse, this.timeProvider);
            Resting = new Resting(Motion, Combat, IdlePeace, Character, MaximumVitals, this.timeProvider);
            Shop = new Shop(Objects, Character, Inventory, ItemUse, world, this.timeProvider);

            // retail: ClientUISystem::SetGroundObject
            Container.Changed = () => Shop.Close();
            Spellcasting = new Spellcasting(Session, Objects, Character, Combat, ItemUse, world, options.Physics?.Spells, options.Physics?.Skills, this.timeProvider);

            Travel = new Travel(Session, Objects, ItemUse, Motion, this.timeProvider);
            Locks = new Locks(Objects, ItemUse, AppraiseAsync, this.timeProvider);
            Crafting = new Crafting(Session, Objects, Character, ItemUse, this.timeProvider);
            Corpses = new Corpses(Session, Objects, Character, Inventory, Container, Motion, this.timeProvider);
            Settings = new CharacterSettings(Session, Character);
            Books = new Books(Session, Objects, ItemUse, this.timeProvider);
            Contracts = new Contracts(Session, options.Physics?.Contracts, this.timeProvider);
            Quests = new QuestLog(Chat, this.timeProvider);
            Housing = new Housing(Session, Objects, Inventory, ItemUse, Trade, this.timeProvider);

            Recalls = new Recalls(Objects, Character, Combat, Inventory, ItemUse, Spellcasting, Travel, Housing);
            Navigator = new Navigator(Session, Objects, Character, Motion, Travel, Recalls, options.Physics?.Routes, this.timeProvider);

            if (world != null)
            {
                world.Use = objectId => _ = UseUnansweredAsync(objectId);
                world.Unlock = async (objectId, cancellationToken) => (await Locks.UnlockAsync(objectId, cancellationToken: cancellationToken).ConfigureAwait(false)).Succeeded;
            }

            if (options.Physics != null)
                Palettes = id => id >> 24 == PaletteFiles ? options.Physics.Data.PortalDat.ReadFromDat<Palette>(id) : null;

            ending = EndWithSessionAsync();
        }

        /// <summary>
        /// A character's stay in the world, from the request to enter it.
        /// </summary>
        private sealed class StayInWorld
        {
            public CharacterIdentity Character;
            public volatile bool HasBegun;
            public volatile bool IsLeaving;
        }

        /// <summary>
        /// Raised when a character begins to enter the world, is in it, begins to leave it, and is back at the character list, whoever asked for it.
        /// It is raised with what the session's state is by then, on the thread that did it.
        /// The connection's end isn't told here: <see cref="ClientSession.Completion"/> is.
        /// </summary>
        public event Action<ClientSessionState> StateChanged;

        /// <summary>
        /// Raised with each of the server's answers to an examination, whoever asked, on the thread that takes the server's messages.
        /// </summary>
        internal event Action<GameEventIdentifyObjectResponse> Appraised;

        /// <summary>
        /// The character that is in the world, or on its way in or out, as the account's list has it, or null.
        /// </summary>
        public CharacterIdentity? CurrentCharacter => stay?.Character;

        /// <summary>
        /// The session with the server.
        /// </summary>
        public ClientSession Session { get; }

        /// <summary>
        /// The objects the server has told the client about in this world session.
        /// <see cref="GameClientOptions.ObjectTracking"/> sets how many of them are kept.
        /// </summary>
        public ObjectTable Objects { get; }

        /// <summary>
        /// The player's own character: its properties, attributes, vitals and skills, as they are now.
        /// </summary>
        public CharacterState Character { get; }

        /// <summary>
        /// The most health, stamina and mana the character can have now.
        /// </summary>
        public MaximumVitals MaximumVitals { get; }

        /// <summary>
        /// What the character says, and the chat rooms it can say it in.
        /// </summary>
        public Chat Chat { get; }

        /// <summary>
        /// Moves the character's items.
        /// </summary>
        public Inventory Inventory { get; }

        /// <summary>
        /// Breaks the character's items down into salvage.
        /// </summary>
        public Salvaging Salvaging { get; }

        /// <summary>
        /// Spends the character's experience and skill credits.
        /// </summary>
        public Advancement Advancement { get; }

        /// <summary>
        /// The container in the world that the character has open.
        /// </summary>
        public GroundContainer Container { get; }

        /// <summary>
        /// The vendor's shop that the character has open.
        /// </summary>
        public Shop Shop { get; }

        /// <summary>
        /// The character's combat mode and its attacks.
        /// </summary>
        public Combat Combat { get; }

        /// <summary>
        /// Puts the character at peace when nothing goes on, if it is asked to.
        /// </summary>
        public IdlePeace IdlePeace { get; }

        /// <summary>
        /// Has the character sit or lie down to recover.
        /// </summary>
        public Resting Resting { get; }

        /// <summary>
        /// Moves the character about.
        /// </summary>
        public Motion Motion { get; }

        /// <summary>
        /// Uses items and things in the world.
        /// </summary>
        public ItemUse ItemUse { get; }

        /// <summary>
        /// Casts the character's spells.
        /// </summary>
        public Spellcasting Spellcasting { get; }

        /// <summary>
        /// The character's trade with another player.
        /// </summary>
        public Trade Trade { get; }

        /// <summary>
        /// The character's friends and squelch state.
        /// </summary>
        public SocialState Social { get; }

        /// <summary>
        /// The fellowship the character is in.
        /// </summary>
        public Fellowship Fellowship { get; }

        /// <summary>
        /// The allegiance the character is in.
        /// </summary>
        public Allegiance Allegiance { get; }

        /// <summary>
        /// Runs the allegiance, for those who have the rank for it.
        /// </summary>
        public AllegianceCommands AllegianceCommands { get; }

        /// <summary>
        /// The character's friends list.
        /// </summary>
        public Friends Friends { get; }

        /// <summary>
        /// Whom and what the character doesn't want to hear.
        /// </summary>
        public Squelches Squelches { get; }

        /// <summary>
        /// The titles the character has earned.
        /// </summary>
        public Titles Titles { get; }

        /// <summary>
        /// Takes the character through portals and recalls it.
        /// </summary>
        public Travel Travel { get; }

        /// <summary>
        /// All the ways the character has to recall itself, by command, by spell and with an item.
        /// </summary>
        public Recalls Recalls { get; }

        /// <summary>
        /// The ways through the whole world, on foot, through portals and by recalls.
        /// </summary>
        public Navigator Navigator { get; }

        /// <summary>
        /// Unlocks doors and chests with the character's keys and lockpicks.
        /// </summary>
        public Locks Locks { get; }

        /// <summary>
        /// Crafts and tinkers.
        /// </summary>
        public Crafting Crafting { get; }

        /// <summary>
        /// The corpses that the character leaves.
        /// </summary>
        public Corpses Corpses { get; }

        /// <summary>
        /// Changes the character's options.
        /// </summary>
        public CharacterSettings Settings { get; }

        /// <summary>
        /// Reads books.
        /// </summary>
        public Books Books { get; }

        /// <summary>
        /// The contracts the character has taken.
        /// </summary>
        public Contracts Contracts { get; }

        /// <summary>
        /// The quests the character has done, on an ACE server.
        /// </summary>
        public QuestLog Quests { get; }

        /// <summary>
        /// The character's house, and who may come into it.
        /// </summary>
        public Housing Housing { get; }

        /// <summary>
        /// Reads a palette from the dat files, by its ID, or null without them.
        /// </summary>
        internal Func<uint, Palette> Palettes { get; }

        /// <summary>
        /// Every message from the server, in the order the session delivers them, each after the client's state has taken it in.
        /// It ends when the connection closes.
        /// Nothing limits how many can wait here, so keep reading.
        /// None come here when the client was made with a handler.
        /// </summary>
        public ChannelReader<InboundMessage> Messages => messages.Reader;

        /// <summary>
        /// Connects, logs in, and returns the account's characters.
        /// </summary>
        public async Task<GameMessageCharacterList> LogInAsync(CancellationToken cancellationToken = default)
        {
            var characters = await Session.LogInAsync(cancellationToken).ConfigureAwait(false);

            // By place in the retail client's list, which is how a character is chosen by number.
            Session.Logger.LogInformation("Logged in, {Count} characters: {Characters}", characters.Characters.Count,
                CharacterChoice.DescribePlaces(characters.Characters));

            return characters;
        }

        /// <summary>
        /// Enters the world as one of the account's characters, and returns once the client has told the server it is in.
        /// </summary>
        public async Task EnterWorldAsync(uint characterId, CancellationToken cancellationToken = default)
        {
            if (Session.State != ClientSessionState.CharacterSelect)
                throw new InvalidOperationException("Entering the world needs a client that is at the character list.");

            // What the server sends from here on is about a new world session.
            ForgetWorld(characterId);
            characterOptionsChangedAt = null;

            var entering = new StayInWorld { Character = Session.Characters.GetValueOrDefault().Characters.FirstOrDefault(one => one.Id == characterId) };
            stay = entering;
            var entry = Session.EnterWorldAsync(characterId, cancellationToken);
            StateChanged?.Invoke(ClientSessionState.EnteringWorld);

            try
            {
                await entry.ConfigureAwait(false);
            }
            catch
            {
                stay = null;

                if (Session.State == ClientSessionState.CharacterSelect)
                    StateChanged?.Invoke(ClientSessionState.CharacterSelect);

                throw;
            }

            entering.HasBegun = true;
            StateChanged?.Invoke(ClientSessionState.InWorld);
        }

        /// <summary>
        /// Monotonic seconds elapsed since this client was created, matching the clock used for object and enchantment timestamps.
        /// </summary>
        public double ElapsedSeconds => timeProvider.GetElapsedTime(startTimestamp).TotalSeconds;

        /// <summary>How long retail holds a changed option before it sends them all. retail: CPlayerModule::UseTime</summary>
        public const double CharacterOptionsSaveDelaySeconds = 480;

        private double? characterOptionsChangedAt;

        /// <summary>
        /// Changes a character option.
        /// The server is told of some at once (0x0005), and of the rest with <see cref="SaveChangedCharacterOptions"/>.
        /// retail: CPlayerModule::OnChanged(PlayerOption)
        /// </summary>
        public void SetCharacterOption(ACE.Entity.Enum.CharacterOption option, bool value)
        {
            if (Character.HasOption(option) == value)
                return;
            Character.SetOption(option, value);

            if (value && option == ACE.Entity.Enum.CharacterOption.IgnoreFellowshipRequests)
                SetCharacterOption(ACE.Entity.Enum.CharacterOption.AutomaticallyAcceptFellowshipRequests, false);
            else if (value && option == ACE.Entity.Enum.CharacterOption.AutomaticallyAcceptFellowshipRequests)
                SetCharacterOption(ACE.Entity.Enum.CharacterOption.IgnoreFellowshipRequests, false);

            if (IsSentAtOnce(option))
                Session.SendAction(new GameActionSetSingleCharacterOption(option, value));
            else
                characterOptionsChangedAt ??= ElapsedSeconds;
        }

        /// <summary>
        /// Sends every option and the interface state (0x01A1), if something not yet sent changed at least <paramref name="ageSeconds"/> ago.
        /// retail: CPlayerModule::SaveToServer
        /// </summary>
        public void SaveChangedCharacterOptions(double ageSeconds = 0)
        {
            if (characterOptionsChangedAt is not { } changedAt || ElapsedSeconds - changedAt < ageSeconds)
                return;
            characterOptionsChangedAt = null;
            Session.SendAction(new GameActionSetCharacterOptions(Character.BuildPlayerOptions()));
        }

        // retail: CPlayerModule::IsAutoSaveOption
        private static bool IsSentAtOnce(CharacterOption option)
        {
            return option is CharacterOption.AutoRepeatAttacks or CharacterOption.IgnoreAllegianceRequests or CharacterOption.IgnoreFellowshipRequests
                or CharacterOption.ShareFellowshipExpAndLuminance or CharacterOption.AcceptCorpseLootingPermissions or CharacterOption.ShareFellowshipLoot
                or CharacterOption.AutomaticallyAcceptFellowshipRequests or CharacterOption.UseChargeAttack or CharacterOption.ListenToAllegianceChat
                or CharacterOption.ListenToGeneralChat or CharacterOption.ListenToTradeChat or CharacterOption.ListenToLFGChat
                or CharacterOption.ListenToRoleplayChat or CharacterOption.AppearOffline or CharacterOption.LeadMissileTargets
                or CharacterOption.UseFastMissiles or CharacterOption.ListenToSocietyChat or CharacterOption.ShowYourHelmOrHeadGear
                or CharacterOption.UseMouseTurning or CharacterOption.ShowYourCloak or CharacterOption.LockUI;
        }

        /// <summary>
        /// Sets a toolbar shortcut slot on the server and updates <see cref="Character"/>.
        /// retail: PlayerModule::AddShortCut -> GameActionAddShortCut (0x019C)
        /// </summary>
        public void AddShortcut(uint index, uint objectId, uint spellId = 0)
        {
            var shortcut = new Shortcut(index, objectId, spellId);
            Session.SendAction(new GameActionAddShortCut(shortcut));
            Character.SetShortcut(shortcut);
        }

        /// <summary>
        /// Clears a toolbar shortcut slot on the server and updates <see cref="Character"/>.
        /// retail: PlayerModule::RemoveShortCut -> GameActionRemoveShortCut (0x019D)
        /// </summary>
        public void RemoveShortcut(uint index)
        {
            Session.SendAction(new GameActionRemoveShortCut(index));
            Character.RemoveShortcut(index);
        }

        /// <summary>
        /// Adds or reorders a spell on one of the 8 spell bars (0-based bar and position) and updates <see cref="Character"/>.
        /// Sends <c>RemoveSpellFavorite</c> (0x01E4) first when reordering on the same bar so server and local order stay aligned.
        /// retail: Character_AddSpellFavorite (0x01E3)
        /// </summary>
        public void AddSpellFavorite(uint spellId, uint position, uint spellBar)
        {
            if (spellBar >= CharacterState.SpellBarCount)
                return;

            if (Character.HasSpellOnBar(spellBar, spellId))
                Session.SendAction(new GameActionRemoveSpellFavorite(spellId, spellBar));

            Session.SendAction(new GameActionAddSpellFavorite(spellId, position, spellBar));
            Character.AddSpellFavorite(spellId, position, spellBar);
        }

        /// <summary>
        /// Removes a spell from one of the 8 spell bars (0-based) and updates <see cref="Character"/>.
        /// retail: Character_RemoveSpellFavorite (0x01E4)
        /// </summary>
        public void RemoveSpellFavorite(uint spellId, uint spellBar)
        {
            if (spellBar >= CharacterState.SpellBarCount)
                return;

            Session.SendAction(new GameActionRemoveSpellFavorite(spellId, spellBar));
            Character.RemoveSpellFavorite(spellId, spellBar);
        }

        /// <summary>
        /// Permanently removes a spell from the character's spellbook.
        /// retail: Magic_RemoveSpell (0x01A8)
        /// </summary>
        public void RemoveSpell(uint spellId)
        {
            Session.SendAction(new GameActionRemoveSpellC2S(spellId));
        }

        /// <summary>
        /// Updates the character's spellbook school/level filter bitmask on the server and locally.
        /// retail: Character_SpellbookFilterEvent (0x0286)
        /// </summary>
        public void SetSpellbookFilter(ACE.Entity.Enum.SpellBookFilterOptions filters)
        {
            Session.SendAction(new GameActionSpellbookFilter(filters));
            Character.SetSpellbookFilters(filters);
        }

        /// <summary>
        /// Sets the desired keep-count (0..5000) for a spell component class ID on the server and locally.
        /// retail: Character_SetDesiredComponentLevel (0x0224)
        /// </summary>
        public void SetDesiredComponentLevel(uint componentClassId, uint amount)
        {
            var clamped = Math.Min(amount, CharacterState.MaxDesiredComponentLevel);
            Session.SendAction(new GameActionSetDesiredComponentLevel(componentClassId, clamped));
            Character.SetDesiredComponentLevel(componentClassId, clamped);
        }

        /// <summary>
        /// Clears every desired component level with one message, of component 0 and amount -1.
        /// retail: ClientCommunicationSystem::DoFillComponents
        /// </summary>
        public void ClearDesiredComponents()
        {
            Session.SendAction(new GameActionSetDesiredComponentLevel(0, uint.MaxValue));
            Character.ClearDesiredComponents();
        }

        /// <summary>
        /// Asks the server to show a title of the character's (0x002C). It is shown once the server answers.
        /// retail: CM_Social::Event_SetDisplayCharacterTitle
        /// </summary>
        public void SetDisplayTitle(uint titleId)
        {
            if (titleId == 0)
                return;

            Session.SendAction(new GameActionTitleSet(titleId));
        }

        public void SetAllegiancePanelOpen(bool open) =>
            Session.SendAction(new GameActionAllegianceUpdateRequest(open));

        public void AddFriend(string friendName)
        {
            if (string.IsNullOrWhiteSpace(friendName))
                return;

            Session.SendAction(new GameActionAddFriend(friendName.Trim()));
        }

        public void RemoveFriend(uint friendId)
        {
            if (friendId == 0)
                return;

            Session.SendAction(new GameActionRemoveFriend(friendId));
        }

        public void SetCharacterSquelch(bool squelch, uint playerId, string playerName, ACE.Entity.Enum.ChatMessageType type = ACE.Entity.Enum.ChatMessageType.AllChannels)
        {
            if (playerId == 0 && string.IsNullOrWhiteSpace(playerName))
                return;

            Session.SendAction(new GameActionModifyCharacterSquelch(squelch, playerId, (playerName ?? string.Empty).Trim(), type));
        }

        public void SetAccountSquelch(bool squelch, string playerName)
        {
            if (string.IsNullOrWhiteSpace(playerName))
                return;

            Session.SendAction(new GameActionModifyAccountSquelch(squelch, playerName.Trim()));
        }

        public void AbandonContract(uint contractId)
        {
            if (contractId == 0)
                return;

            Session.SendAction(new GameActionAbandonContract(contractId));
        }

        /// <summary>
        /// Sets or clears the inscription text on an inscribable item (0x00BF).
        /// retail: Item_SetInscription
        /// </summary>
        public void SetInscription(uint objectId, string text)
        {
            if (objectId == 0)
                return;

            Session.SendAction(new GameActionSetInscription(objectId, text ?? string.Empty));
        }

        /// <summary>
        /// Requests a book's metadata and page list (0x00AA).
        /// retail: Book_Data
        /// </summary>
        public void RequestBookData(uint bookId)
        {
            if (bookId != 0)
                Session.SendAction(new GameActionBookData(bookId));
        }

        /// <summary>
        /// Requests the text of a 0-based page of a book (0x00AE).
        /// retail: Book_PageData
        /// </summary>
        public void RequestBookPage(uint bookId, int pageIndex)
        {
            if (bookId != 0 && pageIndex >= 0)
                Session.SendAction(new GameActionBookPageData(bookId, pageIndex));
        }

        /// <summary>
        /// Appends a new blank page to an editable book (0x00AC).
        /// retail: Book_AddPage
        /// </summary>
        public void AddBookPage(uint bookId)
        {
            if (bookId != 0)
                Session.SendAction(new GameActionBookAddPage(bookId));
        }

        /// <summary>
        /// Deletes a 0-based page from an editable book (0x00AD).
        /// retail: Book_DeletePage
        /// </summary>
        public void DeleteBookPage(uint bookId, int pageIndex)
        {
            if (bookId != 0 && pageIndex >= 0)
                Session.SendAction(new GameActionBookDeletePage(bookId, pageIndex));
        }

        /// <summary>
        /// Saves edited text for a 0-based page of a book (0x00AB).
        /// retail: Book_ModifyPage
        /// </summary>
        public void ModifyBookPage(uint bookId, int pageIndex, string text)
        {
            if (bookId != 0 && pageIndex >= 0)
                Session.SendAction(new GameActionBookModifyPage(bookId, pageIndex, text ?? string.Empty));
        }

        /// <summary>
        /// Purchases a dwelling through its slumlord using the supplied payment items (0x021C).
        /// retail: House_BuyHouse
        /// </summary>
        public void BuyHouse(uint slumlordId, IReadOnlyList<uint> items)
        {
            if (slumlordId != 0)
                Session.SendAction(new GameActionBuyHouse(slumlordId, items ?? Array.Empty<uint>()));
        }

        /// <summary>
        /// Pays rent on a dwelling through its slumlord using the supplied payment items (0x0221).
        /// retail: House_RentHouse
        /// </summary>
        public void RentHouse(uint slumlordId, IReadOnlyList<uint> items)
        {
            if (slumlordId != 0 && items != null && items.Count > 0)
                Session.SendAction(new GameActionRentHouse(slumlordId, items));
        }

        /// <summary>
        /// Requests the player's current dwelling data (0x021E).
        /// retail: House_QueryHouse
        /// </summary>
        public void QueryHouse() => Session.SendAction(new GameActionHouseQuery());

        /// <summary>
        /// Abandons the player's owned dwelling (0x021F).
        /// retail: House_AbandonHouse
        /// </summary>
        public void AbandonHouse() => Session.SendAction(new GameActionAbandonHouse());

        /// <summary>
        /// Queries a slumlord for its house profile and payment requirements (0x0258).
        /// retail: House_QueryLord
        /// </summary>
        public void QuerySlumlord(uint slumlordId)
        {
            if (slumlordId != 0)
                Session.SendAction(new GameActionQueryLord(slumlordId));
        }

        /// <summary>
        /// Teleports the character to their owned house (0x0262).
        /// retail: House_TeleToHouse
        /// </summary>
        public void TeleToHouse() => Session.SendAction(new GameActionTeleToHouse());

        /// <summary>
        /// Teleports the character to their allegiance mansion (0x0278).
        /// retail: House_TeleToMansion
        /// </summary>
        public void TeleToMansion() => Session.SendAction(new GameActionTeleToMansion());

        /// <summary>
        /// Sets whether the player's house is open to all visitors (0x0247).
        /// retail: House_SetOpenHouseStatus
        /// </summary>
        public void SetOpenHouseStatus(bool open) => Session.SendAction(new GameActionSetOpenHouseStatus(open));

        /// <summary>
        /// Boots a guest from the player's house (0x024C).
        /// retail: House_BootSpecificHouseGuest
        /// </summary>
        public void BootHouseGuest(string playerName)
        {
            if (!string.IsNullOrWhiteSpace(playerName))
                Session.SendAction(new GameActionBootSpecificHouseGuest(playerName));
        }

        /// <summary>
        /// Boots every visitor from the player's house (0x025F).
        /// retail: House_BootEveryone
        /// </summary>
        public void BootAllHouseGuests() => Session.SendAction(new GameActionBootEveryone());

        /// <summary>
        /// Toggles visibility of house hooks (0x0266).
        /// retail: House_SetHooksVisibility
        /// </summary>
        public void SetHouseHooksVisibility(bool visible) => Session.SendAction(new GameActionSetHooksVisibility(visible));

        /// <summary>
        /// Grants a character permanent guest access to the player's house (0x0245).
        /// retail: House_AddPermanentGuest
        /// </summary>
        public void AddHouseGuest(string guestName)
        {
            if (!string.IsNullOrWhiteSpace(guestName))
                Session.SendAction(new GameActionAddPermanentGuest(guestName));
        }

        /// <summary>
        /// Revokes a character's permanent guest access to the player's house (0x0246).
        /// retail: House_RemovePermanentGuest
        /// </summary>
        public void RemoveHouseGuest(string guestName)
        {
            if (!string.IsNullOrWhiteSpace(guestName))
                Session.SendAction(new GameActionRemovePermanentGuest(guestName));
        }

        /// <summary>
        /// Revokes permanent guest access for all guests on the player's house (0x024A).
        /// retail: House_RemoveAllPermanentGuests
        /// </summary>
        public void RemoveAllHouseGuests() => Session.SendAction(new GameActionRemoveAllPermanentGuests());

        /// <summary>
        /// Grants or revokes house storage access for a guest (0x0248).
        /// retail: House_ChangeStoragePermission
        /// </summary>
        public void ChangeHouseStoragePermission(string guestName, bool allowed)
        {
            if (!string.IsNullOrWhiteSpace(guestName))
                Session.SendAction(new GameActionChangeStoragePermission(guestName, allowed));
        }

        /// <summary>
        /// Grants house storage access to all current house guests (0x0263).
        /// retail: House_AddAllStoragePermission
        /// </summary>
        public void AddAllHouseStoragePermission() => Session.SendAction(new GameActionAddAllStoragePermission());

        /// <summary>
        /// Revokes house storage access from all guests (0x0264).
        /// retail: House_RemoveAllStoragePermission
        /// </summary>
        public void RemoveAllHouseStoragePermission() => Session.SendAction(new GameActionRemoveAllStoragePermission());

        /// <summary>
        /// Grants or revokes allegiance-wide guest access to the player's house (0x0250).
        /// retail: House_ModifyAllegianceGuestPermission
        /// </summary>
        public void ModifyAllegianceHouseGuestPermission(bool add) => Session.SendAction(new GameActionModifyAllegianceGuestPermission(add));

        /// <summary>
        /// Grants or revokes allegiance-wide storage access to the player's house (0x0251).
        /// retail: House_ModifyAllegianceStoragePermission
        /// </summary>
        public void ModifyAllegianceHouseStoragePermission(bool add) => Session.SendAction(new GameActionModifyAllegianceStoragePermission(add));

        /// <summary>
        /// Requests the full guest list of the player's house (0x0254).
        /// retail: House_RequestFullGuestList
        /// </summary>
        public void RequestHouseGuestList() => Session.SendAction(new GameActionRequestFullGuestList());

        /// <summary>
        /// Lists available houses of the requested dwelling type (0x0270).
        /// retail: House_ListAvailableHouses
        /// </summary>
        public void ListAvailableHouses(ACE.Entity.Enum.HouseType type) => Session.SendAction(new GameActionListAvailableHouses(type));

        /// <summary>
        /// Submits the player's chosen appearance changes from the barber UI (0x0311).
        /// retail: Character_FinishBarber
        /// </summary>
        public void FinishBarber(GameActionFinishBarber barber) => Session.SendAction(barber);

        /// <summary>
        /// Examines an object, and returns what the server tells about it.
        /// How much that is depends on how well the character's appraisal goes; <see cref="GameEventIdentifyObjectResponse.Success"/> says whether it did.
        /// A server may not answer for an object it doesn't know, so pass a way to give up.
        /// retail: CM_Item::Event_Appraise
        /// </summary>
        public async Task<GameEventIdentifyObjectResponse> AppraiseAsync(uint objectId, CancellationToken cancellationToken = default)
        {
            TaskCompletionSource<GameEventIdentifyObjectResponse> request;
            bool isNew;

            lock (appraisalGate)
            {
                isNew = !appraisals.TryGetValue(objectId, out request);
                if (isNew)
                {
                    request = new TaskCompletionSource<GameEventIdentifyObjectResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
                    appraisals.Add(objectId, request);
                }
            }

            // One request serves everyone who asks about the object while it is out.
            if (isNew)
                Session.SendAction(new GameActionIdentifyObject(objectId));

            try
            {
                return await request.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                lock (appraisalGate)
                {
                    if (appraisals.TryGetValue(objectId, out var current) && ReferenceEquals(current, request))
                        appraisals.Remove(objectId);
                }

                throw;
            }
        }

        /// <summary>
        /// Takes the character out of the world and returns the account's characters.
        /// The connection stays up, and the client can enter the world again, as the same character or another.
        /// </summary>
        public async Task<GameMessageCharacterList> LeaveWorldAsync(CancellationToken cancellationToken = default)
        {
            // The retail client asks to leave only once the server has answered its request to move an item.
            // retail: CPlayerSystem::LogOffCharacter
            await Inventory.WhenIdleAsync(cancellationToken).ConfigureAwait(false);
            SaveChangedCharacterOptions();

            var leaving = stay;
            var leave = Session.LeaveWorldAsync(cancellationToken);

            if (leaving != null)
                leaving.IsLeaving = true;

            if (Session.State == ClientSessionState.LeavingWorld)
                StateChanged?.Invoke(ClientSessionState.LeavingWorld);

            GameMessageCharacterList characters;

            try
            {
                characters = await leave.ConfigureAwait(false);
            }
            catch
            {
                if (leaving != null)
                    leaving.IsLeaving = false;

                if (Session.State == ClientSessionState.InWorld)
                    StateChanged?.Invoke(ClientSessionState.InWorld);

                throw;
            }

            Session.Logger.LogInformation("Back at character selection, {Count} characters: {Characters}", characters.Characters.Count,
                CharacterChoice.DescribePlaces(characters.Characters));

            Container.LeaveWorld();
            Shop.Close();

            // What the client knew of the world was about that world session.
            stay = null;
            ForgetWorld(0);
            StateChanged?.Invoke(ClientSessionState.CharacterSelect);

            return characters;
        }

        private void ForgetWorld(uint characterId)
        {
            Objects.Reset(characterId);
            Character.Reset(characterId);
            Social.Reset();
            Chat.Reset();
            ForgetRequests();
        }

        /// <summary>
        /// Creates a character on the account, from character selection, and returns it.
        /// </summary>
        public Task<CharacterIdentity> CreateCharacterAsync(CharacterGenerationResult character, CancellationToken cancellationToken = default)
        {
            return Session.CreateCharacterAsync(character, cancellationToken);
        }

        /// <summary>
        /// Marks one of the account's characters for deletion, from character selection, and returns the account's characters.
        /// </summary>
        public Task<GameMessageCharacterList> DeleteCharacterAsync(uint characterId, CancellationToken cancellationToken = default)
        {
            return Session.DeleteCharacterAsync(characterId, cancellationToken);
        }

        /// <summary>
        /// Logs off and closes the connection.
        /// </summary>
        public async ValueTask DisposeAsync()
        {
            await Session.DisposeAsync().ConfigureAwait(false);
            await ending.ConfigureAwait(false);
        }

        /// <summary>
        /// The seconds left of a cooldown that items share, 0 if it isn't running.
        /// </summary>
        public double SharedCooldownLeft(uint cooldownId) =>
            Character.CooldownLeft(0x8000 + cooldownId);

        /// <summary>
        /// Which of ten steps of its cooldown an item is in, counting down from 10, or 0 for one that isn't cooling down.
        /// retail: UIElement_UIItem::UpdateCooldownDisplay
        /// </summary>
        public int ItemCooldownPhase(uint itemId)
        {
            if (!Objects.TryGet(itemId, out var item) || item.Weenie.CooldownId is not uint cooldown || cooldown == 0
                || item.Weenie.CooldownDuration is not double duration || duration <= 0)
                return 0;

            var left = SharedCooldownLeft(cooldown);
            return left > 0 && left <= duration ? (int)Math.Min(left / duration * 10 + 1, 10) : 0;
        }

        /// <summary>
        /// Keeps the client's state up to date from a message, and hands it on.
        /// </summary>
        private void OnMessage(ArrivedMessage message)
        {
            var nowSeconds = timeProvider.GetElapsedTime(startTimestamp).TotalSeconds;
            Objects.Process(message, nowSeconds);
            Character.Process(message, nowSeconds);
            Chat.Process(message);
            Container.Process(message);
            Shop.Process(message);

            // After the shop: whoever waits for a purchase finds the shop as it is after it.
            Inventory.Process(message);
            Salvaging.Process(message);
            Advancement.Process(message);
            Combat.Process(message);
            IdlePeace.Process(message);
            Resting.Process(message);

            // Before the answer to a cast: whoever waits for it finds what the spell did.
            Spellcasting.Process(message);
            ItemUse.Process(message);
            Trade.Process(message);
            Social.Process(message);
            Fellowship.Process(message);
            Allegiance.Process(message);
            AllegianceCommands.Process(message);
            Friends.Process(message);
            Squelches.Process(message);
            Titles.Process(message);
            Travel.Process(message);
            Navigator.Process(message);
            Locks.Process(message);
            Corpses.Process(message);
            Books.Process(message);
            Contracts.Process(message);
            Quests.Process(message);
            Housing.Process(message);
            TakeAppraisal(message);

            // The server has taken the character out of the world without being asked.
            var isTakenOut = message.Opcode == (uint)GameMessageOpcode.CharacterLogOff && stay is { HasBegun: true, IsLeaving: false };

            // The question about a craft is answered there, and nobody is to answer it again.
            if (Crafting.Process(message))
                return;

            if (handler != null)
                handler(message);
            else
                messages.Writer.TryWrite(message.Keep());

            if (!isTakenOut)
                return;

            stay = null;
            ForgetWorld(0);
            StateChanged?.Invoke(ClientSessionState.CharacterSelect);
        }

        /// <summary>
        /// Uses something in the world for the character's own way, such as a door that is in it. Nobody waits for the server's answer,
        /// which still has to be taken in its turn (<see cref="ItemUse"/>).
        /// </summary>
        private async Task UseUnansweredAsync(uint objectId)
        {
            try
            {
                await ItemUse.UseAsync(objectId).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // The character left the world before the server answered.
            }
            catch (InvalidOperationException)
            {
                // The connection has closed.
            }
        }

        private async Task EndWithSessionAsync()
        {
            await Session.Completion.ConfigureAwait(false);

            ForgetRequests();
            messages.Writer.TryComplete();
        }

        /// <summary>
        /// Gives an appraisal to whoever asked for it.
        /// </summary>
        private void TakeAppraisal(ArrivedMessage message)
        {
            if (message.EventType() != GameEventType.IdentifyObjectResponse)
                return;

            TaskCompletionSource<GameEventIdentifyObjectResponse> request;
            var isRead = message.TryReadEvent(out GameEventIdentifyObjectResponse appraisal);

            // The object is the event's first field.
            var objectId = isRead ? appraisal.ObjectId : message.FirstEventField();

            if (isRead)
                Appraised?.Invoke(appraisal);

            lock (appraisalGate)
            {
                if (!appraisals.Remove(objectId, out request))
                    return;
            }

            if (isRead)
                request.TrySetResult(appraisal);
            else
                request.TrySetException(new FormatException("The server's appraisal couldn't be read."));
        }

        /// <summary>
        /// Ends the requests that belong to a world session that is over.
        /// </summary>
        private void ForgetRequests()
        {
            Inventory.Reset();
            Salvaging.Reset();
            Advancement.Reset();
            Container.Reset();
            Shop.Reset();
            Combat.Reset();
            IdlePeace.Reset();
            ItemUse.Reset();
            Spellcasting.Reset();
            Trade.Reset();
            Fellowship.Reset();
            Allegiance.Reset();
            AllegianceCommands.Reset();
            Friends.Reset();
            Squelches.Reset();
            Titles.Reset();
            Travel.Reset();
            Recalls.Reset();
            Crafting.Reset();
            Corpses.Reset();
            Books.Reset();
            Contracts.Reset();
            Quests.Reset();
            Housing.Reset();

            lock (appraisalGate)
            {
                foreach (var request in appraisals.Values)
                    request.TrySetCanceled();

                appraisals.Clear();
            }
        }
    }
}
