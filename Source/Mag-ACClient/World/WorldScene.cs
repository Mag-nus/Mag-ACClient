using System;
using System.Collections.Generic;
using System.Numerics;

using ACE.Entity;
using ACE.Entity.Enum;
using Mag_ACClient.Core;
using Mag_ACClient.Core.Movement;

namespace Mag_ACClient.World
{
    /// <summary>
    /// Works out what the world view shows each frame: the ground around the character, a post for each object the server has described, and
    /// the objects' names. The camera follows behind the character.
    /// It draws nothing itself: <see cref="Frame"/> is for the renderer, and <see cref="Labels"/> for whoever writes over the view.
    /// </summary>
    internal sealed class WorldScene
    {
        private const float LandblockLength = WorldPosition.LandblockLength;

        // How many landblocks of ground are drawn each way from the character's own.
        private const int LandblocksAround = 2;

        // Each landblock's ground is read from the dat file once: this many a frame at most, so that a frame stays short.
        private const int GroundLoadsPerFrame = 3;

        // The ground of this many landblocks is kept, and then what is far away is let go.
        private const int MostGroundKept = 120;

        // The size drawn for an object the dat files give none, in metres.
        private const float DefaultRadius = 0.3f;
        private const float DefaultHeight = 1.0f;

        private const float LabelRange = 60;
        private const int MostLabels = 40;

        private const float NearestCamera = 2;
        private const float FarthestCamera = 60;

        // How far the camera looks down on the character, in radians.
        private const float CameraPitch = 0.35f;

        private static readonly (int X, int Y)[] Around = ListAround();

        private readonly Dictionary<uint, WorldMesh> ground = new Dictionary<uint, WorldMesh>();
        private readonly List<SceneBody> bodies = new List<SceneBody>();

        public WorldFrame Frame { get; } = new WorldFrame { Sky = WorldPalette.Sky };

        /// <summary>
        /// The names to write over the view, the farthest first.
        /// </summary>
        public List<WorldLabel> Labels { get; } = new List<WorldLabel>();

        /// <summary>
        /// Whether the character is inside a building or a dungeon, where only the objects are shown.
        /// </summary>
        public bool IsIndoors { get; private set; }

        /// <summary>
        /// How far behind the character the camera is, in metres.
        /// </summary>
        public float CameraDistance { get; private set; } = 9;

        /// <summary>
        /// Moves the camera nearer the character, or with less than 0 farther away.
        /// </summary>
        public void Zoom(float notches)
        {
            CameraDistance = Math.Clamp(CameraDistance * MathF.Pow(0.85f, notches), NearestCamera, FarthestCamera);
        }

        /// <summary>
        /// Fills <see cref="Frame"/> and <see cref="Labels"/> for a view of the given size.
        /// </summary>
        /// <returns>False until the server has said where the character is: there is nothing to show before that.</returns>
        public bool Update(GameClient client, float width, float height)
        {
            Frame.Tiles.Clear();
            Frame.Markers.Clear();
            Labels.Clear();
            bodies.Clear();

            client.Motion.ReadBodies(bodies);

            // Without the dat files nothing moves here, and the object table has where the server last put each.
            if (!client.Motion.IsAvailable)
                AddFromTable(client.Objects);

            var playerId = client.Objects.PlayerId;
            SceneBody? found = null;

            foreach (var body in bodies)
            {
                if (body.Id == playerId)
                    found = body;
            }

            if (found == null || width <= 0 || height <= 0)
                return false;

            var self = found.Value;
            var own = self.Position;
            IsIndoors = own.IsIndoors;
            var place = ToScene(own, own);

            PlaceCamera(self, place);

            if (client.Motion.IsAvailable && !own.IsIndoors)
                AddGround(client.Motion, own);

            foreach (var body in bodies)
            {
                var at = ToScene(body.Position, own);
                var away = Vector3.Distance(at, place);

                if (away > Frame.FogEnd)
                    continue;

                client.Objects.TryGet(body.Id, out var known);

                // What the server says isn't to be seen isn't shown.
                if (known != null && (known.State & (PhysicsState.NoDraw | PhysicsState.Hidden)) != 0)
                    continue;

                var isSelf = body.Id == playerId;
                var color = isSelf ? WorldPalette.Self : WorldPalette.Of(known == null ? ObjectClass.Unknown : ObjectClasses.Of(known));
                var radius = body.Radius > 0 ? body.Radius : DefaultRadius;
                var tall = body.Height > 0 ? body.Height : DefaultHeight;
                var facing = Vector3.Transform(Vector3.UnitY, body.Position.Frame.Orientation);

                Frame.Markers.Add(new WorldMarker(at, radius, tall, MathF.Atan2(-facing.X, facing.Y), color));

                if (isSelf || away > LabelRange || string.IsNullOrEmpty(known?.Name))
                    continue;

                if (Frame.Camera.TryProject(at + new Vector3(0, 0, tall + 0.25f), width, height, out var x, out var y))
                    Labels.Add(new WorldLabel(x, y, known.Name, WorldPalette.Label, away));
            }

            // The nearest names are written last, over the others, and the farthest go first when there are too many.
            Labels.Sort((a, b) => b.Distance.CompareTo(a.Distance));

            if (Labels.Count > MostLabels)
                Labels.RemoveRange(0, Labels.Count - MostLabels);

            return true;
        }

