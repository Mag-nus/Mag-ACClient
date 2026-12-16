using System;
using System.Collections.Generic;
using System.Net;

using ACE.Networking.Client;
using Mag_ACClient.Core;
using Mag_ACClient.Core.Movement;
using Mag_ACClient.Core.Networking;

namespace Mag_ACClient.Cli
{
    /// <summary>
    /// What a run is to do, worked out from the command line, acclient's preferences and the accounts file: the server, and the sessions.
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

        /// <summary>
        /// The local address every session's socket uses, or null for any.
        /// </summary>
        public IPAddress LocalAddress { get; private set; }

        public List<SessionSettings> Sessions { get; private set; }

        public TimeSpan LaunchDelay { get; private set; }

        /// <summary>
        /// The dat files that moving the characters takes, or null to have them stand where the server puts them.
        /// </summary>
        public ClientPhysics Physics { get; set; }

        /// <summary>
        /// Things the user should know that don't stop the run.
        /// </summary>
        public List<string> Warnings { get; } = new List<string>();

        /// <param name="accountLines">The lines of the accounts file, or null if the command line names none.</param>
        /// <param name="localAddresses">This machine's addresses, for the preference that picks one.</param>
        /// <param name="error">Why there is nothing to run, when the command line can't be carried out.</param>
        public static bool TryCreate(ClientArguments arguments, UserPreferences preferences, IEnumerable<string> accountLines, IEnumerable<IPAddress> localAddresses,
            out SessionPlan plan, out string error)
        {
            plan = null;
            error = null;

            if (string.IsNullOrEmpty(arguments.Host))
            {
                error = "Name the server with -host.";
                return false;
            }

            List<SessionSettings> sessions;

            if (accountLines != null)
            {
                if (arguments.Account != null)
                {
                    error = "Give -account or -accounts, not both.";
                    return false;
                }

                if (!AccountsFile.TryParse(accountLines, arguments, out sessions, out error))
                    return false;

                if (arguments.Clients is int clients)
                {
                    if (clients > sessions.Count)
                    {
                        error = $"-clients {clients}: the accounts file has only {sessions.Count} accounts.";
                        return false;
                    }

                    sessions.RemoveRange(clients, sessions.Count - clients);
                }
            }
            else
            {
                if (string.IsNullOrEmpty(arguments.Account) || string.IsNullOrEmpty(arguments.Password))
                {
                    error = "Give an account with -account and its password with -password, or a file of accounts with -accounts.";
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

            // A session that only logs in needs no character, and has nowhere to run a script.
            if (arguments.LoginOnly)
            {
                foreach (var session in sessions)
                {
                    if (session.Script != null)
                    {
                        error = $"-login-only: the account '{session.Account}' has a script, and a script runs only in the world.";
                        return false;
                    }

                    session.LoginOnly = true;
                }
            }

            // A script starts once its character is in the world, so each session has to be told its character.
            foreach (var session in sessions)
            {
                if (!session.LoginOnly && session.Character == null && session.CharacterIndex == null)
                {
                    error = $"The account '{session.Account}' has no character to enter the world as. Give one with -character or -character-index.";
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

            // retail: the command line's port comes before the preference's, and 0 leaves the choice to the system.
            var firstLocalPort = arguments.LocalPort ?? preferences.UserSpecifiedPort;
            if (firstLocalPort != 0)
            {
                if (firstLocalPort + sessions.Count - 1 > IPEndPoint.MaxPort)
                {
                    plan = null;
                    error = $"{sessions.Count} local ports from {firstLocalPort} up don't fit under {IPEndPoint.MaxPort}.";
                    return false;
                }

                for (var i = 0; i < sessions.Count; i++)
                    sessions[i].LocalPort = firstLocalPort + i;
            }

            if (preferences.ComputeUniquePort)
                plan.Warnings.Add("Net.ComputeUniquePort is set in the preferences file, and isn't supported: a local port is the one given, or the system's choice.");

            if (preferences.BindInterface != null)
            {
                plan.LocalAddress = LocalInterface.Find(preferences.BindInterface, localAddresses);
                if (plan.LocalAddress == null)
                    plan.Warnings.Add($"Net.BindInterface is '{preferences.BindInterface}' in the preferences file, which is none of this machine's networks. Any address is used.");
            }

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
                        LocalPort = session.LocalPort,
                        LocalAddress = LocalAddress,
                    },
                },
                Physics = Physics,
                ObjectTracking = session.Script != null ? ObjectTracking.All : ObjectTracking.OwnCharacter,
            };
        }
    }
}
