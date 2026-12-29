using ACE.DatLoader.Entity;
using System;
using System.Collections.Generic;
using System.Numerics;

using Mag_ACClient.Assets;
using Mag_ACClient.Mods;

namespace Mag_ACClient.UI
{
    /// <summary>
    /// Common interface for full-screen retail UI controllers (Login, Character Select, In-World HUD) rendered by <see cref="UiLayer"/>.
    /// </summary>
    public interface IUiScreen
    {
        bool RetailLayoutsLoaded { get; }
        Action<uint, uint> UiSoundTriggered { get; set; }
        UiElement RootElement => null;
        // What is drawn over the screen outside its tree: dialogs and the help window. A null entry is one not open.
        IEnumerable<UiElement> PopupRoots => Array.Empty<UiElement>();
        UiElement FindElement(uint elementId) => RootElement?.FindById(elementId);
        IReadOnlyList<UiElement> InteractiveElements => Array.Empty<UiElement>();
        void Layout(int width, int height);
        void BuildDrawList(UiDrawList list, Func<uint, (int Width, int Height)> getTextureSize, Func<uint, UiFont> fontResolver = null, Func<ItemIconSpec, uint> iconResolver = null);
        bool HandleMouseDown(int x, int y);
        // The modifier keys held for the mouse button about to be handled.
        ModKeyModifiers CurrentKeyModifiers { get => ModKeyModifiers.None; set { } }
        void HandleMouseUp();
        void HandleMouseMove(int x, int y);
        bool HandleScroll(int x, int y, int delta);
        bool HandleChar(char c);
        bool HandleChatKey(ChatEditKey key, bool extendSelection = false) => false;
        // Any key at all, before it is read as typing or editing.
        bool HandleKeyPress() => false;
        // The screen's help windows, or null where it has none.
        HelpWindow Help => null;
        // F1 on the screens before the world, which have no key bindings.
        void OpenHelp() { }
        string CopySelectedText(bool cut) => null;
        void PasteText(string text) { }
        bool ContainsPoint(int x, int y) => false;

        // The cursor of the element held or under the mouse, when it has one of its own.
        MediaDesc ElementCursor => null;

        // The part of the window the world is drawn in; empty for all of it.
        UiRect WorldView => default;
    }

    /// <summary>
    /// Optional host hooks for screens that stream decoded video frames and raw audio (e.g., pregame intro movies).
    /// </summary>
    public interface IMoviePlaybackScreen
    {
        Func<uint, int, int, byte[], uint> DynamicTextureUploader { get; set; }
        Action<uint> DynamicTextureReleaser { get; set; }
        Func<byte[], ushort, ushort, int, ushort, int> MovieAudioStart { get; set; }
        Action<int> MovieAudioStop { get; set; }
        void StopMoviePlayback();
    }
    public readonly record struct UiRect(int X, int Y, int Width, int Height)
    {
        public int Right => X + Width;
        public int Bottom => Y + Height;
        public bool IsEmpty => Width <= 0 || Height <= 0;

        public bool Contains(int px, int py) => px >= X && px < Right && py >= Y && py < Bottom;

        public UiRect Intersect(UiRect other)
        {
            var x0 = Math.Max(X, other.X);
            var y0 = Math.Max(Y, other.Y);
            var x1 = Math.Min(Right, other.Right);
            var y1 = Math.Min(Bottom, other.Bottom);
            return new UiRect(x0, y0, Math.Max(0, x1 - x0), Math.Max(0, y1 - y0));
        }
    }

    public readonly record struct UiColor(byte R, byte G, byte B, byte A = 255)
    {
        public static UiColor White => new UiColor(255, 255, 255, 255);
        public static UiColor Black => new UiColor(0, 0, 0, 255);
        public static UiColor Transparent => new UiColor(0, 0, 0, 0);

        public Vector4 ToVector4() => new Vector4(R / 255f, G / 255f, B / 255f, A / 255f);

        public UiColor WithAlpha(float alpha) => new UiColor(R, G, B, (byte)Math.Clamp((int)MathF.Round(A * alpha), 0, 255));
    }

