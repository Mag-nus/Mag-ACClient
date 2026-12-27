using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Common;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameActions;
using ACE.Networking.Common.Messages.GameMessages;

using Mag_ACClient.Core.Scripting;
using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests
{
    /// <summary>
    /// Has a script's character sit, crouch and lie down, against the network tests' scripted server.
    /// </summary>
    [TestClass]
    public class RestingTests
    {
        private const uint Character = TestWorld.Character;
        private const ushort Peace = 0x3D;
        private const ushort Sword = 0x3E;

        private static readonly TimeSpan timeout = TestWorld.Timeout;

        private string directory;
        private uint stamp = 2;
        private byte vitalSequence;
        private ushort motionSequence = 100;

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
        public async Task AScript_HasTheCharacterSit_AndGetUp()
        {
            if (DatFiles.Physics == null)
                Assert.Inconclusive("The dat files weren't found.");

            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server, DatFiles.Physics);
                await TestWorld.EnterAsync(server, client);
                await TestWorld.StandOnTheLandAsync(server, client);
                await TestWorld.SettleAsync(server, client);

                var log = new NamedLog();
                var script = Start(client, log, @"
                    command_delay(0)
                    print(character.posture())
                    print(rest('sit'), character.posture(), movement.moving())
                    print(rest('sit'))
                    print(rest('crouch'), character.posture())
                    print(movement.jump(0))
                    print(rest('lie'), character.posture())
                    print(rest('stand'), character.posture())
                    print(rest('lie'))
                    movement.start('forward')
                    print(character.posture(), movement.moving())
                    movement.stop()
                    print(character.posture(), movement.moving())
                    print(pcall(rest, 'kneel'))
                    print(pcall(rest, { posture = 'stand' }))
                    print(pcall(rest, { health = 90 }))
                    print(pcall(rest, { timeout = 0 }))");

                // Each is one message, and sitting down twice sends nothing more.
                Assert.AreEqual(MotionCommand.Sitting, await ReceiveForwardAsync(server));
                Assert.AreEqual(MotionCommand.Crouch, await ReceiveForwardAsync(server));
                Assert.AreEqual(MotionCommand.Sleeping, await ReceiveForwardAsync(server));
                Assert.AreEqual(MotionCommand.Ready, await ReceiveForwardAsync(server));
                Assert.AreEqual(MotionCommand.Sleeping, await ReceiveForwardAsync(server));
                Assert.AreEqual(MotionCommand.WalkForward, await ReceiveForwardAsync(server));
                Assert.AreEqual(MotionCommand.Ready, await ReceiveForwardAsync(server));

                var printed = await FinishAsync(script, log);
                CollectionAssert.AreEqual(new[]
                {
                    "stand", "true\tsit\tfalse", "true", "true\tcrouch", "false\tthe character can't jump now", "true\tlie", "true\tstand", "true", "stand\ttrue", "stand\tfalse",
                }, printed.Take(10).ToArray(), string.Join("\n", printed));
                StringAssert.Contains(printed[10], "'sit', 'crouch', 'lie' or 'stand' expected");
                StringAssert.Contains(printed[11], "posture as 'sit', 'crouch' or 'lie' expected");
                StringAssert.Contains(printed[12], "health as a number from 0 to 1 expected");
                StringAssert.Contains(printed[13], "timeout as a number of seconds expected");
                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task ACharacter_RestsUntilItHasRecovered_OrIsAttacked()
        {
            if (DatFiles.Physics == null)
                Assert.Inconclusive("The dat files weren't found.");

            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server, DatFiles.Physics);
                await TestWorld.EnterAsync(server, client);
                await TestWorld.StandOnTheLandAsync(server, client);
                await TestWorld.SettleAsync(server, client);

                await server.SendAsync(RecordingSender.Write(new GameMessagePrivateUpdateVital(1, PropertyAttribute2nd.MaxHealth, 0, 100, 0, 20)));
                await WorldScript.WaitForAsync(() => client.Character.Health?.Current == 20, "the health");
                var most = client.MaximumVitals.Health.Value;

                var log = new NamedLog();
                var script = Start(client, log, @"
                    command_delay(0)
                    print(rest({ health = 0.01 }))
                    print(rest({ health = 0.9 }), character.posture())
                    print(rest({ health = 1, posture = 'sit' }))
                    print(rest({ health = 1 }))
                    print(rest({ health = 1, timeout = 0.5 }))
                    print(rest({ health = 1 }))");

                // It has a hundredth of its health, so the first sends nothing. The second lasts until enough of it is back.
                Assert.AreEqual(MotionCommand.Sleeping, await ReceiveForwardAsync(server));
                await SendHealthAsync(server, client, (uint)Math.Floor(most * 0.9) - 1);
                var gettingUp = ReceiveForwardAsync(server);
                await Task.Delay(700);
                Assert.IsFalse(gettingUp.IsCompleted);
                await SendHealthAsync(server, client, (uint)Math.Floor(most * 0.9));
                Assert.AreEqual(MotionCommand.Ready, await gettingUp);

                // A blow that misses has it get up too.
                Assert.AreEqual(MotionCommand.Sitting, await ReceiveForwardAsync(server));
                await server.SendAsync(TestMessages.CharacterEvent(Character, stamp++, GameEventType.EvasionDefenderNotification, writer => writer.WriteString16L("Drudge")));
                Assert.AreEqual(MotionCommand.Ready, await ReceiveForwardAsync(server));

                // The server has it do something else, and then it isn't told to get up.
                Assert.AreEqual(MotionCommand.Sleeping, await ReceiveForwardAsync(server));
                await SendMotionAsync(server, Peace);

                Assert.AreEqual(MotionCommand.Sleeping, await ReceiveForwardAsync(server));
                Assert.AreEqual(MotionCommand.Ready, await ReceiveForwardAsync(server));

                Assert.AreEqual(MotionCommand.Sleeping, await ReceiveForwardAsync(server));
                await SendHealthAsync(server, client, 0);
                Assert.AreEqual(MotionCommand.Ready, await ReceiveForwardAsync(server));

                var printed = await FinishAsync(script, log);
                CollectionAssert.AreEqual(new[]
                {
                    "true", "true\tstand", "false\tthe character was attacked", "false\tthe character got up", "false\ttimed out", "false\tthe character died",
                }, printed, string.Join("\n", printed));
                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task ACharacterInACombatMode_PutsItsWeaponAwayFirst_AndDrawsItForTheNextAttack()
        {
            if (DatFiles.Physics == null)
                Assert.Inconclusive("The dat files weren't found.");

            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server, DatFiles.Physics);
                await TestWorld.EnterAsync(server, client);
                await TestWorld.StandOnTheLandAsync(server, client);
                await TestWorld.SettleAsync(server, client);

                var log = new NamedLog();
                var script = Start(client, log, @"
                    command_delay(0)
                    combat.mode('melee')
                    print('ready')
                    wait_for('chat')
                    print(rest('sit'), combat.mode(), character.posture())
                    combat.attack(12345)
                    print(combat.mode())");

                Assert.AreEqual("02000000", await ReceiveModeAsync(server));
                await SendMotionAsync(server, Sword);
                await WorldScript.WaitForAsync(() => log.Entries.Any(entry => entry.EndsWith("ready")), "the script to listen");
                await server.SendAsync(TestMessages.Speech("go", "Friend", 0x50000099));

                // It sits down only once the server has put the weapon away.
                Assert.AreEqual("01000000", await ReceiveModeAsync(server));
                var sitting = ReceiveForwardAsync(server);
                await Task.Delay(500);
                Assert.IsFalse(sitting.IsCompleted);
                await SendMotionAsync(server, Peace);
                Assert.AreEqual(MotionCommand.Sitting, await sitting);

                Assert.AreEqual("02000000", await ReceiveModeAsync(server));
                var printed = await FinishAsync(script, log);
                CollectionAssert.AreEqual(new[] { "ready", "true\tpeace\tsit", "melee" }, printed, string.Join("\n", printed));
                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task ACharacterThatTheClientDoesNotMove_DoesNotRest()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);

                var log = new NamedLog();
                var script = Start(client, log, @"
                    command_delay(0)
                    print(character.posture())
                    print(rest('sit'))
                    print(rest())");

                var printed = await FinishAsync(script, log);
                CollectionAssert.AreEqual(new[]
                {
                    "nil", "false\tthe client has no dat files, so the character can't move", "false\tthe client has no dat files, so the character can't move",
                }, printed, string.Join("\n", printed));
                await client.DisposeAsync();
            }
        }

        private static async Task<MotionCommand> ReceiveForwardAsync(ScriptedServer server)
        {
            var action = await server.ReceiveActionAsync(GameActionType.MoveToState).WaitAsync(timeout);

            // The state begins with what is in it: 1 the hold key, 2 the stance, 4 the forward command, which is left out for a character that
            // stands.
            var bytes = Convert.FromHexString(TestWorld.Arguments(action));
            var flags = BitConverter.ToUInt32(bytes, 0);

            if ((flags & 4) == 0)
                return MotionCommand.Ready;

            var offset = 4 + ((flags & 1) != 0 ? 4 : 0) + ((flags & 2) != 0 ? 4 : 0);
            return (MotionCommand)BitConverter.ToUInt32(bytes, offset);
        }

        private static async Task<string> ReceiveModeAsync(ScriptedServer server)
        {
            return TestWorld.Arguments(await server.ReceiveActionAsync(GameActionType.ChangeCombatMode).WaitAsync(timeout));
        }

        private async Task SendHealthAsync(ScriptedServer server, GameClient client, uint health)
        {
            await server.SendAsync(RecordingSender.Write(new GameMessagePrivateUpdateAttribute2ndLevel(++vitalSequence, Vital.Health, health)));
            await WorldScript.WaitForAsync(() => client.Character.Health?.Current == health, "the health");
        }

        /// <summary>
        /// The server has the character stand, in a stance.
        /// </summary>
        private Task SendMotionAsync(ScriptedServer server, ushort stance)
        {
            motionSequence++;
            return server.SendAsync(TestMessages.Motion(Character, 100, motionSequence, motionSequence, stance, 0x03), GameMessageGroup.SmartboxQueue);
        }

        private static async Task<string[]> FinishAsync(Script script, NamedLog log)
        {
            await script.Completion.WaitAsync(timeout);
            Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);

            const string prefix = "[script] Information: ";
            return log.Entries.Where(entry => entry.StartsWith(prefix) && !entry.Contains(": Script ")).Select(entry => entry.Substring(prefix.Length)).ToArray();
        }

        private Script Start(GameClient client, NamedLog log, string source)
        {
            var path = Path.Combine(directory, "rest.lua");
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
