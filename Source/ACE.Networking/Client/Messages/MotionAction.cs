using System;

using ACE.Entity.Enum;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// One action in an object's motion, such as an attack or an emote, played once on top of what the object is doing.
    /// </summary>
    /// <param name="Stamp">Counts the object's actions, so that one already played isn't played again.</param>
    public readonly record struct MotionAction(MotionCommand Command, ushort Stamp, bool IsAutonomous, float Speed);
}