    /// <summary>
    /// Retail edge-anchor resolution (UIElement::UpdateForParentSizeChange @ 0x00462640).
    /// </summary>
    public static class UiAnchor
    {
        public static UiRect Resolve(
            int x,
            int y,
            int w,
            int h,
            uint leftEdge,
            uint topEdge,
            uint rightEdge,
            uint bottomEdge,
            int origParentW,
            int origParentH,
            int newParentW,
            int newParentH)
        {
            var (x0, x1) = ResolveAxis(x, w, leftEdge, rightEdge, origParentW, newParentW);
            var (y0, y1) = ResolveAxis(y, h, topEdge, bottomEdge, origParentH, newParentH);
            return new UiRect(x0, y0, Math.Max(0, x1 - x0 + 1), Math.Max(0, y1 - y0 + 1));
        }

        private static (int Start, int End) ResolveAxis(int pos, int size, uint nearEdge, uint farEdge, int origParent, int newParent)
        {
            if (origParent <= 0)
                return (pos, pos + size - 1);

            var origEnd = pos + size - 1;
            var delta = newParent - origParent;

            var start = nearEdge switch
            {
                2 => pos + delta,
                3 => newParent / 2 - size / 2,
                4 => (int)(pos * (float)newParent / origParent),
                _ => pos
            };

            var end = farEdge switch
            {
                1 => origEnd + delta,
                3 => newParent / 2 - 1 + size / 2,
                4 => (int)(origEnd * (float)newParent / origParent),
                _ => origEnd
            };

            return (start, end);
        }
    }

    /// <summary>
    /// One 2D textured or solid quad emitted by the UI tree for the GPU renderer.
    /// </summary>
    public readonly struct UiQuad
    {
        /// <summary>
        /// Portal/highres texture DataID (0x06xxxxxx), or 0 for a solid-color quad.
        /// </summary>
        public uint TextureId { get; init; }
        public UiRect Dest { get; init; }
        public Vector4 Uv { get; init; } // u0, v0, u1, v1
        public UiColor Color { get; init; }
        public UiRect Clip { get; init; }
        /// <summary>
        /// Retail UIRegion BlitMode: 0 = Blit_Normal (opaque SrcCopy), 1 = Blit_3Alpha (RGB blend preserving dst alpha), 2 = Blit_4Alpha (4-channel SrcOver), 3 = RGB Invert (OneMinusDstColor, Zero; retail SurfaceWindow::NotColorBits).
        /// </summary>
        public byte BlitMode { get; init; }
        /// <summary>
        /// When A &gt; 0, replaces exact opaque black (0xFF000000) pixels in the texture with this color (retail SurfaceWindow::ReplaceColor).
        /// </summary>
        public UiColor ReplaceBlackColor { get; init; }
        /// <summary>
        /// When true, <see cref="P0"/>..<see cref="P3"/> specify arbitrary screen-space quad corners (top-left, bottom-left, bottom-right, top-right)
        /// for rotated sprites, affine-transformed tiles, lines, and vector shapes.
        /// </summary>
        public bool HasCustomCorners { get; init; }
        public Vector2 P0 { get; init; }
        public Vector2 P1 { get; init; }
        public Vector2 P2 { get; init; }
        public Vector2 P3 { get; init; }
    }

    /// <summary>
    /// Marks an inline 3D viewport pass inside a <see cref="UiDrawList"/> at exact UI Z-order (retail UIElement_Viewport::DrawSelf).
    /// </summary>
    public readonly record struct UiViewportSlot(int QuadIndex, uint ElementId, UiRect Bounds, UiRect Clip);

    /// <summary>
    /// The quads of one retail UISurface: drawn into a cleared offscreen surface, which is then blended onto the screen.
    /// </summary>
    public readonly record struct UiSurfaceRange(int FirstQuad, int EndQuad, UiRect Bounds, float Opacity);

