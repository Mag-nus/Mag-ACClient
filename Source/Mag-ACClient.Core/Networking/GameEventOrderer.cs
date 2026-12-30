using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Threading;

using ACE.Networking.Client;
using ACE.Networking.Common;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameMessages;
using ACE.Networking.Common.Messages.Structures;

namespace Mag_ACClient.Core.Networking
{
    /// <summary>
    /// Puts game events back in the order the server numbered them.
    /// The connection delivers each message as soon as it is whole, so a packet that was lost and sent again puts its messages after later
    /// ones.<para />
    /// The rules are the retail client's.
    /// A game event carries the ID of the object it is for and a stamp, and the stamps for an object run 1, 2, 3 and so on.
    /// A later event waits until the ones before it have come, an earlier one is dropped, and none are delivered until the object itself has been
    /// created.
    /// Everything that isn't a game event passes straight through.<para />
    /// Servers address game events to the player's own object: every one in the retail captures is, and ACE's always are.
    /// Retail orders those of any other object in the same way.<para />
    /// retail: UIQueueManager::HandleOrderingForBlob, TSRecv::AddEntryBlocking, CWeenieObject::process_netblobs
    /// </summary>
    internal sealed class GameEventOrderer
    {
        /// <summary>
        /// With this many events held, and none released for <see cref="SkipAfterSeconds"/>, the missing event is given up on.
        /// retail: TSRecv::AddEntryBlocking
        /// </summary>
        private const int SkipAfterHeld = 20;

        private const double SkipAfterSeconds = 300.0;

        private struct HeldEvent
        {
            public uint Stamp;
            public InboundMessage Message;
        }

        /// <summary>
        /// The events of one object.
        /// retail: TSRecv, in TSRECV_BLOCK mode
        /// </summary>
        private sealed class ObjectEvents
        {
            public bool Exists;
            public ushort Instance;
            public bool ReceivedFirst;
            public uint Highest;
            public double HeldSince;

            /// <summary>
            /// Events that can't be delivered yet, lowest stamp first.
            /// </summary>
            public readonly List<HeldEvent> Held = new List<HeldEvent>();

            /// <summary>
            /// The events from a server that numbers them from 1 again since the player's object was last made anew, or null.
            /// </summary>
            public ObjectEvents Renumbered;
        }

        private readonly Lock gate = new Lock();
        private readonly Dictionary<uint, ObjectEvents> objects = new Dictionary<uint, ObjectEvents>();
        private uint playerId;

        /// <summary>
        /// Events waiting for an earlier one, or for their object.
        /// </summary>
        public int HeldCount { get; private set; }

        /// <summary>
        /// Events dropped because a later one for the same object had already been delivered.
        /// </summary>
        public long DroppedCount { get; private set; }

        /// <summary>
        /// Events given up on because the ones after them had waited too long.
        /// </summary>
        public long SkippedCount { get; private set; }

        /// <summary>
        /// Starts over for a new world session, in which the server numbers the player's events from 1 again.
        /// </summary>
        public void Reset(uint newPlayerId)
        {
            lock (gate)
            {
                objects.Clear();
                playerId = newPlayerId;
                HeldCount = 0;
            }
        }

        /// <summary>
        /// Takes a message as it arrives, and adds to <paramref name="released"/> the messages that can now be delivered after it, in order.
        /// </summary>
        /// <param name="now">Seconds, on any clock that only moves forward.</param>
        /// <returns>Whether the message itself is delivered now. If not, it was dropped, or a copy of it is held.</returns>
        public bool Process(ArrivedMessage message, double now, List<InboundMessage> released)
        {
            var data = message.Data;
            var opcode = (GameMessageOpcode)message.Opcode;

            // retail: only the UI queue's messages are ordered (UIQueueManager::UseTime)
            if (opcode == GameMessageOpcode.GameEvent && message.Queue == GameMessageGroup.UIQueue && data.Length >= 12)
            {
                var objectId = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(4));
                var stamp = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(8));

                if (objectId != 0)
                {
                    lock (gate)
                        return AddEvent(objectId, stamp, message, now, released);
                }
            }

            if (data.Length < 8 || opcode is not (GameMessageOpcode.ObjectCreate or GameMessageOpcode.UpdateObject or GameMessageOpcode.ObjectDelete))
                return true;

