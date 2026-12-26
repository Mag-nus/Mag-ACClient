using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;

namespace Mag_ACClient.UI
{
    /// <summary>
    /// The HUD as text for automation: a line for each element that shows or does something, indented under what holds it.
    /// An element and its states are named after the HUD's own fields and constants, so there is no table of names to keep.
    /// What it says of an element is read from the element as drawn, not from the game's data.
    /// </summary>
    public static class UiOutline
    {
        private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        private const int MaxTextLength = 80;
        private const uint MeterType = 7u;
        // fields that follow the pointer, the focus or what is shown, and so would take over an element's own name
        private static readonly string[] Passing = { "mouseOver", "pressed", "hovered", "tooltipOwner", "focused", "drag", "resizing", "shown", "hudRepeat", "Anchor" };
        private static readonly Dictionary<uint, string> StateWords = CollectStateWords();

        /// <param name="hud">Null outside the world, where only the mod interface is described.</param>
        public static List<string> Describe(HudController hud, bool inPortalSpace = false, ModUiHost mods = null)
        {
            var byElement = new Dictionary<UiElement, string>();
            var byId = new Dictionary<uint, string>();
            if (hud != null)
                CollectNames(hud, byElement, byId);
            var modRoot = mods?.OutlineRoot;
            var modDialog = mods?.OutlineDialogRoot;
            if (modRoot != null)
            {
                foreach (var (element, name) in mods.OutlineNames())
                {
                    if (element != null)
                        byElement.TryAdd(element, name);
                }
            }

            var lines = new List<string>();
            if (hud != null)
            {
                Write(hud.RootElement, hud.RootElement, null, 0, false, hud.RootElement.Bounds);
                foreach (var dialog in hud.DialogWindows)
                {
                    var request = dialog.Request;
                    lines.Add($"dialog {request.Type}{(request.Modal ? " modal" : string.Empty)} {Quote(request.Text)}");
                    if (dialog.Host.RootElement is UiElement dialogRoot)
                        Write(dialogRoot, dialogRoot, dialog, 1, false, dialogRoot.Bounds);
                }
            }
            if (modRoot != null)
                Write(modRoot, modRoot, null, 0, false, modRoot.Bounds);
            if (modDialog != null)
            {
                lines.Add($"modDialog {Quote(mods.OutlineDialogText)}");
                Write(modDialog, modDialog, null, 1, false, modDialog.Bounds);
            }
            if (hud != null)
                lines.Insert(0, Status(hud, byElement, inPortalSpace));
            return lines;

            void Write(UiElement element, UiElement root, HudDialog owner, int depth, bool inButton, UiRect clip)
            {
                if (!element.Visible)
                    return;
                // scrolled out of a list, so not on screen
                var area = element.Bounds;
                if (area.Width > 0 && area.Height > 0 && !clip.Contains(area.X + area.Width / 2, area.Y + area.Height / 2))
                    return;
                if (element.ClipChildren)
                    clip = area;

                var name = byElement.GetValueOrDefault(element) ?? byId.GetValueOrDefault(element.ElementId);
                if (IsSlot(element))
                {
                    if (Slot(element, name, depth) is string slot)
                        lines.Add(slot);
                    return;
                }

                var state = StateName(element.StateId, name);
                var tooltip = element.EffectiveTooltipText;
                // a button's pictures have pressed states of their own
                var button = inButton ? element.Clicked != null : UiAutomation.IsInteractive(element);
                var meter = element.Type == MeterType ? $"fill {Percent(element.FillFraction)}" : null;
                var drawn = hud?.DrawnLines(element).ToList() ?? new List<string>();
                var slider = hud?.SliderPosition(element) ?? mods?.SliderPosition(element);
                var says = !string.IsNullOrEmpty(element.Text) || !string.IsNullOrEmpty(tooltip) || button || meter != null
                    || slider != null || drawn.Count > 0 || state != null;

                var start = lines.Count;
                foreach (var child in element.Children)
                    Write(child, root, owner, says || name != null ? depth + 1 : depth, inButton || button, clip);
                foreach (var line in drawn)
                    lines.Add($"{new string(' ', (depth + 1) * 2)}{line}");
                // a named element with nothing to say is only worth a line as the heading of what it holds
                if (!says && (name == null || lines.Count == start))
                    return;

                var head = $"{new string(' ', depth * 2)}{name ?? $"#{element.ElementId:X8}"}";
                if (!string.IsNullOrEmpty(element.Text))
                    head += $" {Quote(element.Text)}";
                if (!string.IsNullOrEmpty(tooltip))
                    head += $" tip={Quote(tooltip)}";
                if (state != null)
                    head += $" [{state}]";
                if (meter != null)
                    head += $" {meter}";
                if (slider is float position)
                    head += $" at {Percent(position)}";
                var empty = element.Children.Count(IsEmptySlot);
                if (empty > 0)
                    head += $" {empty} empty slots";
                var bounds = element.Bounds;
                head += $" @{bounds.X},{bounds.Y} {bounds.Width}x{bounds.Height}";
                if (button)
                {
                    var (x, y) = (bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2);
                    // the mod interface is over the HUD and its dialogs
                    var reached = root == modRoot || root == modDialog
                        ? (root == modDialog || modDialog == null) && root.HitTest(x, y) is { } hit && UiAutomation.IsDescendantOrSelf(hit, element)
                        : hud.PressReaches(element, root, owner, x, y) && mods?.Covers(x, y) != true;
                    head += !UiAutomation.IsEffectivelyEnabled(element) ? " button (disabled)" : reached ? " button" : " button (covered)";
                }
                lines.Insert(start, head);
            }
        }

