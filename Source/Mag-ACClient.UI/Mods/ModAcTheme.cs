using System;
using System.Numerics;

namespace Mag_ACClient.UI
{
    /// <summary>
    /// Native Asheron's Call visual theme and chrome drawing helpers backed by retail End-of-Retail DAT textures
    /// (floaty window 8-slice frames <c>0x060074BF..74C6</c> / <c>0x06006129..612D</c>, dark glass scrim <c>0x06004CC2</c>,
    /// 3-slice push buttons <c>0x06004C94..4C9C</c>, 3-slice tabs <c>0x06005D92..5D97</c>, checkboxes <c>0x06004D15/4D17</c>,
    /// sliders <c>0x06001285/1286</c>, scrollbars <c>0x06004C5F..4C6E</c>, inputs/dropdowns <c>0x060012B1..12B4</c>, and close buttons <c>0x06006215/6216</c>),
    /// with automatic vector fallback for headless unit tests when DATs are unavailable.
    /// </summary>
    internal static class ModAcTheme
    {
        public const uint DefaultFontId = 0x40000001u;
        public const uint TabFontId = 0x40000000u;
        public const int TitleBarHeight = 23;
        public const int WindowBorderThickness = 5;
        public const int ResizeGripSize = 12;
        public const int ScrollbarWidth = 16;

        // Retail EoR UI Texture DataIds (verified against 0x2100005B, 0x2100006B, 0x2100003C, 0x21000027, 0x2100006E, 0x2100006F).
        public const uint TexWindowBg = 0x06004CC2u;          // 48x48 dark translucent floaty scrim
        public const uint TexDialogBg = 0x06005DDBu;          // 297x65 carved stone dialog fill
        public const uint TexHeaderBar = 0x06000F90u;         // skill/section header bar
        public const uint TexDivider = 0x060012C5u;           // horizontal divider line
        public const uint TexSelectionBorder = 0x06000F7Eu;   // gold highlight border

        // Active / draggable floaty window 8-slice (0x2100005B Floaty Chat / 0x2100006B Examine unlocked)
        public const uint TexActiveCorner = 0x06006129u;      // 5x5
        public const uint TexActiveTop = 0x0600612Au;         // 10x5 (also titlebar separator)
        public const uint TexActiveLeft = 0x0600612Bu;        // 5x10
        public const uint TexActiveBottom = 0x0600612Cu;      // 10x5
        public const uint TexActiveRight = 0x0600612Du;       // 5x10

        // Standard / locked floaty window 8-slice (0x2100006B Examine locked)
        public const uint TexFrameTop = 0x060074BFu;          // 10x5
        public const uint TexFrameLeft = 0x060074C0u;         // 5x10
        public const uint TexFrameBottom = 0x060074C1u;       // 10x5
        public const uint TexFrameRight = 0x060074C2u;        // 5x10
        public const uint TexFrameCornerTL = 0x060074C3u;     // 5x5
        public const uint TexFrameCornerTR = 0x060074C4u;     // 5x5
        public const uint TexFrameCornerBL = 0x060074C5u;     // 5x5
        public const uint TexFrameCornerBR = 0x060074C6u;     // 5x5

        // Retail 3-slice push button (0x2100003C OK/Yes/No & Keyboard Config)
        public const uint TexBtnDisabledL = 0x06004C94u;
        public const uint TexBtnPressedL = 0x06004C95u;
        public const uint TexBtnNormalL = 0x06004C96u;
        public const uint TexBtnDisabledM = 0x06004C97u;
        public const uint TexBtnPressedM = 0x06004C98u;
        public const uint TexBtnNormalM = 0x06004C99u;
        public const uint TexBtnDisabledR = 0x06004C9Au;
        public const uint TexBtnPressedR = 0x06004C9Bu;
        public const uint TexBtnNormalR = 0x06004C9Cu;

        // Retail Character Select pregame button (0x21000004 Credits/Exit/Delete, 170x99)
        public const uint TexPregameBtnNormal = 0x06004C9Eu;
        public const uint TexPregameBtnHover = 0x06004C9Fu;
        public const uint TexPregameBtnPressed = 0x06004CA0u;

