using System;

namespace Mag_ACClient.Core.Movement
{
    /// <summary>
    /// Says in words why a character didn't get where it was going.
    /// </summary>
    internal static class PursuitWording
    {
        public static string Describe(PursuitOutcome outcome)
        {
            switch (outcome)
            {
                case PursuitOutcome.Done:
                    return "it is there";

                case PursuitOutcome.NoCharacter:
                    return "the character can't move";

                case PursuitOutcome.NoObject:
                    return "the object isn't in the world around the character";

                case PursuitOutcome.OutOfReach:
                    return "the place can't be walked to from here";

                case PursuitOutcome.Blocked:
                    return "something is in the way";

                case PursuitOutcome.TimedOut:
                    return "timed out";

                case PursuitOutcome.Interrupted:
                    return "the server moved the character";

                default:
                    return "stopped";
            }
        }
    }
}
