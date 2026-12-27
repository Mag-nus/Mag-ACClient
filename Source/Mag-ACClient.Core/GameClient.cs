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
            Settings = new CharacterSettings(Session, Character, this.timeProvider);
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
            Settings.SaveChanged();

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
            Character.Process(message);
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
            Settings.Reset();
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
