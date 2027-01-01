using System;
using System.Buffers.Binary;
using System.Linq;
using System.Net;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Networking.Client;
using ACE.Networking.Common;
using ACE.Networking.Common.Packets;
using ACE.Networking.Tests.Server;

namespace ACE.Networking.Tests.Client
{
    /// <summary>
    /// Several servers, as retail's ClientNet has them: referrals, switches, and which end the session.
    /// </summary>
    [TestClass]
    public class ClientServersTests
    {
        private const ushort LoginQueue = 4;
        private const ushort UIQueue = 9;

        [TestMethod]
        public void Packets_GoToTheConnectionOfTheirId()
        {
            var harness = new ServersHarness();

            harness.Connect();
            harness.ConnectTo(harness.Second);

            harness.Deliver(harness.Login.Server.SendMessage(1, UIQueue, new byte[] { 1 }), harness.Login);
            harness.Deliver(harness.Second.Server.SendMessage(1, UIQueue, new byte[] { 2 }), harness.Second);

            // The sender's port doesn't matter, and its address does
            harness.Deliver(harness.Second.Server.SendMessage(2, UIQueue, new byte[] { 3 }), harness.Second.SecondAddress);
            harness.Deliver(harness.Second.Server.SendMessage(3, UIQueue, new byte[] { 4 }), harness.Third.Address);

            CollectionAssert.AreEqual(new byte[] { 1, 2, 3 }, harness.Messages.Select(entry => entry.Data[0]).ToArray());
        }

        [TestMethod]
        public void AnIdFrom256Up_IsDropped()
        {
            var harness = new ServersHarness();

            harness.Connect();

            var named = new ServersHarness.Played(0x100, "10.0.0.2", 9002);
            var referral = named.Referral(1);

            harness.Say(harness.Login, (ref PacketWriter writer) => writer.WriteReferral(referral));

            Assert.IsEmpty(harness.SentWith(PacketHeaderFlags.WorldLoginRequest));

            // Even from an address that is known
            harness.Login.Server.Id = 0x100;
            harness.Deliver(harness.Login.Server.ConnectRequest(), harness.Login);

            Assert.IsEmpty(harness.SentWith(PacketHeaderFlags.ConnectResponse));
        }

        [TestMethod]
        public void ConnectRequest_IsTakenFromTheLogonServerOrAReferredAddressOnly()
        {
            var harness = new ServersHarness();

            harness.Connect();

            // Nobody named the second server
            harness.Deliver(harness.Second.Server.ConnectRequest(), harness.Second);

            Assert.IsEmpty(harness.Sent);

            var referral = harness.Third.Referral(1);

            harness.Say(harness.Login, (ref PacketWriter writer) => writer.WriteReferral(referral));
            harness.Sent.Clear();

            harness.Deliver(harness.Third.Server.ConnectRequest(), harness.Third);

            var response = harness.SentWith(PacketHeaderFlags.ConnectResponse).Single();

            Assert.AreEqual(harness.Third.SecondAddress, response.To);
        }

        [TestMethod]
        public void ConnectRequest_BeforeLoggingIn_IsTakenFromTheLoginAddressOnly()
        {
            var harness = new ServersHarness();

            harness.Servers.Start(0, ClientHarness.UnixTime, harness.Login.Address.Serialize());
            harness.Deliver(harness.Login.Server.ConnectRequest(), new IPEndPoint(harness.Login.Address.Address, 9100));

            Assert.AreEqual(ClientConnectionState.LoggingIn, harness.Servers.State);

            harness.Deliver(harness.Login.Server.ConnectRequest(), harness.Login.SecondAddress);

            Assert.AreEqual(ClientConnectionState.Connecting, harness.Servers.State);
        }

        [TestMethod]
        public void LogonServerAddr_BeforeTheConnectRequest_MovesTheLogin()
        {
            var harness = new ServersHarness();

            harness.Servers.Start(0, ClientHarness.UnixTime, harness.Login.Address.Serialize());
            harness.Deliver(harness.Login.Redirect(harness.Second), harness.Login);
            harness.Sent.Clear();
            harness.AdvanceTo(2.1);

            var request = harness.Sent.Single();

            Assert.AreEqual(PacketHeaderFlags.LoginRequest, request.Flags);
            Assert.AreEqual(harness.Second.Address, request.To);

            // The old address is no longer heard, and the new one's connect request is taken
            harness.Deliver(harness.Login.Server.ConnectRequest(), harness.Login);

            Assert.AreEqual(ClientConnectionState.LoggingIn, harness.Servers.State);

            harness.Deliver(harness.Second.Server.ConnectRequest(), harness.Second);

            Assert.AreEqual(ClientConnectionState.Connecting, harness.Servers.State);
        }

