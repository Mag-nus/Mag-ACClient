using System;
using System.Collections.Generic;
using System.Threading;

using ACE.Entity;
using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.GameMessages;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Core.Networking;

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

        private readonly Lock gate = new Lock();
        private readonly Dictionary<uint, KnownObject> objects = new Dictionary<uint, KnownObject>();
        private readonly WaitingMessages waiting = new WaitingMessages();
        private readonly ObjectTracking tracking;

        // When each object that is out of view was first found to be.
        private readonly Dictionary<uint, double> outOfViewSince = new Dictionary<uint, double>();

        // The containers in the world that the character has closed, whose contents it sees no more.
        private readonly HashSet<uint> closed = new HashSet<uint>();

        private uint playerId;

        // Where the client's own movement has the character, or null when the client goes by the server's word.
        private WorldPosition? ownPlace;
        private double lastViewSweep;

        // What has happened to the objects since the listeners were last told.
        private readonly List<ObjectChange> changes = new List<ObjectChange>();

        internal ObjectTable(ObjectTracking tracking)
        {
            this.tracking = tracking;
        }

        /// <summary>
        /// Raised when something has come into the world around the character, moved, changed or gone from it, and when what the character carries
        /// has changed.
        /// It is raised on the thread that takes the server's messages, with no lock of this class held.
        /// </summary>
        internal event Action<ObjectChange> Changed;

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
                    return waiting.Count;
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

        /// <summary>
        /// Whether the player's character carries, wears or wields an object, in its main pack or in a side pack.
        /// </summary>
        internal bool IsOwnedByPlayer(uint objectId)
        {
            lock (gate)
                return objects.TryGetValue(objectId, out var known) && IsHeldByPlayer(known);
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
        /// How far the object is from the character, in meters, or null when either has no place in the world.
        /// </summary>
        public float? GetDistance(KnownObject known)
        {
            var player = Player;
            return player != null && player.Position.IsInWorld && known.Position.IsInWorld ? WorldGeometry.GetDistance(player.Position, known.Position) : null;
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
                closed.Clear();
                changes.Clear();
                playerId = characterId;
                ownPlace = null;
            }
        }

        /// <summary>
        /// The client has moved its character, and from now on is the one that says where it is.
        /// The server's word on it counts only once the client has taken it, when it comes through here.
        /// retail: CPhysicsObj::m_position, which for the player's own object the client works out
        /// </summary>
        internal void SetOwnPlace(WorldPosition place)
        {
            lock (gate)
            {
                ownPlace = place;

                if (objects.TryGetValue(playerId, out var player) && player.Position != place)
                    objects[playerId] = player.At(place);
            }
        }

        /// <summary>
        /// The character sees no more what a container in the world holds. It is forgotten in a while, unless the container is opened again.
        /// retail: ACCWeenieObject::AddContentsToDestructionQueue
        /// </summary>
        internal void CloseContents(uint containerId)
        {
            lock (gate)
                closed.Add(containerId);
        }

        /// <summary>
        /// Takes a message from the server, in the order the session delivers them.
        /// </summary>
        /// <param name="now">Seconds, on any clock that only moves forward.</param>
        internal void Process(ArrivedMessage message, double now)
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
                case GameMessageOpcode.PublicUpdatePropertyBool:
                case GameMessageOpcode.PublicUpdatePropertyInt:
                case GameMessageOpcode.PrivateUpdatePropertyInt:
                case GameMessageOpcode.Motion:
                case GameMessageOpcode.SetState:
                case GameMessageOpcode.ObjDescEvent:
                case GameMessageOpcode.ParentEvent:
                    break;

                case GameMessageOpcode.GameEvent:
                    if (message.EventType() is not (GameEventType.InventoryPutObjInContainer or GameEventType.WieldObject or GameEventType.InventoryPutObjectIn3D
                        or GameEventType.ViewContents))
                        return;

                    break;

                default:
                    return;
            }

            ObjectChange[] news;

            lock (gate)
            {
                Dispatch(message, now);

                waiting.DropOld(now);

                if (now - lastViewSweep >= SweepInterval)
                    ForgetWhatIsOutOfView(now);

                if (changes.Count == 0)
                    return;

                news = changes.ToArray();
                changes.Clear();
            }

            foreach (var one in news)
                Changed?.Invoke(one);
        }

        /// <summary>
        /// Puts the object as it is now in the place of what was known of it.
        /// </summary>
        /// <param name="isDescribed">
        /// Whether the server has just described the object. It does so when the object comes into view, and again when it is back:
        /// in retail captures nearly every second description came after more than 25 s without a word about the object.
        /// </param>
        private void Keep(KnownObject known, bool isDescribed = false)
        {
            if (Changed != null)
            {
                objects.TryGetValue(known.Id, out var before);
                Note(before, known, isDescribed);
            }

            objects[known.Id] = known;
        }

        private void Forget(uint objectId)
        {
            if (Changed != null && objects.TryGetValue(objectId, out var before))
                Note(before, null, false);

            objects.Remove(objectId);
        }

        /// <summary>
        /// Keeps what a change to an object means to the character, for the listeners. Either side is null for an object that isn't known.
        /// </summary>
        private void Note(KnownObject before, KnownObject now, bool isDescribed)
        {
            var wasAround = before != null && IsAround(before);
            var isAround = now != null && IsAround(now);

            if (isAround && (!wasAround || isDescribed))
                changes.Add(new ObjectChange(ObjectChangeKind.Appeared, now));
            else if (wasAround && !isAround)
                changes.Add(new ObjectChange(ObjectChangeKind.Left, before));
            else if (isAround && now.Position != before.Position)
                changes.Add(new ObjectChange(ObjectChangeKind.Moved, now));

            if (before != null && now != null && !now.IsAsBefore(before))
                changes.Add(new ObjectChange(ObjectChangeKind.Updated, now));

            var wasHeld = before != null && before.Id != playerId && IsHeldByPlayer(before);
            var isHeld = now != null && now.Id != playerId && IsHeldByPlayer(now);
            NoteCarried(now ?? before, wasHeld ? CountOf(before) : 0, isHeld ? CountOf(now) : 0);

            // What is in a pack comes and goes with it. On entering the world the server may describe it before the pack.
            if (wasHeld == isHeld || !(now ?? before).IsContainer)
                return;

            foreach (var known in objects.Values)
            {
                if (known.ContainerId == (now ?? before).Id)
                    NoteCarried(known, wasHeld ? CountOf(known) : 0, isHeld ? CountOf(known) : 0);
            }
        }

        /// <summary>
        /// How many there are of an object. One that doesn't stack has no stack size.
        /// </summary>
        private static uint CountOf(KnownObject known)
        {
            return Math.Max(1, known.StackSize);
        }

        private void NoteCarried(KnownObject known, uint before, uint now)
        {
            if (before != now)
                changes.Add(new ObjectChange(ObjectChangeKind.CarriedChanged, known, before, now));
        }

        /// <summary>
        /// Whether the object has a place of its own in the world, and isn't the character itself.
        /// </summary>
        private bool IsAround(KnownObject known)
        {
            return known.Id != playerId && known.Position.IsInWorld && known.ContainerId == 0 && known.WielderId == 0 && known.ParentId == 0;
        }

        /// <summary>
        /// Forgets the objects the character has left behind: those that have been out of view for as long as the retail client keeps such an
        /// object, and what they carried. What was in a container that the character has closed is out of view too.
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
                var stillHolding = new HashSet<uint>();

                foreach (var known in objects.Values)
                {
                    var isInClosed = known.ContainerId != 0 && closed.Contains(known.ContainerId);
                    if (isInClosed)
                        stillHolding.Add(known.ContainerId);

                    // What is carried or held goes with its holder, below.
                    var isOutOfView = isInClosed || known.Id != playerId && known.Position.IsInWorld && known.ContainerId == 0 && known.WielderId == 0 && known.ParentId == 0 &&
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

                closed.IntersectWith(stillHolding);

                if (gone == null)
                    return 0;

                foreach (var objectId in gone)
                {
                    Forget(objectId);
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

        private void Dispatch(ArrivedMessage message, double now)
        {
            var objectId = message.FirstField();
            var opcode = (GameMessageOpcode)message.Opcode;

            if (opcode == GameMessageOpcode.PlayerCreate)
            {
                playerId = objectId;
                return;
            }

            // A game event's first number is the character it is for, and the item comes later.
            if (opcode == GameMessageOpcode.GameEvent)
            {
                if (tracking != ObjectTracking.All)
                    return;

                if (ItemMove.TryRead(message, out var move))
                    OnItemMoved(move);
                else if (message.TryReadEvent(out GameEventViewContents view))
                    OnContentsListed(view);

                return;
            }

            // A property update's object comes after its one-byte sequence.
            if (opcode == GameMessageOpcode.PublicUpdateInstanceId)
            {
                if (tracking == ObjectTracking.All && PropertyUpdate.TryRead(message, out var property))
                    OnHolderChanged(property);

                return;
            }

            if (opcode == GameMessageOpcode.PublicUpdatePropertyBool)
            {
                if (tracking == ObjectTracking.All && message.TryRead(out GameMessagePublicUpdatePropertyBool change) && change.Property == PropertyBool.Locked)
                    OnLockChanged(change);

                return;
            }

            if (opcode == GameMessageOpcode.PublicUpdatePropertyInt)
            {
                if (tracking == ObjectTracking.All && message.TryRead(out GameMessagePublicUpdatePropertyInt number) && number.Property == PropertyInt.PlayerKillerStatus)
                    OnKillerStatusChanged(number.ObjectId, (PlayerKillerStatus)number.Value, number.Sequence);

                return;
            }

            if (opcode == GameMessageOpcode.PrivateUpdatePropertyInt)
            {
                if (message.TryRead(out GameMessagePrivateUpdatePropertyInt own) && own.Property == PropertyInt.PlayerKillerStatus)
                    OnKillerStatusChanged(playerId, (PlayerKillerStatus)own.Value, own.Sequence);

                return;
            }

            if (opcode == GameMessageOpcode.SetStackSize)
            {
                if (tracking == ObjectTracking.All && message.TryRead(out GameMessageSetStackSize stack))
                    OnStackChanged(stack);

                return;
            }

            // A parent update names the parent first, and is about the child.
            if (opcode == GameMessageOpcode.ParentEvent)
            {
                if (tracking == ObjectTracking.All && message.TryRead(out GameMessageParentEvent parent))
                    OnAttached(parent, message, now);

                return;
            }

            if (tracking == ObjectTracking.OwnCharacter && objectId != playerId)
                return;

            switch (opcode)
            {
                case GameMessageOpcode.Motion:
                    if (message.TryRead(out GameMessageMovementEvent motion))
                        OnMotion(motion, message, now);
                    break;

                case GameMessageOpcode.SetState:
                    if (message.TryRead(out GameMessageSetState state))
                        OnStateChanged(state, message, now);
                    break;

                case GameMessageOpcode.ObjDescEvent:
                    if (message.TryRead(out GameMessageObjDescEvent appearance))
                        OnAppearanceChanged(appearance, message, now);
                    break;

                case GameMessageOpcode.PickupEvent:
                    if (message.TryRead(out GameMessagePickupEvent pickup))
                        OnPickedUp(pickup, message, now);
                    break;

                // retail: the object is taken out of its container at once, and destroyed some seconds later.
                case GameMessageOpcode.InventoryRemoveObject:
                    if (objectId != playerId)
                        Forget(objectId);
                    break;

                case GameMessageOpcode.ObjectCreate:
                    if (message.TryRead(out GameMessageObjectCreate created))
                        OnCreated(created, message, now);
                    break;

                case GameMessageOpcode.ObjectDelete:
                    if (message.TryRead(out GameMessageObjectDelete deleted))
                        OnDeleted(deleted, message, now);
                    break;

                case GameMessageOpcode.UpdatePosition:
                    if (message.TryRead(out GameMessageUpdatePosition update))
                        OnMoved(update, message, now);
                    break;
            }
        }

        /// <summary>
        /// retail: SmartBox::HandleCreateObject
        /// </summary>
        private void OnCreated(in GameMessageObjectCreate created, ArrivedMessage message, double now)
        {
            // An object that is attached to another waits for it.
            var parentId = created.Physics.ParentId ?? 0;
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
                {
                    Keep(InItsPlace(existing.DescribedAgain(created, created.ObjectId == playerId)), isDescribed: true);
                    outOfViewSince.Remove(created.ObjectId);
                }

                return;
            }

            Keep(InItsPlace(KnownObject.From(created)), isDescribed: true);

            // What arrived for the object before it did.
            // retail: SmartBox::ProcessObjectNetBlobs
            if (waiting.Take(created.ObjectId, out var messages))
            {
                foreach (var held in messages)
                    Dispatch(held.Message, held.Since);
            }
        }

        /// <summary>
        /// retail: SmartBox::HandleDeleteObject
        /// </summary>
        private void OnDeleted(in GameMessageObjectDelete deleted, ArrivedMessage message, double now)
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
                Forget(deleted.ObjectId);
        }

        /// <summary>
        /// retail: SmartBox::UnpackPositionEvent, SmartBox::HandleReceivedPosition, CPhysicsObj::MoveOrTeleport
        /// </summary>
        private void OnMoved(in GameMessageUpdatePosition update, ArrivedMessage message, double now)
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

            Keep(InItsPlace(existing.MovedTo(update.Position, update.PositionSequence, update.TeleportSequence)));

            // The server still counts the object as one the character sees.
            outOfViewSince.Remove(update.ObjectId);
        }

        /// <summary>
        /// The object leaves the world, and stays known.
        /// retail: SmartBox::HandlePickupEvent, SmartBox::DoPickupEvent
        /// </summary>
        private void OnPickedUp(in GameMessagePickupEvent pickup, ArrivedMessage message, double now)
        {
            if (!objects.TryGetValue(pickup.ObjectId, out var existing) || ObjectSequences.IsNewer(existing.InstanceSequence, pickup.InstanceSequence))
            {
                Wait(pickup.ObjectId, message, now);
                return;
            }

            if (existing.InstanceSequence != pickup.InstanceSequence || !ObjectSequences.IsNewer(existing.PositionSequence, pickup.PositionSequence))
                return;

            Keep(existing.MovedTo(default, pickup.PositionSequence, existing.TeleportSequence));
        }

        /// <summary>
        /// retail: the motion update's case in the physics dispatch, CPhysics::SetObjectMovement
        /// </summary>
        private void OnMotion(in GameMessageMovementEvent update, ArrivedMessage message, double now)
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
            objects[update.ObjectId] = existing.AfterMotion(update.Movement, update.MovementSequence, update.ServerControlSequence, isOwnDoing);
        }

        /// <summary>
        /// retail: SmartBox::HandleSetState, SmartBox::DoSetState
        /// </summary>
        private void OnStateChanged(in GameMessageSetState update, ArrivedMessage message, double now)
        {
            if (!objects.TryGetValue(update.ObjectId, out var existing) || ObjectSequences.IsNewer(existing.InstanceSequence, update.InstanceSequence))
            {
                Wait(update.ObjectId, message, now);
                return;
            }

            if (existing.InstanceSequence == update.InstanceSequence && ObjectSequences.IsNewer(existing.StateSequence, update.StateSequence))
                Keep(existing.WithState(update.State, update.StateSequence));
        }

        /// <summary>
        /// retail: SmartBox::HandleObjDescEvent, SmartBox::UpdateVisualDesc
        /// </summary>
        private void OnAppearanceChanged(in GameMessageObjDescEvent update, ArrivedMessage message, double now)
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
        private void OnAttached(in GameMessageParentEvent update, ArrivedMessage message, double now)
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

            Keep(child.AttachedTo(update.ParentId, update.Location, update.ChildPositionSequence));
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

            Keep(existing.HeldBy(move.ContainerId, wielderId, move.Location));
        }

        /// <summary>
        /// The server lists what a container holds. For one in the world that is all there is in it now: what others have taken out of it while it
        /// was closed is no longer there.
        /// retail: ACCObjectMaint::ViewObjectContents
        /// </summary>
        private void OnContentsListed(in GameEventViewContents view)
        {
            closed.Remove(view.ContainerId);

            if (!objects.TryGetValue(view.ContainerId, out var container) || IsHeldByPlayer(container))
                return;

            var listed = new HashSet<uint>();
            foreach (var entry in view.Contents)
                listed.Add(entry.ObjectId);

            List<uint> gone = null;

            foreach (var known in objects.Values)
            {
                if (known.ContainerId == view.ContainerId && !listed.Contains(known.Id))
                {
                    gone ??= new List<uint>();
                    gone.Add(known.Id);
                }
            }

            foreach (var objectId in gone ?? [])
            {
                Forget(objectId);
                outOfViewSince.Remove(objectId);
            }
        }

        /// <summary>
        /// retail: ACCWeenieObject::OnStatUpdated, for a property that is a yes or no
        /// </summary>
        private void OnLockChanged(in GameMessagePublicUpdatePropertyBool update)
        {
            if (!objects.TryGetValue(update.ObjectId, out var existing))
                return;

            if (existing.LockSequence.HasValue && PropertyUpdate.IsStale(existing.LockSequence.Value, update.Sequence))
                return;

            Keep(existing.WithLock(update.Value, update.Sequence));
        }

        /// <summary>
        /// Whether a player may be attacked goes by this.
        /// retail: ACCWeenieObject::OnStatUpdated
        /// </summary>
        private void OnKillerStatusChanged(uint objectId, PlayerKillerStatus status, byte sequence)
        {
            if (!objects.TryGetValue(objectId, out var existing))
                return;

            if (existing.KillerStatusSequence.HasValue && PropertyUpdate.IsStale(existing.KillerStatusSequence.Value, sequence))
                return;

            objects[objectId] = existing.WithKillerStatus(status, sequence);
        }

        /// <summary>
        /// A public update of an object's container, wielder or house owner, which is how the client learns who holds something that isn't the
        /// player's.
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
                    Keep(IsHeldByPlayer(existing)
                        ? existing.WithContainer(existing.ContainerId, update.Sequence)
                        : existing.WithContainer(holderId, update.Sequence));
                    break;

                case PropertyInstanceId.Wielder:
                    if (existing.WielderSequence.HasValue && PropertyUpdate.IsStale(existing.WielderSequence.Value, update.Sequence))
                        return;

                    Keep(IsHeldByPlayer(existing)
                        ? existing.WithWielder(existing.WielderId, update.Sequence)
                        : existing.WithWielder(holderId, update.Sequence));
                    break;

                // Somebody has bought or given up the house that this is a part of.
                case PropertyInstanceId.HouseOwner:
                    Keep(existing.WithHouseOwner(holderId));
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
        private void OnStackChanged(in GameMessageSetStackSize update)
        {
            if (update.ObjectId == 0 || !objects.TryGetValue(update.ObjectId, out var existing))
                return;

            if (existing.StackSequence.HasValue && PropertyUpdate.IsStale(existing.StackSequence.Value, update.Sequence))
                return;

            // retail: a size over what the stack can hold is noted and not applied.
            var fits = update.StackSize <= (existing.Weenie.MaxStackSize ?? 0);
            Keep(existing.WithStack(update.Sequence, fits ? update.StackSize : null, update.Value));
        }

        /// <summary>
        /// The object, where the client has it if it is the character the client moves.
        /// </summary>
        private KnownObject InItsPlace(KnownObject known)
        {
            return known.Id == playerId && ownPlace is WorldPosition place ? known.At(place) : known;
        }

        private void Wait(uint objectId, ArrivedMessage message, double now)
        {
            waiting.Add(objectId, message, now);
        }
    }
}
