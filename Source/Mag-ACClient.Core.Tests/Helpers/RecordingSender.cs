using System;
using System.Collections.Generic;

using ACE.Networking.Common;
using ACE.Networking.Common.Messages;

namespace Mag_ACClient.Core.Tests.Helpers
{
    /// <summary>
    /// Keeps what the library's definitions write.
    /// </summary>
    internal sealed class RecordingSender : IMessageSender
    {
        public readonly List<ReceivedMessage> Sent = new List<ReceivedMessage>();

        public void Send(GameMessageGroup group, ReadOnlySpan<byte> message)
        {
            Sent.Add(new ReceivedMessage(group, message.ToArray()));
        }

        /// <summary>
        /// A message as its definition writes it, opcode included.
        /// </summary>
        public static byte[] Write<T>(in T message) where T : IGameMessage<T>
        {
            var sender = new RecordingSender();
            sender.Send(message);

            return sender.Sent[0].Data;
        }

        /// <summary>
        /// A character's event as its definition writes it, with its header.
        /// </summary>
        public static byte[] WriteEvent<T>(uint characterId, uint stamp, in T gameEvent) where T : IGameEvent<T>
        {
            var sender = new RecordingSender();
            sender.SendEvent(characterId, stamp, gameEvent);

            return sender.Sent[0].Data;
        }

        /// <summary>
        /// A game action as its definition writes it, with its header.
        /// </summary>
        public static byte[] WriteAction<T>(uint sequence, in T action) where T : IGameAction<T>
        {
            var sender = new RecordingSender();
            sender.SendAction(sequence, action);

            return sender.Sent[0].Data;
        }
    }
}
