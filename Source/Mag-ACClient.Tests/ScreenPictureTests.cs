using System;
using System.IO;
using System.Numerics;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using ACE.Networking.Common;
using Mag_ACClient.Core.Creation;
using Mag_ACClient.Core.Tests.Helpers;
using Mag_ACClient.Rendering;
using Mag_ACClient.Ui;
using Mag_ACClient.World;

namespace Mag_ACClient.Tests
{
    /// <summary>
    /// Draws each screen with OpenGL and checks that something came out.
    /// With MAG_ACCLIENT_PICTURES set to a folder, each is also saved there as a PNG, to look at.
    /// It is inconclusive without a display, and without the retail dat files.
    /// </summary>
    [TestClass]
    public class ScreenPictureTests
    {
        private const int Width = (int)ScreenDriver.Width;
        private const int Height = (int)ScreenDriver.Height;

        [TestMethod]
        public async Task EveryScreen_IsDrawn()
        {
            var physics = DatFiles.Physics;

            using (var renderer = OffscreenRenderer.TryCreate())
            using (var server = new ScriptedServer())
            {
                if (renderer == null)
                    Assert.Inconclusive("No window could be made: there is no display or no OpenGL 3.3.");

                var screen = ClientAppTests.NewScreen(server, physics);
                screen.Frame();
                Picture(renderer, screen, "01-connecting");

                await WorldScript.ServeLoginAsync(server);
                await screen.WaitForAsync("Characters");
                Picture(renderer, screen, "02-characters");

                screen.Click("Delete");
                screen.Type("Fir");
                Picture(renderer, screen, "03-delete");
                screen.Click("Cancel");

                screen.Click("New character");
                Picture(renderer, screen, "04-heritage");
                screen.Click("Next");
                Picture(renderer, screen, "05-looks");
                screen.Click("Next");
                screen.Click(CharacterCreator.From(physics).Templates[2]);
                Picture(renderer, screen, "06-profession");
                screen.Click("Next");
                Picture(renderer, screen, "07-skills");
                screen.Click("Next");
                Picture(renderer, screen, "08-town");
                screen.Click("Next");
                screen.Type("anne-marie macLeod");
                Picture(renderer, screen, "09-review");

                await screen.App.DisposeAsync();
            }
        }

        /// <summary>
        /// A display with two pixels to a unit, or one that Windows scales to 200%: the same screen on twice the pixels, with its letters drawn at twice
        /// the size and not stretched.
        /// </summary>
        [TestMethod]
        public async Task AScreen_IsDrawnForADenseDisplay()
        {
            using (var renderer = OffscreenRenderer.TryCreate())
            using (var server = new ScriptedServer())
            {
                if (renderer == null)
                    Assert.Inconclusive("No window could be made: there is no display or no OpenGL 3.3.");

                Console.WriteLine($"This display's scale: {renderer.PixelsPerUnit}");
                Assert.IsTrue(renderer.PixelsPerUnit >= 1);

                var screen = ClientAppTests.NewScreen(server, physics: null, scale: 2);
                await WorldScript.ServeLoginAsync(server);
                await screen.WaitForAsync("Characters");

                // The letters' picture has twice the pixels each way that the units say.
                Assert.AreEqual(2, screen.App.Ui.Fonts.Normal.Scale);

                Picture(renderer, screen, "10-characters-twice", scale: 2);

                await screen.App.DisposeAsync();
            }
        }

