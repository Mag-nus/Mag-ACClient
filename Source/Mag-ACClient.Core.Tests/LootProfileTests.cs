using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Common;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.GameMessages;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Core.LootProfiles;
using Mag_ACClient.Core.Networking;
using Mag_ACClient.Core.Scripting;
using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests
{
    /// <summary>
    /// Virindi Tank's loot profiles: reading a .utl file, and what each kind of requirement asks of an item.
    /// </summary>
    [TestClass]
    public class LootProfileTests
    {
        private const uint Item = 0x80000060;
        private const uint Coins = 0x80000061;
        private const uint MoreCoins = 0x80000062;

        private const int MaxDamage = 218103842;
        private const int Variance = 167772171;
        private const int AttackBonus = 167772172;

        private static readonly TimeSpan timeout = TestWorld.Timeout;

        private string directory;
        private uint stamp = 2;

        [TestInitialize]
        public void MakeADirectory()
        {
            directory = Directory.CreateTempSubdirectory("mag-acclient-").FullName;
        }

        [TestCleanup]
        public void RemoveTheDirectory()
        {
            Directory.Delete(directory, true);
        }

        // ---------------------------------------------------------------- the file

        [TestMethod]
        public void AProfile_IsReadToItsEnd()
        {
            var profile = LootProfile.Read(Profile(
                Rule("Coins", 1, Requirement(1, "^Pyreal$", "1")),
                Rule("Rest", 0)) + "SalvageCombine\r\n8\r\n1\r\n1-10\r\n");

            Assert.AreEqual(2, profile.Rules.Count);
            Assert.AreEqual("Coins", profile.Rules[0].Name);
            Assert.AreEqual(LootProfileAction.Keep, profile.Rules[0].Action);
            Assert.AreEqual(1, profile.Rules[0].Requirements.Count);
            Assert.AreEqual("Rest", profile.Rules[1].Name);
            Assert.AreEqual(LootProfileAction.NoLoot, profile.Rules[1].Action);
            Assert.AreEqual(0, profile.Problems.Count);
        }

        /// <summary>
        /// The first files had no header, no expressions and no lengths.
        /// </summary>
        [TestMethod]
        public void AnOldProfile_IsRead()
        {
            var profile = LootProfile.Read("2\nKits\n0;10;1;3\n12\nHealing Kit\n1\n5\n19\nRest\n0;2\n");

            Assert.AreEqual(2, profile.Rules.Count);
            Assert.AreEqual(LootProfileAction.KeepUpTo, profile.Rules[0].Action);
            Assert.AreEqual(12, profile.Rules[0].UpTo);
            Assert.AreEqual(2, profile.Rules[0].Requirements.Count);
            Assert.AreEqual(LootProfileAction.Salvage, profile.Rules[1].Action);
        }

        [TestMethod]
        [DataRow("", "line 0: the file ends too early")]
        [DataRow("hello\r\n", "line 1: a loot profile begins with UTL")]
        [DataRow("UTL\r\n2\r\n0\r\n", "line 3: it is of version 2, and only versions up to 1 are known")]
        [DataRow("UTL\r\n1\r\n-1\r\n", "line 3: it can't have -1 rules")]
        [DataRow("UTL\r\n1\r\n2\r\nA\r\n\r\n0;1\r\n", "line 6: the file ends too early")]
        [DataRow("UTL\r\n1\r\n1\r\nA\r\n\r\nkeep\r\n", "line 6: the rule 'A' doesn't say what to do")]
        [DataRow("UTL\r\n1\r\n1\r\nA\r\n\r\n0;1;3\r\n6\r\nmuch\r\n19\r\n", "line 8: 'much' isn't a whole number")]
        [DataRow("UTL\r\n1\r\n1\r\nA\r\n\r\n0;1;1\r\n6\r\n(a\r\n1\r\n", "line 8: '(a' isn't a pattern")]
        [DataRow("1\nA\n0;1;77\n5\n", "line 3: the rule 'A' has a requirement of kind 77, which isn't known")]
        public void WhatIsntAProfile_SaysWhere(string text, string expected)
        {
            var failure = Assert.ThrowsExactly<FormatException>(() => LootProfile.Read(text));
            StringAssert.StartsWith(failure.Message, expected);
        }

        /// <summary>
        /// Something in a profile that this client can't do doesn't spoil the rest of it, and is told.
        /// </summary>
        [TestMethod]
        public void WhatIsntSupported_IsTold_AndNeverFits()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                var profile = LootProfile.Read(Profile(
                    Rule("New", 1, Requirement(3000, "something", "of more", "lines")),
                    Rule("Color", 1, Requirement(15, "200", "0", "0", "10", "0.5", "Helm")),
                    Rule("Percent", 1, Requirement(6, "50")),
                    Rule("Header", 1, Requirement(3, "0", "218103832")),
                    Rule("Last", 3)));

                CollectionAssert.AreEqual(new[]
                {
                    "The rule 'New' has a requirement of kind 3000, which this client doesn't know.",
                    "The rule 'Color' asks for the color of a kind of armor, which VTClassic looks up in a list of its own that this client doesn't have.",
                    "The rule 'Percent' asks for a damage percentage, which no version of VTClassic works out.",
                    "The rule 'Header' asks for the number 218103832, which this client doesn't have.",
                }, profile.Problems.ToArray());

                var item = new ProfiledItem(Know(client, new WeenieDescription { Name = "Helm", Type = ItemType.Armor }), Appraise(), client);

                for (var i = 0; i < 3; i++)
                    Assert.IsFalse(profile.Rules[i].Fits(item));
            }
        }

        /// <summary>
        /// Real profiles: the samples in Mag-Plugins, where that repository is beside this one.
        /// </summary>
        [TestMethod]
        public void MagToolsSamples_AreRead()
        {
            var folder = FindSamples();
            if (folder == null)
                Assert.Inconclusive("Mag-Plugins' samples weren't found.");

            var files = Directory.GetFiles(folder, "*.utl");
            Assert.IsTrue(files.Length > 0);

            foreach (var file in files)
            {
                var profile = LootProfile.Read(File.ReadAllText(file));
                Console.WriteLine($"{Path.GetFileName(file)}: {string.Join(", ", profile.Rules.Select(rule => $"{rule.Name} ({rule.Action} {rule.UpTo}, {rule.Requirements.Count})"))}");

                Assert.IsTrue(profile.Rules.Count > 0, file);
                Assert.AreEqual(0, profile.Problems.Count, string.Join(Environment.NewLine, profile.Problems));
                Assert.IsTrue(profile.Rules.All(rule => Enum.IsDefined(rule.Action) && rule.Name.Length > 0), file);
            }
        }

        // ---------------------------------------------------------------- what is known without an examination

        [TestMethod]
        [DataRow(1, "^Fine.*Sword$|1", true)]
        [DataRow(1, "^Sword|1", false)]
        [DataRow(3, "4000|19", true)]
        [DataRow(3, "4001|19", false)]
        [DataRow(2, "4000|19", true)]
        [DataRow(2, "3999|19", false)]
        [DataRow(12, "350|5", true)]
        [DataRow(13, "350|5", false)]
        [DataRow(11, "1048576|218103822", true)]
        [DataRow(11, "2|218103822", false)]
        [DataRow(12, "273|218103808", true)]
        [DataRow(12, "4660|218103809", true)]
        [DataRow(12, "1|218103834", true)]
        [DataRow(5, "7,5|167772169", true)]
        [DataRow(5, "7.6|167772169", false)]
        [DataRow(4, "7.5|167772169", true)]
        [DataRow(7, "1", true)]
        [DataRow(7, "2", false)]
        [DataRow(1002, "0", true)]
        [DataRow(1002, "1", false)]
        [DataRow(1003, "0", true)]
        [DataRow(9999, "true", false)]
        [DataRow(9999, "false", true)]

        // What isn't magical has no spells, and only a missile weapon has a missile weapon's damage.
        [DataRow(0, "Blood Drinker", false)]
        [DataRow(8, "0", false)]
        [DataRow(9, "Blood||1", false)]
        [DataRow(2001, "0", false)]

        // The rest takes an examination.
        [DataRow(3, "0|28", null)]
        [DataRow(5, "1|29", null)]
        [DataRow(1, "mine|7", null)]
        [DataRow(10, "0", null)]
        [DataRow(2000, "0", null)]
        [DataRow(2007, "0", null)]
        public void ARequirement_LooksAtWhatIsKnown(int kind, string lines, bool? expected)
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                var sword = Know(client, new WeenieDescription
                {
                    Name = "Fine Steel Sword",
                    Type = ItemType.MeleeWeapon,
                    ClassId = 273,
                    IconId = 0x06001234,
                    Value = 4000,
                    Burden = 350,
                    Workmanship = 7.5f,
                    ValidLocations = EquipMask.MeleeWeapon,
                });

                Assert.AreEqual(expected, Fits(new ProfiledItem(sword, null, client), kind, lines));
            }
        }

        [TestMethod]
        [DataRow(ItemType.MeleeWeapon, ObjectDescriptionFlag.None, 1)]
        [DataRow(ItemType.Armor, ObjectDescriptionFlag.Inscribable, 2)]
        [DataRow(ItemType.Caster, ObjectDescriptionFlag.None, 31)]
        [DataRow(ItemType.PromissoryNote, ObjectDescriptionFlag.None, 15)]
        [DataRow(ItemType.TinkeringMaterial, ObjectDescriptionFlag.None, 39)]
        [DataRow(ItemType.Misc, ObjectDescriptionFlag.Healer, 29)]
        [DataRow(ItemType.Misc, ObjectDescriptionFlag.Lockpick, 30)]
        [DataRow(ItemType.Container, ObjectDescriptionFlag.RequiresPackSlot, 38)]
        [DataRow(ItemType.Container, ObjectDescriptionFlag.Openable, 10)]
        [DataRow(ItemType.Container, ObjectDescriptionFlag.Corpse | ObjectDescriptionFlag.Openable, 27)]
        [DataRow(ItemType.Creature, ObjectDescriptionFlag.Attackable, 5)]
        [DataRow(ItemType.Creature, ObjectDescriptionFlag.None, 37)]
        [DataRow(ItemType.Creature, ObjectDescriptionFlag.Player | ObjectDescriptionFlag.Attackable, 24)]
        [DataRow(ItemType.Creature, ObjectDescriptionFlag.Vendor, 25)]
        [DataRow(ItemType.Writable, ObjectDescriptionFlag.Book, 33)]
        [DataRow(ItemType.Writable, ObjectDescriptionFlag.Book | ObjectDescriptionFlag.Inscribable, 34)]
        [DataRow(ItemType.Writable, ObjectDescriptionFlag.Book | ObjectDescriptionFlag.Stuck, 35)]
        [DataRow(ItemType.None, ObjectDescriptionFlag.None, 0)]
        public void AnItem_HasDecalsClass(ItemType type, ObjectDescriptionFlag flags, int expected)
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                var known = Know(client, new WeenieDescription { Name = "Thing", Type = type, ObjectFlags = flags });
                Assert.AreEqual((DecalObjectClass)expected, DecalObjectClasses.Of(known));
            }
        }

        // ---------------------------------------------------------------- what an examination tells

        [TestMethod]
        [DataRow(3, "40|218103842", true)]
        [DataRow(3, "41|218103842", false)]
        [DataRow(5, "0.5|167772171", true)]
        [DataRow(4, "0.49|167772171", false)]
        [DataRow(12, "44|218103840", true)]
        [DataRow(12, "1|218103841", true)]
        [DataRow(12, "2|218103838", true)]
        [DataRow(12, "150|160", true)]
        [DataRow(5, "1.1|29", true)]
        [DataRow(5, "1.11|29", false)]
        [DataRow(1, "^This is mine|7", true)]

        // What it doesn't have counts as nothing.
        [DataRow(12, "0|28", true)]
        [DataRow(3, "1|28", false)]
        [DataRow(5, "0|147", true)]
        [DataRow(1, "^$|8", true)]

        // The least it does is half of the most.
        [DataRow(10, "20", true)]
        [DataRow(10, "20.1", false)]

        // Its cantrip, Major Blood Thirst, adds 4 to the most: (22 + 44) / 2.
        [DataRow(2003, "44|218103842", true)]
        [DataRow(2003, "45|218103842", false)]
        [DataRow(2000, "33", true)]
        [DataRow(2000, "33.1", false)]

        // Major Defender isn't on it, so its melee defense is its own.
        [DataRow(2005, "1.1|29", true)]
        [DataRow(2005, "1.11|29", false)]
        [DataRow(2003, "1|28", false)]

        // Two of the ratings, and one that a profile doesn't count.
        [DataRow(2007, "5", true)]
        [DataRow(2007, "6", false)]
        public void ARequirement_LooksAtTheExamination(int kind, string lines, bool expected)
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                Assert.AreEqual(expected, Fits(Sword(client), kind, lines));
            }
        }

        /// <summary>
        /// The most is 44 with the cantrip, half of which is the least. With the best spell it is 68, on average 68 x (0.9 x 0.75 + 0.2) = 59.5.
        /// Tinkered once already and not imbued, it takes eight more.
        /// </summary>
        [TestMethod]
        public void ATinkedWeapon_IsWorkedOut()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);

                // Without a material it can't be tinkered at all.
                Assert.AreEqual(59.5, BuffedValues.GetTinkedDamage(Sword(client, 0)), 0.0001);

                // Granite, which takes a fifth off what is between the least and the most, is better than one more on the most for as long as that
                // is more than about 1.5 of the average. By hand: five of granite, and then three of iron.
                var most = 68;
                var variance = 0.5;

                for (var i = 0; i < 8; i++)
                {
                    if ((most + 1) * (1.1 - 0.45 * variance) >= most * (1.1 - 0.45 * variance * 0.8))
                        most++;
                    else
                        variance *= 0.8;
                }

                var expected = most * (1.1 - 0.45 * variance);
                Assert.IsTrue(variance < 0.5 && most > 68);
                Assert.AreEqual(expected, BuffedValues.GetTinkedDamage(Sword(client)), 0.0001);
                Assert.IsTrue(Fits(Sword(client), 2006, (expected - 0.01).ToString(System.Globalization.CultureInfo.InvariantCulture)));
                Assert.IsFalse(Fits(Sword(client), 2006, (expected + 0.01).ToString(System.Globalization.CultureInfo.InvariantCulture)));

                // Four go to the defense, from 1.1, and two to the attack, from 1.04. That leaves two for the damage.
                Assert.IsTrue(Fits(Sword(client), 2008, "61|1.135|1.055"));
                Assert.IsFalse(Fits(Sword(client), 2008, "61|1.175|1.055"));
                Assert.IsFalse(Fits(Sword(client), 2008, (expected - 0.01).ToString(System.Globalization.CultureInfo.InvariantCulture) + "|1.135|1.055"));
            }
        }

        [TestMethod]
        public void ASpell_IsFoundByItsName()
        {
            if (DatFiles.Physics == null)
                Assert.Inconclusive("The dat files weren't found.");

            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server, DatFiles.Physics);
                var weenie = new WeenieDescription { Name = "Helm", Type = ItemType.Armor, UiEffects = UiEffects.Magical };
                var known = Know(client, weenie);

                Assert.IsNull(Fits(new ProfiledItem(known, null, client), 0, "Strength"));

                // Its own are Strength Self I and Endurance Self I. Another has been cast on it.
                var item = new ProfiledItem(known, Appraise(new GameEventIdentifyObjectResponse { Success = true, Spells = new uint[] { 2, 1349, 0x80000001 } }), client);

                Assert.IsTrue(Fits(item, 0, "^Strength Self"));
                Assert.IsFalse(Fits(item, 0, "^Strength Other"));
                Assert.IsTrue(Fits(item, 8, "2"));
                Assert.IsFalse(Fits(item, 8, "3"));
                Assert.IsTrue(Fits(item, 9, "Self||2"));
                Assert.IsTrue(Fits(item, 9, "Self|Endurance|1"));
                Assert.IsFalse(Fits(item, 9, "Self|Endurance|2"));
            }
        }

        // ---------------------------------------------------------------- its color

        [TestMethod]
        [DataRow(0xFF0000u, 0, 1, 1)]
        [DataRow(0x00FF00u, 120, 1, 1)]
        [DataRow(0x0000FFu, 240, 1, 1)]
        [DataRow(0xFF00FFu, 300, 1, 1)]
        [DataRow(0x808080u, 0, 0, 0.50196)]
        [DataRow(0xFF000000u, 0, 0, 0)]
        [DataRow(0x804020u, 20, 0.75, 0.50196)]
        public void AColor_HasItsHue(uint color, double hue, double saturation, double brightness)
        {
            var actual = ItemColor.From(color);
            Assert.AreEqual(hue, actual.Hue, 0.001);
            Assert.AreEqual(saturation, actual.Saturation, 0.001);
            Assert.AreEqual(brightness, actual.Brightness, 0.001);
        }

        [TestMethod]
        public void AnItemsPalettes_AreItsSlots()
        {
            if (DatFiles.Physics == null)
                Assert.Inconclusive("The dat files weren't found.");

            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server, DatFiles.Physics);

                // retail's own palette for a piece of armor's colors.
                var id = DatFiles.Physics.Data.PortalDat.AllFiles.Keys.Where(file => file >> 24 == 0x04).Order().First(file => client.Palettes(file).Colors.Count >= 2048);
                var color = client.Palettes(id).Colors[10 * 8 + 2 * 4];

                var known = Know(client, new WeenieDescription { Name = "Coat", Type = ItemType.Armor },
                    new ObjectAppearance { PaletteId = 0x0400007E, SubPalettes = new[] { new SubPaletteChange(0x040F0001, 0, 4), new SubPaletteChange(id, 10, 2) } });

                var item = new ProfiledItem(known, null, client);
                var palettes = item.GetPalettes();

                Assert.AreEqual(2, palettes.Count);
                Assert.IsNull(palettes[0].Color);
                Assert.AreEqual((id, color), palettes[1]);

                var similar = $"{color >> 16 & 0xFF}|{color >> 8 & 0xFF}|{color & 0xFF}|1|0.01";
                Assert.IsTrue(Fits(item, 14, similar));
                Assert.IsTrue(Fits(item, 16, similar + "|1"));
                Assert.IsFalse(Fits(item, 16, similar + "|0"));
                Assert.IsFalse(Fits(item, 14, $"{~color >> 16 & 0xFF}|{~color >> 8 & 0xFF}|{~color & 0xFF}|1|0.01"));
                Assert.IsTrue(Fits(item, 17, $"1|{id & 0xFFFFFF}"));
                Assert.IsFalse(Fits(item, 17, $"0|{id & 0xFFFFFF}"));
                Assert.IsFalse(Fits(item, 17, $"2|{id & 0xFFFFFF}"));
            }
        }

        // ---------------------------------------------------------------- for a script

        [TestMethod]
        public async Task AScript_LootsByAProfile()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);
                await server.SendAsync(TestWorld.Carried(Item, new WeenieDescription { Name = "Sword", Type = ItemType.MeleeWeapon, Value = 4000 }), GameMessageGroup.SmartboxQueue);
                await server.SendAsync(TestWorld.Carried(Coins, new WeenieDescription { Name = "Pyreal", Type = ItemType.Money, StackSize = 50, MaxStackSize = 25000 }),
                    GameMessageGroup.SmartboxQueue);
                await server.SendAsync(TestWorld.Carried(MoreCoins, new WeenieDescription { Name = "Pyreal", Type = ItemType.Money, StackSize = 50, MaxStackSize = 25000 }),
                    GameMessageGroup.SmartboxQueue);
                await WorldScript.WaitForAsync(() => client.Objects.TryGet(MoreCoins, out _), "the things");

                Directory.CreateDirectory(Path.Combine(directory, "files", "loot"));
                File.WriteAllText(Path.Combine(directory, "files", "loot", "mine.utl"), Profile(
                    Rule("Not known", 1, Requirement(3000, "x")),
                    Rule("Skill", 1, Requirement(1000, "100", "6")),
                    Rule("Good ones", 1, Requirement(7, "1"), Requirement(3, "60", MaxDamage.ToString())),
                    Rule("Salvage", 2, Requirement(3, "4000", "19")),
                    Rule("Few coins", 10, 50, Requirement(1, "^Pyreal$", "1"))));
                File.WriteAllText(Path.Combine(directory, "files", "no.utl"), "print('hello')");

                var log = new NamedLog();
                var path = Path.Combine(directory, "loot.lua");
                File.WriteAllText(path, $@"
                    print(loot.load('none.utl'))
                    print(loot.load('no.utl'))
                    print(loot.load('loot/mine.utl'))
                    print(loot.check({Coins}))
                    print(loot.check({Item}))
                    print(loot.check({Item}))
                    print(loot.check(5))
                    loot.rules({{ {{ sell = true }} }})
                    print(loot.check({Coins}))
                    loot.load('../mine.utl')");

                var script = new Script(client, path, log.Create("script"), filesFolder: Path.Combine(directory, "files"));
                script.Start();

                foreach (var damage in new uint[] { 60, 59 })
                {
                    await server.ReceiveActionAsync(GameActionType.IdentifyObject).WaitAsync(timeout);
                    await server.SendAsync(RecordingSender.WriteEvent(TestWorld.Character, stamp++, new GameEventIdentifyObjectResponse
                    {
                        ObjectId = Item,
                        Success = true,
                        Weapon = new WeaponProfile(DamageType.Slash, 30, Skill.HeavyWeapons, damage, 0.5, 1, 1, 0, 1, 0),
                    }));
                }

                await script.Completion.WaitAsync(timeout);
                CollectionAssert.AreEqual(new[]
                {
                    "Information: false\tthere is no file 'none.utl'",
                    "Information: false\tline 1: a loot profile begins with UTL",
                    "Warning: loot/mine.utl: The rule 'Not known' has a requirement of kind 3000, which this client doesn't know.",
                    "Warning: loot/mine.utl: 1 of its rules ask for a spell's name, a skill or a color. That takes the dat files, so nothing fits them.",
                    "Information: true",

                    // It has 50 others already.
                    "Information: leave\t5\tFew coins",
                    "Information: keep\t3\tGood ones",
                    "Information: salvage\t4\tSalvage",
                    "Information: nil\tthe client doesn't know that object",
                    "Information: sell\t1",
                }, log.Entries.Where(entry => entry.StartsWith("[script] ", StringComparison.Ordinal) && !entry.Contains("Script loot.lua")).Select(entry => entry.Substring(9)).ToArray(),
                    string.Join("\n", log.Entries));

                Assert.AreEqual(ScriptStatus.Failed, script.Status);
                StringAssert.Contains(script.Error, "loot.load");

                await client.DisposeAsync();
            }
        }

        /// <summary>
        /// Every character that goes by a file has the same copy of it, until the file changes.
        /// </summary>
        [TestMethod]
        public void AFile_IsReadOnce()
        {
            var path = Path.Combine(directory, "one.utl");
            File.WriteAllText(path, Profile(Rule("A", 1)));

            var first = LootProfileCache.Load(path);
            Assert.AreSame(first, LootProfileCache.Load(path));

            File.WriteAllText(path, Profile(Rule("B", 1)));
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(1));

            Assert.AreEqual("B", LootProfileCache.Load(path).Rules[0].Name);
            GC.KeepAlive(first);
        }

        // ---------------------------------------------------------------- helpers

        private static string Profile(params string[] rules)
        {
            return $"UTL\r\n1\r\n{rules.Length}\r\n{string.Concat(rules)}";
        }

        private static string Rule(string name, int action, params (int Kind, string Data)[] requirements)
        {
            return Rule(name, action, null, requirements);
        }

        private static string Rule(string name, int action, int? upTo, params (int Kind, string Data)[] requirements)
        {
            var kinds = string.Concat(requirements.Select(requirement => $";{requirement.Kind}"));
            var data = string.Concat(requirements.Select(requirement => $"{requirement.Data.Length}\r\n{requirement.Data}"));

            return $"{name}\r\n\r\n0;{action}{kinds}\r\n{(upTo == null ? null : $"{upTo}\r\n")}{data}";
        }

        private static (int Kind, string Data) Requirement(int kind, params string[] lines)
        {
            return (kind, string.Concat(lines.Select(line => line + "\r\n")));
        }

        /// <param name="lines">The requirement's lines, with | between them.</param>
        private static bool? Fits(ProfiledItem item, int kind, string lines)
        {
            var profile = LootProfile.Read(Profile(Rule("It", 1, Requirement(kind, lines.Split('|')))));
            Assert.AreEqual(0, profile.Problems.Count, string.Join(Environment.NewLine, profile.Problems));

            var fits = profile.Rules[0].Fits(item);
            Assert.AreEqual(fits == null ? null : fits.Value ? 0 : -1, profile.Find(item));
            return fits;
        }

        /// <summary>
        /// Tells a client of an object, as the server does, and returns what it knows of it.
        /// </summary>
        private static KnownObject Know(GameClient client, WeenieDescription weenie, ObjectAppearance appearance = default)
        {
            client.Objects.Process(new ArrivedMessage(GameMessageGroup.SmartboxQueue, RecordingSender.Write(new GameMessageObjectCreate
            {
                ObjectId = Item,
                Appearance = appearance,
                Physics = new PhysicsDescription { Sequences = new ObjectSequences(1, 1, 1, 1, 1, 1, 1, 1, 1) },
                Weenie = weenie,
            })), 0);

            Assert.IsTrue(client.Objects.TryGet(Item, out var known));
            return known;
        }

        private static ProfiledItem Sword(GameClient client, MaterialType material = MaterialType.Steel)
        {
            var known = Know(client, new WeenieDescription
            {
                Name = "Sword",
                Type = ItemType.MeleeWeapon,
                Material = material == 0 ? null : material,
                UiEffects = UiEffects.Magical,
            });

            return new ProfiledItem(known, Appraise(new GameEventIdentifyObjectResponse
            {
                Success = true,
                Ints = new[]
                {
                    new IntPropertyValue(PropertyInt.WieldDifficulty, 150),
                    new IntPropertyValue(PropertyInt.NumTimesTinkered, 1),
                    new IntPropertyValue(PropertyInt.GearDamage, 2),
                    new IntPropertyValue(PropertyInt.GearMaxHealth, 3),
                    new IntPropertyValue(PropertyInt.GearNetherResist, 9),
                },
                Floats = new[] { new FloatPropertyValue(PropertyFloat.WeaponDefense, 1.1) },
                Strings = new[] { new StringPropertyValue(PropertyString.Inscription, "This is mine.") },
                Weapon = new WeaponProfile(DamageType.Slash, 30, Skill.HeavyWeapons, 40, 0.5, 1, 1, 0, 1.04, 0),
                Spells = new uint[] { 2586, 1605 },
            }), client);
        }

        private static AppraisedItem Appraise(GameEventIdentifyObjectResponse? answer = null)
        {
            return new AppraisedItem(answer ?? new GameEventIdentifyObjectResponse { Success = true });
        }

        private static string FindSamples()
        {
            for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder != null; folder = folder.Parent)
            {
                var samples = Path.Combine(folder.FullName, "Mag-Plugins", "docs", "Mag-Tools", "Samples");

                if (Directory.Exists(samples))
                    return samples;
            }

            return null;
        }
    }
}
