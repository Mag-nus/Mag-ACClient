using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Client;
using ACE.Networking.Common;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameMessages;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Core.Networking;
using Mag_ACClient.Core.Scripting;
using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests
{
    /// <summary>
    /// What a script does with its character's experience and skill credits, over real sockets to the network tests' scripted server,
    /// and how good the character is at things. What each point costs is in the dat files, and the tests are inconclusive without them.
    /// </summary>
    [TestClass]
    public class AdvancementTests
    {
        private const uint Character = TestWorld.Character;

        private static readonly TimeSpan timeout = TestWorld.Timeout;

        private string directory;
        private uint stamp = 2;
        private byte sequence = 1;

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
        public async Task AScript_RaisesAttributesVitalsAndSkills()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server, DatFiles.Physics);
                await EnterAsync(server, client);

                var log = new NamedLog();
                var script = Start(client, log, @"
                    command_delay(0)
                    local experience = character.experience()
                    print(experience.total, experience.unspent, experience.to_next_level)
                    print(character.raise_cost('strength'))
                    print(character.raise_cost('Strength', 11))
                    print(character.raise('Health', 2))

                    print(character.raise('Strength', 11))
                    print(character.attribute('Strength'))
                    print(character.raise('Health'))
                    print(character.raise('MeleeDefense'))

                    print(character.raise('Health'))
                    print(character.raise('Strength'))
                    print(character.raise('MeleeDefense', 1, { timeout = 0.3 }))

                    print(character.raise('Health', 3))
                    print(character.raise_cost('Health', 3))
                    print(character.raise('MeleeDefense', 206))
                    print(character.raise('ItemEnchantment'))
                    print(character.raise('Mana'))
                    print(pcall(character.raise, 'Luck'))
                    print(pcall(character.raise, '1'))
                    print(pcall(character.raise, 'Strength', 0))
                    print(pcall(character.raise_cost, 'Strength', 1.5))");

                // Eleven points are a ten and a one, and the server is waited for in between.
                Assert.AreEqual("01000000" + Hex(3746), await ReceiveAsync(server, GameActionType.RaiseAttribute));
                await server.SendAsync(Experience(96254));
                await server.SendAsync(Strength(10, 3746));
                Assert.AreEqual("01000000" + Hex(4459 - 3746), await ReceiveAsync(server, GameActionType.RaiseAttribute));
                await server.SendAsync(Experience(95541));
                await server.SendAsync(Strength(11, 4459));

                // The most of a vital is what is raised, and what was spent on it before counts.
                Assert.AreEqual("01000000" + Hex(3652284316 - 3652284300), await ReceiveAsync(server, GameActionType.RaiseVital));
                await server.SendAsync(Health(194, 3652284316));
                Assert.AreEqual("06000000" + Hex(243 - 150), await ReceiveAsync(server, GameActionType.RaiseSkill));
                // The script goes on with the skill, and needs the experience by then.
                await server.SendAsync(Experience(500_000_000));
                await server.SendAsync(Known(Skill.MeleeDefense, SkillAdvancementClass.Trained, 3, 243));

                // Retail's server refuses with the experience and the stat as they were. An update of something else says nothing.
                await ReceiveAsync(server, GameActionType.RaiseVital);
                await server.SendAsync(Strength(11, 4459));
                await server.SendAsync(Experience(500_000_000));
                await server.SendAsync(Health(194, 3652284316));

                // ACE refuses in words, or for a skill not at all.
                await ReceiveAsync(server, GameActionType.RaiseAttribute);
                await server.SendAsync(Text("Your attempt to raise Strength has failed."));
                await ReceiveAsync(server, GameActionType.RaiseSkill);

                await script.Completion.WaitAsync(timeout);
                Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);

                var printed = Printed(log);
                CollectionAssert.AreEqual(new[]
                {
                    "1500\t100000\t1277",
                    "110",
                    "4459",
                    "false\tThat takes 303925703 experience, and the character has 100000 to spend",
                    "true",
                    "71\t71",
                    "true",
                    "true",
                    "false\tThe server didn't raise Health",
                    "false\tYour attempt to raise Strength has failed.",
                    "false\ttimed out",
                    "false\tHealth can only be raised by 2 more",
                    "nil\tHealth can only be raised by 2 more",
                    "false\tMelee Defense can only be raised by 205 more",
                    "false\tItem Enchantment isn't trained",
                    "false\tThe client doesn't know the character's Mana",
                }, printed.Take(16).ToArray(), string.Join("\n", printed));

                StringAssert.Contains(printed[16], "the name of an attribute, a vital or a skill");
                StringAssert.Contains(printed[17], "the name of an attribute, a vital or a skill");
                StringAssert.Contains(printed[18], "a whole number from 1");
                StringAssert.Contains(printed[19], "a whole number from 1");

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task AScript_TrainsSkills()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server, DatFiles.Physics);
                await EnterAsync(server, client);

                var log = new NamedLog();
                var script = Start(client, log, @"
                    command_delay(0)
                    print(character.skill_credits(), character.skill('ItemEnchantment').train_cost)
                    print(character.train('ItemEnchantment'))
                    print(character.skill_credits(), character.skill('ItemEnchantment').training, character.skill('ItemEnchantment').train_cost)
                    print(character.train('Lockpick'))
                    print(character.skill_credits())
                    print(character.train('DirtyFighting'))
                    print(character.train('DirtyFighting'))
                    print(character.train('DirtyFighting', { timeout = 0.3 }))

                    print(character.train('MeleeDefense'))
                    print(character.train('WarMagic'))
                    print(character.train('Salvaging'))
                    print(character.train('Axe'))
                    print(character.train('Cooking'))
                    print(pcall(character.train, 'Strength'))");

                // Retail's order: the credits, and then the skill's new class.
                Assert.AreEqual("20000000" + Hex(8), await ReceiveAsync(server, GameActionType.TrainSkill));
                await server.SendAsync(Credits(10));
                await server.SendAsync(RecordingSender.Write(new GameMessagePublicUpdateSkillAC(sequence++, Character, Skill.ItemEnchantment, SkillAdvancementClass.Trained)));

                // ACE's: the skill, and then the credits.
                Assert.AreEqual("17000000" + Hex(6), await ReceiveAsync(server, GameActionType.TrainSkill));
                await server.SendAsync(Known(Skill.Lockpick, SkillAdvancementClass.Trained, 0, 0));
                await server.SendAsync(Credits(4));

                await ReceiveAsync(server, GameActionType.TrainSkill);
                await server.SendAsync(Known(Skill.DirtyFighting, SkillAdvancementClass.Untrained, 0, 0));
                await ReceiveAsync(server, GameActionType.TrainSkill);
                await server.SendAsync(Text("Failed to train Dirty Fighting! You now have 4 credits available."));
                await ReceiveAsync(server, GameActionType.TrainSkill);

                await script.Completion.WaitAsync(timeout);
                Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);

                var printed = Printed(log);
                CollectionAssert.AreEqual(new[]
                {
                    "18\t8",
                    "true",
                    "10\ttrained\tnil",
                    "true",
                    "4",
                    "false\tThe server didn't raise Dirty Fighting",
                    "false\tFailed to train Dirty Fighting! You now have 4 credits available.",
                    "false\ttimed out",
                    "false\tMelee Defense is trained already",
                    "false\tThat takes 16 skill credits, and the character has 4 to spend",
                    "false\tSalvaging can't be trained",
                    "false\tAxe can't be trained",
                    "false\tCooking can't be trained",
                }, printed.Take(13).ToArray(), string.Join("\n", printed));

                StringAssert.Contains(printed[13], "a skill's name as ACE spells it");

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task ScriptsWithoutTheDatFiles_SeeWhatTheServerSaid()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await EnterAsync(server, client);

                var log = new NamedLog();
                var script = Start(client, log, @"
                    print(character.experience().unspent, character.experience().to_next_level, character.skill_credits())
                    print(character.attribute('Strength'))
                    print(character.skill('MeleeDefense').ranks, character.skill('MeleeDefense').base, #character.skills())
                    print(character.raise_cost('Strength'))
                    print(character.raise('Strength'))
                    print(character.train('ItemEnchantment'))
                    print(#character.spells(), character.spells()[1].spell, character.spells()[1].name)
                    print(spell_info(2))");

                await script.Completion.WaitAsync(timeout);
                Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);

                var printed = Printed(log);
                CollectionAssert.AreEqual(new[]
                {
                    "100000\tnil\t18",
                    "60\t60",
                    "2\tnil\t9",
                    "nil\tRaising and training need the dat files",
                    "false\tRaising and training need the dat files",
                    "false\tRaising and training need the dat files",
                    "2\t2\tnil",
                    "nil\tthe spells are in the dat files",
                }, printed, string.Join("\n", printed));

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task AScript_SeesWhatEnchantmentsDo_AndTheSpellsItKnows()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server, DatFiles.Physics);
                await EnterAsync(server, client);

                // 10 more strength, 15 more melee defense, and a tenth off all skills for dying.
                await EnchantAsync(server, 2, EnchantmentTypeFlags.Attribute | EnchantmentTypeFlags.Additive, (uint)PropertyAttribute.Strength, 10);
                await EnchantAsync(server, 3, EnchantmentTypeFlags.Skill | EnchantmentTypeFlags.Additive, (uint)Skill.MeleeDefense, 15);
                await EnchantAsync(server, 4, EnchantmentTypeFlags.Vitae | EnchantmentTypeFlags.Multiplicative, 0, 0.9f);
                await WorldScript.WaitForAsync(() => client.Character.Vitae != null, "the enchantments");

                var log = new NamedLog();
                var script = Start(client, log, @"
                    print(character.attribute('Strength'))
                    local defense = character.skill('MeleeDefense')
                    print(defense.name, defense.training, defense.ranks, defense.bonus, defense.base, defense.current)
                    for _, skill in ipairs(character.skills()) do print(skill.name, skill.training, skill.base, skill.current, skill.train_cost) end
                    for _, one in ipairs(character.spells()) do print(one.spell, one.name, one.school, one.level, one.mana, one.power) end
                    print(character.knows_spell('Strength Self I'), character.knows_spell(1), character.knows_spell('Flame Bolt II'), character.knows_spell('Flaming Boot'))
                    print(spell_info('Incantation of Strength Self').level, spell_info(2).name)
                    print(spell_info('Flaming Boot'))
                    print(spell_info(999999))");

                await script.Completion.WaitAsync(timeout);
                Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);

                // Melee defense is a third of quickness and coordination, 200 of them, and 5 to start with and 2 raised: 74 * 0.9 + 15.
                // Two-handed combat is a third of strength and coordination, and the enchantment on strength counts: 53, and 57 * 0.9.
                // Item enchantment can't be used untrained, so the attributes give it nothing.
                // An axe is no skill any more.
                var printed = Printed(log);
                CollectionAssert.AreEqual(new[]
                {
                    "60\t70",
                    "MeleeDefense\ttrained\t2\t5\t74\t82",
                    "DirtyFighting\tuntrained\t0\t0\t2",
                    "ItemEnchantment\tuntrained\t0\t0\t8",
                    "Lockpick\tuntrained\t0\t0\t6",
                    "MeleeDefense\ttrained\t74\t82\tnil",
                    "Run\tspecialized\t110\t99\tnil",
                    "Salvaging\tuntrained\t0\t0\tnil",
                    "TwoHandedCombat\tuntrained\t53\t51\t8",
                    "WarMagic\tuntrained\t0\t0\t16",
                    "27\tFlame Bolt I\tWarMagic\t1\t5\t1",
                    "2\tStrength Self I\tCreatureEnchantment\t1\t15\t1",
                    "true\tfalse\tfalse\tfalse",
                    "8\tStrength Self I",
                    "nil\tno spell is called 'Flaming Boot'",
                    "nil\tno spell has the number 999999",
                }, printed, string.Join("\n", printed));

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public void AugmentationsAndEnlightenment_AddToSkills()
        {
            var skills = DatFiles.Physics.Skills;
            var character = new CharacterState();
            character.Reset(Character);
            character.Process(Message(TestMessages.PlayerDescription(Character)));

            foreach (var skill in new[] { Skill.HeavyWeapons, Skill.MissileWeapons, Skill.WarMagic, Skill.Run })
                character.Process(Message(Known(skill, SkillAdvancementClass.Specialized, 1, 0)));

            character.Process(Message(Known(Skill.Healing, SkillAdvancementClass.Untrained, 0, 0)));

            // The attributes give nothing while the server hasn't said what they are but their least.
            int Raw(Skill skill) => SkillRules.GetSkill(character, skills, skill, null);
            int Current(Skill skill) => SkillRules.GetSkill(character, skills, skill, Array.Empty<Enchantment>());

            var before = new[] { Skill.HeavyWeapons, Skill.MissileWeapons, Skill.WarMagic, Skill.Run, Skill.Healing }.ToDictionary(skill => skill, Raw);
            Assert.AreEqual(before[Skill.Run], Current(Skill.Run));

            Set(character, PropertyInt.AugmentationSkilledMelee, 1);
            Assert.AreEqual(before[Skill.HeavyWeapons] + 10, Raw(Skill.HeavyWeapons));
            Assert.AreEqual(before[Skill.MissileWeapons], Raw(Skill.MissileWeapons));

            Set(character, PropertyInt.AugmentationSkilledMissile, 1);
            Set(character, PropertyInt.AugmentationSkilledMagic, 1);
            Assert.AreEqual(before[Skill.MissileWeapons] + 10, Raw(Skill.MissileWeapons));
            Assert.AreEqual(before[Skill.WarMagic] + 10, Raw(Skill.WarMagic));
            Assert.AreEqual(before[Skill.Run], Raw(Skill.Run));

            Set(character, PropertyInt.LumAugAllSkills, 3);
            Set(character, PropertyInt.Enlightenment, 2);
            Assert.AreEqual(before[Skill.Run] + 5, Raw(Skill.Run));
            Assert.AreEqual(before[Skill.Healing] + 3, Raw(Skill.Healing), "enlightenment is for trained skills");

            // These two aren't in the base.
            Set(character, PropertyInt.AugmentationJackOfAllTrades, 1);
            Set(character, PropertyInt.LumAugSkilledSpec, 4);
            Assert.AreEqual(before[Skill.Run] + 5, Raw(Skill.Run));
            Assert.AreEqual(before[Skill.Run] + 5 + 5 + 8, Current(Skill.Run));
            Assert.AreEqual(before[Skill.Healing] + 3 + 5, Current(Skill.Healing));
        }

        /// <summary>
        /// Enters the world with 100,000 experience and 18 skill credits to spend, 9 skills and two spells.
        /// </summary>
        private async Task EnterAsync(ScriptedServer server, GameClient client)
        {
            await TestWorld.EnterAsync(server, client);

            await server.SendAsync(Number(PropertyInt.Level, 2));
            await server.SendAsync(RecordingSender.Write(new GameMessagePrivateUpdatePropertyInt64(sequence++, PropertyInt64.TotalExperience, 1500)));
            await server.SendAsync(Experience(100_000));
            await server.SendAsync(Credits(18));
            await server.SendAsync(Strength(0, 0));
            await server.SendAsync(Attribute(PropertyAttribute.Quickness, 100));
            await server.SendAsync(Attribute(PropertyAttribute.Coordination, 100));
            await server.SendAsync(Health(193, 3652284300));
            await server.SendAsync(Known(Skill.MeleeDefense, SkillAdvancementClass.Trained, 2, 150, 5));
            await server.SendAsync(Known(Skill.Run, SkillAdvancementClass.Specialized, 0, 0, 10));

            foreach (var skill in new[] { Skill.ItemEnchantment, Skill.WarMagic, Skill.Lockpick, Skill.DirtyFighting, Skill.Salvaging, Skill.TwoHandedCombat, Skill.Axe })
                await server.SendAsync(Known(skill, SkillAdvancementClass.Untrained, 0, 0));

            foreach (var spell in new uint[] { 2, 27 })
                await server.SendAsync(TestMessages.CharacterEvent(Character, stamp++, GameEventType.MagicUpdateSpell, writer => writer.Write(spell)));

            await WorldScript.WaitForAsync(() => client.Character.KnowsSpell(27) && client.Character.GetSkill(Skill.Axe) != null, "the character");
        }

        private Task EnchantAsync(ScriptedServer server, ushort id, EnchantmentTypeFlags type, uint key, float value)
        {
            return server.SendAsync(TestMessages.CharacterEvent(Character, stamp++, GameEventType.MagicUpdateEnchantment,
                writer => TestMessages.WriteEnchantment(writer, id, 1, type, value: value, category: id, key: key)));
        }

        private byte[] Experience(long unspent)
        {
            return RecordingSender.Write(new GameMessagePrivateUpdatePropertyInt64(sequence++, PropertyInt64.AvailableExperience, unspent));
        }

        private byte[] Credits(int unspent)
        {
            return Number(PropertyInt.AvailableSkillCredits, unspent);
        }

        private byte[] Number(PropertyInt property, int value)
        {
            return RecordingSender.Write(new GameMessagePrivateUpdatePropertyInt(sequence++, property, value));
        }

        private void Set(CharacterState character, PropertyInt property, int value)
        {
            character.Process(Message(Number(property, value)));
        }

        private byte[] Attribute(PropertyAttribute attribute, uint start)
        {
            return RecordingSender.Write(new GameMessagePrivateUpdateAttribute(sequence++, attribute, 0, start, 0));
        }

        private byte[] Strength(uint ranks, uint spent)
        {
            return RecordingSender.Write(new GameMessagePrivateUpdateAttribute(sequence++, PropertyAttribute.Strength, ranks, 60, spent));
        }

        private byte[] Health(uint ranks, uint spent)
        {
            return RecordingSender.Write(new GameMessagePrivateUpdateVital(sequence++, PropertyAttribute2nd.MaxHealth, ranks, 10, spent, 50));
        }

        private byte[] Known(Skill skill, SkillAdvancementClass advancement, ushort ranks, uint spent, uint start = 0)
        {
            return RecordingSender.Write(new GameMessagePrivateUpdateSkill(sequence++, skill, ranks, 1, advancement, spent, start, 0, 0));
        }

        private static byte[] Text(string text)
        {
            return RecordingSender.Write(new GameMessageServerMessage(text, ChatMessageType.Broadcast));
        }

        private static InboundMessage Message(byte[] data)
        {
            return new InboundMessage(GameMessageGroup.UIQueue, data);
        }

        private static string Hex(uint value)
        {
            return Convert.ToHexString(BitConverter.GetBytes(value));
        }

        private static async Task<string> ReceiveAsync(ScriptedServer server, GameActionType action)
        {
            return TestWorld.Arguments(await server.ReceiveActionAsync(action).WaitAsync(timeout));
        }

        /// <summary>
        /// Starts a script, and gives it the server's messages as whoever runs a script does.
        /// </summary>
        private Script Start(GameClient client, NamedLog log, string source)
        {
            var path = Path.Combine(directory, "advancement.lua");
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

        /// <summary>
        /// What a script printed, without what the engine logs when it starts and ends.
        /// </summary>
        private static string[] Printed(NamedLog log)
        {
            return log.Entries.Where(entry => !entry.Contains(": Script ")).Select(entry => entry.Replace("[script] Information: ", string.Empty)).ToArray();
        }
    }
}
