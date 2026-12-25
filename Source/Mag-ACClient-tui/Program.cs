using System;
using System.IO;
using System.Threading.Tasks;

using Microsoft.Extensions.Logging;

using ACE.Common.Logging;
using ACE.Networking.Client;

using Mag_ACClient.Core;
using Mag_ACClient.Core.Movement;
using Mag_ACClient.Core.Networking;
using Mag_ACClient.Tui.Layout;
using Mag_ACClient.Tui.Terminal;

namespace Mag_ACClient.Tui
{
    internal static class Program
    {
        // A command line that can't be carried out.
        private const int BadCommandLine = 2;

        // ACE's default, and ClientConnectionOptions'.
        private const int DefaultPort = 9000;

        private const string Usage = @"Mag-ACClient-tui: a terminal client for Asheron's Call, for one account and one character. The plan is in docs/Mag-ACClient-tui.md.

  --host, -h <name[:port]>    The server, with its port after a colon if you like.
  --port, -p <port>           The server's port. 9000 if not given.
  --account, -a <name>        The account.
  --password, -P <password>   Its password. -v, the retail client's, does the same.
  --character, -c <name>      The character to enter the world as, by name. Without one, the client asks.
  --character-index, -i <n>   Or by its place in the retail client's list, from 0.
  --script <file>             A Lua script the character runs once it is in the world. docs/Scripting.md has what one can do.
  --dats <folder>             The game's dat files, which moving the character and casting take. If not given, the program's own folder or Dats inside it. none does without.
  --log-level <level>         What the log tab shows: trace, debug, information, warning, error, critical or none.
  --help                      This text.
  --version                   The client's version.

The windows are laid out by tui.json: the one in the working directory, or else the one beside the client.
In the world, /script <file> runs a script in place of the one that is running, /script -stop stops it, and /script says how it is doing.
At the list of characters they do the same: a script that is started there can log in one character after another.";

        private static async Task<int> Main(string[] args)
        {
            if (args.Length == 0)
            {
                Console.Error.WriteLine(Usage);
                return BadCommandLine;
            }

            if (!ClientArguments.TryParse(args, ClientKind.Terminal, out var arguments, out var error))
            {
                Console.Error.WriteLine(error);
                return BadCommandLine;
            }

            if (arguments.Help)
            {
                Console.WriteLine(Usage);
                return 0;
            }

            if (arguments.Version)
            {
                Console.WriteLine(ProgramVersion.Describe(typeof(Program).Assembly));
                return 0;
            }

            if (!TryMakeOptions(arguments, out var options, out error))
            {
                Console.Error.WriteLine(error);
                return BadCommandLine;
            }

            var settings = TuiSettings.Load(Directory.GetCurrentDirectory(), AppContext.BaseDirectory, out var settingsProblem);

            // Ctrl+C has to arrive as a key: an interrupt would end the process with the terminal still on its other screen.
            if (!Console.IsInputRedirected)
                Console.TreatControlCAsInput = true;

            using (var terminal = new AnsiTerminal())
            {
                var app = new TuiApp(options, settings, terminal, LogManager.GetLogger(options.Account), scriptLogger: LogManager.GetLogger(options.Account + "/script"));

                // What the client and ACE's libraries log goes to the log tab.
                LogManager.Factory.AddProvider(new ScreenLoggerProvider(app.PostLog, arguments.LogLevel ?? LogLevel.Information));

                app.PostLog(LogLevel.Information, "tui", options.DatsFolder == null
                    ? "No dat files: the character stands where the server puts it, and casts nothing. --dats names their folder"
                    : "Dat files: " + options.DatsFolder);

                if (settingsProblem != null)
                    app.PostLog(LogLevel.Warning, "tui", settingsProblem);

                KeyReader.Start(app.PostKey);
                return await app.RunAsync().ConfigureAwait(false);
            }
        }

        /// <summary>
        /// Works out what to run from the command line.
        /// </summary>
        private static bool TryMakeOptions(ClientArguments arguments, out TuiOptions options, out string error)
        {
            options = null;
            error = null;

            if (string.IsNullOrEmpty(arguments.Host))
                error = "Name the server with --host.";
            else if (string.IsNullOrEmpty(arguments.Account) || string.IsNullOrEmpty(arguments.Password))
                error = "Give an account with --account and its password with --password.";
            else if (arguments.Script != null && !File.Exists(arguments.Script))
                error = $"--script: there is no file '{arguments.Script}'.";

            if (error != null)
                return false;

            ClientPhysics physics;
            try
            {
                physics = ClientPhysics.LoadFor(arguments.DatsFolder, AppContext.BaseDirectory);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                error = e.Message;
                return false;
            }

            var host = arguments.Host;
            var port = arguments.Port ?? DefaultPort;
            var account = arguments.Account;
            var password = arguments.Password;

            options = new TuiOptions
            {
                Account = account,
                Host = host,
                Character = arguments.Character,
                CharacterIndex = arguments.CharacterIndex,
                Script = arguments.Script,
                DatsFolder = physics?.Folder,
                CreateClientOptions = () => new GameClientOptions
                {
                    Physics = physics,
                    Session = new ClientSessionOptions
                    {
                        Connection = new ClientConnectionOptions { Host = host, Port = port, Account = account, Password = password },
                    },
                },
            };

            return true;
        }
    }
}