        // Retail 3-slice tab strip (0x21000027 / 0x2100006E: StateTabSelected 0x0C = 5D92/5D94/5D96, StateTabUnselected 0x0B = 5D93/5D95/5D97)
        public const uint TexTabActiveL = 0x06005D92u;
        public const uint TexTabInactiveL = 0x06005D93u;
        public const uint TexTabActiveM = 0x06005D94u;
        public const uint TexTabInactiveM = 0x06005D95u;
        public const uint TexTabActiveR = 0x06005D96u;
        public const uint TexTabInactiveR = 0x06005D97u;

        public static readonly UiColor TabTextSelected = new UiColor(204, 204, 204, 255);
        public static readonly UiColor TabTextUnselected = new UiColor(127, 127, 127, 255);
        public static readonly UiColor TabTextHover = new UiColor(175, 175, 175, 255);

        // Retail header icons, checkboxes, sliders, inputs, scrollbars
        public const uint TexCloseNormal = 0x06006215u;       // 14x14
        public const uint TexClosePressed = 0x06006216u;      // 14x14
        public const uint TexLockLocked = 0x060074B7u;        // 27x27
        public const uint TexLockUnlocked = 0x060074B8u;      // 27x27
        public const uint TexCheckboxOff = 0x06004D15u;
        public const uint TexCheckboxOn = 0x06004D17u;
        public const uint TexSliderTrack = 0x06001285u;
        public const uint TexSliderThumb = 0x06001286u;
        public const uint TexInputField = 0x060012B3u;
        public const uint TexRowSelected = 0x060012B4u;
        public const uint TexDropdownClosed = 0x060012B1u;
        public const uint TexDropdownOpen = 0x060012B2u;

        public const uint TexScrollTrack = 0x06004C5Fu;       // 16x32
        public const uint TexScrollThumbTop = 0x06004C60u;    // 16x3
        public const uint TexScrollThumbTopHover = 0x06004C61u;
        public const uint TexScrollThumbTopPressed = 0x06004C62u;
        public const uint TexScrollThumbMid = 0x06004C63u;    // 16x16
        public const uint TexScrollThumbMidHover = 0x06004C64u;
        public const uint TexScrollThumbMidPressed = 0x06004C65u;
        public const uint TexScrollThumbBot = 0x06004C66u;    // 16x3
        public const uint TexScrollThumbBotHover = 0x06004C67u;
        public const uint TexScrollThumbBotPressed = 0x06004C68u;
        public const uint TexScrollDown = 0x06004C69u;        // 16x16
        public const uint TexScrollDownHover = 0x06004C6Au;
        public const uint TexScrollUp = 0x06004C6Cu;          // 16x16
        public const uint TexScrollUpHover = 0x06004C6Du;

        private static readonly Vector4 FullUv = new Vector4(0f, 0f, 1f, 1f);

        // Fallback & text palette (used for text, icons, and headless unit-test drawing when DATs are not loaded).
        public static readonly UiColor PanelBg = new UiColor(22, 20, 18, 232);
        public static readonly UiColor PanelSubBg = new UiColor(16, 15, 14, 218);
        public static readonly UiColor TitleBgActive = new UiColor(46, 38, 28, 240);
        public static readonly UiColor TitleBgInactive = new UiColor(28, 26, 24, 224);
        public static readonly UiColor BorderOuter = new UiColor(14, 11, 8, 255);
        public static readonly UiColor BorderGold = new UiColor(156, 128, 76, 255);
        public static readonly UiColor BorderGoldBright = new UiColor(212, 180, 108, 255);
        public static readonly UiColor BorderShadow = new UiColor(64, 54, 40, 255);
        public static readonly UiColor ButtonNormal = new UiColor(46, 38, 30, 245);
        public static readonly UiColor ButtonHover = new UiColor(72, 58, 40, 250);
        public static readonly UiColor ButtonPressed = new UiColor(96, 74, 44, 255);
        public static readonly UiColor ButtonActive = new UiColor(108, 82, 38, 255);
        public static readonly UiColor ButtonPrimary = new UiColor(84, 62, 30, 252);
        public static readonly UiColor InputBg = new UiColor(14, 13, 12, 242);
        public static readonly UiColor InputFocusBorder = new UiColor(218, 182, 104, 255);
        public static readonly UiColor SelectionBg = new UiColor(96, 74, 38, 210);
        public static readonly UiColor RowAltBg = new UiColor(28, 26, 24, 120);
        public static readonly UiColor TextNormal = new UiColor(238, 232, 214, 255);
        public static readonly UiColor TextGold = new UiColor(246, 210, 118, 255);
        public static readonly UiColor TextMuted = new UiColor(164, 156, 138, 255);

