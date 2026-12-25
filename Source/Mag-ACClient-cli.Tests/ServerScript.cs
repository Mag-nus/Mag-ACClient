using System;

using ACE.Networking.Client;

using Mag_ACClient.Core;
using Mag_ACClient.Core.Networking;
using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Cli.Tests
{
    /// <summary>
    /// What the CLI's tests give a session that is to log in to the network tests' scripted server.
    /// </summary>
    internal static class ServerScript
    {
        /// <summary>
        /// The options of a client that logs in to this server.
        /// </summary>
        public static GameClientOptions Options(ScriptedServer server)
        {
            return new GameClientOptions
            {
                Session = new ClientSessionOptions
                {
                    Connection = new ClientConnectionOptions
                    {
                        Host = "127.0.0.1",
                        Port = server.Port,
                        Account = ScriptedServer.Account,
                        Password = ScriptedServer.Password,
                    },
                    LoginCompleteDelay = TimeSpan.Zero,
                },
                ObjectTracking = ObjectTracking.OwnCharacter,
            };
        }
    }
}
