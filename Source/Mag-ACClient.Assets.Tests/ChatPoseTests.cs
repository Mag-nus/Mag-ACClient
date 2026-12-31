using System.Collections.Generic;
using System.IO;
using System.Text;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.DatLoader;
using ACE.Entity.Enum;

namespace Mag_ACClient.Assets.Tests
{
    [TestClass]
    public class ChatPoseTests
    {
        private static string FindDatFolder()
        {
            var dir = new DirectoryInfo(System.AppContext.BaseDirectory);
            while (dir != null)
            {
                var candidate = Path.Combine(dir.FullName, "Dats");
                if (File.Exists(Path.Combine(candidate, "client_portal.dat")))
                    return candidate;
                dir = dir.Parent;
            }
            return null;
        }

        [TestMethod]
        public void ChatPoseTable_AllRetailEntriesResolveToValidMotionCommands()
        {
            var datDir = FindDatFolder();
            if (datDir == null)
                Assert.Inconclusive("EoR DAT folder not found.");

            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            DatManager.Initialize(datDir, true);
            var table = DatManager.PortalDat.ChatPoseTable;
            Assert.IsNotNull(table);
            Assert.IsTrue(table.ChatPoseHash.Count >= 40, $"Expected retail ChatPoseTable entries, found {table.ChatPoseHash.Count}");

            var unresolved = new List<string>();
            foreach (var kv in table.ChatPoseHash)
            {
                var cmd = ChatPoseResolver.ResolveMotionCommand(kv.Value);
                if (cmd == MotionCommand.Invalid)
                    unresolved.Add($"{kv.Key} -> {kv.Value}");
            }

            Assert.AreEqual(0, unresolved.Count, "Unresolved ChatPoseTable commands: " + string.Join(", ", unresolved));
        }

        [TestMethod]
        public void ExtractSpeechPoses_ParsesAsteriskAndAngleBracketEmotesAndFormatsGender()
        {
            var datDir = FindDatFolder();
            if (datDir == null)
                Assert.Inconclusive("EoR DAT folder not found.");

            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            DatManager.Initialize(datDir, true);
            var table = DatManager.PortalDat.ChatPoseTable;

            var (remaining, poses) = ChatPoseResolver.ExtractSpeechPoses(table, "*wave* Hello <bowdeep>!");
            Assert.AreEqual("Hello !", remaining);
            Assert.AreEqual(2, poses.Count);
            Assert.AreEqual(MotionCommand.Wave, poses[0].Motion);
            Assert.AreEqual(MotionCommand.BowDeepState, poses[1].Motion);

            // only the first asterisk span of a line is looked at, and nothing is trimmed off a keyword
            (remaining, poses) = ChatPoseResolver.ExtractSpeechPoses(table, "*wave* hello *bow*");
            Assert.AreEqual("hello *bow*", remaining);
            Assert.AreEqual(1, poses.Count);
            (remaining, poses) = ChatPoseResolver.ExtractSpeechPoses(table, "*notapose* *wave*");
            Assert.AreEqual("*notapose* *wave*", remaining);
            Assert.AreEqual(0, poses.Count);
            (remaining, poses) = ChatPoseResolver.ExtractSpeechPoses(table, "* wave *");
            Assert.AreEqual("* wave *", remaining);
            Assert.AreEqual(0, poses.Count);

            // every angle bracket span is, and each brings the next asterisks into view
            (remaining, poses) = ChatPoseResolver.ExtractSpeechPoses(table, "<wave> a *bow* <bow> *wave*");
            Assert.AreEqual(4, poses.Count);
            Assert.AreEqual("a", remaining);

            Assert.AreEqual("shakes his fist.", ChatPoseResolver.FormatOtherEmote("shakes %p fist.", gender: 1));
            Assert.AreEqual("shakes her fist.", ChatPoseResolver.FormatOtherEmote("shakes %p fist.", gender: 2));
            Assert.AreEqual(MotionCommand.Ready, ChatPoseResolver.ResolveMotionCommand("ready"));
        }
    }
}
