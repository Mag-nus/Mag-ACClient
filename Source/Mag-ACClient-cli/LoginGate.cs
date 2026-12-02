using System;
using System.Threading;

namespace Mag_ACClient.Cli
{
    /// <summary>
    /// Spaces out logins: no two start within the launch delay of each other, whichever sessions they are.
    /// A session's first login and its logins after a drop take turns alike, so that many sessions dropped at once come back one at a time and
    /// not all together.
    /// After a failure a session also waits before trying again, longer each time it fails in a row, so that a server that is full or down isn't
    /// asked again and again.
    /// The retail client doesn't log in again by itself: it shows the server's refusal and waits for its player. These waits are this client's own.
    /// retail: gmUIFlow::RecvNotice_CharacterError
    /// </summary>
    internal sealed class LoginGate
    {
        /// <summary>
        /// The wait after a first failure, unless the launch delay is longer. It doubles with each failure in a row after that.
        /// </summary>
        public static readonly TimeSpan DefaultFirstRetryWait = TimeSpan.FromSeconds(5);

        /// <summary>
        /// The longest wait between two tries, however many have failed.
        /// </summary>
        public static readonly TimeSpan LongestRetryWait = TimeSpan.FromSeconds(60);

        private readonly TimeSpan delay;
        private readonly TimeSpan firstRetryWait;
        private readonly TimeProvider timeProvider;
        private readonly long startTimestamp;
        private readonly Lock gate = new Lock();

        // When the next turn that nobody has taken is, counted from the start.
        private TimeSpan nextTurn;

        /// <param name="delay">The time between one login and the next.</param>
        /// <param name="firstRetryWait">The wait after a first failure, or null for <see cref="DefaultFirstRetryWait"/>.</param>
        public LoginGate(TimeSpan delay, TimeProvider timeProvider = null, TimeSpan? firstRetryWait = null)
        {
            this.delay = delay;
            this.firstRetryWait = firstRetryWait ?? DefaultFirstRetryWait;
            this.timeProvider = timeProvider ?? TimeProvider.System;
            startTimestamp = this.timeProvider.GetTimestamp();
        }

        /// <summary>
        /// Takes the next turn for a login that follows no failure, such as a session's first, and returns how long to wait for it.
        /// </summary>
        public TimeSpan TakeTurn()
        {
            return TakeTurn(TimeSpan.Zero);
        }

        /// <summary>
        /// Takes the next turn for a session that has just lost its connection or failed to get in, and returns how long to wait for it.
        /// The turn is no sooner than <see cref="GetRetryWait"/> from now.
        /// </summary>
        /// <param name="failuresInARow">How many times in a row the session has failed, this one included.</param>
        public TimeSpan TakeTurnAfterFailures(int failuresInARow)
        {
            return TakeTurn(GetRetryWait(failuresInARow));
        }

        /// <summary>
        /// How long a session waits after failing this many times in a row: the first wait, doubled for each failure after the first, up to
        /// <see cref="LongestRetryWait"/>, and never less than the launch delay.
        /// </summary>
        public TimeSpan GetRetryWait(int failuresInARow)
        {
            if (failuresInARow < 1)
                return TimeSpan.Zero;

            var wait = firstRetryWait;
            for (var i = 1; i < failuresInARow && wait < LongestRetryWait; i++)
                wait = wait + wait > LongestRetryWait ? LongestRetryWait : wait + wait;

            return wait > delay ? wait : delay;
        }

        private TimeSpan TakeTurn(TimeSpan notSooner)
        {
            lock (gate)
            {
                var now = timeProvider.GetElapsedTime(startTimestamp);
                var earliest = now + notSooner;
                var turn = earliest > nextTurn ? earliest : nextTurn;

                nextTurn = turn + delay;
                return turn - now;
            }
        }
    }
}
