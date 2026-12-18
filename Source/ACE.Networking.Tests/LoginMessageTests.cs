using System;
using System.IO;
using System.Linq;
using System.Numerics;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Common.Extensions;
using ACE.Networking.Client.Messages;
using ACE.Networking.Common.GameAction;
using ACE.Networking.Common.GameMessages;

namespace ACE.Networking.Tests
{
    [TestClass]
    public class LoginMessageTests
    {
        [TestMethod]
        public void MovementState_MatchesTheRetailClients()
        {
            // From a retail capture: the client's second action after entering the world, sent once its own object had been created.
            // Source: resources/Logs Unpacked/02-01-2017/Asherons-Call-1/pkt_2017-1-29_1485716588_log.pcap
            var expected = Convert.FromHexString(
                "B1F70000" + "02000000" + "1CF60000" + "00000000" +
                "2F00E7A3" + "DC900543" + "67D71743" + "1F055042" + "D711383F" + "00000000" + "00000000" + "ACEA31BF" +
                "0508" + "0000" + "0000" + "0000" + "00000000");

            var position = new WorldPosition(0xA3E7002F,
                new Vector3(BitConverter.ToSingle(expected, 20), BitConverter.ToSingle(expected, 24), BitConverter.ToSingle(expected, 28)),
                new Quaternion(0, 0, BitConverter.ToSingle(expected, 44), BitConverter.ToSingle(expected, 32)));

            // The sequences the server gave the character's object: the instance was 0x0805 and the other three it reports back were 0.
            var sequences = new ObjectSequences(Position: 7, Movement: 8, State: 9, Vector: 10, Teleport: 0, ServerControlledMove: 0, ForcePosition: 0, Appearance: 11, Instance: 0x0805);

            var buffer = new byte[MovementMessages.MoveToStateLength];
            var length = MovementMessages.WriteStandingStill(buffer, 2, position, sequences, isGrounded: false);

            Assert.AreEqual(MovementMessages.MoveToStateLength, length);
            CollectionAssert.AreEqual(expected, buffer);

            // Standing on the ground sets the first bit of the last value.
            MovementMessages.WriteStandingStill(buffer, 2, position, sequences, isGrounded: true);
            Assert.AreEqual((byte)1, buffer[56]);
        }

        [TestMethod]
        public void PositionReport_MatchesTheRetailClients()
        {
            // From the same capture and world entry as the movement state above: the client's first position report, 5.6 s after it.
            // The character is where its object create put it, and now stands on the ground.
            var expected = Convert.FromHexString(
                "B1F70000" + "0D000000" + "53F70000" +
                "2F00E7A3" + "DC900543" + "67D71743" + "1F055042" + "D711383F" + "00000000" + "00000000" + "ACEA31BF" +
                "0508" + "0000" + "0000" + "0000" + "01000000");

            var position = new WorldPosition(0xA3E7002F,
                new Vector3(BitConverter.ToSingle(expected, 16), BitConverter.ToSingle(expected, 20), BitConverter.ToSingle(expected, 24)),
                new Quaternion(0, 0, BitConverter.ToSingle(expected, 40), BitConverter.ToSingle(expected, 28)));

            var sequences = new ObjectSequences(Position: 7, Movement: 8, State: 9, Vector: 10, Teleport: 0, ServerControlledMove: 0, ForcePosition: 0, Appearance: 11, Instance: 0x0805);

            var buffer = new byte[MovementMessages.PositionReportLength];
            var length = MovementMessages.WritePositionReport(buffer, 13, position, sequences, isGrounded: true);

            Assert.AreEqual(MovementMessages.PositionReportLength, length);
            CollectionAssert.AreEqual(expected, buffer);
        }

        [TestMethod]
        public void InterrogationResponse_MatchesTheRetailClients()
        {
            // From a retail capture: language 1, then three files with every iteration from 1 up, an empty second list, and zero flags.
            var expected = new[] { 0xF7E6, 1, 3, 0, 1, 2072, -2072, 1, 1, 3, 994, -994, 1, 1, 2, 982, -982, 1, 0, 0 }
                .SelectMany(BitConverter.GetBytes).ToArray();

            var buffer = new byte[LoginMessages.MaxLength];
            var length = LoginMessages.WriteInterrogationResponse(buffer, DatIterations.EndOfRetail);

            CollectionAssert.AreEqual(expected, buffer.AsSpan(0, length).ToArray());
        }

