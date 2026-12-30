using System;

namespace Mag_ACClient.UI
{
    /// <summary>
    /// The tooltip box, built from the layout element the hovered element names (retail UIElementManager::StartTooltip @ 0x0045DE90).
    /// </summary>
    public sealed class RetailTooltip
    {
        public const uint LayoutTooltips = 0x21000041u;
        public const uint MapNoteRootId = 0x10000398u;

        private const int MouseOffset = 32;

        private uint rootId;
        private uint layoutId;
        private string text;

        public UiElement Root { get; private set; }

        /// <summary>
        /// Draws the tooltip where the mouse was when it first showed; an empty text ends it.
        /// <paramref name="owner"/> is the element that names the box.
        /// </summary>
        public void Draw(UiDrawList list, UiElement owner, string tooltipText, int mouseX, int mouseY, int viewportWidth, int viewportHeight, Func<uint, (int Width, int Height)> getTextureSize, Func<uint, UiFont> getFont, UiRect clip)
        {
            // retail: UIElement::StartTooltipAtMouse, an element that names no box has no tooltip
            if (string.IsNullOrEmpty(tooltipText) || owner == null || owner.TooltipRootId == 0)
            {
                Root = null;
                text = null;
                return;
            }

            // retail: UIElement::StartTooltipAtMouse takes the box from the element's own layout when it names none
            var ownerLayoutId = owner.TooltipLayoutId != 0 ? owner.TooltipLayoutId : owner.LayoutId;
            if (text != tooltipText || rootId != owner.TooltipRootId || layoutId != ownerLayoutId)
            {
                text = tooltipText;
                rootId = owner.TooltipRootId;
                layoutId = ownerLayoutId;
                Root = Build(getFont, viewportWidth);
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

        private UiElement Build(Func<uint, UiFont> getFont, int viewportWidth)
        {
            var root = UiElement.FromLayoutElement(layoutId, rootId);
            var textElement = root != null && root.TooltipTextId != 0 ? root.FindById(root.TooltipTextId) : null;
            var font = textElement != null ? getFont(textElement.FontId) : null;
            if (font == null)
                return null;

            // retail: UIElement_Text::InqSizewMargins
            var marginsX = textElement.MarginLeft + textElement.MarginRight;
            var marginsY = textElement.MarginTop + textElement.MarginBottom;
            var (width, height) = font.Measure(text, Math.Max(0, (textElement.MaxWidth > 0 ? textElement.MaxWidth : viewportWidth) - marginsX), textElement.TextOneLine);
            textElement.Text = text;
            root.ResizeAuthored(
                root.AuthoredWidth + width + marginsX - textElement.AuthoredWidth,
                root.AuthoredHeight + height + marginsY - textElement.AuthoredHeight);
            return root;
        }
    }
}
