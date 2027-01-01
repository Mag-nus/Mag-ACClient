using System;
using System.Net;

using ACE.Networking.Common;

namespace ACE.Networking.Client.Protocol
{
    /// <summary>
    /// What a <see cref="ClientServers"/> needs from its owner, and what it tells it.<para />
    /// The calls come from inside the calls of <see cref="ClientServers"/>. The spans are valid only during the call.
    /// </summary>
    public interface IClientServersHost
    {
        void SendDatagram(ReadOnlySpan<byte> datagram, SocketAddress address);

        /// <summary>
        /// A whole message from any of the servers, in the order in which the messages were completed.
        /// </summary>
        /// <param name="queue">The queue that the server sent it for</param>
        void OnMessage(GameMessageGroup queue, ReadOnlySpan<byte> message);

        /// <summary>
        /// The state of the session: connected means connected to the server that the client logged in to.
        /// </summary>
        /// <param name="closed">Meaningful only when <paramref name="state"/> is <see cref="ClientConnectionState.Closed"/></param>
        void OnStateChanged(ClientConnectionState state, ConnectionClosed closed);
    }
}
