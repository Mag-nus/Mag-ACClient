using System;
using System.Collections.Generic;
using System.Numerics;

using Mag_ACClient.Mods;

namespace Mag_ACClient.UI
{
    /// <summary>
    /// Shared <see cref="IModCanvas2D"/> implementation backed by <see cref="UiDrawList"/> and a 2D affine transform stack.
    /// Used by both offscreen <c>ITextureApi.RenderToTarget</c> passes and the native <c>ModCanvas</c> UI widget.
    /// </summary>
    public sealed class ModCanvas2DAdapter : IModCanvas2D
    {
        private readonly UiDrawList drawList;
        private readonly UiRect clip;
        private readonly Func<uint, UiFont> fontResolver;
        private readonly Stack<Matrix3x2> transforms = new Stack<Matrix3x2>();
        private Matrix3x2 currentTransform = Matrix3x2.Identity;
        private bool isIdentity = true;

        public ModCanvas2DAdapter(UiDrawList drawList, UiRect bounds, UiRect clip, Func<uint, UiFont> fontResolver)
        {
            this.drawList = drawList ?? throw new ArgumentNullException(nameof(drawList));
            Bounds = new ModRect(bounds.X, bounds.Y, bounds.Width, bounds.Height);
            this.clip = bounds.Intersect(clip);
            this.fontResolver = fontResolver;
        }

        public ModRect Bounds { get; }

        public void PushTransform(float scale, float rotationRadians, Vector2 translation)
        {
            var m = Matrix3x2.CreateScale(scale) * Matrix3x2.CreateRotation(rotationRadians) * Matrix3x2.CreateTranslation(translation);
            PushTransform(m);
        }

        public void PushTransform(Matrix3x2 matrix)
        {
            transforms.Push(currentTransform);
            currentTransform = matrix * currentTransform;
            isIdentity = currentTransform.IsIdentity;
        }

        public void PopTransform()
        {
            currentTransform = transforms.Count > 0 ? transforms.Pop() : Matrix3x2.Identity;
            isIdentity = currentTransform.IsIdentity;
        }

        public void DrawSolid(ModRect rect, ModColor color)
        {
            if (rect.IsEmpty || color.A == 0 || clip.IsEmpty)
                return;

            var c = ToUiColor(color);
            if (isIdentity)
            {
                drawList.AddSolid(new UiRect(Bounds.X + rect.X, Bounds.Y + rect.Y, rect.Width, rect.Height), c, clip);
                return;
            }

            DrawTransformedRect(0u, rect, new Vector4(0f, 0f, 1f, 1f), c);
        }

        public void DrawRectOutline(ModRect rect, float thickness, ModColor color)
        {
            if (rect.IsEmpty || thickness <= 0f || color.A == 0 || clip.IsEmpty)
                return;

            var c = ToUiColor(color);
            if (isIdentity)
            {
                drawList.AddRectOutline(new UiRect(Bounds.X + rect.X, Bounds.Y + rect.Y, rect.Width, rect.Height), thickness, c, clip);
                return;
            }

            Span<Vector2> corners = stackalloc Vector2[4]
            {
                new Vector2(rect.X, rect.Y),
                new Vector2(rect.Right, rect.Y),
                new Vector2(rect.Right, rect.Bottom),
                new Vector2(rect.X, rect.Bottom)
            };
            DrawPolyline(corners, thickness, color, closed: true);
        }

        public void DrawImage(uint textureId, ModRect dest, ModColor tint, Vector4? uv = null)
        {
            if (textureId == 0 || dest.IsEmpty || tint.A == 0 || clip.IsEmpty)
                return;

            var u = uv ?? new Vector4(0f, 0f, 1f, 1f);
            var c = ToUiColor(tint);
            if (isIdentity)
            {
                drawList.AddImage(textureId, new UiRect(Bounds.X + dest.X, Bounds.Y + dest.Y, dest.Width, dest.Height), u, c, clip);
                return;
            }

            DrawTransformedRect(textureId, dest, u, c);
        }

        public void DrawRotatedImage(uint textureId, Vector2 center, float width, float height, float rotationRadians, ModColor tint, Vector4? uv = null)
        {
            if (textureId == 0 || width <= 0f || height <= 0f || tint.A == 0 || clip.IsEmpty)
                return;

            var u = uv ?? new Vector4(0f, 0f, 1f, 1f);
            var c = ToUiColor(tint);
            var hw = width * 0.5f;
            var hh = height * 0.5f;
            var cos = MathF.Cos(rotationRadians);
            var sin = MathF.Sin(rotationRadians);
            Vector2 LocalRot(float lx, float ly) => TransformPoint(new Vector2(center.X + lx * cos - ly * sin, center.Y + lx * sin + ly * cos));

            drawList.AddTransformedQuad(textureId, LocalRot(-hw, -hh), LocalRot(-hw, hh), LocalRot(hw, hh), LocalRot(hw, -hh), u, c, clip);
        }

        public void DrawLine(Vector2 a, Vector2 b, float thickness, ModColor color)
        {
            if (thickness <= 0f || color.A == 0 || clip.IsEmpty)
                return;

            drawList.AddLine(TransformPoint(a), TransformPoint(b), thickness, ToUiColor(color), clip);
        }

