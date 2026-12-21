using System;
using System.IO;
using System.Net;

using Microsoft.Extensions.Logging;

using ACE.Common.Logging;
using ACE.Networking.Client;
using Mag_ACClient.Core;
using Mag_ACClient.Core.Movement;
using Mag_ACClient.Core.Networking;

namespace Mag_ACClient
{
    internal static class Program
    {
        // A command line that can't be carried out.
        private const int BadCommandLine = 2;

        // ACE's default, and ClientConnectionOptions'.
        private const int DefaultPort = 9000;

        private const string Usage = @"Mag-ACClient: a graphical client for Asheron's Call, for one account and one character.
So far it logs in, lists the account's characters, makes and deletes them, and enters the world, which it shows as plain shapes with a console.

  --host, -h <name[:port]>    The server, with its port after a colon if you like.
  --port, -p <port>           The server's port. 9000 if not given.
  --account, -a <name>        The account.
  --password, -P <password>   Its password. -v, the retail client's, does the same.
  --dats <folder>             The game's dat files, which making a character and drawing the ground take. If not given, the program's own folder or Dats inside it.
  --outport, -q <port>        The local UDP port.
  --prefs <file>              acclient's UserPreferences.ini, which is read and never written.
  --log-level <level>         What is logged to the console: trace, debug, information, warning, error, critical or none. Warning if not given.
  --help                      This text.
  --version                   The client's version.";

        private static int Main(string[] args)
        {
            if (args.Length == 0)
            {
                Console.Error.WriteLine(Usage);
                return BadCommandLine;
            }

            if (!ClientArguments.TryParse(args, ClientKind.Graphical, out var arguments, out var error))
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

            if (options.Physics == null)
                Console.Error.WriteLine($"No dat files in '{AppContext.BaseDirectory}' or its Dats folder, and no --dats: characters can be listed and deleted, and not made.");

            LogManager.Factory.AddProvider(new ConsoleLoggerProvider(arguments.LogLevel ?? LogLevel.Warning));
            ClientWindow.Run(options);

            return 0;
        }

        /// <summary>
        /// Works out what to run from the command line and acclient's preferences file.
        /// </summary>
        private static bool TryMakeOptions(ClientArguments arguments, out ClientAppOptions options, out string error)
        {
            options = null;
            error = null;

            if (string.IsNullOrEmpty(arguments.Host))
                error = "Name the server with --host.";
            else if (string.IsNullOrEmpty(arguments.Account) || string.IsNullOrEmpty(arguments.Password))
                error = "Give an account with --account and its password with --password.";

            if (error != null)
                return false;

            UserPreferences preferences;
            ClientPhysics physics;

            try
            {
                physics = ClientPhysics.LoadFor(arguments.DatsFolder, AppContext.BaseDirectory);

                // retail: the preferences file is the one --prefs names, and otherwise the one beside the client.
                var path = arguments.PreferencesPath ?? Path.Combine(AppContext.BaseDirectory, UserPreferences.FileName);
                preferences = arguments.PreferencesPath != null || File.Exists(path) ? UserPreferences.Load(path) : UserPreferences.Empty;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                error = e.Message;
                return false;
            }

            // retail: the command line's port comes before the preference's, and 0 leaves the choice to the system.
            var localPort = arguments.LocalPort ?? preferences.UserSpecifiedPort;
            IPAddress localAddress = preferences.BindInterface == null ? null : LocalInterface.Find(preferences.BindInterface, LocalInterface.GetAddresses());

            var host = arguments.Host;
            var port = arguments.Port ?? DefaultPort;
            var account = arguments.Account;
            var password = arguments.Password;

            options = new ClientAppOptions
            {
                Host = host,
                Port = port,
                Account = account,
                Physics = physics,
                Logger = LogManager.GetLogger(account),
                CreateClientOptions = () => new GameClientOptions
                {
                    Physics = physics,
                    Session = new ClientSessionOptions
                    {
                        Connection = new ClientConnectionOptions { Host = host, Port = port, Account = account, Password = password, LocalPort = localPort, LocalAddress = localAddress },
                    },
                },
            };

            return true;
        }
    }
}
