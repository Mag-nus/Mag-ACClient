using System;

using ACE.Entity;

namespace Mag_ACClient.Core.Tests.Movement
{
    /// <summary>
    /// One place the retail client reported for its character, and where ours was then.
    /// </summary>
    /// <param name="Time">Seconds into the capture.</param>
    /// <param name="Seconds">How long after the report before.</param>
    /// <param name="IsMoving">Whether a movement key had been held since then.</param>
    /// <param name="IsInTheAir">Whether the character had jumped and not come down.</param>
    internal readonly record struct MovementReport(double Time, double Seconds, WorldPosition Ours, WorldPosition Retail, bool IsMoving, bool IsInTheAir)
    {
        public float Distance => Ours.Distance(Retail);
    }
}
