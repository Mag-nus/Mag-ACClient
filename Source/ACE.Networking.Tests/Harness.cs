using System;

using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Networking.Client;
using ACE.Networking.Client.Protocol;
using ACE.Networking.Common;

namespace ACE.Networking.Tests
{
    /// <summary>
    /// A protocol, a recording host and a test server, on a clock the test moves.
    /// </summary>
    internal sealed class Harness
    {
        /// <summary>
        /// How far past a due time the clock is moved, as <see cref="ClientConnection"/> does.
        /// </summary>
        public const double Slack = 0.001;

        public const string Account = "testaccount";
        public const string Password = "testpassword";
        public const uint UnixTime = 1700000000;

        public readonly FakeHost Host = new FakeHost();
        public readonly TestServer Server = new TestServer();
        public readonly ClientProtocol Protocol;
        public double Now;

        public Harness(ILogger logger = null)
        {
            Protocol = new ClientProtocol(Host, Account, Password, logger);
        }

        public void Start()
        {
            Host.Now = Now;
            Protocol.Start(Now, UnixTime);
        }

        public void Deliver(byte[] datagram)
        {
            Host.Now = Now;
            Protocol.OnDatagram(datagram, Now);
        }

        public void Send(byte[] message, GameMessageGroup queue)
        {
            Host.Now = Now;
            Protocol.Send(message, queue);
            Protocol.Update(Now);
        }

        /// <summary>
        /// Moves the clock to <paramref name="time"/>, running every update that falls due on the way.
        /// </summary>
        public void AdvanceTo(double time)
        {
            while (true)
            {
                var next = Protocol.GetNextUpdateTime() + Slack;
                if (next > time)
                    break;

                Now = Math.Max(Now, next);
                Host.Now = Now;
                Protocol.Update(Now);
            }

            Now = time;
            Host.Now = Now;
        }

        /// <summary>
        /// Logs in and connects, as far as the server's first packet, and forgets what was sent on the way.
        /// The first packet carries a TimeSync, as the first packet from a retail server and from ACE does.
        /// </summary>
        public void Connect()
        {
            Start();
            Deliver(Server.ConnectRequest());

            Now = 0.25;
            Deliver(Server.Send(new ServerPacketSpec { TimeSync = TestServer.StartTime + Now }));

            Assert.AreEqual(ClientConnectionState.Connected, Protocol.State);
            Host.TakeSent();
        }
    }
}
