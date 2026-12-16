using System;
using System.Collections.Generic;

using Microsoft.Extensions.Logging;

namespace Mag_ACClient.Core.Tests.Helpers
{
    /// <summary>
    /// Keeps every log message, with its level in front.
    /// </summary>
    internal sealed class ListLogger : ILogger
    {
        public readonly List<string> Entries = new List<string>();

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
            Entries.Add($"{logLevel}: {formatter(state, exception)}");
        }
    }
}
