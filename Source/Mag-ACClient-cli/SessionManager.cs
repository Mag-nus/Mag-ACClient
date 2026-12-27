using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Logging;

using Mag_ACClient.Core;
using Mag_ACClient.Core.Scripting;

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

        // Once quitting: the time between one logout and the next, and what cuts a wait for a turn short when that time is changed.
        private readonly Lock quitGate = new Lock();
        private TimeSpan? logoutDelay;
        private CancellationTokenSource logoutDelayChanged;

        /// <param name="createOptions">Makes the options of a session's client, each time it logs in.</param>
        /// <param name="launchDelay">The time between one login and the next, whether it is a session's first or one after a drop.</param>
        /// <param name="createLogger">
        /// Gives a logger its name: "cli" for the application's own, its account for each session's, and the account and "/script" for its script's.
        /// </param>
        /// <param name="firstRetryWait">The wait before a session tries again after a first failure, or null for the gate's own.</param>
        public SessionManager(IReadOnlyList<SessionSettings> sessions, Func<SessionSettings, GameClientOptions> createOptions, TimeSpan launchDelay,
            Func<string, ILogger> createLogger, TimeProvider timeProvider = null, TimeSpan? firstRetryWait = null)
        {
            this.launchDelay = launchDelay;
            this.timeProvider = timeProvider ?? TimeProvider.System;
            gate = new LoginGate(launchDelay, this.timeProvider, firstRetryWait);
            log = createLogger("cli");
            var team = new ScriptTeam();

            foreach (var session in sessions)
                runners.Add(new SessionRunner(session, createOptions, gate, createLogger(session.Account), this.timeProvider, createLogger(session.Account + "/script"), team));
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
                    await Task.Delay(gate.TakeTurn(), timeProvider, quit.Token).ConfigureAwait(false);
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

            // A script that stopped on an error left its session idle in the world, which nobody asked for.
            var failedScripts = 0;
            foreach (var runner in runners)
                failedScripts += runner.Script?.Status == ScriptStatus.Failed ? 1 : 0;

            if (failed > 0)
                log.LogError("{Failed} of {Count} sessions failed", failed, runners.Count);

            if (failedScripts > 0)
                log.LogError("{Failed} of {Count} sessions ended with a script that had failed", failedScripts, runners.Count);

            if (failed == 0 && failedScripts == 0)
                log.LogInformation("Every session has ended");

            return failed > 0 || failedScripts > 0 ? 1 : 0;
        }

        /// <summary>
        /// Starts no more sessions, and logs out the ones that are connected one at a time, in the order they started.
        /// Asked again, it changes the time between logouts for the sessions that are left.
        /// </summary>
        /// <param name="delay">The time between one session's logout and the next, or null for half the launch delay.</param>
        public void Quit(TimeSpan? delay = null)
        {
            var pace = delay ?? launchDelay / 2;
            CancellationTokenSource changed;

            lock (quitGate)
            {
                changed = logoutDelayChanged;
                logoutDelay = pace;
                logoutDelayChanged = new CancellationTokenSource();
            }

            if (changed != null)
            {
                log.LogInformation("Logging out the rest {Seconds:0.##} s apart", pace.TotalSeconds);
                changed.Cancel();
                return;
            }

            quit.Cancel();
            _ = LogOutOneAtATimeAsync(pace);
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
                    {
                        log.LogInformation("{Account}: {Character}, {Script}, {Status}", runner.Settings.Account, runner.CharacterName ?? "no character yet",
                            Describe(runner.Settings.Script, runner.Script), Describe(runner.Status));
                    }

                    break;

                case ConsoleCommandKind.Script:
                    ChangeScript(command);
                    break;

                case ConsoleCommandKind.Quit:
                    Quit(command.Delay);
                    break;

                case ConsoleCommandKind.Logout:
                    LogOut(command);
                    break;
            }
        }

        /// <summary>
        /// Logs the sessions out in the order they started, with the time between logouts after each one that was connected.
        /// </summary>
        private async Task LogOutOneAtATimeAsync(TimeSpan pace)
        {
            // The retail client has one character to log out.
            // Spacing the logouts of many is this client's own, as spacing their logins is: the server isn't asked to save them all at once.
            foreach (var runner in runners)
                runner.StopLoggingIn();

            var connected = 0;
            foreach (var runner in runners)
                connected += IsConnected(runner) ? 1 : 0;

            if (connected > 1)
                log.LogInformation("Logging out {Count} sessions, {Seconds:0.##} s apart", connected, pace.TotalSeconds);

            long? lastLogout = null;
            foreach (var runner in runners)
            {
                // One that isn't connected has nothing to tell the server, so it ends without taking a turn.
                if (!IsConnected(runner))
                {
                    runner.LogOut();
                    continue;
                }

                if (lastLogout != null)
                    await WaitForTurnAsync(lastLogout.Value).ConfigureAwait(false);

                runner.LogOut();
                lastLogout = timeProvider.GetTimestamp();
            }
        }

        /// <summary>
        /// Waits until the time between logouts has passed since the last one, as that time is now.
        /// </summary>
        private async Task WaitForTurnAsync(long lastLogout)
        {
            while (true)
            {
                TimeSpan pace;
                CancellationToken changed;

                lock (quitGate)
                {
                    pace = logoutDelay.Value;
                    changed = logoutDelayChanged.Token;
                }

                var left = pace - timeProvider.GetElapsedTime(lastLogout);
                if (left <= TimeSpan.Zero)
                    return;

                try
                {
                    await Task.Delay(left, timeProvider, changed).ConfigureAwait(false);
                    return;
                }
                catch (OperationCanceledException)
                {
                    // /quit was typed again, with another time: the wait is worked out again.
                }
            }
        }

        private static bool IsConnected(SessionRunner runner)
        {
            return runner.Status == SessionStatus.LoggingIn || runner.Status == SessionStatus.AtCharacterList || runner.Status == SessionStatus.InWorld;
        }

        private void LogOut(ConsoleCommand command)
        {
            // With every session logged out the process ends, so there is no point in starting the ones that are left.
            if (command.Account == null && command.Character == null)
            {
                Quit();
                return;
            }

            var runner = Find(command);
            if (runner == null)
                return;

            log.LogInformation("Logging out {Account}", runner.Settings.Account);
            runner.LogOut();
        }

        private void ChangeScript(ConsoleCommand command)
        {
            string path = null;

            if (!command.Stop)
            {
                path = command.Arguments[0];

                // A session reads the file when it starts the script: a file that isn't there would fail in every one of them.
                if (!File.Exists(path))
                {
                    log.LogWarning("There is no file '{Path}'.", path);
                    return;
                }
            }

            if (command.Account == null && command.Character == null)
            {
                log.LogInformation(path == null ? "Stopping every session's script" : "Every session runs {Path}", path);

                foreach (var runner in runners)
                    runner.SetScript(path);

                return;
            }

            var named = Find(command);
            if (named == null)
                return;

            log.LogInformation(path == null ? "Stopping the script of {Account}" : "{Account} runs {Path}", named.Settings.Account, path);
            named.SetScript(path);
        }

        /// <summary>
        /// The session a command names, by its account or its character. With none, it says so and returns null.
        /// </summary>
        private SessionRunner Find(ConsoleCommand command)
        {
            foreach (var runner in runners)
            {
                var named = command.Account != null
                    ? string.Equals(runner.Settings.Account, command.Account, StringComparison.OrdinalIgnoreCase)
                    : string.Equals(runner.CharacterName, command.Character, StringComparison.OrdinalIgnoreCase);

                if (named)
                    return runner;
            }

            if (command.Account != null)
                log.LogWarning("No session has the account '{Account}'.", command.Account);
            else
                log.LogWarning("No session is playing a character named '{Character}'.", command.Character);

            return null;
        }

        /// <summary>
        /// A session's script and how it is doing, for /scripts.
        /// </summary>
        private static string Describe(string path, Script script)
        {
            if (path == null)
                return "no script";

            // The session has the script and its character isn't in the world to run it, or the one it ran was another file.
            if (script == null || script.Path != path)
                return $"{path} not started";

            switch (script.Status)
            {
                case ScriptStatus.Running:
                    return $"{path} running";

                case ScriptStatus.Finished:
                    return $"{path} finished";

                case ScriptStatus.Failed:
                    return $"{path} failed: {script.Error}";

                default:
                    return $"{path} stopped";
            }
        }

        private static string Describe(SessionStatus status)
        {
            switch (status)
            {
                case SessionStatus.NotStarted:
                    return "not started";

                case SessionStatus.LoggingIn:
                    return "logging in";

                case SessionStatus.AtCharacterList:
                    return "at the character list";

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
