using System;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using ACE.Networking.Client;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameMessages;
using ACE.Networking.Common.Messages.Structures;
using Mag_ACClient.Core;
using Mag_ACClient.Core.Creation;
using Mag_ACClient.Core.Movement;
using Mag_ACClient.Core.Networking;
using Mag_ACClient.Core.Tests.Helpers;
using Mag_ACClient.Ui;

namespace Mag_ACClient.Tests
{
    /// <summary>
    /// The graphical client against a server that a test scripts, with no window: the screens are read by what they write.
    /// The tests that make a character read the retail dat files and are inconclusive without them.
    /// </summary>
    [TestClass]
    public class ClientAppTests
    {
        private static readonly TimeSpan timeout = WorldScript.Timeout;

        [TestMethod]
        public async Task ThePlayer_SeesTheAccountsCharacters()
        {
            using (var server = new ScriptedServer())
            {
                var screen = NewScreen(server, physics: null);
                screen.Frame();
                Assert.IsTrue(screen.Shows("Connecting to 127.0.0.1:" + server.Port));

                await WorldScript.ServeLoginAsync(server);
                await screen.WaitForAsync("Characters");

                Assert.IsTrue(screen.Shows("First"));
                Assert.IsTrue(screen.Shows("+Second"));
                Assert.IsTrue(screen.Shows("2 of 11 slots used"));
                // Without the dat files there is nothing to make a character from, and the screen says so.
                Assert.IsTrue(screen.Shows("Making a character takes"));

                await screen.App.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task ThePlayer_MakesACharacter()
        {
            var physics = DatFiles.Physics;

            using (var server = new ScriptedServer())
            {
                var screen = NewScreen(server, physics);
                await WorldScript.ServeLoginAsync(server);
                await screen.WaitForAsync("Characters");

                screen.Click("New character");
                await screen.WaitForAsync("Attribute credits");

                // The second profession in the dat file's list, and then on to the last page.
                screen.Click("3   Profession");
                screen.Click(CharacterCreator.From(physics).Templates[1]);
                screen.Click("6   Name and review");
                screen.Type("newcomer");
                Assert.IsTrue(screen.Shows("Will be created as Newcomer"));

                screen.Click("Create");
                var request = await server.ReceiveOpcodeAsync(GameMessageOpcode.CharacterCreate).WaitAsync(timeout);

                Assert.IsTrue(WholeMessage.TryRead(request.Data, out GameMessageCharacterCreate sent));
                Assert.AreEqual("Newcomer", sent.Character.Name);
                Assert.AreEqual(HeritageGroup.Aluvian, sent.Character.Heritage);
                Assert.AreEqual(1, sent.Character.Template);
                Assert.AreEqual(55, sent.Character.Skills.Count);
                // The cursor was on the first character the server listed.
                Assert.AreEqual(0u, sent.Character.Slot);
                Assert.AreEqual(1u, sent.Character.ClassId);

                screen.Frame();
                Assert.IsTrue(screen.Shows("Creating the character"));

                await server.SendAsync(TestMessages.CharacterCreateResponse(1, 0x50000003, "Newcomer"));
                await screen.WaitForAsync("Newcomer was created.");

                Assert.IsTrue(screen.Shows("3 of 11 slots used"));
                await screen.App.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task ACharacterWithCreditsLeft_IsAskedAbout_AndARefusedName_ComesBackToTheLastPage()
        {
            var physics = DatFiles.Physics;

            using (var server = new ScriptedServer())
            {
                var screen = NewScreen(server, physics);
                await WorldScript.ServeLoginAsync(server);
                await screen.WaitForAsync("Characters");

                screen.Click("New character");
                screen.Click("6   Name and review");
                screen.Type("First");
                screen.Click("Create");

                // Nothing has been spent, so the client asks before it sends.
                Assert.IsTrue(screen.Shows("Attribute credits left over"));
                screen.Click("Create anyway");

                await server.ReceiveOpcodeAsync(GameMessageOpcode.CharacterCreate).WaitAsync(timeout);
                await server.SendAsync(TestMessages.CharacterCreateResponse((uint)CharacterGenerationVerificationResponse.NameInUse));

                await screen.WaitForAsync("That name is already taken. Choose another.");
                Assert.IsTrue(screen.Shows("New character"));

                screen.Click("Cancel");
                await screen.WaitForAsync("2 of 11 slots used");
                await screen.App.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task ThePlayer_DeletesACharacter_OnlyAfterTypingItsName()
        {
            using (var server = new ScriptedServer())
            {
                var screen = NewScreen(server, physics: null);
                await WorldScript.ServeLoginAsync(server);
                await screen.WaitForAsync("Characters");

                screen.Click("+Second");
                screen.Click("Delete");
                Assert.IsTrue(screen.Shows("Delete +Second?"));

                // The wrong name doesn't unlock the button.
                screen.Type("first");
                screen.Click("Delete character");
                Assert.IsTrue(screen.Shows("Delete +Second?"));

                for (var i = 0; i < 5; i++)
                    screen.Press(UiKey.Backspace);

                screen.Type("+second");
                screen.Click("Delete character");

                // The request names the character by its place in the server's list.
                var request = await server.ReceiveOpcodeAsync(GameMessageOpcode.CharacterDelete).WaitAsync(timeout);
                Assert.AreEqual(1u, BitConverter.ToUInt32(request.Data, request.Data.Length - 4));

                await server.SendAsync(TestMessages.Opcode(GameMessageOpcode.CharacterDelete));
                await server.SendAsync(TestMessages.CharacterList(ScriptedServer.Account, 11, (WorldScript.First, "First")));

                await screen.WaitForAsync("+Second was deleted.");
                Assert.IsTrue(screen.Shows("1 of 11 slots used"));
                await screen.App.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task ALostConnection_IsSaid_AndCanBeTriedAgain()
        {
            using (var server = new ScriptedServer())
            {
                var screen = NewScreen(server, physics: null);
                await WorldScript.ServeLoginAsync(server);
                await screen.WaitForAsync("Characters");

                await server.DisconnectAsync();
                await screen.WaitForAsync("Not connected");
                Assert.IsTrue(screen.Shows("Try again"));

                await screen.App.DisposeAsync();
            }
        }

        internal static ScreenDriver NewScreen(ScriptedServer server, ClientPhysics physics, float scale = 1)
        {
            var options = new ClientAppOptions
            {
                Host = "127.0.0.1",
                Port = server.Port,
                Account = ScriptedServer.Account,
                Physics = physics,
                Random = new Random(1),
                CreateClientOptions = () => new GameClientOptions
                {
                    Physics = physics,
                    Session = new ClientSessionOptions
                    {
                        Connection = new ClientConnectionOptions { Host = "127.0.0.1", Port = server.Port, Account = ScriptedServer.Account, Password = ScriptedServer.Password },
                    },
                },
            };

            var app = new ClientApp(options, new UiContext(new FontSet(scale)));
            app.Connect();

            return new ScreenDriver(app);
        }
    }
}
