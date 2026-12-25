using System;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// A component that a spell takes, or that the character carries.
    /// </summary>
    /// <param name="Count">How many of it one cast needs. A cast uses up some of them, or none.</param>
    /// <param name="Carried">How many the character has.</param>
    public readonly record struct SpellComponent(uint ClassId, string Name, int Count, int Carried);
}
