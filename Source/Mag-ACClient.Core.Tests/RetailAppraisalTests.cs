using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Core.Networking;
using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests
{
    /// <summary>
    /// Reads what retail servers told about items that players examined, and checks that the numbers a loot rule goes by make sense.
    /// The captures aren't in the repository: they are looked for in a "resources" folder beside it, and the tests are inconclusive without them.
    /// </summary>
    [TestClass]
    public class RetailAppraisalTests
    {
        private sealed class Totals
        {
            public int Captures;
            public int Items;
            public int Weapons;
            public int Casters;
            public int Armor;
            public int WithSpells;
            public int Enchanted;
            public int WithRequirement;
            public int InASet;

            /// <summary>
            /// Items that the character couldn't tell all about.
            /// </summary>
            public int Unsuccessful;

            public readonly List<string> Failures = new List<string>();
            public readonly List<string> Examples = new List<string>();

            public void Print()
            {
                Console.WriteLine($"  {Captures} captures: {Items} items examined, {Unsuccessful} without success");
                Console.WriteLine($"  {Weapons} weapons, {Casters} casters with a damage bonus, {Armor} with armor, {InASet} of a set");
                Console.WriteLine($"  {WithSpells} with spells of their own, {Enchanted} with spells cast on them, {WithRequirement} with a level or a skill to wield them");
                Console.WriteLine($"  {Failures.Count} failures");

                foreach (var example in Examples.Take(12))
                    Console.WriteLine("  example: " + example);

                foreach (var failure in Failures.Take(20))
                    Console.WriteLine("  failure: " + failure);
            }
        }

        [TestMethod]
        [DataRow("02-03-2017/Tiderius-playthrough-early-level-pcap-2017-01/pkt_2017-1-3_1483504905_log.pcap", DisplayName = "A new character's loot")]
        public void WhatIsToldOfAnItem_MakesSense(string capture)
        {
            var path = CaptureMessages.Find(capture);
            if (path == null)
                Assert.Inconclusive($"Capture not found: {capture}");

            var totals = new Totals();
            Run(path, totals);

            Console.WriteLine(capture);
            totals.Print();

            Assert.AreEqual(0, totals.Failures.Count, string.Join(Environment.NewLine, totals.Failures.Take(20)));
            Assert.IsTrue(totals.Items > 0);
        }

        /// <summary>
        /// A wider run, for when what is read from an appraisal changes: every capture under a folder of the collection.
        /// Set ACE_CAPTURE_SWEEP to the folder, relative to the collection, and optionally ACE_CAPTURE_SWEEP_LIMIT to the number of files to read.
        /// </summary>
        [TestMethod]
        public void WhatIsToldOfAnItem_AcrossAFolderOfCaptures_MakesSense()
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

            Console.WriteLine(folder);
            totals.Print();

            Assert.AreEqual(0, totals.Failures.Count, string.Join(Environment.NewLine, totals.Failures.Take(20)));
            Assert.IsTrue(totals.Items > 0);
        }

        private static void Run(string path, Totals totals)
        {
            totals.Captures++;

            var objects = new ObjectTable(ObjectTracking.All);

            foreach (var message in CaptureMessages.Read(path))
            {
                if (!message.FromServer)
                {
                    if (message.Opcode == (uint)GameMessageOpcode.CharacterEnterWorld && message.Data.Length >= 8)
                        objects.Reset(BitConverter.ToUInt32(message.Data, 4));

                    continue;
                }

                ArrivedMessage arrived = message.ToInbound();
                objects.Process(arrived, message.Time);

                if (!arrived.TryReadEvent(out GameEventIdentifyObjectResponse appraisal) || appraisal.Creature != null || appraisal.Hook != null)
                    continue;

                if (objects.TryGet(appraisal.ObjectId, out var item) && ObjectClasses.IsItem(item))
                    Check(item, appraisal, $"{Path.GetFileName(path)}, packet {message.Packet}: {item.Name}", totals);
            }
        }

        private static void Check(KnownObject known, in GameEventIdentifyObjectResponse appraisal, string where, Totals totals)
        {
            var item = new AppraisedItem(appraisal);
            totals.Items++;

            if (!item.Success)
            {
                totals.Unsuccessful++;
                return;
            }

            var isCaster = (known.Weenie.Type & ItemType.Caster) != 0;
            var spells = DatFiles.Physics == null ? null : DatFiles.Physics.Spells;

            if (appraisal.Weapon is WeaponProfile weapon && !isCaster)
            {
                totals.Weapons++;
                totals.Examples.Add($"{known.Name}: {item.MinDamage} - {item.MaxDamage} {string.Join(", ", AppraisedItem.GetNames(item.DamageType))}, {item.Skill}, speed {item.Speed}, "
                    + $"attack {item.AttackBonus}, modifier {item.DamageModifier}, defense {item.MeleeDefense}/{item.MissileDefense}/{item.MagicDefense}, wield {item.WieldLevel}/{item.WieldSkill}");

                Expect(item.MinDamage <= item.MaxDamage && item.MinDamage >= 0, $"{item.MinDamage} - {item.MaxDamage} damage");
                Expect(item.MaxDamage <= 1000, $"{item.MaxDamage} damage");
                Expect(item.AttackBonus is >= -100 and <= 100, $"{item.AttackBonus} percent to attack");
                Expect(item.DamageModifier is >= -100 and <= 400, $"{item.DamageModifier} percent to damage");
            }

            foreach (var defense in new[] { item.MeleeDefense, item.MissileDefense, item.MagicDefense })
                Expect(defense is null or >= -100 and <= 100, $"{defense} percent to defense");

            Expect(item.ManaConversion is null or >= -100 and <= 1000, $"{item.ManaConversion} percent to mana conversion");

            if (isCaster && item.SpellDamage is double damage)
            {
                totals.Casters++;
                totals.Examples.Insert(0, $"{known.Name}: {damage} percent for {string.Join(", ", AppraisedItem.GetNames(item.DamageType))} spells, mana conversion {item.ManaConversion}, defense {item.MeleeDefense}");
                Expect(damage is >= -100 and <= 100, $"{damage} percent to spells");
            }

            if (item.ArmorLevel > 0)
                totals.Armor++;

            if (item.Spells.Count > 0)
                totals.WithSpells++;

            if (item.Enchantments.Count > 0)
                totals.Enchanted++;

            if (item.WieldLevel > 0 || item.WieldSkill > 0)
                totals.WithRequirement++;

            Expect(item.WieldLevel <= 275 && item.WieldSkill <= 500, $"level {item.WieldLevel} and skill {item.WieldSkill} to wield it");

            if (item.Set != EquipmentSet.Invalid)
            {
                totals.InASet++;
                Expect(Enum.IsDefined(item.Set), $"a set {item.Set}");
            }

            foreach (var spell in item.Spells.Concat(item.Enchantments))
                Expect(spells == null || spells.TryGet(spell, out _), $"no spell {spell}");

            void Expect(bool isRight, string what)
            {
                if (!isRight)
                    totals.Failures.Add($"{where}: {what}");
            }
        }
    }
}
