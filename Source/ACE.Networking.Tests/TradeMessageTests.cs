using System;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using ACE.Networking.Client.Messages;
using ACE.Networking.Common.GameEvent;

namespace ACE.Networking.Tests
{
    /// <summary>
    /// The server's word on a trade, the client's acceptance of one, and the server's word that the character died, against messages taken
    /// from retail captures.
    /// The trade is from 02-02-2017/CatDevnull-01-30-2107-Aerbax-Citadel/pkt_2017-1-30_1485844148_log.pcap.
    /// </summary>
    [TestClass]
    public class TradeMessageTests
    {
        private const string Header = "B0F70000" + "3DD71150";

        [TestMethod]
        public void AnUpdate_ReadsRetailEvents()
        {
            // The character asked for the trade, so it is the initiator.
            var update = Read(Header + "EC4C0000" + "FD010000" + "3DD71150" + "6D9C0B50" + "5349DEB60202C041");
            Assert.AreEqual(TradeUpdateKind.Registered, update.Kind);
            Assert.AreEqual(0x5011D73Du, update.InitiatorId);
            Assert.AreEqual(0x500B9C6Du, update.PartnerId);
            Assert.AreEqual(BitConverter.Int64BitsToDouble(0x41C00202B6DE4953), update.Stamp);

            update = Read(Header + "F14C0000" + "00020000" + "CE534AC8" + "01000000" + "00000000");
            Assert.AreEqual(TradeUpdateKind.ItemAdded, update.Kind);
            Assert.AreEqual(0xC84A53CEu, update.ItemId);
            Assert.AreEqual(TradeSide.Self, update.Side);
            Assert.AreEqual(0u, update.Position);

            update = Read(Header + "174D0000" + "02020000" + "6D9C0B50");
            Assert.AreEqual(TradeUpdateKind.Accepted, update.Kind);
            Assert.AreEqual(0x500B9C6Du, update.SourceId);

            // After a trade that went through, the server names nobody.
            update = Read(Header + "1F4D0000" + "05020000" + "00000000");
            Assert.AreEqual(TradeUpdateKind.Reset, update.Kind);
            Assert.AreEqual(0u, update.SourceId);

            update = Read(Header + "334D0000" + "FF010000" + "51040000");
            Assert.AreEqual(TradeUpdateKind.Closed, update.Kind);
            Assert.AreEqual((uint)WeenieError.TradeClosed, update.Reason);
        }

        [TestMethod]
        public void AnUpdate_ReadsTheEventsThatCaptureLacks()
        {
            var update = Read(Header + "02000000" + "01020000" + "CE534AC8" + "02000000");
            Assert.AreEqual(TradeUpdateKind.ItemRemoved, update.Kind);
            Assert.AreEqual(0xC84A53CEu, update.ItemId);
            Assert.AreEqual(TradeSide.Partner, update.Side);

            update = Read(Header + "03000000" + "03020000" + "6D9C0B50");
            Assert.AreEqual(TradeUpdateKind.Declined, update.Kind);
            Assert.AreEqual(0x500B9C6Du, update.SourceId);

            update = Read(Header + "04000000" + "07020000" + "CE534AC8" + "53040000");
            Assert.AreEqual(TradeUpdateKind.ItemFailed, update.Kind);
            Assert.AreEqual(0xC84A53CEu, update.ItemId);
            Assert.AreEqual((uint)WeenieError.TradeItemBeingTraded, update.Reason);

            Assert.AreEqual(TradeUpdateKind.AcceptanceCleared, Read(Header + "05000000" + "08020000").Kind);
        }

        [TestMethod]
        public void AnUpdate_IsNoOtherEvent_AndNoShortOne()
        {
            var registered = Convert.FromHexString(Header + "EC4C0000" + "FD010000" + "3DD71150" + "6D9C0B50" + "5349DEB60202C041");

            for (var cut = 0; cut < registered.Length; cut++)
                Assert.IsFalse(TradeUpdate.TryParse(registered.AsSpan(0, cut), out _), $"{cut} bytes");

            // The retail client's trade window opens on this one, and nothing about the trade changes.
            var opened = Convert.FromHexString(Header + "06000000" + "FE010000" + "6D9C0B50");
            Assert.IsFalse(TradeUpdate.TryParse(opened, out _));
            Assert.IsFalse(TradeUpdate.IsTradeUpdate(GameEventType.OpenTrade));
            Assert.IsTrue(TradeUpdate.IsTradeUpdate(GameEventType.ClearTradeAcceptance));
        }

        [TestMethod]
        public void AnAcceptance_HasTheRetailLayout()
        {
            var stamp = BitConverter.Int64BitsToDouble(0x41C00202B6DE4953);

            // What follows the action's opcode, sequence and type.
            // The five items are in the reverse of the order the server added them in, each at position 0.
            Assert.AreEqual("6D9C0B50" + "5349DEB60202C041" + "02000000" + "01000000" + "01000000" + "00000000" +
                "05000000" + "662284BE00000000" + "A1A379BE00000000" + "742284BE00000000" + "70444AC800000000" + "CE534AC800000000" + "00000000",
                Convert.ToHexString(TradeMessages.Accept(0x500B9C6D, stamp, 2, true, true, false,
                    new uint[] { 0xBE842266, 0xBE79A3A1, 0xBE842274, 0xC84A4470, 0xC84A53CE }, Array.Empty<uint>())));

            // 02-03-2017/Tiderius-playthrough-early-level-pcap-2017-01/pkt_2017-1-3_1483504905_log.pcap: only the partner offers something.
            Assert.AreEqual("87141450" + "B43185551EEEBF41" + "02000000" + "01000000" + "01000000" + "00000000" + "00000000" + "01000000" + "216D908100000000",
                Convert.ToHexString(TradeMessages.Accept(0x50141487, BitConverter.Int64BitsToDouble(0x41BFEE1E558531B4), 2, true, true, false,
                    Array.Empty<uint>(), new uint[] { 0x81906D21 })));
        }

        [TestMethod]
        public void ADeath_ReadsARetailMessage()
        {
            // 01-31-2017/AC-Packet-Data-Jungle-Souljah-LC/pkt_2017-1-29_1485710532_log.pcap
            var message = Convert.FromHexString("B0F70000" + "7D6C0750" + "CA080000" + "AC010000" +
                "2E0046726F7A656E20576967687420536F72636572657227732061747461636B2073746F707320796F7520636F6C6421");

            Assert.IsTrue(VictimNotification.TryParse(message, out var death, out var length));
            Assert.AreEqual(message.Length, length);
            Assert.AreEqual("Frozen Wight Sorcerer's attack stops you cold!", death.Text);
            Assert.IsFalse(VictimNotification.TryParse(message.AsSpan(0, message.Length - 1), out _));

            // The killer's notice has the same layout and is another event.
            message[12] = 0xAD;
            Assert.IsFalse(VictimNotification.TryParse(message, out _));
        }

        private static TradeUpdate Read(string hex)
        {
            var message = Convert.FromHexString(hex);

            Assert.IsTrue(TradeUpdate.TryParse(message, out var update, out var length), hex);
            Assert.AreEqual(message.Length, length, hex);
            return update;
        }
    }
}