            // Which creation of the player's object it is makes no difference, only whether it is an update.
            if (BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(4)) == playerId)
            {
                if (opcode != GameMessageOpcode.ObjectDelete)
                {
                    lock (gate)
                        OnCreated(playerId, 0, opcode == GameMessageOpcode.UpdateObject, now, released);
                }

                return true;
            }

            switch (opcode)
            {
                case GameMessageOpcode.ObjectCreate:
                    if (message.TryRead(out GameMessageObjectCreate created))
                    {
                        lock (gate)
                            OnCreated(created.ObjectId, created.Physics.Sequences.Instance, false, now, released);
                    }
                    break;

                case GameMessageOpcode.UpdateObject:
                    if (message.TryRead(out GameMessageUpdateObject updated))
                    {
                        lock (gate)
                            OnCreated(updated.ObjectId, updated.Physics.Sequences.Instance, true, now, released);
                    }
                    break;

                case GameMessageOpcode.ObjectDelete:
                    if (message.TryRead(out GameMessageObjectDelete deleted))
                    {
                        lock (gate)
                            OnDeleted(deleted.ObjectId, deleted.InstanceSequence);
                    }
                    break;
            }

            return true;
        }

        private bool AddEvent(uint objectId, uint stamp, ArrivedMessage message, double now, List<InboundMessage> released)
        {
            if (!objects.TryGetValue(objectId, out var events))
            {
                events = new ObjectEvents();
                objects.Add(objectId, events);
            }

            // retail: CObjectMaint::QueueBlobForWeenieObject keeps the event with a placeholder until the object is created.
            if (!events.Exists)
            {
                Hold(events, stamp, message);
                return false;
            }

            // The connection delivers nothing twice, so a number that has been before is from a new count, which replaces this one with its first event.
            if (events.Renumbered is ObjectEvents renumbered && stamp <= events.Highest)
            {
                var isDelivered = AddEvent(renumbered, stamp, message, now, released);

                if (renumbered.Highest > 0)
                {
                    HeldCount -= events.Held.Count;
                    objects[objectId] = renumbered;
                }

                return isDelivered;
            }

            return AddEvent(events, stamp, message, now, released);
        }

        /// <summary>
        /// retail: TSRecv::AddEntryBlocking
        /// </summary>
        private bool AddEvent(ObjectEvents events, uint stamp, ArrivedMessage message, double now, List<InboundMessage> released)
        {
            if (events.ReceivedFirst)
            {
                if (stamp <= events.Highest)
                {
                    DroppedCount++;
                    return false;
                }
            }
            else
                events.ReceivedFirst = true;

            if (stamp == events.Highest || stamp == events.Highest + 1)
            {
                events.Highest = stamp;
                Release(events, now, released);
                return true;
            }

            if (events.Held.Count == 0)
                events.HeldSince = now;

            Hold(events, stamp, message);

            if (events.Held.Count < SkipAfterHeld || events.HeldSince == 0 || now - events.HeldSince <= SkipAfterSeconds)
                return false;

            // The event that everything is waiting for is taken as lost.
            // Only one is given up at a time, and if that frees nothing the wait starts again.
            events.Highest++;
            SkippedCount++;
            Release(events, now, released);
            return false;
        }

        /// <param name="anew">For an update of the object, which makes it anew whichever creation it is of. retail: SmartBox::HandleUpdateObject</param>
        private void OnCreated(uint objectId, ushort instance, bool anew, double now, List<InboundMessage> released)
        {
            if (objects.TryGetValue(objectId, out var events) && events.Exists)
            {
                // Retail starts the player's count over too when its object is made anew, and then holds everything from a server that goes on from
                // where it was. Here the server may do either.
                if (objectId == playerId)
                {
                    if (anew)
                        events.Renumbered ??= new ObjectEvents { Exists = true };
                    return;
                }

                if (!anew && !ObjectSequences.IsNewer(events.Instance, instance))
                    return;

                Forget(objectId);
                events = null;
            }

            if (events == null)
            {
                events = new ObjectEvents();
                objects.Add(objectId, events);
            }

            events.Exists = true;
            events.Instance = instance;
            Release(events, now, released);
        }

        /// <summary>
        /// A delete of an earlier creation is ignored.
        /// retail: SmartBox::HandleDeleteObject
        /// </summary>
        private void OnDeleted(uint objectId, ushort instance)
        {
            if (objects.TryGetValue(objectId, out var events) && events.Exists && events.Instance == instance)
                Forget(objectId);
        }

        private void Forget(uint objectId)
        {
            if (objects.Remove(objectId, out var events))
                HeldCount -= events.Held.Count;
        }

        /// <summary>
        /// Inserts an event among those held, in stamp order.
        /// retail: TSRecv::AddEntry
        /// </summary>
        private void Hold(ObjectEvents events, uint stamp, ArrivedMessage message)
        {
            var index = 0;
            while (index < events.Held.Count && events.Held[index].Stamp < stamp)
                index++;

            events.Held.Insert(index, new HeldEvent { Stamp = stamp, Message = message.Keep() });
            HeldCount++;
        }

        /// <summary>
        /// Delivers the held events that now follow on from the last one delivered.
        /// retail: CWeenieObject::process_netblobs, TSRecv::GetNextReadyEntry
        /// </summary>
        private void Release(ObjectEvents events, double now, List<InboundMessage> released)
        {
            while (events.Held.Count > 0)
            {
                var next = events.Held[0];

                if (next.Stamp != events.Highest && next.Stamp != events.Highest + 1)
                {
                    // Something is still missing, and the wait for it is timed from now.
                    events.HeldSince = now;
                    return;
                }

                events.Held.RemoveAt(0);
                HeldCount--;
                events.Highest = next.Stamp;
                released.Add(next.Message);
            }

            events.HeldSince = 0;
        }
    }
}