        public void DrawPolyline(ReadOnlySpan<Vector2> points, float thickness, ModColor color, bool closed = false)
        {
            if (points.Length < 2 || thickness <= 0f || color.A == 0 || clip.IsEmpty)
                return;

            var c = ToUiColor(color);
            var prev = TransformPoint(points[0]);
            var first = prev;
            for (var i = 1; i < points.Length; i++)
            {
                var next = TransformPoint(points[i]);
                drawList.AddLine(prev, next, thickness, c, clip);
                prev = next;
            }
            if (closed && points.Length > 2)
                drawList.AddLine(prev, first, thickness, c, clip);
        }

        public void DrawTriangle(Vector2 a, Vector2 b, Vector2 c, ModColor color)
        {
            if (color.A == 0 || clip.IsEmpty)
                return;

            var ta = TransformPoint(a);
            var tb = TransformPoint(b);
            var tc = TransformPoint(c);
            drawList.AddTransformedQuad(0u, ta, tb, tc, tc, new Vector4(0f, 0f, 1f, 1f), ToUiColor(color), clip);
        }

        public void DrawFilledPolygon(ReadOnlySpan<Vector2> points, ModColor color)
        {
            if (points.Length < 3 || color.A == 0 || clip.IsEmpty)
                return;

            var col = ToUiColor(color);
            var uv = new Vector4(0f, 0f, 1f, 1f);
            var p0 = TransformPoint(points[0]);
            for (var i = 1; i + 1 < points.Length; i++)
            {
                var p1 = TransformPoint(points[i]);
                var p2 = TransformPoint(points[i + 1]);
                drawList.AddTransformedQuad(0u, p0, p1, p2, p2, uv, col, clip);
            }
        }

        public void DrawCircle(Vector2 center, float radius, ModColor color, bool filled = true, float thickness = 1.5f, int segments = 24)
        {
            if (radius <= 0f || color.A == 0 || clip.IsEmpty)
                return;

            var c = ToUiColor(color);
            if (isIdentity)
            {
                drawList.AddCircle(new Vector2(Bounds.X + center.X, Bounds.Y + center.Y), radius, c, clip, filled, thickness, segments);
                return;
            }

            var segs = Math.Clamp(segments, 8, 64);
            var step = MathF.Tau / segs;
            var tc = TransformPoint(center);
            var uv = new Vector4(0f, 0f, 1f, 1f);
            for (var i = 0; i < segs; i++)
            {
                var a0 = i * step;
                var a1 = (i + 1) * step;
                var p0 = TransformPoint(new Vector2(center.X + MathF.Cos(a0) * radius, center.Y + MathF.Sin(a0) * radius));
                var p1 = TransformPoint(new Vector2(center.X + MathF.Cos(a1) * radius, center.Y + MathF.Sin(a1) * radius));
                if (filled)
                    drawList.AddTransformedQuad(0u, tc, p0, p1, tc, uv, c, clip);
                else
                    drawList.AddLine(p0, p1, thickness, c, clip);
            }
        }

        public void DrawText(string text, int x, int y, ModColor color, bool outlined = true, uint fontId = 0)
        {
            if (string.IsNullOrEmpty(text) || color.A == 0 || clip.IsEmpty)
                return;

            var font = fontResolver?.Invoke(fontId);
            if (font == null)
                return;

            var pt = TransformPoint(new Vector2(x, y));
            var c = ToUiColor(color);
            UiColor? outline = outlined ? new UiColor(0, 0, 0, color.A) : null;
            font.EmitText(drawList, text, (int)MathF.Round(pt.X), (int)MathF.Round(pt.Y), 0, c, outline, clip, oneLine: true);
        }

        public (int Width, int Height) MeasureText(string text, uint fontId = 0)
        {
            if (string.IsNullOrEmpty(text))
                return (0, 0);

            var font = fontResolver?.Invoke(fontId);
            return font != null ? font.Measure(text, 0, oneLine: true) : (text.Length * 7, 14);
        }

        private Vector2 TransformPoint(Vector2 local)
        {
            var p = isIdentity ? local : Vector2.Transform(local, currentTransform);
            return new Vector2(Bounds.X + p.X, Bounds.Y + p.Y);
        }

        private void DrawTransformedRect(uint texId, ModRect rect, Vector4 uv, UiColor color)
        {
            var p0 = TransformPoint(new Vector2(rect.X, rect.Y));
            var p1 = TransformPoint(new Vector2(rect.X, rect.Bottom));
            var p2 = TransformPoint(new Vector2(rect.Right, rect.Bottom));
            var p3 = TransformPoint(new Vector2(rect.Right, rect.Y));
            drawList.AddTransformedQuad(texId, p0, p1, p2, p3, uv, color, clip);
        }

        public static UiColor ToUiColor(ModColor c) => new UiColor(c.R, c.G, c.B, c.A);
        public static ModColor ToModColor(UiColor c) => new ModColor(c.R, c.G, c.B, c.A);
        public static UiRect ToUiRect(ModRect r) => new UiRect(r.X, r.Y, r.Width, r.Height);
        public static ModRect ToModRect(UiRect r) => new ModRect(r.X, r.Y, r.Width, r.Height);
    }
}
