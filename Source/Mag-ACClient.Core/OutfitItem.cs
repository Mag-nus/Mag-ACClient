using System;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// Something that is part of an outfit: what the character wears and wields at one time.
    /// </summary>
    /// <param name="InLeftHand">Whether it is a weapon that is held in the left hand.</param>
    public readonly record struct OutfitItem(uint ItemId, bool InLeftHand);
}
