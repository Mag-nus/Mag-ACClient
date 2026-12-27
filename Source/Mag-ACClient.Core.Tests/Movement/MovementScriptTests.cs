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

namespace Mag_ACClient.Core.Tests.Movement
{
    /// <summary>
    /// Has a script move a whole client's character, over real sockets and by the real clock.
    /// </summary>
    [TestClass]
    public class MovementScriptTests
    {
        private const uint Crier = 0x80000040;
        private const uint Herald = 0x80000041;
        private const uint Guard = 0x80000042;
        private const uint WestDoor = 0x7A9B401E;
        private const uint EastDoor = 0x7A9B401F;

        private static readonly Vector3 start = TestWorld.OnTheLand;

        private string directory;

        [TestInitialize]
        public void MakeDirectory()
        {
            directory = Directory.CreateTempSubdirectory("mag-acclient-").FullName;
        }

        [TestCleanup]
        public void DeleteDirectory()
        {
            Directory.Delete(directory, true);
        }

        [TestMethod]
        public async Task AScript_MovesTheCharacter()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server, DatFiles.Physics);
                await TestWorld.EnterAsync(server, client);
                await TestWorld.StandOnTheLandAsync(server, client);

                var (script, log) = Start(client, @"
                    command_delay(0)
                    print(movement.available(), movement.moving(), movement.on_ground())
                    print(movement.run(true), movement.start('forward'), movement.moving())
                    sleep(1)
                    print(movement.stop(), movement.turn_to(90))
                    while movement.moving() do sleep(0.05) end
                    print(movement.moving(), math.floor(character.position().heading + 0.5), character.position().y > 9)
                    print(movement.jump(0), movement.jump(0))
                    print(pcall(movement.start, 'up'))
                    print(pcall(movement.jump, 2))");

                await server.ReceiveActionAsync(GameActionType.MoveToState).WaitAsync(TestWorld.Timeout);
                await server.ReceiveActionAsync(GameActionType.AutonomousPosition).WaitAsync(TestWorld.Timeout);
                await server.ReceiveActionAsync(GameActionType.Jump).WaitAsync(TestWorld.Timeout);
                await script.Completion.WaitAsync(TestWorld.Timeout);

                Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);

