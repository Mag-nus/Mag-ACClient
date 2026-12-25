using System;
using System.Collections.Generic;
using System.Globalization;

using Microsoft.Extensions.Logging;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// A client's command line: acclient.exe's arguments where they apply, and the clients' own.
    /// A long name starts with -- and is matched without regard to case.
    /// A one-character short form starts with - and is matched exactly.
    /// A long name that acclient has too is also read with one dash, as a launcher written for acclient passes it.
    /// acclient's other prefix, /, isn't one here.
    /// An argument's value is the next argument.
    /// retail: ArgumentParser::ParseArgs, CommandLineArgList::FindByShortCmd, CommandLineArgList::FindByLongCmd
    /// </summary>
    public sealed class ClientArguments
    {
        private enum Value
        {
            Required,

            // acclient's rodat: a value may follow, and needn't.
            Optional,

            // A switch: nothing follows.
            None,
        }

        private sealed class Definition
        {
            public string Name;
            public char Short;

            // A second short form, where acclient has one of its own for the same thing.
            public char OtherShort;
            public Value Value;

            // Whether the long name is acclient's too, and so is read with one dash as well as with two.
            public bool Retail;

            // The clients that have it, or null if they all do.
            public ClientKind[] For;

            public bool IsFor(ClientKind client)
            {
                return For == null || Array.IndexOf(For, client) >= 0;
            }
        }

        private static readonly ClientKind[] headless = { ClientKind.Headless };
        private static readonly ClientKind[] headlessAndTerminal = { ClientKind.Headless, ClientKind.Terminal };
        private static readonly ClientKind[] graphical = { ClientKind.Graphical };

        private static readonly Definition[] definitions =
        {
            // acclient's own
            new Definition { Name = "account", Short = 'a', Retail = true },
            new Definition { Name = "host", Short = 'h', Retail = true },
            new Definition { Name = "port", Short = 'p', Retail = true },
            new Definition { Name = "outport", Short = 'q', Retail = true, For = graphical },
            new Definition { Name = "prefs", Retail = true, For = graphical },
            new Definition { Name = "rodat", Value = Value.Optional, Retail = true },

            // the clients'
            // retail: gmClient::BuildCommandLineArgs gives its vgpassword the short form v, which launchers pass.
            new Definition { Name = "password", Short = 'P', OtherShort = 'v' },
            new Definition { Name = "character", Short = 'c', For = headlessAndTerminal },
            new Definition { Name = "character-index", Short = 'i', For = headlessAndTerminal },
            new Definition { Name = "script", For = headlessAndTerminal },
            new Definition { Name = "dats" },
            new Definition { Name = "log-level" },
            new Definition { Name = "accounts", For = headless },
            new Definition { Name = "clients", For = headless },
            new Definition { Name = "launch-delay", For = headless },
            new Definition { Name = "help", Value = Value.None },
            new Definition { Name = "version", Value = Value.None },
        };

        // Arguments of acclient's that these clients gave other names.
        private static readonly Dictionary<string, string> renamed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "user", "character" },
            { "vgpassword", "password" },
        };

        // The enum is named in full here, where the property of the same name would be taken for it.
        private static readonly Dictionary<string, LogLevel> logLevels = new Dictionary<string, LogLevel>(StringComparer.OrdinalIgnoreCase)
        {
            { "trace", Microsoft.Extensions.Logging.LogLevel.Trace },
            { "debug", Microsoft.Extensions.Logging.LogLevel.Debug },
            { "information", Microsoft.Extensions.Logging.LogLevel.Information },
            { "warning", Microsoft.Extensions.Logging.LogLevel.Warning },
            { "error", Microsoft.Extensions.Logging.LogLevel.Error },
            { "critical", Microsoft.Extensions.Logging.LogLevel.Critical },
            { "none", Microsoft.Extensions.Logging.LogLevel.None },
        };

        private ClientArguments()
        {
        }

        /// <summary>
        /// Whether the command line asks what the arguments are.
        /// Then the rest of it isn't checked, and may be incomplete.
        /// </summary>
        public bool Help { get; private set; }

        /// <summary>
        /// Whether the command line asks for the client's version.
        /// Then the rest of it isn't checked, and may be incomplete.
        /// </summary>
        public bool Version { get; private set; }

        public string Account { get; private set; }

        public string Password { get; private set; }

        /// <summary>
        /// The server's name or address, without any port that was written after it.
        /// </summary>
        public string Host { get; private set; }

        /// <summary>
        /// The server's port, from the host if it was written there and else from the port argument, or null if none was given.
        /// </summary>
        public int? Port { get; private set; }

        /// <summary>
        /// The local UDP port, or null if none was given.
        /// Only the graphical client has the argument.
        /// </summary>
        public int? LocalPort { get; private set; }

        /// <summary>
        /// Where acclient's preferences file is, or null for the usual place.
        /// Only the graphical client has the argument.
        /// </summary>
        public string PreferencesPath { get; private set; }

        /// <summary>
        /// The character to enter the world as, by name.
        /// The graphical client has no argument for one: its character is picked on its own screen.
        /// </summary>
        public string Character { get; private set; }

        /// <summary>
        /// The character to enter the world as, by its place in the server's list, from 0.
        /// </summary>
        public int? CharacterIndex { get; private set; }

        public string Script { get; private set; }

        /// <summary>
        /// The folder of the dat files that moving the character and casting take, "none" to do without them, or null for the usual place.
        /// </summary>
        public string DatsFolder { get; private set; }

        /// <summary>
        /// The least severe level to log, or null if none was given.
        /// </summary>
        public LogLevel? LogLevel { get; private set; }

        /// <summary>
        /// A file of accounts, one session to a line.
        /// </summary>
        public string AccountsFile { get; private set; }

        /// <summary>
        /// How many of the file's accounts to use, or null for all of them.
        /// </summary>
        public int? Clients { get; private set; }

        /// <summary>
        /// How long after starting one session the next is started.
        /// </summary>
        public TimeSpan LaunchDelay { get; private set; } = TimeSpan.FromSeconds(2);

        /// <summary>
        /// Reads a command line.
        /// </summary>
        /// <param name="client">Which client reads it: each has the arguments it can carry out.</param>
        /// <param name="error">What is wrong with the command line, when it can't be read.</param>
        public static bool TryParse(IReadOnlyList<string> args, ClientKind client, out ClientArguments arguments, out string error)
        {
            arguments = null;
            var parsed = new ClientArguments();

            for (var i = 0; i < args.Count; i++)
            {
                var written = args[i];
                if (!TryFind(written, client, out var definition, out error))
                    return false;

                string value = null;
                var next = i + 1 < args.Count ? args[i + 1] : null;

                // A value that must follow is taken as it comes, so that a password can start with a dash.
                if (definition.Value == Value.Required)
                {
                    if (next == null)
                    {
                        error = $"{written} needs a value.";
                        return false;
                    }

                    value = next;
                    i++;
                }
                else if (definition.Value == Value.Optional && next != null && !IsArgument(next))
                {
                    value = next;
                    i++;
                }

                if (!parsed.Set(definition.Name, written, value, out error))
                    return false;
            }

            // Someone asking what the arguments are hasn't got them right yet.
            if (!parsed.Help && !parsed.Version && !parsed.Check(out error))
                return false;

            error = null;
            arguments = parsed;
            return true;
        }

        private static bool IsArgument(string text)
        {
            return text.Length > 1 && text[0] == '-';
        }

        /// <summary>
        /// Two dashes go before a long name, and one before a short form or a long name of acclient's.
        /// </summary>
        private static bool TryFind(string written, ClientKind client, out Definition found, out string error)
        {
            found = null;
            error = null;

            if (!IsArgument(written))
            {
                error = $"'{written}' isn't an argument. An argument starts with --, or with - for a short form.";
                return false;
            }

            var doubled = written.Length > 2 && written[1] == '-';
            var name = written.Substring(doubled ? 2 : 1);

            foreach (var definition in definitions)
            {
                if (!definition.IsFor(client))
                    continue;

                if (name.Length == 1)
                {
                    if (!doubled && (definition.Short == name[0] || definition.OtherShort == name[0]))
                    {
                        found = definition;
                        return true;
                    }
                }
                else if (string.Equals(definition.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    if (doubled || definition.Retail)
                    {
                        found = definition;
                        return true;
                    }

                    error = $"{written} isn't an argument of this client. Write --{definition.Name}.";
                    return false;
                }
            }

            error = $"{written} isn't an argument of this client.";
            if (renamed.TryGetValue(name, out var now) && Array.Exists(definitions, definition => definition.Name == now && definition.IsFor(client)))
                error += $" Its name here is --{now}.";

            return false;
        }

        private bool Set(string name, string written, string value, out string error)
        {
            error = null;

            switch (name)
            {
                case "help":
                    Help = true;
                    break;

                case "version":
                    Version = true;
                    break;

                case "account":
                    Account = value;
                    break;

                case "password":
                    Password = value;
                    break;

                case "host":
                    Host = value;
                    break;

                case "port":
                    if (!TryParseNumber(value, out var port) || port < 1 || port > 65535)
                        error = $"{written}: '{value}' isn't a port from 1 to 65535.";

                    Port = port;
                    break;

                case "outport":
                    if (!TryParseNumber(value, out var localPort) || localPort > 65535)
                        error = $"{written}: '{value}' isn't a port from 0 to 65535.";

                    LocalPort = localPort;
                    break;

                case "prefs":
                    PreferencesPath = value;
                    break;

                // Accepted, and it changes nothing: these clients never write the dat files.
                case "rodat":
                    break;

                case "character":
                    Character = value;
                    break;

                case "character-index":
                    if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var index))
                        error = $"{written}: '{value}' isn't a place in the character list, counted from 0.";

                    CharacterIndex = index;
                    break;

                case "script":
                    Script = value;
                    break;

                case "dats":
                    DatsFolder = value;
                    break;

                case "log-level":
                    if (!logLevels.TryGetValue(value, out var level))
                        error = $"{written}: '{value}' isn't a level. The levels are trace, debug, information, warning, error, critical and none.";
                    else
                        LogLevel = level;

                    break;

                case "accounts":
                    AccountsFile = value;
                    break;

                case "clients":
                    if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var clients) || clients < 1)
                        error = $"{written}: '{value}' isn't a number of sessions, 1 or more.";

                    Clients = clients;
                    break;

                case "launch-delay":
                    if (!double.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var seconds) || seconds > 86400)
                        error = $"{written}: '{value}' isn't a number of seconds.";
                    else
                        LaunchDelay = TimeSpan.FromSeconds(seconds);

                    break;
            }

            return error == null;
        }

        private bool Check(out string error)
        {
            error = null;

            // GDLE's launchers pass the password with the account.
            if (Account != null)
            {
                var colon = Account.IndexOf(':');
                if (colon >= 0)
                {
                    Password ??= Account.Substring(colon + 1);
                    Account = Account.Substring(0, colon);
                }
            }

            if (Host != null && !TakePortFromHost(out error))
                return false;

            if (Character != null && CharacterIndex != null)
                error = "A character is named both by --character and by --character-index. Give one.";
            else if (Clients != null && AccountsFile == null)
                error = "--clients needs --accounts: every session needs an account of its own.";

            return error == null;
        }

        /// <summary>
        /// Takes a port written after the host, as in "play.example:9000", which is how servers are usually given to acclient.
        /// It comes before the port argument's.
        /// An IPv6 address has colons of its own, so with one a port needs the address in square brackets: "[::1]:9000".
        /// retail: ClientNet::InitAddresses, which takes 7304 for a port that is missing or 0 where this refuses it
        /// </summary>
        private bool TakePortFromHost(out string error)
        {
            error = null;
            string port;

            if (Host.StartsWith('['))
            {
                var close = Host.IndexOf(']');
                if (close < 0)
                    return true;

                port = close + 1 < Host.Length && Host[close + 1] == ':' ? Host.Substring(close + 2) : null;
                Host = Host.Substring(1, close - 1);
            }
            else
            {
                var colon = Host.IndexOf(':');
                if (colon < 0 || colon != Host.LastIndexOf(':'))
                    return true;

                port = Host.Substring(colon + 1);
                Host = Host.Substring(0, colon);
            }

            if (port == null)
                return true;

            if (!TryParseNumber(port, out var number) || number < 1 || number > 65535)
            {
                error = $"--host: '{port}' isn't a port from 1 to 65535.";
                return false;
            }

            Port = number;
            return true;
        }

        /// <summary>
        /// Reads a whole number as C's strtol does with base 0: decimal, hexadecimal after 0x, or octal after a 0.
        /// retail: port and outport are read with it
        /// </summary>
        private static bool TryParseNumber(string text, out int number)
        {
            number = 0;
            if (string.IsNullOrEmpty(text))
                return false;

            try
            {
                if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                    number = Convert.ToInt32(text.Substring(2), 16);
                else if (text.Length > 1 && text[0] == '0')
                    number = Convert.ToInt32(text.Substring(1), 8);
                else
                    return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out number);

                return number >= 0;
            }
            catch (Exception e) when (e is FormatException || e is OverflowException || e is ArgumentException)
            {
                return false;
            }
        }
    }
}
