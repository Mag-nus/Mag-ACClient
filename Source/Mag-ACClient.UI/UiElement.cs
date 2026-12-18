using System;
using System.Collections.Generic;
using System.Linq;

using ACE.DatLoader;
using ACE.DatLoader.Entity;
using ACE.DatLoader.FileTypes;
using ACE.Entity.Enum;

namespace Mag_ACClient.UI
{
    /// <summary>
    /// One UI widget/region in the retail layout tree: resolves edge anchors, z-order (lower ZLevel = frontmost), media images, text, and mouse/drag/click events.
    /// </summary>
    public sealed class UiElement
    {
        public uint ElementId { get; set; }
        public uint Type { get; set; }
        public uint UiReadOrder { get; set; }
        public int AuthoredX { get; set; }
        public int AuthoredY { get; set; }
        public int AuthoredWidth { get; set; }
        public int AuthoredHeight { get; set; }
        public int ZLevel { get; set; }
        public uint LeftEdge { get; set; }
        public uint TopEdge { get; set; }
        public uint RightEdge { get; set; }
        public uint BottomEdge { get; set; }

        public bool Visible { get; set; } = true;
        public bool Enabled { get; set; } = true;
        public bool ClipChildren { get; set; }
        public bool Draggable { get; set; }
        public float Alpha { get; set; } = 1f;
        public float FillFraction { get; set; } = 1f;
        public uint StateId { get; set; }
        public uint ImageTextureId { get; set; }
        public uint ImageDrawMode { get; set; }
        public UiColor BackgroundColor { get; set; } = UiColor.Transparent;
        public UiColor BorderColor { get; set; } = UiColor.Transparent;
        public string Text { get; set; }
        public uint FontId { get; set; } = 0x40000000u;
        public UiColor TextColor { get; set; } = UiColor.White;
        public UiColor? TextOutlineColor { get; set; } = UiColor.Black;
        public int TextPaddingX { get; set; } = 2;
        public int TextPaddingY { get; set; } = 1;

        public UiRect Bounds { get; private set; }
        public UiElement Parent { get; private set; }
        public List<UiElement> Children { get; } = new List<UiElement>();

        public Action<UiElement> Clicked { get; set; }
        public Action<UiElement, int> Scrolled { get; set; }
        public Action<UiElement, UiDrawList, UiRect> CustomDraw { get; set; }

        public void AddChild(UiElement child)
        {
            child.Parent = this;
            Children.Add(child);
        }

        public UiElement FindById(uint elementId)
        {
            if (ElementId == elementId)
                return this;

            foreach (var child in Children)
            {
                var found = child.FindById(elementId);
                if (found != null)
                    return found;
            }
            return null;
        }

        /// <summary>
        /// Builds a <see cref="UiElement"/> tree from a retail <see cref="LayoutDesc"/> (0x21xxxxxx) in <see cref="DatManager.LanguageDat"/>.
        /// </summary>
        public static UiElement FromLayout(uint layoutId, out int designWidth, out int designHeight)
        {
            designWidth = 800;
            designHeight = 600;
            if (DatManager.LanguageDat == null || !DatManager.LanguageDat.AllFiles.ContainsKey(layoutId))
                return null;

            var layout = DatManager.LanguageDat.ReadFromDat<LayoutDesc>(layoutId);
            designWidth = layout.DisplayWidth > 0 ? layout.DisplayWidth : 800;
            designHeight = layout.DisplayHeight > 0 ? layout.DisplayHeight : 600;

            var root = new UiElement
            {
                ElementId = layoutId,
                AuthoredWidth = designWidth,
                AuthoredHeight = designHeight,
                RightEdge = 1,
                BottomEdge = 1
            };

            foreach (var desc in layout.Elements.Values.OrderBy(e => e.UiReadOrder))
                root.AddChild(FromElementDesc(desc, layout, 0));

            return root;
        }