        [TestMethod]
        public void LoginComplete_MatchesTheRetailClients()
        {
            // From a retail capture: the 16th action of a world session.
            var buffer = new byte[LoginMessages.MaxLength];
            var length = LoginMessages.WriteGameAction(buffer, sequence: 16, GameActionType.LoginComplete, default);

            Assert.AreEqual("B1F7000010000000A1000000", Convert.ToHexString(buffer, 0, length));
        }

        [TestMethod]
        public void EnterWorld_IsReadByAcesReader()
        {
            var buffer = new byte[LoginMessages.MaxLength];
            var length = LoginMessages.WriteEnterWorld(buffer, 0x5018D200, "testaccount");

            // The length is a multiple of 4: the string is padded.
            Assert.AreEqual(24, length);

            using (var reader = new BinaryReader(new MemoryStream(buffer, 0, length)))
            {
                Assert.AreEqual((uint)GameMessageOpcode.CharacterEnterWorld, reader.ReadUInt32());
                Assert.AreEqual(0x5018D200u, reader.ReadUInt32());
                Assert.AreEqual("testaccount", reader.ReadString16L());
                Assert.AreEqual(length, reader.BaseStream.Position);
            }
        }

        [TestMethod]
        public void CharacterList_Parses()
        {
            var message = TestMessages.CharacterList("testaccount", 11, (0x50000001, "First"), (0x50000002, "+Second One"));

            Assert.IsTrue(CharacterList.TryParse(message, out var list));
            Assert.AreEqual(2, list.Characters.Count);
            Assert.AreEqual(new CharacterIdentity(0x50000001, "First", 0), list.Characters[0]);
            Assert.AreEqual(new CharacterIdentity(0x50000002, "+Second One", 0), list.Characters[1]);
            Assert.AreEqual(11u, list.SlotCount);
            Assert.AreEqual("testaccount", list.AccountName);
            Assert.IsTrue(list.UseTurbineChat);
            Assert.IsTrue(list.HasThroneOfDestiny);
        }

        [TestMethod]
        public void CharacterList_RefusesWhatItCannotRead()
        {
            var message = TestMessages.CharacterList("testaccount", 11, (0x50000001, "First"));

            // Every shorter length, another message, and a count the message can't hold.
            for (var length = 0; length < message.Length; length++)
                Assert.IsFalse(CharacterList.TryParse(message.AsSpan(0, length), out _), $"A {length}-byte message was accepted.");

            Assert.IsFalse(CharacterList.TryParse(TestMessages.ServerName("Test", 1, 2), out _));

            BitConverter.TryWriteBytes(message.AsSpan(8), 0x7FFFFFFF);
            Assert.IsFalse(CharacterList.TryParse(message, out _));
        }

        [TestMethod]
        public void ServerName_Parses()
        {
            Assert.IsTrue(ServerInfo.TryParse(TestMessages.ServerName("Frostfell", 78, -1), out var info));
            Assert.AreEqual(new ServerInfo("Frostfell", 78, -1), info);

            Assert.IsFalse(ServerInfo.TryParse(TestMessages.Interrogation(), out _));
        }

        [TestMethod]
        public void LoginRequest_WritesCustomClientVersion()
        {
            var eor = new byte[256];
            var eorLen = ACE.Networking.Client.Protocol.LoginRequest.Write(eor, "acct", "pass", 12345u);
            var custom = new byte[256];
            var customLen = ACE.Networking.Client.Protocol.LoginRequest.Write(custom, "acct", "pass", 12345u, "c119");

            Assert.AreEqual(eorLen, customLen);
            Assert.AreEqual("1802", System.Text.Encoding.ASCII.GetString(eor, 2, 4));
            Assert.AreEqual("c119", System.Text.Encoding.ASCII.GetString(custom, 2, 4));
        }
    }
}
