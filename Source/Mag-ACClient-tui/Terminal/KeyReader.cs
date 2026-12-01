using System;
using System.Threading;

namespace Mag_ACClient.Tui.Terminal
{
    /// <summary>
    /// Reads the keys typed at the console, on a thread of its own, and hands each one on.
    /// </summary>
    internal static class KeyReader
    {
        /// <summary>
        /// Starts reading.
        /// It stops by itself when the console can give no more keys, and with the process.
        /// </summary>
        public static void Start(Action<ConsoleKeyInfo> onKey)
        {
            var thread = new Thread(() =>
            {
                try
                {
                    while (true)
                        onKey(Console.ReadKey(intercept: true));
                }
                catch (InvalidOperationException)
                {
                    // The input isn't a console: there are no keys to read.
                }
            })
            {
                IsBackground = true,
                Name = "keys",
            };

            thread.Start();
        }
    }
}
