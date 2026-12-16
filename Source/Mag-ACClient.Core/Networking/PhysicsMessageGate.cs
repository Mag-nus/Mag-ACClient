using System;
using System.Collections.Generic;
using System.Threading;

using ACE.Networking.Client;
using ACE.Networking.Common;
using ACE.Networking.Common.Messages;

namespace Mag_ACClient.Core.Networking
{
    /// <summary>
    /// Holds the physics queue's messages until the server has said which object is the player's.
    /// The retail client does: before that message, it sets aside everything else that arrives on the queue, and afterwards it takes
    /// what it set aside in the order it came.
    /// The messages on that queue create, move and delete objects.
    /// retail: ACSmartBox::IsReadyToDispatchEvent, SmartBox::UseTime, SmartBox::ProcessNetBlobs
    /// </summary>
    internal sealed class PhysicsMessageGate
    {
        private readonly Lock gate = new Lock();
        private readonly List<InboundMessage> held = new List<InboundMessage>();
        private bool playerKnown;

        /// <summary>
        /// Messages set aside until the player-create message arrives.
        /// </summary>
        public int HeldCount
        {
            get
            {
                lock (gate)
                {
                    return held.Count;
                }
            }
        }

        /// <summary>
        /// Starts over for a new world session, in which the server names the player again.
        /// </summary>
        public void Reset()
        {
            lock (gate)
            {
                playerKnown = false;
            }
        }

        /// <summary>
        /// Takes a message as it arrives, and adds to <paramref name="ready"/> every message that can now go on, in order.
        /// </summary>
        public void Process(InboundMessage message, List<InboundMessage> ready)
        {
            if (message.Queue != GameMessageGroup.SmartboxQueue)
            {
                ready.Add(message);
                return;
            }

            lock (gate)
            {
                if (playerKnown)
                {
                    ready.Add(message);
                    return;
                }

                if (message.Opcode != (uint)GameMessageOpcode.PlayerCreate)
                {
                    held.Add(message);
                    return;
                }

                playerKnown = true;
                ready.Add(message);
                ready.AddRange(held);
                held.Clear();
            }
        }
    }
}
