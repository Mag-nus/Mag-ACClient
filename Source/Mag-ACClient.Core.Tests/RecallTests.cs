using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Common;
using ACE.Networking.Common.Messages;

using Mag_ACClient.Core.Scripting;
using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests
{
    /// <summary>
    /// Recalls by a spell or an item, against the network tests' scripted server, which answers what the client asks for as ACE does.
    /// </summary>
    [TestClass]
    public class RecallTests
    {
        private const uint Character = TestWorld.Character;
        private const uint Sword = 0x80000010;
        private const uint Wand = 0x80000011;
        private const uint Orb = 0x80000012;
        private const uint Gem = 0x80000013;
        private const uint Portal = 0x70000080;
        private const uint There = 0x00070143;

        // Spells, by their numbers in the dat file.
        private const uint PortalTie = 47;
        private const uint TieRecall = 48;
        private const uint GlendenWood = 3865;
        private const uint WhisperingBlade = 3930;
        private const uint FacilityHub = 5175;

        private static readonly TimeSpan timeout = TestWorld.Timeout;

        private readonly ConcurrentQueue<string> done = new ConcurrentQueue<string>();
        private readonly ConcurrentQueue<WeenieError> failures = new ConcurrentQueue<WeenieError>();

        private string directory;
        private uint stamp = 2;
        private ushort teleports = 0x100;
        private ushort motions = 5;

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
        public async Task AScript_RecallsTheCharacterByASpell_AnOrbAndAGem()
        {
            using (var server = new ScriptedServer())
            {
                var client = await EnterAsync(server);
                _ = ServeAsync(server);

                var log = new NamedLog();
                var script = Start(client, log, @"
                    command_delay(0)
                    for _, one in ipairs(travel.recalls()) do print(one.kind, one.name, one.position ~= nil, one.used_up) end
                    print(combat.mode('melee'), travel.recall('glenden wood recall'), combat.mode())
                    print(travel.recall('Whispering*'))
                    print(travel.recall('Facility Hub Portal Gem'))
                    print(travel.recall('Primary Portal Recall'))
                    print(travel.recall('Lifestoen'))");

                failures.Enqueue(WeenieError.None);
                failures.Enqueue(WeenieError.None);
                failures.Enqueue(WeenieError.None);
                failures.Enqueue(WeenieError.YouMustLinkToPortalToRecall);

                // It moves into its stance after each change of mode, which takes about as long as it does in the game.
                await script.Completion.WaitAsync(TimeSpan.FromSeconds(40));
                Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);

                var printed = Printed(log);
                CollectionAssert.AreEqual(new[]
                {
                    "command\tmarketplace\ttrue\tnil",
                    "command\tlifestone\tfalse\tnil",
                    "spell\tPrimary Portal Recall\tfalse\tnil",
                    "spell\tGlenden Wood Recall\ttrue\tnil",
                    "item\tFacility Hub Portal Gem\ttrue\ttrue",
                    "item\tWhispering Blade Orb\ttrue\tfalse",
                    "true\ttrue\tmelee",
                    "true",
                    "true",
                    "false\tYouMustLinkToPortalToRecall",
                    "false\tthe character has no recall called 'Lifestoen', and it is none of lifestone, marketplace, house, mansion, hometown, pk_arena, pkl_arena",
                }, printed, string.Join("\n", printed));

                // It has its sword back in hand and its mode after each. A gem is used as it stands.
                await WorldScript.WaitForAsync(() => done.Count == 29, "the last change of mode to arrive");
                CollectionAssert.AreEqual(new[]
                {
                    "mode Melee",
                    "mode NonCombat", "pack Sword", "wield Wand", "mode Magic", "cast 3865", "mode NonCombat", "pack Wand", "wield Sword", "mode Melee",
                    "mode NonCombat", "pack Sword", "wield Orb", "mode Magic", "cast by Orb", "mode NonCombat", "pack Orb", "wield Sword", "mode Melee",
                    "use Gem",
                    "mode NonCombat", "pack Sword", "wield Wand", "mode Magic", "cast 48", "mode NonCombat", "pack Wand", "wield Sword", "mode Melee",
                }, done.ToArray(), string.Join(", ", done));

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task AJourney_UsesARecallItemWhenItIsQuicker_AndAGemOnlyWhenItMay()
        {
            using (var server = new ScriptedServer())
            {
                var client = await EnterAsync(server);
                _ = ServeAsync(server);

                var log = new NamedLog();
                var script = Start(client, log, @"
                    command_delay(0)
                    local function show(route, why) print(route and #route or why, route and route[1].name) end
                    show(travel.route('Facility Hub', { gems = true }))
                    show(travel.route('Facility Hub'))
                    print(pcall(travel.route, 'Facility Hub', { gems = 'yes' }))
                    local place = travel.recalls()[6].position
                    show(travel.route(place))
                    print(travel.to(place, { timeout = 8 }))
                    show(travel.route(place))");

                // It fizzles once, which is no reason not to try again. Then it doesn't work at all, and there is another way for the journey.
                failures.Enqueue(WeenieError.YourSpellFizzled);
                failures.Enqueue(WeenieError.YouHaveBeenInPKBattleTooRecently);

                await script.Completion.WaitAsync(TimeSpan.FromSeconds(30));
                Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);

                var printed = Printed(log);
                Assert.AreEqual("1\tFacility Hub Portal Gem", printed[0]);
                Assert.IsFalse(printed[1].Contains("Gem"), printed[1]);
                StringAssert.Contains(printed[2], "gems as true or false expected");
                Assert.AreEqual("1\tWhispering Blade Orb", printed[3]);
                Assert.AreEqual("false\ttimed out", printed[4]);
                Assert.AreEqual(printed[3], printed[5]);

                Assert.AreEqual(2, done.Count(one => one == "cast by Orb"), string.Join(", ", done));

                // The character isn't good enough for the spell it knows, which isn't counted on then.
                var spell = client.Recalls.GetAll().Find(recall => recall.SpellId == GlendenWood);
                Assert.IsFalse(client.Recalls.IsReady(spell));

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task AChangeOfMode_WaitsUntilTheCharacterStandsReady_AndACastForItsStance()
        {
            using (var server = new ScriptedServer())
            {
                var client = await EnterAsync(server);
                await WorldScript.WaitForAsync(() => client.Inventory.GetOutfit().Count == 1, "the sword");

                Assert.IsNull(await client.Combat.SetModeAsync(CombatMode.Melee).WaitAsync(timeout));
                var changing = client.Combat.SetModeAsync(CombatMode.NonCombat);
                await server.ReceiveActionAsync(GameActionType.ChangeCombatMode).WaitAsync(timeout);

                // Not before the server has shown it in its stance, nor before it has drawn its sword.
                await Task.Delay(200);
                Assert.AreEqual(CombatMode.Melee, client.Combat.Mode);
                var shown = Stopwatch.StartNew();
                await ShowStanceAsync(server, CombatMode.Melee);
                Assert.IsNull(await changing.WaitAsync(timeout));
                Assert.IsTrue(shown.ElapsedMilliseconds > 200, $"It was ready after {shown.ElapsedMilliseconds} ms.");
                await ShowStanceAsync(server, CombatMode.NonCombat);

                // The same mode again takes no time.
                Assert.IsTrue(client.Combat.SetModeAsync(CombatMode.NonCombat).IsCompleted);

                // A spell goes out once the server has shown the magic stance, or hasn't for a second.
                _ = ServeAsync(server, showsStances: false);
                await client.Inventory.WearAsync(new[] { new OutfitItem(Wand, false) }).WaitAsync(timeout);
                Assert.IsNull(await client.Combat.SetModeAsync(CombatMode.Magic).WaitAsync(timeout));
                failures.Enqueue(WeenieError.YourSpellFizzled);
                var casting = client.Spellcasting.CastAsync(GlendenWood);
                await Task.Delay(200);
                Assert.IsFalse(done.Contains("cast 3865"));
                await ShowStanceAsync(server, CombatMode.Magic);
                Assert.AreEqual(WeenieError.YourSpellFizzled, (await casting.WaitAsync(timeout)).Answer.Error);

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task WhereATieLeads_IsKnownFromTheTieAndFromItsRecall()
        {
            using (var server = new ScriptedServer())
            {
                var client = await EnterAsync(server);
                _ = ServeAsync(server);

                Recall GetRecall() => client.Recalls.GetAll().Find(recall => recall.SpellId == TieRecall);

                Assert.IsNull(GetRecall().Position);
                Assert.IsTrue((await client.Recalls.UseAsync(GetRecall()).WaitAsync(timeout)).Succeeded);
                Assert.AreEqual(There, GetRecall().Position.Value.Cell);

                // A portal that the list has leads to where it says, and nobody knows where another one leads.
                var mapped = Routes.PortalList.Portals.First(portal => portal.Name == "Portal to Town Network");
                await TieAsync(mapped.Name, mapped.Position.Frame.Origin, mapped.Position.Cell);
                Assert.AreEqual(mapped.Destination.Cell, GetRecall().Position.Value.Cell);
                await TieAsync("A summoned portal", new Vector3(3, 1, 1), There);
                Assert.IsNull(GetRecall().Position);

                await client.DisposeAsync();

                async Task TieAsync(string name, Vector3 place, uint cell)
                {
                    var portal = TestWorld.Describe(Portal, name, place,
                        ObjectDescriptionFlag.Stuck | ObjectDescriptionFlag.Portal | ObjectDescriptionFlag.Attackable, instance: ++teleports, cell);
                    await server.SendAsync(RecordingSender.Write(portal with { Weenie = portal.Weenie with { Type = ItemType.Portal } }), GameMessageGroup.SmartboxQueue);
                    await WorldScript.WaitForAsync(() => client.Objects.TryGet(Portal, out var known) && known.Name == name, "the portal");

                    Assert.IsNull(client.Combat.SetMode(CombatMode.NonCombat));
                    await client.Inventory.WearAsync(new[] { new OutfitItem(Wand, false) });
                    Assert.IsNull(client.Combat.SetMode(CombatMode.Magic));
                    var result = await client.Spellcasting.CastAsync(PortalTie, Portal).WaitAsync(timeout);
                    Assert.IsTrue(result.Succeeded, $"{result}");
                }
            }
        }

        /// <summary>
        /// Enters with a sword in hand, and a wand, an orb and a gem in the pack.
        /// </summary>
        private async Task<GameClient> EnterAsync(ScriptedServer server)
        {
            var client = TestWorld.NewClient(server, DatFiles.Physics, TimeSpan.FromMilliseconds(100));
            await TestWorld.EnterAsync(server, client);

            await server.SendAsync(TestMessages.PrivateUpdate((uint)GameMessageOpcode.PrivateUpdatePropertyBool, 1, (uint)PropertyBool.SpellComponentsRequired,
                writer => writer.Write(0u)));

            foreach (var spell in new[] { TieRecall, GlendenWood, PortalTie })
                await server.SendAsync(TestMessages.CharacterEvent(Character, stamp++, GameEventType.MagicUpdateSpell, writer => writer.Write(spell)));

            var items = new[]
            {
                TestMessages.ItemCreate(Sword, "Sword", 0, Character, EquipMask.MeleeWeapon, validLocations: EquipMask.MeleeWeapon, combatUse: CombatUse.Melee,
                    type: ItemType.MeleeWeapon),
                TestMessages.ItemCreate(Wand, "Wand", Character, validLocations: EquipMask.Held, type: ItemType.Caster),
                TestMessages.ItemCreate(Orb, "Whispering Blade Orb", Character, validLocations: EquipMask.Held, type: ItemType.Caster,
                    usable: (Usable)0x000A0004, targetType: ItemType.Creature, spellId: (ushort)WhisperingBlade),
                TestMessages.ItemCreate(Gem, "Facility Hub Portal Gem", Character, type: ItemType.Gem, usable: Usable.Contained, spellId: (ushort)FacilityHub),
            };

            foreach (var item in items)
                await server.SendAsync(item, GameMessageGroup.SmartboxQueue);

            await WorldScript.WaitForAsync(() => client.Objects.Contains(Gem) && client.Character.KnowsSpell(PortalTie), "the items and the spells");
            await TestWorld.GiveRoomAsync(server, client, place: TestWorld.OnTheLand);
            await WorldScript.WaitForAsync(() => client.Motion.IsOnGround, "the character to stand");
            return client;
        }

        /// <summary>
        /// Answers what the client asks for, and notes it. A recall takes the character away, unless it is to fail.
        /// </summary>
        private async Task ServeAsync(ScriptedServer server, bool showsStances = true)
        {
            var names = new Dictionary<uint, string> { { Sword, "Sword" }, { Wand, "Wand" }, { Orb, "Orb" }, { Gem, "Gem" } };

            while (true)
            {
                var message = await server.ReceiveAsync();
                if (message.Data.Length < 16 || BitConverter.ToUInt32(message.Data, 0) != (uint)GameMessageOpcode.GameAction)
                    continue;

                var first = BitConverter.ToUInt32(message.Data, 12);

                switch ((GameActionType)BitConverter.ToUInt32(message.Data, 8))
                {
                    case GameActionType.ChangeCombatMode:
                        done.Enqueue($"mode {(CombatMode)first}");
                        if (showsStances)
                            await ShowStanceAsync(server, (CombatMode)first);

                        break;

                    case GameActionType.PutItemInContainer:
                        done.Enqueue($"pack {names[first]}");
                        await server.SendAsync(TestMessages.ItemPutInContainer(Character, stamp++, first, Character));
                        break;

                    case GameActionType.GetAndWieldItem:
                        done.Enqueue($"wield {names[first]}");
                        await server.SendAsync(TestMessages.ItemWielded(Character, stamp++, first, (EquipMask)BitConverter.ToUInt32(message.Data, 16)));
                        break;

                    case GameActionType.CastTargetedSpell:
                        var spell = BitConverter.ToUInt32(message.Data, 16);
                        done.Enqueue($"cast {spell}");
                        await AnswerAsync(server, isRecall: spell != PortalTie);
                        break;

                    case GameActionType.UseWithTarget:
                        done.Enqueue($"cast by {names[first]}");
                        await AnswerAsync(server, isRecall: true);
                        break;

                    case GameActionType.Use:
                        done.Enqueue($"use {names[first]}");
                        await AnswerAsync(server, isRecall: true);
                        break;
                }
            }
        }

        private Task ShowStanceAsync(ScriptedServer server, CombatMode mode)
        {
            motions++;
            var stance = mode == CombatMode.NonCombat ? 0x3D : mode == CombatMode.Magic ? 0x49 : 0x3E;
            return server.SendAsync(TestMessages.Motion(Character, 100, motions, motions, (ushort)stance, 3), GameMessageGroup.SmartboxQueue);
        }

        private async Task AnswerAsync(ScriptedServer server, bool isRecall)
        {
            if (isRecall && failures.TryDequeue(out var error) && error != WeenieError.None)
                await SendAsync(server, GameEventType.WeenieError, error);
            else if (isRecall)
            {
                teleports++;
                await server.SendAsync(TestMessages.PlayerTeleport(teleports), GameMessageGroup.SmartboxQueue);
                await server.SendAsync(TestMessages.PositionUpdate(Character, There, new Vector3(70, -60, 0.005f), 100, teleports, teleports), GameMessageGroup.SmartboxQueue);
            }

            await SendAsync(server, GameEventType.UseDone, WeenieError.None);
        }

        private Task SendAsync(ScriptedServer server, GameEventType type, WeenieError error)
        {
            return server.SendAsync(TestMessages.CharacterEvent(Character, stamp++, type, writer => writer.Write((uint)error)));
        }

        /// <summary>
        /// Starts a script, and gives it the server's messages as whoever runs a script does.
        /// </summary>
        private Script Start(GameClient client, NamedLog log, string source)
        {
            var path = Path.Combine(directory, "recall.lua");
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
            const string prefix = "[script] Information: ";
            return log.Entries.Where(entry => entry.StartsWith(prefix) && !entry.Contains(": Script ")).Select(entry => entry.Substring(prefix.Length)).ToArray();
        }
    }
}
