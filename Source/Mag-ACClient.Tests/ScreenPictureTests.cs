using System;
using System.IO;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Mag_ACClient.Core.Creation;
using Mag_ACClient.Core.Tests.Helpers;
using Mag_ACClient.Rendering;
using Mag_ACClient.Ui;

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

        private static void Picture(OffscreenRenderer renderer, ScreenDriver screen, string name, int scale = 1)
        {
            screen.Frame();
            var width = Width * scale;
            var height = Height * scale;
            var pixels = renderer.Render(screen.Draw, width, height, scale);

            // Saved before it is checked, so that a picture that fails can be looked at.
            var folder = Environment.GetEnvironmentVariable("MAG_ACCLIENT_PICTURES");
            if (!string.IsNullOrEmpty(folder))
            {
                Directory.CreateDirectory(folder);
                using (var file = File.Create(Path.Combine(folder, name + ".png")))
                    PngWriter.Write(file, width, height, pixels);
            }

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
