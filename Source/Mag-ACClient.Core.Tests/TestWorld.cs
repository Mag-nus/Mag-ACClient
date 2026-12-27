using System;
using System.Buffers.Binary;
using System.Numerics;
using System.Threading.Tasks;

using ACE.Entity;
using ACE.Entity.Enum;
using ACE.Networking.Client;
using ACE.Networking.Common;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameActions;
using ACE.Networking.Common.Messages.GameMessages;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Core.Movement;
using Mag_ACClient.Core.Networking;
using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests
{
    /// <summary>
    /// Puts a client's character in the world of the network tests' scripted server, over real sockets.
    /// </summary>
    internal static class TestWorld
    {
        public const uint Character = 0x50000001;
        public const uint Here = 0xA9B40019;

        /// <summary>
        /// Open ground in the landblock of <see cref="Here"/>, where the character stands once <see cref="StandOnTheLandAsync"/> has put it there.
        /// </summary>
        public static readonly Vector3 OnTheLand = new Vector3(84, 7.1f, 94.005f);

        public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

        /// <param name="physics">The dat files, for a character that can move, or null for one that can't.</param>
        /// <param name="teleportDelay">How long the character is in portal space, or null for as long as the retail client's.</param>
        public static GameClient NewClient(ScriptedServer server, ClientPhysics physics = null, TimeSpan? teleportDelay = null,
            ArrivedMessageHandler handler = null, TimeProvider timeProvider = null)
        {
            return new GameClient(new GameClientOptions
            {
                Physics = physics,
                Session = new ClientSessionOptions
                {
                    Connection = new ClientConnectionOptions
                    {
                        Host = "127.0.0.1",
                        Port = server.Port,
                        Account = ScriptedServer.Account,
                        Password = ScriptedServer.Password,
                    },
                    LoginCompleteDelay = TimeSpan.Zero,
                    TeleportCompleteDelay = teleportDelay ?? TimeSpan.FromSeconds(6.7),
                },
            }, timeProvider, handler: handler);
        }

        /// <summary>
        /// Logs in and enters the world.
        /// The character's description is its event 1, so the test's own events count from 2.
        /// </summary>
        public static async Task EnterAsync(ScriptedServer server, GameClient client)
        {
            var loggingIn = client.LogInAsync();
            await server.AcceptAsync();
            await server.SendAsync(TestMessages.CharacterList("testaccount", 11, (Character, "First")));
            await loggingIn.WaitAsync(Timeout);

            var entering = client.EnterWorldAsync(Character);
            await server.ReceiveAsync();
            await server.SendAsync(TestMessages.Opcode(GameMessageOpcode.CharacterEnterWorldServerReady));
            await server.ReceiveAsync();

            await server.SendAsync(TestMessages.PlayerCreate(Character), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(TestMessages.ObjectCreate(Character, Here, Vector3.One, Quaternion.Identity, firstSequence: 1), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(TestMessages.PlayerDescription(Character));
            await server.ReceiveActionAsync(GameActionType.LoginComplete);
            await entering.WaitAsync(Timeout);
        }

        /// <summary>
        /// Reads what the client sends of its own accord on entering the world, some of which it only queues.
        /// </summary>
        public static async Task SettleAsync(ScriptedServer server, GameClient client)
        {
            // The request that marks the end goes by itself: among what goes out together it could be the first.
            client.Session.FlushQueued();
            client.Session.SendAction(new GameActionAllegianceInfoRequest("the end of it"));
            await server.ReceiveActionAsync(GameActionType.AllegianceInfoRequest).WaitAsync(Timeout);
        }

        /// <summary>
        /// Describes the character again, with a body and at <see cref="OnTheLand"/>, and waits until it stands there. It takes the dat files.
        /// </summary>
        public static async Task StandOnTheLandAsync(ScriptedServer server, GameClient client)
        {
            await server.SendAsync(RecordingSender.Write(Describe(Character, "First", OnTheLand, ObjectDescriptionFlag.Player, instance: 100)),
                GameMessageGroup.SmartboxQueue);
            await WorldScript.WaitForAsync(() => client.Motion.Position?.Frame.Origin.Y > 7 && client.Motion.IsOnGround, "the character to stand");
        }

        /// <summary>
        /// Describes the character again, with room in its main pack and for side packs, as a real server does from the start.
        /// </summary>
        /// <param name="place">Where it is: with the dat files, somewhere on the land, such as <see cref="OnTheLand"/>.</param>
        public static async Task GiveRoomAsync(ScriptedServer server, GameClient client, byte items = 102, byte packs = 7, Vector3? place = null)
        {
            var character = Describe(Character, "First", place ?? Vector3.One, ObjectDescriptionFlag.Player | ObjectDescriptionFlag.Openable, instance: 100);
            character = character with { Weenie = character.Weenie with { ItemsCapacity = items, ContainersCapacity = packs } };

            await server.SendAsync(RecordingSender.Write(character), GameMessageGroup.SmartboxQueue);
            await WorldScript.WaitForAsync(() => client.Objects.Player?.Weenie.ItemsCapacity == items, "the character's packs");
        }

        /// <summary>
        /// A creature or a player with a human's body, standing in the peaceful stance.
        /// </summary>
        public static GameMessageObjectCreate Describe(uint id, string name, Vector3 place, ObjectDescriptionFlag flags, ushort instance, uint cell = Here)
        {
            return new GameMessageObjectCreate
            {
                ObjectId = id,
                Physics = new PhysicsDescription
                {
                    State = PhysicsState.ReportCollisions | PhysicsState.Gravity | PhysicsState.EdgeSlide,
                    SetupId = 0x02000001,
                    MotionTableId = 0x09000001,
                    Position = new WorldPosition(cell, place, Quaternion.Identity),
                    Movement = new MovementData { CurrentStyle = MotionStance.NonCombat },
                    IsMovementAutonomous = false,
                    Sequences = new ObjectSequences(1, 1, 1, 1, 1, 1, 1, 1, instance),
                },
                Weenie = new WeenieDescription { Name = name, Type = ItemType.Creature, ObjectFlags = flags },
            };
        }

        /// <summary>
        /// Something in the character's main pack.
        /// </summary>
        public static byte[] Carried(uint id, WeenieDescription weenie)
        {
            return RecordingSender.Write(new GameMessageObjectCreate
            {
                ObjectId = id,
                Physics = new PhysicsDescription { Sequences = new ObjectSequences(1, 1, 1, 1, 1, 1, 1, 1, 1) },
                Weenie = weenie with { ContainerId = Character },
            });
        }

        /// <summary>
        /// Reads the client's messages up to one of the character's events, by which time the client's state has taken it in.
        /// </summary>
        public static async Task ReadUntilEventAsync(GameClient client, uint stamp)
        {
            while (true)
            {
                var message = await client.Messages.ReadAsync().AsTask().WaitAsync(Timeout);
                if (message.Opcode == (uint)GameMessageOpcode.GameEvent && message.Data.Length >= 12
                    && BinaryPrimitives.ReadUInt32LittleEndian(message.Data.Span.Slice(8)) == stamp)
                    return;
            }
        }

        /// <summary>
        /// What follows a game action's opcode, sequence and action.
        /// </summary>
        public static string Arguments(ReceivedMessage action)
        {
            return Convert.ToHexString(action.Data.AsSpan(12));
        }
    }
}
