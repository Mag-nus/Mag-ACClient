using System;

using Microsoft.Extensions.Logging;

namespace Mag_ACClient
{
    /// <summary>
    /// Writes what the client and ACE's libraries log to the console's error stream, one line an entry.
    /// </summary>
    internal sealed class ConsoleLoggerProvider : ILoggerProvider
    {
        private readonly LogLevel least;

        /// <param name="least">The least severe level written.</param>
        public ConsoleLoggerProvider(LogLevel least)
        {
            this.least = least;
        }

        public ILogger CreateLogger(string categoryName)
        {
            return new ConsoleLogger(this, categoryName);
        }

        public void Dispose()
        {
        }

        private sealed class ConsoleLogger : ILogger
        {
            private readonly ConsoleLoggerProvider provider;
            private readonly string name;

            public ConsoleLogger(ConsoleLoggerProvider provider, string name)
            {
                this.provider = provider;
                this.name = name;
            }

            public IDisposable BeginScope<TState>(TState state)
            {
                return null;
            }

            public bool IsEnabled(LogLevel logLevel)
            {
                return logLevel != LogLevel.None && logLevel >= provider.least;
            }

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception exception, Func<TState, Exception, string> formatter)
            {
                if (!IsEnabled(logLevel))
                    return;

                var line = $"{DateTime.Now:HH:mm:ss.fff} {logLevel} {name}: {formatter(state, exception)}";
                Console.Error.WriteLine(exception == null ? line : line + Environment.NewLine + exception);
            }
        }
    }
}
