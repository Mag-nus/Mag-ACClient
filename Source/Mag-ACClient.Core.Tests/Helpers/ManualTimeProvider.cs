using System;
using System.Collections.Generic;
using System.Threading;

namespace Mag_ACClient.Core.Tests.Helpers
{
    /// <summary>
    /// A clock that goes on only when the test says so, and calls the timers on the test's own thread.
    /// </summary>
    internal sealed class ManualTimeProvider : TimeProvider
    {
        private readonly List<ManualTimer> timers = new List<ManualTimer>();

        private TimeSpan now;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp()
        {
            return now.Ticks;
        }

        public override ITimer CreateTimer(TimerCallback callback, object state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new ManualTimer(this, callback, state) { Due = now + dueTime, Period = period };
            timers.Add(timer);
            return timer;
        }

        /// <summary>
        /// Moves the clock on, calling each timer at its time.
        /// </summary>
        public void AdvanceTo(TimeSpan time)
        {
            while (true)
            {
                ManualTimer next = null;

                foreach (var timer in timers)
                {
                    if (timer.Due <= time && (next == null || timer.Due < next.Due))
                        next = timer;
                }

                if (next == null)
                    break;

                now = next.Due > now ? next.Due : now;
                next.Due += next.Period;
                next.Call();
            }

            if (time > now)
                now = time;
        }

        public void Advance(double seconds)
        {
            AdvanceTo(now + TimeSpan.FromSeconds(seconds));
        }

        private sealed class ManualTimer : ITimer
        {
            private readonly ManualTimeProvider clock;
            private readonly TimerCallback callback;
            private readonly object state;

            public ManualTimer(ManualTimeProvider clock, TimerCallback callback, object state)
            {
                this.clock = clock;
                this.callback = callback;
                this.state = state;
            }

            public TimeSpan Due { get; set; }

            public TimeSpan Period { get; set; }

            public void Call()
            {
                callback(state);
            }

            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                Due = clock.now + dueTime;
                Period = period;
                return true;
            }

            public void Dispose()
            {
                clock.timers.Remove(this);
            }

            public System.Threading.Tasks.ValueTask DisposeAsync()
            {
                Dispose();
                return default;
            }
        }
    }
}
