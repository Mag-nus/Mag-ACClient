using System;
using System.Numerics;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Networking.Client;
using ACE.Networking.Common;
using ACE.Networking.Common.GameAction;
using ACE.Networking.Common.GameMessages;
using ACE.Networking.Tests;
using Mag_ACClient.Core;

namespace Mag_ACClient.Cli.Tests
{
    /// <summary>
    /// The server's side of what a session does, played by the network tests' scripted server over real sockets.
    /// </summary>
    internal static class ServerScript
    {
        public const uint First = 0x50000001;
        public const uint Second = 0x50000002;

        public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

        /// <summary>
        /// The account's two characters, the second an admin's.
        /// </summary>
        public static readonly (uint Id, string Name)[] Characters = { (First, "First"), (Second, "+Second") };

        private const uint Here = 0xA9B40019;

        /// <summary>
        /// The options of a client that logs in to this server.
        /// </summary>
        public static GameClientOptions Options(ScriptedServer server)
        {
            return new GameClientOptions
            {
                Session = new ClientSessionOptions
                {
                    Connection = new ClientConnectionOptions
                    {
                        Host = "127.0.0.1",
                        Port = server.Port,
                        Account = Harness.Account,
                        Password = Harness.Password,
                    },
                    LoginCompleteDelay = TimeSpan.Zero,
                },
                ObjectTracking = ObjectTracking.OwnCharacter,
            };
        }

        /// <summary>
        /// Takes a login and sends the account's characters.
        /// </summary>
        public static async Task ServeLoginAsync(ScriptedServer server)
        {
            await server.AcceptAsync().WaitAsync(Timeout);
            await server.SendAsync(TestMessages.CharacterList(Harness.Account, 11, Characters));
        }

        /// <summary>
        /// Takes a login and lets the character the client asks for into the world.
        /// Returns which character that was.
        /// </summary>
        public static async Task<uint> ServeEntryAsync(ScriptedServer server)
        {
            await ServeLoginAsync(server);

            await server.ReceiveOpcodeAsync(GameMessageOpcode.CharacterEnterWorldRequest).WaitAsync(Timeout);
            await server.SendAsync(TestMessages.Opcode(GameMessageOpcode.CharacterEnterWorldServerReady));

            // The opcode, then the character.
            var entering = await server.ReceiveOpcodeAsync(GameMessageOpcode.CharacterEnterWorld).WaitAsync(Timeout);
            var characterId = BitConverter.ToUInt32(entering.Data, 4);

            await server.SendAsync(TestMessages.PlayerCreate(characterId), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(TestMessages.ObjectCreate(characterId, Here, Vector3.One, Quaternion.Identity, firstSequence: 1), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(TestMessages.PlayerDescription(characterId));
            await server.ReceiveActionAsync(GameActionType.LoginComplete).WaitAsync(Timeout);

            return characterId;
        }

        /// <summary>
        /// Sees a character out of the world as a server does: the empty log-off, then the account's characters.
        /// Returns which character the client asked to take out.
        /// </summary>
        public static async Task<uint> ServeLogoutAsync(ScriptedServer server)
        {
            var request = await server.ReceiveOpcodeAsync(GameMessageOpcode.CharacterLogOff).WaitAsync(Timeout);

            await server.SendAsync(TestMessages.Opcode(GameMessageOpcode.CharacterLogOff));
            await server.SendAsync(TestMessages.CharacterList(Harness.Account, 11, Characters));

            return BitConverter.ToUInt32(request.Data, 4);
        }

        /// <summary>
        /// Waits for something another thread does.
        /// </summary>
        public static async Task WaitForAsync(Func<bool> condition, string what)
        {
            for (var waited = 0; !condition(); waited += 10)
            {
                Assert.IsTrue(waited < Timeout.TotalMilliseconds, $"Waited too long for {what}.");
                await Task.Delay(10);
            }
        }
    }
}