        public static bool UseRetailArt { get; private set; }

        public static void BeginFrame(Func<uint, (int Width, int Height)> getTextureSize)
        {
            UseRetailArt = getTextureSize != null && getTextureSize(TexWindowBg).Width > 0;
        }

        /// <summary>
        /// Draws a genuine retail End-of-Retail floaty window frame: thinner locked border (<c>0x060074BF..74C6</c>) when
        /// UI is locked, or thicker draggable/resizable border (<c>0x06006129..612D</c>) when unlocked.
        /// </summary>
        public static void DrawWindowFrame(UiDrawList list, UiRect rect, UiRect clip, float alpha = 1f, bool unlocked = false, bool opaqueStone = false)
        {
            if (rect.IsEmpty || clip.IsEmpty)
                return;

            if (!UseRetailArt)
            {
                DrawBevelPanel(list, rect, PanelBg, clip, alpha, highlighted: unlocked);
                return;
            }

            const int B = WindowBorderThickness;
            var tint = UiColor.White.WithAlpha(alpha);
            var inner = new UiRect(rect.X + B, rect.Y + B, Math.Max(0, rect.Width - B * 2), Math.Max(0, rect.Height - B * 2));
            if (!inner.IsEmpty)
            {
                if (opaqueStone)
                    list.AddNativeTiled(TexDialogBg, 297, 65, inner, tint, clip);
                else
                {
                    list.AddSolid(inner, new UiColor(10, 12, 16, (byte)Math.Clamp((int)(150 * alpha), 0, 255)), clip);
                    list.AddNativeTiled(TexWindowBg, 48, 48, inner, tint, clip);
                }
            }

            // Retail LockUI border swap: 0x06006129..612D thick drag/resize border when unlocked; 0x060074BF..74C6 thin border when locked.
            var tl = unlocked ? TexActiveCorner : TexFrameCornerTL;
            var tr = unlocked ? TexActiveCorner : TexFrameCornerTR;
            var bl = unlocked ? TexActiveCorner : TexFrameCornerBL;
            var br = unlocked ? TexActiveCorner : TexFrameCornerBR;
            var top = unlocked ? TexActiveTop : TexFrameTop;
            var left = unlocked ? TexActiveLeft : TexFrameLeft;
            var bot = unlocked ? TexActiveBottom : TexFrameBottom;
            var right = unlocked ? TexActiveRight : TexFrameRight;

            var midW = Math.Max(0, rect.Width - B * 2);
            var midH = Math.Max(0, rect.Height - B * 2);
            if (midW > 0)
            {
                list.AddNativeTiled(top, 10, B, new UiRect(rect.X + B, rect.Y, midW, B), tint, clip);
                list.AddNativeTiled(bot, 10, B, new UiRect(rect.X + B, rect.Bottom - B, midW, B), tint, clip);
            }
            if (midH > 0)
            {
                list.AddNativeTiled(left, B, 10, new UiRect(rect.X, rect.Y + B, B, midH), tint, clip);
                list.AddNativeTiled(right, B, 10, new UiRect(rect.Right - B, rect.Y + B, B, midH), tint, clip);
            }

            list.AddImage(tl, new UiRect(rect.X, rect.Y, B, B), FullUv, tint, clip);
            list.AddImage(tr, new UiRect(rect.Right - B, rect.Y, B, B), FullUv, tint, clip);
            list.AddImage(bl, new UiRect(rect.X, rect.Bottom - B, B, B), FullUv, tint, clip);
            list.AddImage(br, new UiRect(rect.Right - B, rect.Bottom - B, B, B), FullUv, tint, clip);
        }

