using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Threading;

using ACE.Networking.Client;
using ACE.Networking.Common;
using ACE.Networking.Common.Messages;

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
    /// So the only object whose creation is waited for is the player's.<para />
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
            public bool ReceivedFirst;
            public uint Highest;
            public double HeldSince;

            /// <summary>
            /// Events that can't be delivered yet, lowest stamp first.
            /// </summary>
            public readonly List<HeldEvent> Held = new List<HeldEvent>();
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

            if (data.Length < 8 || (opcode != GameMessageOpcode.ObjectCreate && opcode != GameMessageOpcode.ObjectDelete))
                return true;

            lock (gate)
            {
                var objectId = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(4));

                if (opcode == GameMessageOpcode.ObjectCreate)
                    OnCreated(objectId, now, released);
                else if (objects.Remove(objectId, out var deleted))
                    HeldCount -= deleted.Held.Count;
            }

            return true;
        }

        private bool AddEvent(uint objectId, uint stamp, ArrivedMessage message, double now, List<InboundMessage> released)
        {
            if (!objects.TryGetValue(objectId, out var events))
            {
                events = new ObjectEvents { Exists = objectId != playerId };
                objects.Add(objectId, events);
            }

            // retail: CObjectMaint::QueueBlobForWeenieObject keeps the event with a placeholder until the object is created.
            if (!events.Exists)
            {
                Hold(events, stamp, message);
                return false;
            }

            // retail: TSRecv::AddEntryBlocking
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

        private void OnCreated(uint objectId, double now, List<InboundMessage> released)
        {
            if (objectId != playerId)
                return;

            if (!objects.TryGetValue(objectId, out var events))
            {
                events = new ObjectEvents();
                objects.Add(objectId, events);
            }

            if (events.Exists)
                return;

            events.Exists = true;
            Release(events, now, released);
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
