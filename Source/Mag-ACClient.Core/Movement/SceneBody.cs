using System;

using ACE.Entity;

namespace Mag_ACClient.Core.Movement
{
    /// <summary>
    /// An object as the client's physics has it this moment: where it is as it moves here, and the size the dat file gives it.
    /// </summary>
    /// <param name="Radius">In metres, as is the height. Both are 0 for an object the dat file gives no size.</param>
    public readonly record struct SceneBody(uint Id, WorldPosition Position, float Radius, float Height);
}
