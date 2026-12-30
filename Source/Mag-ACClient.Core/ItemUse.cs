using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using ACE.Entity.Enum;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameActions;
using ACE.Networking.Common.Messages.GameEvents;

using Mag_ACClient.Core.Networking;

namespace Mag_ACClient.Core
{
    public enum RetailUseAction
    {
        None = 0,
        Use = 1,
        UseWithTarget = 2,
        PickUp = 3,
        Wield = 4,
        Wear = 5,
        WieldLeft = 6,
        Unequip = 7,
        Salvage = 8,
        BeginGame = 9
    }

    public readonly record struct RetailUsePlan(RetailUseAction Action, string RefusalReason);

    /// <summary>
    /// Uses things, as the retail client does when its player double-clicks them: an item the character carries, or something in the world such
    /// as a door, and one thing on another, such as a mana stone on the character.<para />
    /// The server answers every use, and nothing in an answer says which use it is for. They are taken in the order the uses were sent, but for
    /// one that says the character is too busy: that is about the last use sent, and what the character is busy with is answered later.
    /// The server ends a spell cast, a purchase and a sale with the same answer, so <see cref="Spellcasting"/> and <see cref="Shop"/> send theirs
    /// through here.
    /// retail: ItemHolder::UseObject, ItemHolder::TargetAcquired, ClientUISystem::Handle_Item__UseDone
    /// </summary>
    public sealed class ItemUse
    {
        /// <summary>
        /// A use or a cast that the server hasn't answered.
        /// </summary>
        private sealed class Request
        {
            public readonly TaskCompletionSource<UseResult> Answer = new TaskCompletionSource<UseResult>(TaskCreationOptions.RunContinuationsAsynchronously);

            public bool IsCast;

            /// <summary>
            /// Whether the character has teleported since, which ends what it was doing. The answer to the use of a portal mostly comes after that.
            /// </summary>
            public bool IsLeftBehind;

            /// <summary>
            /// The last error the server reported while this was waiting for its answer.
            /// </summary>
            public WeenieError Error;
        }

        // retail: ItemHolder::UseObject does nothing within 0.2 s of the last use. Here a use waits until then.
        private static readonly TimeSpan leastBetweenUses = TimeSpan.FromSeconds(0.2);

        // Where armor, clothing and jewelry go. retail: ItemHolder::DetermineUseResult
        private const EquipMask Armor = (EquipMask)0x7E00;
        private const EquipMask Clothing = (EquipMask)0x80001FF;
        private const EquipMask Jewelry = (EquipMask)0x7C0F8000;

        private readonly ClientSession session;
        private readonly ObjectTable objects;
        private readonly Inventory inventory;
        private readonly Combat combat;
        private readonly GroundContainer container;
        private readonly Trade trade;
        private readonly SpellCatalog spells;
        private readonly TimeProvider timeProvider;
        private readonly long startTimestamp;
        private readonly Lock gate = new Lock();

        // What the server hasn't answered, oldest first. The retail client keeps only how many: ClientUISystem::m_cBusy
        private readonly List<Request> pending = new List<Request>();

        private TimeSpan? lastUse;
        private TimeSpan? lastTaken;

        internal ItemUse(ClientSession session, ObjectTable objects, Inventory inventory, Combat combat, GroundContainer container, Trade trade, SpellCatalog spells, TimeProvider timeProvider)
        {
            this.session = session;
            this.objects = objects;
            this.inventory = inventory;
            this.combat = combat;
            this.container = container;
            this.trade = trade;
            this.spells = spells;
            this.timeProvider = timeProvider;
            startTimestamp = timeProvider.GetTimestamp();
        }

        /// <summary>
        /// Whether the server has yet to say that a use, a cast, a purchase or a sale is over, and the character hasn't teleported since.
        /// The retail client only shows the busy cursor meanwhile. retail: ClientUISystem::m_cBusy
        /// </summary>
        public bool IsBusy
        {
            get
            {
                lock (gate)
                    return pending.Exists(request => !request.IsLeftBehind);
            }
        }

        /// <summary>
        /// Whether the server has yet to say that a spell is over.
        /// </summary>
        public bool IsCastPending
        {
            get
            {
                lock (gate)
                    return pending.Exists(request => request.IsCast);
            }
        }

