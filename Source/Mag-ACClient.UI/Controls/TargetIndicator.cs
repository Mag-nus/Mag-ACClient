using System;
using System.Numerics;

namespace Mag_ACClient.UI
{
    /// <summary>
    /// Projected screen-space state for the retail Vivid Targeting Indicator (0x2100000F / 0x06004C40..0x06004C4B).
    /// </summary>
    public readonly record struct TargetIndicatorState(
        bool Visible,
        bool OnScreen,
        int MinX,
        int MinY,
        int MaxX,
        int MaxY,
        float OffscreenAngleDegrees,
        UiColor Tint);

    /// <summary>
    /// Computes and emits the retail Vivid Targeting Indicator: four 12x12 corner brackets on screen,
    /// or one of eight 24x24 directional edge arrows off screen, tinted by target radar color.
    /// </summary>
    public static class TargetIndicator
    {
        // The images the dat lists for the indicator: the four corners, then the arrows NW, N, NE, W, E, SW, S, SE.
        private const uint ImageEnumCategory = 0x10000009u;

        public static uint CornerNwTextureId => UiElement.ResolveUiAssetDid(1u, ImageEnumCategory);
        public static uint CornerNeTextureId => UiElement.ResolveUiAssetDid(2u, ImageEnumCategory);
        public static uint CornerSwTextureId => UiElement.ResolveUiAssetDid(3u, ImageEnumCategory);
        public static uint CornerSeTextureId => UiElement.ResolveUiAssetDid(4u, ImageEnumCategory);
        public static uint ArrowNwTextureId => UiElement.ResolveUiAssetDid(5u, ImageEnumCategory);
        public static uint ArrowNTextureId => UiElement.ResolveUiAssetDid(6u, ImageEnumCategory);
        public static uint ArrowNeTextureId => UiElement.ResolveUiAssetDid(7u, ImageEnumCategory);
        public static uint ArrowWTextureId => UiElement.ResolveUiAssetDid(8u, ImageEnumCategory);
        public static uint ArrowETextureId => UiElement.ResolveUiAssetDid(9u, ImageEnumCategory);
        public static uint ArrowSwTextureId => UiElement.ResolveUiAssetDid(10u, ImageEnumCategory);
        public static uint ArrowSTextureId => UiElement.ResolveUiAssetDid(11u, ImageEnumCategory);
        public static uint ArrowSeTextureId => UiElement.ResolveUiAssetDid(12u, ImageEnumCategory);

        private static int? cornerSize;
        private static int? arrowSize;

        // retail: the brackets and arrows are drawn at the size of their dat elements
        public static int CornerSize => (cornerSize ??= ElementWidth(0x10000039u)) ?? 0;
        public static int ArrowSize => (arrowSize ??= ElementWidth(0x10000045u)) ?? 0;
        public const int EdgeInset = 8;

        private static int? ElementWidth(uint elementId) =>
            UiElement.FromLayoutChild(ACE.DatLoader.DatManager.PortalDat?.GetDidByEnum(0x10000010u, 5) ?? 0, elementId)?.AuthoredWidth;

        /// <summary>
        /// Projects a world-space selection sphere onto the viewport, producing either an onscreen bounding rectangle or an offscreen clockwise bearing from screen-up.
        /// </summary>
        public static TargetIndicatorState Project(
            Vector3 worldCenter,
            float worldRadius,
            in Matrix4x4 view,
            in Matrix4x4 projection,
            int viewportW,
            int viewportH,
            UiColor tint)
        {
            if (viewportW < CornerSize + EdgeInset * 2 || viewportH < CornerSize + EdgeInset * 2 || worldRadius <= 0f)
                return default;

            var viewPos = Vector3.Transform(worldCenter, view);
            // OpenGL / System.Numerics CreateLookAt looks down -Z in view space.
            var depth = -viewPos.Z;
            var viewProj = view * projection;

            if (depth > 0.1f)
            {
                var clipCenter = Vector4.Transform(new Vector4(worldCenter, 1f), viewProj);
                if (clipCenter.W > 1e-4f)
                {
                    var ndcX = clipCenter.X / clipCenter.W;
                    var ndcY = clipCenter.Y / clipCenter.W;
                    var reachX = MathF.Abs(worldRadius * projection.M11 / depth);
                    var reachY = MathF.Abs(worldRadius * projection.M22 / depth);
                    // retail: a target is on screen while its selection sphere touches the view, with the brackets kept inside the edges
                    if (MathF.Abs(ndcX) <= 1f + reachX && MathF.Abs(ndcY) <= 1f + reachY)
                    {
                        var halfScreenW = reachX * (viewportW * 0.5f);
                        var halfScreenH = reachY * (viewportH * 0.5f);
                        var cx = (ndcX * 0.5f + 0.5f) * viewportW;
                        var cy = (0.5f - ndcY * 0.5f) * viewportH;

                        var maxAllowedX = viewportW - EdgeInset;
                        var maxAllowedY = viewportH - EdgeInset;
                        // Retail VividTargetIndicator::Update shifts corners outward by CornerSize with a two-corner min span so corners never collide.
                        var minSpan = CornerSize * 2;
                        var minX = Math.Clamp((int)MathF.Floor(cx - halfScreenW) - CornerSize, EdgeInset, Math.Max(EdgeInset, maxAllowedX - minSpan));
                        var minY = Math.Clamp((int)MathF.Floor(cy - halfScreenH) - CornerSize, EdgeInset, Math.Max(EdgeInset, maxAllowedY - minSpan));
                        var maxX = Math.Clamp((int)MathF.Ceiling(cx + halfScreenW) + CornerSize, Math.Min(maxAllowedX, minX + minSpan), maxAllowedX);
                        var maxY = Math.Clamp((int)MathF.Ceiling(cy + halfScreenH) + CornerSize, Math.Min(maxAllowedY, minY + minSpan), maxAllowedY);

                        return new TargetIndicatorState(true, true, minX, minY, maxX, maxY, 0f, tint);
                    }
                }
            }

            // Retail SmartBox::GetObjectBoundingBox (0x452E60): behind-camera targets zero vertical offset, snapping strictly East (90 deg) or West (270 deg).
            float angleDeg;
            if (depth <= 0f)
                angleDeg = viewPos.X < 0f ? 270f : 90f;
            else
            {
                var sx = viewPos.X;
                var sy = viewPos.Y;
                if (sx * sx + sy * sy < 1e-8f)
                    sy = -1f;
                angleDeg = MathF.Atan2(sx, sy) * (180f / MathF.PI);
                if (angleDeg < 0f)
                    angleDeg += 360f;
            }

            return new TargetIndicatorState(true, false, 0, 0, 0, 0, angleDeg, tint);
        }