        [TestMethod]
        public void ANewerConnectRequest_ForTheCurrentServer_EndsTheSession()
        {
            var harness = new ServersHarness();

            harness.Connect();

            // The same iteration again changes nothing
            harness.Deliver(harness.Login.Server.ConnectRequest(), harness.Login);

            Assert.AreEqual(ClientConnectionState.Connected, harness.Servers.State);

            harness.Login.Server.Iteration++;
            harness.Deliver(harness.Login.Server.ConnectRequest(), harness.Login);

            Assert.AreEqual(ClientConnectionState.Closed, harness.Servers.State);
            Assert.AreEqual(DisconnectReason.ServerDisconnected, harness.Closed.Reason);

            // The connection that the request replaces is not told
            Assert.IsEmpty(harness.Sent);
        }

        [TestMethod]
        public void ANewerConnectRequest_ForAnotherServer_ReplacesItsConnection()
        {
            var harness = new ServersHarness();

            harness.Connect();
            harness.ConnectTo(harness.Second);

            harness.Second.Server.Iteration++;
            harness.Deliver(harness.Second.Server.ConnectRequest(), harness.Second);

            Assert.AreEqual(ClientConnectionState.Connected, harness.Servers.State);
            Assert.AreEqual(harness.Second.SecondAddress, harness.SentWith(PacketHeaderFlags.ConnectResponse).Single().To);
            Assert.IsEmpty(harness.SentWith(PacketHeaderFlags.Disconnect));
        }

        [TestMethod]
        public void Referral_LogsInToTheServer_EveryThirdOfASecond_FourHundredSecondsShortOfForever()
        {
            var harness = new ServersHarness();

            harness.Connect();

            var referral = harness.Second.Referral(0x0102030405060708);

            harness.Say(harness.Login, (ref PacketWriter writer) => writer.WriteReferral(referral));

            var first = harness.SentTo(harness.Second.Address).Single();

            Assert.AreEqual(harness.Now, first.Time);
            Assert.AreEqual(PacketHeaderFlags.WorldLoginRequest, first.Flags);
            Assert.AreEqual(0u, BinaryPrimitives.ReadUInt32LittleEndian(first.Data));

            // The id, the time and the iteration are zero too
            Assert.AreEqual(0u, BinaryPrimitives.ReadUInt32LittleEndian(first.Data.AsSpan(12)));
            Assert.AreEqual((ushort)0, BinaryPrimitives.ReadUInt16LittleEndian(first.Data.AsSpan(18)));
            Assert.IsTrue(InboundPacket.TryParse(first.Data, out var packet));
            Assert.IsTrue(packet.IsPlainChecksumValid);
            Assert.AreEqual(0x0102030405060708UL, packet.WorldLoginRequest);

            // The same referral again is not queued twice
            harness.Say(harness.Login, (ref PacketWriter writer) => writer.WriteReferral(referral));
            harness.AdvanceTo(harness.Now + 1.05);

            var early = harness.SentTo(harness.Second.Address);

            Assert.HasCount(4, early);
            Assert.AreEqual(1.0 / 3, early[1].Time - early[0].Time, 0.002);

            // It gives up after 841 requests, 280 seconds at the retail client's own pace
            harness.Sent.Clear();
            harness.AdvanceTo(100);
            harness.Say(harness.Login, (ref PacketWriter writer) => writer.WriteTimeSync(1));
            harness.AdvanceTo(200);
            harness.Say(harness.Login, (ref PacketWriter writer) => writer.WriteTimeSync(1));
            harness.AdvanceTo(300);
            harness.Say(harness.Login, (ref PacketWriter writer) => writer.WriteTimeSync(1));
            harness.AdvanceTo(400);

            Assert.HasCount(841 - 4, harness.SentTo(harness.Second.Address));
            Assert.AreEqual(ClientConnectionState.Connected, harness.Servers.State);
        }

