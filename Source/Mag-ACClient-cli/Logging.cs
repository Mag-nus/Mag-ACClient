using System;
using System.IO;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Serilog;
using Serilog.Debugging;
using Serilog.Extensions.Logging;
using Serilog.Sinks.SystemConsole.Themes;

using ACE.Common.Logging;

namespace Mag_ACClient.Cli
{
    /// <summary>
    /// The client's log output: Serilog behind ACE's LogManager, set up from serilog.json, as in ACE.Server.
    /// The file says where the output goes, how a line looks and how much each logger writes.
    /// </summary>
    internal static class Logging
    {
        public const string ConfigFileName = "serilog.json";

        // What the console gets when no file can be used: the line the file that ships with the client asks for.
        private const string FallbackTemplate = "{Timestamp:yyyy-MM-dd HH:mm:ss,fff} {Level:u3} [{SourceContext}] {Message:lj}{NewLine}{Exception}";

        // Ends the logging: what is waiting is written out, and the settings file is no longer watched.
        private sealed class Stopper : IDisposable
        {
            public IDisposable Logger;
            public IDisposable Settings;

            public void Dispose()
            {
                Logger.Dispose();
                Settings?.Dispose();
            }
        }

        /// <summary>
        /// Starts the logging.
        /// The settings are the serilog.json in the working directory, or else the one beside the client.
        /// With none, or with one that can't be used, information and above goes to the console.
        /// Dispose of what it returns at the end.
        /// </summary>
        /// <param name="level">The command line's level, which comes before the file's, or null if it gave none.</param>
        /// <param name="problem">Why no settings file is in use, if none is.</param>
        public static IDisposable Start(LogLevel? level, string workingDirectory, string clientDirectory, out string problem)
        {
            problem = null;

            // What Serilog has to say about its own settings, such as a sink it can't find.
            SelfLog.Enable(Console.Error);

            var stopper = new Stopper();
            var file = Find(workingDirectory, clientDirectory);

            if (file == null)
            {
                problem = $"There is no {ConfigFileName} in the working directory or beside the client, so the log goes to the console only.";
            }
            else
            {
                try
                {
                    // As in ACE.Server, the file is watched, so a level changed in it takes effect while the client runs.
                    var settings = new ConfigurationBuilder().AddJsonFile(file, optional: false, reloadOnChange: true).Build();
                    stopper.Settings = settings as IDisposable;
                    stopper.Logger = Apply(new LoggerConfiguration().ReadFrom.Configuration(settings), level).CreateLogger();
                }
                catch (Exception e)
                {
                    problem = $"{file} couldn't be used, so the log goes to the console only: {e.Message}";
                }
            }

            if (stopper.Logger == null)
            {
                var console = new LoggerConfiguration().MinimumLevel.Information().WriteTo.Console(outputTemplate: FallbackTemplate, theme: AnsiConsoleTheme.Sixteen);
                stopper.Logger = Apply(console, level).CreateLogger();
            }

            LogManager.Factory.AddProvider(new SerilogLoggerProvider((Serilog.ILogger)stopper.Logger));
            return stopper;
        }

        private static LoggerConfiguration Apply(LoggerConfiguration configuration, LogLevel? level)
        {
            return level == null ? configuration : configuration.MinimumLevel.Is(LevelConvert.ToSerilogLevel(level.Value));
        }

        private static string Find(string workingDirectory, string clientDirectory)
        {
            foreach (var directory in new[] { workingDirectory, clientDirectory })
            {
                var path = Path.Combine(directory, ConfigFileName);
                if (File.Exists(path))
                    return path;
            }

            return null;
        }
    }
}