    public sealed class UiDrawList
    {
        public List<UiQuad> Quads { get; } = new List<UiQuad>();
        public List<UiViewportSlot> Viewports { get; } = new List<UiViewportSlot>();
        public List<UiSurfaceRange> Surfaces { get; } = new List<UiSurfaceRange>();

        internal List<(UiElement Element, UiRect Clip)> DeferredSurfaces { get; } = new List<(UiElement, UiRect)>();
        internal bool InSurface => openSurface.HasValue;

        private UiSurfaceRange? openSurface;
        private readonly List<(uint ElementId, UiRect Bounds, UiRect Clip)> surfaceViewports = new List<(uint, UiRect, UiRect)>();

        public void Clear()
        {
            Quads.Clear();
            Viewports.Clear();
            Surfaces.Clear();
            DeferredSurfaces.Clear();
            surfaceViewports.Clear();
            openSurface = null;
        }

        internal void BeginSurface(UiRect bounds, float opacity) => openSurface = new UiSurfaceRange(Quads.Count, Quads.Count, bounds, opacity);

        internal void EndSurface()
        {
            var surface = openSurface.Value with { EndQuad = Quads.Count };
            openSurface = null;
            if (surface.EndQuad > surface.FirstQuad)
                Surfaces.Add(surface);

            // retail: a viewport is drawn straight onto the screen, over the surface it sits in
            foreach (var (elementId, bounds, clip) in surfaceViewports)
                Viewports.Add(new UiViewportSlot(Quads.Count, elementId, bounds, clip));
            surfaceViewports.Clear();
        }

        public void AddViewport(uint elementId, UiRect bounds, UiRect clip)
        {
            var clipped = bounds.Intersect(clip);
            if (clipped.IsEmpty)
                return;

            if (InSurface)
                surfaceViewports.Add((elementId, bounds, clipped));
            else
                Viewports.Add(new UiViewportSlot(Quads.Count, elementId, bounds, clipped));
        }

        public void AddSolid(UiRect dest, UiColor color, UiRect clip, byte blitMode = 2)
        {
            if (dest.IsEmpty || color.A == 0 || clip.IsEmpty)
                return;

            Quads.Add(new UiQuad { TextureId = 0, Dest = dest, Uv = new Vector4(0f, 0f, 1f, 1f), Color = color, Clip = clip, BlitMode = blitMode });
        }

        public void AddImage(uint textureId, UiRect dest, Vector4 uv, UiColor color, UiRect clip, byte blitMode = 2, UiColor replaceBlackColor = default)
        {
            if (textureId == 0 || dest.IsEmpty || color.A == 0 || clip.IsEmpty)
                return;

            Quads.Add(new UiQuad { TextureId = textureId, Dest = dest, Uv = uv, Color = color, Clip = clip, BlitMode = blitMode, ReplaceBlackColor = replaceBlackColor });
        }

        public void AddTransformedQuad(uint textureId, Vector2 topLeft, Vector2 bottomLeft, Vector2 bottomRight, Vector2 topRight, Vector4 uv, UiColor color, UiRect clip, byte blitMode = 2)
        {
            if (color.A == 0 || clip.IsEmpty)
                return;

            Quads.Add(new UiQuad
            {
                TextureId = textureId,
                Uv = uv,
                Color = color,
                Clip = clip,
                BlitMode = blitMode,
                HasCustomCorners = true,
                P0 = topLeft,
                P1 = bottomLeft,
                P2 = bottomRight,
                P3 = topRight
            });
        }

        public void AddLine(Vector2 a, Vector2 b, float thickness, UiColor color, UiRect clip, byte blitMode = 2)
        {
            if (thickness <= 0f || color.A == 0 || clip.IsEmpty)
                return;

            var delta = b - a;
            var len = delta.Length();
            if (len < 1e-4f)
                return;

            var perp = new Vector2(-delta.Y, delta.X) * (thickness * 0.5f / len);
            AddTransformedQuad(0, a - perp, a + perp, b + perp, b - perp, new Vector4(0f, 0f, 1f, 1f), color, clip, blitMode);
        }