        /// <summary>
        /// Loads a specific top-level element from a retail <see cref="LayoutDesc"/> (0x21xxxxxx), or the first element if <paramref name="rootElementId"/> is 0.
        /// </summary>
        public static UiElement FromLayoutElement(uint layoutId, uint rootElementId = 0)
        {
            if (DatManager.LanguageDat == null || !DatManager.LanguageDat.AllFiles.ContainsKey(layoutId))
                return null;

            var layout = DatManager.LanguageDat.ReadFromDat<LayoutDesc>(layoutId);
            ElementDesc desc = null;
            if (rootElementId != 0)
                layout.Elements.TryGetValue(rootElementId, out desc);
            desc ??= layout.Elements.Values.OrderBy(e => e.UiReadOrder).FirstOrDefault();
            return desc != null ? FromElementDesc(desc, layout, 0) : null;
        }

        public static UiElement FromElementDesc(ElementDesc desc, LayoutDesc currentLayout = null, int depth = 0)
        {
            UiElement el = null;
            if (desc.BaseElement != 0 && depth < 8)
            {
                var baseLayout = desc.BaseLayout != 0 && DatManager.LanguageDat != null && DatManager.LanguageDat.AllFiles.ContainsKey(desc.BaseLayout)
                    ? DatManager.LanguageDat.ReadFromDat<LayoutDesc>(desc.BaseLayout)
                    : currentLayout;
                if (baseLayout != null && baseLayout.Elements.TryGetValue(desc.BaseElement, out var baseDesc))
                    el = FromElementDesc(baseDesc, baseLayout, depth + 1);
            }

            var isFresh = el == null;
            el ??= new UiElement();
            var flags = desc.UiIncorporationFlags;

            el.ElementId = desc.ElementId != 0 ? desc.ElementId : el.ElementId;
            el.UiReadOrder = desc.UiReadOrder;
            if (desc.Type != 0 || isFresh)
                el.Type = desc.Type;
            if (desc.DefaultState != 0 || isFresh)
                el.StateId = desc.DefaultState;

            // Retail auto-hides inherited scrollbars (type 11 with BaseElement != 0) until content overflows.
            if (el.Type == 11 && desc.BaseElement != 0)
                el.Visible = false;

            // Retail ElementDesc coordinates and ZLevel are signed int32 (-1 = frontmost), gated by UiIncorporationFlags.
            if (isFresh || (flags & IncorporationFlags.X) != 0)
                el.AuthoredX = unchecked((int)desc.X);
            if (isFresh || (flags & IncorporationFlags.Y) != 0)
                el.AuthoredY = unchecked((int)desc.Y);
            if (isFresh || (flags & IncorporationFlags.Width) != 0)
                el.AuthoredWidth = unchecked((int)desc.Width);
            if (isFresh || (flags & IncorporationFlags.Height) != 0)
                el.AuthoredHeight = unchecked((int)desc.Height);
            if (isFresh || (flags & IncorporationFlags.ZLevel) != 0)
                el.ZLevel = unchecked((int)desc.ZLevel);

            if (isFresh || desc.LeftEdge != 0)
                el.LeftEdge = desc.LeftEdge;
            if (isFresh || desc.TopEdge != 0)
                el.TopEdge = desc.TopEdge;
            if (isFresh || desc.RightEdge != 0)
                el.RightEdge = desc.RightEdge;
            if (isFresh || desc.BottomEdge != 0)
                el.BottomEdge = desc.BottomEdge;

            ApplyStateMediaAndProperties(el, desc);
            if (el.StateId != 0 && desc.States.TryGetValue(el.StateId, out var defState))
                ApplyStateMediaAndProperties(el, defState);
            else if (desc.States.TryGetValue(1u, out var normalState))
                ApplyStateMediaAndProperties(el, normalState);

            foreach (var childDesc in desc.Children.Values.OrderBy(c => c.UiReadOrder))
            {
                var existing = el.Children.FirstOrDefault(c => c.ElementId == childDesc.ElementId && childDesc.ElementId != 0);
                if (existing != null)
                {
                    var merged = MergeChildDesc(existing, childDesc, currentLayout, depth + 1);
                    var idx = el.Children.IndexOf(existing);
                    el.Children[idx] = merged;
                }
                else
                    el.AddChild(FromElementDesc(childDesc, currentLayout, depth + 1));
            }

            return el;
        }