        /// <summary>
        /// Uses something that needs no target, and waits for the server's answer. Using a player opens a trade with them.
        /// The retail client's player is asked first before using an altar that changes who may attack the character, or a rare item that is used
        /// up. Here whoever calls has decided.
        /// retail: ItemHolder::UseObject
        /// </summary>
        /// <param name="cancellationToken">Gives up waiting for the answer, which the retail client never does.</param>
        public async Task<UseResult> UseAsync(uint objectId, CancellationToken cancellationToken = default)
        {
            await WaitForTurnAsync(cancellationToken).ConfigureAwait(false);

            if (!objects.TryGet(objectId, out var item))
                return UseResult.Declined("The client doesn't know of that object.");

            var problem = WhyNotUsedNow(item);
            if (problem != null)
                return UseResult.Declined(problem);

            if (DetermineUseResult(item) == 5)
                return await TradeWithAsync(objectId, cancellationToken).ConfigureAwait(false);

            if ((UseRules.UsableOf(item) & Usable.TargetMask) != 0)
                return UseResult.Declined($"Choose a target for the {item.AppropriateName}");

            if ((UseRules.UsableOf(item) & Usable.No) != 0)
                return UseResult.Declined($"The {item.AppropriateName} cannot be used");

            // retail: CPlayerSystem::UsingItem, which comes after the use has gone out.
            Action sent = item.IsContainer && !UseRules.IsOwnedByPlayer(objects, item) ? () => container.OnUsed(item) : null;

            return await SendAsync(new GameActionUse(objectId), new Request(), cancellationToken, sent).ConfigureAwait(false);
        }