        /// <summary>
        /// Draws a Character Select pregame button matching the exact art, size, and text color of retail CREDITS / EXIT (<c>0x06004C9E..4CA0</c>).
        /// </summary>
        public static void DrawPregameButton(UiDrawList list, UiFont font, UiRect rect, string text, UiColor textColor, UiRect clip, bool hovered, bool active)
        {
            if (rect.IsEmpty || clip.IsEmpty)
                return;

            if (!UseRetailArt)
            {
                DrawButton(list, font, rect, text, 0, 0, clip, 0.95f, hovered, false, active, true, true);
                return;
            }

            var tex = active ? TexPregameBtnPressed : (hovered ? TexPregameBtnHover : TexPregameBtnNormal);
            list.AddImage(tex, rect, FullUv, UiColor.White, clip);
            if (!string.IsNullOrEmpty(text) && font != null)
            {
                var (tw, th) = font.Measure(text, 0, oneLine: true);
                var tx = rect.X + Math.Max(4, (rect.Width - tw) / 2);
                var ty = rect.Y + Math.Max(2, (rect.Height - th) / 2);
                font.EmitText(list, text, tx, ty, Math.Max(1, rect.Width - 8), textColor, new UiColor(0, 0, 0, 255), clip, oneLine: true);
            }
        }

        public static void DrawTitleBar(UiDrawList list, UiRect titleRect, UiRect clip, float alpha, bool active)
        {
            if (titleRect.IsEmpty || clip.IsEmpty)
                return;

            if (!UseRetailArt)
            {
                list.AddSolid(titleRect, (active ? TitleBgActive : TitleBgInactive).WithAlpha(alpha), clip);
                list.AddSolid(new UiRect(titleRect.X, titleRect.Bottom - 1, titleRect.Width, 1), BorderGold.WithAlpha(alpha), clip);
                return;
            }

            var headerTint = (active ? new UiColor(255, 255, 255, 255) : new UiColor(195, 200, 210, 240)).WithAlpha(alpha);
            list.AddImage(TexHeaderBar, new UiRect(titleRect.X, titleRect.Y, titleRect.Width, Math.Max(1, titleRect.Height - 4)), FullUv, headerTint, clip);
            // Authentic retail horizontal divider bar beneath the titlebar (same 0x0600612A bar used by Floaty Chat)
            list.AddNativeTiled(active ? TexActiveTop : TexFrameTop, 10, 5, new UiRect(titleRect.X, titleRect.Bottom - 5, titleRect.Width, 5), UiColor.White.WithAlpha(alpha), clip);
        }

        public static void DrawCloseButton(UiDrawList list, UiFont font, UiRect rect, UiRect clip, float alpha, bool hovered, bool pressed)
        {
            if (rect.IsEmpty || clip.IsEmpty)
                return;

            if (!UseRetailArt)
            {
                DrawButton(list, font, rect, "X", 0, 0, clip, alpha, hovered, pressed, false, false, true);
                return;
            }

            var tex = pressed ? TexClosePressed : TexCloseNormal;
            var tint = (hovered ? new UiColor(255, 235, 195, 255) : UiColor.White).WithAlpha(alpha);
            list.AddImage(tex, rect, FullUv, tint, clip);
        }

        public static void DrawBevelPanel(UiDrawList list, UiRect rect, UiColor fill, UiRect clip, float alpha = 1f, bool highlighted = false)
        {
            if (rect.IsEmpty || clip.IsEmpty)
                return;

            if (UseRetailArt)
            {
                DrawWindowFrame(list, rect, clip, alpha, unlocked: highlighted);
                return;
            }

            list.AddSolid(rect, fill.WithAlpha(alpha), clip);
            list.AddRectOutline(rect, 1f, BorderOuter.WithAlpha(alpha), clip);

            if (rect.Width > 2 && rect.Height > 2)
            {
                var inner = new UiRect(rect.X + 1, rect.Y + 1, rect.Width - 2, rect.Height - 2);
                var topLeft = (highlighted ? BorderGoldBright : BorderGold).WithAlpha(alpha);
                var bottomRight = BorderShadow.WithAlpha(alpha);
                list.AddSolid(new UiRect(inner.X, inner.Y, inner.Width, 1), topLeft, clip);
                list.AddSolid(new UiRect(inner.X, inner.Y, 1, inner.Height), topLeft, clip);
                list.AddSolid(new UiRect(inner.X, inner.Bottom - 1, inner.Width, 1), bottomRight, clip);
                list.AddSolid(new UiRect(inner.Right - 1, inner.Y, 1, inner.Height), bottomRight, clip);
            }
        }

