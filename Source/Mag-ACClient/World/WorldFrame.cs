using System;
using System.Collections.Generic;

using Mag_ACClient.Rendering;

namespace Mag_ACClient.World
{
    /// <summary>
    /// What the world view shows in one frame, for the renderer to draw. Nothing here touches the graphics card.
    /// </summary>
    internal sealed class WorldFrame
    {
        public WorldCamera Camera;

        /// <summary>
        /// The color behind everything, which the distance fades into.
        /// </summary>
        public Color Sky;

        /// <summary>
        /// Where the fading starts and where nothing is left, in metres from the camera.
        /// </summary>
        public float FogStart;
        public float FogEnd;

        public List<WorldTile> Tiles { get; } = new List<WorldTile>();

        public List<WorldMarker> Markers { get; } = new List<WorldMarker>();
    }
}
