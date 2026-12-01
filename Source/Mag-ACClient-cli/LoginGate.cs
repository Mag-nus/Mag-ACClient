using System;
using System.Threading;

namespace Mag_ACClient.Cli
{
    /// <summary>
    /// Spaces out logins: no two start within the launch delay of each other, whichever sessions they are.
    /// A session's first login and its logins after a drop take turns alike, so that many sessions dropped at once come back one at a time and
    /// not all together.
    /// </summary>
    internal sealed class LoginGate
    {
        private readonly TimeSpan delay;
        private readonly TimeProvider timeProvider;
        private readonly long startTimestamp;
        private readonly Lock gate = new Lock();

        // When the next turn that nobody has taken is, counted from the start.
        private TimeSpan nextTurn;

        /// <param name="delay">The time between one login and the next.</param>
        public LoginGate(TimeSpan delay, TimeProvider timeProvider = null)
        {
            this.delay = delay;
            this.timeProvider = timeProvider ?? TimeProvider.System;
            startTimestamp = this.timeProvider.GetTimestamp();
        }

        /// <summary>
        /// Takes the next turn, and returns how long to wait for it.
        /// </summary>
        /// <param name="afterAFailure">
        /// Whether the turn is for a session that has just lost its connection or failed to get in.
        /// Its turn is no sooner than one delay from now, so that a session that keeps failing doesn't try without a pause.
        /// </param>
        public TimeSpan TakeTurn(bool afterAFailure)
        {
            lock (gate)
            {
                var now = timeProvider.GetElapsedTime(startTimestamp);
                var earliest = afterAFailure ? now + delay : now;
                var turn = earliest > nextTurn ? earliest : nextTurn;

                nextTurn = turn + delay;
                return turn - now;
            }
        }
    }
}