        public static void DrawRecessedBox(UiDrawList list, UiRect rect, UiColor fill, UiRect clip, float alpha = 1f, bool focused = false)
        {
            if (rect.IsEmpty || clip.IsEmpty)
                return;

            if (UseRetailArt)
            {
                if (rect.Height <= 28)
                {
                    // Single-line input field: authentic retail 0x060012B3 dark field bar
                    var tint = (focused ? new UiColor(255, 245, 220, 255) : UiColor.White).WithAlpha(alpha);
                    list.AddImage(TexInputField, rect, FullUv, tint, clip);
                }
                else
                {
                    list.AddSolid(rect, new UiColor(8, 10, 14, (byte)Math.Clamp((int)(185 * alpha), 0, 255)), clip);
                    list.AddNativeTiled(TexWindowBg, 48, 48, rect, new UiColor(210, 210, 215, (byte)Math.Clamp((int)(210 * alpha), 0, 255)), clip);
                }
                var rimCol = (focused ? InputFocusBorder : new UiColor(115, 118, 128, 210)).WithAlpha(alpha);
                list.AddRectOutline(rect, 1f, rimCol, clip);
                return;
            }

            list.AddSolid(rect, fill.WithAlpha(alpha), clip);
            var border = (focused ? InputFocusBorder : BorderShadow).WithAlpha(alpha);
            list.AddRectOutline(rect, 1f, border, clip);
            if (!focused && rect.Width > 2 && rect.Height > 2)
            {
                list.AddSolid(new UiRect(rect.X + 1, rect.Y + 1, rect.Width - 2, 1), BorderOuter.WithAlpha(alpha), clip);
                list.AddSolid(new UiRect(rect.X + 1, rect.Y + 1, 1, rect.Height - 2), BorderOuter.WithAlpha(alpha), clip);
            }
        }

        public static void DrawTab(UiDrawList list, UiFont font, UiRect rect, string text, UiRect clip, float alpha, bool selected, bool hovered)
        {
            if (rect.IsEmpty || clip.IsEmpty)
                return;

            if (!UseRetailArt)
            {
                DrawButton(list, font, rect, text, 0, 0, clip, alpha, hovered, false, selected, false, true);
                return;
            }

            var leftTex = selected ? TexTabActiveL : TexTabInactiveL;
            var midTex = selected ? TexTabActiveM : TexTabInactiveM;
            var rightTex = selected ? TexTabActiveR : TexTabInactiveR;
            var tint = UiColor.White.WithAlpha(alpha);

            // Retail 0x06005D92..5D97 native 17x25 endcaps + tiled/stretched middle.
            var capW = Math.Min(17, rect.Width / 2);
            var midW = Math.Max(0, rect.Width - capW * 2);
            list.AddImage(leftTex, new UiRect(rect.X, rect.Y, capW, rect.Height), FullUv, tint, clip);
            if (midW > 0)
                list.AddImage(midTex, new UiRect(rect.X + capW, rect.Y, midW, rect.Height), FullUv, tint, clip);
            list.AddImage(rightTex, new UiRect(rect.Right - capW, rect.Y, capW, rect.Height), FullUv, tint, clip);

            if (!string.IsNullOrEmpty(text) && font != null)
            {
                var (tw, th) = font.Measure(text, 0, oneLine: true);
                var tx = rect.X + Math.Max(4, (rect.Width - tw) / 2);
                var ty = rect.Y + Math.Max(1, (rect.Height - th) / 2);
                var tc = (selected ? TabTextSelected : (hovered ? TabTextHover : TabTextUnselected)).WithAlpha(alpha);
                font.EmitText(list, text, tx, ty, Math.Max(1, rect.Right - tx - 2), tc, new UiColor(0, 0, 0, tc.A), clip, oneLine: true);
            }
        }

