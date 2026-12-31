using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

using Mag_ACClient.Mods;
using Mag_ACClient.Mods.UI;

namespace Mag_ACClient.UI
{
    public sealed partial class ModUiHost
    {
        // The bar is the indicator lamps panel, with its lamps replaced by the mods' entries.
        private const uint LampsPanelId = 0x10000611u;
        private const uint LogoutLampId = 0x100000FAu;
        private const uint BuffsLampId = 0x100000F5u;
        private const uint LampHighlightId = 0x100000F2u;
        private const uint LockedFrameFirstTextureId = 0x060074BFu;
        private const uint LockedFrameLastTextureId = 0x060074C6u;
        private const int BarSlotSize = 20;
        private const int BarPadding = 5;

        // the Credits button of character select
        private static (uint Layout, uint Element) ModsButtonElement => (PregameController.LayoutCharSelect, 0x100003A3u);

        private readonly List<ManagedBarEntry> shownBarEntries = new List<ManagedBarEntry>();
        // weak: a slot's handler holds its entry, which must stay collectible once its mod is unloaded
        private readonly ConditionalWeakTable<ManagedBarEntry, UiElement> barSlots = new ConditionalWeakTable<ManagedBarEntry, UiElement>();
        private UiElement barElement;
        private UiElement barBackground;
        private UiElement modsButton;
        private bool movingBar;

        public ModBarOrientation BarOrientation
        {
            get => savedLayout.BarOrientation;
            set { savedLayout.BarOrientation = value; SaveLayout(); }
        }

        public float BarOpacity
        {
            get => savedLayout.BarOpacity;
            set { savedLayout.BarOpacity = Math.Clamp(value, 0.25f, 1f); SaveLayout(); }
        }

        /// <summary>
        /// Beside the indicator lamps panel.
        /// </summary>
        public (int X, int Y) DefaultBarPosition { get; set; } = (150, 0);

        public (int X, int Y) BarPosition
        {
            get => (savedLayout.BarX ?? DefaultBarPosition.X, savedLayout.BarY ?? DefaultBarPosition.Y);
            set { savedLayout.BarX = value.X; savedLayout.BarY = value.Y; SaveLayout(); }
        }

        public IModBarEntry RegisterBarEntry(string modId, ModBarEntryOptions options)
        {
            options ??= new ModBarEntryOptions();
            var entry = new ManagedBarEntry(this, modId, options);
            if (savedLayout.PinnedEntries.TryGetValue(entry.FullKey, out var pinned))
                entry.PinnedToBar = pinned;
            barEntries.Add(entry);
            // Sort by group's minimum Order first (so Mod Manager Order=-1000 is always first), keeping same-group entries adjacent.
            var groupOrder = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < barEntries.Count; i++)
            {
                var be = barEntries[i];
                if (!groupOrder.TryGetValue(be.GroupId, out var minOrd) || be.Order < minOrd)
                    groupOrder[be.GroupId] = be.Order;
            }
            barEntries.Sort((a, b) =>
            {
                var go = groupOrder[a.GroupId].CompareTo(groupOrder[b.GroupId]);
                if (go != 0)
                    return go;
                var g = string.Compare(a.GroupId, b.GroupId, StringComparison.OrdinalIgnoreCase);
                if (g != 0)
                    return g;
                var o = a.Order.CompareTo(b.Order);
                return o != 0 ? o : string.Compare(a.Title, b.Title, StringComparison.OrdinalIgnoreCase);
            });
            return entry;
        }

        public IReadOnlyList<IModBarEntry> GetBarEntries() => barEntries.ToArray();

        /// <summary>Does what clicking the entry does. False when there is none, as with mods off.</summary>
        public bool ClickBarEntry(string modId, string entryId)
        {
            var entry = barEntries.Find(e => string.Equals(e.FullKey, $"{modId}:{entryId}", StringComparison.OrdinalIgnoreCase));
            entry?.OnClick?.Invoke();
            return entry != null;
        }

        public void SetEntryPinned(string modId, string entryId, bool pinned)
        {
            var key = $"{modId}:{entryId}";
            savedLayout.PinnedEntries[key] = pinned;
            for (var i = 0; i < barEntries.Count; i++)
                if (string.Equals(barEntries[i].FullKey, key, StringComparison.OrdinalIgnoreCase))
                    barEntries[i].PinnedToBar = pinned;
            SaveLayout();
        }

        public void ResetBarPosition()
        {
            savedLayout.BarX = null;
            savedLayout.BarY = null;
            SaveLayout();
        }

        private void RemoveBarEntry(ManagedBarEntry entry)
        {
            barEntries.Remove(entry);
            shownBarEntries.Remove(entry);
            if (modsButton != null)
                modsButton.Clicked = null;
            barSlots.TryGetValue(entry, out var slot);
            DropElements(slot);
        }

        // The bar in the world, and at character select one button for its first entry.
        private void ArrangeBar(UiRect screen)
        {
            shownBarEntries.Clear();
            foreach (var entry in barEntries)
                if (entry.PinnedToBar && (currentPhase == ClientPhase.InWorld || entry.ShowInPregame))
                    shownBarEntries.Add(entry);

            barElement?.Children.RemoveAll(child => child.ElementId == LogoutLampId);
            if (shownBarEntries.Count == 0)
                return;

            if (currentPhase == ClientPhase.Pregame)
                ArrangeModsButton(screen, shownBarEntries[0]);
            else
                ArrangeModBar(screen);
        }

