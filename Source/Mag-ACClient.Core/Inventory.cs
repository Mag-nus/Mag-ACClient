using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using ACE.Entity.Enum;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameActions;
using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.GameMessages;
using Mag_ACClient.Core.Networking;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// Moves the character's items: into a pack, onto the character, onto the ground, to someone else.
    /// Where the items are is in <see cref="GameClient.Objects"/>, which follows the server's word and not the request.<para />
    /// Like the retail client, it makes one request at a time, and waits for the server to say the item has moved or that it won't move it.
    /// The retail client never gives up on an answer, and neither does this: a request the server never answers stays in the way until the
    /// character leaves the world.
    /// retail: ACCWeenieObject::IsPlayerReadyToMakeInventoryRequest, ACCWeenieObject::RecordRequest
    /// </summary>
    public sealed class Inventory
    {
        private static readonly TaskCreationOptions async = TaskCreationOptions.RunContinuationsAsynchronously;

        // The places a weapon is held: melee, missile, held and two-handed. retail: CInvSlotModule's weaponReadySlot
        private const EquipMask WeaponSlot = (EquipMask)0x3500000;

        // Clothing, armor and a cloak, which are worn in layers. retail: CPlayerSystem::AutoWearIsLegal
        private const EquipMask WornInLayers = (EquipMask)0x8007FFF;

        // How many things in the way the client will put in the pack for one item: a weapon, then a shield or the ammunition.
        private const int MostUnblocking = 3;

        private readonly ClientSession session;
        private readonly ObjectTable objects;
        private readonly CharacterState character;
        private readonly Combat combat;
        private readonly Trade trade;
        private readonly Lock gate = new Lock();

        private uint pendingItem;
        private TaskCompletionSource<InventoryResult> pending;

        // The last error the server reported while the request was waiting for its answer.
        private WeenieError reportedError;

        internal Inventory(ClientSession session, ObjectTable objects, CharacterState character, Combat combat, Trade trade)
        {
            this.session = session;
            this.objects = objects;
            this.character = character;
            this.combat = combat;
            this.trade = trade;
        }

        /// <summary>
        /// Whether a request is waiting for the server's answer, so that another would be refused.
        /// </summary>
        public bool IsRequestPending
        {
            get
            {
                lock (gate)
                    return pending != null;
            }
        }

        /// <summary>
        /// Puts an item in a container: the character's main pack, by the character's ID, or a side pack.
        /// retail: ACCWeenieObject::UIAttemptPutInContainer
        /// </summary>
        /// <param name="slot">Where in the container, counting from 0.</param>
        public Task<InventoryResult> PutInContainerAsync(uint itemId, uint containerId, uint slot = 0)
        {
            return RequestAsync(itemId, new GameActionPutItemInContainer(itemId, containerId, (int)slot));
        }

        /// <summary>
        /// Takes an item that isn't in the character's packs into them, as the retail client does when its player double-clicks it: one on the
        /// ground, or in the container that is open (<see cref="GroundContainer"/>).
        /// It goes on a stack of its kind that has room for all of it, and otherwise in the main pack, or in a side pack when that is full.
        /// retail: CPlayerSystem::PlaceInBackpack, ItemHolder::AttemptToPlaceInContainer
        /// </summary>
        public async Task<EquipResult> PickUpAsync(uint itemId)
        {
            // retail: ACCWeenieObject::IsPlayerReadyToMakeInventoryRequest
            if (combat.IsAttackInProgress)
                return EquipResult.Declined("You cannot move or use an item while attacking");

            if (!objects.TryGet(itemId, out var item))
                return EquipResult.Declined("The client doesn't know of that object.");

            var player = objects.Player;
            if (player == null)
                return EquipResult.Declined("The character isn't in the world yet.");

            if (item.WielderId != player.Id && PackRules.IsCarried(objects, item, player.Id))
                return EquipResult.Declined($"The {item.Name} is in the character's packs already.");

            var problem = PackRules.WhyNotPlaced(item, player.Id);
            if (problem != null)
                return EquipResult.Declined(problem);

            if (PackRules.FindStack(objects, player, item, trade.GetOwnItems()) is KnownObject stack)
                return EquipResult.From(await RequestAsync(itemId, new GameActionStackableMerge(itemId, stack.Id, (int)Math.Max(1, item.StackSize))).ConfigureAwait(false));

            if (PackRules.FindPack(objects, player, item) is KnownObject pack)
                return EquipResult.From(await PutInContainerAsync(itemId, pack.Id).ConfigureAwait(false));

            return EquipResult.Declined(item.IsContainer ? $"{player.Name} can carry no more containers!" : $"{player.Name} is completely full!");
        }

        /// <summary>
        /// Wears or wields an item.
        /// retail: ACCWeenieObject::UIAttemptWield
        /// </summary>
        /// <param name="location">Where on the character.</param>
        public Task<InventoryResult> WieldAsync(uint itemId, EquipMask location)
        {
            return RequestAsync(itemId, new GameActionGetAndWieldItem(itemId, location));
        }

        /// <summary>
        /// Wears or wields an item the character carries, as the retail client does when its player uses the item.
        /// Clothing and armor go on wherever they fit, unless something worn is in the way.
        /// A weapon goes in the hand: what is in the way of it, a weapon or a shield or ammunition of another kind, is put in the pack first, one
        /// request at a time.
        /// Jewelry, shields and ammunition aren't done yet, and nor are stacks, which the retail client merges or splits.
        /// retail: ItemHolder::DetermineUseResult, CPlayerSystem::AutoWear, CPlayerSystem::AutoWield
        /// </summary>
        public async Task<EquipResult> EquipAsync(uint itemId)
        {
            var playerId = session.CharacterId;

            for (var round = 0; ; round++)
            {
                if (!objects.TryGet(itemId, out var item) || !PackRules.IsCarried(objects, item, playerId))
                    return EquipResult.Declined("The character doesn't carry that.");

                if (item.WielderId == playerId)
                    return EquipResult.Declined($"The {item.Name} is already being worn");

                var valid = item.Weenie.ValidLocations ?? EquipMask.None;
                var wielded = objects.GetWielded(playerId);

                // retail: anything with a use in combat, a caster, or an item marked to be wielded when used goes to the hand.
                var isForTheHand = (item.Weenie.CombatUse ?? CombatUse.None) != CombatUse.None || (item.Weenie.Type & ItemType.Caster) != 0 ||
                    (item.Weenie.ObjectFlags & ObjectDescriptionFlag.WieldOnUse) != 0;

                if (!isForTheHand)
                {
                    if ((valid & WornInLayers) == 0)
                        return EquipResult.Declined($"This client doesn't put on the {item.Name} yet: only clothing, armor and weapons.");

                    // retail: nothing may be worn over the same layer of the same part of the body.
                    foreach (var worn in wielded)
                    {
                        if ((worn.WieldLocation & WornInLayers) != 0 && ((worn.Weenie.Priority ?? 0) & (item.Weenie.Priority ?? 0)) != 0)
                            return EquipResult.Declined($"You must remove your {worn.Name} to wear that");
                    }

                    // The whole of where it may go: the server works out which parts it covers.
                    return EquipResult.From(await WieldAsync(itemId, valid).ConfigureAwait(false));
                }

                var hand = valid & WeaponSlot;
                if (hand == 0)
                    return EquipResult.Declined($"This client doesn't wield the {item.Name} yet: only weapons that go in the hand.");

                var blocker = FindBlocker(item, wielded);
                if (blocker == null)
                    return EquipResult.From(await WieldAsync(itemId, hand).ConfigureAwait(false));

                if (round >= MostUnblocking)
                    return EquipResult.Declined($"The {blocker.Name} is still in the way of the {item.Name}.");

                // retail: "Moving %s to your backpack", and the wielding is tried again when the server has moved it.
                var moved = await PutInContainerAsync(blocker.Id, playerId).ConfigureAwait(false);
                if (moved.Outcome != InventoryOutcome.Moved)
                    return EquipResult.From(moved);
            }
        }

        /// <summary>
        /// Takes off something the character wears or wields, into its packs, as the retail client does when its player uses the item.
        /// retail: CPlayerSystem::PlaceInBackpack
        /// </summary>
        public async Task<EquipResult> UnequipAsync(uint itemId)
        {
            var playerId = session.CharacterId;

            if (!objects.TryGet(itemId, out var item) || item.WielderId != playerId)
                return EquipResult.Declined("The character isn't wearing or wielding that.");

            return await PickUpAsync(itemId).ConfigureAwait(false);
        }

        /// <summary>
        /// What the character wields that has to come off before a weapon can go in its hand, or null.
        /// retail: CPlayerSystem::AutoWield, ACCWeenieObject::BlocksUseOfShield
        /// </summary>
        private static KnownObject FindBlocker(KnownObject weapon, List<KnownObject> wielded)
        {
            KnownObject shield = null;
            KnownObject ammunition = null;

            foreach (var worn in wielded)
            {
                if ((worn.WieldLocation & WeaponSlot) != 0)
                    return worn;

                if ((worn.WieldLocation & EquipMask.Shield) != 0)
                    shield = worn;
                else if ((worn.WieldLocation & EquipMask.MissileAmmo) != 0)
                    ammunition = worn;
            }

            var ammoType = weapon.Weenie.AmmoType ?? AmmoType.None;

            // A launcher that takes ammunition, a two-handed weapon and a caster leave no hand for a shield.
            var needsBothHands = weapon.Weenie.CombatUse == CombatUse.Missile && ammoType != AmmoType.None || weapon.Weenie.CombatUse == CombatUse.TwoHanded ||
                (weapon.Weenie.Type & ItemType.Caster) != 0;

            if (shield != null && needsBothHands)
                return shield;

            if (ammunition != null && ammoType != AmmoType.None && (ammunition.Weenie.AmmoType ?? AmmoType.None) != ammoType)
                return ammunition;

            return null;
        }

        /// <summary>
        /// Drops an item on the ground.
        /// retail: ACCWeenieObject::UIAttemptPutIn3D
        /// </summary>
        public Task<InventoryResult> DropAsync(uint itemId)
        {
            return RequestAsync(itemId, new GameActionDropItem(itemId));
        }

        /// <summary>
        /// Gives an item the character carries to a creature or another player, as the retail client does when its player drops the item on them.
        /// Whoever gets a stack may take fewer than it is given: many of the game's own characters take one.
        /// Giving to a vendor isn't here, because the retail client sells to one instead.
        /// retail: ItemHolder::AttemptPlaceIn3D, ACCWeenieObject::UIAttemptGive
        /// </summary>
        /// <param name="amount">How many of a stack, or null for all of it.</param>
        public async Task<EquipResult> GiveAsync(uint itemId, uint targetId, int? amount = null)
        {
            var playerId = session.CharacterId;

            // retail: ACCWeenieObject::IsPlayerReadyToMakeInventoryRequest
            if (combat.IsAttackInProgress)
                return EquipResult.Declined("You cannot move or use an item while attacking");

            if (!objects.TryGet(itemId, out var item))
                return EquipResult.Declined("The client doesn't know of that object.");

            if (targetId == playerId)
                return EquipResult.Declined($"The retail client puts the {item.Name} in the main pack when it is given to the character itself: move it there instead.");

            if (!PackRules.IsCarried(objects, item, playerId))
                return EquipResult.Declined($"You must first pick up the {item.Name}");

            if (Array.IndexOf(trade.GetOwnItems(), itemId) >= 0)
                return EquipResult.Declined($"You are trading the {item.Name}, it cannot be dropped");

            if (!objects.TryGet(targetId, out var target))
                return EquipResult.Declined("The client doesn't know of the target.");

            var problem = WhyNotGivenTo(item, target);
            if (problem != null)
                return EquipResult.Declined(problem);

            // retail: ItemHolder::GetObjectSplitSize. Something that doesn't stack counts as one.
            var most = (int)Math.Max(1, item.StackSize);
            if (amount < 1 || amount > most)
                return EquipResult.Declined($"The character can't give {amount} of the {item.Name}: there are {most} in the stack.");

            return EquipResult.From(await RequestAsync(itemId, new GameActionGiveObjectRequest(targetId, itemId, amount ?? most)).ConfigureAwait(false));
        }

        /// <summary>
        /// Why the retail client wouldn't give an item to someone, or null.
        /// </summary>
        private string WhyNotGivenTo(KnownObject item, KnownObject target)
        {
            if ((target.Weenie.ObjectFlags & ObjectDescriptionFlag.Vendor) != 0)
                return $"The retail client sells the {item.Name} when it is given to a vendor: sell it there instead.";

            if ((target.Weenie.ObjectFlags & ObjectDescriptionFlag.Player) != 0 && character.HasOption(CharacterOptions1.DragItemOnPlayerOpensSecureTrade))
                return $"The retail client offers the {item.Name} in a trade while the option DragItemOnPlayerOpensSecureTrade is on, which this client doesn't do yet.";

            if (target.Weenie.Type != ItemType.Creature)
                return $"Cannot give {item.Name} to {target.Name}";

            return null;
        }

        /// <summary>
        /// Takes the server's answers.
        /// </summary>
        internal void Process(ArrivedMessage message)
        {
            switch ((GameMessageOpcode)message.Opcode)
            {
                // retail: ACCWeenieObject::Remove
                case GameMessageOpcode.InventoryRemoveObject:
                    if (message.TryRead(out GameMessageInventoryRemoveObject removed))
                        Complete(removed.ObjectId, new InventoryResult(InventoryOutcome.Moved, WeenieError.None));

                    break;

                // An item put on a stack of its kind isn't moved: the server changes the stacks' sizes.
                // retail: ACCWeenieObject::ServerSaysSetStackSize
                case GameMessageOpcode.SetStackSize:
                    if (message.TryRead(out GameMessageSetStackSize stack))
                        Complete(stack.ObjectId, new InventoryResult(InventoryOutcome.Moved, WeenieError.None));

                    break;

                // retail: ACCWeenieObject::ServerSaysMoveItem ends the request if it was for this item.
                case GameMessageOpcode.GameEvent:
                    if (ItemMove.TryRead(message, out var move))
                        Complete(move.ItemId, new InventoryResult(InventoryOutcome.Moved, WeenieError.None));
                    else if (message.TryReadEvent(out GameEventInventoryServerSaveFailed failed))
                        Fail(failed.Error);
                    else if (message.EventType() == GameEventType.ApproachVendor)
                        Complete(message.FirstEventField(), new InventoryResult(InventoryOutcome.Moved, WeenieError.None));
                    else if (message.TryReadEvent(out GameEventWeenieError reported))
                        Note(reported.Error);
                    else if (message.TryReadEvent(out GameEventWeenieErrorWithString reportedWithText))
                        Note((WeenieError)reportedWithText.Error);

                    break;
            }
        }

        /// <summary>
        /// Counts a purchase or a sale as the one request there can be. The server answers it with what the vendor now has, or refuses it as it
        /// refuses to move an item.
        /// retail: ACCWeenieObject::RecordRequest with the vendor and IR_SHOP_EVENT, gmVendorUI::OpenVendor
        /// </summary>
        /// <param name="answer">Done when the server has answered.</param>
        /// <returns>False when another request is waiting for its answer.</returns>
        internal bool TryBeginShopRequest(uint vendorId, out Task<InventoryResult> answer)
        {
            var request = TryBegin(vendorId);
            answer = request?.Task;
            return request != null;
        }

        /// <summary>
        /// Completes when no request is waiting for the server's answer.
        /// </summary>
        internal async Task WhenIdleAsync(CancellationToken cancellationToken)
        {
            Task request;

            lock (gate)
                request = pending?.Task;

            if (request == null)
                return;

            await request.WaitAsync(cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            cancellationToken.ThrowIfCancellationRequested();
        }

        /// <summary>
        /// Forgets a request that belongs to a world session that is over.
        /// </summary>
        internal void Reset()
        {
            TaskCompletionSource<InventoryResult> abandoned;

            lock (gate)
            {
                abandoned = pending;
                pending = null;
                pendingItem = 0;
            }

            abandoned?.TrySetCanceled();
        }

        private Task<InventoryResult> RequestAsync<T>(uint itemId, in T action) where T : IGameAction<T>
        {
            var request = TryBegin(itemId);
            if (request == null)
                return Task.FromResult(new InventoryResult(InventoryOutcome.Busy, WeenieError.None));

            try
            {
                session.SendAction(action);
            }
            catch
            {
                Reset();
                throw;
            }

            return request.Task;
        }

        /// <summary>
        /// Begins a request, or returns null when one is waiting for its answer.
        /// </summary>
        private TaskCompletionSource<InventoryResult> TryBegin(uint objectId)
        {
            lock (gate)
            {
                if (pending != null)
                    return null;

                pending = new TaskCompletionSource<InventoryResult>(async);
                pendingItem = objectId;
                reportedError = WeenieError.None;
                return pending;
            }
        }

        private void Complete(uint itemId, InventoryResult result)
        {
            TaskCompletionSource<InventoryResult> answered;

            lock (gate)
            {
                if (pending == null || itemId != pendingItem)
                    return;

                answered = pending;
                pending = null;
                pendingItem = 0;
            }

            answered.TrySetResult(result);
        }

        private void Note(WeenieError error)
        {
            lock (gate)
                reportedError = error;
        }

        /// <summary>
        /// The server's refusal is taken to be about the request in hand, whichever item it names.
        /// ACE often gives no reason in the refusal, having reported it just before.
        /// retail: the InventoryServerSaveFailed case in the event dispatch, ACCWeenieObject::ServerSaysAttemptFailed
        /// </summary>
        private void Fail(WeenieError error)
        {
            TaskCompletionSource<InventoryResult> answered;

            lock (gate)
            {
                answered = pending;
                pending = null;
                pendingItem = 0;

                if (error == WeenieError.None)
                    error = reportedError;
            }

            answered?.TrySetResult(new InventoryResult(InventoryOutcome.Refused, error));
        }
    }
}
