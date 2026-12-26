using System;
using System.Collections.Generic;
using System.Linq;

namespace Mag_ACClient.UI
{
    public sealed partial class HudController
    {
        private const int OutlineChatLines = 6;

        internal UiElement SelectionName => targetNameEl;
        internal UiElement SelectionHealth => targetHealthEl;

        /// <summary>How far along its track a slider's thumb is, or null for what is no slider.</summary>
        internal float? SliderPosition(UiElement element)
        {
            if (!(optionSliders.ContainsKey(element) || element == combatDesiredPowerEl || element == targetStackSliderEl)
                || element.ScrollbarThumb is not { } thumb)
                return null;

            var track = element.Bounds.Width - thumb.Bounds.Width;
            return track <= 0 ? 0f : Math.Clamp((thumb.Bounds.X - element.Bounds.X) / (float)track, 0f, 1f);
        }

        /// <summary>Whether a press at this point gets to the element, which is in this dialog or, with none, in the HUD itself.</summary>
        internal bool PressReaches(UiElement element, UiElement root, HudDialog owner, int x, int y)
        {
            // as HandleMouseDown: a pick list above the dialogs takes every press
            if (activeDropdown?.AboveDialogs == true)
                return UiAutomation.IsDescendantOrSelf(element, activeDropdown.Popup);

            return dialogs.FindAt(x, y) == owner && root.HitTest(x, y) is { } hit && UiAutomation.IsDescendantOrSelf(hit, element);
        }

        /// <summary>What an element shows that is not made of elements, for the text outline: chat lines and radar blips.</summary>
        internal IEnumerable<string> DrawnLines(UiElement element)
        {
            var floating = Array.IndexOf(floatingChatLogEls, element);
            if (element == chatLogEl || floating >= 0)
            {
                var tab = floating >= 0 ? Chat.Tabs[floating + 1] : Chat.ActiveTab;
                return tab.Lines.TakeLast(OutlineChatLines).Select(line => $"said \"{line.Text.Trim()}\"");
            }
            if (element != radarPanel || RadarBlank)
                return Enumerable.Empty<string>();

            var range = MathF.Max(1f, RadarRangeMeters) - 1f;
            return radarBlips.Select(b => (Blip: b, Distance: MathF.Sqrt(b.DeltaX * b.DeltaX + b.DeltaY * b.DeltaY)))
                .Where(b => b.Distance < range).OrderBy(b => b.Distance).Select(b => DescribeBlip(b.Blip, b.Distance));
        }

        private static string DescribeBlip(RadarBlip blip, float distance)
        {
            // the radar turns with the character, so up is ahead
            var sector = (int)MathF.Round(MathF.Atan2(blip.DeltaX, blip.DeltaY) / (MathF.PI / 4f));
            var direction = ((sector + 8) % 8) switch
            {
                0 => "ahead",
                1 => "ahead right",
                2 => "right",
                3 => "behind right",
                4 => "behind",
                5 => "behind left",
                6 => "left",
                _ => "ahead left"
            };
            var line = $"blip \"{blip.Name}\" {BlipColorName(blip.Color)}, {MathF.Round(distance)} m {direction}";
            if (blip.Shape != RadarBlipShape.Cross)
                line += $" [{blip.Shape}]";
            if (MathF.Abs(blip.DeltaZ) >= 5f)
                line += blip.DeltaZ > 0 ? " [above]" : " [below]";
            return blip.Selected ? $"{line} [selected]" : line;
        }

        private static string BlipColorName(UiColor color) =>
            (color.R, color.G, color.B) switch
            {
                (255, 255, 255) => "white",
                (255, 171, 0) => "orange",
                (255, 255, 128) => "yellow",
                (64, 168, 255) => "blue",
                (191, 99, 255) => "purple",
                (255, 64, 99) => "red",
                (255, 168, 191) => "pink",
                (0, 128, 64) => "dark green",
                (0, 255, 0) => "green",
                (0, 255, 255) => "cyan",
                _ => $"#{color.R:X2}{color.G:X2}{color.B:X2}"
            };
    }
}
