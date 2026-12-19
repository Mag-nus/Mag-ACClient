using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

using Microsoft.Extensions.Logging;

using ACE.Common.Logging;
using Mag_ACClient.Core;
using Mag_ACClient.Core.Movement;
using Mag_ACClient.Core.Networking;

namespace Mag_ACClient.Cli
{
    internal static class Program
    {
        // A command line that can't be carried out, as against a session that failed.
        private const int BadCommandLine = 2;

        private const string Usage = @"Mag-ACClient-cli: a headless Asheron's Call client. The plan is in docs/Mag-ACClient-cli.md.

  -host, -h <name[:port]>    The server, with its port after a colon if you like.
  -port, -p <port>           The server's port. 9000 if not given.
  -account, -a <name>        One session's account.
  -password, -P <password>   Its password. -v, the retail client's, does the same.
  -character, -c <name>      The character to enter the world as, by name.
  -character-index, -i <n>   Or by its place in the retail client's list, from 0.
  -script <file>             A Lua script each character runs once it is in the world. docs/Scripting.md has what one can do.
  -dats <folder>             The game's dat files, which moving the character takes. If not given, the program's own folder or Dats inside it. none does without.
  -accounts <file>           Many sessions: a file of account,password,character,script lines.
  -clients <n>               How many of the file's accounts to use.
  -launch-delay <seconds>    The time between starting one session and the next. 2 if not given.
  -login-only                Each session logs in, sees its characters and logs off, without entering the world.
  -outport, -q <port>        The local UDP port, or the first of them.
  -prefs <file>              acclient's UserPreferences.ini, which is read and never written.
  -log-level <level>         trace, debug, information, warning, error, critical or none. It comes before serilog.json's.

The log is set up in serilog.json: the one in the working directory, or else the one beside the client.

While it runs: /scripts, /script <file> | -stop, /logout, /quit [seconds].
/script and /logout are for every session, or for one named with -account <name> or -character <name>.
/quit logs the sessions out one at a time, half the launch delay apart or the seconds given apart. Typed again, it changes that time.";

        private static async Task<int> Main(string[] args)
        {
            if (args.Length == 0)
            {
                Console.Error.WriteLine(Usage);
                return BadCommandLine;
            }

            if (!ClientArguments.TryParse(args, manySessions: true, out var arguments, out var error))
            {
                Console.Error.WriteLine(error);
                return BadCommandLine;
            }

            using (Logging.Start(arguments.LogLevel, Directory.GetCurrentDirectory(), AppContext.BaseDirectory, out var loggingProblem))
            {
                var log = LogManager.GetLogger("cli");

                if (loggingProblem != null)
                    log.LogWarning("{Problem}", loggingProblem);

                if (!TryPlan(arguments, out var plan, out error))
                {
                    log.LogError("{Error}", error);
                    return BadCommandLine;
                }

                foreach (var warning in plan.Warnings)
                    log.LogWarning("{Warning}", warning);

                foreach (var session in plan.Sessions)
                {
                    if (session.Script != null && !File.Exists(session.Script))
                    {
                        log.LogError("There is no script '{Path}', which {Account} is to run.", session.Script, session.Account);
                        return BadCommandLine;
                    }
                }

                if (!arguments.LoginOnly && !TryLoadPhysics(arguments, plan, log))
                    return BadCommandLine;

                var manager = new SessionManager(plan.Sessions, plan.CreateOptions, plan.LaunchDelay, LogManager.GetLogger);

                // The first Ctrl+C logs every session out, and a second ends the process at once.
                var interrupted = false;
                Console.CancelKeyPress += (sender, e) =>
                {
                    if (interrupted)
                        return;

                    interrupted = true;
                    e.Cancel = true;
                    manager.Quit();
                };

                _ = ReadCommandsAsync(manager, Console.In);

                return await manager.RunAsync().ConfigureAwait(false);
            }
        }

        /// <summary>
        /// Reads the files the command line names, and works out what to run.
        /// </summary>
        private static bool TryPlan(ClientArguments arguments, out SessionPlan plan, out string error)
        {
            plan = null;

            try
            {
                // retail: the preferences file is the one -prefs names, and otherwise the one beside the client.
                var preferences = UserPreferences.Empty;
                var preferencesPath = arguments.PreferencesPath ?? Path.Combine(AppContext.BaseDirectory, UserPreferences.FileName);
                if (arguments.PreferencesPath != null || File.Exists(preferencesPath))
                    preferences = UserPreferences.Load(preferencesPath);

                IEnumerable<string> accountLines = null;
                if (arguments.AccountsFile != null)
                    accountLines = File.ReadAllLines(arguments.AccountsFile);

                var addresses = preferences.BindInterface != null ? LocalInterface.GetAddresses() : null;
                return SessionPlan.TryCreate(arguments, preferences, accountLines, addresses, out plan, out error);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                error = e.Message;
                return false;
            }
        }

        /// <summary>
        /// Reads the dat files, which all the sessions share.
        /// Without them the characters stand where the server puts them.
        /// </summary>
        private static bool TryLoadPhysics(ClientArguments arguments, SessionPlan plan, ILogger log)
        {
            try
            {
                plan.Physics = ClientPhysics.LoadFor(arguments.DatsFolder, AppContext.BaseDirectory);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                log.LogError("{Error}", e.Message);
                return false;
            }

            if (plan.Physics == null)
                log.LogInformation("No dat files: characters stand where the server puts them. -dats names their folder");
            else
                log.LogInformation("Dat files: {Folder}", plan.Physics.Folder);

            return true;
        }

        /// <summary>
        /// Hands each line typed to the manager, until standard input ends.
        /// </summary>
        private static async Task ReadCommandsAsync(SessionManager manager, TextReader input)
        {
            while (true)
            {
                // Reading the console blocks, so a pool thread does the waiting.
                var line = await Task.Run(input.ReadLine).ConfigureAwait(false);
                if (line == null)
                    return;

                if (line.Trim().Length > 0)
                    manager.Execute(line);
            }
        }
    }
}
