using System;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Networking.Common;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameActions;
using ACE.Networking.Common.Messages.Structures;
using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests
{
    [TestClass]
    public class RetailTradeVendorBookTests
    {
        private const uint Character = TestWorld.Character;
        private const uint VendorId = 0x70001234;
        private const uint BookId = 0x80004321;
        private const uint ItemA = 0x80005001;
        private static readonly TimeSpan Timeout = TestWorld.Timeout;

        [TestMethod]
        public async Task InscriptionVendorAndBooks_SendRetailActions()
        {
            using var server = new ScriptedServer();
            var client = TestWorld.NewClient(server);
            await TestWorld.EnterAsync(server, client);

            // SetInscription (0x00BF).
            client.SetInscription(ItemA, "Forged in Holtburg");
            var inscrAct = await server.ReceiveActionAsync(GameActionType.SetInscription).WaitAsync(Timeout);
            Assert.IsTrue(TryReadAction(inscrAct, out GameActionSetInscription inscrMsg));
            Assert.AreEqual(ItemA, inscrMsg.ObjectId);
            Assert.AreEqual("Forged in Holtburg", inscrMsg.Text);

            // Buy (0x005F) with pyreals and alternate currency; Sell (0x0060).
            var buyItems = new[] { new ItemProfile { Amount = 3, ObjectId = ItemA } };
            client.BuyFromVendor(VendorId, buyItems, alternateCurrencyId: 20630u);
            var buyAct = await server.ReceiveActionAsync(GameActionType.Buy).WaitAsync(Timeout);
            Assert.IsTrue(TryReadAction(buyAct, out GameActionBuy buyMsg));
            Assert.AreEqual(VendorId, buyMsg.VendorId);
            Assert.AreEqual(1, buyMsg.Items.Count);
            Assert.AreEqual(3, buyMsg.Items[0].Amount);
            Assert.AreEqual(ItemA, buyMsg.Items[0].ObjectId);
            Assert.AreEqual(20630u, buyMsg.AlternateCurrencyId);

            var sellItems = new[] { new ItemProfile { Amount = 1, ObjectId = ItemA } };
            client.SellToVendor(VendorId, sellItems);
            var sellAct = await server.ReceiveActionAsync(GameActionType.Sell).WaitAsync(Timeout);
            Assert.IsTrue(TryReadAction(sellAct, out GameActionSell sellMsg));
            Assert.AreEqual(VendorId, sellMsg.VendorId);
            Assert.AreEqual(1, sellMsg.Items.Count);
            Assert.AreEqual(ItemA, sellMsg.Items[0].ObjectId);

            // Books: RequestBookData (0x00AA), RequestBookPage (0x00AE), Add (0x00AC), Modify (0x00AB), Delete (0x00AD).
            client.RequestBookData(BookId);
            var dataAct = await server.ReceiveActionAsync(GameActionType.BookData).WaitAsync(Timeout);
            Assert.IsTrue(TryReadAction(dataAct, out GameActionBookData dataMsg));
            Assert.AreEqual(BookId, dataMsg.BookId);

            client.RequestBookPage(BookId, 0);
            var pageAct = await server.ReceiveActionAsync(GameActionType.BookPageData).WaitAsync(Timeout);
            Assert.IsTrue(TryReadAction(pageAct, out GameActionBookPageData pageMsg));
            Assert.AreEqual(BookId, pageMsg.BookId);
            Assert.AreEqual(0, pageMsg.Page);

            client.AddBookPage(BookId);
            var addPageAct = await server.ReceiveActionAsync(GameActionType.BookAddPage).WaitAsync(Timeout);
            Assert.IsTrue(TryReadAction(addPageAct, out GameActionBookAddPage addPageMsg));
            Assert.AreEqual(BookId, addPageMsg.BookId);

            client.ModifyBookPage(BookId, 1, "Chapter Two");
            var modPageAct = await server.ReceiveActionAsync(GameActionType.BookModifyPage).WaitAsync(Timeout);
            Assert.IsTrue(TryReadAction(modPageAct, out GameActionBookModifyPage modPageMsg));
            Assert.AreEqual(BookId, modPageMsg.BookId);
            Assert.AreEqual(1, modPageMsg.Page);
            Assert.AreEqual("Chapter Two", modPageMsg.Text);

            client.DeleteBookPage(BookId, 1);
            var delPageAct = await server.ReceiveActionAsync(GameActionType.BookDeletePage).WaitAsync(Timeout);
            Assert.IsTrue(TryReadAction(delPageAct, out GameActionBookDeletePage delPageMsg));
            Assert.AreEqual(BookId, delPageMsg.BookId);
            Assert.AreEqual(1, delPageMsg.Page);

            await client.DisposeAsync();
        }

        private static bool TryReadAction<T>(ReceivedMessage raw, out T parsed) where T : struct, IGameAction<T>
        {
            var reader = new MessageReader(raw.Data.AsSpan(12));
            return T.TryRead(ref reader, out parsed);
        }
    }
}