        /// <summary>
        /// Lets go of the ground that was read, for when the character leaves the world.
        /// </summary>
        public void Reset()
        {
            ground.Clear();
            Frame.Tiles.Clear();
            Frame.Markers.Clear();
            Labels.Clear();
        }

        private void PlaceCamera(SceneBody self, Vector3 place)
        {
            var facing = Vector3.Transform(Vector3.UnitY, self.Position.Frame.Orientation);
            facing.Z = 0;
            facing = facing.LengthSquared() < 1e-6f ? Vector3.UnitY : Vector3.Normalize(facing);

            var tall = self.Height > 0 ? self.Height : DefaultHeight;
            var target = place + new Vector3(0, 0, tall * 0.9f);
            var far = (LandblocksAround + 0.5f) * LandblockLength;

            Frame.Camera = new WorldCamera
            {
                Target = target,
                Eye = target - facing * (CameraDistance * MathF.Cos(CameraPitch)) + Vector3.UnitZ * (CameraDistance * MathF.Sin(CameraPitch)),
                FieldOfView = 60,
                Near = 0.25f,
                Far = far,
            };
            Frame.FogStart = far * 0.55f;
            Frame.FogEnd = far * 0.98f;
        }

        private void AddGround(Motion motion, WorldPosition own)
        {
            var loads = 0;

            foreach (var (stepX, stepY) in Around)
            {
                var x = (int)own.LandblockX + stepX;
                var y = (int)own.LandblockY + stepY;

                // The world is 255 landblocks each way.
                if (x < 0 || x > 254 || y < 0 || y > 254)
                    continue;

                var number = (uint)(x << 8 | y);

                if (!ground.TryGetValue(number, out var mesh))
                {
                    if (loads >= GroundLoadsPerFrame)
                        continue;

                    loads++;

                    // Null is kept too, for a landblock the dat file doesn't have.
                    var patch = motion.ReadTerrain(number);
                    mesh = patch == null ? null : TerrainMesh.Build(patch);
                    ground[number] = mesh;
                }

                if (mesh != null)
                    Frame.Tiles.Add(new WorldTile(mesh, new Vector3(stepX * LandblockLength, stepY * LandblockLength, 0)));
            }

            if (ground.Count > MostGroundKept)
                ForgetFarGround(own);
        }

        private void ForgetFarGround(WorldPosition own)
        {
            var far = new List<uint>();

            foreach (var number in ground.Keys)
            {
                if (Math.Abs((int)(number >> 8) - (int)own.LandblockX) > LandblocksAround + 1 || Math.Abs((int)(number & 0xFF) - (int)own.LandblockY) > LandblocksAround + 1)
                    far.Add(number);
            }

            foreach (var number in far)
                ground.Remove(number);
        }

        private void AddFromTable(ObjectTable table)
        {
            foreach (var known in table.ToArray())
            {
                if (known.Position.IsInWorld && known.ContainerId == 0 && known.WielderId == 0 && known.ParentId == 0)
                    bodies.Add(new SceneBody(known.Id, known.Position, 0, 0));
            }
        }

        // A place in the view's own coordinates: metres from the south-west corner of the landblock the character is in.
        // Keeping them near 0 keeps them exact, where the world's own run to tens of thousands.
        private static Vector3 ToScene(in WorldPosition place, in WorldPosition origin)
        {
            return new Vector3(
                ((int)place.LandblockX - (int)origin.LandblockX) * LandblockLength + place.Frame.Origin.X,
                ((int)place.LandblockY - (int)origin.LandblockY) * LandblockLength + place.Frame.Origin.Y,
                place.Frame.Origin.Z);
        }

        // The landblocks around the character's own, the nearest first, so that the ground underfoot is read before the horizon.
        private static (int X, int Y)[] ListAround()
        {
            var around = new List<(int X, int Y)>();

            for (var x = -LandblocksAround; x <= LandblocksAround; x++)
            {
                for (var y = -LandblocksAround; y <= LandblocksAround; y++)
                    around.Add((x, y));
            }

            around.Sort((a, b) => (a.X * a.X + a.Y * a.Y).CompareTo(b.X * b.X + b.Y * b.Y));

            return around.ToArray();
        }
    }
}
