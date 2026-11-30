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
        /// Whether this is a place at all.
        /// An object that is carried, worn or in a pack has no place of its own, and its cell is 0.
        /// </summary>
        public bool IsInWorld => Cell != 0;

        /// <summary>
        /// The distance in metres to another place, across landblocks.
        /// It means nothing unless both are places in the world.
        /// </summary>
        public float DistanceTo(WorldPosition other)
        {
            return Vector3.Distance(ToGlobal(), other.ToGlobal());
        }

        /// <summary>
        /// The landblock's column is the cell's highest byte and its row the next, and a landblock is 192 metres across.
        /// </summary>
        private Vector3 ToGlobal()
        {
            return new Vector3((Cell >> 24) * 192f + Origin.X, ((Cell >> 16) & 0xFF) * 192f + Origin.Y, Origin.Z);
        }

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
