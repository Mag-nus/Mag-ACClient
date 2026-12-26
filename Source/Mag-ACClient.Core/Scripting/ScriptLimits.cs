using System;

namespace Mag_ACClient.Core.Scripting
{
    /// <summary>
    /// How much a script may use before it is stopped, so that one that runs away doesn't take the program with it.
    /// </summary>
    /// <param name="MaxMemory">The most that everything the script holds may come to, in bytes. It is an estimate.</param>
    /// <param name="MaxRunTime">The longest its code may run without waiting for anything.</param>
    public sealed record ScriptLimits(long MaxMemory, TimeSpan MaxRunTime)
    {
        public static ScriptLimits Default { get; } = new ScriptLimits(100_000_000, TimeSpan.FromSeconds(10));
    }
}
