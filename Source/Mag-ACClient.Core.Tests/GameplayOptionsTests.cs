using System;
using System.IO;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.DatLoader;
using ACE.Networking.Common;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameActions;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests
{
    /// <summary>
    /// The retail client's gameplay options, as it left them on a server. The types of their properties come from the portal dat.
    /// </summary>
    [TestClass]
    public class GameplayOptionsTests
    {
        // Version 2 and an array of 17 windows, most with a place and size, some also shown or hidden
        private const string Placed =
            "0200000000018C0000108C000010110000008B00001000008B0000100004860000108600001000000000870000108700001023000000880000108800" +
            "0010FA0000008900001089000010680000008B00001000048600001086000010000000008700001087000010910000008800001088000010FA000000" +
            "8900001089000010680000008B00001000048600001086000010000000008700001087000010FF0000008800001088000010FA000000890000108900" +
            "0010680000008B000010000486000010860000100000000087000010870000106D0100008800001088000010FA000000890000108900001068000000" +
            "8B000010000486000010860000109E0200008700001087000010580200008800001088000010620200008900001089000010780000008B0000100004" +
            "8600001086000010CA0300008700001087000010400100008800001088000010360100008900001089000010B10200008B0000100004860000108600" +
            "00101500000087000010870000106C0200008800001088000010710300008900001089000010BE0000008B00001000048600001086000010CA030000" +
            "87000010870000105C0100008800001088000010360100008900001089000010330200008B00001000048600001086000010CA030000870000108700" +
            "00106C0200008800001088000010360100008900001089000010840000008B0000100004860000108600001081030000870000108700001096020000" +
            "8800001088000010FF00000089000010890000103A0000008B00001000048600001086000010F00200008700001087000010B2020000880000108800" +
            "00109600000089000010890000101E0000008B00001000048600001086000010D60100008700001087000010B702000088000010880000102A030000" +
            "8900001089000010190000008B00001000028600001086000010030300008700001087000010440200008B000010000486000010860000109E020000" +
            "87000010870000107602000088000010880000106202000089000010890000105A0000008B0000100004860000108600001000000000870000108700" +
            "0010000000008800001088000010000A00008900001089000010380400008B0000100004860000108600001034030000870000108700001000000000" +
            "8800001088000010CC01000089000010890000101A000000";

        // The same, with 17 empty windows
        private const string Empty =
            "0200000000018C0000108C000010110000008B00001000008B00001000008B00001000008B00001000008B00001000008B00001000008B0000100000" +
            "8B00001000008B00001000008B00001000008B00001000008B00001000008B00001000008B00001000008B00001000008B00001000008B0000100000";

        // After a title for the first floating window, a filter for the main one and an inactive opacity
        private const string Chat =
            "0200000000028C0000108C000010110000008B00001000008B00001000028D0000108D0000100107460065006C006C006F0077007300010000000100" +
            "8A0000108A000010018B00001000008B00001000008B00001000008B00001000008B00001000008B00001000017F0000107F000010BFFF9FFB000000" +
            "008B00001000008B00001000008B00001000008B00001000008B00001000008B00001000008B00001000008B00001000008B00001000008000001080" +
            "0000109224493E00";

        [ClassInitialize]
        public static void OpenDats(TestContext context)
        {
            for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory != null; directory = directory.Parent)
            {
                var dats = Path.Combine(directory.FullName, "Dats");

                if (File.Exists(Path.Combine(dats, "client_portal.dat")))
                {
                    DatManager.Initialize(dats, loadCell: false);
                    return;
                }
            }

            Assert.Inconclusive("The portal dat was not found.");
        }

        [TestMethod]
        public void StoredOptions_AreWrittenBackByteForByte()
        {
            var block = Convert.FromHexString(Placed);
            var options = GameplayOptions.Read(block);

            var window = options.GetWindow(2);
            Assert.IsNotNull(window.X);
            Assert.IsNotNull(window.Height);

            // Setting what is there already makes the block be written anew
            options.SetWindow(2, window);
            var written = options.ToBytes();

            CollectionAssert.AreEqual(block, written.ToArray());
        }

        [TestMethod]
        public void StoredChatSettings_AreReadAndWrittenBack()
        {
            var block = Convert.FromHexString(Chat);
            var options = GameplayOptions.Read(block);

            Assert.AreEqual("Fellows", options.GetWindow(2).Title);
            Assert.AreEqual(0xFB9FFFBFul, options.GetWindow(8).Filter);
            Assert.IsNull(options.ActiveOpacity);
            Assert.IsTrue(options.InactiveOpacity is > 0.19f and < 0.2f);

            options.SetWindow(2, new GameplayWindow(Title: "Fellows"));
            var written = options.ToBytes().ToArray();

            // The message's padding stays behind the block that was read
            CollectionAssert.AreEqual(block.AsSpan(0, written.Length).ToArray(), written);
        }

        [TestMethod]
        public void ATitleAndAFilter_AreKeptAndAreReadByTheMessage()
        {
            var options = GameplayOptions.Read(Convert.FromHexString(Empty));

            options.SetWindow(3, new GameplayWindow(Filter: 0x8000000000000005, Title: "Fellows"));
            options.ActiveOpacity = 0.75f;
            var written = options.ToBytes();

            var again = GameplayOptions.Read(written);
            Assert.AreEqual(new GameplayWindow(Filter: 0x8000000000000005, Title: "Fellows"), again.GetWindow(3));
            Assert.AreEqual(0.75f, again.ActiveOpacity);
            Assert.IsNull(again.InactiveOpacity);

            // The message finds the end of the block by its own list of the types
            var writer = new MessageWriter(new byte[4096]);
            new PlayerOptions { GameplayOptions = written }.Write(ref writer);
            var reader = new MessageReader(writer.WrittenSpan);
            var received = PlayerOptions.Read(ref reader).GameplayOptions;

            Assert.IsFalse(reader.Failed);
            CollectionAssert.AreEqual(written.ToArray(), received.Span.Slice(0, written.Length).ToArray());
        }

        // The retail client drops a block whose tables aren't in the order of its own hash table's buckets
        [TestMethod]
        public void WhatIsSetLater_IsWrittenInTheRetailOrder()
        {
            var options = GameplayOptions.Read(Convert.FromHexString(Empty));
            options.SetWindow(2, new GameplayWindow(Visible: true));
            options.SetWindow(2, new GameplayWindow(10, 20, 300, 200, Filter: 1));
            options.SetWindow(2, new GameplayWindow(Title: "Fellows"));

            var written = Convert.ToHexString(options.ToBytes().Span);
            var previous = -1;

            // title, x, y, width, height, then the filter and visible, which share a bucket: the one added later goes first
            foreach (var id in new[] { "8D000010", "86000010", "87000010", "88000010", "89000010", "7F000010", "8A000010" })
            {
                var at = written.IndexOf(id, StringComparison.Ordinal);
                Assert.IsTrue(at > previous, id);
                previous = at;
            }
        }

        [TestMethod]
        public void ACharacterWithoutOptions_GetsThem()
        {
            var options = GameplayOptions.Read(ReadOnlyMemory<byte>.Empty);
            Assert.IsTrue(options.ToBytes().IsEmpty);

            var window = new GameplayWindow(10, 20, 300, 200, false);
            options.SetWindow(8, window);

            var written = options.ToBytes();
            Assert.AreEqual(window, GameplayOptions.Read(written).GetWindow(8));
            // the array of all 17 windows, as the retail client writes it
            StringAssert.Contains(Convert.ToHexString(written.Span), "8C0000108C00001011000000");
        }

        [TestMethod]
        public async Task AChangedWindow_IsSentWithTheCharactersOptions()
        {
            using var server = new ScriptedServer();
            var client = TestWorld.NewClient(server);

            Assert.IsFalse(client.Settings.SetWindow(8, new GameplayWindow(X: 10)));
            await TestWorld.EnterAsync(server, client);

            var window = new GameplayWindow(10, 20, 300, 200);
            Assert.IsTrue(client.Settings.SetWindow(8, window));
            Assert.AreEqual(window, client.Character.GetGameplayWindow(8));
            Assert.AreEqual(false, client.Character.SetGameplayWindow(8, window));

            client.Settings.SaveChanged();

            var sent = await server.ReceiveActionAsync(GameActionType.SetCharacterOptions).WaitAsync(TestWorld.Timeout);
            var reader = new MessageReader(sent.Data.AsSpan(12));
            Assert.IsTrue(GameActionSetCharacterOptions.TryRead(ref reader, out var action));
            Assert.AreEqual(window, GameplayOptions.Read(action.Options.GameplayOptions).GetWindow(8));
        }

        [TestMethod]
        public void ABlockThatCannotBeRead_IsKeptAsItCame()
        {
            // A property that the dat doesn't list
            var block = Convert.FromHexString("020000000001EEEEEE0FEEEEEE0F00000000");
            var options = GameplayOptions.Read(block);

            options.SetWindow(8, new GameplayWindow(X: 10));
            options.ActiveOpacity = 0.5f;

            Assert.IsFalse(options.CanChange);
            CollectionAssert.AreEqual(block, options.ToBytes().ToArray());
        }

        [TestMethod]
        public void ATableOfMoreBuckets_IsWrittenAsTheSmallest()
        {
            // A table of 23 buckets (size 1) that holds the two opacities
            var options = GameplayOptions.Read(Convert.FromHexString(
                "0200000001028100001081000010" + "0000803F" + "8000001080000010" + "0000003F"));

            options.ActiveOpacity = 0.75f;
            var written = options.ToBytes().ToArray();

            Assert.AreEqual(0, written[4]);
            Assert.AreEqual(0.75f, GameplayOptions.Read(written).ActiveOpacity);
        }

        [TestMethod]
        public void TheOpacitiesUntilThePlayerSetsThem_ComeFromTheDats()
        {
            Assert.AreEqual(0.5f, GameplayOptions.DefaultInactiveOpacity);
            Assert.AreEqual(1f, GameplayOptions.DefaultActiveOpacity);
        }
    }
}