        public void AddRectOutline(UiRect rect, float thickness, UiColor color, UiRect clip, byte blitMode = 2)
        {
            if (rect.IsEmpty || thickness <= 0f || color.A == 0 || clip.IsEmpty)
                return;

            var t = Math.Max(1, (int)MathF.Round(thickness));
            AddSolid(new UiRect(rect.X, rect.Y, rect.Width, Math.Min(t, rect.Height)), color, clip, blitMode);
            AddSolid(new UiRect(rect.X, Math.Max(rect.Y, rect.Bottom - t), rect.Width, Math.Min(t, rect.Height)), color, clip, blitMode);
            var innerH = Math.Max(0, rect.Height - 2 * t);
            if (innerH > 0)
            {
                AddSolid(new UiRect(rect.X, rect.Y + t, Math.Min(t, rect.Width), innerH), color, clip, blitMode);
                AddSolid(new UiRect(Math.Max(rect.X, rect.Right - t), rect.Y + t, Math.Min(t, rect.Width), innerH), color, clip, blitMode);
            }
        }

        public void AddCircle(Vector2 center, float radius, UiColor color, UiRect clip, bool filled = true, float thickness = 1.5f, int segments = 24, byte blitMode = 2)
        {
            if (radius <= 0f || color.A == 0 || clip.IsEmpty)
                return;

            var segs = Math.Clamp(segments, 8, 64);
            var step = MathF.Tau / segs;
            var uv = new Vector4(0f, 0f, 1f, 1f);
            for (var i = 0; i < segs; i++)
            {
                var a0 = i * step;
                var a1 = (i + 1) * step;
                var p0 = new Vector2(center.X + MathF.Cos(a0) * radius, center.Y + MathF.Sin(a0) * radius);
                var p1 = new Vector2(center.X + MathF.Cos(a1) * radius, center.Y + MathF.Sin(a1) * radius);
                if (filled)
                    AddTransformedQuad(0, center, p0, p1, center, uv, color, clip, blitMode);
                else
                    AddLine(p0, p1, thickness, color, clip, blitMode);
            }
        }

        /// <summary>
        /// Draws a native 1:1 image clipped to <paramref name="dest"/>, tiling when the image is smaller than <paramref name="dest"/> (retail UIRegion::DrawSelf).
        /// </summary>
        public void AddNativeTiled(uint textureId, int texWidth, int texHeight, UiRect dest, UiColor color, UiRect clip, int tileOffsetX = 0, int tileOffsetY = 0, byte blitMode = 2)
        {
            if (textureId == 0 || texWidth <= 0 || texHeight <= 0 || dest.IsEmpty || color.A == 0 || clip.IsEmpty)
                return;

            var clipped = dest.Intersect(clip);
            if (clipped.IsEmpty)
                return;

            var offX = ((tileOffsetX % texWidth) + texWidth) % texWidth;
            var offY = ((tileOffsetY % texHeight) + texHeight) % texHeight;
            var startX = dest.X - offX;
            var startY = dest.Y - offY;

            for (var y = startY; y < dest.Bottom; y += texHeight)
            {
                var y0 = Math.Max(y, dest.Y);
                var y1 = Math.Min(y + texHeight, dest.Bottom);
                if (y1 <= y0)
                    continue;
                var v0 = (y0 - y) / (float)texHeight;
                var v1 = (y1 - y) / (float)texHeight;
                for (var x = startX; x < dest.Right; x += texWidth)
                {
                    var x0 = Math.Max(x, dest.X);
                    var x1 = Math.Min(x + texWidth, dest.Right);
                    if (x1 <= x0)
                        continue;
                    var u0 = (x0 - x) / (float)texWidth;
                    var u1 = (x1 - x) / (float)texWidth;
                    var tileRect = new UiRect(x0, y0, x1 - x0, y1 - y0);
                    if (!tileRect.Intersect(clipped).IsEmpty)
                        Quads.Add(new UiQuad { TextureId = textureId, Dest = tileRect, Uv = new Vector4(u0, v0, u1, v1), Color = color, Clip = clipped, BlitMode = blitMode });
                }
            }
        }
    }
}
