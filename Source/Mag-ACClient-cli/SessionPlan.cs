using System;
using System.Collections.Generic;

using ACE.Networking.Client;

using Mag_ACClient.Core;
using Mag_ACClient.Core.Movement;
using Mag_ACClient.Core.Networking;

namespace Mag_ACClient.Cli
{
    /// <summary>
    /// What a run is to do, worked out from the command line and the accounts file: the server, and the sessions.
    /// </summary>
    internal sealed class SessionPlan
    {
        // ACE's default, and ClientConnectionOptions'.
        private const int DefaultPort = 9000;

        private SessionPlan()
        {
        }

        public string Host { get; private set; }

        public int Port { get; private set; }

        public List<SessionSettings> Sessions { get; private set; }

        public TimeSpan LaunchDelay { get; private set; }

        /// <summary>
        /// The dat files that moving the characters and casting take, or null to have them stand where the server puts them.
        /// </summary>
        public ClientPhysics Physics { get; set; }

        /// <param name="accountLines">The lines of the accounts file, or null if the command line names none.</param>
        /// <param name="error">Why there is nothing to run, when the command line can't be carried out.</param>
        public static bool TryCreate(ClientArguments arguments, IEnumerable<string> accountLines, out SessionPlan plan, out string error)
        {
            plan = null;
            error = null;

            if (string.IsNullOrEmpty(arguments.Host))
            {
                error = "Name the server with --host.";
                return false;
            }

            List<SessionSettings> sessions;

            if (accountLines != null)
            {
                if (arguments.Account != null)
                {
                    error = "Give --account or --accounts, not both.";
                    return false;
                }

                if (!AccountsFile.TryParse(accountLines, arguments, out sessions, out error))
                    return false;

                if (arguments.Clients is int clients)
                {
                    if (clients > sessions.Count)
                    {
                        error = $"--clients {clients}: the accounts file has only {sessions.Count} accounts.";
                        return false;
                    }

                    sessions.RemoveRange(clients, sessions.Count - clients);
                }
            }
            else
            {
                if (string.IsNullOrEmpty(arguments.Account) || string.IsNullOrEmpty(arguments.Password))
                {
                    error = "Give an account with --account and its password with --password, or a file of accounts with --accounts.";
                    return false;
                }

                sessions = new List<SessionSettings>
                {
                    new SessionSettings
                    {
                        Account = arguments.Account,
                        Password = arguments.Password,
                        Character = arguments.Character,
                        CharacterIndex = arguments.CharacterIndex,
                        Script = arguments.Script,
                    },
                };
            }

            // Without a character it is the script that says who enters the world.
            foreach (var session in sessions)
            {
                if (session.BeginsAtCharacterList && session.Script == null)
                {
                    error = $"The account '{session.Account}' has no character to enter the world as. Give one with --character or --character-index, or a script to run at the character list with --script.";
                    return false;
                }
            }

            plan = new SessionPlan
            {
                Host = arguments.Host,
                Port = arguments.Port ?? DefaultPort,
                Sessions = sessions,
                LaunchDelay = arguments.LaunchDelay,
            };

            return true;
        }

        /// <summary>
        /// The options of one session's client.
        /// A session with no script keeps track of nothing but its own character; one with a script may ask about anything around it.
        /// </summary>
        public GameClientOptions CreateOptions(SessionSettings session)
        {
            return new GameClientOptions
            {
                Session = new ClientSessionOptions
                {
                    Connection = new ClientConnectionOptions
                    {
                        Host = Host,
                        Port = Port,
                        Account = session.Account,
                        Password = session.Password,
                    },
                },
                Physics = Physics,
                ObjectTracking = session.Script != null ? ObjectTracking.All : ObjectTracking.OwnCharacter,
            };
        }
    }
}
