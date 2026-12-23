using System;
using System.Buffers.Binary;
using System.Numerics;
using System.Threading.Tasks;

using ACE.Networking.Client;
using ACE.Networking.Common;
using ACE.Networking.Common.Messages;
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

        public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

        /// <param name="physics">The dat files, for a character that can move, or null for one that can't.</param>
        public static GameClient NewClient(ScriptedServer server, ClientPhysics physics = null, ArrivedMessageHandler handler = null)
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
                },
            }, handler: handler);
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