        [TestMethod]
        public void Referral_ToTheServerThatConnects_LeavesTheQueue()
        {
            var harness = new ServersHarness();

            harness.Connect();
            harness.ConnectTo(harness.Second);

            harness.AdvanceTo(harness.Now + 2);

            Assert.IsEmpty(harness.SentWith(PacketHeaderFlags.WorldLoginRequest));
        }

        [TestMethod]
        public void ReferralAndSwitch_NeedAnEncryptedChecksum()
        {
            var harness = new ServersHarness();

            harness.Connect();

            var referral = harness.Second.Referral(1);

            harness.Deliver(harness.Login.Server.SendPlain((ref PacketWriter writer) => writer.WriteReferral(referral)), harness.Login);

            Assert.IsEmpty(harness.SentWith(PacketHeaderFlags.WorldLoginRequest));

            harness.ConnectTo(harness.Third);
            harness.Deliver(harness.Third.Server.SendPlain((ref PacketWriter writer) => writer.WriteServerSwitch(1, 0)), harness.Third);

            Assert.AreEqual(harness.Login.Address, harness.SendOn(GameMessageGroup.WeenieQueue));
        }

        [TestMethod]
        public void Switch_MakesTheSenderTheCurrentServer_IfItsNumberIsNewer()
        {
            var harness = new ServersHarness();

            harness.Connect();
            harness.ConnectTo(harness.Second);
            harness.ConnectTo(harness.Third);

            Assert.AreEqual(harness.Login.Address, harness.SendOn(GameMessageGroup.WeenieQueue));

            harness.Switch(harness.Second, uint.MaxValue - 1);

            Assert.AreEqual(harness.Second.Address, harness.SendOn(GameMessageGroup.WeenieQueue));

            // An older number changes nothing
            harness.Switch(harness.Third, uint.MaxValue - 2);

            Assert.AreEqual(harness.Second.Address, harness.SendOn(GameMessageGroup.WeenieQueue));

            // A number that wrapped round is newer
            harness.Switch(harness.Third, 3);

            Assert.AreEqual(harness.Third.Address, harness.SendOn(GameMessageGroup.WeenieQueue));
        }

        [TestMethod]
        public void TheLogonQueues_GoToTheLogonServer()
        {
            var harness = new ServersHarness();

            harness.Connect();
            harness.ConnectTo(harness.Second);
            harness.Switch(harness.Second, 1);

            Assert.AreEqual(harness.Login.Address, harness.SendOn(GameMessageGroup.LoginQueue));
            Assert.AreEqual(harness.Login.Address, harness.SendOn(GameMessageGroup.DatabaseQueue));
            Assert.AreEqual(harness.Login.Address, harness.SendOn(GameMessageGroup.SecureLoginQueue));
            Assert.AreEqual(harness.Second.Address, harness.SendOn(GameMessageGroup.UIQueue));
        }

        [TestMethod]
        public void Messages_AreNumberedFromOneCounter_ForEveryServer()
        {
            var harness = new ServersHarness();

            harness.Connect();
            harness.ConnectTo(harness.Second);
            harness.Switch(harness.Second, 1);

            var numbers = new uint[2];
            var queues = new[] { GameMessageGroup.LoginQueue, GameMessageGroup.UIQueue };

            for (var i = 0; i < queues.Length; i++)
            {
                harness.SendOn(queues[i]);

                Assert.IsTrue(InboundPacket.TryParse(harness.Sent.Single(datagram => datagram.Has(PacketHeaderFlags.BlobFragments)).Data, out var packet));

                var fragments = packet.GetFragments().GetEnumerator();

                Assert.IsTrue(fragments.MoveNext());

                numbers[i] = fragments.Current.Sequence;
            }

            CollectionAssert.AreEqual(new uint[] { 1, 2 }, numbers);
        }

        [TestMethod]
        public void LogonSwitch_MovesTheLogonServer_AndTheCurrentOneOnlyOutOfTheWorld()
        {
            var harness = new ServersHarness();

            harness.Connect();
            harness.ConnectTo(harness.Second);

            harness.Switch(harness.Second, 1, type: 1);

            Assert.AreEqual(harness.Second.Address, harness.SendOn(GameMessageGroup.LoginQueue));
            Assert.AreEqual(harness.Second.Address, harness.SendOn(GameMessageGroup.UIQueue));

            harness.ConnectTo(harness.Third);
            harness.Servers.EnterWorld();
            harness.Switch(harness.Third, 2, type: 1);

            Assert.AreEqual(harness.Third.Address, harness.SendOn(GameMessageGroup.LoginQueue));
            Assert.AreEqual(harness.Second.Address, harness.SendOn(GameMessageGroup.UIQueue));
        }

