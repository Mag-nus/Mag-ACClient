using System;

using ACE.Entity.Enum;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// An object attached to another, such as a weapon in a hand.
    /// </summary>
    public readonly record struct ChildObject(uint ObjectId, ParentLocation Location);
}