        /// <summary>
        /// The lines of <paramref name="current"/> that <paramref name="previous"/> didn't have (+) and the reverse (-), each
        /// with the window it is in. Where an element sits and how far off a radar blip is don't count as changes, and the
        /// chat is left to <see cref="Said"/>.
        /// </summary>
        public static List<string> Changes(IReadOnlyList<string> previous, IReadOnlyList<string> current)
        {
            var before = Keyed(previous.Where(line => !IsSaid(line)).ToList()).ToList();
            var after = Keyed(current.Where(line => !IsSaid(line)).ToList()).ToList();
            var changes = Missing(before, after).Select(line => $"- {line}").ToList();
            changes.AddRange(Missing(after, before).Select(line => $"+ {line}"));
            return changes;

            static IEnumerable<string> Keyed(IReadOnlyList<string> lines)
            {
                var window = string.Empty;
                foreach (var line in lines)
                {
                    var text = Regex.Replace(line.Trim(), @" @-?\d+,-?\d+ \d+x\d+", string.Empty);
                    if (text.StartsWith("blip ", StringComparison.Ordinal))
                        text = Regex.Replace(text, @", \d+ m [a-z]+( [a-z]+)*", string.Empty);
                    // the windows are the lines indented once; the screen's and the dialogs' own lines are not in one
                    if (!line.StartsWith(' '))
                        window = string.Empty;
                    else if (line.Length > 2 && line[2] != ' ')
                        window = text.Split(' ')[0];
                    yield return window.Length == 0 || text.StartsWith(window, StringComparison.Ordinal) ? text : $"{window}: {text}";
                }
            }

            // the lines of the first that the second has fewer of
            static IEnumerable<string> Missing(List<string> from, List<string> other)
            {
                var counts = other.GroupBy(line => line).ToDictionary(g => g.Key, g => g.Count());
                foreach (var line in from)
                {
                    if (counts.TryGetValue(line, out var count) && count > 0)
                        counts[line] = count - 1;
                    else
                        yield return line;
                }
            }
        }

        /// <summary>
        /// The messages a chat tab got after it had been given <paramref name="since"/> of them, those that scrolled off
        /// unread too, a run of the same one as one line with its count.
        /// </summary>
        public static List<string> Said(ChatTab tab, int since)
        {
            var told = new List<string>();
            var count = 0;
            var last = string.Empty;
            foreach (var line in tab.Lines.TakeLast(tab.LinesAdded - since))
            {
                var text = $"+ chatPanel: said \"{line.Text.Trim()}\"";
                if (text == last)
                    told[^1] = $"{text} x{++count}";
                else
                {
                    told.Add(last = text);
                    count = 1;
                }
            }
            return told;
        }

