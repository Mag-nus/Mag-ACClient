using System;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// What came of taking some of a stack for a new one.
    /// </summary>
    /// <param name="StackId">The new stack, or 0 when there is none or the server hasn't told the client of it.</param>
    public readonly record struct SplitResult(EquipResult Result, uint StackId);
}
