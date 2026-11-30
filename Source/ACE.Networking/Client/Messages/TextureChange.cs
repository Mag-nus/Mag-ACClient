using System;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// One texture of one part of an object's model, replaced by another.
    /// </summary>
    public readonly record struct TextureChange(byte PartIndex, uint OldTextureId, uint NewTextureId);
}
