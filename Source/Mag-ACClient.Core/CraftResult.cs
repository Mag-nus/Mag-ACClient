using System;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// What came of using one thing on another to make or change something.
    /// </summary>
    /// <param name="Answer">Whether it came off, and if not why.</param>
    /// <param name="Chance">The chance in percent that the server gave it, or null when it didn't ask first.</param>
    /// <param name="Text">What the server said came of it.</param>
    public readonly record struct CraftResult(UseResult Answer, int? Chance, string Text)
    {
        public bool Succeeded => Answer.Succeeded;
    }
}
