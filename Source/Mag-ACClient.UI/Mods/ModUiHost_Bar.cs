using System;
using System.Collections.Generic;

using Mag_ACClient.Mods;
using Mag_ACClient.Mods.UI;

namespace Mag_ACClient.UI
{
    public sealed partial class ModUiHost
    {
        // Matched to the retail EoR Indicators bar (<INDI> 0x10000611: 30px tall = 5px 8-slice frame + flush 20x20 icon tiles + 5px frame).
        private const int BarButtonSize = 20;
        private const int BarIconSize = 20;
        private const int BarPadding = 5;
        private const int BarSpacing = 0;

        private readonly List<(UiRect Rect, ManagedBarEntry Entry, List<ManagedBarEntry> GroupEntries)> barButtonSlots = new List<(UiRect, ManagedBarEntry, List<ManagedBarEntry>)>();
        private readonly List<ManagedBarEntry> visibleBarEntriesScratch = new List<ManagedBarEntry>();
        private readonly List<(ManagedBarEntry Primary, List<ManagedBarEntry> Group)> groupedBarScratch = new List<(ManagedBarEntry, List<ManagedBarEntry>)>();
        private readonly Dictionary<string, List<ManagedBarEntry>> barByGroupScratch = new Dictionary<string, List<ManagedBarEntry>>(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> barGroupOrderScratch = new List<string>();
        private readonly List<List<ManagedBarEntry>> barGroupListPool = new List<List<ManagedBarEntry>>();
        private UiRect barBounds;
        private bool draggingBar;
        private int barDragOffX;
        private int barDragOffY;
        private string openFlyoutGroupId;
        private UiRect flyoutRect;
        private readonly List<(UiRect Rect, ManagedBarEntry Entry)> flyoutSlots = new List<(UiRect, ManagedBarEntry)>();

        public ModBarOrientation BarOrientation
        {
            get => savedLayout.BarOrientation;
            set { savedLayout.BarOrientation = value; SaveLayout(); }
        }

        public ModBarGroupingMode BarGrouping
        {
            get => savedLayout.BarGrouping;
            set { savedLayout.BarGrouping = value; SaveLayout(); }
        }

        public float BarOpacity
        {
            get => savedLayout.BarOpacity;
            set { savedLayout.BarOpacity = Math.Clamp(value, 0.25f, 1f); SaveLayout(); }
        }

        public (int X, int Y) BarPosition
        {
            get => (savedLayout.BarX, savedLayout.BarY);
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
            savedLayout.BarX = 16;
            savedLayout.BarY = 16;
            SaveLayout();
        }

        private void RemoveBarEntry(ManagedBarEntry entry)
        {
            barEntries.Remove(entry);
            if (openFlyoutGroupId == entry.GroupId)
                openFlyoutGroupId = null;
        }

        private void DrawModBar(UiDrawList list, Func<uint, UiFont> resolveFont, UiFont font, UiRect clip, ClientPhase phase)
        {
            barButtonSlots.Clear();
            flyoutSlots.Clear();
            barBounds = default;

            if (phase is ClientPhase.EnteringWorld or ClientPhase.LoggingOut)
            {
                openFlyoutGroupId = null;
                return;
            }

            var visibleEntries = visibleBarEntriesScratch;
            visibleEntries.Clear();
            for (var i = 0; i < barEntries.Count; i++)
            {
                var e = barEntries[i];
                if (!e.PinnedToBar)
                    continue;
                if (phase != ClientPhase.InWorld && !e.ShowInPregame)
                    continue;
                visibleEntries.Add(e);
            }

            if (visibleEntries.Count == 0)
            {
                openFlyoutGroupId = null;
                return;
            }

            // Character Select "MODS" button placed next to CREDITS matching its exact retail size and art.
            if (phase == ClientPhase.Pregame)
            {
                if (!ShowPregameModsButton)
                    return;

                var primary = visibleEntries[0];
                if (PregameModsButtonRect.HasValue)
                {
                    var preRect = PregameModsButtonRect.Value;
                    barBounds = preRect;
                    barButtonSlots.Add((preRect, primary, visibleEntries));
                    var hov = PregameModsButtonInteractive && preRect.Contains(lastMouseX, lastMouseY);
                    var preFont = resolveFont?.Invoke(PregameButtonFontId) ?? font;
                    ModAcTheme.DrawPregameButton(list, preFont, preRect, "MODS", PregameButtonTextColor, clip, hov, primary.IsActive);
                    if (hov)
                        activeTooltip = primary.Tooltip;
                }
                else
                {
                    var preRect = new UiRect(12, 12, 68, 24);
                    barBounds = preRect;
                    barButtonSlots.Add((preRect, primary, visibleEntries));
                    var hov = preRect.Contains(lastMouseX, lastMouseY);
                    ModAcTheme.DrawButton(list, font, preRect, "Mods", primary.EffectiveIconTextureId, 16, clip, 0.95f, hov, false, primary.IsActive, true, true);
                    if (hov)
                        activeTooltip = primary.Tooltip;
                }
                return;
            }

            var grouped = BuildBarDisplayItems(visibleEntries);
            var horiz = savedLayout.BarOrientation == ModBarOrientation.Horizontal;
            var alpha = savedLayout.BarOpacity;
            var barLocked = IsBarLocked;

            var btnCount = grouped.Count;
            var mainLen = BarPadding * 2 + btnCount * BarButtonSize + Math.Max(0, btnCount - 1) * BarSpacing;
            var crossLen = BarPadding * 2 + BarButtonSize;

            var w = horiz ? mainLen : crossLen;
            var h = horiz ? crossLen : mainLen;
            savedLayout.BarX = Math.Clamp(savedLayout.BarX, 0, Math.Max(0, viewportWidth - w));
            savedLayout.BarY = Math.Clamp(savedLayout.BarY, 0, Math.Max(0, viewportHeight - h));
            barBounds = new UiRect(savedLayout.BarX, savedLayout.BarY, w, h);

            // Retail LockUI border match: thinner locked border when UI is locked, thick draggable border when unlocked.
            ModAcTheme.DrawWindowFrame(list, barBounds, clip, alpha, unlocked: !barLocked);

            var cursor = horiz ? barBounds.X + BarPadding : barBounds.Y + BarPadding;
            string prevGroup = null;
            for (var i = 0; i < grouped.Count; i++)
            {
                var (primary, groupList) = grouped[i];
                var btnRect = horiz
                    ? new UiRect(cursor, barBounds.Y + BarPadding, BarButtonSize, BarButtonSize)
                    : new UiRect(barBounds.X + BarPadding, cursor, BarButtonSize, BarButtonSize);

                if (prevGroup != null && !string.Equals(prevGroup, primary.GroupId, StringComparison.OrdinalIgnoreCase))
                {
                    if (horiz)
                        list.AddSolid(new UiRect(btnRect.X - 1, btnRect.Y + 2, 1, btnRect.Height - 4), ModAcTheme.BorderGold.WithAlpha(alpha * 0.7f), clip);
                    else
                        list.AddSolid(new UiRect(btnRect.X + 2, btnRect.Y - 1, btnRect.Width - 4, 1), ModAcTheme.BorderGold.WithAlpha(alpha * 0.7f), clip);
                }
                prevGroup = primary.GroupId;

                var anyActive = primary.IsActive;
                if (groupList.Count > 1)
                    for (var g = 0; g < groupList.Count; g++)
                        if (groupList[g].IsActive)
                            anyActive = true;

                var hov = btnRect.Contains(lastMouseX, lastMouseY);
                ModAcTheme.DrawBarSlot(list, btnRect, primary.EffectiveIconTextureId, BarIconSize, clip, alpha, hov, anyActive);

                var badge = !string.IsNullOrEmpty(primary.BadgeText)
                    ? primary.BadgeText
                    : (groupList.Count > 1 ? groupList.Count.ToString() : string.Empty);
                if (!string.IsNullOrEmpty(badge) && font != null)
                {
                    var badgeRect = new UiRect(btnRect.Right - 12, btnRect.Bottom - 11, 12, 11);
                    list.AddSolid(badgeRect, ModAcTheme.TitleBgActive.WithAlpha(alpha), clip);
                    ModAcTheme.DrawText(list, font, badge, badgeRect.X + 1, badgeRect.Y - 1, 12, ModAcTheme.TextGold, clip);
                }

                if (hov)
                    activeTooltip = groupList.Count > 1 ? $"{primary.Title} ({groupList.Count} views)" : primary.Tooltip;

                barButtonSlots.Add((btnRect, primary, groupList));
                cursor += BarButtonSize + BarSpacing;
            }

            if (!string.IsNullOrEmpty(openFlyoutGroupId))
                DrawBarFlyout(list, font, clip, alpha);
        }

        private void DrawBarFlyout(UiDrawList list, UiFont font, UiRect clip, float alpha)
        {
            for (var i = 0; i < barButtonSlots.Count; i++)
            {
                var (anchor, _, groupList) = barButtonSlots[i];
                if (!string.Equals(groupList[0].GroupId, openFlyoutGroupId, StringComparison.OrdinalIgnoreCase) || groupList.Count <= 1)
                    continue;

                const int ItemW = 168;
                const int ItemH = 22;
                var h = groupList.Count * ItemH + 12;
                var fx = Math.Clamp(anchor.X, 2, Math.Max(2, viewportWidth - ItemW - 2));
                var fy = anchor.Bottom + h <= viewportHeight ? anchor.Bottom + 2 : Math.Max(2, anchor.Y - h - 2);
                flyoutRect = new UiRect(fx, fy, ItemW, h);
                ModAcTheme.DrawWindowFrame(list, flyoutRect, clip, alpha, unlocked: false, opaqueStone: true);

                for (var j = 0; j < groupList.Count; j++)
                {
                    var e = groupList[j];
                    var row = new UiRect(flyoutRect.X + 6, flyoutRect.Y + 6 + j * ItemH, ItemW - 12, ItemH);
                    var hov = row.Contains(lastMouseX, lastMouseY);
                    ModAcTheme.DrawButton(list, font, row, e.Title, e.EffectiveIconTextureId, 16, clip, alpha, hov, false, e.IsActive, false, true);
                    flyoutSlots.Add((row, e));
                }
                return;
            }
            openFlyoutGroupId = null;
        }

        private List<(ManagedBarEntry Primary, List<ManagedBarEntry> Group)> BuildBarDisplayItems(List<ManagedBarEntry> visibleEntries)
        {
            groupedBarScratch.Clear();
            var poolIdx = 0;
            List<ManagedBarEntry> RentGroupList()
            {
                if (poolIdx < barGroupListPool.Count)
                {
                    var reused = barGroupListPool[poolIdx++];
                    reused.Clear();
                    return reused;
                }
                var created = new List<ManagedBarEntry>();
                barGroupListPool.Add(created);
                poolIdx++;
                return created;
            }

            if (savedLayout.BarGrouping == ModBarGroupingMode.InlineGrouped)
            {
                for (var i = 0; i < visibleEntries.Count; i++)
                {
                    var single = RentGroupList();
                    single.Add(visibleEntries[i]);
                    groupedBarScratch.Add((visibleEntries[i], single));
                }
                return groupedBarScratch;
            }

            barByGroupScratch.Clear();
            barGroupOrderScratch.Clear();
            for (var i = 0; i < visibleEntries.Count; i++)
            {
                var e = visibleEntries[i];
                if (!barByGroupScratch.TryGetValue(e.GroupId, out var list))
                {
                    list = RentGroupList();
                    barByGroupScratch[e.GroupId] = list;
                    barGroupOrderScratch.Add(e.GroupId);
                }
                list.Add(e);
            }

            for (var i = 0; i < barGroupOrderScratch.Count; i++)
            {
                var grp = barByGroupScratch[barGroupOrderScratch[i]];
                groupedBarScratch.Add((grp[0], grp));
            }
            return groupedBarScratch;
        }

        private bool HandleModBarMouseDown(int x, int y, ModMouseButton button, ModKeyModifiers mods)
        {
            if (!string.IsNullOrEmpty(openFlyoutGroupId) && flyoutRect.Contains(x, y))
            {
                if (button == ModMouseButton.Left)
                {
                    for (var i = 0; i < flyoutSlots.Count; i++)
                        if (flyoutSlots[i].Rect.Contains(x, y))
                        {
                            flyoutSlots[i].Entry.OnClick?.Invoke();
                            openFlyoutGroupId = null;
                            return true;
                        }
                }
                return true;
            }

            if (barBounds.IsEmpty || !barBounds.Contains(x, y))
            {
                openFlyoutGroupId = null;
                return false;
            }

            if (currentPhase == ClientPhase.Pregame && !PregameModsButtonInteractive)
                return false;

            for (var i = 0; i < barButtonSlots.Count; i++)
            {
                var (rect, primary, groupList) = barButtonSlots[i];
                if (!rect.Contains(x, y))
                    continue;

                if (button == ModMouseButton.Left)
                {
                    if (groupList.Count > 1 && currentPhase == ClientPhase.InWorld)
                        openFlyoutGroupId = string.Equals(openFlyoutGroupId, primary.GroupId, StringComparison.OrdinalIgnoreCase) ? null : primary.GroupId;
                    else
                    {
                        openFlyoutGroupId = null;
                        primary.OnClick?.Invoke();
                    }
                    return true;
                }
            }

            // Unlocked retail border drag: clicking the 5px frame edge moves the bar just like retail <INDI>.
            if (button == ModMouseButton.Left && !IsBarLocked && currentPhase == ClientPhase.InWorld)
            {
                draggingBar = true;
                barDragOffX = x - savedLayout.BarX;
                barDragOffY = y - savedLayout.BarY;
                return true;
            }

            return true;
        }

        private bool HandleModBarMouseMove(int x, int y)
        {
            if (!draggingBar)
                return false;

            savedLayout.BarX = x - barDragOffX;
            savedLayout.BarY = y - barDragOffY;
            return true;
        }

        private bool HandleModBarMouseUp(int x, int y, ModMouseButton button)
        {
            if (button == ModMouseButton.Left && draggingBar)
            {
                draggingBar = false;
                SaveLayout();
                return true;
            }
            return false;
        }
    }
}