        private static bool IsSaid(string line) => line.TrimStart().StartsWith("said \"", StringComparison.Ordinal);

        // what a player takes in at a glance: the lamps, the stance and what is selected
        private static string Status(HudController hud, Dictionary<UiElement, string> byElement, bool inPortalSpace)
        {
            var named = byElement.Where(p => UiAutomation.IsEffectivelyVisible(p.Key)).OrderBy(p => p.Key.Bounds.X).ToList();
            var lamps = named.Where(p => p.Value.EndsWith("Lamp", StringComparison.Ordinal) && p.Key.StateId != UiElement.StateDisabled)
                .Select(p => StateName(p.Key.StateId, p.Value) is var state && state != "lit" ? state : $"{p.Value[..^4]} lit");
            var parts = new List<string> { string.Join(", ", lamps) };
            if (inPortalSpace)
                parts.Insert(0, "in portal space");
            if (named.FirstOrDefault(p => p.Value.StartsWith("stance", StringComparison.Ordinal)).Value is string stance)
                parts.Add($"stance {stance["stance".Length..].ToLowerInvariant()}");
            if (hud.SelectionName is { Text.Length: > 0 } selected && UiAutomation.IsEffectivelyVisible(selected))
            {
                var health = hud.SelectionHealth is { } meter && UiAutomation.IsEffectivelyVisible(meter) ? $" at {Percent(meter.FillFraction)}" : string.Empty;
                parts.Add($"selected {Quote(selected.Text)}{health}");
            }
            return $"status: {string.Join("; ", parts)}";
        }

        private static IEnumerable<UiElement> Subtree(UiElement element) =>
            element.Children.SelectMany(Subtree).Prepend(element);

        private static bool HasIcon(UiElement element) =>
            element.Children.Any(c => c.ElementId == UiElement.ItemSlotIconChildId);

        // a side pack's slot is one level above its icon, and has the tooltip
        private static bool IsSlot(UiElement element) =>
            HasIcon(element) || element.TooltipText != null && element.Children.Count(HasIcon) == 1;

        private static bool IsEmptySlot(UiElement element) =>
            element.Visible && IsSlot(element) && element.IsItemSlotEmpty;

        /// <summary>One line for an item or spell slot and what is drawn over its icon; null for a bare empty one.</summary>
        private static string Slot(UiElement slot, string name, int depth)
        {
            var empty = IsEmptySlot(slot);
            var tooltip = slot.EffectiveTooltipText;
            if (empty && string.IsNullOrEmpty(tooltip))
                return null;

            var marks = new List<string>();
            foreach (var child in Subtree(slot).Where(UiAutomation.IsEffectivelyVisible))
            {
                switch (child.ElementId)
                {
                    case UiElement.ItemSlotSelectedChildId: marks.Add("selected"); break;
                    case UiElement.ItemSlotOpenContainerId: marks.Add("open"); break;
                    case UiElement.ItemSlotGhostId: marks.Add("ghosted"); break;
                    case UiElement.ItemSlotQuantityId when !string.IsNullOrEmpty(child.Text): marks.Add($"x{child.Text}"); break;
                    case UiElement.ItemSlotCapacityBarId: marks.Add($"capacity {Percent(child.FillFraction)}"); break;
                    case UiElement.ItemSlotStructureBarId: marks.Add($"condition {Percent(child.FillFraction)}"); break;
                    case UiElement.ItemSlotDragAcceptId: marks.Add(StateName(child.StateId, null) ?? "drag mark"); break;
                    case UiElement.ItemSlotNumeralId:
                        var key = Array.IndexOf(child.ShortcutNumeralTextures ?? Array.Empty<uint>(), child.ImageTextureId);
                        if (key < 0)
                            key = Array.IndexOf(child.ShortcutNumeralAltTextures ?? Array.Empty<uint>(), child.ImageTextureId);
                        if (key >= 0)
                            marks.Add($"key {key + 1}");
                        break;
                    case >= UiElement.ItemSlotCooldownFirstId and <= UiElement.ItemSlotCooldownLastId: marks.Add("cooling down"); break;
                }
            }

            var bounds = slot.Bounds;
            var head = $"{new string(' ', depth * 2)}{name ?? (empty ? "empty slot" : "item")}";
            if (!string.IsNullOrEmpty(tooltip))
                head += empty ? $" tip={Quote(tooltip)}" : $" {Quote(tooltip)}";
            if (marks.Count > 0)
                head += $" [{string.Join(", ", marks)}]";
            return $"{head} @{bounds.X},{bounds.Y} {bounds.Width}x{bounds.Height}";
        }

