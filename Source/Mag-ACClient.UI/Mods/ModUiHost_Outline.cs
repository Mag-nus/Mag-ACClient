using System;
using System.Collections.Generic;
using System.Linq;

using Mag_ACClient.Mods;
using Mag_ACClient.Mods.UI;

namespace Mag_ACClient.UI
{
    public sealed partial class ModUiHost
    {
        /// <summary>The element all mod UI hangs from, or null while none of it is drawn.</summary>
        internal UiElement OutlineRoot => IsDormant || currentPhase == ClientPhase.LoggingOut ? null : root;

        /// <summary>The mod's question on screen, drawn over all mod UI, or null.</summary>
        internal UiElement OutlineDialogRoot => OutlineRoot == null ? null : confirm.RootElement;

        internal string OutlineDialogText => confirm.Message;

        /// <summary>What the text outline calls the mod elements: by the control's id, or else its kind.</summary>
        internal IEnumerable<(UiElement Element, string Name)> OutlineNames()
        {
            yield return (root, "mods");
            yield return (barElement, "modBar");
            yield return (modsButton, "modsButton");
            foreach (var entry in shownBarEntries)
                if (barSlots.TryGetValue(entry, out var slot))
                    yield return (slot, "modBarButton");
            yield return (popup?.Dropdown.Popup, "modPopup");
            foreach (var overlay in overlays)
                yield return (overlay.Element, "modOverlay");
            foreach (var win in windows)
            {
                yield return (win.Element, "modWindow");
                yield return (win.TitleElement, "title");
                yield return (win.CloseElement, "close");
            }
            foreach (var view in arranged)
            {
                var kind = view.Control.GetType().Name;
                yield return (view.Element, string.IsNullOrEmpty(view.Control.Id) ? char.ToLowerInvariant(kind[0]) + kind[1..] : view.Control.Id);
                // the parts of a list and of tabs, which would otherwise be named after the HUD's use of the same elements
                yield return (view.List, "rows");
                foreach (var row in view.List?.Children ?? Enumerable.Empty<UiElement>())
                    yield return (row, "row");
                foreach (var tab in view.Tabs)
                    yield return (tab, "modTab");
            }
        }

        /// <summary>How far along its track a mod slider's thumb is, or null for what is no mod slider.</summary>
        internal float? SliderPosition(UiElement element) =>
            element.ScrollbarThumb is { } thumb && arranged.Exists(view => view.Control is ModSlider && view.Slider == element)
                ? Math.Clamp(thumb.AuthoredX / (float)Math.Max(1, element.AuthoredWidth - thumb.AuthoredWidth), 0f, 1f)
                : null;
    }
}
