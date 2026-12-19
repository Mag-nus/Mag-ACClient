using System;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity;
using ACE.Entity.Enum;
using ACE.Networking.Common;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameMessages;
using ACE.Networking.Common.Messages.Structures;
using Mag_ACClient.Core.Movement;
using Mag_ACClient.Core.Tests.Helpers;
using Mag_ACClient.Screens;
using Mag_ACClient.Ui;
using Mag_ACClient.World;

namespace Mag_ACClient.Tests
{
    /// <summary>
    /// The graphical client in the world, against a server that a test scripts, with no window.
    /// The tests that stand the character on the ground read the retail dat files and are inconclusive without them.
    /// </summary>
    [TestClass]
    public class WorldTests
    {
        // A landblock of open ground, and a spot in it: the cell the scripted server names, 3 squares east of the landblock's corner.
        internal const uint Landblock = 0xA9B4;
        internal static readonly Vector2 Spot = new Vector2(84, 12);

        private static readonly TimeSpan timeout = WorldScript.Timeout;

        [TestMethod]
        public async Task ThePlayer_EntersTheWorld_AndShiftEscapeLogsOut()
        {
            using (var server = new ScriptedServer())
            {
                var screen = await AtCharactersAsync(server, physics: null);

                screen.Click("Enter world");
                Assert.AreEqual(WorldScript.First, await WorldScript.ServeWorldEntryAsync(server));
                await screen.WaitForAsync(GameConsole.Hint);

                Assert.IsTrue(screen.App.IsInWorld);
                // The world has the window to itself: the bar with the client's name and the server's is gone.
                Assert.IsFalse(screen.Shows("127.0.0.1"));
                // Without the dat files there is no ground to draw, and the console says so.
                Assert.IsTrue(screen.Shows("so the ground isn't drawn"));

                // Someone stands 5 metres north, and its name is written over it.
                await server.SendAsync(Create(0x80000010, new Vector3(1, 6, 1), "Town Crier", ObjectDescriptionFlag.None), GameMessageGroup.SmartboxQueue);
                await screen.WaitForAsync("Town Crier");

                var world = screen.App.World;
                Assert.AreEqual(2, world.Markers.Count);
                Assert.AreEqual(WorldPalette.Self, world.Markers.Single(marker => marker.Position == new Vector3(1, 1, 1)).Color);
                Assert.AreEqual(WorldPalette.Of(Core.ObjectClass.Npc), world.Markers.Single(marker => marker.Position == new Vector3(1, 6, 1)).Color);

                // The camera is behind the character, which faces north, and looks at it.
                Assert.IsTrue(world.Camera.Eye.Y < 1 && world.Camera.Eye.Z > 1);
                Assert.AreEqual(1, world.Camera.Target.X, 0.01f);

                // The name is over the middle of the window, as the one it names is straight ahead.
                var name = screen.Draw.Texts.Last(run => run.Text == "Town Crier");
                Assert.IsTrue(name.X > ScreenDriver.Width * 0.4f && name.X < ScreenDriver.Width * 0.6f && name.Y < ScreenDriver.Height * 0.6f);

                // Inside a building only the objects are drawn, and the view says so. The update is the character's second, of its first teleport.
                Assert.IsFalse(screen.Shows(WorldScreen.Indoors));
                await server.SendAsync(TestMessages.PositionUpdate(WorldScript.First, 0xA9B40105, new Vector3(80, 20, 95), 9, 2, 5), GameMessageGroup.SmartboxQueue);
                await screen.WaitForAsync(WorldScreen.Indoors);

                // retail: Escape alone is another action, and only with Shift does it log the character off.
                screen.Press(UiKey.Escape);
                screen.Frame();
                Assert.IsFalse(screen.Shows("Logging out"));

                screen.Press(UiKey.Escape, shift: true);
                screen.Frame();
                Assert.IsTrue(screen.Shows("Logging out"));
                Assert.AreEqual(WorldScript.First, await WorldScript.ServeLogoutAsync(server));

                // The same connection is back at its characters, and can go in again.
                await screen.WaitForAsync("Characters");
                Assert.IsFalse(screen.App.IsInWorld);
                Assert.IsNull(screen.App.World);

                screen.Click("+Second");
                screen.Click("Enter world");
                Assert.AreEqual(WorldScript.Second, await WorldScript.ServeWorldEntryAsync(server));
                await screen.WaitForAsync(GameConsole.Hint);

                await screen.App.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task Enter_OnTheList_EntersTheWorldToo()
        {
            using (var server = new ScriptedServer())
            {
                var screen = await AtCharactersAsync(server, physics: null);

                screen.Press(UiKey.Enter);
                screen.Frame();
                Assert.IsTrue(screen.Shows("Entering the world as First"));

                await WorldScript.ServeWorldEntryAsync(server);
                await screen.WaitForAsync(GameConsole.Hint);

                await screen.App.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task TheConsole_ShowsWhatIsHeard_AndSendsWhatIsTyped()
        {
            using (var server = new ScriptedServer())
            {
                var screen = await InWorldAsync(server, physics: null);
                var console = screen.App.WorldScreen.Console;

                await server.SendAsync(TestMessages.Speech("well met", "Bob", 0x50000009));
                await screen.WaitForAsync("Bob says, \"well met\"");

                screen.Press(UiKey.Enter);
                screen.Type("hello there");
                screen.Press(UiKey.Enter);

                Assert.AreEqual("hello there", Text(await server.ReceiveActionAsync(GameActionType.Talk).WaitAsync(timeout)));
                Assert.IsFalse(console.IsTyping);

                // A command the retail client doesn't have is the server's to answer: it goes as speech, and the client does nothing of its own.
                foreach (var word in new[] { "logout", "quit", "script" })
                {
                    screen.Press(UiKey.Enter);
                    screen.Type("/" + word);
                    screen.Press(UiKey.Enter);

                    Assert.AreEqual("@" + word, Text(await server.ReceiveActionAsync(GameActionType.Talk).WaitAsync(timeout)));
                }

                screen.Frame();
                Assert.IsTrue(screen.App.IsInWorld);
                Assert.IsFalse(screen.App.WantsToQuit);
                Assert.IsFalse(screen.Shows("Logging out"));

                // One of the retail client's own that this client doesn't do yet is answered in the console.
                screen.Press(UiKey.Enter);
                screen.Type("/die");
                screen.Press(UiKey.Enter);
                screen.Frame();
                Assert.IsTrue(screen.Shows("\"die\" command yet"), screen.Text);

                await screen.App.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task WhenTheConnectionIsLostInTheWorld_TheClientSaysSo()
        {
            using (var server = new ScriptedServer())
            {
                var screen = await InWorldAsync(server, physics: null);

                await server.DisconnectAsync();
                await screen.WaitForAsync("Not connected");

                Assert.IsTrue(screen.Shows("The connection to the server was lost."));
                Assert.IsTrue(screen.Shows("Try again"));
                Assert.IsFalse(screen.App.IsInWorld);
                Assert.IsNull(screen.App.World);

                await screen.App.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task TheCharacter_IsShownOnTheGround_AndCantLogOutInMidAir()
        {
            var physics = DatFiles.Physics;

            using (var server = new ScriptedServer())
            {
                var screen = await InWorldAsync(server, physics);
                var motion = screen.App.Client.Motion;
                var ground = DatFiles.HighestGroundIn(Landblock, (int)(Spot.X / 24), (int)(Spot.Y / 24));

                // Until the server gives the character a body there is nothing to show.
                Assert.IsTrue(screen.Shows(WorldScreen.Waiting));
                Assert.IsNull(screen.App.World);

                // It gets one 25 metres up, and falls.
                await server.SendAsync(CreateWithBody(WorldScript.First, new Vector3(Spot, ground + 25), "First", ObjectDescriptionFlag.Player), GameMessageGroup.SmartboxQueue);
                await WaitForAsync(screen, () => motion.Position != null, "the character's body");

                screen.Press(UiKey.Escape, shift: true);
                screen.Frame();
                Assert.IsTrue(screen.Shows(ClientApp.InMidAir), screen.Text);
                Assert.IsFalse(screen.Shows("Logging out"));

                // The ground of the landblocks around is drawn, a few more each frame.
                await WaitForAsync(screen, () => screen.App.World != null && screen.App.World.Tiles.Count == 25, "the ground");

                var tile = screen.App.World.Tiles.Single(t => t.Offset == Vector3.Zero);
                Assert.AreEqual(128 * 3, tile.Mesh.Vertices.Length);

                await WaitForAsync(screen, () => motion.IsInContact, "the character to land");

                // It stands on the ground that is drawn: within the cell's heights, and the camera looks at it.
                var marker = screen.App.World.Markers.Single(m => m.Color == WorldPalette.Self);
                Assert.AreEqual(Spot.X, marker.Position.X, 0.5f);
                Assert.IsTrue(marker.Position.Z <= ground + 0.1f && marker.Position.Z > ground - 12, $"It stands at {marker.Position.Z}, and the ground is under {ground}.");
                Assert.IsTrue(marker.Height > 1 && marker.Radius > 0.1f);

                screen.Press(UiKey.Escape, shift: true);
                screen.Frame();
                Assert.IsTrue(screen.Shows("Logging out"), screen.Text);
                await WorldScript.ServeLogoutAsync(server);
                await screen.WaitForAsync("Characters");

                await screen.App.DisposeAsync();
            }
        }

        /// <summary>
        /// A client that has logged in and shows the account's characters.
        /// </summary>
        internal static async Task<ScreenDriver> AtCharactersAsync(ScriptedServer server, ClientPhysics physics)
        {
            var screen = ClientAppTests.NewScreen(server, physics);
            await WorldScript.ServeLoginAsync(server);
            await screen.WaitForAsync("Characters");

            return screen;
        }

        /// <summary>
        /// A client whose first character is in the world, where the scripted server puts it.
        /// </summary>
        internal static async Task<ScreenDriver> InWorldAsync(ScriptedServer server, ClientPhysics physics)
        {
            var screen = await AtCharactersAsync(server, physics);

            screen.Click("Enter world");
            await WorldScript.ServeWorldEntryAsync(server);
            await screen.WaitForAsync(GameConsole.Hint);

            return screen;
        }

        /// <summary>
        /// Something for the server to put in the world with a body, which the dat files give a shape and a size: a person's.
        /// Sent for the character, it is the character again, with a body this time.
        /// </summary>
        internal static byte[] CreateWithBody(uint id, Vector3 origin, string name, ObjectDescriptionFlag flags, ItemType type = ItemType.Creature, float heading = 0)
        {
            return RecordingSender.Write(new GameMessageObjectCreate
            {
                ObjectId = id,
                Physics = new PhysicsDescription
                {
                    State = PhysicsState.ReportCollisions | PhysicsState.Gravity | PhysicsState.EdgeSlide,
                    SetupId = 0x02000001,
                    MotionTableId = 0x09000001,
                    Position = new WorldPosition(WorldScript.Here, origin, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, heading)),
                    Movement = new MovementData { CurrentStyle = MotionStance.NonCombat },
                    IsMovementAutonomous = false,
                    Sequences = new ObjectSequences(1, 1, 1, 1, 1, 1, 1, 1, 100),
                },
                Weenie = new WeenieDescription { Name = name, Type = type, ObjectFlags = flags },
            });
        }

        /// <summary>
        /// Something for the server to put in the world beside the character, with no body.
        /// </summary>
        internal static byte[] Create(uint id, Vector3 origin, string name, ObjectDescriptionFlag flags, ItemType type = ItemType.Creature)
        {
            return TestMessages.ObjectCreate(id, WorldScript.Here, origin, Quaternion.Identity, new ObjectSequences(1, 1, 1, 1, 1, 1, 1, 1, 1), name, type, flags);
        }

        /// <summary>
        /// Runs frames until something is so.
        /// </summary>
        internal static async Task WaitForAsync(ScreenDriver screen, Func<bool> condition, string what)
        {
            for (var waited = 0; ; waited += 10)
            {
                screen.Frame();

                if (condition())
                    return;

                Assert.IsTrue(waited < timeout.TotalMilliseconds, $"Waited too long for {what}. The screen has:\n{screen.Text}");
                await Task.Delay(10);
            }
        }

        // The text that is a game action's first argument.
        private static string Text(ReceivedMessage action)
        {
            var length = BitConverter.ToUInt16(action.Data, 12);
            return Encoding.Latin1.GetString(action.Data, 14, length);
        }
    }
}