        private void ArrangeModsButton(UiRect screen, ManagedBarEntry first)
        {
            if (!ShowPregameModsButton)
                return;

            if (modsButton == null)
            {
                modsButton = Load(ModsButtonElement);
                if (modsButton == null)
                    return;
                PassChildrenThrough(modsButton);
                modsButton.Text = "MODS";
            }

            modsButton.Clicked = _ => first.OnClick?.Invoke();
            modsButton.MouseVisible = PregameModsButtonInteractive;
            Put(root, modsButton, screen, PregameModsButtonRect ?? new UiRect(12, 12, modsButton.AuthoredWidth, modsButton.AuthoredHeight));
        }

        private void ArrangeModBar(UiRect screen)
        {
            if (barElement == null)
            {
                barElement = Load((ChatWindowsLayoutId, LampsPanelId));
                if (barElement == null)
                    return;

                // only the two frames stay: the drag bars of the unlocked one, and the locked one's pictures
                barElement.Children.RemoveAll(child => child.Type != UiElement.DragbarElementType
                    && (child.ImageTextureId < LockedFrameFirstTextureId || child.ImageTextureId > LockedFrameLastTextureId));
                barElement.MinWidth = barElement.MinHeight = barElement.MaxWidth = barElement.MaxHeight = 0;
                barElement.Visible = true;

                // what is behind a chat window's log
                barBackground = Load((ChatWindowsLayoutId, ChatWindowId))?.FindById(ChatWindowContentId);
                if (barBackground != null)
                {
                    barBackground.Children.Clear();
                    barBackground.MouseVisible = false;
                    barBackground.MinWidth = barBackground.MinHeight = barBackground.MaxWidth = barBackground.MaxHeight = 0;
                    barElement.AddChild(Unplaced(barBackground));
                }
            }

            var horizontal = savedLayout.BarOrientation == ModBarOrientation.Horizontal;
            var length = BarPadding * 2 + shownBarEntries.Count * BarSlotSize;
            var across = BarPadding * 2 + BarSlotSize;
            var width = horizontal ? length : across;
            var height = horizontal ? across : length;
            var (barX, barY) = BarPosition;
            var rect = new UiRect(Math.Clamp(barX, 0, Math.Max(0, screen.Width - width)), Math.Clamp(barY, 0, Math.Max(0, screen.Height - height)), width, height);

            Put(root, barElement, screen, rect);
            barElement.SurfaceOpacity = savedLayout.BarOpacity;
            foreach (var part in barElement.Children)
                if (part != barBackground)
                    part.ApplyFloatyLockState(IsLayoutLocked);
            if (barBackground != null)
            {
                barBackground.AuthoredX = barBackground.AuthoredY = BarPadding;
                barBackground.ResizeAuthored(width - BarPadding * 2, height - BarPadding * 2);
            }

            for (var i = 0; i < shownBarEntries.Count; i++)
            {
                if (SlotFor(shownBarEntries[i]) is not { } slot)
                    return;

                var offset = BarPadding + i * BarSlotSize;
                slot.AuthoredX = horizontal ? offset : BarPadding;
                slot.AuthoredY = horizontal ? BarPadding : offset;
                barElement.AddChild(slot);
            }
        }

        private UiElement SlotFor(ManagedBarEntry entry)
        {
            if (!barSlots.TryGetValue(entry, out var slot))
            {
                // the lamps come with the panel's base element, so they are taken from a panel of their own
                var panel = Load((ChatWindowsLayoutId, LampsPanelId));
                slot = panel?.FindById(LogoutLampId);
                var highlight = panel?.FindById(BuffsLampId)?.FindById(LampHighlightId);
                if (slot == null || highlight == null)
                    return null;
                Unplaced(slot);

                // a button by its press sounds, which shows the entry's icon instead of the logout lamp's picture
                slot.Children.Clear();
                slot.ImageTextureId = 0;
                slot.HasPressedState = true;
                slot.KeepOnlyStateSounds();
                slot.Clicked = _ => entry.OnClick?.Invoke();

                var icon = new UiElement { MouseVisible = false, AuthoredWidth = BarSlotSize, AuthoredHeight = BarSlotSize, HorizontalJustification = 1u, VerticalJustification = 1u };
                Stretch(icon);
                slot.AddChild(icon);

                highlight.SetState(UiElement.StatePressed);
                highlight.MouseVisible = false;
                // over the icon
                Unplaced(highlight).ZLevel = -1;
                slot.AddChild(highlight);
                barSlots.Add(entry, slot);
            }

            slot.TooltipText = entry.Tooltip;
            var picture = slot.Children[0];
            picture.ImageTextureId = entry.EffectiveIconTextureId;
            // a smaller icon keeps its size, in the middle of the button
            var size = picture.ImageTextureId != 0 && activeTextureSize != null ? activeTextureSize(picture.ImageTextureId) : default;
            picture.AuthoredWidth = size.Width > 0 ? Math.Min(size.Width, BarSlotSize) : BarSlotSize;
            picture.AuthoredHeight = size.Height > 0 ? Math.Min(size.Height, BarSlotSize) : BarSlotSize;
            picture.AuthoredX = (BarSlotSize - picture.AuthoredWidth) / 2;
            picture.AuthoredY = (BarSlotSize - picture.AuthoredHeight) / 2;
            // an entry without an icon shows its initial
            picture.Text = picture.ImageTextureId == 0 && !string.IsNullOrEmpty(entry.Title) ? entry.Title[..1] : null;
            return slot;
        }

        private void SyncBarLooks(UiElement hovered)
        {
            foreach (var entry in shownBarEntries)
                if (barSlots.TryGetValue(entry, out var slot))
                    slot.Children[1].Visible = UiAutomation.IsDescendantOrSelf(hovered, slot) || pressedElement == slot;

            if (modsButton != null && shownBarEntries.Count > 0)
                modsButton.SyncButtonState(true, UiAutomation.IsDescendantOrSelf(hovered, modsButton), pressedElement == modsButton);
        }
    }
}