        /// <summary>
        /// Retail arrow texture selection at clockwise boundaries 23, 68, 113, 158, 203, 248, 293, 338 degrees.
        /// </summary>
        public static uint SelectArrowTexture(float clockwiseDegreesFromUp)
        {
            var deg = ((clockwiseDegreesFromUp % 360f) + 360f) % 360f;
            if (deg < 23f || deg >= 338f)
                return ArrowNTextureId;
            if (deg < 68f)
                return ArrowNeTextureId;
            if (deg < 113f)
                return ArrowETextureId;
            if (deg < 158f)
                return ArrowSeTextureId;
            if (deg < 203f)
                return ArrowSTextureId;
            if (deg < 248f)
                return ArrowSwTextureId;
            if (deg < 293f)
                return ArrowWTextureId;
            return ArrowNwTextureId;
        }

        /// <summary>
        /// Retail edge projection at 45, 135, 225, 315 degrees with 8-pixel inset clamping.
        /// </summary>
        public static (int X, int Y) ComputeOffscreenArrowPosition(float clockwiseDegreesFromUp, int viewportW, int viewportH)
        {
            var deg = ((clockwiseDegreesFromUp % 360f) + 360f) % 360f;
            var rad = deg * (MathF.PI / 180f);
            var halfW = viewportW * 0.5f;
            var halfH = viewportH * 0.5f;
            float x;
            float y;

            if (deg < 45f || deg >= 315f)
            {
                // Top edge
                y = EdgeInset;
                x = halfW + halfH * MathF.Tan(rad) - ArrowSize * 0.5f;
            }
            else if (deg < 135f)
            {
                // Right edge
                x = viewportW - EdgeInset - ArrowSize;
                y = halfH - halfW / MathF.Tan(rad) - ArrowSize * 0.5f;
            }
            else if (deg < 225f)
            {
                // Bottom edge
                y = viewportH - EdgeInset - ArrowSize;
                x = halfW - halfH * MathF.Tan(rad) - ArrowSize * 0.5f;
            }
            else
            {
                // Left edge
                x = EdgeInset;
                y = halfH + halfW / MathF.Tan(rad) - ArrowSize * 0.5f;
            }

            var ix = Math.Clamp((int)MathF.Floor(x), EdgeInset, Math.Max(EdgeInset, viewportW - EdgeInset - ArrowSize));
            var iy = Math.Clamp((int)MathF.Floor(y), EdgeInset, Math.Max(EdgeInset, viewportH - EdgeInset - ArrowSize));
            return (ix, iy);
        }

        /// <summary>
        /// Appends the indicator quads, placed and clipped inside the 3D view, to <paramref name="list"/> before any HUD panels so windows paint cleanly over it.
        /// </summary>
        public static void Emit(UiDrawList list, in TargetIndicatorState state, UiRect view)
        {
            if (!state.Visible || view.Width <= 0 || view.Height <= 0)
                return;
            var fullUv = new Vector4(0f, 0f, 1f, 1f);
            // retail: VividTargetIndicator::CopyImage colorizes, hue and saturation from the radar colour and brightness from the grey art
            var peak = Math.Max(1, (int)Math.Max(state.Tint.R, Math.Max(state.Tint.G, state.Tint.B)));
            var tint = new UiColor((byte)(state.Tint.R * 255 / peak), (byte)(state.Tint.G * 255 / peak), (byte)(state.Tint.B * 255 / peak), state.Tint.A);
            if (state.OnScreen)
            {
                list.AddImage(CornerNwTextureId, new UiRect(view.X + state.MinX, view.Y + state.MinY, CornerSize, CornerSize), fullUv, tint, view);
                list.AddImage(CornerNeTextureId, new UiRect(view.X + state.MaxX - CornerSize, view.Y + state.MinY, CornerSize, CornerSize), fullUv, tint, view);
                list.AddImage(CornerSwTextureId, new UiRect(view.X + state.MinX, view.Y + state.MaxY - CornerSize, CornerSize, CornerSize), fullUv, tint, view);
                list.AddImage(CornerSeTextureId, new UiRect(view.X + state.MaxX - CornerSize, view.Y + state.MaxY - CornerSize, CornerSize, CornerSize), fullUv, tint, view);
                return;
            }

            var tex = SelectArrowTexture(state.OffscreenAngleDegrees);
            var (ax, ay) = ComputeOffscreenArrowPosition(state.OffscreenAngleDegrees, view.Width, view.Height);
            list.AddImage(tex, new UiRect(view.X + ax, view.Y + ay, ArrowSize, ArrowSize), fullUv, tint, view);
        }
    }
}
