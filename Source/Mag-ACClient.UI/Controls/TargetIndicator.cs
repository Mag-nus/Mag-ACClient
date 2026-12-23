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
    /// Computes and emits the retail Vivid Targeting Indicator: four 12x12 corner brackets (0x06004C40..43) on screen,
    /// or one of eight 24x24 directional edge arrows (0x06004C44..4B) off screen, tinted by target radar color.
    /// </summary>
    public static class TargetIndicator
    {
        public const uint CornerNwTextureId = 0x06004C40u;
        public const uint CornerNeTextureId = 0x06004C41u;
        public const uint CornerSwTextureId = 0x06004C42u;
        public const uint CornerSeTextureId = 0x06004C43u;

        // Retail mapper 0x2500000D arrow order: NW, N, NE, W, E, SW, S, SE.
        public const uint ArrowNwTextureId = 0x06004C44u;
        public const uint ArrowNTextureId = 0x06004C45u;
        public const uint ArrowNeTextureId = 0x06004C46u;
        public const uint ArrowWTextureId = 0x06004C47u;
        public const uint ArrowETextureId = 0x06004C48u;
        public const uint ArrowSwTextureId = 0x06004C49u;
        public const uint ArrowSTextureId = 0x06004C4Au;
        public const uint ArrowSeTextureId = 0x06004C4Bu;

        public const int CornerSize = 12;
        public const int ArrowSize = 24;
        public const int EdgeInset = 8;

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
                        // Retail VividTargetIndicator::Update shifts corners outward by CornerSize (12px) with 24px min span so corners never collide.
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
        /// Appends the indicator quads to <paramref name="list"/> before any HUD panels so windows paint cleanly over it.
        /// </summary>
        public static void Emit(UiDrawList list, in TargetIndicatorState state, int viewportW, int viewportH)
        {
            if (!state.Visible || viewportW <= 0 || viewportH <= 0)
                return;

            var clip = new UiRect(0, 0, viewportW, viewportH);
            var fullUv = new Vector4(0f, 0f, 1f, 1f);
            if (state.OnScreen)
            {
                list.AddImage(CornerNwTextureId, new UiRect(state.MinX, state.MinY, CornerSize, CornerSize), fullUv, state.Tint, clip);
                list.AddImage(CornerNeTextureId, new UiRect(state.MaxX - CornerSize, state.MinY, CornerSize, CornerSize), fullUv, state.Tint, clip);
                list.AddImage(CornerSwTextureId, new UiRect(state.MinX, state.MaxY - CornerSize, CornerSize, CornerSize), fullUv, state.Tint, clip);
                list.AddImage(CornerSeTextureId, new UiRect(state.MaxX - CornerSize, state.MaxY - CornerSize, CornerSize, CornerSize), fullUv, state.Tint, clip);
                return;
            }

            var tex = SelectArrowTexture(state.OffscreenAngleDegrees);
            var (ax, ay) = ComputeOffscreenArrowPosition(state.OffscreenAngleDegrees, viewportW, viewportH);
            list.AddImage(tex, new UiRect(ax, ay, ArrowSize, ArrowSize), fullUv, state.Tint, clip);
        }
    }
}
