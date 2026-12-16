using System;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Mag_ACClient.Core.Tests.Helpers;
using Mag_ACClient.Tui.Drawing;
using Mag_ACClient.Tui.Terminal;

namespace Mag_ACClient.Tui.Tests
{
    /// <summary>
    /// A screen that keeps the last frame it was shown, for tests to read.
    /// </summary>
    internal sealed class MemoryTerminal : ITerminal
    {
        private readonly object gate = new object();
        private ScreenBuffer frame = new ScreenBuffer(0, 0);
        private (int X, int Y)? cursor;

        public int Width { get; set; } = 120;

        public int Height { get; set; } = 40;

        /// <summary>
        /// The characters of the last frame, one row to a line.
        /// </summary>
        public string Text
        {
            get
            {
                lock (gate)
                    return frame.ToText();
            }
        }

        public ScreenBuffer Frame
        {
            get
            {
                lock (gate)
                    return frame;
            }
        }

        public (int X, int Y)? Cursor
        {
            get
            {
                lock (gate)
                    return cursor;
            }
        }

        public void Present(ScreenBuffer next, (int X, int Y)? at)
        {
            lock (gate)
            {
                frame = next;
                cursor = at;
            }
        }

        /// <summary>
        /// Waits for the screen to show something, and fails with what it does show if it never comes.
        /// </summary>
        public async Task WaitForAsync(Func<string, bool> shows, string what)
        {
            for (var waited = 0; !shows(Text); waited += 10)
            {
                if (waited >= WorldScript.Timeout.TotalMilliseconds)
                    Assert.Fail($"The screen never showed {what}. It shows:\n{Text}");

                await Task.Delay(10);
            }
        }

        public Task WaitForAsync(string text)
        {
            return WaitForAsync(screen => screen.Contains(text), $"'{text}'");
        }
    }
}
