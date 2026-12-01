using System;

using Microsoft.Extensions.Logging;
using Serilog;
using Serilog.Extensions.Logging;
using Serilog.Sinks.SystemConsole.Themes;

using ACE.Common.Logging;

namespace Mag_ACClient.Cli
{
    /// <summary>
    /// The client's log output: Serilog behind ACE's LogManager, as in ACE.Server.
    /// Each line has the time, the level, the name of the logger that wrote it, and the message.
    /// ACE.Server reads its Serilog settings from a file; here they come from the command line.
    /// </summary>
    internal static class Logging
    {
        // ACE.Server's console template, with the logger's name added.
        public const string OutputTemplate = "{Timestamp:yyyy-MM-dd HH:mm:ss,fff} {Level:u3} [{SourceContext}] {Message:lj}{NewLine}{Exception}";

        /// <summary>
        /// Starts writing everything logged at the level or above it to the console.
        /// Dispose of what it returns, at the end, to write out what is waiting.
        /// </summary>
        public static IDisposable Start(LogLevel level)
        {
            var serilog = new LoggerConfiguration()
                .MinimumLevel.Is(LevelConvert.ToSerilogLevel(level))
                .WriteTo.Console(outputTemplate: OutputTemplate, theme: AnsiConsoleTheme.Sixteen)
                .CreateLogger();

            LogManager.Factory.AddProvider(new SerilogLoggerProvider(serilog));
            return serilog;
        }
    }
}
