using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameMessages;

using Mag_ACClient.Core.Networking;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// The quests the character has done, and when each can be done again, from an ACE server's /myquests command.
    /// Retail had nothing like it. The server prints a line for each, and doesn't say when it is through.
    /// </summary>
    public sealed partial class QuestLog
    {
        // The lines go out together. The first comes as soon as the server has dealt with the command.
        private static readonly TimeSpan longestSilence = TimeSpan.FromSeconds(1);

        private readonly Chat chat;
        private readonly TimeProvider timeProvider;
        private readonly Lock gate = new Lock();

        // One list is asked for at a time.
        private readonly SemaphoreSlim turn = new SemaphoreSlim(1);

        private List<SolvedQuest> listed;
        private string refusal;
        private TaskCompletionSource begun;
        private long lastLine;

        internal QuestLog(Chat chat, TimeProvider timeProvider)
        {
            this.chat = chat;
            this.timeProvider = timeProvider;
        }

        /// <summary>
        /// Asks the server for the list.
        /// </summary>
        /// <param name="cancellationToken">Gives up waiting for the server.</param>
        /// <returns>The server's answer, and the quests when it gave them.</returns>
        public async Task<(UseResult Answer, IReadOnlyList<SolvedQuest> Quests)> ListAsync(CancellationToken cancellationToken = default)
        {
            await turn.WaitAsync(cancellationToken).ConfigureAwait(false);

            try
            {
                var beginning = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

                lock (gate)
                {
                    listed = new List<SolvedQuest>();
                    refusal = null;
                    begun = beginning;
                }

                chat.Submit("/myquests");
                await beginning.Task.WaitAsync(cancellationToken).ConfigureAwait(false);

                while (true)
                {
                    TimeSpan quiet;

                    lock (gate)
                    {
                        if (refusal != null)
                            return (UseResult.Refused(refusal), null);

                        quiet = timeProvider.GetElapsedTime(lastLine);
                        if (listed.Count == 0 || quiet >= longestSilence)
                            return (UseResult.Done, listed);
                    }

                    await Task.Delay(longestSilence - quiet, timeProvider, cancellationToken).ConfigureAwait(false);
                }
            }
            finally
            {
                lock (gate)
                {
                    listed = null;
                    begun = null;
                }

                turn.Release();
            }
        }

        internal void Process(ArrivedMessage message)
        {
            lock (gate)
            {
                if (listed == null || !message.TryRead(out GameMessageServerMessage line) || line.Text == null)
                    return;

                if (Parse(line.Text) is SolvedQuest quest)
                    listed.Add(quest);
                else if (line.Text.StartsWith("The command \"myquests\" is not", StringComparison.Ordinal) || line.Text.StartsWith("Unknown command: myquests", StringComparison.Ordinal))
                    refusal = line.Text;
                else if (line.Text != "Quest list is empty.")
                    return;

                lastLine = timeProvider.GetTimestamp();
                begun.TrySetResult();
            }
        }

        /// <summary>
        /// Ends the request of a stay in the world that is over.
        /// </summary>
        internal void Reset()
        {
            lock (gate)
                begun?.TrySetCanceled();
        }

        /// <summary>
        /// Reads a line of the list, or returns null for any other line.
        /// </summary>
        internal static SolvedQuest Parse(string line)
        {
            var match = Line().Match(line);

            if (!match.Success || !int.TryParse(match.Groups[2].Value, out var solves) || !uint.TryParse(match.Groups[3].Value, out var last)
                || !int.TryParse(match.Groups[5].Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var most) || !uint.TryParse(match.Groups[6].Value, out var interval))
                return null;

            return new SolvedQuest(match.Groups[1].Value, match.Groups[4].Value, solves, most > -1 ? most : null, DateTimeOffset.FromUnixTimeSeconds(last), TimeSpan.FromSeconds(interval));
        }

        [GeneratedRegex("^(.+?) - ([0-9]+) solves \\(([0-9]+)\\)\"(.*)\" (-?[0-9]+) ([0-9]+)$", RegexOptions.CultureInvariant | RegexOptions.Singleline)]
        private static partial Regex Line();
    }
}
