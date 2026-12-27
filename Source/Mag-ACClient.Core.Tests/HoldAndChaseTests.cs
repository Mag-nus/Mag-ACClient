using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity;
using ACE.Entity.Enum;
using ACE.Networking.Common;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameMessages;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Core.Scripting;
using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests
{
    /// <summary>
    /// Whether the character goes after what it fights, and when it puts its weapon away, against the network tests' scripted server.
    /// </summary>
    [TestClass]
    public class HoldAndChaseTests
    {
        private const uint Character = TestWorld.Character;
        private const uint Gem = 0x80000022;
        private const uint Olthoi = 0x70000040;

        private const MovementParams Moves = MovementParams.CanWalk | MovementParams.CanRun | MovementParams.CanCharge | MovementParams.MoveTowards | MovementParams.UseSpheres |
            MovementParams.SetHoldKey | MovementParams.ModifyRawState | MovementParams.ModifyInterpretedState | MovementParams.CancelMoveTo;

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
        public async Task TheCharacter_StaysWhereItIs()
        {
            if (DatFiles.Physics == null)
                Assert.Inconclusive("The dat files weren't found.");

            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server, DatFiles.Physics);
                await TestWorld.EnterAsync(server, client);
                await TestWorld.StandOnTheLandAsync(server, client);

                // Ten meters off, nothing is sent.
                await PlaceCreatureAsync(server, client, new Vector3(84, 17.1f, 94.005f), sequence: 1);
                Assert.IsNull(client.Combat.SetMode(CombatMode.Melee));
                Assert.IsTrue(client.Combat.IsOutOfReach(Olthoi));
                Assert.AreEqual(AttackResult.Declined("The target is out of reach"), await client.Combat.AttackAsync(Olthoi));

                // Three meters off, the attack goes out. The server finds that the character has to go there after all.
                await PlaceCreatureAsync(server, client, new Vector3(84, 10.1f, 94.005f), sequence: 2);
                var striking = client.Combat.AttackAsync(Olthoi, power: 0);
                await server.ReceiveActionAsync(GameActionType.TargetedMeleeAttack).WaitAsync(timeout);

                await server.SendAsync(RecordingSender.Write(new GameMessageMovementEvent(Character, 100, MovementSequence: 2, ServerControlSequence: 2, IsAutonomous: false, new MovementData
                {
                    Type = MovementType.MoveToObject,
                    CurrentStyle = MotionStance.NonCombat,
                    TargetId = Olthoi,
                    TargetCell = TestWorld.Here,
                    TargetOrigin = new Vector3(84, 10.1f, 94.005f),
                    Parameters = Moves,
                    DistanceToObject = 0.6f,
                    FailDistance = float.MaxValue,
                    Speed = 1,
                    WalkRunThreshold = 15,
                    RunRate = 1.5f,
                })), GameMessageGroup.SmartboxQueue);

                await server.ReceiveActionAsync(GameActionType.CancelAttack).WaitAsync(timeout);
                await EndAttackAsync(server);
                Assert.AreEqual(new AttackResult(AttackOutcome.Done, WeenieError.ActionCancelled, 0, 0, 0, "The target is out of reach") { IsCancelled = true }, await striking.WaitAsync(timeout));

                await Task.Delay(500);
                Assert.IsFalse(client.Motion.IsMoving);
                Assert.AreEqual(TestWorld.OnTheLand.Y, client.Motion.Position.Value.Frame.Origin.Y, 0.01f);
                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task AScript_HasTheCharacterChase()
        {
            if (DatFiles.Physics == null)
                Assert.Inconclusive("The dat files weren't found.");

            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server, DatFiles.Physics);
                await TestWorld.EnterAsync(server, client);
                await TestWorld.StandOnTheLandAsync(server, client);
                await PlaceCreatureAsync(server, client, new Vector3(84, 17.1f, 94.005f), sequence: 1);

                var log = new NamedLog();
                var script = Start(client, log, @"
                    command_delay(0)
                    local target = world.nearest('monster')
                    combat.mode('melee')
                    print(combat.attack(target, { power = 0 }))
                    print(combat.attack(target, { power = 0, chase = true }))
                    print(pcall(combat.attack, target, { chase = 1 }))");

                // It goes there first, and again when the creature has moved off with the fight not over.
                await server.ReceiveActionAsync(GameActionType.TargetedMeleeAttack).WaitAsync(timeout);
                Assert.IsFalse(client.Combat.IsOutOfReach(Olthoi));
                await server.SendAsync(TestMessages.BlowLanded(Character, stamp++, "Olthoi Soldier", 10));
                await PlaceCreatureAsync(server, client, new Vector3(84, 25.1f, 94.005f), sequence: 2);
                await EndAttackAsync(server);

                await server.ReceiveActionAsync(GameActionType.TargetedMeleeAttack).WaitAsync(timeout);
                Assert.IsFalse(client.Combat.IsOutOfReach(Olthoi));
                await server.SendAsync(TestMessages.BlowLanded(Character, stamp++, "Olthoi Soldier", 10));
                await server.SendAsync(TestMessages.CharacterEvent(Character, stamp++, GameEventType.UpdateHealth, writer =>
                {
                    writer.Write(Olthoi);
                    writer.Write(0f);
                }));
                await EndAttackAsync(server);

                await script.Completion.WaitAsync(timeout);
                Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);

                var printed = Printed(log);
                Assert.AreEqual("false\tThe target is out of reach\t0\t0", printed[0]);
                Assert.AreEqual("true\tActionCancelled\t2\t0", printed[1]);
                StringAssert.Contains(printed[2], "chase as true or false");
                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task AChase_GoesOnWheneverTheServerEndsTheAttack_UntilNothingComesOfIt_OrItIsCancelled()
        {
            if (DatFiles.Physics == null)
                Assert.Inconclusive("The dat files weren't found.");

            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server, DatFiles.Physics);
                await TestWorld.EnterAsync(server, client);
                await TestWorld.StandOnTheLandAsync(server, client);
                await PlaceCreatureAsync(server, client, new Vector3(84, 10.1f, 94.005f), sequence: 1);

                var log = new NamedLog();
                var script = Start(client, log, @"
                    command_delay(0)
                    on('chat', function(line) if line.kind == 'speech' then combat.cancel() print('cancelled') end end)
                    local target = world.nearest('monster')
                    combat.mode('melee')
                    print(combat.attack(target, { power = 0, chase = true }))
                    print(combat.attack(target, { power = 0, chase = true }))");

                // The creature is still within reach as the client sees it. The server thinks otherwise twice, and then three attacks do nothing.
                for (var attack = 0; attack < 5; attack++)
                {
                    await server.ReceiveActionAsync(GameActionType.TargetedMeleeAttack).WaitAsync(timeout);
                    Assert.IsFalse(client.Combat.IsOutOfReach(Olthoi));

                    if (attack < 2)
                        await server.SendAsync(TestMessages.BlowLanded(Character, stamp++, "Olthoi Soldier", 10));

                    await EndAttackAsync(server);
                }

                // An attack that the script calls off isn't taken up again.
                await server.ReceiveActionAsync(GameActionType.TargetedMeleeAttack).WaitAsync(timeout);
                await server.SendAsync(TestMessages.BlowLanded(Character, stamp++, "Olthoi Soldier", 10));
                await server.SendAsync(TestMessages.Speech("stop", "Friend", 0x50000099));
                await WorldScript.WaitForAsync(() => Printed(log).Contains("cancelled"), "the script to call the attack off");
                await EndAttackAsync(server);

                // The script has a handler, so it stays when it is through.
                await WorldScript.WaitForAsync(() => Printed(log).Length == 3, "the second attack to be over");
                script.Stop();
                await script.Completion.WaitAsync(timeout);
                CollectionAssert.AreEqual(new[] { "true\tActionCancelled\t2\t0", "cancelled", "true\tActionCancelled\t1\t0" }, Printed(log), string.Join("\n", Printed(log)));
                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task AChase_WaitsForWhatIsUsedBetweenTwoBlows()
        {
            if (DatFiles.Physics == null)
                Assert.Inconclusive("The dat files weren't found.");

            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server, DatFiles.Physics);
                await TestWorld.EnterAsync(server, client);
                await TestWorld.StandOnTheLandAsync(server, client);
                await PlaceCreatureAsync(server, client, new Vector3(84, 10.1f, 94.005f), sequence: 1);
                await server.SendAsync(TestMessages.ItemCreate(Gem, "Gem", Character), GameMessageGroup.SmartboxQueue);
                await WorldScript.WaitForAsync(() => client.Objects.Contains(Gem), "the gem");

                var log = new NamedLog();
                var script = Start(client, log, @"
                    command_delay(0)
                    on('chat', function(line) if line.kind == 'speech' then print('use', use('Gem')) end end)
                    combat.mode('melee')
                    print(combat.attack(world.nearest('monster'), { power = 0, chase = true }))");

                // The first blow is over, and the attack goes on by itself. That is when the retail client lets its player use something.
                await server.ReceiveActionAsync(GameActionType.TargetedMeleeAttack).WaitAsync(timeout);
                await server.SendAsync(TestMessages.BlowLanded(Character, stamp++, "Olthoi Soldier", 10));
                await server.SendAsync(TestMessages.CharacterEvent(Character, stamp++, GameEventType.AttackDone, writer => writer.Write(0u)));
                await WorldScript.WaitForAsync(() => !client.Combat.IsAttackInProgress, "the first blow to be over");
                await server.SendAsync(TestMessages.Speech("heal", "Friend", 0x50000099));
                await server.ReceiveActionAsync(GameActionType.Use).WaitAsync(timeout);

                // The server ends the attack meanwhile. The next one goes out only once the gem is used.
                await EndAttackAsync(server);
                var next = server.ReceiveActionAsync(GameActionType.TargetedMeleeAttack);
                await Task.Delay(500);
                Assert.IsFalse(next.IsCompleted);
                await server.SendAsync(TestMessages.CharacterEvent(Character, stamp++, GameEventType.UseDone, writer => writer.Write(0u)));
                await next.WaitAsync(timeout);

                await server.SendAsync(TestMessages.CharacterEvent(Character, stamp++, GameEventType.UpdateHealth, writer =>
                {
                    writer.Write(Olthoi);
                    writer.Write(0f);
                }));
                await EndAttackAsync(server);

                await WorldScript.WaitForAsync(() => Printed(log).Length == 2, "the fight to be over");
                script.Stop();
                await script.Completion.WaitAsync(timeout);
                CollectionAssert.AreEqual(new[] { "use\ttrue", "true\tActionCancelled\t1\t0" }, Printed(log), string.Join("\n", Printed(log)));
                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task ACharacterThatIsIdle_GoesIntoPeaceMode_UntilItsNextAttack()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);
                await SendCreatureAsync(server, client);

                var log = new NamedLog();
                var script = Start(client, log, @"
                    command_delay(0)
                    print(combat.peace_when_idle(1.5))
                    combat.mode('melee')
                    local before = now()
                    while combat.mode() ~= 'peace' do sleep(0.1) end
                    print(now() - before >= 2)
                    print(combat.attack(world.nearest('monster'), { power = 0 }))
                    print(combat.mode())
                    print(combat.peace_when_idle(false))
                    print(pcall(combat.peace_when_idle, 0))");

                Assert.AreEqual("02000000", await ReceiveModeAsync(server));

                // A blow that misses it counts as being attacked.
                await Task.Delay(1000);
                await server.SendAsync(TestMessages.CharacterEvent(Character, stamp++, GameEventType.EvasionDefenderNotification, writer => writer.WriteString16L("Olthoi Soldier")));
                Assert.AreEqual("01000000", await ReceiveModeAsync(server));

                // The weapon is drawn again first, and the server given the time for it.
                Assert.AreEqual("02000000", await ReceiveModeAsync(server));
                var attack = server.ReceiveActionAsync(GameActionType.TargetedMeleeAttack);
                await Task.Delay(1500);
                Assert.IsFalse(attack.IsCompleted);
                await attack.WaitAsync(timeout);

                // As long as the attack goes on it isn't idle.
                await Task.Delay(2500);
                Assert.AreEqual(CombatMode.Melee, client.Combat.Mode);
                await server.SendAsync(TestMessages.BlowLanded(Character, stamp++, "Olthoi Soldier", 10));
                await EndAttackAsync(server);

                await script.Completion.WaitAsync(timeout);
                Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);

                var printed = Printed(log);
                CollectionAssert.AreEqual(new[] { "true", "true", "true\tActionCancelled\t1\t0", "melee", "true" }, printed.Take(5).ToArray(), string.Join("\n", printed));
                StringAssert.Contains(printed[5], "a number of seconds, 1 or more, or false");
                Assert.IsNull(client.IdlePeace.After);
                await client.DisposeAsync();
            }
        }

        private static async Task<string> ReceiveModeAsync(ScriptedServer server)
        {
            return TestWorld.Arguments(await server.ReceiveActionAsync(GameActionType.ChangeCombatMode).WaitAsync(timeout));
        }

        /// <summary>
        /// Puts the creature somewhere, with a body.
        /// </summary>
        private static async Task PlaceCreatureAsync(ScriptedServer server, GameClient client, Vector3 place, ushort sequence)
        {
            if (sequence == 1)
            {
                await server.SendAsync(RecordingSender.Write(TestWorld.Describe(Olthoi, "Olthoi Soldier", place, ObjectDescriptionFlag.Attackable, instance: 1)),
                    GameMessageGroup.SmartboxQueue);
            }
            else
            {
                await server.SendAsync(TestMessages.PositionUpdate(Olthoi, TestWorld.Here, place, instance: 1, position: sequence, teleport: 2), GameMessageGroup.SmartboxQueue);
            }

            await WorldScript.WaitForAsync(() => client.Objects.TryGet(Olthoi, out var known) && Vector3.Distance(known.Position.Frame.Origin, place) < 0.1f, "the creature");
        }

        private static async Task SendCreatureAsync(ScriptedServer server, GameClient client)
        {
            var sequences = new ObjectSequences(1, 1, 1, 1, 1, 1, 1, 1, 1);
            await server.SendAsync(TestMessages.ObjectCreate(Olthoi, TestWorld.Here, new Vector3(2, 1, 1), Quaternion.Identity, sequences, "Olthoi Soldier", ItemType.Creature,
                ObjectDescriptionFlag.Attackable), GameMessageGroup.SmartboxQueue);
            await WorldScript.WaitForAsync(() => client.Objects.Contains(Olthoi), "the creature");
        }

        private Task EndAttackAsync(ScriptedServer server)
        {
            return server.SendAsync(TestMessages.CharacterEvent(Character, stamp++, GameEventType.AttackDone, writer => writer.Write((uint)WeenieError.ActionCancelled)));
        }

        private static string[] Printed(NamedLog log)
        {
            const string prefix = "[script] Information: ";
            return log.Entries.Where(entry => entry.StartsWith(prefix) && !entry.Contains(": Script ")).Select(entry => entry.Substring(prefix.Length)).ToArray();
        }

        private Script Start(GameClient client, NamedLog log, string source)
        {
            var path = Path.Combine(directory, "fight.lua");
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
    }
}
