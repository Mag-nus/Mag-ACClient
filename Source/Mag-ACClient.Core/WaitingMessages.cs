using System;
using System.Collections.Generic;

using ACE.Networking.Client;

using Mag_ACClient.Core.Networking;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// Messages about objects that don't exist yet, or not in the creation the message is for.
    /// The caller does the locking.
    /// retail: CObjectMaint::QueueBlobForObject
    /// </summary>
    internal sealed class WaitingMessages
    {
        /// <summary>
        /// How long, in seconds, a message waits for the object it is about to be created.
        /// retail: CObjectMaint::AddObjectToBeDestroyed
        /// </summary>
        private const double WaitForObject = 25.0;

        private const double SweepInterval = 5.0;

        private readonly Dictionary<uint, List<(InboundMessage Message, double Since)>> waiting = new Dictionary<uint, List<(InboundMessage, double)>>();

        private double lastSweep;

        public int Count
        {
            get
            {
                var count = 0;
                foreach (var messages in waiting.Values)
                    count += messages.Count;

                return count;
            }
        }

        public void Add(uint objectId, ArrivedMessage message, double now)
        {
            if (!waiting.TryGetValue(objectId, out var messages))
            {
                messages = new List<(InboundMessage, double)>();
                waiting.Add(objectId, messages);
            }

            messages.Add((message.Keep(), now));
        }

        /// <summary>
        /// The messages that waited for an object, which is there now, in the order they came.
        /// </summary>
        public bool Take(uint objectId, out List<(InboundMessage Message, double Since)> messages)
        {
            return waiting.Remove(objectId, out messages);
        }

        public void Clear()
        {
            waiting.Clear();
        }

        /// <summary>
        /// Drops the messages that have waited too long.
        /// Call it as often as you like: it looks every few seconds.
        /// </summary>
        public void DropOld(double now)
        {
            if (waiting.Count == 0 || now - lastSweep < SweepInterval)
                return;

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
