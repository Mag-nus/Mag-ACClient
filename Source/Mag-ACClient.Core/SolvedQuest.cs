using System;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// A quest the character has done, or a mark that one has left on it, as an ACE server lists it.
    /// </summary>
    /// <param name="Name">The server's name for it.</param>
    /// <param name="Message">What the server says of it, which is mostly empty or a description.</param>
    /// <param name="Solves">How often the character has done it.</param>
    /// <param name="MaxSolves">How often it can be done, or null for as often as one likes.</param>
    /// <param name="LastSolved">When it was last done, by the server's clock.</param>
    /// <param name="Interval">How long after that it can be done again.</param>
    public sealed record SolvedQuest(string Name, string Message, int Solves, int? MaxSolves, DateTimeOffset LastSolved, TimeSpan Interval)
    {
        /// <summary>
        /// How long until it can be done again: nothing left when it can be now, and null when it never can.
        /// </summary>
        public TimeSpan? GetTimeLeft(DateTimeOffset now)
        {
            if (Solves >= MaxSolves)
                return null;

            var left = LastSolved + Interval - now;
            return left > TimeSpan.Zero ? left : TimeSpan.Zero;
        }
    }
}