        /// <summary>
        /// The world around a character that stands on the dat files' ground, with others near it and text in the console.
        /// </summary>
        [TestMethod]
        public async Task TheWorld_IsDrawn()
        {
            var physics = DatFiles.Physics;

            using (var renderer = OffscreenRenderer.TryCreate())
            using (var server = new ScriptedServer())
            {
                if (renderer == null)
                    Assert.Inconclusive("No window could be made: there is no display or no OpenGL 3.3.");

                var screen = await WorldTests.InWorldAsync(server, physics);
                var motion = screen.App.Client.Motion;
                var ground = DatFiles.HighestGroundIn(WorldTests.Landblock, (int)(WorldTests.Spot.X / 24), (int)(WorldTests.Spot.Y / 24));
                var spot = new Vector3(WorldTests.Spot, ground + 0.5f);

                await server.SendAsync(WorldTests.CreateWithBody(WorldScript.First, spot, "First", ObjectDescriptionFlag.Player), GameMessageGroup.SmartboxQueue);

                // A few others around it, each of another kind and so of another color.
                var others = new (string Name, Vector3 Away, ObjectDescriptionFlag Flags, ItemType Type)[]
                {
                    ("Town Crier", new Vector3(-2, 6, 0), ObjectDescriptionFlag.None, ItemType.Creature),
                    ("Drudge Skulker", new Vector3(5, 14, 0), ObjectDescriptionFlag.Attackable, ItemType.Creature),
                    ("Shopkeeper", new Vector3(-9, 11, 0), ObjectDescriptionFlag.Vendor, ItemType.Creature),
                    ("Another Player", new Vector3(3, 3, 0), ObjectDescriptionFlag.Player, ItemType.Creature),
                    ("Portal to Town", new Vector3(-4, 24, 0), ObjectDescriptionFlag.Portal, ItemType.Portal),
                    ("Life Stone", new Vector3(11, 30, 0), ObjectDescriptionFlag.LifeStone, ItemType.LifeStone),
                };

                for (var i = 0; i < others.Length; i++)
                {
                    var other = others[i];
                    var message = WorldTests.CreateWithBody(0x80000100 + (uint)i, spot + other.Away, other.Name, other.Flags, other.Type, heading: i);
                    await server.SendAsync(message, GameMessageGroup.SmartboxQueue);
                }

                await server.SendAsync(TestMessages.Speech("Hear ye, hear ye!", "Town Crier", 0x80000100));
                await screen.WaitForAsync("Hear ye, hear ye!");
                await WorldTests.WaitForAsync(screen, () => motion.IsInContact && screen.App.World != null && screen.App.World.Tiles.Count == 25, "the world");
                await screen.WaitForAsync("Life Stone");

                var seen = WorldPicture(renderer, screen, "11-world");

                // The sky is above and the ground below, and the character's own post is in the middle of the view.
                Assert.IsTrue(seen.Sky > 0.02 && seen.Sky < 0.6, $"{seen.Sky:P0} of the picture is sky.");
                Assert.IsTrue(seen.Self > 100, $"{seen.Self} pixels are of the character's color.");

                // With a line being typed, the console is darker behind and the line is boxed.
                screen.Press(UiKey.Enter);
                screen.Type("/tell Town Crier, what news?");
                WorldPicture(renderer, screen, "12-world-typing");

                await screen.App.DisposeAsync();
            }
        }

        /// <summary>
        /// Draws the world's screen as the window does, and counts what is in the picture.
        /// </summary>
        private static (double Sky, int Self) WorldPicture(OffscreenRenderer renderer, ScreenDriver screen, string name)
        {
            screen.Frame();
            Assert.IsNotNull(screen.App.World, $"{name}: there is no world to draw.");

            var pixels = renderer.Render(screen.Draw, Width, Height, 1, screen.App.World);
            Save(name, Width, Height, pixels);

            var sky = 0;
            var self = 0;

            for (var i = 0; i < pixels.Length; i += 4)
            {
                Assert.AreEqual(255, pixels[i + 3], $"{name}: a pixel was never drawn.");

                if (Near(pixels, i, WorldPalette.Sky, 3))
                    sky++;

                // The post is lit, so its color is lighter on one side and darker on the other.
                if (Near(pixels, i, WorldPalette.Self, 45) && pixels[i + 2] > pixels[i] + 40)
                    self++;
            }

            return (sky / (double)(Width * Height), self);
        }

        private static bool Near(byte[] pixels, int at, Color color, int within)
        {
            return Math.Abs(pixels[at] - color.R) <= within && Math.Abs(pixels[at + 1] - color.G) <= within && Math.Abs(pixels[at + 2] - color.B) <= within;
        }

        // Saved before it is checked, so that a picture that fails can be looked at.
        private static void Save(string name, int width, int height, byte[] pixels)
        {
            var folder = Environment.GetEnvironmentVariable("MAG_ACCLIENT_PICTURES");
            if (string.IsNullOrEmpty(folder))
                return;

            Directory.CreateDirectory(folder);
            using (var file = File.Create(Path.Combine(folder, name + ".png")))
                PngWriter.Write(file, width, height, pixels);
        }

        private static void Picture(OffscreenRenderer renderer, ScreenDriver screen, string name, int scale = 1)
        {
            screen.Frame();
            var width = Width * scale;
            var height = Height * scale;
            var pixels = renderer.Render(screen.Draw, width, height, scale);
            Save(name, width, height, pixels);

            // Every pixel was drawn, and the title in the top bar is there in its own color, give or take what blending rounds off.
            var accent = Theme.Accent;
            var title = 0;

            for (var i = 0; i < pixels.Length; i += 4)
            {
                Assert.AreEqual(255, pixels[i + 3], $"{name}: a pixel was never drawn.");

                if (i / 4 / width < 40 * scale && Math.Abs(pixels[i] - accent.R) <= 3 && Math.Abs(pixels[i + 1] - accent.G) <= 3 && Math.Abs(pixels[i + 2] - accent.B) <= 3)
                    title++;
            }

            Assert.IsTrue(title > 20 * scale, $"{name}: the title isn't in the top bar ({title} pixels of its color).");
        }
    }
}