        /// <summary>
        /// Uses one thing on another, and waits for the server's answer.
        /// The retail client's player is asked first before a mana stone destroys an item for its mana, or a salvaging tool an item for its
        /// material. Here whoever calls has decided.
        /// retail: ItemHolder::UseObject, which has its player choose the target, then ItemHolder::TargetAcquired
        /// </summary>
        /// <param name="cancellationToken">Gives up waiting for the answer, which the retail client never does.</param>
        public async Task<UseResult> UseAsync(uint objectId, uint targetId, CancellationToken cancellationToken = default)
        {
            await WaitForTurnAsync(cancellationToken).ConfigureAwait(false);

            if (!objects.TryGet(objectId, out var item))
                return UseResult.Declined("The client doesn't know of that object.");

            if (!objects.TryGet(targetId, out var target))
                return UseResult.Declined("The client doesn't know of the target.");

            var problem = WhyNotUsedNow(item);
            if (problem != null)
                return UseResult.Declined(problem);

            // The retail client uses such a thing at once, without a target.
            if ((UseRules.UsableOf(item) & Usable.TargetMask) == 0)
                return UseResult.Declined($"The {item.AppropriateName} isn't used on a target.");

            problem = UseRules.WhyNotUsedOn(objects, item, target, trade.GetOwnItems());
            if (problem != null)
                return UseResult.Declined(problem);

            // The retail client won't drain a retained item with a mana stone that is empty. Whether a stone is empty is in how it glows, which
            // this client doesn't follow once the stone is created, so that is left to the server.
            return await SendAsync(new GameActionUseWithTarget(objectId, targetId), new Request(), cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Has a wielded caster cast the spell that is in it, and waits for the server's answer. The server answers it as it does any cast.
        /// retail: gmSpellcastingUI::Cast, which uses the caster without looking at what a double-click on it would do
        /// </summary>
        internal async Task<UseResult> CastFromAsync(KnownObject caster, uint targetId, CancellationToken cancellationToken)
        {
            await WaitForTurnAsync(cancellationToken).ConfigureAwait(false);

            var problem = WhyNotUsedNow(caster, isDoubleClick: false);
            if (problem != null)
                return UseResult.Declined(problem);

            if ((UseRules.UsableOf(caster) & Usable.TargetMask) == 0)
            {
                return (UseRules.UsableOf(caster) & Usable.No) != 0
                    ? UseResult.Declined($"The {caster.AppropriateName} cannot be used")
                    : await SendAsync(new GameActionUse(caster.Id), new Request { IsCast = true }, cancellationToken).ConfigureAwait(false);
            }

            if (targetId == 0)
                return UseResult.Declined($"Select your target before using the {caster.AppropriateName}");

            if (!objects.TryGet(targetId, out var target))
                return UseResult.Declined("The client doesn't know of the target.");

            problem = UseRules.WhyNotUsedOn(objects, caster, target, trade.GetOwnItems());
            if (problem != null)
                return UseResult.Declined(problem);

            return await SendAsync(new GameActionUseWithTarget(caster.Id, targetId), new Request { IsCast = true }, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Opens a trade with another player, as the retail client does when its player uses them, and waits until it is open.
        /// </summary>
        /// <param name="cancellationToken">Gives up waiting for the server.</param>
        public async Task<UseResult> OpenTradeAsync(uint playerId, CancellationToken cancellationToken = default)
        {
            await WaitForTurnAsync(cancellationToken).ConfigureAwait(false);

            if (!objects.TryGet(playerId, out var player))
                return UseResult.Declined("The client doesn't know of that object.");

            if (playerId == session.CharacterId || (player.Weenie.ObjectFlags & ObjectDescriptionFlag.Player) == 0)
                return UseResult.Declined($"{player.Name} isn't another player");

            var problem = WhyNotUsedNow(player);
            if (problem != null)
                return UseResult.Declined(problem);

            return await TradeWithAsync(playerId, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Casts an untargeted spell (0x0048) and waits for <see cref="GameEventUseDone"/> on the shared retail busy queue.
        /// Sent even while busy, attacking or casting: the server refuses or queues it.
        /// retail: ClientMagicSystem::CastSpell
        /// </summary>
        public async Task<UseResult> CastUntargetedSpellAsync(uint spellId, CancellationToken cancellationToken = default)
        {
            if (spellId == 0)
                return UseResult.Declined("No spell selected.");

            return await CastAsync(new GameActionCastUntargetedSpell(spellId), cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Casts a targeted spell (0x004A) on <paramref name="targetId"/> and waits for <see cref="GameEventUseDone"/> on the shared retail busy queue.
        /// retail: ClientMagicSystem::FreeHandsAndCastSpell
        /// </summary>
        public async Task<UseResult> CastTargetedSpellAsync(uint targetId, uint spellId, CancellationToken cancellationToken = default)
        {
            if (spellId == 0)
                return UseResult.Declined("No spell selected.");
            if (targetId == 0)
                return UseResult.Declined("You must select a suitable target before casting this spell");

            return await CastAsync(new GameActionCastTargetedSpell(targetId, spellId), cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Takes a use that the player asks for, unless it comes within 0.2 s of the one taken before: the retail client then drops it and
        /// says nothing.
        /// A script's uses wait their turn instead.
        /// retail: ItemHolder::UseObject, m_timeLastUsed
        /// </summary>
        public bool TryTakeUse()
        {
            lock (gate)
            {
                var now = timeProvider.GetElapsedTime(startTimestamp);
                if (lastTaken is TimeSpan last && last + leastBetweenUses > now)
                    return false;

                lastTaken = now;
                return true;
            }
        }

        /// <summary>
        /// Why the retail client wouldn't use or move anything just now, or null.
        /// retail: ACCWeenieObject::IsPlayerReadyToMakeInventoryRequest
        /// </summary>
        public string WhyNotReady()
        {
            if (inventory.IsRequestPending)
                return "You can only move or use one item at a time";

            return combat.IsAttackInProgress ? "You cannot move or use an item while attacking" : null;
        }

        /// <summary>
        /// Inspects what the retail client does when the player double-clicks or uses an object (without sending anything yet).
        /// retail: ItemHolder::DetermineUseResult + ItemHolder::UseObject
        /// </summary>
        public RetailUsePlan InspectUse(uint objectId, uint openGroundContainerId = 0)
        {
            if (!objects.TryGet(objectId, out var item))
                return new RetailUsePlan(RetailUseAction.None, "The client doesn't know of that object.");

            if (WhyNotReady() is { } notReady)
                return new RetailUsePlan(RetailUseAction.None, notReady);

            var playerId = session.CharacterId;
            var weenie = item.Weenie;
            var isPack = ObjectTable.IsContainerObject(item);

            // Item inside an open ground container (or its sub-pack) is picked up on double-click unless it is itself a container or stuck.
            if (openGroundContainerId != 0 && !isPack && (weenie.ObjectFlags & ObjectDescriptionFlag.Stuck) == 0 && IsInsideContainer(item, openGroundContainerId))
                return new RetailUsePlan(RetailUseAction.PickUp, null);

            // Item currently worn or wielded by the player is unequipped into backpack on double-click.
            if (item.WielderId == playerId && (weenie.ObjectFlags & ObjectDescriptionFlag.Stuck) == 0 && !isPack)
                return new RetailUsePlan(RetailUseAction.Unequip, null);

            switch (DetermineUseResult(item))
            {
                case 2:
                    return new RetailUsePlan(RetailUseAction.PickUp, null);
                case 3:
                    return new RetailUsePlan(RetailUseAction.Wield, null);
                case 4:
                    return new RetailUsePlan(RetailUseAction.Wear, null);
                case 6:
                    return new RetailUsePlan(RetailUseAction.Salvage, null);
                case 7:
                    return new RetailUsePlan(RetailUseAction.BeginGame, $"The retail client begins a game when the {item.AppropriateName} is used, which isn't wired yet.");
                case 8:
                    return new RetailUsePlan(RetailUseAction.WieldLeft, null);
                case 0:
                    return new RetailUsePlan(RetailUseAction.None, $"The {item.AppropriateName} cannot be used");
            }

            if (item.WieldLocation == EquipMask.None && UseRules.LeastLimited(UseRules.UsableOf(item) & Usable.SourceMask) == Usable.Wielded)
                return new RetailUsePlan(RetailUseAction.None, $"You must wield the {item.AppropriateName} to use it");

            if ((UseRules.UsableOf(item) & Usable.TargetMask) != 0)
                return new RetailUsePlan(RetailUseAction.UseWithTarget, null);

            if ((UseRules.UsableOf(item) & Usable.No) != 0)
                return new RetailUsePlan(RetailUseAction.None, $"The {item.AppropriateName} cannot be used");

            return new RetailUsePlan(RetailUseAction.Use, null);
        }

        /// <summary>
        /// Validates whether <paramref name="objectId"/> can be used on <paramref name="targetId"/>, returning null if allowed or the retail refusal message.
        /// </summary>
        public string ValidateTarget(uint objectId, uint targetId)
        {
            if (!objects.TryGet(objectId, out var item))
                return "The client doesn't know of that object.";
            if (!objects.TryGet(targetId, out var target))
                return "The client doesn't know of the target.";
            return UseRules.WhyNotUsedOn(objects, item, target, trade.GetOwnItems());
        }

        private bool IsInsideContainer(KnownObject item, uint rootContainerId)
        {
            if (item.ContainerId == rootContainerId)
                return true;
            return item.ContainerId != 0 && objects.TryGet(item.ContainerId, out var pack) && pack.ContainerId == rootContainerId;
        }

        /// <summary>
        /// Counts an action sent elsewhere that the server ends with the same answer as a use.
        /// retail: ClientUISystem::IncrementBusyCount
        /// </summary>
        internal void ExpectDone()
        {
            lock (gate)
                pending.Add(new Request());
        }

        /// <summary>
        /// Takes the server's answers.
        /// </summary>
        internal void Process(ArrivedMessage message)
        {
            if (message.TryReadEvent(out GameEventWeenieError reported))
                Note(reported.Error);
            else if (message.TryReadEvent(out GameEventWeenieErrorWithString reportedWithText) && IsRefusalOfMagic((WeenieError)reportedWithText.Error))
                Note((WeenieError)reportedWithText.Error);
            else if (message.TryReadEvent(out GameEventUseDone done))
                Answer(done.Error);
            else if ((GameMessageOpcode)message.Opcode == GameMessageOpcode.PlayerTeleport)
                LeaveBehind();
        }

        /// <summary>
        /// Sends a spell cast, and waits for the server's answer.
        /// </summary>
        internal Task<UseResult> CastAsync<T>(T action, CancellationToken cancellationToken) where T : IGameAction<T>
        {
            return SendAsync(action, new Request { IsCast = true }, cancellationToken);
        }

        /// <summary>
        /// Sends a purchase or a sale, and waits for the server's answer.
        /// retail: gmVendorUI::SendShopEvent, which counts it with the uses (ClientUISystem::IncrementBusyCount)
        /// </summary>
        internal Task<UseResult> SendShopRequestAsync<T>(T action, CancellationToken cancellationToken) where T : IGameAction<T>
        {
            return SendAsync(action, new Request(), cancellationToken);
        }

        /// <summary>
        /// Keeps an error the server reports for the request it is about.
        /// </summary>
        private void Note(WeenieError error)
        {
            lock (gate)
            {
                if (pending.Count > 0)
                    pending[error == WeenieError.YoureTooBusy ? pending.Count - 1 : 0].Error = error;
            }
        }

        private void LeaveBehind()
        {
            lock (gate)
            {
                foreach (var request in pending)
                    request.IsLeftBehind = true;
            }
        }

        private void Answer(WeenieError error)
        {
            Request answered;

            lock (gate)
            {
                if (pending.Count == 0)
                    return;

                var last = pending[^1];
                answered = error == WeenieError.YoureTooBusy || last.Error == WeenieError.YoureTooBusy ? last : pending[0];
                pending.Remove(answered);
            }

            // In the retail captures the answer to a cast never has an error in it: what went wrong was reported just before.
            // So was a use's being refused because the character was busy with the last one, or can't use the magic of the item.
            // ACE puts most of a cast's errors in the answer.
            var reported = error == WeenieError.None && answered.Error != WeenieError.None
                && (answered.IsCast || answered.Error == WeenieError.YoureTooBusy || IsRefusalOfMagic(answered.Error));
            if (reported)
                error = answered.Error;

            answered.Answer.TrySetResult(new UseResult(true, error, null) { Reported = reported });
        }

        /// <summary>
        /// Whether an error says that the character doesn't have what the magic of an item takes.
        /// </summary>
        private static bool IsRefusalOfMagic(WeenieError error)
        {
            switch (error)
            {
                case WeenieError.YourArcaneLoreIsTooLowToUseMagic:
                case WeenieError.YourAllegianceRankIsTooLowToUseMagic:
                case (WeenieError)WeenieErrorWithString.Your_IsTooLowToUseItemMagic:
                case (WeenieError)WeenieErrorWithString.YouMustBe_ToUseItemMagic:
                case (WeenieError)WeenieErrorWithString.YouMustSpecialize_ToUseItemMagic:
                    return true;

                default:
                    return false;
            }
        }

        /// <summary>
        /// Forgets the uses that belong to a world session that is over.
        /// </summary>
        internal void Reset()
        {
            Request[] abandoned;

            lock (gate)
            {
                abandoned = pending.ToArray();
                pending.Clear();
            }

            foreach (var request in abandoned)
                request.Answer.TrySetCanceled();
        }

        /// <summary>
        /// retail: CPlayerSystem::UsingItem, ClientTradeSystem::AttemptToOpenTradeNegotiations
        /// </summary>
        private async Task<UseResult> TradeWithAsync(uint playerId, CancellationToken cancellationToken)
        {
            if (combat.Mode != CombatMode.NonCombat)
                return UseResult.Declined("You need to be in peace mode to trade.");

            return await trade.OpenAsync(playerId, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Waits until 0.2 s after the last use. Each caller takes the next turn, so two uses asked for at once go out that far apart.
        /// </summary>
        private async Task WaitForTurnAsync(CancellationToken cancellationToken)
        {
            TimeSpan wait;

            lock (gate)
            {
                var now = timeProvider.GetElapsedTime(startTimestamp);
                var turnAt = lastUse is TimeSpan last && last + leastBetweenUses > now ? last + leastBetweenUses : now;

                lastUse = turnAt;
                wait = turnAt - now;
            }

            if (wait > TimeSpan.Zero)
                await Task.Delay(wait, timeProvider, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Why the retail client wouldn't ask the server to use a thing just now, whatever it is used on, or null.
        /// retail: ItemHolder::UseObject, ACCWeenieObject::IsPlayerReadyToMakeInventoryRequest
        /// </summary>
        /// <param name="isDoubleClick">Whether what a double-click on it would do counts.</param>
        private string WhyNotUsedNow(KnownObject item, bool isDoubleClick = true)
        {
            if (WhyNotReady() is { } notReady)
                return notReady;

            switch (isDoubleClick ? DetermineUseResult(item) : 1)
            {
                case 2:
                    return $"The retail client puts the {item.AppropriateName} in the pack when it is used: move it there instead.";

                case 3:
                case 4:
                case 8:
                    return $"The retail client puts the {item.AppropriateName} on when it is used: equip it instead.";

                case 6:
                    return $"The retail client opens its salvaging panel when the {item.AppropriateName} is used: salvage the items with it instead.";

                case 7:
                    return $"The retail client begins a game when the {item.AppropriateName} is used, which this client can't play.";
            }

            if (IsTraded(item))
                return $"You cannot use the {item.AppropriateName} because you are trading it";

            if (item.WieldLocation == EquipMask.None && UseRules.LeastLimited(UseRules.UsableOf(item) & Usable.SourceMask) == Usable.Wielded)
                return $"You must wield the {item.AppropriateName} to use it";

            return null;
        }

        /// <summary>
        /// What the retail client does when its player uses a thing: 0 nothing, 1 uses it, 2 puts it in the pack, 3 wields it, 4 wears it,
        /// 5 trades with another player, 6 opens the salvaging panel, 7 begins a game, 8 wields it in the left hand.
        /// For 8 the retail client also uses the thing, if it can be used. Here it is only put on, like 3.
        /// retail: ItemHolder::DetermineUseResult
        /// </summary>
        private int DetermineUseResult(KnownObject item)
        {
            var playerId = session.CharacterId;
            var weenie = item.Weenie;
            var valid = weenie.ValidLocations ?? EquipMask.None;

            // Something loose in the world, in the container that is open, or on the character.
            var isWithinReach = item.ContainerId == 0 && (weenie.ObjectFlags & ObjectDescriptionFlag.Stuck) == 0 || container.IsGround(item.ContainerId);
            if (isWithinReach && (item.WielderId == 0 || item.WielderId == playerId) && (!item.IsContainer || spells?.IsComponentPack(weenie.ClassId) == true))
                return 2;

            if (UseRules.IsOwnedByPlayer(objects, item))
            {
                var isForTheHand = (weenie.CombatUse ?? CombatUse.None) != CombatUse.None || (weenie.Type & ItemType.Caster) != 0 || (weenie.ObjectFlags & ObjectDescriptionFlag.WieldOnUse) != 0;
                if (isForTheHand && item.WielderId != playerId)
                    return (weenie.ObjectFlags & ObjectDescriptionFlag.WieldLeft) != 0 ? 8 : 3;

                if (GoesWhereNothingIs(valid, item.WieldLocation, Armor) || GoesWhereNothingIs(valid, item.WieldLocation, Clothing)
                    || GoesWhereNothingIs(valid, item.WieldLocation, Jewelry))
                    return 4;

                if ((weenie.Type & ItemType.TinkeringTool) != 0)
                    return 6;
            }
            else if ((weenie.Type & ItemType.Gameboard) != 0)
            {
                return 7;
            }

            if ((UseRules.UsableOf(item) & Usable.No) == 0)
                return 1;

            return (weenie.ObjectFlags & ObjectDescriptionFlag.Player) != 0 && item.Id != playerId ? 5 : 0;
        }

        private static bool GoesWhereNothingIs(EquipMask valid, EquipMask location, EquipMask places)
        {
            return (valid & places) != 0 && (location & places) == 0;
        }

        /// <summary>
        /// Whether the character offers a thing in its trade.
        /// </summary>
        private bool IsTraded(KnownObject thing)
        {
            return Array.IndexOf(trade.GetOwnItems(), thing.Id) >= 0;
        }

        /// <param name="sent">What to do as soon as it has gone out, or null.</param>
        private async Task<UseResult> SendAsync<T>(T action, Request request, CancellationToken cancellationToken, Action sent = null) where T : IGameAction<T>
        {
            lock (gate)
                pending.Add(request);

            try
            {
                session.SendAction(action);
                sent?.Invoke();
                return await request.Answer.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                // A use that wasn't sent, or is given up on, has no answer to wait for. Left here it would take the answer to the next.
                lock (gate)
                    pending.Remove(request);

                throw;
            }
        }
    }
}
