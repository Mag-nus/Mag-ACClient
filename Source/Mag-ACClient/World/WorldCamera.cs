using System;
using System.Numerics;

namespace Mag_ACClient.World
{
    /// <summary>
    /// Where the world is seen from. East is +X, north is +Y and up is +Z, in metres, as the server gives places.
    /// </summary>
    internal struct WorldCamera
    {
        public Vector3 Eye;
        public Vector3 Target;

        /// <summary>
        /// The angle seen from top to bottom, in degrees.
        /// </summary>
        public float FieldOfView;

        public float Near;
        public float Far;

        /// <summary>
        /// Takes a place in the world to where it is drawn: across and up from -1 to 1 once divided by the fourth number.
        /// </summary>
        /// <param name="aspect">The view's width over its height.</param>
        public readonly Matrix4x4 ViewProjection(float aspect)
        {
            var view = Matrix4x4.CreateLookAt(Eye, Target, Vector3.UnitZ);
            var projection = Matrix4x4.CreatePerspectiveFieldOfView(FieldOfView * MathF.PI / 180, aspect, Near, Far);

            return view * projection;
        }

        /// <summary>
        /// Where a place in the world is on a view of the given size, with 0, 0 at the top left.
        /// </summary>
        /// <returns>False if the place is behind the camera or beyond what it sees.</returns>
        public readonly bool TryProject(Vector3 place, float width, float height, out float x, out float y)
        {
            var clip = Vector4.Transform(new Vector4(place, 1), ViewProjection(width / height));

            x = 0;
            y = 0;

            if (clip.W <= Near || clip.Z > clip.W)
                return false;

            x = (clip.X / clip.W * 0.5f + 0.5f) * width;
            y = (0.5f - clip.Y / clip.W * 0.5f) * height;

            return true;
        }
    }
}
