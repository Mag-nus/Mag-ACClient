using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Threading;

using ACE.Entity.Enum;
using ACE.Networking.Client;
using ACE.Networking.Common;
using ACE.Networking.Common.Messages;

namespace Mag_ACClient.Core.Networking
{
    /// <summary>
    /// What a session has to send, in the order it goes out.<para />
    /// The connection is locked while a message from the server is handled, and handling one takes the client's other locks.
    /// So a thread that holds one of those must never wait for the connection: the two would wait for each other.
    /// It puts what it has to send here, which waits for nothing, and flushes when it has let its locks go.<para />
    /// One thread at a time sends.
    /// Another that comes to flush meanwhile leaves its messages to that one, so the thread that handles a message never waits for one that sends.
    /// </summary>
    internal sealed class Outbox : IMessageSender
    {
        private sealed class Batch
        {
            public readonly ArrayBufferWriter<byte> Bytes = new ArrayBufferWriter<byte>();
            public readonly List<(GameMessageGroup Queue, int Length)> Messages = new List<(GameMessageGroup, int)>();

            public void Clear()
            {
                Bytes.ResetWrittenCount();
                Messages.Clear();
            }
        }

        private readonly ClientConnection connection;

        // Nothing else is locked, or called, while this is held.
        private readonly Lock gate = new Lock();

        private Batch waiting = new Batch();
        private Batch spare = new Batch();
        private uint actionSequence;

        // Optional observer invoked when a GameAction (0xF7B1) is queued. Null when no mod subscribes.
        public Action<uint, ReadOnlySpan<byte>> OutboundActionObserver { get; set; }

        // Optional observer of every message put here to go out. Null when nothing listens.
        public Action<bool, ReadOnlySpan<byte>> TrafficObserver { get; set; }

        // Whether what waits is to go out, and whether a thread is sending.
        private bool isDue;
        private bool isSending;

        public Outbox(ClientConnection connection)
        {
            this.connection = connection;
        }

        /// <summary>
        /// The next action is numbered 1.
        /// </summary>
        public void RestartActions()
        {
            lock (gate)
                actionSequence = 0;
        }

        /// <summary>
        /// Adds a message, to go out with the rest of what waits here.
        /// The bytes are copied.
        /// </summary>
        public void Send(GameMessageGroup queue, ReadOnlySpan<byte> message)
        {
            lock (gate)
            {
                waiting.Bytes.Write(message);
                waiting.Messages.Add((queue, message.Length));
            }

            TrafficObserver?.Invoke(true, message);

            // told once the message is in line, so an action the observer adds goes out after it
            var observer = OutboundActionObserver;
            if (observer != null && message.Length >= 12 && BinaryPrimitives.ReadUInt32LittleEndian(message) == (uint)GameMessageOpcode.GameAction)
                observer(BinaryPrimitives.ReadUInt32LittleEndian(message.Slice(8)), message);
        }

        /// <summary>
        /// Adds a game action, numbered as the next one.
        /// Actions go out in the order of their numbers.
        /// </summary>
        public void AddAction<T>(in T action) where T : IGameAction<T>
        {
            lock (gate)
                this.SendAction(++actionSequence, action);
        }

        /// <summary>
        /// Sends what waits here, if anything does, or leaves it to the thread that is sending.
        /// Don't call it with a lock held that handling a message takes.
        /// </summary>
        /// <exception cref="InvalidOperationException">The connection isn't established.</exception>
        public void Flush()
        {
            lock (gate)
            {
                if (waiting.Messages.Count == 0)
                    return;

                isDue = true;
                if (isSending)
                    return;

                isSending = true;
            }

            try
            {
                while (TryTake(out var batch))
                {
                    var bytes = batch.Bytes.WrittenSpan;

                    foreach (var (queue, length) in batch.Messages)
                    {
                        connection.Queue(queue, bytes.Slice(0, length));
                        bytes = bytes.Slice(length);
                    }

                    batch.Clear();
                    connection.Flush();
                }
            }
            catch
            {
                // What can't be sent now isn't kept for a later connection.
                lock (gate)
                {
                    waiting.Clear();
                    spare.Clear();
                    isDue = false;
                    isSending = false;
                }

                throw;
            }
        }

        /// <summary>
        /// Takes everything that waits, if it is to go out.
        /// If not, this thread no longer sends.
        /// </summary>
        private bool TryTake(out Batch batch)
        {
            lock (gate)
            {
                batch = waiting;

                if (!isDue)
                {
                    isSending = false;
                    return false;
                }

                waiting = spare;
                spare = batch;
                isDue = false;
                return true;
            }
        }
    }
}