        private static UiElement MergeChildDesc(UiElement existing, ElementDesc overrideDesc, LayoutDesc currentLayout, int depth)
        {
            if (overrideDesc.BaseElement != 0)
                return FromElementDesc(overrideDesc, currentLayout, depth);

            var flags = overrideDesc.UiIncorporationFlags;
            if ((flags & IncorporationFlags.X) != 0)
                existing.AuthoredX = unchecked((int)overrideDesc.X);
            if ((flags & IncorporationFlags.Y) != 0)
                existing.AuthoredY = unchecked((int)overrideDesc.Y);
            if ((flags & IncorporationFlags.Width) != 0)
                existing.AuthoredWidth = unchecked((int)overrideDesc.Width);
            if ((flags & IncorporationFlags.Height) != 0)
                existing.AuthoredHeight = unchecked((int)overrideDesc.Height);
            if ((flags & IncorporationFlags.ZLevel) != 0)
                existing.ZLevel = unchecked((int)overrideDesc.ZLevel);
            if (overrideDesc.DefaultState != 0)
                existing.StateId = overrideDesc.DefaultState;

            ApplyStateMediaAndProperties(existing, overrideDesc);
            if (existing.StateId != 0 && overrideDesc.States.TryGetValue(existing.StateId, out var st))
                ApplyStateMediaAndProperties(existing, st);
            else if (overrideDesc.States.TryGetValue(1u, out var norm))
                ApplyStateMediaAndProperties(existing, norm);

            return existing;
        }

        private static void ApplyStateMediaAndProperties(UiElement el, StateDesc state)
        {
            foreach (var media in state.Media)
            {
                if (media.Type == MediaType.Image && media.File != 0)
                {
                    el.ImageTextureId = media.File;
                    el.ImageDrawMode = media.DrawMode;
                    break;
                }
                if (media.Type == MediaType.Animation && media.Frames != null && media.Frames.Count > 0 && media.Frames[0] != 0)
                {
                    el.ImageTextureId = media.Frames[0];
                    el.ImageDrawMode = media.DrawMode;
                    break;
                }
            }

            if (state.Properties.TryGetValue(26u, out var pFont))
            {
                var fontDid = pFont.PropertyType == BasePropertyType.Array && pFont.ValueArray?.Count > 0
                    ? pFont.ValueArray[0].ValueDataFile
                    : pFont.ValueDataFile;
                if (fontDid != 0)
                    el.FontId = fontDid;
            }

            if (state.Properties.TryGetValue(27u, out var pColor))
            {
                var argb = pColor.PropertyType == BasePropertyType.Array && pColor.ValueArray?.Count > 0
                    ? pColor.ValueArray[0].ValueColor
                    : pColor.ValueColor;
                if (argb != 0)
                    el.TextColor = FromArgb(argb);
            }

            if (state.Properties.TryGetValue(33u, out var pOutline))
                el.TextOutlineColor = pOutline.ValueBool ? (el.TextOutlineColor ?? UiColor.Black) : null;

            if (state.Properties.TryGetValue(34u, out var pOutlineColor) && pOutlineColor.ValueColor != 0 && el.TextOutlineColor.HasValue)
                el.TextOutlineColor = FromArgb(pOutlineColor.ValueColor);
        }

        /// <summary>
        /// Applies retail floaty-window LockUI border visibility (hides type 2/9 drag/resize borders when locked, or 0x060074BF..C6 locked borders when unlocked).
        /// </summary>
        public void ApplyFloatyLockState(bool locked)
        {
            if (Type == 2 || Type == 9)
                Visible = !locked;
            else if (ImageTextureId >= 0x060074BFu && ImageTextureId <= 0x060074C6u)
                Visible = locked;

            foreach (var child in Children)
                child.ApplyFloatyLockState(locked);
        }

        private static UiColor FromArgb(uint argb)
        {
            var a = (byte)(argb >> 24);
            if (a == 0)
                a = 255;
            return new UiColor((byte)(argb >> 16), (byte)(argb >> 8), (byte)argb, a);
        }

