using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Common;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameMessages;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Core.Scripting;
using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests
{
    /// <summary>
    /// Choosing a spell, its components, and what it did to whom, against the network tests' scripted server and with the retail client's dat files.
    /// The server's lines are the ones in the retail captures.
    /// </summary>
    [TestClass]
    public class MagicTests
    {
        private const uint Character = TestWorld.Character;
        private const uint Wand = 0x80000020;
        private const uint Drudge = 0x70000050;

        private const uint WarFocus = 15271;
        private const uint LifeFocus = 15270;

        private static readonly TimeSpan timeout = TestWorld.Timeout;

        private string directory;
        private uint stamp = 2;
        private uint nextItem = 0x80000100;

        [TestInitialize]
        public void MakeADirectory()
        {
            if (DatFiles.Physics == null)
                Assert.Inconclusive("The dat files weren't found.");

            directory = Directory.CreateTempSubdirectory("mag-acclient-").FullName;
        }

        [TestCleanup]
        public void RemoveTheDirectory()
        {
            if (directory != null)
                Directory.Delete(directory, true);
        }

        [TestMethod]
        [DataRow("Strength Self", "Strength Self I", "Might of the Lugians", "Incantation of Strength Self", DisplayName = "An enchantment on oneself")]
        [DataRow("Strength Other", "Strength Other I", "Might of the 5 Mules", "Incantation of Strength Other", DisplayName = "The same for others")]
        [DataRow("Flame Bolt", "Flame Bolt I", "Ilservian's Flame", "Incantation of Flame Bolt", DisplayName = "A bolt")]
        [DataRow("Flame Arc", "Flame Arc I", "Flame Arc VII", "Incantation of Flame Arc", DisplayName = "An arc, of the same category")]
        [DataRow("Stamina to Mana Self", "Stamina to Mana Self I", "Meditative Trance", "Incantation of Stamina to Mana Self", DisplayName = "One of two that take stamina")]
        [DataRow("Blood Drinker Self", "Aura of Blood Drinker Self I", "Aura of Infected Caress", "Aura of Incantation of Blood Drinker Self", DisplayName = "An aura")]
        [DataRow("fire vulnerability other iii", "Fire Vulnerability Other I", "Inferno's Gift", "Incantation of Fire Vulnerability Other", DisplayName = "Named with a level")]
        public void TheLevelsOfASpell_AreOneKind(string name, string first, string seventh, string eighth)
        {
            var spells = DatFiles.Physics.Spells;
            var names = spells.GetKind(spells.FindKind(name, Array.Empty<uint>())).Select(id => spells.TryGet(id, out var spell) ? spell.Name : null).ToList();

            CollectionAssert.IsSubsetOf(new[] { first, seventh, eighth }, names);

            // A creature's strong spell can have the name of a weak one.
            Assert.IsTrue(names.IndexOf(eighth) < names.IndexOf(seventh) && names.IndexOf(seventh) < names.LastIndexOf(first), "The strongest come first.");

            foreach (var other in new[] { "Strength Self I", "Strength Other I", "Flame Bolt I", "Flame Arc I", "Stamina to Mana Self I", "Stamina to Health Self I" })
                Assert.AreEqual(other == first, names.Contains(other), other);
        }

        [TestMethod]
        [DataRow("You cast Imperil Other VI on Drudge", CastOutcome.Landed)]
        [DataRow("You cast Imperil Other VI on Drudge, refreshing Imperil Other VI", CastOutcome.Landed)]
        [DataRow("You cast Imperil Other VI on Drudge, but it is surpassed by Gossamer Flesh", CastOutcome.Surpassed)]
        [DataRow("Drudge resists your spell", CastOutcome.Resisted)]
        [DataRow("Lugian resists your spell", CastOutcome.Unknown)]
        [DataRow("With Imperil Other VI you restore 9 points of health to Drudge.", CastOutcome.Landed)]
        [DataRow("You burn Drudge for 31 points with Imperil Other VI.", CastOutcome.Landed)]
        [DataRow("Critical hit! You burn Drudge for 31 points with Imperil Other VI.", CastOutcome.Landed)]
        [DataRow("You gain 52 points of health due to casting Imperil Other VI on Drudge", CastOutcome.Landed)]
        [DataRow("You cast Imperil Other V on Drudge", CastOutcome.Unknown)]
        [DataRow("Mage cast Imperil Other VI on you", CastOutcome.Unknown)]
        [DataRow("Mage burns you for 31 points with Imperil Other VI.", CastOutcome.Unknown)]
        [DataRow("The spell consumed the following components: Prismatic Taper", CastOutcome.Unknown)]
        public void TheServersLines_SayWhatASpellDid(string line, CastOutcome expected)
        {
            Assert.AreEqual(expected, SpellEffects.Read(line, "Imperil Other VI", "Drudge", out var stronger));
            Assert.AreEqual(expected == CastOutcome.Surpassed ? "Gossamer Flesh" : null, stronger);
        }

        [TestMethod]
        public async Task AScript_ChoosesASpell_ByWhatTheCharacterKnowsAndHas()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server, DatFiles.Physics);
                await EnterAsync(server, client, "Flame Bolt I", "Flame Bolt II", "Flame Bolt IV", "Flame Bolt VI", "Flame Arc III");

                // Two scarabs of the second level and one of the first and the sixth. The spells take one, two, three and four tapers.
                await CarryAsync(server, ("Lead Scarab", 1), ("Iron Scarab", 2), ("Pyreal Scarab", 1), ("Prismatic Taper", 2));
                await SetManaAsync(server, client, 10);

                var log = new NamedLog();
                var script = Start(client, log, @"
                    command_delay(0)
                    print(magic.best('Flame Bolt').name)
                    print(magic.best('Flame Bolt I').name)
                    print(magic.best(spell_info('Flame Bolt VI')).name)
                    print(magic.best('Flame Bolt', { chance = 0.99 }).name)
                    print(magic.best('Flame Bolt', { mana = 5 }).name)
                    print(magic.best('Flame Bolt', { mana = 1 }))
                    print(magic.best('Flame Arc'))
                    print(magic.best('Flame Arc', { chance = 0.1 }))
                    print(magic.best('Frost Bolt'))
                    print(magic.best('Flaming Boot'))
                    print(string.format('%.2f %.2f %.2f', magic.chance('Flame Bolt I'), magic.chance('Flame Bolt II'), magic.chance('Flame Bolt VI')))
                    print(string.format('%.1f %.1f', magic.range('Fire Vulnerability Other VI'), magic.range('Strength Self I')))
                    for _, one in ipairs(magic.needs('Flame Bolt VI')) do print(one.name, one.count, one.carried) end
                    print(magic.components('prismatic taper'), magic.components('*Scarab'), magic.components('Copper Scarab'))
                    print(magic.components('Prismatic Tapir'))
                    for _, one in ipairs(magic.components()) do print(one.name, one.count) end
                    local spell = spell_info('Fire Vulnerability Other I')
                    print(spell.duration, spell.target, spell_info('Strength Self I').target, spell_info('Impenetrability I').target, spell_info('Flame Bolt I').duration)
                    print(pcall(magic.best, 'Flame Bolt', { chance = 80 }))
                    print(pcall(magic.best))");

                await script.Completion.WaitAsync(timeout);
                Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);

                // The skill is 80: 79 above the first level, 30 above the second and 170 below the sixth.
                var printed = Printed(log);
                CollectionAssert.AreEqual(new[]
                {
                    "Flame Bolt II",
                    "Flame Bolt II",
                    "Flame Bolt II",
                    "Flame Bolt I",
                    "Flame Bolt I",
                    "nil\tThe character hasn't enough mana for Flame Bolt I.",
                    "nil\tThe character isn't good enough at War Magic for Flame Arc III.",
                    "nil\tThe character has 0 of the 1 Copper Scarabs for Flame Arc III.",
                    "nil\tThe character knows no spell like Frost Bolt I.",
                    "nil\tno spell is called 'Flaming Boot'",
                    "1.00 0.89 0.00",
                    "25.0 0.0",
                    "Pyreal Scarab\t1\t1",
                    "Prismatic Taper\t4\t2",
                    "2\t4\t0",
                    "nil\tno spell component is called 'Prismatic Tapir'",
                    "Iron Scarab\t2",
                    "Lead Scarab\t1",
                    "Prismatic Taper\t2",
                    "Pyreal Scarab\t1",
                }, printed.Take(20).ToArray(), string.Join("\n", printed));

                StringAssert.EndsWith(printed[20], "\tcreature\tself\titem\tnil");
                StringAssert.Contains(printed[21], "chance as a number from 0 to 1 expected");
                StringAssert.Contains(printed[22], "a spell's name or number expected");

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task AScript_HearsWhatASpellDid_AndForHowLong()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server, DatFiles.Physics);
                await EnterAsync(server, client, "Fire Vulnerability Other I", "Imperil Other I", "Flame Bolt I", "Impenetrability I");
                await CarryAsync(server, ("Lead Scarab", 9), ("Prismatic Taper", 9));
                await SetManaAsync(server, client, 100);

                var log = new NamedLog();
                var script = Start(client, log, @"
                    command_delay(0)
                    combat.mode('magic')
                    local drudge = world.find('Drudge')
                    print(magic.time_left('Fire Vulnerability Other', drudge))
                    print(cast(magic.best('Fire Vulnerability Other'), drudge))
                    print(magic.time_left('Fire Vulnerability Other', drudge))
                    print(cast(magic.best('Fire Vulnerability Other'), drudge))
                    print(magic.time_left('Fire Vulnerability Other', drudge) > 50, magic.time_left('Fire Vulnerability Other II', drudge), magic.time_left('Imperil Other', drudge))
                    print(cast('Imperil Other I', drudge))
                    print(magic.time_left('Gossamer Flesh', drudge) > 200, magic.time_left('Incantation of Imperil Other', drudge))
                    print(cast('Flame Bolt I', drudge))
                    print(cast('Flame Bolt I', drudge))
                    print(cast('Impenetrability I', character.id()))
                    print(magic.time_left('Impenetrability') > 500, character.time_left('Impenetrability I') > 500, magic.time_left('Strength Self'))
                    chat.say('gone')
                    while world.get(drudge.id) do sleep(0.02) end
                    print(magic.time_left('Imperil Other', drudge))");

                await server.ReceiveActionAsync(GameActionType.ChangeCombatMode).WaitAsync(timeout);

                await AnswerCastAsync(server, "Drudge resists your spell");
                await AnswerCastAsync(server, "You cast Fire Vulnerability Other I on Drudge");
                await AnswerCastAsync(server, "You cast Imperil Other I on Drudge, but it is surpassed by Gossamer Flesh");

                // The first bolt hits after the server's answer, which is about the next one's time.
                await AnswerCastAsync(server);
                await AnswerCastAsync(server, "Critical hit! You burn Drudge for 31 points with Flame Bolt I.");

                // Cast on the character it goes on each piece of its armor. One of them has a stronger one.
                await AnswerCastAsync(server, "You cast Impenetrability I on Hood", "You cast Impenetrability I on Coat, but it is surpassed by Impenetrability VI");

                await server.ReceiveActionAsync(GameActionType.Talk).WaitAsync(timeout);
                await server.SendAsync(TestMessages.ObjectDelete(Drudge, 1), GameMessageGroup.SmartboxQueue);

                await script.Completion.WaitAsync(timeout);
                Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);

                CollectionAssert.AreEqual(new[]
                {
                    "0",
                    "true\tresisted",
                    "0",
                    "true\tlanded",
                    "true\t0\t0",
                    "true\tsurpassed",
                    "true\t0",
                    "true",
                    "true\tlanded",
                    "true\tlanded",
                    "true\ttrue\t0",
                }, Printed(log).Take(11).ToArray(), string.Join("\n", log.Entries));

                // Its place was given by its table, which it is gone from.
                StringAssert.StartsWith(Printed(log)[11], "0");

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task WithoutTheDatFiles_AScriptIsToldSo()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);

                var log = new NamedLog();
                var script = Start(client, log, @"
                    print(magic.best('Flame Bolt'))
                    print(magic.chance('Flame Bolt I'))
                    print(magic.time_left('Flame Bolt I'))
                    print(magic.components())
                    print(magic.needs(27))");
                await script.Completion.WaitAsync(timeout);
                Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);

                var printed = Printed(log);
                Assert.AreEqual("nil\tThe client has no dat files, and so doesn't know the spells.", printed[0]);
                foreach (var line in printed.Skip(1))
                    Assert.AreEqual("nil\tthe spells are in the dat files", line);

                await client.DisposeAsync();
            }
        }

        /// <summary>
        /// Enters the world with a wand in hand, both foci, 80 of war and life magic, some spells, and a drudge nearby.
        /// </summary>
        private async Task EnterAsync(ScriptedServer server, GameClient client, params string[] spells)
        {
            var catalog = DatFiles.Physics.Spells;

            await TestWorld.EnterAsync(server, client);

            foreach (var spell in spells)
                await SendEventAsync(server, GameEventType.MagicUpdateSpell, writer => writer.Write(catalog.Find(spell, Array.Empty<uint>())));

            byte sequence = 1;
            foreach (var skill in new[] { Skill.WarMagic, Skill.LifeMagic, Skill.ItemEnchantment })
            {
                // Its attributes, which haven't been described, count as 10 each and add 5.
                await server.SendAsync(RecordingSender.Write(new GameMessagePrivateUpdateSkill(sequence++, skill, 75, 1, SkillAdvancementClass.Trained, 0, 0, 0, 0)));
            }

            await server.SendAsync(TestMessages.ItemCreate(Wand, "Wand", 0, Character, EquipMask.Held, type: ItemType.Caster), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(TestMessages.ItemCreate(nextItem++, "Focus", Character, classId: WarFocus), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(TestMessages.ItemCreate(nextItem++, "Focus", Character, classId: LifeFocus), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(TestMessages.ItemCreate(nextItem++, "Focus", Character, classId: 15269), GameMessageGroup.SmartboxQueue);

            await server.SendAsync(TestMessages.ObjectCreate(Drudge, TestWorld.Here, new Vector3(3, 1, 1), Quaternion.Identity, new ObjectSequences(1, 1, 1, 1, 1, 1, 1, 1, 1),
                "Drudge", ItemType.Creature, ObjectDescriptionFlag.Attackable), GameMessageGroup.SmartboxQueue);
            await WorldScript.WaitForAsync(() => client.Objects.Contains(Drudge), "the drudge");
        }

        private static async Task SetManaAsync(ScriptedServer server, GameClient client, uint mana)
        {
            await server.SendAsync(RecordingSender.Write(new GameMessagePrivateUpdateVital(1, PropertyAttribute2nd.MaxMana, 0, 100, 0, mana)));
            await WorldScript.WaitForAsync(() => client.Character.Mana?.Current == mana, "the character's mana");
        }

        /// <summary>
        /// Puts spell components in the character's pack.
        /// </summary>
        private async Task CarryAsync(ScriptedServer server, params (string Name, int Count)[] components)
        {
            var names = DatFiles.Physics.Spells.ComponentNames;

            foreach (var (name, count) in components)
            {
                await server.SendAsync(TestMessages.ItemCreate(nextItem++, name, Character, stackSize: (ushort)count, maxStackSize: 1000, classId: names.First(one => one.Value == name).Key),
                    GameMessageGroup.SmartboxQueue);
            }
        }

        /// <summary>
        /// Waits for a cast, and answers it as the retail server does: first with what the spell did, and then that the character is done.
        /// </summary>
        private async Task AnswerCastAsync(ScriptedServer server, params string[] lines)
        {
            await server.ReceiveActionAsync(GameActionType.CastTargetedSpell).WaitAsync(timeout);

            foreach (var line in lines)
                await server.SendAsync(RecordingSender.Write(new GameMessageServerMessage(line, ChatMessageType.Magic)));

            await SendEventAsync(server, GameEventType.UseDone, writer => writer.Write(0u));
        }

        /// <summary>
        /// Sends one of the character's events, the next in order.
        /// </summary>
        private Task SendEventAsync(ScriptedServer server, GameEventType type, Action<BinaryWriter> write)
        {
            return server.SendAsync(TestMessages.CharacterEvent(Character, stamp++, type, write));
        }

        /// <summary>
        /// Starts a script, and gives it the server's messages as whoever runs a script does.
        /// </summary>
        private Script Start(GameClient client, NamedLog log, string source)
        {
            var path = Path.Combine(directory, "magic.lua");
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
