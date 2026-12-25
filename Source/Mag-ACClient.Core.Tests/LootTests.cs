using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Common;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Core.Scripting;
using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests
{
    /// <summary>
    /// A script's rules for loot, and what an appraisal tells it about an item, against the scripted server.
    /// </summary>
    [TestClass]
    public class LootTests
    {
        private const uint Character = TestWorld.Character;
        private const uint Sword = 0x80000060;
        private const uint Wand = 0x80000061;
        private const uint Coins = 0x80000062;
        private const uint Helm = 0x80000063;
        private const uint Kits = 0x80000064;
        private const uint MoreKits = 0x80000065;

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

        [TestMethod]
        public async Task TheFirstRuleThatFits_Decides_AndOnlyWhatNeedsItIsExamined()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);
                await CarryAsync(server, Sword, "Fine Sword", new WeenieDescription { Type = ItemType.MeleeWeapon, Value = 4000, Material = MaterialType.Steel, Workmanship = 7 });
                await CarryAsync(server, Wand, "Wand", new WeenieDescription { Type = ItemType.Caster, Value = 100 });
                await CarryAsync(server, Coins, "Pyreal", new WeenieDescription { Type = ItemType.Money, Value = 50, ClassId = 273, StackSize = 50, MaxStackSize = 25000 });
                await CarryAsync(server, Helm, "Helm", new WeenieDescription { Type = ItemType.Armor, Value = 900, Material = MaterialType.Iron, Workmanship = 3 });
                await WorldScript.WaitForAsync(() => client.Objects.TryGet(Helm, out _), "the things");

                var log = new NamedLog();
                var script = Start(client, log, $@"
                    loot.rules({{
                        {{ keep = true, name = {{ 'Pyreal', '*Trade Note*' }} }},
                        {{ keep = true, type = 'Weapon', max_damage = 60 }},
                        {{ salvage = true, material = 'Steel', workmanship = 7 }},
                        {{ sell = true, value = {{ min = 500, max = 1000 }}, armor = {{ max = 200 }} }},
                        {{ keep = true, type = {{ 'Caster', 'Gem' }}, spell_damage = 5, wield_level = {{ max = 150 }} }},
                    }})
                    print(loot.check({Coins}))
                    print(loot.check(inventory.find('Fine Sword')))
                    print(loot.check({Sword}))
                    print(loot.check({Helm}))
                    print(loot.check({Wand}))
                    print(loot.check({Wand}))
                    print(loot.check(12345))
                    loot.rules({{}})
                    print(loot.check({Coins}))");

                // The coins are decided by their name. The sword is examined for its damage: enough, and then not enough, so it is salvage.
                await AnswerAsync(server, Weapon(Sword, 61));
                await AnswerAsync(server, Weapon(Sword, 59));
                await AnswerAsync(server, new GameEventIdentifyObjectResponse { ObjectId = Helm, Success = true, Ints = new[] { new IntPropertyValue(PropertyInt.ArmorLevel, 200) } });

                // It takes a higher level than the rule allows, and then the character can't tell.
                await AnswerAsync(server, Caster(Wand, 1.08, 180, true));
                await AnswerAsync(server, Caster(Wand, 1.08, 150, false));

                await script.Completion.WaitAsync(timeout);
                Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);
                CollectionAssert.AreEqual(new[]
                {
                    "keep\t1",
                    "keep\t2",
                    "salvage\t3",
                    "sell\t4",
                    "leave",
                    "leave",
                    "nil\tthe client doesn't know that object",
                    "leave",
                }, Printed(log), string.Join("\n", log.Entries));

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task ARule_CanBeForSoManyOfAThing_AndForAnyPropertyOrSpell()
        {
            if (DatFiles.Physics == null)
                Assert.Inconclusive("The dat files weren't found.");

            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server, DatFiles.Physics);
                await TestWorld.EnterAsync(server, client);
                await CarryAsync(server, Kits, "Healing Kit", new WeenieDescription { Type = ItemType.Misc, StackSize = 3, MaxStackSize = 10 });
                await server.SendAsync(TestMessages.ItemCreate(MoreKits, "Healing Kit", 0x80000050, stackSize: 2, maxStackSize: 10), GameMessageGroup.SmartboxQueue);
                await CarryAsync(server, Helm, "Helm", new WeenieDescription { Type = ItemType.Armor });
                await WorldScript.WaitForAsync(() => client.Objects.TryGet(Helm, out _), "the things");

                var log = new NamedLog();
                var script = Start(client, log, $@"
                    local function check(id, rule)
                        rule.keep = true
                        loot.rules({{ rule }})
                        print(loot.check(id))
                    end
                    check({MoreKits}, {{ name = 'Healing Kit', up_to = 3 }})
                    check({MoreKits}, {{ name = 'Healing Kit', up_to = 4 }})
                    check({Kits}, {{ name = 'Healing Kit', up_to = 1 }})
                    check({Helm}, {{ spell = {{ 'Strength Self*', 'Flame Bolt I' }} }})
                    check({Helm}, {{ spell = 'Strength*', spell_count = 2 }})
                    check({Helm}, {{ spell_count = 2 }})
                    check({Helm}, {{ set = 'Adepts', GearDamage = {{ min = 2, max = 3 }}, Retained = false }})
                    check({Helm}, {{ SlayerCreatureType = {{ 'Olthoi', 'Undead' }}, Inscription = '*mine*' }})
                    check({Helm}, {{ GearCrit = {{ max = 5 }} }})
                    check({Helm}, {{ Retained = true }})");

                // Its own spells are Strength Self I and Endurance Self I. Strength Other I has been cast on it, and that doesn't count.
                for (var i = 0; i < 7; i++)
                {
                    await AnswerAsync(server, new GameEventIdentifyObjectResponse
                    {
                        ObjectId = Helm,
                        Success = true,
                        Ints = new[]
                        {
                            new IntPropertyValue(PropertyInt.EquipmentSetId, (int)EquipmentSet.Adepts),
                            new IntPropertyValue(PropertyInt.GearDamage, 3),
                            new IntPropertyValue(PropertyInt.SlayerCreatureType, (int)CreatureType.Undead),
                        },
                        Strings = new[] { new StringPropertyValue(PropertyString.Inscription, "This is mine.") },
                        Spells = new uint[] { 2, 1349, 0x80000001 },
                    });
                }

                await script.Completion.WaitAsync(timeout);
                Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);
                CollectionAssert.AreEqual(new[] { "leave", "keep\t1", "keep\t1", "keep\t1", "leave", "keep\t1", "keep\t1", "keep\t1", "leave", "leave" }, Printed(log),
                    string.Join("\n", log.Entries));

                await client.DisposeAsync();
            }
        }

        /// <summary>
        /// A mistake in a rule shows when the script sets it, and not when the first thing is looted.
        /// </summary>
        [TestMethod]
        [DataRow("{ keep = true, max_dmg = 5 }", "there is no condition called max_dmg")]
        [DataRow("{ name = 'Pyreal' }", "it has to say what to do: one of keep, salvage, sell, leave, such as keep = true")]
        [DataRow("{ keep = true, sell = true }", "it has both")]
        [DataRow("{ keep = 'yes' }", "keep can only be true")]
        [DataRow("{ keep = true, 'Pyreal' }", "everything in a rule needs a name, such as name = \"Pyreal\"")]
        [DataRow("{ keep = true, value = 'much' }", "value is a number, for at least that much, or { min = a number, max = a number }")]
        [DataRow("{ keep = true, value = { least = 5 } }", "value is a number, for at least that much, or { min = a number, max = a number }")]
        [DataRow("{ keep = true, value = {} }", "value is a number, for at least that much, or { min = a number, max = a number }")]
        [DataRow("{ keep = true, name = 5 }", "name is a text, or a list of texts")]
        [DataRow("{ keep = true, material = 'Steal' }", "material can't be 'Steal': there is no such name")]
        [DataRow("{ keep = true, type = 'Sword' }", "type can't be 'Sword': there is no such type")]
        [DataRow("{ keep = true, wcid = 'Sword' }", "wcid is a number, or a list of numbers")]
        [DataRow("{ keep = true, up_to = 0 }", "up_to is a whole number from 1")]
        [DataRow("{ keep = true, spell_count = 'two' }", "spell_count is a number, for at least that much, or { min = a number, max = a number }")]
        [DataRow("{ keep = true, spell = 'Strength*' }", "the names of spells are in the dat files, and the client was started without them")]
        [DataRow("{ keep = true, Retained = 1 }", "Retained is true or false")]
        public async Task ARuleWithAMistake_StopsTheScript(string rule, string expected)
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);

                var script = Start(client, new NamedLog(), "loot.rules({ { leave = true },\n" + rule + " })");
                await script.Completion.WaitAsync(timeout);

                Assert.AreEqual(ScriptStatus.Failed, script.Status);
                StringAssert.Contains(script.Error, "rule 2 of 'loot.rules': " + expected);

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        [DataRow("loot.check(5)", "loot.check needs rules: set them with loot.rules or loot.load first")]
        [DataRow("loot.rules({ keep = true })", "a list of rules, each in { } of its own, expected")]
        [DataRow("loot.rules('all')", "a list of rules expected")]
        public async Task LootWithoutRules_IsAMistake(string source, string expected)
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);

                var script = Start(client, new NamedLog(), source);
                await script.Completion.WaitAsync(timeout);
                StringAssert.Contains(script.Error, expected);

                await client.DisposeAsync();
            }
        }

        /// <summary>
        /// The numbers are those of the retail client's examination window.
        /// </summary>
        [TestMethod]
        public async Task AnAppraisal_HasTheNumbersThatTheRetailClientShows()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);

                var log = new NamedLog();
                var script = Start(client, log, $@"
                    local sword = appraise({Sword})
                    print(sword.min_damage, sword.max_damage, sword.damage_type, sword.skill, sword.speed)
                    print(sword.attack_bonus, sword.melee_defense, sword.missile_defense, sword.magic_defense)
                    print(sword.wield_level, sword.wield_skill, sword.properties.WieldSkillType, #sword.spells, sword.spells[1], #sword.enchantments, sword.enchantments[1])
                    local wand = appraise({Wand})
                    print(wand.spell_damage, wand.damage_type, wand.mana_conversion, wand.max_damage, wand.armor)
                    local helm = appraise({Helm})
                    print(helm.armor, helm.set, helm.protection.Slashing, helm.protection.Electric, helm.protection.Nether, helm.wield_level)");

                await AnswerAsync(server, new GameEventIdentifyObjectResponse
                {
                    ObjectId = Sword,
                    Success = true,
                    Ints = new[]
                    {
                        new IntPropertyValue(PropertyInt.WieldRequirements, (int)WieldRequirement.RawSkill),
                        new IntPropertyValue(PropertyInt.WieldSkillType, (int)Skill.HeavyWeapons),
                        new IntPropertyValue(PropertyInt.WieldDifficulty, 370),
                        new IntPropertyValue(PropertyInt.WieldRequirements2, (int)WieldRequirement.Level),
                        new IntPropertyValue(PropertyInt.WieldDifficulty2, 150),
                    },
                    Floats = new[] { new FloatPropertyValue(PropertyFloat.WeaponDefense, 1.15f), new FloatPropertyValue(PropertyFloat.WeaponMagicDefense, 1.005f) },
                    Spells = new uint[] { 2, 0x80000001 },
                    Weapon = new WeaponProfile(DamageType.Slash | DamageType.Pierce, 30, Skill.HeavyWeapons, 60, 0.4, 1, 1, 1, 1.12f, 0),
                });
                await AnswerAsync(server, Caster(Wand, 1.08, 0, true));
                await AnswerAsync(server, new GameEventIdentifyObjectResponse
                {
                    ObjectId = Helm,
                    Success = true,
                    Ints = new[] { new IntPropertyValue(PropertyInt.ArmorLevel, 250), new IntPropertyValue(PropertyInt.EquipmentSetId, (int)EquipmentSet.Defenders) },
                    Armor = new ArmorProfile(1.2f, 1, 1, 0.5f, 0.5f, 0.5f, 0, 0.6f),
                });

                await script.Completion.WaitAsync(timeout);
                Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);
                CollectionAssert.AreEqual(new[]
                {
                    "36\t60\tSlashing, Piercing\tHeavyWeapons\t30",
                    "12\t15\tnil\t0.5",
                    "150\t370\t44\t1\t2\t1\t1",
                    "8\tFire\t10\tnil\tnil",
                    "250\tDefenders\t300\t150\t0\t0",
                }, Printed(log), string.Join("\n", log.Entries));

                await client.DisposeAsync();
            }
        }

        private static GameEventIdentifyObjectResponse Weapon(uint id, uint damage)
        {
            return new GameEventIdentifyObjectResponse
            {
                ObjectId = id,
                Success = true,
                Weapon = new WeaponProfile(DamageType.Slash, 30, Skill.HeavyWeapons, damage, 0.5, 1, 1, 1, 1, 0),
            };
        }

        private static GameEventIdentifyObjectResponse Caster(uint id, double modifier, int level, bool success)
        {
            var ints = new List<IntPropertyValue> { new IntPropertyValue(PropertyInt.DamageType, (int)DamageType.Fire) };

            if (level > 0)
            {
                ints.Add(new IntPropertyValue(PropertyInt.WieldRequirements, (int)WieldRequirement.Level));
                ints.Add(new IntPropertyValue(PropertyInt.WieldDifficulty, level));
            }

            return new GameEventIdentifyObjectResponse
            {
                ObjectId = id,
                Success = success,
                Ints = ints,
                Floats = new[] { new FloatPropertyValue(PropertyFloat.ElementalDamageMod, modifier), new FloatPropertyValue(PropertyFloat.ManaConversionMod, 0.1) },
            };
        }

        private static Task CarryAsync(ScriptedServer server, uint id, string name, WeenieDescription weenie)
        {
            return server.SendAsync(TestWorld.Carried(id, weenie with { Name = name, ClassId = weenie.ClassId != 0 ? weenie.ClassId : id & 0xFFFF }), GameMessageGroup.SmartboxQueue);
        }

        /// <summary>
        /// Waits until the client asks about the object, and answers.
        /// </summary>
        private async Task AnswerAsync(ScriptedServer server, GameEventIdentifyObjectResponse appraisal)
        {
            var asked = await server.ReceiveActionAsync(GameActionType.IdentifyObject).WaitAsync(timeout);
            Assert.AreEqual(Convert.ToHexString(BitConverter.GetBytes(appraisal.ObjectId)), TestWorld.Arguments(asked));
            await server.SendAsync(RecordingSender.WriteEvent(Character, stamp++, appraisal));
        }

        private Script Start(GameClient client, NamedLog log, string source)
        {
            var path = Path.Combine(directory, "loot.lua");
            File.WriteAllText(path, source);

            var script = new Script(client, path, log.Create("script"));

            _ = Task.Run(async () =>
            {
                await foreach (var message in client.Messages.ReadAllAsync())
                    script.OnMessage(message);
            });

            script.Start();
            return script;
        }

        private static string[] Printed(NamedLog log)
        {
            return log.Entries.Where(entry => !entry.Contains(": Script ")).Select(entry => entry.Replace("[script] Information: ", string.Empty)).ToArray();
        }
    }
}
