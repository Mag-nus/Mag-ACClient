using System;

using ACE.Networking.Client;
using ACE.Networking.Common.Messages;

namespace Mag_ACClient.Core.Networking
{
    /// <summary>
    /// Reads a message that was kept as <see cref="ArrivedMessage"/> reads one that is being handled.
    /// </summary>
    public static class InboundMessageExtensions
    {
        public static bool TryRead<T>(this InboundMessage message, out T read) where T : IGameMessage<T>
        {
            ArrivedMessage arrived = message;
            return arrived.TryRead(out read);
        }

        public static bool TryReadEvent<T>(this InboundMessage message, out T read) where T : IGameEvent<T>
        {
            ArrivedMessage arrived = message;
            return arrived.TryReadEvent(out read);
        }

        public static GameEventType? EventType(this InboundMessage message)
        {
            ArrivedMessage arrived = message;
            return arrived.EventType();
        }
    }
}
