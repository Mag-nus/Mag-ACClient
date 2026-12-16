using System;
using System.Collections.Concurrent;
using System.Linq;

using Microsoft.Extensions.Logging;

namespace Mag_ACClient.Core.Tests.Helpers
{
    /// <summary>
    /// Keeps what every logger it makes writes, each entry as "[name] level: message".
    /// Sessions log from several threads at once.
    /// </summary>
    internal sealed class NamedLog
    {
        private readonly ConcurrentQueue<string> entries = new ConcurrentQueue<string>();

        public string[] Entries => entries.ToArray();

        public ILogger Create(string name)
        {
            return new Logger(this, name);
        }

        public bool Has(string entry)
        {
            return entries.Contains(entry);
        }

        private sealed class Logger : ILogger
        {
            private readonly NamedLog log;
            private readonly string name;

            public Logger(NamedLog log, string name)
            {
                this.log = log;
                this.name = name;
            }

            public IDisposable BeginScope<TState>(TState state)
            {
                return null;
            }

            public bool IsEnabled(LogLevel logLevel)
            {
                return true;
            }

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception exception, Func<TState, Exception, string> formatter)
            {
                log.entries.Enqueue($"[{name}] {logLevel}: {formatter(state, exception)}");
            }
        }
    }
}
