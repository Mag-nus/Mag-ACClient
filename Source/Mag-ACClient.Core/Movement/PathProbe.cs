using System;
using System.Collections.Generic;
using System.Numerics;

using ACE.Entity;
using ACE.Entity.Enum;
using ACE.Physics.Common;

using Sphere = ACE.Physics.Common.Sphere;

namespace Mag_ACClient.Core.Movement
{
    /// <summary>
    /// Tries a straight walk of the character's body without moving the body.
    /// </summary>
    internal abstract class PathProbe
    {
        // The sphere that is swept to see whether something is in between: at the height of the body's upper sphere, and smaller.
        private const float SightRadius = 0.2f;

        // How far up an object the sweep is aimed, as a part of its height, and how far up at least: on the ground the sphere would touch it.
        private const float SightHeight = 0.75f;
        private const float LowestSight = 0.5f;

        // How far a walk stays clear of a portal, and how far above or below one it is on another floor.
        private const float PortalClearance = 0.4f;
        private const float OtherFloor = 3f;

        protected PathProbe(PhysicsObj body)
        {
            Body = body;
        }

        protected PhysicsObj Body { get; }

        /// <summary>
        /// The portals to stay clear of. One takes whoever touches it, and nothing holds the body up there.
        /// </summary>
        public IReadOnlyList<PhysicsObj> Portals { get; init; } = Array.Empty<PhysicsObj>();

        /// <summary>
        /// What the walks lead to, which may be a portal itself.
        /// </summary>
        public uint TargetId { get; init; }

        /// <summary>
        /// How many meters of walks it has been asked to try, which is what the looking has cost so far.
        /// </summary>
        public float Meters { get; protected set; }

        /// <summary>
        /// Tries the straight walk from a place.
        /// </summary>
        /// <param name="start">Where it starts.</param>
        /// <param name="offset">How far it goes and in which direction, on the map.</param>
        /// <param name="reached">Where the body is after it, or how far it got. It may be the variable that holds the start.</param>
        /// <returns>Whether the body gets there.</returns>
        public abstract bool TryWalk(in Footing start, Vector2 offset, out Footing reached);

        /// <summary>
        /// Whether a piece of a walk leads into a portal. One that leads away from it doesn't: a character that has come through a portal may stand
        /// beside the one that leads back.
        /// </summary>
        protected bool LeadsIntoAPortal(in WorldPosition from, in WorldPosition to)
        {
            foreach (var portal in Portals)
            {
                if (portal.Id == TargetId || portal.CurCell == null)
                    continue;

                var start = portal.Position.GetOffset(from);
                var end = portal.Position.GetOffset(to);

                if (Math.Abs(end.Z) > OtherFloor)
                    continue;

                var clear = Body.GetRadius() + portal.GetRadius() + PortalClearance;
                var before = new Vector2(start.X, start.Y);
                var piece = new Vector2(end.X, end.Y) - before;
                var length = piece.LengthSquared();
                var nearest = before + piece * (length > 0 ? Math.Clamp(-Vector2.Dot(before, piece) / length, 0, 1) : 0);

                if (nearest.Length() < clear && nearest.Length() < before.Length() - PhysicsGlobals.Epsilon)
                    return true;
            }

            return false;
        }

        /// <summary>
        /// Whether nothing but creatures is between the body, if it stood at a place, and an object: no wall, no floor and no other thing.
        /// A small sphere is swept from the body's upper part to the object's near side.
        /// </summary>
        /// <param name="cell">The cell that the place is in.</param>
        public bool Sees(in WorldPosition from, ObjCell cell, in Destination target)
        {
            if (cell == null)
                return false;

            var spheres = Body.PartArray.GetSphere();
            if (spheres.Length == 0)
                return true;

            var aim = Math.Max(target.Height * SightHeight, LowestSight);

            // It ends at the object's near side, because an object may stand against a wall, or in one.
            var line = from.GetOffset(target.Position) + new Vector3(0, 0, aim - spheres[spheres.Length - 1].Center.Z * Body.Scale);
            var length = line.Length();
            var shorter = length - target.Radius - SightRadius * Body.Scale;

            return shorter <= 0 || !IsStopped(from, cell, line * (shorter / length), out _);
        }

        /// <summary>
        /// The object that a body meets first when it goes from a place along a line, creatures aside.
        /// </summary>
        /// <param name="cell">The cell that the place is in.</param>
        /// <returns>The object, or null when the line is free or ends at a wall or the land.</returns>
        public PhysicsObj Meets(in WorldPosition from, ObjCell cell, Vector3 line)
        {
            return cell != null && IsStopped(from, cell, line, out var by) ? by : null;
        }

        /// <summary>
        /// Sweeps a small sphere from the body's upper part along a line, the way the library sweeps one for a camera
        /// (<see cref="ObjectInfoState.IsViewer"/>): it goes through creatures, and whatever else it meets stops it.
        /// </summary>
        /// <param name="by">The object that stopped it, or null for a wall or the land.</param>
        private bool IsStopped(in WorldPosition from, ObjCell cell, Vector3 line, out PhysicsObj by)
        {
            by = null;

            var spheres = Body.PartArray.GetSphere();
            if (spheres.Length == 0)
                return false;

            var sight = new Sphere(spheres[spheres.Length - 1].Center, SightRadius);

            var to = from;
            to.Frame.Origin += line;

            var kept = new Kept(Body);
            var transition = Transition.MakeTransition();

            try
            {
                transition.InitObject(Body, ObjectInfoState.IsViewer | ObjectInfoState.PathClipped);
                transition.InitSphere(1, sight, Body.Scale);
                transition.InitPath(cell, from, to);

                if (transition.FindValidPosition() && !transition.CollisionInfo.CollisionNormalValid)
                    return false;

                by = transition.CollisionInfo.LastCollidedObject;
                return true;
            }
            finally
            {
                Transition.Release(transition);
                kept.PutBack();
            }
        }

        /// <summary>
        /// What a transition changes of the body it is made for, to be put back after it.
        /// retail: CTransition::validate_transition stops the object that runs into something (OBJECTINFO::StopVelocity).
        /// </summary>
        protected readonly struct Kept
        {
            private readonly PhysicsObj body;
            private readonly Vector3 velocity;
            private readonly bool jumped;
            private readonly TransientStateFlags transient;
            private readonly double updated;

            public Kept(PhysicsObj body)
            {
                this.body = body;

                velocity = body.Velocity;
                jumped = body.JumpedThisFrame;
                transient = body.TransientState;
                updated = body.UpdateTime;
            }

            public void PutBack()
            {
                body.Velocity = velocity;
                body.JumpedThisFrame = jumped;
                body.TransientState = transient;
                body.UpdateTime = updated;
            }
        }
    }
}
