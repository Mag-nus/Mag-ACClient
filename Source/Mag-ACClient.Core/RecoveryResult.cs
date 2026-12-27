using System;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// What came of taking everything from a container, or of going back for a corpse.
    /// </summary>
    /// <param name="Taken">How many things the character took: a stack is one.</param>
    /// <param name="Problem">What went wrong, or null when nothing did.</param>
    public readonly record struct RecoveryResult(int Taken, string Problem)
    {
        public bool Succeeded => Problem == null;
    }
}