        public static void DrawCheckboxGlyph(UiDrawList list, UiRect boxRect, UiRect clip, float alpha, bool isChecked, bool enabled = true)
        {
            if (boxRect.IsEmpty || clip.IsEmpty)
                return;

            if (UseRetailArt)
            {
                var tex = isChecked ? TexCheckboxOn : TexCheckboxOff;
                var tint = (enabled ? UiColor.White : new UiColor(160, 160, 165, 255)).WithAlpha(alpha);
                list.AddImage(tex, boxRect, FullUv, tint, clip);
                return;
            }

            DrawRecessedBox(list, boxRect, InputBg, clip, alpha, focused: isChecked);
            if (isChecked && boxRect.Width > 6 && boxRect.Height > 6)
                list.AddSolid(new UiRect(boxRect.X + 3, boxRect.Y + 3, boxRect.Width - 6, boxRect.Height - 6), TextGold.WithAlpha(alpha), clip);
        }

        public static (UiRect UpArrow, UiRect DownArrow, UiRect InnerTrack, UiRect Thumb, int Travel) ComputeScrollbarGeometry(UiRect track, int offset, int maxOffset, int visibleSpan, int totalSpan)
        {
            var arrowH = UseRetailArt ? Math.Min(16, track.Height / 3) : 0;
            var innerTop = track.Y + arrowH;
            var innerH = Math.Max(0, track.Height - arrowH * 2);
            var upRect = arrowH >= 8 ? new UiRect(track.X, track.Y, track.Width, arrowH) : default;
            var downRect = arrowH >= 8 ? new UiRect(track.X, track.Bottom - arrowH, track.Width, arrowH) : default;
            var innerRect = new UiRect(track.X, innerTop, track.Width, innerH);
            if (maxOffset <= 0 || totalSpan <= 0 || innerH < 12)
                return (upRect, downRect, innerRect, default, 0);

            var thumbH = Math.Clamp((int)MathF.Round((float)visibleSpan / totalSpan * innerH), 18, innerH);
            var travel = Math.Max(0, innerH - thumbH);
            var thumbY = innerTop + (travel > 0 ? (int)MathF.Round((float)offset / maxOffset * travel) : 0);
            var thumbRect = new UiRect(track.X, thumbY, track.Width, thumbH);
            return (upRect, downRect, innerRect, thumbRect, travel);
        }

        public static void DrawScrollbar(UiDrawList list, UiRect track, int offset, int maxOffset, int visibleSpan, int totalSpan, UiRect clip, float alpha, int mouseX = -1, int mouseY = -1, bool draggingThumb = false)
        {
            // Match retail AC behavior: hide scrollbars when content fits without overflow.
            if (track.IsEmpty || clip.IsEmpty || maxOffset <= 0 || totalSpan <= 0)
                return;

            var (upRect, downRect, innerRect, thumbRect, _) = ComputeScrollbarGeometry(track, offset, maxOffset, visibleSpan, totalSpan);

            if (!UseRetailArt)
            {
                DrawRecessedBox(list, track, InputBg, clip, alpha);
                if (!thumbRect.IsEmpty)
                    DrawBevelPanel(list, new UiRect(thumbRect.X + 1, thumbRect.Y, Math.Max(4, thumbRect.Width - 2), thumbRect.Height), draggingThumb ? ButtonHover : ButtonNormal, clip, alpha, highlighted: draggingThumb);
                return;
            }

            var tint = UiColor.White.WithAlpha(alpha);

            // Tile 16x32 track texture 1:1 vertically so the retail chain links never stretch.
            if (!innerRect.IsEmpty)
                list.AddNativeTiled(TexScrollTrack, track.Width, 32, innerRect, tint, clip);

            if (!upRect.IsEmpty)
            {
                var upTex = upRect.Contains(mouseX, mouseY) ? TexScrollUpHover : TexScrollUp;
                list.AddImage(upTex, upRect, FullUv, tint, clip);
            }
            if (!downRect.IsEmpty)
            {
                var downTex = downRect.Contains(mouseX, mouseY) ? TexScrollDownHover : TexScrollDown;
                list.AddImage(downTex, downRect, FullUv, tint, clip);
            }

            if (!thumbRect.IsEmpty)
            {
                var thumbHov = thumbRect.Contains(mouseX, mouseY);
                var topTex = draggingThumb ? TexScrollThumbTopPressed : (thumbHov ? TexScrollThumbTopHover : TexScrollThumbTop);
                var midTex = draggingThumb ? TexScrollThumbMidPressed : (thumbHov ? TexScrollThumbMidHover : TexScrollThumbMid);
                var botTex = draggingThumb ? TexScrollThumbBotPressed : (thumbHov ? TexScrollThumbBotHover : TexScrollThumbBot);
                var cap = Math.Min(3, thumbRect.Height / 3);
                list.AddImage(topTex, new UiRect(thumbRect.X, thumbRect.Y, thumbRect.Width, cap), FullUv, tint, clip);
                if (thumbRect.Height > cap * 2)
                    list.AddNativeTiled(midTex, thumbRect.Width, 16, new UiRect(thumbRect.X, thumbRect.Y + cap, thumbRect.Width, thumbRect.Height - cap * 2), tint, clip);
                list.AddImage(botTex, new UiRect(thumbRect.X, thumbRect.Bottom - cap, thumbRect.Width, cap), FullUv, tint, clip);
            }
        }

