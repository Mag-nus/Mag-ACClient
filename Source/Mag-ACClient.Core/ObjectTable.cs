using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Threading;

using ACE.Entity.Enum.Properties;
using ACE.Networking.Client;
using ACE.Networking.Client.Messages;
using ACE.Networking.Common.GameEvent;
using ACE.Networking.Common.GameMessages;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// The objects the server has told the client about: which exist, what they are and where.
    /// It follows the messages that create, delete and move objects, and those that say who holds an item, by the retail client's rules for
    /// which of them to act on.
    /// Each object has an instance number, which goes up when the server creates it anew under the same ID, and each message says which
    /// instance it is for.<para />
    /// It can be read from any thread.
    /// What it gives out doesn't change afterwards: a <see cref="KnownObject"/> is the object as it was at that moment.
    /// retail: SmartBox::HandleCreateObject, SmartBox::HandleDeleteObject, SmartBox::UnpackPositionEvent, SmartBox::HandleReceivedPosition,
    /// SmartBox::HandlePickupEvent, ACCWeenieObject::ServerSaysMoveItem
    /// </summary>
    public sealed class ObjectTable
    {
        /// <summary>
        /// How long a message waits for the object it is about to be created.
        /// retail: CObjectMaint::AddObjectToBeDestroyed
        /// </summary>
        private const double WaitForObject = 25.0;

        private const double SweepInterval = 5.0;

        /// <summary>
        /// How long an object is kept once it is out of view.
        /// retail: CObjectMaint::AddObjectToBeDestroyed
        /// </summary>
        private const double KeepOutOfView = 25.0;

        /// <summary>
        /// How far from the character an object in another landblock has to be for this client to take it as out of view.
        /// The retail client goes by the cells it has loaded, which this client doesn't know.
        /// Two landblocks is further off than a server tells a client about anything, so nothing is forgotten that the server still counts as known.
        /// </summary>
        private const float OutOfViewDistance = 384f;

        private struct WaitingMessage
        {
            public InboundMessage Message;
            public double Since;
        }

        private readonly Lock gate = new Lock();
        private readonly Dictionary<uint, KnownObject> objects = new Dictionary<uint, KnownObject>();
        private readonly Dictionary<uint, List<WaitingMessage>> waiting = new Dictionary<uint, List<WaitingMessage>>();
        private readonly ObjectTracking tracking;

        // When each object that is out of view was first found to be.
        private readonly Dictionary<uint, double> outOfViewSince = new Dictionary<uint, double>();

        private uint playerId;
        private double lastSweep;
        private double lastViewSweep;

        internal ObjectTable(ObjectTracking tracking)
        {
            this.tracking = tracking;
        }

        public int Count
        {
            get
            {
                lock (gate)
                {
                    return objects.Count;
                }
            }
        }

        /// <summary>
        /// The client's own character, or 0 before it has entered the world.
        /// </summary>
        public uint PlayerId
        {
            get
            {
                lock (gate)
                {
                    return playerId;
                }
            }
        }

        /// <summary>
        /// The client's own character, or null until its object has arrived.
        /// </summary>
        public KnownObject Player
        {
            get
            {
                lock (gate)
                {
                    objects.TryGetValue(playerId, out var player);
                    return player;
                }
            }
        }

        /// <summary>
        /// Messages about objects that haven't been created yet.
        /// </summary>
        internal int WaitingCount
        {
            get
            {
                lock (gate)
                {
                    var count = 0;
                    foreach (var messages in waiting.Values)
                        count += messages.Count;

                    return count;
                }
            }
        }

        public bool Contains(uint objectId)
        {
            lock (gate)
            {
                return objects.ContainsKey(objectId);
            }
        }

        public bool TryGet(uint objectId, out KnownObject known)
        {
            lock (gate)
            {
                return objects.TryGetValue(objectId, out known);
            }
        }

        /// <summary>
        /// Every object, as they are now.
        /// </summary>
        public KnownObject[] ToArray()
        {
            lock (gate)
            {
                var all = new KnownObject[objects.Count];
                objects.Values.CopyTo(all, 0);
                return all;
            }
        }

        /// <summary>
        /// The objects in a container now: a character's main pack, by the character's ID, or a side pack or a chest by its own.
        /// They come in no particular order: the order of a container's slots isn't kept.
        /// </summary>
        public List<KnownObject> GetContents(uint containerId)
        {
            var found = new List<KnownObject>();
            if (containerId == 0)
                return found;

            lock (gate)
            {
                foreach (var known in objects.Values)
                {
                    if (known.ContainerId == containerId)
                        found.Add(known);
                }
            }

            return found;
        }

        /// <summary>
        /// The objects someone wears or wields now.
        /// </summary>
        public List<KnownObject> GetWielded(uint wielderId)
        {
            var found = new List<KnownObject>();
            if (wielderId == 0)
                return found;

            lock (gate)
            {
                foreach (var known in objects.Values)
                {
                    if (known.WielderId == wielderId)
                        found.Add(known);
                }
            }

            return found;
        }

        /// <summary>
        /// Starts over for a new world session.
        /// </summary>
        internal void Reset(uint characterId)
        {
            lock (gate)
            {
                objects.Clear();
                waiting.Clear();
                outOfViewSince.Clear();
                playerId = characterId;
            }
        }

        /// <summary>
        /// Takes a message from the server, in the order the session delivers them.
        /// </summary>
        /// <param name="now">Seconds, on any clock that only moves forward.</param>
        internal void Process(InboundMessage message, double now)
        {
            if (tracking == ObjectTracking.None || message.Data.Length < 8)
                return;

            switch ((GameMessageOpcode)message.Opcode)
            {
                case GameMessageOpcode.PlayerCreate:
                case GameMessageOpcode.ObjectCreate:
                case GameMessageOpcode.ObjectDelete:
                case GameMessageOpcode.UpdatePosition:
                case GameMessageOpcode.PickupEvent:
                case GameMessageOpcode.InventoryRemoveObject:
                case GameMessageOpcode.SetStackSize:
                case GameMessageOpcode.PublicUpdateInstanceId:
                case GameMessageOpcode.Motion:
                case GameMessageOpcode.SetState:
                case GameMessageOpcode.ObjDescEvent:
                case GameMessageOpcode.ParentEvent:
                    break;

                // The opcode, the character, the event's number, then which event it is.
                case GameMessageOpcode.GameEvent:
                    if (message.Data.Length < 20 || !ItemMove.IsItemMove((GameEventType)BinaryPrimitives.ReadUInt32LittleEndian(message.Data.Span.Slice(12))))
                        return;

                    break;

                default:
                    return;
            }

            lock (gate)
            {
                Dispatch(message, now);

                if (waiting.Count > 0 && now - lastSweep >= SweepInterval)
                    DropOldWaitingMessages(now);

                if (now - lastViewSweep >= SweepInterval)
                    ForgetWhatIsOutOfView(now);
            }
        }

        /// <summary>
        /// Forgets the objects the character has left behind: those that have been out of view for as long as the retail client keeps such an
        /// object, and what they carried.
        /// Without it a character that is teleported about keeps every object it ever saw.
        /// The server forgets on the same schedule that the client knows of an object, and describes it again when it is back in view.
        /// retail: CObjectMaint::AddObjectToBeDestroyed. What counts as out of view here is this client's own rule; see OutOfViewDistance.
        /// </summary>
        internal int ForgetWhatIsOutOfView(double now)
        {
            lastViewSweep = now;

            lock (gate)
            {
                if (!objects.TryGetValue(playerId, out var player) || !player.Position.IsInWorld)
                    return 0;

                List<uint> gone = null;

                foreach (var known in objects.Values)
                {
                    // What is carried or held goes with its holder, below.
                    var isOutOfView = known.Id != playerId && known.Position.IsInWorld && known.ContainerId == 0 && known.WielderId == 0 && known.ParentId == 0 &&
                        (known.Position.Cell >> 16) != (player.Position.Cell >> 16) && WorldGeometry.GetDistance(player.Position, known.Position) > OutOfViewDistance;

                    if (!isOutOfView)
                    {
                        outOfViewSince.Remove(known.Id);
                    }
                    else if (!outOfViewSince.TryGetValue(known.Id, out var since))
                    {
                        outOfViewSince.Add(known.Id, now);
                    }
                    else if (now - since >= KeepOutOfView)
                    {
                        gone = gone ?? new List<uint>();
                        gone.Add(known.Id);
                    }
                }

                if (gone == null)
                    return 0;

                foreach (var objectId in gone)
                {
                    objects.Remove(objectId);
                    outOfViewSince.Remove(objectId);
                }

                // What a forgotten object wore, wielded or held in a pack goes with it. A pack inside a pack takes a second pass.
                var forgotten = gone.Count;
                var holders = new HashSet<uint>(gone);

                for (var pass = 0; pass < 2; pass++)
                {
                    gone.Clear();

                    foreach (var known in objects.Values)
                    {
                        var holder = known.WielderId != 0 ? known.WielderId : known.ContainerId != 0 ? known.ContainerId : known.ParentId;

                        if (holder != 0 && holders.Contains(holder))
                            gone.Add(known.Id);
                    }

                    foreach (var objectId in gone)
                    {
                        objects.Remove(objectId);
                        holders.Add(objectId);
                    }

                    forgotten += gone.Count;
                }

                return forgotten;
            }
        }

        private void Dispatch(InboundMessage message, double now)
        {
            var data = message.Data.Span;
            var objectId = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(4));
            var opcode = (GameMessageOpcode)message.Opcode;

            if (opcode == GameMessageOpcode.PlayerCreate)
            {
                playerId = objectId;
                return;
            }

            // A game event's first number is the character it is for, and the item comes later.
            if (opcode == GameMessageOpcode.GameEvent)
            {
                if (tracking == ObjectTracking.All && ItemMove.TryParse(data, out var move))
                    OnItemMoved(move);

                return;
            }

            // A property update's object comes after its one-byte sequence.
            if (opcode == GameMessageOpcode.PublicUpdateInstanceId)
            {
                if (tracking == ObjectTracking.All && PropertyUpdate.TryParse(data, out var property))
                    OnHolderChanged(property);

                return;
            }

            if (opcode == GameMessageOpcode.SetStackSize)
            {
                if (tracking == ObjectTracking.All && StackSizeUpdate.TryParse(data, out var stack))
                    OnStackChanged(stack);

                return;
            }

            // A parent update names the parent first, and is about the child.
            if (opcode == GameMessageOpcode.ParentEvent)
            {
                if (tracking == ObjectTracking.All && ParentUpdate.TryParse(data, out var parent))
                    OnAttached(parent, message, now);

                return;
            }

            if (tracking == ObjectTracking.OwnCharacter && objectId != playerId)
                return;

            switch (opcode)
            {
                case GameMessageOpcode.Motion:
                    if (MotionUpdate.TryParse(data, out var motion))
                        OnMotion(motion, message, now);
                    break;

                case GameMessageOpcode.SetState:
                    if (StateUpdate.TryParse(data, out var state))
                        OnStateChanged(state, message, now);
                    break;

                case GameMessageOpcode.ObjDescEvent:
                    if (AppearanceUpdate.TryParse(data, out var appearance))
                        OnAppearanceChanged(appearance, message, now);
                    break;

                case GameMessageOpcode.PickupEvent:
                    if (ObjectPickup.TryParse(data, out var pickup))
                        OnPickedUp(pickup, message, now);
                    break;

                // retail: the object is taken out of its container at once, and destroyed some seconds later.
                case GameMessageOpcode.InventoryRemoveObject:
                    if (objectId != playerId)
                        objects.Remove(objectId);
                    break;

                case GameMessageOpcode.ObjectCreate:
                    if (ObjectCreate.TryParse(data, out var created))
                        OnCreated(created, message, now);
                    break;

                case GameMessageOpcode.ObjectDelete:
                    if (ObjectDelete.TryParse(data, out var deleted))
                        OnDeleted(deleted, message, now);
                    break;

                case GameMessageOpcode.UpdatePosition:
                    if (PositionUpdate.TryParse(data, out var update))
                        OnMoved(update, message, now);
                    break;
            }
        }

        /// <summary>
        /// retail: SmartBox::HandleCreateObject
        /// </summary>
        private void OnCreated(ObjectCreate created, InboundMessage message, double now)
        {
            // An object that is attached to another waits for it.
            var parentId = created.Physics.ParentId;
            if (parentId != 0 && !objects.ContainsKey(parentId))
            {
                Wait(parentId, message, now);
                return;
            }

            var instance = created.Physics.Sequences.Instance;

            if (objects.TryGetValue(created.ObjectId, out var existing) && !ObjectSequences.IsNewer(existing.InstanceSequence, instance))
            {
                // The same creation described again, or an older creation than the one already known.
                if (existing.InstanceSequence == instance)
                    objects[created.ObjectId] = existing.DescribedAgain(created, created.ObjectId == playerId);

                return;
            }

            objects[created.ObjectId] = KnownObject.From(created);

            // What arrived for the object before it did.
            // retail: SmartBox::ProcessObjectNetBlobs
            if (waiting.Remove(created.ObjectId, out var messages))
            {
                foreach (var held in messages)
                    Dispatch(held.Message, held.Since);
            }
        }

        /// <summary>
        /// retail: SmartBox::HandleDeleteObject
        /// </summary>
        private void OnDeleted(ObjectDelete deleted, InboundMessage message, double now)
        {
            // retail: a delete of the player's own object is never acted on.
            if (deleted.ObjectId == playerId)
                return;

            if (!objects.TryGetValue(deleted.ObjectId, out var existing) || ObjectSequences.IsNewer(existing.InstanceSequence, deleted.InstanceSequence))
            {
                Wait(deleted.ObjectId, message, now);
                return;
            }

            // A delete of an earlier creation is ignored.
            if (existing.InstanceSequence == deleted.InstanceSequence)
                objects.Remove(deleted.ObjectId);
        }

        /// <summary>
        /// retail: SmartBox::UnpackPositionEvent, SmartBox::HandleReceivedPosition, CPhysicsObj::MoveOrTeleport
        /// </summary>
        private void OnMoved(PositionUpdate update, InboundMessage message, double now)
        {
            if (!objects.TryGetValue(update.ObjectId, out var existing) || ObjectSequences.IsNewer(existing.InstanceSequence, update.InstanceSequence))
            {
                Wait(update.ObjectId, message, now);
                return;
            }

            if (existing.InstanceSequence != update.InstanceSequence)
                return;

            // It must be newer than the last position, and not from before the object's last teleport.
            if (!ObjectSequences.IsNewer(existing.PositionSequence, update.PositionSequence) || ObjectSequences.IsNewer(update.TeleportSequence, existing.TeleportSequence))
                return;

            objects[update.ObjectId] = existing.MovedTo(update.Position, update.PositionSequence, update.TeleportSequence);
        }

        /// <summary>
        /// The object leaves the world, and stays known.
        /// retail: SmartBox::HandlePickupEvent, SmartBox::DoPickupEvent
        /// </summary>
        private void OnPickedUp(ObjectPickup pickup, InboundMessage message, double now)
        {
            if (!objects.TryGetValue(pickup.ObjectId, out var existing) || ObjectSequences.IsNewer(existing.InstanceSequence, pickup.InstanceSequence))
            {
                Wait(pickup.ObjectId, message, now);
                return;
            }

            if (existing.InstanceSequence != pickup.InstanceSequence || !ObjectSequences.IsNewer(existing.PositionSequence, pickup.PositionSequence))
                return;

            objects[pickup.ObjectId] = existing.MovedTo(default, pickup.PositionSequence, existing.TeleportSequence);
        }

        /// <summary>
        /// retail: the motion update's case in the physics dispatch, CPhysics::SetObjectMovement
        /// </summary>
        private void OnMotion(MotionUpdate update, InboundMessage message, double now)
        {
            if (!objects.TryGetValue(update.ObjectId, out var existing) || ObjectSequences.IsNewer(existing.InstanceSequence, update.InstanceSequence))
            {
                Wait(update.ObjectId, message, now);
                return;
            }

            if (existing.InstanceSequence != update.InstanceSequence)
                return;

            // What the player's own character does of itself is the client's to say: the server's word of it sets the numbers and nothing else.
            var isOwnDoing = update.IsAutonomous && update.ObjectId == playerId;
            objects[update.ObjectId] = existing.AfterMotion(update.Motion, update.MovementSequence, update.ServerControlSequence, isOwnDoing);
        }

        /// <summary>
        /// retail: SmartBox::HandleSetState, SmartBox::DoSetState
        /// </summary>
        private void OnStateChanged(StateUpdate update, InboundMessage message, double now)
        {
            if (!objects.TryGetValue(update.ObjectId, out var existing) || ObjectSequences.IsNewer(existing.InstanceSequence, update.InstanceSequence))
            {
                Wait(update.ObjectId, message, now);
                return;
            }

            if (existing.InstanceSequence == update.InstanceSequence && ObjectSequences.IsNewer(existing.StateSequence, update.StateSequence))
                objects[update.ObjectId] = existing.WithState(update.State, update.StateSequence);
        }

        /// <summary>
        /// retail: SmartBox::HandleObjDescEvent, SmartBox::UpdateVisualDesc
        /// </summary>
        private void OnAppearanceChanged(AppearanceUpdate update, InboundMessage message, double now)
        {
            if (!objects.TryGetValue(update.ObjectId, out var existing) || ObjectSequences.IsNewer(existing.InstanceSequence, update.InstanceSequence))
            {
                Wait(update.ObjectId, message, now);
                return;
            }

            if (existing.InstanceSequence == update.InstanceSequence && ObjectSequences.IsNewer(existing.AppearanceSequence, update.AppearanceSequence))
                objects[update.ObjectId] = existing.WithAppearance(update.Appearance, update.AppearanceSequence);
        }

        /// <summary>
        /// A child is attached to its parent, and so has no place of its own.
        /// The update waits for the parent, and then for the child.
        /// retail: SmartBox::HandleParentEvent, SmartBox::DoParentEvent
        /// </summary>
        private void OnAttached(ParentUpdate update, InboundMessage message, double now)
        {
            if (!objects.TryGetValue(update.ParentId, out var parent) || ObjectSequences.IsNewer(parent.InstanceSequence, update.ParentInstanceSequence))
            {
                Wait(update.ParentId, message, now);
                return;
            }

            if (!objects.TryGetValue(update.ChildId, out var child))
            {
                Wait(update.ChildId, message, now);
                return;
            }

            if (parent.InstanceSequence != update.ParentInstanceSequence || !ObjectSequences.IsNewer(child.PositionSequence, update.ChildPositionSequence))
                return;

            objects[update.ChildId] = child.AttachedTo(update.ParentId, update.Location, update.ChildPositionSequence);
        }

        /// <summary>
        /// An item is put in a container, on the player's character, or out in the world.
        /// A move of an item that isn't known does nothing here: the item says where it is when it arrives.
        /// retail: ACCWeenieObject::ServerSaysMoveItem
        /// </summary>
        private void OnItemMoved(ItemMove move)
        {
            if (!objects.TryGetValue(move.ItemId, out var existing))
                return;

            // The retail client only follows what its own character wields.
            var wielderId = existing.WielderId;
            if (move.IsWielded)
                wielderId = playerId;
            else if (wielderId == playerId)
                wielderId = 0;

            objects[move.ItemId] = existing.HeldBy(move.ContainerId, wielderId, move.Location);
        }

        /// <summary>
        /// A public update of an object's container or wielder, which is how the client learns who holds something that isn't the player's.
        /// For what the player's character holds, the retail client goes by the item moves alone.
        /// retail: ACCWeenieObject::OnStatUpdated
        /// </summary>
        private void OnHolderChanged(PropertyUpdate update)
        {
            if (update.Kind != PropertyUpdateKind.InstanceId || update.IsRemoval || !objects.TryGetValue(update.ObjectId, out var existing))
                return;

            var holderId = (uint)update.Integer;

            switch ((PropertyInstanceId)update.Property)
            {
                case PropertyInstanceId.Container:
                    if (existing.ContainerSequence.HasValue && PropertyUpdate.IsStale(existing.ContainerSequence.Value, update.Sequence))
                        return;

                    // The sequence counts either way.
                    objects[update.ObjectId] = IsHeldByPlayer(existing)
                        ? existing.WithContainer(existing.ContainerId, update.Sequence)
                        : existing.WithContainer(holderId, update.Sequence);
                    break;

                case PropertyInstanceId.Wielder:
                    if (existing.WielderSequence.HasValue && PropertyUpdate.IsStale(existing.WielderSequence.Value, update.Sequence))
                        return;

                    objects[update.ObjectId] = IsHeldByPlayer(existing)
                        ? existing.WithWielder(existing.WielderId, update.Sequence)
                        : existing.WithWielder(holderId, update.Sequence);
                    break;
            }
        }

        /// <summary>
        /// Whether the player's character carries, wears or wields the object, in its main pack or in a side pack.
        /// retail: ACCWeenieObject::IsOwnedByObject
        /// </summary>
        private bool IsHeldByPlayer(KnownObject known)
        {
            if (playerId == 0)
                return false;

            if (known.Id == playerId || known.ContainerId == playerId || known.WielderId == playerId)
                return true;

            return known.ContainerId != 0 && objects.TryGetValue(known.ContainerId, out var pack) && pack.ContainerId == playerId;
        }

        /// <summary>
        /// retail: ClientObjMaintSystem::UpdateStackSize
        /// </summary>
        private void OnStackChanged(StackSizeUpdate update)
        {
            if (update.ItemId == 0 || !objects.TryGetValue(update.ItemId, out var existing))
                return;

            if (existing.StackSequence.HasValue && PropertyUpdate.IsStale(existing.StackSequence.Value, update.Sequence))
                return;

            // retail: a size over what the stack can hold is noted and not applied.
            var fits = update.Amount <= existing.Weenie.MaxStackSize;
            objects[update.ItemId] = existing.WithStack(update.Sequence, fits ? update.Amount : null, update.Value);
        }

        /// <summary>
        /// Keeps a message for an object that doesn't exist yet, or not in the creation the message is for.
        /// retail: CObjectMaint::QueueBlobForObject
        /// </summary>
        private void Wait(uint objectId, InboundMessage message, double now)
        {
            if (!waiting.TryGetValue(objectId, out var messages))
            {
                messages = new List<WaitingMessage>();
                waiting.Add(objectId, messages);
            }

            messages.Add(new WaitingMessage { Message = message, Since = now });
        }

        private void DropOldWaitingMessages(double now)
        {
            lastSweep = now;

            List<uint> emptied = null;
            foreach (var entry in waiting)
            {
                entry.Value.RemoveAll(held => now - held.Since > WaitForObject);

                if (entry.Value.Count == 0)
                {
                    emptied = emptied ?? new List<uint>();
                    emptied.Add(entry.Key);
                }
            }

            if (emptied == null)
                return;

            foreach (var objectId in emptied)
                waiting.Remove(objectId);
        }
    }
}