        private static void CollectNames(HudController hud, Dictionary<UiElement, string> byElement, Dictionary<uint, string> byId)
        {
            foreach (var field in typeof(HudController).GetFields(Fields))
            {
                if (field.IsLiteral)
                {
                    if (field.FieldType == typeof(uint) && field.Name.EndsWith("Id", StringComparison.Ordinal)
                        && !field.Name.Contains("Texture") && !field.Name.Contains("Font"))
                        byId.TryAdd((uint)field.GetRawConstantValue(), field.Name[..^2]);
                }
                else if (field.FieldType == typeof(UiElement))
                {
                    Name(field, hud, null);
                }
                else if (field.FieldType.Namespace == typeof(HudController).Namespace && field.GetValue(hud) is object part)
                {
                    foreach (var inner in part.GetType().GetFields(Fields))
                    {
                        if (!inner.IsLiteral && inner.FieldType == typeof(UiElement))
                            Name(inner, part, field.Name);
                    }
                }
            }

            void Name(FieldInfo field, object owner, string ownerName)
            {
                if (Array.Exists(Passing, p => field.Name.StartsWith(p, StringComparison.OrdinalIgnoreCase))
                    || field.GetValue(field.IsStatic ? null : owner) is not UiElement element)
                    return;

                var name = field.Name.EndsWith("El", StringComparison.Ordinal) ? field.Name[..^2] : field.Name;
                byElement.TryAdd(element, ownerName == null ? name : $"{ownerName}.{name}");
            }
        }

        // "BurdenStateWayOver" reads as "burden way over"
        private static Dictionary<uint, string> CollectStateWords()
        {
            var words = new Dictionary<uint, string>();
            foreach (var field in typeof(HudController).GetFields(Fields).Concat(typeof(UiElement).GetFields(Fields)))
            {
                if (field.IsLiteral && field.FieldType == typeof(uint) && field.Name.Contains("State"))
                {
                    var name = Regex.Replace(field.Name.Replace("State", string.Empty), "(?<=[a-z])(?=[A-Z])", " ");
                    words.TryAdd((uint)field.GetRawConstantValue(), name.ToLowerInvariant());
                }
            }
            return words;
        }

        private static string StateName(uint state, string name)
        {
            var lamp = name != null && name.EndsWith("Lamp", StringComparison.Ordinal);
            return state switch
            {
                0u or UiElement.StateNormal or UiElement.StateTabUnselected => lamp ? "lit" : null,
                UiElement.StateHover => "hover",
                UiElement.StatePressed => "pressed",
                UiElement.StateFocused => "focused",
                UiElement.StateSelected or UiElement.StateTabSelected => "selected",
                UiElement.StateSelectedHover => "selected hover",
                UiElement.StateSelectedPressed => "selected pressed",
                UiElement.StateDisabled => lamp ? "dim" : "disabled",
                // a state without a name here tells a reader nothing
                _ => StateWords.GetValueOrDefault(state)
            };
        }

        private static string Percent(float fraction) => $"{MathF.Round(Math.Clamp(fraction, 0f, 1f) * 100f)}%";

        private static string Quote(string text)
        {
            text = (text ?? string.Empty).Replace('\n', ' ').Replace("\r", string.Empty);
            return $"\"{(text.Length > MaxTextLength ? text[..MaxTextLength] + "..." : text)}\"";
        }
    }
}