        public static void DrawBarSlot(UiDrawList list, UiRect rect, uint iconTexId, int iconSize, UiRect clip, float alpha, bool hovered, bool active)
        {
            if (rect.IsEmpty || clip.IsEmpty)
                return;

            if (!UseRetailArt)
            {
                DrawButton(list, null, rect, string.Empty, iconTexId, iconSize, clip, alpha, hovered, false, active, false, true);
                return;
            }

            var slotTint = (hovered ? new UiColor(255, 244, 215, 255) : (active ? new UiColor(235, 215, 170, 255) : UiColor.White)).WithAlpha(alpha);
            list.AddImage(TexInputField, rect, FullUv, slotTint, clip);
            if (active)
                list.AddImage(TexSelectionBorder, rect, FullUv, UiColor.White.WithAlpha(alpha), clip);
            else if (hovered)
                list.AddRectOutline(rect, 1f, BorderGoldBright.WithAlpha(alpha), clip);
            else
                list.AddRectOutline(rect, 1f, new UiColor(100, 102, 112, 200).WithAlpha(alpha), clip);

            if (iconTexId != 0 && iconSize > 0)
            {
                var sz = Math.Min(iconSize, Math.Min(rect.Width, rect.Height));
                var ix = rect.X + (rect.Width - sz) / 2;
                var iy = rect.Y + (rect.Height - sz) / 2;
                list.AddImage(iconTexId, new UiRect(ix, iy, sz, sz), FullUv, UiColor.White.WithAlpha(alpha), clip);
                if (active)
                    list.AddImage(TexSelectionBorder, rect, FullUv, UiColor.White.WithAlpha(alpha), clip);
                else if (hovered)
                    list.AddRectOutline(rect, 1f, BorderGoldBright.WithAlpha(alpha), clip);
            }
            else if (rect.Width >= 10 && rect.Height >= 10)
            {
                var pip = new UiRect(rect.X + (rect.Width - 6) / 2, rect.Y + (rect.Height - 6) / 2, 6, 6);
                list.AddSolid(pip, (active ? BorderGoldBright : BorderGold).WithAlpha(alpha * 0.85f), clip);
                list.AddRectOutline(pip, 1f, BorderOuter.WithAlpha(alpha), clip);
            }
        }