        [TestMethod]
        public void TimeSync_FromAnyServer_SetsTheClock()
        {
            var harness = new ServersHarness();

            harness.Connect();
            harness.ConnectTo(harness.Second);

            harness.Say(harness.Second, (ref PacketWriter writer) => writer.WriteTimeSync(5000));

            Assert.AreEqual(5000, harness.Servers.GetServerTime(harness.Now).Value, 0.001);
        }

        [TestMethod]
        public void ASilentServerWithACookie_IsReferredToAgain_WithoutAWord()
        {
            var harness = new ServersHarness();

            harness.Connect();
            harness.ConnectTo(harness.Second);

            var referral = harness.Second.Referral(77);

            harness.Say(harness.Login, (ref PacketWriter writer) => writer.WriteReferral(referral));

            // The connection is alive, so nothing is logged in to yet
            Assert.IsEmpty(harness.SentWith(PacketHeaderFlags.WorldLoginRequest));

            Silence(harness, 150);

            Assert.IsEmpty(harness.SentWith(PacketHeaderFlags.NetErrorDisconnect));

            var request = harness.SentWith(PacketHeaderFlags.WorldLoginRequest).First();

            Assert.AreEqual(harness.Second.Address, request.To);
            Assert.IsTrue(InboundPacket.TryParse(request.Data, out var packet));
            Assert.AreEqual(77UL, packet.WorldLoginRequest);
            Assert.AreEqual(ClientConnectionState.Connected, harness.Servers.State);
        }

        [TestMethod]
        public void ThePacketAfterAReferral_ClearsTheCookie()
        {
            var harness = new ServersHarness();

            harness.Connect();
            harness.ConnectTo(harness.Second);

            var referral = harness.Second.Referral(77);

            harness.Say(harness.Login, (ref PacketWriter writer) => writer.WriteReferral(referral));
            harness.Say(harness.Second, (ref PacketWriter writer) => writer.WriteTimeSync(1));

            Silence(harness, 150);

            Assert.IsEmpty(harness.SentWith(PacketHeaderFlags.WorldLoginRequest));
            Assert.HasCount(1, harness.SentWith(PacketHeaderFlags.NetErrorDisconnect));
        }

        [TestMethod]
        public void AServerThatEndsItsConnection_IsAnswered_AndForgotten()
        {
            var harness = new ServersHarness();

            harness.Connect();
            harness.ConnectTo(harness.Second);

            harness.Say(harness.Second, (ref PacketWriter writer) => writer.WriteNetErrorDisconnect(0, 0));

            Assert.AreEqual(harness.Second.Address, harness.SentWith(PacketHeaderFlags.NetErrorDisconnect).Single().To);
            Assert.AreEqual(ClientConnectionState.Connected, harness.Servers.State);

            harness.Deliver(harness.Second.Server.SendMessage(1, UIQueue, new byte[] { 1 }), harness.Second);

            Assert.IsEmpty(harness.Messages);
        }

        [TestMethod]
        public void TheEndOfTheCurrentServer_EndsTheSession_AndTellsTheOthers()
        {
            var harness = new ServersHarness();

            harness.Connect();
            harness.ConnectTo(harness.Second);
            harness.ConnectTo(harness.Third);
            harness.Switch(harness.Second, 1);
            harness.Sent.Clear();

            harness.Say(harness.Second, (ref PacketWriter writer) => writer.WriteNetErrorDisconnect(0, 0));

            Assert.AreEqual(ClientConnectionState.Closed, harness.Servers.State);
            Assert.AreEqual(DisconnectReason.ServerDisconnected, harness.Closed.Reason);

            var told = harness.SentWith(PacketHeaderFlags.Disconnect).Select(datagram => datagram.To).ToArray();

            CollectionAssert.AreEquivalent(new[] { harness.Login.Address, harness.Third.Address }, told);
        }

