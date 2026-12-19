using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Mag_ACClient.Rendering;
using Mag_ACClient.Ui;

namespace Mag_ACClient.Tests
{
    /// <summary>
    /// Plays the client as a person would, with no window: it runs frames, finds what is written on them, and clicks and types.
    /// </summary>
    internal sealed class ScreenDriver
    {
        public const float Width = 1280;
        public const float Height = 820;

        private static readonly TimeSpan timeout = TimeSpan.FromSeconds(10);

        private readonly InputState input = new InputState();
        private double time;

        public ScreenDriver(ClientApp app)
        {
            App = app;
        }

        public ClientApp App { get; }

        public DrawList Draw => App.Ui.Draw;

        /// <summary>
        /// Everything written on the last frame, a piece to a line.
        /// </summary>
        public string Text => string.Join("\n", Draw.Texts.Select(run => run.Text));

        public void Frame()
        {
            time += 1.0 / 60;
            App.Frame(input, Width, Height, time);
            input.EndFrame();
        }

        public bool Shows(string text)
        {
            return Draw.Texts.Any(run => run.Text.Contains(text, StringComparison.Ordinal));
        }

        /// <summary>
        /// Runs frames until the text is on one, as the client hears from the server on other threads.
        /// </summary>
        public async Task WaitForAsync(string text, TimeSpan? atMost = null)
        {
            var waited = Stopwatch.StartNew();

            while (true)
            {
                Frame();

                if (Shows(text))
                    return;

                Assert.IsTrue(waited.Elapsed < (atMost ?? timeout), $"'{text}' never showed. The screen has:\n{Text}");
                await Task.Delay(10);
            }
        }

        /// <summary>
        /// Presses and lets go of the main button on a piece of text: the last one written, which is the one on top.
        /// </summary>
        public void Click(string text)
        {
            Frame();

            var runs = Draw.Texts.Where(run => run.Text == text).ToList();
            Assert.IsTrue(runs.Count > 0, $"Nothing says '{text}'. The screen has:\n{Text}");

            ClickAt(runs[runs.Count - 1].X + 3, runs[runs.Count - 1].Y + 6);
        }

        public void ClickAt(float x, float y)
        {
            input.MouseX = x;
            input.MouseY = y;
            input.MouseDown = true;
            input.MousePressed = true;
            Frame();

            input.MouseDown = false;
            input.MouseReleased = true;
            Frame();
        }

        public void Type(string text)
        {
            input.Typed.AddRange(text);
            Frame();
        }

        public void Press(UiKey key, bool shift = false, bool control = false)
        {
            input.Shift = shift;
            input.Control = control;
            input.Keys.Add(key);
            Frame();

            input.Shift = false;
            input.Control = false;
        }
    }
}
