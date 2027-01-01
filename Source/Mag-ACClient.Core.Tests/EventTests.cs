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
using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.GameMessages;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Core.Scripting;
using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests
{
    /// <summary>
    /// What a script hears of its surroundings and of its character without asking: things that come and go, hits, and changes to the character.
    /// Against the network tests' scripted server.
    /// </summary>
    [TestClass]
    public class EventTests
    {
        private const uint Character = TestWorld.Character;
        private const uint Stranger = 0x50000009;
        private const uint Drudge = 0x80000040;
        private const uint Arrows = 0x80000030;
        private const uint Sword = 0x80000031;

        private static readonly TimeSpan timeout = TestWorld.Timeout;

        private string directory;
        private uint stamp;

        [TestInitialize]
        public void MakeADirectory()
        {
            directory = Path.Combine(Path.GetTempPath(), "Mag-ACClient.Core.Tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            stamp = 1;
        }

        [TestCleanup]
        public void RemoveTheDirectory()
        {
            Directory.Delete(directory, true);
        }

        [TestMethod]
        public async Task AScript_HearsWhatComesAndGoes()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);

                var log = new NamedLog();
                var script = Start(client, log, @"
                    on('appear', function(thing) print('+', thing.kind, thing.name, string.format('%.0f', thing.distance)) end)
                    on('leave', function(thing) print('-', thing.kind, thing.name) end)
                    -- a timer's turn comes once the script waits
                    local stop
                    stop = every(0.01, function() stop() print('listening') end)
                    local first = wait_for('appear', 5)
                    print('waited for', first.name)");

                await WorldScript.WaitForAsync(() => log.Has("[script] Information: listening"), "the script to listen");

                await SendAsync(server, TestWorld.Describe(Stranger, "Stranger", new Vector3(11, 1, 1), ObjectDescriptionFlag.Player | ObjectDescriptionFlag.Attackable, 5));
                await SendAsync(server, TestWorld.Describe(Drudge, "Drudge Skulker", new Vector3(1, 6, 1), ObjectDescriptionFlag.Attackable, 5));

                // The character itself isn't news, and neither is a step.
                await SendAsync(server, TestWorld.Describe(Character, "First", Vector3.One, ObjectDescriptionFlag.Player, 7));
                await server.SendAsync(TestMessages.PositionUpdate(Drudge, TestWorld.Here, new Vector3(1, 7, 1), 5, 2, 1), GameMessageGroup.SmartboxQueue);

                // It dies. The stranger is described again: it was out of sight, and is back.
                await server.SendAsync(TestMessages.ObjectDelete(Drudge, 5), GameMessageGroup.SmartboxQueue);
                await SendAsync(server, TestWorld.Describe(Stranger, "Stranger", new Vector3(11, 1, 1), ObjectDescriptionFlag.Player | ObjectDescriptionFlag.Attackable, 5));

                // What the character carries doesn't come or go.
                await server.SendAsync(TestMessages.ItemCreate(Arrows, "Arrow", containerId: Character), GameMessageGroup.SmartboxQueue);
                await server.SendAsync(TestMessages.ObjectDelete(Stranger, 5), GameMessageGroup.SmartboxQueue);

                await WorldScript.WaitForAsync(() => log.Has("[script] Information: -\tplayer\tStranger"), "the last of them");

                AssertPrinted(log, "+\tplayer\tStranger\t10", "+\tmonster\tDrudge Skulker\t5", "-\tmonster\tDrudge Skulker", "+\tplayer\tStranger\t10", "-\tplayer\tStranger");
                await WorldScript.WaitForAsync(() => log.Has("[script] Information: waited for\tStranger"), "the wait for the first of them");

                await script.DisposeAsync();
                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task AScript_HearsWhatItsCharacterCarries()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);

                var log = new NamedLog();
                var script = Start(client, log, @"
                    on('change', function(c) print(c.kind, c.item, c.before, c.now) end)
                    on('leave', function(thing) print('gone', thing.name) end)
                    print('listening')");

                await WorldScript.WaitForAsync(() => log.Has("[script] Information: listening"), "the script to listen");

                // Bought: a stack, which grows, is shot from, and is used up.
                await server.SendAsync(TestMessages.ItemCreate(Arrows, "Arrow", containerId: Character, stackSize: 40, maxStackSize: 250), GameMessageGroup.SmartboxQueue);
                await server.SendAsync(TestMessages.StackSize(1, Arrows, 100, 100));
                await server.SendAsync(TestMessages.StackSize(2, Arrows, 99, 99));
                await server.SendAsync(TestMessages.ItemWielded(Character, NextStamp(), Arrows, EquipMask.MissileAmmo));
                await server.SendAsync(TestMessages.ItemRemoved(Arrows));

                // Picked up, moved about, and dropped.
                var sword = TestWorld.Describe(Sword, "Sword", new Vector3(2, 1, 1), ObjectDescriptionFlag.None, 5);
                await SendAsync(server, sword with { Weenie = sword.Weenie with { Type = ItemType.MeleeWeapon } });
                await server.SendAsync(TestMessages.ItemPutInContainer(Character, NextStamp(), Sword, Character));
                await server.SendAsync(TestMessages.Pickup(Sword, 5, 2), GameMessageGroup.SmartboxQueue);
                await server.SendAsync(TestMessages.ItemWielded(Character, NextStamp(), Sword, EquipMask.MeleeWeapon));
                await server.SendAsync(TestMessages.ItemPutInWorld(Character, NextStamp(), Sword));

                await WorldScript.WaitForAsync(() => log.Has("[script] Information: item\tSword\t1\t0"), "the sword to be dropped");

                AssertPrinted(log, "item\tArrow\t0\t40", "item\tArrow\t40\t100", "item\tArrow\t100\t99", "item\tArrow\t99\t0", "gone\tSword", "item\tSword\t0\t1",
                    "item\tSword\t1\t0");

                await script.DisposeAsync();
                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task AScript_HearsOfItsCharacter()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);

                var log = new NamedLog();
                var script = Start(client, log, @"
                    on('change', function(c)
                        if c.kind == 'enchantment' then print(c.kind, c.spell, c.ended) else print(c.kind, c.before, c.now) end
                    end)
                    on('hurt', function(hit) print('hurt', hit.attacker, hit.damage, hit.damage_type, hit.part, hit.spell, hit.critical, hit.health) end)
                    print('listening')");

                await WorldScript.WaitForAsync(() => log.Has("[script] Information: listening"), "the script to listen");

                await SendAsync(server, new GameMessagePrivateUpdateAttribute2ndLevel(1, Vital.Health, 100));
                await SendAsync(server, new GameMessagePrivateUpdateAttribute2ndLevel(2, Vital.Health, 88));
                await SendEventAsync(server, new GameEventDefenderNotification("Drudge Skulker", DamageType.Bludgeon, 0.12, 12, DamageLocation.Head, false, AttackConditions.None));

                // The same again isn't a change.
                await SendAsync(server, new GameMessagePrivateUpdateAttribute2ndLevel(3, Vital.Health, 88));
                await SayAsync(server, "Critical hit! Tusker Guard sears you for 44 points with Flame Bolt VI.");
                await SayAsync(server, "Old Tusker casts Harm Other IV and drains 21 points of your health.");
                await SayAsync(server, "You cast Heal Self I and restore 9 points of your health.");
                await SendAsync(server, new GameMessagePrivateUpdateAttribute2ndLevel(1, Vital.Mana, 7));
                await SendAsync(server, new GameMessagePrivateUpdatePropertyInt(1, PropertyInt.Level, 2));

                await server.SendAsync(TestMessages.CharacterEvent(Character, NextStamp(), GameEventType.MagicUpdateEnchantment,
                    writer => TestMessages.WriteEnchantment(writer, 2, 1, EnchantmentTypeFlags.Additive | EnchantmentTypeFlags.Beneficial)));
                await server.SendAsync(TestMessages.CharacterEvent(Character, NextStamp(), GameEventType.MagicUpdateEnchantment,
                    writer => TestMessages.WriteEnchantment(writer, 3, 1, EnchantmentTypeFlags.Multiplicative | EnchantmentTypeFlags.Beneficial)));
                await SendEventAsync(server, new GameEventMagicRemoveEnchantment(2, 1));
                await server.SendAsync(TestMessages.CharacterEvent(Character, NextStamp(), GameEventType.MagicPurgeEnchantments));

                // The hits come by way of the messages, and may be behind the changes.
                await WorldScript.WaitForAsync(() => log.Has("[script] Information: enchantment\t3\ttrue")
                    && log.Has("[script] Information: hurt\tOld Tusker\t21\tnil\tnil\tHarm Other IV\tfalse\t88"), "the last enchantment to end and the last hit");

                AssertPrinted(log, "health\t0\t100", "health\t100\t88", "hurt\tDrudge Skulker\t12\tBludgeon\tHead\tnil\tfalse\t88",
                    "hurt\tTusker Guard\t44\tnil\tnil\tFlame Bolt VI\ttrue\t88", "hurt\tOld Tusker\t21\tnil\tnil\tHarm Other IV\tfalse\t88", "mana\t0\t7", "level\t0\t2",
                    "enchantment\t2\tfalse", "enchantment\t3\tfalse", "enchantment\t2\ttrue", "enchantment\t3\ttrue");

                await script.DisposeAsync();
                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task AScript_HearsHowItsAttacksGo()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);
                await SendAsync(server, TestWorld.Describe(Drudge, "Drudge Skulker", new Vector3(1, 6, 1), ObjectDescriptionFlag.Attackable, 5));
                await WorldScript.WaitForAsync(() => client.Objects.Contains(Drudge), "the drudge");

                var log = new NamedLog();
                var script = Start(client, log, $@"
                    on('hit', function(hit) print('hit', hit.target, hit.target_id, hit.damage, hit.part, hit.damage_type, hit.spell, hit.critical) end)
                    on('miss', function(miss) print('miss', miss.kind, miss.target, miss.target_id, miss.attacker) end)
                    on('avoid', function(miss) print('avoid', miss.kind, miss.attacker, miss.target) end)
                    on('hurt', function(hit) print('hurt', hit.attacker, hit.damage, hit.spell) end)
                    print(world.select({Drudge}), world.selected().name)
                    print('listening')");

                await WorldScript.WaitForAsync(() => log.Has("[script] Information: listening"), "the script to listen");

                await SendEventAsync(server, new GameEventAttackerNotification("Drudge Skulker", DamageType.Slash, 0.25, 9, true, AttackConditions.None));
                await SendEventAsync(server, new GameEventEvasionAttackerNotification("Drudge Skulker"));
                await SendEventAsync(server, new GameEventEvasionDefenderNotification("Drudge Skulker"));

                // Another one of another name isn't what is selected.
                await SayAsync(server, "You scorch Tusker for 1,088 points with Flame Bolt VI.");
                await SayAsync(server, "Critical hit! Sneak Attack! You singe Drudge Skulker for 12 points with Flame Bolt I.");
                await SayAsync(server, "With Harm Other IV you drain 21 points of health from Tusker.");
                await SayAsync(server, "Drudge Skulker resists your spell");
                await SayAsync(server, "You resist the spell cast by Tusker");
                await SayAsync(server, "You lose 14 points of health due to Tusker casting Harm Other II on you");
                await SayAsync(server, "You cast Flame Bolt I on Tusker");

                await WorldScript.WaitForAsync(() => log.Has("[script] Information: hurt\tTusker\t14\tHarm Other II"), "the last of them");

                AssertPrinted(log, "true\tDrudge Skulker",
                    $"hit\tDrudge Skulker\t{Drudge}\t9\t0.25\tSlash\tnil\ttrue", $"miss\tevaded\tDrudge Skulker\t{Drudge}\tnil", "avoid\tevaded\tDrudge Skulker\tnil",
                    "hit\tTusker\tnil\t1088\tnil\tnil\tFlame Bolt VI\tfalse", $"hit\tDrudge Skulker\t{Drudge}\t12\tnil\tnil\tFlame Bolt I\ttrue",
                    "hit\tTusker\tnil\t21\tnil\tnil\tHarm Other IV\tfalse", $"miss\tresisted\tDrudge Skulker\t{Drudge}\tnil", "avoid\tresisted\tTusker\tnil",
                    "hurt\tTusker\t14\tHarm Other II");

                await script.DisposeAsync();
                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task AScript_HearsWhatMovesAndChanges()
        {
            const uint Door = 0x7A9B4001;
            const uint Chest = 0x7A9B4002;

            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);
                await SendAsync(server, TestWorld.Describe(Drudge, "Drudge Skulker", new Vector3(1, 6, 1), ObjectDescriptionFlag.Attackable, 5));
                await SendAsync(server, Thing(Door, "Door", ObjectDescriptionFlag.Door));
                await SendAsync(server, Thing(Chest, "Chest", ObjectDescriptionFlag.Openable));
                await server.SendAsync(TestMessages.ItemCreate(Arrows, "Arrow", 0x80000099), GameMessageGroup.SmartboxQueue);
                await WorldScript.WaitForAsync(() => client.Objects.Contains(Arrows), "the things");

                var log = new NamedLog();
                var script = Start(client, log, $@"
                    on('move', function(thing) print('move', thing.name, string.format('%.0f', thing.distance), thing.position.y) end)
                    on('update', function(thing) print('update', thing.name, thing.open) end)
                    on('open', function(thing) print('open', thing.name, thing.id) end)
                    on('close', function(thing) print('close', thing.name, thing.id) end)
                    on('select', function(thing) print('select', thing and thing.name, thing and world.selected().id, thing == nil) end)
                    on('appraise', function(answer) print('appraise', answer.name, answer.success) end)
                    print(world.position({Drudge}).y, world.position(5))
                    print('listening')");

                await WorldScript.WaitForAsync(() => log.Has("[script] Information: listening"), "the script to listen");

                await server.SendAsync(TestMessages.PositionUpdate(Drudge, TestWorld.Here, new Vector3(1, 9, 1), 5, 2, 1), GameMessageGroup.SmartboxQueue);

                // The door opens. The same again isn't a change.
                await server.SendAsync(TestMessages.State(Door, PhysicsState.ReportCollisions | PhysicsState.Ethereal, 5, 2), GameMessageGroup.SmartboxQueue);
                await server.SendAsync(TestMessages.State(Door, PhysicsState.ReportCollisions | PhysicsState.Ethereal, 5, 3), GameMessageGroup.SmartboxQueue);
                await WorldScript.WaitForAsync(() => log.Has("[script] Information: update\tDoor\ttrue"), "the door");

                // Somebody opens the chest.
                var opening = client.ItemUse.UseAsync(Chest);
                Assert.IsFalse(opening.IsCompleted, opening.IsCompletedSuccessfully ? opening.Result.ToString() : null);
                await server.ReceiveActionAsync(GameActionType.Use).WaitAsync(timeout);
                await SendEventAsync(server, new GameEventUseDone(WeenieError.None));
                await opening.WaitAsync(timeout);
                await SendEventAsync(server, new GameEventViewContents(Chest, Array.Empty<ContentProfile>()));
                await WorldScript.WaitForAsync(() => log.Has($"[script] Information: open\tChest\t{Chest}"), "the chest to open");
                await SendEventAsync(server, new GameEventCloseGroundContainer(Chest));

                client.Combat.Select(Drudge);
                await WorldScript.WaitForAsync(() => log.Has($"[script] Information: select\tDrudge Skulker\t{Drudge}\tfalse"), "the selection");
                await SendEventAsync(server, new GameEventIdentifyObjectResponse { ObjectId = Drudge, Success = true });

                // What is selected goes, and the selection with it.
                await server.SendAsync(TestMessages.ObjectDelete(Drudge, 5), GameMessageGroup.SmartboxQueue);
                await WorldScript.WaitForAsync(() => log.Has("[script] Information: select\tnil\tnil\ttrue"), "the selection to go");

                AssertPrinted(log, "6\tnil", "move\tDrudge Skulker\t8\t9", "update\tDoor\ttrue", $"open\tChest\t{Chest}", $"close\tChest\t{Chest}",
                    $"select\tDrudge Skulker\t{Drudge}\tfalse", "appraise\tDrudge Skulker\ttrue", "select\tnil\tnil\ttrue");

                await script.DisposeAsync();
                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task AScript_HearsWhatItsCharacterGains()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);

                var log = new NamedLog();
                var script = Start(client, log, @"
                    on('change', function(c) print(c.kind, c.name, c.spell, c.learned, c.before, c.now) end)
                    on('property', function(p) print('property', p.name, p.before, p.now) end)
                    print(character.property('NumDeaths'), character.vitae())
                    print('listening')");

                await WorldScript.WaitForAsync(() => log.Has("[script] Information: listening"), "the script to listen");

                await SendAsync(server, new GameMessagePrivateUpdatePropertyInt(1, PropertyInt.NumDeaths, 2));
                await SendAsync(server, new GameMessagePrivateUpdatePropertyInt(2, PropertyInt.NumDeaths, 3));
                await SendAsync(server, new GameMessagePrivateUpdatePropertyInt64(1, PropertyInt64.TotalExperience, 5000));
                await SendAsync(server, new GameMessagePrivateUpdateAttribute(1, PropertyAttribute.Strength, 4, 100, 700));
                await SendEventAsync(server, new GameEventMagicUpdateSpell(2, 0));
                await SendEventAsync(server, new GameEventMagicRemoveSpell(2, 0));

                await WorldScript.WaitForAsync(() => log.Has("[script] Information: spell\tnil\t2\tfalse\tnil\tnil"), "the last of them");

                AssertPrinted(log, "nil\t0", "property\tNumDeaths\tnil\t2", "property\tNumDeaths\t2\t3", "property\tTotalExperience\tnil\t5000",
                    "experience\tnil\tnil\tnil\t0\t5000", "raised\tStrength\tnil\tnil\t0\t4", "spell\tnil\t2\ttrue\tnil\tnil", "spell\tnil\t2\tfalse\tnil\tnil");

                // By now the script can ask for it too.
                Assert.AreEqual(3, client.Character.GetProperty("NumDeaths", out _));

                await script.DisposeAsync();
                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task AScript_HearsThatItsCharacterEntersAPortal()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server, teleportDelay: TimeSpan.Zero);
                await TestWorld.EnterAsync(server, client);

                var log = new NamedLog();
                var script = Start(client, log, @"
                    on('portal', function() print('portal', 'entered') end)
                    on('teleport', function() print('teleport', 'arrived') end)
                    print('listening')");

                await WorldScript.WaitForAsync(() => log.Has("[script] Information: listening"), "the script to listen");
                await server.SendAsync(TestMessages.PlayerTeleport(0x101), GameMessageGroup.SmartboxQueue);
                await WorldScript.WaitForAsync(() => log.Has("[script] Information: portal\tentered"), "the portal");
                Assert.IsFalse(log.Has("[script] Information: teleport\tarrived"));

                await server.SendAsync(TestMessages.PositionUpdate(Character, 0xA9B4001A, new Vector3(70, 60, 0.01f), 9, 0x101, 0x101), GameMessageGroup.SmartboxQueue);
                await WorldScript.WaitForAsync(() => log.Has("[script] Information: teleport\tarrived"), "the arrival");
                AssertPrinted(log, "portal\tentered", "teleport\tarrived");

                await script.DisposeAsync();
                await client.DisposeAsync();
            }
        }

        private static GameMessageObjectCreate Thing(uint id, string name, ObjectDescriptionFlag flags)
        {
            var thing = TestWorld.Describe(id, name, new Vector3(3, 1, 1), flags, 5);
            return thing with { Weenie = thing.Weenie with { Type = flags.HasFlag(ObjectDescriptionFlag.Door) ? ItemType.Misc : ItemType.Container, Usable = Usable.Remote, UseRadius = 2, ItemsCapacity = 120 } };
        }

        private Script Start(GameClient client, NamedLog log, string source)
        {
            var path = Path.Combine(directory, "events.lua");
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
        /// What the script printed once it listened, in any order: here the server's messages reach it on another thread than the changes they make.
        /// </summary>
        private static void AssertPrinted(NamedLog log, params string[] lines)
        {
            const string Prefix = "[script] Information: ";

            var printed = log.Entries.Where(entry => entry.StartsWith(Prefix, StringComparison.Ordinal)).Select(entry => entry.Substring(Prefix.Length))
                .Where(entry => entry.Contains('\t') && !entry.StartsWith("waited for", StringComparison.Ordinal)).ToArray();

            CollectionAssert.AreEquivalent(lines, printed, string.Join(Environment.NewLine, printed));
        }

        private uint NextStamp()
        {
            return ++stamp;
        }

        private static Task SendAsync(ScriptedServer server, GameMessageObjectCreate message)
        {
            return server.SendAsync(RecordingSender.Write(message), GameMessageGroup.SmartboxQueue);
        }

        private static Task SendAsync<T>(ScriptedServer server, T message) where T : IGameMessage<T>
        {
            return server.SendAsync(RecordingSender.Write(message));
        }

        private Task SendEventAsync<T>(ScriptedServer server, T gameEvent) where T : IGameEvent<T>
        {
            return server.SendAsync(RecordingSender.WriteEvent(Character, NextStamp(), gameEvent));
        }

        private static Task SayAsync(ScriptedServer server, string text)
        {
            return SendAsync(server, new GameMessageServerMessage(text, ChatMessageType.Magic));
        }
    }
}