        [TestMethod]
        public void AnErrorFromAnyServer_EndsTheSession()
        {
            var harness = new ServersHarness();

            harness.Connect();
            harness.ConnectTo(harness.Second);

            harness.Say(harness.Second, (ref PacketWriter writer) => writer.WriteNetError(3, 4));

            Assert.AreEqual(ClientConnectionState.Closed, harness.Servers.State);
            Assert.AreEqual(DisconnectReason.ServerError, harness.Closed.Reason);
        }

        [TestMethod]
        public void LogOff_TellsEveryServer()
        {
            var harness = new ServersHarness();

            harness.Connect();
            harness.ConnectTo(harness.Second);

            harness.Servers.LogOff();

            var told = harness.SentWith(PacketHeaderFlags.Disconnect).Select(datagram => datagram.To).ToArray();

            CollectionAssert.AreEquivalent(new[] { harness.Login.Address, harness.Second.Address }, told);
            Assert.AreEqual(DisconnectReason.LoggedOff, harness.Closed.Reason);
            Assert.AreEqual(double.PositiveInfinity, harness.Servers.GetNextUpdateTime());
        }

        [TestMethod]
        public void LeavingTheWorld_DropsEveryServerButTheLogonOne_WithoutAWord()
        {
            var harness = new ServersHarness();

            harness.Connect();
            harness.ConnectTo(harness.Second);
            harness.Switch(harness.Second, 5);
            harness.Servers.EnterWorld();

            var referral = harness.Third.Referral(1);

            harness.Say(harness.Login, (ref PacketWriter writer) => writer.WriteReferral(referral));
            harness.Sent.Clear();

            harness.Servers.LeaveWorld();

            Assert.IsEmpty(harness.Sent);
            Assert.AreEqual(harness.Login.Address, harness.SendOn(GameMessageGroup.UIQueue));

            harness.Deliver(harness.Second.Server.SendMessage(1, UIQueue, new byte[] { 1 }), harness.Second);

            Assert.IsEmpty(harness.Messages);

            // The referrals go on
            harness.Sent.Clear();
            harness.AdvanceTo(harness.Now + 1);

            Assert.IsNotEmpty(harness.SentTo(harness.Third.Address));

            // The switches count anew
            harness.ConnectTo(harness.Second);
            harness.Switch(harness.Second, 4);

            Assert.AreEqual(harness.Second.Address, harness.SendOn(GameMessageGroup.UIQueue));
        }

        [TestMethod]
        public void TheCounts_KeepThoseOfTheServersThatAreGone()
        {
            var harness = new ServersHarness();

            harness.Connect();
            harness.ConnectTo(harness.Second);

            var before = harness.Servers.GetStatistics(harness.Now);

            harness.Servers.LeaveWorld();

            var after = harness.Servers.GetStatistics(harness.Now);

            Assert.AreEqual(before.DatagramsReceived, after.DatagramsReceived);
            Assert.AreEqual(before.DatagramsSent, after.DatagramsSent);
        }

        [TestMethod]
        public void TheTimeSinceData_IsTheCurrentServers()
        {
            var harness = new ServersHarness();

            harness.Connect();
            harness.ConnectTo(harness.Second);
            harness.Switch(harness.Second, 1);

            Silence(harness, 60);

            Assert.AreEqual(60, harness.Servers.GetStatistics(harness.Now).SecondsSinceData.Value, 1.0);
        }

        [TestMethod]
        public void AServerThatNeverConnected_IsNotReferredToAgain()
        {
            var harness = new ServersHarness();

            harness.Connect();

            var referral = harness.Second.Referral(1);

            harness.Say(harness.Login, (ref PacketWriter writer) => writer.WriteReferral(referral));
            harness.Deliver(harness.Second.Server.ConnectRequest(), harness.Second);

            // A referral while the connection is still being made is kept on it
            harness.Say(harness.Login, (ref PacketWriter writer) => writer.WriteReferral(referral));
            harness.Sent.Clear();

            Silence(harness, 150);

            Assert.IsEmpty(harness.SentWith(PacketHeaderFlags.WorldLoginRequest));
        }

        /// <summary>
        /// The clock runs on while the first server keeps talking and the others say nothing.
        /// </summary>
        private static void Silence(ServersHarness harness, double seconds)
        {
            var end = harness.Now + seconds;

            while (harness.Now < end)
            {
                harness.AdvanceTo(Math.Min(end, harness.Now + 30));
                harness.Say(harness.Login, (ref PacketWriter writer) => writer.WriteTimeSync(1));
            }
        }
    }
}
