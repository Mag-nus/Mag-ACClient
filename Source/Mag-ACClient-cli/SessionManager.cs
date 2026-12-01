using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Logging;

using Mag_ACClient.Core;

namespace Mag_ACClient.Cli
{
    /// <summary>
    /// The application: it starts the sessions one after another, carries out the commands typed at the command input, and ends when the last
    /// session has.
    /// </summary>
    internal sealed class SessionManager
    {
        private readonly List<SessionRunner> runners = new List<SessionRunner>();
        private readonly TimeSpan launchDelay;
        private readonly LoginGate gate;
        private readonly ILogger log;
        private readonly TimeProvider timeProvider;
        private readonly CancellationTokenSource quit = new CancellationTokenSource();

        /// <param name="createOptions">Makes the options of a session's client, each time it logs in.</param>
        /// <param name="launchDelay">The time between one login and the next, whether it is a session's first or one after a drop.</param>
        /// <param name="createLogger">Gives a logger its name: "cli" for the application's own, and its account for each session's.</param>
        public SessionManager(IReadOnlyList<SessionSettings> sessions, Func<SessionSettings, GameClientOptions> createOptions, TimeSpan launchDelay,
            Func<string, ILogger> createLogger, TimeProvider timeProvider = null)
        {
            this.launchDelay = launchDelay;
            this.timeProvider = timeProvider ?? TimeProvider.System;
            gate = new LoginGate(launchDelay, this.timeProvider);
            log = createLogger("cli");

            foreach (var session in sessions)
                runners.Add(new SessionRunner(session, createOptions, gate, createLogger(session.Account), this.timeProvider));
        }

        public IReadOnlyList<SessionRunner> Sessions => runners;

        /// <summary>
        /// Runs every session to its end, and returns the process's exit code: 0 if each ended because it was asked to.
        /// </summary>
        public async Task<int> RunAsync()
        {
            var running = new List<Task<SessionStatus>>();

            if (runners.Count > 1)
                log.LogInformation("Starting {Count} sessions, {Seconds:0.#} s apart", runners.Count, launchDelay.TotalSeconds);

            for (var i = 0; i < runners.Count; i++)
            {
                // A session's first login takes its turn with the logins of sessions that were dropped.
                try
                {
                    await Task.Delay(gate.TakeTurn(afterAFailure: false), timeProvider, quit.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                if (quit.IsCancellationRequested)
                    break;

                log.LogInformation("Starting session {Number} of {Count}: {Account}", i + 1, runners.Count, runners[i].Settings.Account);
                running.Add(runners[i].RunAsync());
            }

            var ended = await Task.WhenAll(running).ConfigureAwait(false);

            var failed = 0;
            foreach (var status in ended)
                failed += status == SessionStatus.Failed ? 1 : 0;

            if (failed > 0)
                log.LogError("{Failed} of {Count} sessions failed", failed, runners.Count);
            else
                log.LogInformation("Every session has ended");

            return failed > 0 ? 1 : 0;
        }

        /// <summary>
        /// Logs every session out, and starts no more.
        /// </summary>
        public void Quit()
        {
            quit.Cancel();

            foreach (var runner in runners)
                runner.LogOut();
        }

        /// <summary>
        /// Carries out a line typed at the command input.
        /// </summary>
        public void Execute(string line)
        {
            log.LogInformation("> {Line}", line);

            if (!ConsoleCommand.TryParse(line, out var command, out var error))
            {
                log.LogWarning("{Error}", error);
                return;
            }

            switch (command.Kind)
            {
                case ConsoleCommandKind.Scripts:
                    foreach (var runner in runners)
                        log.LogInformation("{Account}: {Character}, no script, {Status}", runner.Settings.Account, runner.CharacterName ?? "no character yet", Describe(runner.Status));

                    break;

                case ConsoleCommandKind.Script:
                    log.LogWarning("Scripts aren't run yet.");
                    break;

                case ConsoleCommandKind.Quit:
                    Quit();
                    break;

                case ConsoleCommandKind.Logout:
                    LogOut(command);
                    break;
            }
        }

        private void LogOut(ConsoleCommand command)
        {
            // With every session logged out the process ends, so there is no point in starting the ones that are left.
            if (command.Account == null && command.Character == null)
            {
                Quit();
                return;
            }

            foreach (var runner in runners)
            {
                var named = command.Account != null
                    ? string.Equals(runner.Settings.Account, command.Account, StringComparison.OrdinalIgnoreCase)
                    : string.Equals(runner.CharacterName, command.Character, StringComparison.OrdinalIgnoreCase);

                if (named)
                {
                    log.LogInformation("Logging out {Account}", runner.Settings.Account);
                    runner.LogOut();
                    return;
                }
            }

            if (command.Account != null)
                log.LogWarning("No session has the account '{Account}'.", command.Account);
            else
                log.LogWarning("No session is playing a character named '{Character}'.", command.Character);
        }

        private static string Describe(SessionStatus status)
        {
            switch (status)
            {
                case SessionStatus.NotStarted:
                    return "not started";

                case SessionStatus.LoggingIn:
                    return "logging in";

                case SessionStatus.InWorld:
                    return "in the world";

                case SessionStatus.WaitingToLogIn:
                    return "waiting to log in again";

                case SessionStatus.LoggedOut:
                    return "logged out";

                default:
                    return "failed";
            }
        }
    }
}
