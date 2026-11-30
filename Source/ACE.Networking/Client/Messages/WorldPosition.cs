using System;
using System.Numerics;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// A place in the world, and the way something there faces.
    /// </summary>
    /// <param name="Cell">The landblock in the high 16 bits, and the cell within it in the low 16.</param>
    /// <param name="Origin">In metres, from the landblock's south-west corner.</param>
    public readonly record struct WorldPosition(uint Cell, Vector3 Origin, Quaternion Orientation)
    {
        /// <summary>
        /// retail: Position::UnPack, Frame::UnPack
        /// </summary>
        internal static WorldPosition Read(ref MessageReader reader)
        {
            var cell = reader.ReadUInt32();
            var origin = reader.ReadVector3();
            var w = reader.ReadSingle();
            var x = reader.ReadSingle();
            var y = reader.ReadSingle();
            var z = reader.ReadSingle();

            return new WorldPosition(cell, origin, new Quaternion(x, y, z, w));
        }
    }
}
