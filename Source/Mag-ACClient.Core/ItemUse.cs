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
        private readonly TimeProvider timeProvider;
        private readonly long startTimestamp;
        private readonly Lock gate = new Lock();

        // What the server hasn't answered, oldest first. The retail client keeps only how many: ClientUISystem::m_cBusy
        private readonly List<Request> pending = new List<Request>();

        private TimeSpan? lastUse;

        internal ItemUse(ClientSession session, ObjectTable objects, Inventory inventory, Combat combat, GroundContainer container, Trade trade, TimeProvider timeProvider)
        {
            this.session = session;
            this.objects = objects;
            this.inventory = inventory;
            this.combat = combat;
            this.container = container;
            this.trade = trade;
            this.timeProvider = timeProvider;
            startTimestamp = timeProvider.GetTimestamp();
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

            if ((UsableOf(item) & Usable.TargetMask) != 0)
                return UseResult.Declined($"Choose a target for the {item.Name}");

            if ((UsableOf(item) & Usable.No) != 0)
                return UseResult.Declined($"The {item.Name} cannot be used");

            // retail: CPlayerSystem::UsingItem, which comes after the use has gone out.
            Action sent = item.IsContainer && !IsOwnedByPlayer(item) ? () => container.OnUsed(item) : null;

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
            if ((UsableOf(item) & Usable.TargetMask) == 0)
                return UseResult.Declined($"The {item.Name} isn't used on a target.");

            problem = WhyNotUsedOn(item, target);
            if (problem != null)
                return UseResult.Declined(problem);

            // The retail client won't drain a retained item with a mana stone that is empty. Whether a stone is empty is in how it glows, which
            // this client doesn't follow once the stone is created, so that is left to the server.
            return await SendAsync(new GameActionUseWithTarget(objectId, targetId), new Request(), cancellationToken).ConfigureAwait(false);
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

        public bool IsBusy
        {
            get
            {
                lock (gate)
                    return pending.Count > 0;
            }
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
        /// Inspects what the retail client does when the player double-clicks or uses an object (without sending anything yet).
        /// retail: ItemHolder::DetermineUseResult + ItemHolder::UseObject
        /// </summary>
        public RetailUsePlan InspectUse(uint objectId, uint openGroundContainerId = 0)
        {
            if (!objects.TryGet(objectId, out var item))
                return new RetailUsePlan(RetailUseAction.None, "The client doesn't know of that object.");

            if (inventory.IsRequestPending)
                return new RetailUsePlan(RetailUseAction.None, "You can only move or use one item at a time");

            if (combat.IsAttackInProgress)
                return new RetailUsePlan(RetailUseAction.None, "You cannot move or use an item while attacking");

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
                    return new RetailUsePlan(RetailUseAction.BeginGame, $"The retail client begins a game when the {item.Name} is used, which isn't wired yet.");
                case 8:
                    return new RetailUsePlan(RetailUseAction.WieldLeft, null);
                case 0:
                    return new RetailUsePlan(RetailUseAction.None, $"The {item.Name} cannot be used");
            }

            if (item.WieldLocation == EquipMask.None && LeastLimited(UsableOf(item) & Usable.SourceMask) == Usable.Wielded)
                return new RetailUsePlan(RetailUseAction.None, $"You must wield the {item.Name} to use it");

            if ((UsableOf(item) & Usable.TargetMask) != 0)
                return new RetailUsePlan(RetailUseAction.UseWithTarget, null);

            if ((UsableOf(item) & Usable.No) != 0)
                return new RetailUsePlan(RetailUseAction.None, $"The {item.Name} cannot be used");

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
            return WhyNotUsedOn(item, target);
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
            else if (message.TryReadEvent(out GameEventUseDone done))
                Answer(done.Error);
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
            // ACE puts most of a cast's errors in the answer.
            var reported = answered.IsCast && error == WeenieError.None && answered.Error != WeenieError.None;
            if (reported)
                error = answered.Error;

            answered.Answer.TrySetResult(new UseResult(true, error, null) { Reported = reported });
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
        private string WhyNotUsedNow(KnownObject item)
        {
            if (inventory.IsRequestPending)
                return "You can only move or use one item at a time";

            if (combat.IsAttackInProgress)
                return "You cannot move or use an item while attacking";

            switch (DetermineUseResult(item))
            {
                case 2:
                    return $"The retail client puts the {item.Name} in the pack when it is used: move it there instead.";

                case 3:
                case 4:
                case 8:
                    return $"The retail client puts the {item.Name} on when it is used: equip it instead.";

                case 6:
                    return $"The retail client opens its salvaging panel when the {item.Name} is used: salvage the items with it instead.";

                case 7:
                    return $"The retail client begins a game when the {item.Name} is used, which this client can't play.";
            }

            if (IsTraded(item))
                return $"You cannot use the {item.Name} because you are trading it";

            if (item.WieldLocation == EquipMask.None && LeastLimited(UsableOf(item) & Usable.SourceMask) == Usable.Wielded)
                return $"You must wield the {item.Name} to use it";

            return null;
        }

        /// <summary>
        /// What the retail client does when its player uses a thing: 0 nothing, 1 uses it, 2 puts it in the pack, 3 wields it, 4 wears it,
        /// 5 trades with another player, 6 opens the salvaging panel, 7 begins a game, 8 wields it in the left hand.
        /// What isn't here is a pack of spell components, which it tells from other packs by the dat files.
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
            if (isWithinReach && (item.WielderId == 0 || item.WielderId == playerId) && !item.IsContainer)
                return 2;

            if (IsOwnedByPlayer(item))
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

            if ((UsableOf(item) & Usable.No) == 0)
                return 1;

            return (weenie.ObjectFlags & ObjectDescriptionFlag.Player) != 0 && item.Id != playerId ? 5 : 0;
        }

        private static bool GoesWhereNothingIs(EquipMask valid, EquipMask location, EquipMask places)
        {
            return (valid & places) != 0 && (location & places) == 0;
        }

        /// <summary>
        /// Why the retail client wouldn't ask the server to use a thing on a target, or null.
        /// retail: ItemHolder::TargetCompatibleWithObject
        /// </summary>
        private string WhyNotUsedOn(KnownObject item, KnownObject target)
        {
            var uses = UsableOf(item) & Usable.SourceMask;
            var targetUses = (Usable)((uint)(UsableOf(item) & Usable.TargetMask) >> 16);

            if (!IsOwnedByPlayer(item))
            {
                switch (LeastLimited(uses))
                {
                    case Usable.Contained:
                        return $"You must own the {item.Name} to use it";

                    case Usable.Wielded:
                        return $"You must wield the {item.Name} to use it";
                }
            }

            if (IsTraded(target))
                return $"You can't use the {item.Name} on an item you are trading";

            // The character is its own, so these are about something else.
            if (!IsOwnedByPlayer(target))
            {
                switch (LeastLimited(targetUses))
                {
                    case Usable.Contained:
                        return $"You can't use the {item.Name} on what you don't own";

                    case Usable.Wielded:
                        return $"You can't use the {item.Name} on what you aren't wielding";
                }
            }

            if (target.Id == session.CharacterId && (targetUses & Usable.Self) == 0)
                return $"Cannot use the {item.Name} on yourself";

            if ((target.Weenie.Type & (item.Weenie.TargetType ?? ItemType.None)) == 0)
                return $"Cannot use the {item.Name} with the {target.Name}";

            return null;
        }

        /// <summary>
        /// How a thing may be used, which the server leaves out when it has nothing to say about it.
        /// </summary>
        private static Usable UsableOf(KnownObject item)
        {
            return item.Weenie.Usable ?? Usable.Undef;
        }

        /// <summary>
        /// The widest of the ways a thing may be used or used on: from afar, in view, carried, wielded.
        /// retail: ItemUses::GetLeastLimitedSourceUse, ItemUses::GetLeastLimitedTargetUse
        /// </summary>
        private static Usable LeastLimited(Usable uses)
        {
            if ((uses & Usable.Remote) != 0)
                return Usable.Remote;

            if ((uses & Usable.Viewed) != 0)
                return Usable.Viewed;

            if ((uses & Usable.Contained) != 0)
                return Usable.Contained;

            if ((uses & Usable.Wielded) != 0)
                return Usable.Wielded;

            return uses & Usable.Self;
        }

        /// <summary>
        /// Whether the character offers a thing in its trade.
        /// </summary>
        private bool IsTraded(KnownObject thing)
        {
            return Array.IndexOf(trade.GetOwnItems(), thing.Id) >= 0;
        }

        /// <summary>
        /// Whether a thing is the character, or on it: in its pack or a side pack, or worn.
        /// retail: ACCWeenieObject::IsOwnedByPlayer
        /// </summary>
        private bool IsOwnedByPlayer(KnownObject thing)
        {
            var playerId = session.CharacterId;

            if (thing.Id == playerId || thing.ContainerId == playerId || thing.WielderId == playerId)
                return true;

            return thing.ContainerId != 0 && objects.TryGet(thing.ContainerId, out var pack) && pack.ContainerId == playerId;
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
