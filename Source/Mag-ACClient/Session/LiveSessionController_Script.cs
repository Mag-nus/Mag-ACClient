using System;
using System.Collections.Generic;

using Microsoft.Extensions.Logging;

using ACE.Networking.Common.Messages.GameEvents;

using Mag_ACClient.Core.Networking;
using Mag_ACClient.Core.Scripting;

namespace Mag_ACClient
{
    /// <summary>
    /// The one script the live bridge can have running.
    /// </summary>
    public sealed partial class LiveSessionController
    {
        private Script script;

        /// <summary>
        /// Starts a script for the character in place of any that is running, or returns null out of the world.
        /// </summary>
        public Script StartScript(string path, ScriptOutput output)
        {
            if (phase != Phase.InWorld || client == null)
                return null;

            StopScript();
            script = new Script(client, path, output);
            script.Start();
            return script;
        }

        public void StopScript() => script?.Stop();

        public Script CurrentScript => script;

        // True for a question that the script has taken, which the interface then leaves to it.
        private bool GiveToScript(ArrivedMessage message) =>
            script != null && script.OnMessage(message) && message.TryReadEvent(out GameEventCharacterConfirmationRequest _);
    }

    /// <summary>
    /// Keeps what a script prints and logs, for the bridge to report.
    /// </summary>
    public sealed class ScriptOutput : ILogger
    {
        private const int Kept = 200;
        private readonly Queue<string> lines = new Queue<string>();

        public IDisposable BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception exception, Func<TState, Exception, string> formatter)
        {
            if (!IsEnabled(logLevel))
                return;

            lock (lines)
            {
                lines.Enqueue(formatter(state, exception));
                if (lines.Count > Kept)
                    lines.Dequeue();
            }
        }

        public string[] ToArray()
        {
            lock (lines)
                return lines.ToArray();
        }
    }
}
