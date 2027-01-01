using System;
using System.Numerics;

using ACE.Entity;

namespace ACE.Physics.Common
{
    public static class FrameExtensions
    {
        public static WorldFrame ToWorldFrame(this DatLoader.Entity.Frame frame)
        {
            return new WorldFrame(frame.Origin, frame.Orientation);
        }

        /// <summary>
        /// Whether the origins are within the tolerance on each axis. The orientations are not compared, except for NaN:
        /// an update that only turns an object has not moved it.
        /// </summary>
        public static bool IsSamePlace(this in WorldFrame frame, in WorldFrame other)
        {
            var originEpsilonEqual = Math.Abs(other.Origin.X - frame.Origin.X) <= PhysicsGlobals.Epsilon &&
                Math.Abs(other.Origin.Y - frame.Origin.Y) <= PhysicsGlobals.Epsilon &&
                Math.Abs(other.Origin.Z - frame.Origin.Z) <= PhysicsGlobals.Epsilon;

            if (!originEpsilonEqual)
                return false;

            return !float.IsNaN(other.Orientation.X) && !float.IsNaN(other.Orientation.Y) && !float.IsNaN(other.Orientation.Z) && !float.IsNaN(other.Orientation.W);
        }

        /// <summary>
        /// The same cell, and frames that are the same within the tolerance, orientations included (retail: Frame::is_equal).
        /// </summary>
        public static bool IsSamePlace(this in WorldPosition position, in WorldPosition other)
        {
            return position.Cell == other.Cell && position.Frame.IsSamePlace(other.Frame) &&
                IsSameOrientation(position.Frame.Orientation, other.Frame.Orientation);
        }

        private static bool IsSameOrientation(Quaternion a, Quaternion b)
        {
            return Math.Abs(a.W - b.W) < PhysicsGlobals.Epsilon &&
                Math.Abs(a.X - b.X) < PhysicsGlobals.Epsilon &&
                Math.Abs(a.Y - b.Y) < PhysicsGlobals.Epsilon &&
                Math.Abs(a.Z - b.Z) < PhysicsGlobals.Epsilon;
        }
    }
}
