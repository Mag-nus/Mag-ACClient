using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

using Mag_ACClient.Tui.Drawing;

namespace Mag_ACClient.Tui.Terminal
{
    /// <summary>
    /// A real terminal, drawn on with escape sequences.
    /// It takes over the terminal's other screen while it is in use, and gives the first one back when it is disposed of.
    /// </summary>
    internal sealed class AnsiTerminal : ITerminal, IDisposable
    {
        private readonly Stream output;
        private readonly Encoding encoding = new UTF8Encoding(false);
        private readonly Encoding consoleEncoding;
        private ScreenBuffer shown;

        public AnsiTerminal()
        {
            // The frames are written as UTF-8.
            // A Windows console reads what it is sent in its own code page unless it is told otherwise, and then shows each line-drawing
            // character as three wrong ones.
            consoleEncoding = SetConsoleEncoding(encoding);

            if (OperatingSystem.IsWindows())
                EnableEscapeSequences();

            output = Console.OpenStandardOutput();
            Send(AnsiWriter.EnterScreen);
        }

        public int Width => Measure(() => Console.WindowWidth, 80);

        public int Height => Measure(() => Console.WindowHeight, 24);

        public void Present(ScreenBuffer frame, (int X, int Y)? cursor)
        {
            Send(AnsiWriter.Write(shown, frame, cursor));
            shown = frame;
        }

        public void Dispose()
        {
            Send(AnsiWriter.LeaveScreen);

            // The console goes back to the code page it had.
            if (consoleEncoding != null)
                SetConsoleEncoding(consoleEncoding);
        }

        /// <summary>
        /// Sets the encoding the console reads output in, and returns the one it had, or null if there is no console to set.
        /// </summary>
        private static Encoding SetConsoleEncoding(Encoding wanted)
        {
            try
            {
                var before = Console.OutputEncoding;
                Console.OutputEncoding = wanted;
                return before;
            }
            catch (IOException)
            {
                return null;
            }
        }

        private void Send(string text)
        {
            var bytes = encoding.GetBytes(text);
            output.Write(bytes, 0, bytes.Length);
            output.Flush();
        }

        private static int Measure(Func<int> measure, int fallback)
        {
            // With no terminal behind it, the console can't say how big it is.
            try
            {
                var size = measure();
                return size > 0 ? size : fallback;
            }
            catch (IOException)
            {
                return fallback;
            }
        }

        /// <summary>
        /// Windows consoles take escape sequences only once asked to.
        /// </summary>
        private static void EnableEscapeSequences()
        {
            const int StandardOutput = -11;
            const uint ProcessEscapeSequences = 0x0004;

            var handle = GetStdHandle(StandardOutput);
            if (GetConsoleMode(handle, out var mode))
                SetConsoleMode(handle, mode | ProcessEscapeSequences);
        }

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetStdHandle(int handle);

        [DllImport("kernel32.dll")]
        private static extern bool GetConsoleMode(IntPtr handle, out uint mode);

        [DllImport("kernel32.dll")]
        private static extern bool SetConsoleMode(IntPtr handle, uint mode);
    }
}