        public static void DrawButton(UiDrawList list, UiFont font, UiRect rect, string text, uint iconTexId, int iconSize, UiRect clip, float alpha, bool hovered, bool pressed, bool active, bool primary, bool enabled)
        {
            if (rect.IsEmpty || clip.IsEmpty)
                return;

            if (UseRetailArt)
            {
                uint lTex, mTex, rTex;
                if (!enabled)
                    (lTex, mTex, rTex) = (TexBtnDisabledL, TexBtnDisabledM, TexBtnDisabledR);
                else if (pressed || active)
                    (lTex, mTex, rTex) = (TexBtnPressedL, TexBtnPressedM, TexBtnPressedR);
                else
                    (lTex, mTex, rTex) = (TexBtnNormalL, TexBtnNormalM, TexBtnNormalR);

                var tint = (!enabled ? new UiColor(175, 175, 180, 255) : UiColor.White).WithAlpha(alpha);
                var capW = Math.Min(Math.Min(24, rect.Height), rect.Width / 2);
                var midW = Math.Max(0, rect.Width - capW * 2);
                list.AddImage(lTex, new UiRect(rect.X, rect.Y, capW, rect.Height), FullUv, tint, clip);
                if (midW > 0)
                    list.AddImage(mTex, new UiRect(rect.X + capW, rect.Y, midW, rect.Height), FullUv, tint, clip);
                list.AddImage(rTex, new UiRect(rect.Right - capW, rect.Y, capW, rect.Height), FullUv, tint, clip);

                // Crisp hover sheen + gold rim so button hover and press feedback read clearly on dark crimson retail buttons.
                if (enabled && hovered && !pressed)
                {
                    var inner = new UiRect(rect.X + 2, rect.Y + 2, Math.Max(0, rect.Width - 4), Math.Max(0, rect.Height - 4));
                    if (!inner.IsEmpty)
                        list.AddSolid(inner, new UiColor(255, 224, 130, (byte)Math.Clamp((int)(52 * alpha), 0, 255)), clip);
                    list.AddRectOutline(new UiRect(rect.X + 1, rect.Y + 1, Math.Max(0, rect.Width - 2), Math.Max(0, rect.Height - 2)), 1f, BorderGoldBright.WithAlpha(alpha * 0.92f), clip);
                }
                else if (enabled && pressed)
                    list.AddRectOutline(new UiRect(rect.X + 1, rect.Y + 1, Math.Max(0, rect.Width - 2), Math.Max(0, rect.Height - 2)), 1f, BorderGold.WithAlpha(alpha * 0.9f), clip);
            }
            else
            {
                var bg = !enabled ? PanelSubBg
                    : pressed ? ButtonPressed
                    : active ? ButtonActive
                    : hovered ? ButtonHover
                    : primary ? ButtonPrimary
                    : ButtonNormal;

                DrawBevelPanel(list, rect, bg, clip, alpha, highlighted: active || hovered);
            }

            var pressShift = enabled && pressed ? 1 : 0;
            var contentX = rect.X + 6 + pressShift;
            if (iconTexId != 0 && iconSize > 0)
            {
                var sz = Math.Min(iconSize, Math.Min(rect.Width - 2, rect.Height - 2));
                var ix = (string.IsNullOrEmpty(text) ? rect.X + (rect.Width - sz) / 2 : contentX) + pressShift;
                var iy = rect.Y + (rect.Height - sz) / 2 + pressShift;
                list.AddImage(iconTexId, new UiRect(ix, iy, sz, sz), FullUv, UiColor.White.WithAlpha(enabled ? alpha : alpha * 0.5f), clip);
                contentX = ix + sz + 4;
            }

            if (!string.IsNullOrEmpty(text) && font != null)
            {
                var (tw, th) = font.Measure(text, 0, oneLine: true);
                var tx = (iconTexId != 0 ? contentX : rect.X + Math.Max(3, (rect.Width - tw) / 2)) + pressShift;
                var ty = rect.Y + Math.Max(1, (rect.Height - th) / 2) + pressShift;
                var tc = (enabled ? (hovered || active || primary ? TextGold : TextNormal) : TextMuted).WithAlpha(alpha);
                font.EmitText(list, text, tx, ty, Math.Max(1, rect.Right - tx - 2), tc, new UiColor(0, 0, 0, tc.A), clip, oneLine: true);
            }
        }

        public static void DrawText(UiDrawList list, UiFont font, string text, int x, int y, int maxWidth, UiColor color, UiRect clip, bool outlined = true, bool oneLine = true, uint justify = 0)
        {
            if (font == null || string.IsNullOrEmpty(text) || clip.IsEmpty || color.A == 0)
                return;

            UiColor? outline = outlined ? new UiColor(0, 0, 0, color.A) : null;
            font.EmitText(list, text, x, y, maxWidth, color, outline, clip, horizontalJustification: justify, oneLine: oneLine);
        }
    }
}
