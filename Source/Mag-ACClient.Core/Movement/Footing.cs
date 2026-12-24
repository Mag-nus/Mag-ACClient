using System;
using System.Numerics;

using ACE.Entity;
using ACE.Entity.Enum;
using ACE.Physics.Common;

using Plane = System.Numerics.Plane;

namespace Mag_ACClient.Core.Movement
{
    /// <summary>
    /// A place where the character stands or could stand: where it is, in which cell, the ground under it, and the face it slides along.
    /// A step is tried from one, and what it gives is the next.
    /// </summary>
    internal struct Footing
    {
        public WorldPosition Position;
        public ObjCell Cell;
        public Plane Ground;
        public uint GroundCell;
        public bool GroundIsWater;

        // The face that the body ran into with its last step, which turns the next step along it if that goes the same way.
        public bool IsSliding;
        public Vector3 SlidingNormal;

        public readonly float Height => Position.Frame.Origin.Z;

        /// <summary>
        /// Where a body stands now, or false if it isn't on ground it can walk on.
        /// </summary>
        public static bool TryStand(PhysicsObj body, out Footing footing)
        {
            footing = new Footing
            {
                Position = body.Position,
                Cell = body.CurCell,
                Ground = body.ContactPlane,
                GroundCell = body.ContactPlaneCellId,
                GroundIsWater = (body.TransientState & TransientStateFlags.WaterContact) != 0,
                IsSliding = (body.TransientState & TransientStateFlags.Sliding) != 0,
                SlidingNormal = body.SlidingNormal,
            };

            return body.CurCell != null && CharacterWorld.IsOnGround(body);
        }

        /// <summary>
        /// How far another place is from this one and in which direction, on the map: heights don't count.
        /// </summary>
        public readonly Vector2 To(in WorldPosition other)
        {
            var offset = Position.GetOffset(other);

            return new Vector2(offset.X, offset.Y);
        }
    }
}
