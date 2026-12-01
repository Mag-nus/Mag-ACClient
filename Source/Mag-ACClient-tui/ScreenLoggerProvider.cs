using System;

using Microsoft.Extensions.Logging;

namespace Mag_ACClient.Tui
{
    /// <summary>
    /// Sends what is logged to the screen: each entry becomes a line of the chat window's log, under its logger's name.
    /// A full-screen client has no console to log to.
    /// </summary>
    internal sealed class ScreenLoggerProvider : ILoggerProvider
    {
        private readonly Action<LogLevel, string, string> write;
        private readonly LogLevel least;

        /// <param name="write">Takes an entry's level, its logger's name and its message. It is called from any thread.</param>
        /// <param name="least">The least severe level written.</param>
        public ScreenLoggerProvider(Action<LogLevel, string, string> write, LogLevel least)
        {
            this.write = write;
            this.least = least;
        }

        public ILogger CreateLogger(string categoryName)
        {
            return new ScreenLogger(this, categoryName);
        }

        public void Dispose()
        {
        }

        private sealed class ScreenLogger : ILogger
        {
            private readonly ScreenLoggerProvider provider;
            private readonly string name;

            public ScreenLogger(ScreenLoggerProvider provider, string name)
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

                var message = formatter(state, exception);
                provider.write(logLevel, name, exception == null ? message : $"{message}: {exception.Message}");
            }
        }
    }
}
