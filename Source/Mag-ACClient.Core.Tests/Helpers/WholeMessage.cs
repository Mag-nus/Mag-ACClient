using System;

using ACE.Networking.Common.Messages;

namespace Mag_ACClient.Core.Tests.Helpers
{
    /// <summary>
    /// Reads a message by the library's definition, and says whether that took all of it.
    /// </summary>
    internal static class WholeMessage
    {
        public static bool TryRead<T>(ReadOnlySpan<byte> data, out T message) where T : IGameMessage<T>
        {
            var reader = new MessageReader(data.Slice(MessageHeader.Size));

            return T.TryRead(ref reader, out message) && !reader.Failed && reader.Remaining == 0;
        }

        public static bool TryReadEvent<T>(ReadOnlySpan<byte> data, out T message) where T : IGameEvent<T>
        {
            var reader = new MessageReader(data.Slice(MessageHeader.GameEventSize));

            return T.TryRead(ref reader, out message) && !reader.Failed && reader.Remaining == 0;
        }
    }
}
