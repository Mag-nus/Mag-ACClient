using System;
using System.Collections.Generic;
using System.Numerics;

using ACE.Entity;
using ACE.Entity.Enum;
using ACE.Physics;
using ACE.Physics.Common;

namespace Mag_ACClient.Core.Movement
{
    /// <summary>
    /// Tries a walk as the character's body would make it: stride by stride through the physics that moves the body in a frame.
    /// So a walk that it finds free is one the character can make, over steps and slopes as much as past walls and other objects.<para />
    /// retail: CPhysicsObj::UpdateObjectInternal, which makes a transition of every frame's stride
    /// </summary>
    internal sealed class WalkProbe : PathProbe
    {
        // The length of a stride. A frame of a character that runs makes one of about 0.14 m.
        // Strides of 0.14, 0.2 and 0.4 m came to the same ends, within 0.3 m, on the 16 lines of 60 m they were tried on.
        // The longest takes a third of the time of the shortest.
        private const float Stride = 0.4f;

        // Around a spot that held the body up, strides are as short as a frame's: a longer one can pass over an edge that the body is caught on.
        private const float ShortStride = 0.14f;
        private const float AroundASpot = 1.5f;

        // Nearer the end than this, the body is there.
        private const float Arrived = 0.05f;

        // A stride that brings the body less near than this part of its length is held up.
        // Straight up the steepest slope it can climb, a stride brings it 0.44 of its length nearer on the map.
        private const float LeastProgress = 0.3f;

        // How far to one side the body may be pushed on the way by what it runs into, such as a door's frame that it brushes.
        // A slope turns a stride aside too, and that isn't counted: nothing is in the way there.
        private const float MostPush = 0.3f;

        private readonly List<WorldPosition> spots = new List<WorldPosition>();

        public WalkProbe(PhysicsObj body)
            : base(body)
        {
        }

        /// <summary>
        /// Remembers a spot that held the body up on a way which the walk had found free.
        /// </summary>
        public void HeldUpAt(in WorldPosition spot)
        {
            spots.Add(spot);
        }

        public override bool TryWalk(in Footing start, Vector2 offset, out Footing reached)
        {
            // A copy, because a caller may have the walk's end written over its start.
            var from = start;
            reached = from;

            var length = offset.Length();
            Meters += length;

            var pushed = 0f;
            var kept = new Kept(Body);

            try
            {
                // Every stride is aimed at the end anew, as a character is steered.
                for (var left = length; left > Arrived;)
                {
                    var gone = from.To(reached.Position);
                    var aim = (offset - gone) / left;
                    var stride = Math.Min(IsAroundASpot(reached.Position) ? ShortStride : Stride, left);
                    var before = reached.Position;

                    if (!TryStride(ref reached, aim * stride, out var touched) || LeadsIntoAPortal(before, reached.Position))
                        return false;

                    var moved = from.To(reached.Position) - gone;
                    var leftNow = (offset - gone - moved).Length();

                    if (left - leftNow < stride * LeastProgress)
                        return false;

                    if (touched)
                    {
                        pushed += Math.Abs(moved.Y * aim.X - moved.X * aim.Y);

                        if (pushed > MostPush)
                            return false;
                    }

                    left = leftNow;
                }

                return true;
            }
            finally
            {
                kept.PutBack();
            }
        }

        private bool IsAroundASpot(in WorldPosition place)
        {
            foreach (var spot in spots)
            {
                if (place.Distance(spot) < AroundASpot)
                    return true;
            }

            return false;
        }

        /// <summary>
        /// One stride, as a frame makes it: it starts from the ground and the slide that the stride before left the body with.
        /// retail: CPhysicsObj::transition, CPhysicsObj::get_object_info, CPhysicsObj::SetPositionInternal
        /// </summary>
        /// <param name="touched">Whether the body ran into something on it.</param>
        /// <returns>Whether the body is on its feet after it.</returns>
        private bool TryStride(ref Footing at, Vector2 stride, out bool touched)
        {
            touched = false;

            var state = ObjectInfoState.Contact | ObjectInfoState.OnWalkable;

            if ((Body.State & PhysicsState.EdgeSlide) != 0)
                state |= ObjectInfoState.EdgeSlide;

            if (Body.PartArray.AllowsFreeHeading())
                state |= ObjectInfoState.FreeRotate;

            var to = at.Position;
            to.Frame.Origin += new Vector3(stride, 0);

            var transition = Transition.MakeTransition();

            try
            {
                transition.InitObject(Body, state);
                transition.InitContactPlane(at.GroundCell, at.Ground, at.GroundIsWater);

                if (at.IsSliding)
                    transition.InitSlidingNormal(at.SlidingNormal);

                transition.InitSphere(Body.PartArray.GetNumSphere(), Body.PartArray.GetSphere(), Body.Scale);
                transition.InitPath(at.Cell, at.Position, to);

                if (!transition.FindValidPosition() || transition.SpherePath.CurCell == null)
                    return false;

                // A body that has left the ground falls, and one on a slope too steep to stand on slides.
                var collisions = transition.CollisionInfo;
                if (!collisions.ContactPlaneValid || collisions.ContactPlane.Normal.Z < PhysicsGlobals.FloorZ)
                    return false;

                touched = collisions.CollisionNormalValid || collisions.CollideObject.Count > 0;

                at = new Footing
                {
                    Position = transition.SpherePath.CurPos,
                    Cell = transition.SpherePath.CurCell,
                    Ground = collisions.ContactPlane,
                    GroundCell = collisions.ContactPlaneCellId,
                    GroundIsWater = collisions.ContactPlaneIsWater,
                    IsSliding = collisions.SlidingNormalValid,
                    SlidingNormal = collisions.SlidingNormal,
                };

                return true;
            }
            finally
            {
                Transition.Release(transition);
            }
        }
    }
}
