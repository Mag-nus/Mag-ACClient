using System;

namespace Mag_ACClient.UI
{
    /// <summary>
    /// The tooltip box, built from the layout element the hovered element names (retail UIElementManager::StartTooltip @ 0x0045DE90).
    /// </summary>
    public sealed class RetailTooltip
    {
        public const uint LayoutTooltips = 0x21000041u;
        public const uint DefaultRootId = 0x10000395u;
        public const uint MapNoteRootId = 0x10000398u;
        public const uint TextId = 0x10000396u;

        private const int MouseOffset = 32;

        private uint rootId;
        private string text;

        public UiElement Root { get; private set; }

        /// <summary>
        /// Draws the tooltip where the mouse was when it first showed; an empty text ends it.
        /// </summary>
        public void Draw(UiDrawList list, UiElement owner, string tooltipText, int mouseX, int mouseY, int viewportWidth, int viewportHeight, Func<uint, (int Width, int Height)> getTextureSize, Func<uint, UiFont> getFont, UiRect clip)
        {
            if (string.IsNullOrEmpty(tooltipText))
            {
                Root = null;
                text = null;
                return;
            }

            while (owner != null && owner.TooltipRootId == 0)
                owner = owner.Parent;
            var ownerRootId = owner?.TooltipRootId ?? DefaultRootId;

            if (text != tooltipText || rootId != ownerRootId)
            {
                text = tooltipText;
                rootId = ownerRootId;
                Root = Build(owner?.TooltipLayoutId ?? LayoutTooltips, getFont);
                if (Root != null)
                {
                    Root.AuthoredX = Math.Clamp(mouseX + MouseOffset, 0, Math.Max(0, viewportWidth - Root.AuthoredWidth));
                    Root.AuthoredY = Math.Clamp(mouseY + MouseOffset, 0, Math.Max(0, viewportHeight - Root.AuthoredHeight));
                }
            }

            if (Root == null)
                return;

            Root.Layout(clip, clip.Width, clip.Height);
            Root.EmitDraws(list, getTextureSize, getFont, clip);
        }

        private UiElement Build(uint layoutId, Func<uint, UiFont> getFont)
        {
            var root = UiElement.FromLayoutElement(layoutId, rootId);
            var textElement = root?.FindById(TextId);
            var font = textElement != null ? getFont(textElement.FontId) : null;
            if (font == null)
                return null;

            // retail: UIElement_Text::InqSizewMargins
            var marginsX = textElement.MarginLeft + textElement.MarginRight;
            var marginsY = textElement.MarginTop + textElement.MarginBottom;
            var (width, height) = font.Measure(text, Math.Max(0, textElement.MaxWidth - marginsX), textElement.TextOneLine);
            textElement.Text = text;
            root.ResizeAuthored(
                root.AuthoredWidth + width + marginsX - textElement.AuthoredWidth,
                root.AuthoredHeight + height + marginsY - textElement.AuthoredHeight);
            return root;
        }
    }
}
