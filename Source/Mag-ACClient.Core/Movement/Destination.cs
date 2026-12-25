using System;
using System.Numerics;

using ACE.Entity;
using ACE.Physics.Common;

namespace Mag_ACClient.Core.Movement
{
    /// <summary>
    /// What the character is on its way to: an object, or a place that nothing has to be at.
    /// </summary>
    internal readonly struct Destination
    {
        /// <param name="body">The object's body, as it is in this frame.</param>
        public Destination(PhysicsObj body)
        {
            Body = body;
            Position = body.Position;
            Radius = body.GetRadius();
            Height = body.GetHeight();
            IsHeightKnown = true;
        }

        /// <param name="isHeightKnown">Whether the place says how high it is. The map's coordinates don't.</param>
        public Destination(in WorldPosition place, bool isHeightKnown)
        {
            Position = place;
            IsHeightKnown = isHeightKnown;
        }

        /// <summary>
        /// The object's body, or null for a place.
        /// </summary>
        public PhysicsObj Body { get; }

        public WorldPosition Position { get; }

        public float Radius { get; }

        /// <summary>
        /// How tall the object is.
        /// </summary>
        public float Height { get; }

        public bool IsHeightKnown { get; }

        /// <summary>
        /// How far it is from a place: on the map alone when nothing says how high it is.
        /// </summary>
        public float DistanceFrom(in WorldPosition place)
        {
            if (IsHeightKnown)
                return place.Distance(Position);

            var offset = place.GetOffset(Position);

            return new Vector2(offset.X, offset.Y).Length();
        }
    }
}
