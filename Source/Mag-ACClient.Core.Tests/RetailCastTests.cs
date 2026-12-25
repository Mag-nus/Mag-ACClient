using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameActions;
using ACE.Networking.Common.Messages.GameMessages;

using Mag_ACClient.Core.Networking;
using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests
{
    /// <summary>
    /// Asks the client about every spell cast in retail captures: whether it would cast it, on whom, and with what message.
    /// The captures aren't in the repository: they are looked for in a "resources" folder beside it, and the tests are inconclusive without them.
    /// </summary>
    [TestClass]
    public class RetailCastTests
    {
        /// <summary>
        /// What the captures had, and what the client made of it.
        /// </summary>
        private sealed class Totals
        {
            public int Captures;
            public int OnTheCaster;
            public int OnOthers;
            public int Untargeted;

            /// <summary>
            /// Casts the client wouldn't have asked for, where the retail client did: of a spell the character didn't know, which the retail server
            /// refused, or on something the server had just taken away.
            /// </summary>
            public int UnknownSpells;
            public int GoneTargets;

            public int Gives;

            public readonly List<string> Failures = new List<string>();

            public void Print()
            {
                Console.WriteLine($"  {Captures} captures: {OnTheCaster} casts on the caster, {OnOthers} on others and {Untargeted} without a target, as retail sent them");
                Console.WriteLine($"  declined: {UnknownSpells} of a spell the character didn't know, {GoneTargets} on something gone");
                Console.WriteLine($"  {Gives} gives rebuilt byte for byte, {Failures.Count} failures");
            }
        }

        [TestMethod]
        [DataRow("02-05-2017/Asherons-Call-packet-logs/pkt_2017-1-30_1485809049_log.pcap", DisplayName = "On items")]
        [DataRow("02-05-2017/The-Scuba-Squad-02-05-2017-Random-Logs/pkt_2017-1-27_1485528236_log.pcap", DisplayName = "On creatures, and gives")]
        [DataRow("02-02-2017/Dr_Doom_Random_Running_Around/pkt_2017-1-29_1485726334_log.pcap", DisplayName = "Without a target")]
        public void EveryCast_IsOneTheClientWouldSend(string capture)
        {
            var path = CaptureMessages.Find(capture);
            if (path == null)
                Assert.Inconclusive($"Capture not found: {capture}");

            var totals = new Totals();
            Run(path, totals);

            Console.WriteLine(capture);
            totals.Print();

            Assert.AreEqual(0, totals.Failures.Count, string.Join(Environment.NewLine, totals.Failures.Take(20)));
            Assert.AreEqual(0, totals.UnknownSpells + totals.GoneTargets);
            Assert.IsTrue(totals.OnOthers + totals.Untargeted > 0);
        }

        /// <summary>
        /// A wider run, for when the object table or the rules for a cast change: every capture under a folder of the capture collection.
        /// Set ACE_CAPTURE_SWEEP to the folder, relative to the collection, and optionally ACE_CAPTURE_SWEEP_LIMIT to the number of files to read.
        /// </summary>
        [TestMethod]
        public void Casts_AcrossAFolderOfCaptures_AreOnesTheClientWouldSend()
        {
            var folder = Environment.GetEnvironmentVariable("ACE_CAPTURE_SWEEP");
            if (string.IsNullOrEmpty(folder))
                Assert.Inconclusive("ACE_CAPTURE_SWEEP isn't set.");

            var path = CaptureMessages.Find(folder);
            if (path == null)
                Assert.Inconclusive($"Folder not found: {folder}");

            var limit = int.TryParse(Environment.GetEnvironmentVariable("ACE_CAPTURE_SWEEP_LIMIT"), out var parsed) ? parsed : int.MaxValue;
            var files = Directory.EnumerateFiles(path, "*.pcap", SearchOption.AllDirectories).OrderBy(file => file, StringComparer.Ordinal).Take(limit).ToList();

            var totals = new Totals();

            foreach (var file in files)
            {
                try
                {
                    Run(file, totals);
                }
                catch (InvalidDataException)
                {
                    // A capture that isn't a whole session, which the transport tests account for.
                }
            }

            Console.WriteLine($"{files.Count} files");
            totals.Print();

            Assert.AreEqual(0, totals.Failures.Count, string.Join(Environment.NewLine, totals.Failures.Take(20)));
        }

        private static void Run(string path, Totals totals)
        {
            totals.Captures++;

            var objects = new ObjectTable(ObjectTracking.All);
            var character = new CharacterState();
            var rules = new SpellRules(DatFiles.Physics.Spells, DatFiles.Physics.Skills, objects, character);
            string accountName = null;

            foreach (var message in CaptureMessages.Read(path))
            {
                var data = message.Data;

                if (message.FromServer)
                {
                    ArrivedMessage arrived = message.ToInbound();
                    if (arrived.TryRead(out GameMessageCharacterList characters))
                        accountName = characters.AccountName;

                    objects.Process(arrived, message.Time);
                    character.Process(arrived);
                    continue;
                }

                if (message.Opcode == (uint)GameMessageOpcode.CharacterEnterWorld && data.Length >= 8)
                {
                    var playerId = BitConverter.ToUInt32(data, 4);
                    objects.Reset(playerId);
                    character.Reset(playerId);
                    continue;
                }

                // Without the account's name and the character's description, which a capture begun in the middle lacks, there is nothing to go by.
                if (message.Opcode != (uint)GameMessageOpcode.GameAction || data.Length < 16 || accountName == null || character.Description == null)
                    continue;

                var where = $"{Path.GetFileName(path)}, packet {message.Packet}";

                switch ((GameActionType)BitConverter.ToUInt32(data, 8))
                {
                    case GameActionType.CastTargetedSpell:
                        CheckCast(rules, objects, accountName, data, BitConverter.ToUInt32(data, 16), BitConverter.ToUInt32(data, 12), where, totals);
                        break;

                    case GameActionType.CastUntargetedSpell:
                        CheckCast(rules, objects, accountName, data, BitConverter.ToUInt32(data, 12), 0, where, totals);
                        break;

                    case GameActionType.GiveObjectRequest:
                        var give = new GameActionGiveObjectRequest(BitConverter.ToUInt32(data, 12), BitConverter.ToUInt32(data, 16), BitConverter.ToInt32(data, 20));
                        if (Compare(give, data, where, totals))
                            totals.Gives++;

                        break;
                }
            }
        }

        private static void CheckCast(SpellRules rules, ObjectTable objects, string accountName, byte[] data, uint spellId, uint targetId, string where, Totals totals)
        {
            var problem = rules.WhyNotCast(spellId, targetId, accountName, out var castOn);

            if (problem != null)
            {
                if (problem.StartsWith("The character doesn't know", StringComparison.Ordinal))
                    totals.UnknownSpells++;
                else if (problem == "The client doesn't know of the target.")
                    totals.GoneTargets++;
                else
                    totals.Failures.Add($"{where}: retail cast {spellId} on {targetId:X8}, and the client wouldn't: {problem}");

                return;
            }

            if (castOn == 0)
            {
                if (Compare(new GameActionCastUntargetedSpell(spellId), data, where, totals))
                    totals.Untargeted++;
            }
            else if (Compare(new GameActionCastTargetedSpell(castOn, spellId), data, where, totals))
            {
                if (castOn == objects.PlayerId)
                    totals.OnTheCaster++;
                else
                    totals.OnOthers++;
            }
        }

        private static bool Compare<T>(in T ours, byte[] theirs, string where, Totals totals) where T : IGameAction<T>
        {
            var written = RecordingSender.WriteAction(BitConverter.ToUInt32(theirs, 4), ours);
            if (written.AsSpan().SequenceEqual(theirs))
                return true;

            totals.Failures.Add($"{where}: retail sent {Convert.ToHexString(theirs)} and the client would send {Convert.ToHexString(written)}");
            return false;
        }
    }
}
