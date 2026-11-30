using System;
using System.Net.Sockets;

using Microsoft.Extensions.Logging;

using ACE.Networking.Common;

namespace ACE.Networking.Client.Protocol
{
    /// <summary>
    /// The protocol's log messages.
    /// They are generated at compile time, so a message that isn't enabled costs one check and no allocation.
    /// </summary>
    internal static partial class ProtocolLog
    {
        [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "{Connection}: {State}")]
        public static partial void StateChanged(ILogger logger, string connection, ClientConnectionState state);

        [LoggerMessage(EventId = 2, Level = LogLevel.Information, Message = "{Connection}: closed, {Reason}")]
        public static partial void Closed(ILogger logger, string connection, DisconnectReason reason);

        [LoggerMessage(EventId = 3, Level = LogLevel.Warning, Message = "{Connection}: closed, {Reason}, server error {StringId:X8} in table {TableId}")]
        public static partial void ClosedAbnormally(ILogger logger, string connection, DisconnectReason reason, uint stringId, uint tableId);

        [LoggerMessage(EventId = 4, Level = LogLevel.Debug, Message = "{Connection}: dropped a datagram, {Reason} (sequence {Sequence}, {Flags})")]
        public static partial void DatagramDropped(ILogger logger, string connection, DropReason reason, uint sequence, PacketHeaderFlags flags);

        [LoggerMessage(EventId = 5, Level = LogLevel.Debug, Message = "{Connection}: asking the server to resend {Count} packets, from sequence {First}")]
        public static partial void RetransmitRequested(ILogger logger, string connection, int count, uint first);

        [LoggerMessage(EventId = 6, Level = LogLevel.Debug, Message = "{Connection}: resending sequence {Sequence}")]
        public static partial void Resending(ILogger logger, string connection, uint sequence);

        [LoggerMessage(EventId = 7, Level = LogLevel.Debug, Message = "{Connection}: can't resend sequence {Sequence}, it is no longer held")]
        public static partial void CannotResend(ILogger logger, string connection, uint sequence);

        [LoggerMessage(EventId = 8, Level = LogLevel.Debug, Message = "{Connection}: the server can't resend sequence {Sequence}")]
        public static partial void ServerCannotResend(ILogger logger, string connection, uint sequence);

        [LoggerMessage(EventId = 9, Level = LogLevel.Trace, Message = "{Connection}: sent {Length} bytes to the {Port} port, sequence {Sequence}, {Flags}")]
        public static partial void DatagramSent(ILogger logger, string connection, int length, ServerPort port, uint sequence, PacketHeaderFlags flags);

        [LoggerMessage(EventId = 10, Level = LogLevel.Trace, Message = "{Connection}: received {Length} bytes, sequence {Sequence}, {Flags}")]
        public static partial void DatagramReceived(ILogger logger, string connection, int length, uint sequence, PacketHeaderFlags flags);

        [LoggerMessage(EventId = 11, Level = LogLevel.Trace, Message = "{Connection}: message {Opcode:X4} on {Queue}, {Length} bytes")]
        public static partial void MessageReceived(ILogger logger, string connection, uint opcode, GameMessageGroup queue, int length);

        [LoggerMessage(EventId = 12, Level = LogLevel.Debug, Message = "{Connection}: a datagram couldn't be sent, {Error}")]
        public static partial void SendFailed(ILogger logger, string connection, SocketError error);

        [LoggerMessage(EventId = 13, Level = LogLevel.Warning, Message = "{Connection}: the socket failed, {Error}")]
        public static partial void SocketFailed(ILogger logger, string connection, SocketError error);
    }
}
