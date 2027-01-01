using System;

using ACE.Networking.Common;
using ACE.Networking.Common.Packets;

namespace ACE.Networking.Client.Protocol
{
    /// <summary>
    /// What a <see cref="ClientProtocol"/> needs from its owner, and what it tells it.<para />
    /// The calls come from inside the connection's own calls. The spans are valid only during the call.
    /// </summary>
    public interface IClientProtocolHost
    {
        void SendDatagram(ReadOnlySpan<byte> datagram, ServerPort port);

        /// <summary>
        /// A whole message from the server, in the order in which the messages were completed.
        /// </summary>
        /// <param name="queue">The queue that the server sent it for</param>
        void OnMessage(GameMessageGroup queue, ReadOnlySpan<byte> message);

        /// <param name="closed">Meaningful only when <paramref name="state"/> is <see cref="ClientConnectionState.Closed"/></param>
        void OnStateChanged(ClientConnectionState state, ConnectionClosed closed);

        /// <summary>
        /// The server names another server to log in to. A host with one server only can leave this and the two below.
        /// </summary>
        /// <param name="referral">The cookie, the address and the id of that server: <see cref="WireFormat.ReferralSize"/> bytes</param>
        void OnReferral(ReadOnlySpan<byte> referral)
        {
        }

        /// <summary>
        /// The server takes over: as the one that the game is played on (type 0), or as the one to log on to (type 1).
        /// </summary>
        /// <param name="sequence">Tells a newer switch from an older one</param>
        void OnServerSwitch(uint sequence, uint type)
        {
        }

        /// <summary>
        /// Login requests go to another address from now on. It can arrive before there is a connection.
        /// </summary>
        /// <param name="address">A sockaddr_in: <see cref="WireFormat.LogonServerAddrSize"/> bytes</param>
        void OnLogonServerAddr(ReadOnlySpan<byte> address)
        {
        }
    }
}
