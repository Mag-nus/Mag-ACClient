using System;

using ACE.Networking.Common;

namespace ACE.Networking.Client.Protocol
{
    /// <summary>
    /// What <see cref="ClientProtocol"/> needs from whoever runs it: a way to send, and somewhere to deliver what arrives.
    /// Every call happens inside a call into the protocol.
    /// </summary>
    internal interface IClientProtocolHost
    {
        /// <summary>
        /// Sends a datagram.
        /// The span is only valid during the call.
        /// </summary>
        void SendDatagram(ReadOnlySpan<byte> datagram, ServerPort port);

        void OnMessage(GameMessageGroup queue, ReadOnlyMemory<byte> message);

        /// <summary>
        /// <paramref name="closed"/> is only meaningful when <paramref name="state"/> is <see cref="ClientConnectionState.Closed"/>.
        /// </summary>
        void OnStateChanged(ClientConnectionState state, ConnectionClosed closed);
    }
}