        /// <summary>
        /// Resolves this element and its subtree for a parent rect resized from (<paramref name="origParentW"/>, <paramref name="origParentH"/>).
        /// </summary>
        public void Layout(UiRect parentBounds, int origParentW, int origParentH)
        {
            var rel = UiAnchor.Resolve(
                AuthoredX, AuthoredY, AuthoredWidth, AuthoredHeight,
                LeftEdge, TopEdge, RightEdge, BottomEdge,
                origParentW, origParentH,
                parentBounds.Width, parentBounds.Height);
            Bounds = new UiRect(parentBounds.X + rel.X, parentBounds.Y + rel.Y, rel.Width, rel.Height);

            var childOrigW = AuthoredWidth > 0 ? AuthoredWidth : Bounds.Width;
            var childOrigH = AuthoredHeight > 0 ? AuthoredHeight : Bounds.Height;
            foreach (var child in Children)
                child.Layout(Bounds, childOrigW, childOrigH);
        }

        /// <summary>
        /// Returns the frontmost visible enabled element under (<paramref name="x"/>, <paramref name="y"/>); lower ZLevel is frontmost.
        /// </summary>
        public UiElement HitTest(int x, int y)
        {
            if (!Visible || !Enabled)
                return null;

            if (ClipChildren && !Bounds.Contains(x, y))
                return null;

            // Hit-test in exact reverse of draw order so later equal-ZLevel siblings (drawn on top) receive clicks first.
            var drawOrder = Children.OrderByDescending(c => c.ZLevel).ToList();
            for (var i = drawOrder.Count - 1; i >= 0; i--)
            {
                var hit = drawOrder[i].HitTest(x, y);
                if (hit != null)
                    return hit;
            }

            return Bounds.Contains(x, y) ? this : null;
        }

        public void EmitDraws(UiDrawList list, Func<uint, (int Width, int Height)> getTextureSize, Func<uint, UiFont> getFont, UiRect clip)
        {
            if (!Visible || Alpha <= 0f)
                return;

            var effectiveClip = ClipChildren ? clip.Intersect(Bounds) : clip;
            if (effectiveClip.IsEmpty)
                return;

            if (BackgroundColor.A > 0)
                list.AddSolid(Bounds, BackgroundColor.WithAlpha(Alpha), effectiveClip);

            if (ImageTextureId != 0 && FillFraction > 0f)
            {
                var (tw, th) = getTextureSize(ImageTextureId);
                if (tw > 0 && th > 0)
                {
                    var drawBounds = FillFraction < 1f
                        ? new UiRect(Bounds.X, Bounds.Y, (int)MathF.Round(Bounds.Width * Math.Clamp(FillFraction, 0f, 1f)), Bounds.Height)
                        : Bounds;
                    list.AddNativeTiled(ImageTextureId, tw, th, drawBounds, UiColor.White.WithAlpha(Alpha), effectiveClip);
                }
            }

            if (BorderColor.A > 0 && Bounds.Width >= 2 && Bounds.Height >= 2)
            {
                var bc = BorderColor.WithAlpha(Alpha);
                list.AddSolid(new UiRect(Bounds.X, Bounds.Y, Bounds.Width, 1), bc, effectiveClip);
                list.AddSolid(new UiRect(Bounds.X, Bounds.Bottom - 1, Bounds.Width, 1), bc, effectiveClip);
                list.AddSolid(new UiRect(Bounds.X, Bounds.Y, 1, Bounds.Height), bc, effectiveClip);
                list.AddSolid(new UiRect(Bounds.Right - 1, Bounds.Y, 1, Bounds.Height), bc, effectiveClip);
            }

            CustomDraw?.Invoke(this, list, effectiveClip);

            if (!string.IsNullOrEmpty(Text))
            {
                var font = getFont(FontId);
                font?.EmitText(list, Text, Bounds.X + TextPaddingX, Bounds.Y + TextPaddingY, Math.Max(0, Bounds.Width - TextPaddingX * 2), TextColor.WithAlpha(Alpha), TextOutlineColor?.WithAlpha(Alpha), effectiveClip);
            }

            // Draw back-to-front: higher ZLevel drawn first, lower ZLevel (-1) drawn last (on top).
            foreach (var child in Children.OrderByDescending(c => c.ZLevel))
                child.EmitDraws(list, getTextureSize, getFont, effectiveClip);
        }
    }
}
