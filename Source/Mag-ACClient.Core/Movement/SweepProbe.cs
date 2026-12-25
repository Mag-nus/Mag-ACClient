using System;
using System.Numerics;

using ACE.Entity;
using ACE.Entity.Enum;
using ACE.Physics;
using ACE.Physics.Common;

using Plane = System.Numerics.Plane;
using Sphere = ACE.Physics.Common.Sphere;

namespace Mag_ACClient.Core.Movement
{
    /// <summary>
    /// Tries a walk the cheap way: the body, from a step's height upward, is swept in a straight line over the ground, and the ground is looked up.
    /// Outdoors the ground is the land's own height. Indoors it is what a sphere let down at the end comes to rest on.<para />
    /// It is not how the body moves, so it can be wrong both ways: it knows nothing of floors laid over the land, and it takes any ground within a
    /// step for ground to stand on.
    /// The retail client has no such test. Holtburger finds its paths with one of the kind.
    /// </summary>
    internal sealed class SweepProbe : PathProbe
    {
        // The longest sweep: a step to the next square of a search, straight or across.
        private const float Piece = 1.5f;

        private readonly Sphere[] upper;
        private readonly Sphere foot;
        private readonly float stepUp;
        private readonly float stepDown;

        public SweepProbe(PhysicsObj body)
            : base(body)
        {
            stepUp = body.GetStepUpHeight();
            stepDown = body.GetStepDownHeight();

            // The body's spheres, the lowest of them raised by the height of a step: what is lower than that the body steps onto.
            var spheres = body.PartArray.GetSphere();
            upper = new Sphere[spheres.Length];

            for (var i = 0; i < spheres.Length; i++)
                upper[i] = new Sphere(spheres[i].Center + new Vector3(0, 0, i == 0 ? stepUp : 0), spheres[i].Radius);

            foot = upper[0];
        }

        public override bool TryWalk(in Footing start, Vector2 offset, out Footing reached)
        {
            reached = start;

            var length = offset.Length();
            Meters += length;

            if (length < PhysicsGlobals.Epsilon)
                return true;

            var pieces = (int)Math.Ceiling(length / Piece);
            var piece = offset / pieces;

            for (var i = 0; i < pieces; i++)
            {
                var before = reached.Position;

                if (!TryPiece(ref reached, piece) || LeadsIntoAPortal(before, reached.Position))
                    return false;
            }

            return true;
        }

        private bool TryPiece(ref Footing at, Vector2 piece)
        {
            var to = at.Position;
            to.Frame.Origin += new Vector3(piece, 0);

            var land = default(Plane);
            var landCell = 0u;
            var outdoors = !at.Position.IsIndoors;

            // Outdoors the sweep follows the land.
            if (outdoors)
            {
                if (!TryFindLand(to, out var height, out land, out landCell))
                    return false;

                to.Frame.Origin.Z = height;
            }

            if (!TrySweep(at.Cell, at.Position, to, upper, ObjectInfoState.PathClipped, out var end, out var endCell, out _) || endCell == null)
                return false;

            if (endCell is LandCell)
            {
                if (!outdoors)
                {
                    if (!TryFindLand(end, out var height, out land, out landCell))
                        return false;

                    if (height > end.Frame.Origin.Z + stepUp || height < end.Frame.Origin.Z - stepDown)
                        return false;

                    end.Frame.Origin.Z = height;
                }

                if (land.Normal.Z < PhysicsGlobals.FloorZ)
                    return false;

                at = new Footing { Position = end, Cell = endCell, Ground = land, GroundCell = landCell };
                return true;
            }

            // Indoors a sphere is let down from a step above the floor it left to a step below it.
            var below = end;
            below.Frame.Origin.Z -= stepUp + stepDown;

            if (TrySweep(endCell, end, below, new ReadOnlySpan<Sphere>(in foot), ObjectInfoState.PathClipped | ObjectInfoState.PerfectClip, out var rest, out var restCell,
                out var floor) || restCell == null || floor.Z < PhysicsGlobals.FloorZ)
            {
                return false;
            }

            rest.Frame.Origin.Z += stepUp;
            at = new Footing { Position = rest, Cell = restCell, Ground = new Plane(floor, 0), GroundCell = restCell.Id };

            return true;
        }

        /// <summary>
        /// Moves spheres in a straight line until something stops them.
        /// </summary>
        /// <param name="hit">The face of what stopped them.</param>
        /// <returns>Whether they got to the end.</returns>
        private bool TrySweep(ObjCell cell, in WorldPosition from, in WorldPosition to, ReadOnlySpan<Sphere> spheres, ObjectInfoState state, out WorldPosition end,
            out ObjCell endCell, out Vector3 hit)
        {
            var kept = new Kept(Body);
            var transition = Transition.MakeTransition();

            try
            {
                transition.InitObject(Body, state);
                transition.InitSphere(spheres.Length, spheres, Body.Scale);
                transition.InitPath(cell, from, to);

                var found = transition.FindValidPosition();

                end = transition.SpherePath.CurPos;
                endCell = transition.SpherePath.CurCell;
                hit = transition.CollisionInfo.CollisionNormal;

                return found && !transition.CollisionInfo.CollisionNormalValid;
            }
            finally
            {
                Transition.Release(transition);
                kept.PutBack();
            }
        }

        /// <summary>
        /// The land under a place, which may lie beyond the edge of the landblock it is counted from.
        /// </summary>
        private bool TryFindLand(in WorldPosition place, out float height, out Plane land, out uint cellId)
        {
            height = 0;
            land = default;
            cellId = 0;

            var blocksEast = (int)Math.Floor(place.Frame.Origin.X / WorldPosition.LandblockLength);
            var blocksNorth = (int)Math.Floor(place.Frame.Origin.Y / WorldPosition.LandblockLength);
            var blockX = (int)place.LandblockX + blocksEast;
            var blockY = (int)place.LandblockY + blocksNorth;

            if (blockX < 0 || blockX > 254 || blockY < 0 || blockY > 254)
                return false;

            var x = place.Frame.Origin.X - blocksEast * WorldPosition.LandblockLength;
            var y = place.Frame.Origin.Y - blocksNorth * WorldPosition.LandblockLength;
            var square = Math.Min((int)(x / 24), 7) * 8 + Math.Min((int)(y / 24), 7) + 1;

            cellId = (uint)(blockX << 24 | blockY << 16 | square);

            if (Body.World.GetLandCell(cellId) is not LandCell cell)
                return false;

            var triangle = cell.FindTerrainPoly(new Vector3(x, y, 0));
            if (triangle == null || Math.Abs(triangle.Plane.Normal.Z) < PhysicsGlobals.Epsilon)
                return false;

            land = triangle.Plane;
            height = -(land.Normal.X * x + land.Normal.Y * y + land.D) / land.Normal.Z;

            return true;
        }
    }
}
