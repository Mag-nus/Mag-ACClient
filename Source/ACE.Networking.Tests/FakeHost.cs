using System;
using System.Collections.Generic;

using ACE.Networking.Client;
using ACE.Networking.Client.Protocol;
using ACE.Networking.Common;

namespace ACE.Networking.Tests
{
    /// <summary>
    /// Records everything the protocol sends and reports.
    /// </summary>
    internal sealed class FakeHost : IClientProtocolHost
    {
        public readonly List<SentDatagram> Sent = new List<SentDatagram>();
        public readonly List<InboundMessage> Messages = new List<InboundMessage>();
        public readonly List<ClientConnectionState> States = new List<ClientConnectionState>();
        public ConnectionClosed Closed;
        public double Now;

        public void SendDatagram(ReadOnlySpan<byte> datagram, ServerPort port)
        {
            Sent.Add(new SentDatagram { Time = Now, Port = port, Data = datagram.ToArray() });
        }

        public void OnMessage(GameMessageGroup queue, ReadOnlyMemory<byte> message)
        {
            Messages.Add(new InboundMessage(queue, message));
        }

        public void OnStateChanged(ClientConnectionState state, ConnectionClosed closed)
        {
            States.Add(state);
            if (state == ClientConnectionState.Closed)
                Closed = closed;
        }

        public SentDatagram[] TakeSent()
        {
            var sent = Sent.ToArray();
            Sent.Clear();
            return sent;
        }
    }
}
