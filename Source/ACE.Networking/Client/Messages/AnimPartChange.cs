using System;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// One part of an object's model, replaced by another.
    /// </summary>
    public readonly record struct AnimPartChange(byte PartIndex, uint PartId);
}
