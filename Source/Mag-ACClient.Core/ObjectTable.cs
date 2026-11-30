using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Threading;

using ACE.Networking.Client;
using ACE.Networking.Client.Messages;
using ACE.Networking.Common.GameMessages;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// The objects the server has told the client about: which exist, what they are and where.
    /// It follows the messages that create, delete and move objects, by the retail client's rules for which of them to act on.
    /// Each object has an instance number, which goes up when the server creates it anew under the same ID, and each message says which
    /// instance it is for.<para />
    /// It can be read from any thread.
    /// What it gives out doesn't change afterwards: a <see cref="KnownObject"/> is the object as it was at that moment.
    /// retail: SmartBox::HandleCreateObject, SmartBox::HandleDeleteObject, SmartBox::UnpackPositionEvent, SmartBox::HandleReceivedPosition
    /// </summary>
    public sealed class ObjectTable
    {
        /// <summary>
        /// How long a message waits for the object it is about to be created.
        /// retail: CObjectMaint::AddObjectToBeDestroyed
        /// </summary>
        private const double WaitForObject = 25.0;

        private const double SweepInterval = 5.0;

        private struct WaitingMessage
        {
            public InboundMessage Message;
            public double Since;
        }

        private readonly Lock gate = new Lock();
        private readonly Dictionary<uint, KnownObject> objects = new Dictionary<uint, KnownObject>();
        private readonly Dictionary<uint, List<WaitingMessage>> waiting = new Dictionary<uint, List<WaitingMessage>>();
        private readonly ObjectTracking tracking;

        private uint playerId;
        private double lastSweep;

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
        /// Starts over for a new world session.
        /// </summary>
        internal void Reset(uint characterId)
        {
            lock (gate)
            {
                objects.Clear();
                waiting.Clear();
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
                    break;

                default:
                    return;
            }

            lock (gate)
            {
                Dispatch(message, now);

                if (waiting.Count > 0 && now - lastSweep >= SweepInterval)
                    DropOldWaitingMessages(now);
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

            if (tracking == ObjectTracking.OwnCharacter && objectId != playerId)
                return;

            switch (opcode)
            {
                case GameMessageOpcode.ObjectCreate:
                    if (ObjectCreate.TryParse(data, out var created))
                        OnCreated(created, now);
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
        private void OnCreated(ObjectCreate created, double now)
        {
            var instance = created.Physics.Sequences.Instance;

            if (objects.TryGetValue(created.ObjectId, out var existing) && !ObjectSequences.IsNewer(existing.InstanceSequence, instance))
            {
                // An older creation than the one already known.
                if (existing.InstanceSequence != instance)
                    return;

                // The same creation described again.
                // It replaces the description, but doesn't undo a move it is older than.
                var described = KnownObject.From(created);
                if (ObjectSequences.IsNewer(described.PositionSequence, existing.PositionSequence))
                    described = described.MovedTo(existing.Position, existing.PositionSequence, existing.TeleportSequence);

                objects[created.ObjectId] = described;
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
