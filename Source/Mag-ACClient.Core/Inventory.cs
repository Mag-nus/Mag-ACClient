using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using ACE.Entity.Enum;
using ACE.Networking.Client;
using ACE.Networking.Client.Messages;
using ACE.Networking.Common.GameAction;
using ACE.Networking.Common.GameEvent;
using ACE.Networking.Common.GameMessages;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// Moves the character's items: into a pack, onto the character, onto the ground.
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
        private readonly Lock gate = new Lock();

        private uint pendingItem;
        private TaskCompletionSource<InventoryResult> pending;

        internal Inventory(ClientSession session, ObjectTable objects)
        {
            this.session = session;
            this.objects = objects;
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
        /// It is how an item on the ground is picked up, and how one that is worn or wielded is taken off.
        /// retail: ACCWeenieObject::UIAttemptPutInContainer
        /// </summary>
        /// <param name="slot">Where in the container, counting from 0.</param>
        public Task<InventoryResult> PutInContainerAsync(uint itemId, uint containerId, uint slot = 0)
        {
            return RequestAsync(itemId, GameActionType.PutItemInContainer, InventoryMessages.PutItemInContainer(itemId, containerId, slot));
        }

        /// <summary>
        /// Picks an item up into the character's main pack.
        /// </summary>
        public Task<InventoryResult> PickUpAsync(uint itemId)
        {
            return PutInContainerAsync(itemId, session.CharacterId);
        }

        /// <summary>
        /// Wears or wields an item.
        /// retail: ACCWeenieObject::UIAttemptWield
        /// </summary>
        /// <param name="location">Where on the character.</param>
        public Task<InventoryResult> WieldAsync(uint itemId, EquipMask location)
        {
            return RequestAsync(itemId, GameActionType.GetAndWieldItem, InventoryMessages.GetAndWieldItem(itemId, location));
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
                if (!objects.TryGet(itemId, out var item) || !IsCarried(item, playerId))
                    return EquipResult.Declined("The character doesn't carry that.");

                if (item.WielderId == playerId)
                    return EquipResult.Declined($"The {item.Name} is already being worn");

                var valid = item.Weenie.ValidLocations;
                var wielded = objects.GetWielded(playerId);

                // retail: anything with a use in combat, a caster, or an item marked to be wielded when used goes to the hand.
                var isForTheHand = item.Weenie.CombatUse != CombatUse.None || (item.Weenie.Type & ItemType.Caster) != 0 ||
                    (item.Weenie.ObjectFlags & ObjectDescriptionFlag.WieldOnUse) != 0;

                if (!isForTheHand)
                {
                    if ((valid & WornInLayers) == 0)
                        return EquipResult.Declined($"This client doesn't put on the {item.Name} yet: only clothing, armor and weapons.");

                    // retail: nothing may be worn over the same layer of the same part of the body.
                    foreach (var worn in wielded)
                    {
                        if ((worn.WieldLocation & WornInLayers) != 0 && (worn.Weenie.Priority & item.Weenie.Priority) != 0)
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
        /// Takes off something the character wears or wields, into its main pack, as the retail client does when its player uses the item.
        /// retail: CPlayerSystem::PlaceInBackpack
        /// </summary>
        public async Task<EquipResult> UnequipAsync(uint itemId)
        {
            var playerId = session.CharacterId;

            if (!objects.TryGet(itemId, out var item) || item.WielderId != playerId)
                return EquipResult.Declined("The character isn't wearing or wielding that.");

            return EquipResult.From(await PutInContainerAsync(itemId, playerId).ConfigureAwait(false));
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

            // A launcher that takes ammunition, a two-handed weapon and a caster leave no hand for a shield.
            var needsBothHands = weapon.Weenie.CombatUse == CombatUse.Missile && weapon.Weenie.AmmoType != 0 || weapon.Weenie.CombatUse == CombatUse.TwoHanded ||
                (weapon.Weenie.Type & ItemType.Caster) != 0;

            if (shield != null && needsBothHands)
                return shield;

            if (ammunition != null && weapon.Weenie.AmmoType != 0 && ammunition.Weenie.AmmoType != weapon.Weenie.AmmoType)
                return ammunition;

            return null;
        }

        /// <summary>
        /// Whether the character has the item on it: in its pack or a side pack, or worn.
        /// </summary>
        private bool IsCarried(KnownObject item, uint playerId)
        {
            if (item.ContainerId == playerId || item.WielderId == playerId)
                return true;

            return item.ContainerId != 0 && objects.TryGet(item.ContainerId, out var pack) && pack.ContainerId == playerId;
        }

        /// <summary>
        /// Drops an item on the ground.
        /// retail: ACCWeenieObject::UIAttemptPutIn3D
        /// </summary>
        public Task<InventoryResult> DropAsync(uint itemId)
        {
            return RequestAsync(itemId, GameActionType.DropItem, InventoryMessages.DropItem(itemId));
        }

        /// <summary>
        /// Takes the server's answers.
        /// </summary>
        internal void Process(InboundMessage message)
        {
            var data = message.Data.Span;
            if (data.Length < 8)
                return;

            switch ((GameMessageOpcode)message.Opcode)
            {
                // retail: ACCWeenieObject::Remove
                case GameMessageOpcode.InventoryRemoveObject:
                    Complete(BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(4)), new InventoryResult(InventoryOutcome.Moved, WeenieError.None));
                    break;

                // An item put on a stack of its kind isn't moved: the server changes the stacks' sizes.
                // retail: ACCWeenieObject::ServerSaysSetStackSize
                case GameMessageOpcode.SetStackSize:
                    if (StackSizeUpdate.TryParse(data, out var stack))
                        Complete(stack.ItemId, new InventoryResult(InventoryOutcome.Moved, WeenieError.None));

                    break;

                case GameMessageOpcode.GameEvent:
                    if (data.Length < 20)
                        return;

                    // The opcode, the character, the event's number, which event it is, then the item.
                    var type = (GameEventType)BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(12));
                    var itemId = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(16));

                    // retail: ACCWeenieObject::ServerSaysMoveItem ends the request if it was for this item.
                    if (ItemMove.IsItemMove(type))
                        Complete(itemId, new InventoryResult(InventoryOutcome.Moved, WeenieError.None));
                    else if (type == GameEventType.InventoryServerSaveFailed && ItemMoveFailed.TryParse(data, out var failed))
                        Fail(failed.Error);

                    break;
            }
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

        private Task<InventoryResult> RequestAsync(uint itemId, GameActionType action, byte[] arguments)
        {
            TaskCompletionSource<InventoryResult> request;

            lock (gate)
            {
                if (pending != null)
                    return Task.FromResult(new InventoryResult(InventoryOutcome.Busy, WeenieError.None));

                request = pending = new TaskCompletionSource<InventoryResult>(async);
                pendingItem = itemId;
            }

            try
            {
                session.SendGameAction(action, arguments);
            }
            catch
            {
                Reset();
                throw;
            }

            return request.Task;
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

        /// <summary>
        /// The server's refusal is taken to be about the request in hand, whichever item it names.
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
            }

            answered?.TrySetResult(new InventoryResult(InventoryOutcome.Refused, error));
        }
    }
}