                var printed = log.Entries.Skip(1).Select(entry => entry.Replace("[script] Information: ", string.Empty)).ToList();
                Assert.AreEqual("true\tfalse\ttrue", printed[0]);
                Assert.AreEqual("true\ttrue\ttrue", printed[1]);
                Assert.AreEqual("true\ttrue", printed[2]);
                Assert.AreEqual("false\t90\ttrue", printed[3]);
                Assert.AreEqual("true\tfalse\tthe character can't jump now", printed[4]);
                StringAssert.Contains(printed[5], "'forward', 'backward', 'turn_left', 'turn_right', 'step_left' or 'step_right' expected");
                StringAssert.Contains(printed[6], "a power from 0 to 1 expected");

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task AScript_TakesTheCharacterToAnObject_AndHasItFollowOne()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server, DatFiles.Physics);
                await TestWorld.EnterAsync(server, client);
                await TestWorld.StandOnTheLandAsync(server, client);

                // Somebody 12 m to the east.
                await server.SendAsync(RecordingSender.Write(TestWorld.Describe(Crier, "Town Crier", start + new Vector3(12, 0, 0), ObjectDescriptionFlag.None, instance: 1)),
                    GameMessageGroup.SmartboxQueue);
                await WorldScript.WaitForAsync(() => client.Objects.Contains(Crier), "the other to arrive");

                var (script, log) = Start(client, @"
                    command_delay(0)
                    local crier = world.find('Town Crier')
                    print(movement.face(crier), movement.following())
                    while movement.moving() do sleep(0.05) end
                    print(math.floor(character.position().heading + 0.5))
                    print(movement.go_to(crier, { within = 3, timeout = 20 }))
                    print(world.get(crier.id).distance <= 3)
                    print(movement.follow(crier), movement.following())
                    print(movement.stop(), movement.following())
                    print(movement.go_to(12345))
                    print(movement.follow(12345))
                    print(movement.face(character.id()))
                    print(pcall(movement.go_to, crier, { within = -1 }))
                    print(pcall(movement.go_to, crier, { timeout = 0 }))
                    print(pcall(movement.follow))");

                await script.Completion.WaitAsync(TestWorld.Timeout);

                Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);

                var printed = log.Entries.Skip(1).Select(entry => entry.Replace("[script] Information: ", string.Empty)).ToList();
                Assert.AreEqual("true\tfalse", printed[0]);
                Assert.AreEqual("90", printed[1]);
                Assert.AreEqual("true", printed[2]);
                Assert.AreEqual("true", printed[3]);
                Assert.AreEqual("true\ttrue", printed[4]);
                Assert.AreEqual("true\tfalse", printed[5]);
                Assert.AreEqual("false\tthe object isn't in the world around the character", printed[6]);
                Assert.AreEqual("false\tthe object isn't in the world around the character", printed[7]);
                Assert.AreEqual("false\tthe object isn't in the world around the character", printed[8]);
                StringAssert.Contains(printed[9], "within as a number of meters expected");
                StringAssert.Contains(printed[10], "timeout as a number of seconds expected");
                StringAssert.Contains(printed[11], "an object, or an object's ID expected");

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task AScript_TakesTheCharacterToAPlace()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server, DatFiles.Physics);
                await TestWorld.EnterAsync(server, client);
                await TestWorld.StandOnTheLandAsync(server, client);

                // A position as the client gives it, the map's coordinates as numbers, and as players write them. 0.04 of the map's is 9.6 m.
                var (script, log) = Start(client, @"
                    command_delay(0)
                    local began = character.position()
                    print(movement.go_to({ north = began.north, east = began.east + 0.04 }, { within = 1 }))
                    print(character.position().x - began.x > 8, math.abs(character.position().y - began.y) < 1.1)
                    print(movement.go_to(began, { within = 1 }))
                    print(math.abs(character.position().x - began.x) <= 1)
                    print(movement.go_to('42.1N, 33.6E', { within = 13 }))
                    print(movement.go_to({ cell = 0x01E50123, x = 30, y = -40, z = 0 }))
                    print(movement.go_to('102.1N, 0.0E'))
                    print(movement.go_to('0.0N, 0.0E', { timeout = 0.5 }))
                    print(pcall(movement.go_to, 'Holtburg'))
                    print(pcall(movement.go_to, { north = 42 }))");

                await script.Completion.WaitAsync(TimeSpan.FromSeconds(30));
                Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);

                var printed = log.Entries.Skip(1).Select(entry => entry.Replace("[script] Information: ", string.Empty)).ToList();
                Assert.AreEqual("true", printed[0]);
                Assert.AreEqual("true\ttrue", printed[1]);
                Assert.AreEqual("true", printed[2]);
                Assert.AreEqual("true", printed[3]);
                Assert.AreEqual("true", printed[4]);
                Assert.AreEqual("false\tthe place can't be walked to from here", printed[5]);
                Assert.AreEqual("false\tthe place can't be walked to from here", printed[6]);
                Assert.AreEqual("false\ttimed out", printed[7]);
                StringAssert.Contains(printed[8], "an object, a position, or coordinates such as '42.1N, 33.5E' expected");
                StringAssert.Contains(printed[9], "an object, or an object's ID expected");

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task AScript_ChoosesHowAWayIsLookedFor()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server, DatFiles.Physics);
                await TestWorld.EnterAsync(server, client);
                await TestWorld.StandOnTheLandAsync(server, client);

                // Somebody 12 m to the east, somebody 2 m to the west, and somebody between the two who is in the way.
                await server.SendAsync(RecordingSender.Write(TestWorld.Describe(Crier, "Town Crier", start + new Vector3(12, 0, 0), ObjectDescriptionFlag.None, instance: 1)),
                    GameMessageGroup.SmartboxQueue);
                await server.SendAsync(RecordingSender.Write(TestWorld.Describe(Herald, "Herald", start + new Vector3(-2, 0, 0), ObjectDescriptionFlag.None, instance: 1)),
                    GameMessageGroup.SmartboxQueue);
                await server.SendAsync(RecordingSender.Write(TestWorld.Describe(Guard, "Guard", start + new Vector3(5, 0, 0), ObjectDescriptionFlag.None, instance: 1)),
                    GameMessageGroup.SmartboxQueue);
                await WorldScript.WaitForAsync(() => client.Objects.Contains(Crier) && client.Objects.Contains(Herald) && client.Objects.Contains(Guard),
                    "the others to arrive");

                var (script, log) = Start(client, @"
                    command_delay(0)
                    local crier = world.find('Town Crier')
                    local herald = world.find('Herald')
                    print(movement.go_to(crier, { within = 3, timeout = 20, path = 'straight' }))
                    print(world.get(crier.id).distance > 6)
                    print(movement.go_to(crier, { within = 3, timeout = 20 }))
                    print(world.get(crier.id).distance <= 3)
                    print(movement.go_to(herald, { within = 3, timeout = 20, path = 'sweep' }))
                    print(world.get(herald.id).distance <= 3)
                    print(movement.follow(crier, { path = 'walk' }), movement.stop())
                    print(pcall(movement.go_to, crier, { path = 'fast' }))
                    print(pcall(movement.follow, crier, { path = 1 }))");

                await script.Completion.WaitAsync(TimeSpan.FromSeconds(60));

                Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);

                var printed = log.Entries.Skip(1).Select(entry => entry.Replace("[script] Information: ", string.Empty)).ToList();
                Assert.AreEqual("false\tsomething is in the way", printed[0]);
                Assert.AreEqual("true", printed[1]);
                Assert.AreEqual("true", printed[2]);
                Assert.AreEqual("true", printed[3]);
                Assert.AreEqual("true", printed[4]);
                Assert.AreEqual("true", printed[5]);
                Assert.AreEqual("true\ttrue", printed[6]);
                StringAssert.Contains(printed[7], "path as \"walk\", \"sweep\" or \"straight\" expected");
                StringAssert.Contains(printed[8], "path as \"walk\", \"sweep\" or \"straight\" expected");

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task AScript_GoesThroughADoor_ThatTheServerOpens()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server, DatFiles.Physics);
                await TestWorld.EnterAsync(server, client);
                await TestWorld.StandOnTheLandAsync(server, client);

                // The house 27 m to the north with its two doors closed, as a retail server has them, and somebody in its room.
                await server.SendAsync(RecordingSender.Write(DescribeDoor(WestDoor, new Vector3(75.7347f, 33.7347f, 94.082f),
                    new Quaternion(0, 0, -0.38268292f, 0.92387974f))), GameMessageGroup.SmartboxQueue);
                await server.SendAsync(RecordingSender.Write(DescribeDoor(EastDoor, new Vector3(81.6744f, 33.6286f, 94.082f),
                    new Quaternion(0, 0, 0.38268408f, 0.92387927f))), GameMessageGroup.SmartboxQueue);
                await server.SendAsync(RecordingSender.Write(TestWorld.Describe(Crier, "Town Crier", new Vector3(78.7f, 37, 94.005f), ObjectDescriptionFlag.None, instance: 1,
                    cell: 0xA9B4016A)), GameMessageGroup.SmartboxQueue);
                await WorldScript.WaitForAsync(() => client.Objects.Contains(WestDoor) && client.Objects.Contains(EastDoor) && client.Objects.Contains(Crier),
                    "the doors and the other to arrive");

                var (script, log) = Start(client, @"
                    command_delay(0)
                    print(movement.go_to(world.find('Town Crier'), { within = 1.5, timeout = 40 }))
                    print(character.position().indoors)");

                // The character stands before a door and uses it, as the retail client does for its player.
                var use = await server.ReceiveActionAsync(GameActionType.Use).WaitAsync(TimeSpan.FromSeconds(40));
                var door = BitConverter.ToUInt32(use.Data, 12);
                Assert.IsTrue(door == WestDoor || door == EastDoor, $"{door:X8}");

                // A retail server opens the door with a motion, and then answers the use.
                await server.SendAsync(RecordingSender.Write(new GameMessageMovementEvent(door, 1, MovementSequence: 2, ServerControlSequence: 1, IsAutonomous: false,
                    new MovementData
                    {
                        CurrentStyle = MotionStance.NonCombat,
                        State = new InterpretedMotionState { CurrentStyle = MotionStance.NonCombat, ForwardCommand = MotionCommand.On },
                    })), GameMessageGroup.SmartboxQueue);
                await server.SendAsync(TestMessages.CharacterEvent(TestWorld.Character, 2, GameEventType.UseDone, writer => writer.Write(0u)));

                await script.Completion.WaitAsync(TimeSpan.FromSeconds(60));

                Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);

                var printed = log.Entries.Skip(1).Select(entry => entry.Replace("[script] Information: ", string.Empty)).ToList();
                Assert.AreEqual("true", printed[0]);
                Assert.AreEqual("true", printed[1]);

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task WithoutTheDatFiles_AScriptIsToldWhy()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);

                var (script, log) = Start(client, "print(movement.available(), movement.start('forward')) print(movement.go_to(1)) print(movement.following())");
                await script.Completion.WaitAsync(TestWorld.Timeout);

                CollectionAssert.Contains(log.Entries, "[script] Information: false\tfalse\tthe client has no dat files, so the character can't move");
                CollectionAssert.Contains(log.Entries, "[script] Information: false\tthe client has no dat files, so the character can't move");
                CollectionAssert.Contains(log.Entries, "[script] Information: false");

                await client.DisposeAsync();
            }
        }

        /// <summary>
        /// The server describes the character again, with a body this time, on the land of the dat files.
        /// </summary>
        private static GameMessageObjectCreate DescribeDoor(uint id, Vector3 place, Quaternion facing)
        {
            return new GameMessageObjectCreate
            {
                ObjectId = id,
                Physics = new PhysicsDescription
                {
                    State = PhysicsState.ReportCollisions | PhysicsState.HasPhysicsBSP,
                    SetupId = 0x020019FF,
                    MotionTableId = 0x09000202,
                    Position = new WorldPosition(0xA9B4001A, place, facing),
                    Movement = new MovementData { CurrentStyle = MotionStance.NonCombat },
                    IsMovementAutonomous = false,
                    Sequences = new ObjectSequences(1, 1, 1, 1, 1, 1, 1, 1, 1),
                },
                Weenie = new WeenieDescription
                {
                    Name = "Door",
                    Type = ItemType.Misc,
                    ObjectFlags = ObjectDescriptionFlag.Stuck | ObjectDescriptionFlag.Attackable | ObjectDescriptionFlag.Door,
                    Usable = Usable.Remote,
                    UseRadius = 2,
                },
            };
        }

        private (Script, NamedLog) Start(GameClient client, string source)
        {
            var path = Path.Combine(directory, "move.lua");
            File.WriteAllText(path, source);

            var log = new NamedLog();
            var script = new Script(client, path, log.Create("script"));

            _ = Task.Run(async () =>
            {
                await foreach (var message in client.Messages.ReadAllAsync())
                    script.OnMessage(message);
            });

            script.Start();
            return (script, log);
        }
    }
}
