using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

using Mag_ACClient.Mods;
using Mag_ACClient.Mods.UI;

namespace Mag_ACClient.ModManagerMod
{
    public sealed class Mod : ClientMod
    {
        private IModWindow window;
        private IModBarEntry barEntry;
        private ModTextureHandle barIconTexture;
        private ModTabControl tabs;

        // Installed Mods tab
        private ModLabel safeBannerLabel;
        private ModTextBox searchBox;
        private ModComboBox filterCombo;
        private ModComboBox scopeCombo;
        private ModListView modListView;
        private readonly List<ModInfo> filteredMods = new List<ModInfo>();
        private string selectedModId = string.Empty;
        private ModLabel detailTitle;
        private ModLabel detailMeta;
        private ModLabel detailStatus;
        private ModLabel detailDeps;
        private ModLabel detailDesc;
        private ModListView faultsListView;

        // Profiles tab
        private ModLabel profileSummaryLabel;
        private ModListView profileListView;

        // Settings tab
        private ModListView settingsModList;
        private ModPanel settingsHostContainer;
        private readonly List<ModSettingsHostInfo> settingsHosts = new List<ModSettingsHostInfo>();

        // Bar & Windows tab
        private ModComboBox barOrientationCombo;
        private ModComboBox barGroupingCombo;
        private ModSlider barOpacitySlider;
        private ModListView barEntriesList;
        private readonly List<IModBarEntry> cachedBarEntries = new List<IModBarEntry>();

        protected override void OnInitialize(IModContext context)
        {
            window = context.Ui.CreateWindow(new ModWindowOptions
            {
                WindowId = "modmanager",
                Title = "Mod Manager",
                X = 80,
                Y = 60,
                Width = 640,
                Height = 440,
                MinWidth = 480,
                MinHeight = 320,
                Visible = context.Host.SafeModeActive,
                Resizable = true,
                Draggable = true,
                Closable = true,
                ShowInPregame = true
            });

            window.Content = BuildRootContent(context);
            window.VisibleChanged += visible =>
            {
                if (barEntry != null)
                    barEntry.IsActive = visible;
                if (visible)
                    RefreshAll();
            };

            var iconPath = context.Storage.GetAssetPath("icon.png");
            if (File.Exists(iconPath))
                barIconTexture = context.Textures.CreateTextureFromPng(File.ReadAllBytes(iconPath));

            barEntry = context.ModBar.RegisterEntry(new ModBarEntryOptions
            {
                EntryId = "modmanager",
                GroupId = "magac.modmanager",
                Title = "Mod Manager",
                Tooltip = "Open Mod Manager (Ctrl+Shift+M)",
                IconTexture = barIconTexture,
                IsActive = window.Visible,
                Order = -1000,
                ShowInPregame = true,
                OnClick = ToggleWindow
            });

            context.RegisterCommand("modmanager", _ =>
            {
                ToggleWindow();
                return true;
            });

            context.Hotkeys.Register("Toggle Mod Manager", "M", ModKeyModifiers.Control | ModKeyModifiers.Shift, ToggleWindow, allowInPregame: true);

            RefreshAll();
        }

        private void ToggleWindow()
        {
            if (window == null)
                return;
            window.Visible = !window.Visible;
        }

        private ModControl BuildRootContent(IModContext ctx)
        {
            var root = new ModPanel { LayoutMode = ModLayoutMode.VerticalStack, FillWidth = true, FillHeight = true, Padding = 4, Spacing = 4 };

            safeBannerLabel = root.Add(new ModLabel
            {
                Text = "SAFE MODE ACTIVE: Previous startup crashed before first frame. Only CoreUI mods are running.",
                Color = ModColor.Red,
                FillWidth = true,
                Height = 18,
                Visible = ctx.Host.SafeModeActive
            });

            tabs = root.Add(new ModTabControl { FillWidth = true, FillHeight = true });
            tabs.AddTab("Installed Mods", BuildInstalledModsTab(ctx));
            tabs.AddTab("Profiles", BuildProfilesTab(ctx));
            tabs.AddTab("Mod Settings", BuildSettingsTab());
            tabs.AddTab("Bar & Windows", BuildBarTab(ctx));
            tabs.SelectedIndexChanged += _ => RefreshAll();
            return root;
        }

        private ModControl BuildInstalledModsTab(IModContext ctx)
        {
            var panel = new ModPanel { LayoutMode = ModLayoutMode.VerticalStack, FillWidth = true, FillHeight = true, Padding = 4, Spacing = 6 };

            var topBar = panel.Add(new ModPanel { LayoutMode = ModLayoutMode.HorizontalStack, FillWidth = true, Height = 24, Padding = 0, Spacing = 6 });
            searchBox = topBar.Add(new ModTextBox { Placeholder = "Search mods...", Width = 150, Height = 22 });
            searchBox.TextChanged += _ => RefreshModList();

            filterCombo = topBar.Add(new ModComboBox { Width = 92, Height = 22 });
            filterCombo.Items.AddRange(new[] { "All", "Active", "Server", "Utility", "Library", "Issues" });
            filterCombo.SelectedIndex = 0;
            filterCombo.SelectedIndexChanged += _ => RefreshModList();

            scopeCombo = topBar.Add(new ModComboBox { Width = 92, Height = 22, Tooltip = "Profile scope updated when toggling mods" });
            scopeCombo.Items.AddRange(new[] { "Global", "Server", "Character" });
            scopeCombo.SelectedIndex = 0;
            scopeCombo.SelectedIndexChanged += _ => RefreshModList();

            var reloadBtn = topBar.Add(new ModButton { Text = "Reload All", Width = 80, Height = 22 });
            reloadBtn.Clicked += () => ctx.Host.ReloadAll();

            var folderBtn = topBar.Add(new ModButton { Text = "Mods Dir", Width = 74, Height = 22 });
            folderBtn.Clicked += () => OpenFolder(ctx.Host.ModsDirectory);

            var split = panel.Add(new ModPanel { LayoutMode = ModLayoutMode.HorizontalStack, FillWidth = true, FillHeight = true, Padding = 0, Spacing = 6 });

            modListView = split.Add(new ModListView { Width = 315, FillHeight = true });
            modListView.Columns.Add(new ModListColumn { Title = "On", Width = 28, Kind = ModListColumnKind.Checkbox });
            modListView.Columns.Add(new ModListColumn { Title = "Name", Width = 132, Kind = ModListColumnKind.Text });
            modListView.Columns.Add(new ModListColumn { Title = "Type", Width = 58, Kind = ModListColumnKind.Text });
            modListView.Columns.Add(new ModListColumn { Title = "Status", Width = 82, Kind = ModListColumnKind.Text });
            modListView.SelectionChanged += idx =>
            {
                selectedModId = idx >= 0 && idx < filteredMods.Count ? filteredMods[idx].Manifest.EffectiveId : string.Empty;
                RefreshModDetails();
            };
            modListView.CellCheckboxChanged += (rowIdx, _, isChecked) =>
            {
                if (rowIdx < 0 || rowIdx >= filteredMods.Count)
                    return;
                var info = filteredMods[rowIdx];
                if (info.IsProtected && !isChecked)
                {
                    RefreshModList();
                    return;
                }
                var scope = GetSelectedProfileScope();
                if (isChecked)
                    ctx.Host.EnableMod(info.Manifest.EffectiveId, scope);
                else
                    ctx.Host.DisableMod(info.Manifest.EffectiveId, scope);
                RefreshAll();
            };

            var details = split.Add(new ModPanel { LayoutMode = ModLayoutMode.VerticalStack, FillWidth = true, FillHeight = true, Padding = 6, Spacing = 5, BackgroundColor = new ModColor(14, 15, 19, 190), BorderColor = new ModColor(78, 62, 36, 255) });
            detailTitle = details.Add(new ModLabel { Text = "Select a mod", Color = ModColor.Gold, FillWidth = true, Height = 20 });

            var infoScroll = details.Add(new ModScrollPanel { LayoutMode = ModLayoutMode.VerticalStack, FillWidth = true, Height = 148, Padding = 2, Spacing = 4 });
            detailMeta = infoScroll.Add(new ModLabel { Text = string.Empty, Color = ModColor.Gray, Wrap = true, FillWidth = true, Height = 20 });
            detailStatus = infoScroll.Add(new ModLabel { Text = string.Empty, Color = ModColor.White, Wrap = true, FillWidth = true, Height = 20 });
            detailDeps = infoScroll.Add(new ModLabel { Text = string.Empty, Color = ModColor.Cyan, Wrap = true, FillWidth = true, Height = 20 });
            detailDesc = infoScroll.Add(new ModLabel { Text = string.Empty, Color = ModColor.White, Wrap = true, FillWidth = true, Height = 22 });

            var actionRow = details.Add(new ModPanel { LayoutMode = ModLayoutMode.HorizontalStack, FillWidth = true, Height = 24, Padding = 0, Spacing = 6 });
            var reloadOneBtn = actionRow.Add(new ModButton { Text = "Reload", Width = 66, Height = 22 });
            reloadOneBtn.Clicked += () =>
            {
                if (!string.IsNullOrEmpty(selectedModId))
                {
                    var reloadingSelf = string.Equals(selectedModId, ctx.Manifest.EffectiveId, StringComparison.OrdinalIgnoreCase);
                    ctx.Host.ReloadMod(selectedModId);
                    if (!reloadingSelf)
                        RefreshAll();
                }
            };
            var clearOverrideBtn = actionRow.Add(new ModButton { Text = "Reset Scope", Width = 86, Height = 22 });
            clearOverrideBtn.Clicked += () =>
            {
                if (!string.IsNullOrEmpty(selectedModId))
                {
                    ctx.Host.ClearProfileOverride(selectedModId, GetSelectedProfileScope());
                    RefreshAll();
                }
            };
            var clearFaultsBtn = actionRow.Add(new ModButton { Text = "Clear Faults", Width = 84, Height = 22 });
            clearFaultsBtn.Clicked += () =>
            {
                if (!string.IsNullOrEmpty(selectedModId))
                {
                    ctx.Host.ClearFaults(selectedModId);
                    RefreshModDetails();
                }
            };

            details.Add(new ModLabel { Text = "Fault Log", Color = ModColor.Gold, FillWidth = true, Height = 18 });
            faultsListView = details.Add(new ModListView { FillWidth = true, FillHeight = true, RowHeight = 18 });
            faultsListView.Columns.Add(new ModListColumn { Title = "Source", Width = 96, Kind = ModListColumnKind.Text });
            faultsListView.Columns.Add(new ModListColumn { Title = "Error", Width = 175, Kind = ModListColumnKind.Text });

            return panel;
        }

        private ModControl BuildProfilesTab(IModContext ctx)
        {
            var panel = new ModPanel { LayoutMode = ModLayoutMode.VerticalStack, FillWidth = true, FillHeight = true, Padding = 6, Spacing = 6 };
            profileSummaryLabel = panel.Add(new ModLabel { Text = string.Empty, Color = ModColor.Gold, FillWidth = true, Height = 20 });
            panel.Add(new ModLabel
            {
                Text = "Precedence: CLI flags > Character override > Server override > Global override > Meta.json DefaultEnabled.",
                Color = ModColor.Gray,
                Wrap = true,
                FillWidth = true,
                Height = 28
            });

            profileListView = panel.Add(new ModListView { FillWidth = true, FillHeight = true });
            profileListView.Columns.Add(new ModListColumn { Title = "Mod", Width = 180, Kind = ModListColumnKind.Text });
            profileListView.Columns.Add(new ModListColumn { Title = "Category", Width = 80, Kind = ModListColumnKind.Text });
            profileListView.Columns.Add(new ModListColumn { Title = "Effective", Width = 80, Kind = ModListColumnKind.Text });
            profileListView.Columns.Add(new ModListColumn { Title = "Status", Width = 130, Kind = ModListColumnKind.Text });

            var row = panel.Add(new ModPanel { LayoutMode = ModLayoutMode.HorizontalStack, FillWidth = true, Height = 24, Padding = 0, Spacing = 6 });
            var enableServerBtn = row.Add(new ModButton { Text = "Enable on Server", Width = 120, Height = 22 });
            enableServerBtn.Clicked += () => ApplyProfileAction(ctx, ModProfileScope.Server, true);
            var disableServerBtn = row.Add(new ModButton { Text = "Disable on Server", Width = 124, Height = 22 });
            disableServerBtn.Clicked += () => ApplyProfileAction(ctx, ModProfileScope.Server, false);
            var enableCharBtn = row.Add(new ModButton { Text = "Enable on Char", Width = 112, Height = 22 });
            enableCharBtn.Clicked += () => ApplyProfileAction(ctx, ModProfileScope.Character, true);
            var disableCharBtn = row.Add(new ModButton { Text = "Disable on Char", Width = 116, Height = 22 });
            disableCharBtn.Clicked += () => ApplyProfileAction(ctx, ModProfileScope.Character, false);

            return panel;
        }

        private ModControl BuildSettingsTab()
        {
            var split = new ModPanel { LayoutMode = ModLayoutMode.HorizontalStack, FillWidth = true, FillHeight = true, Padding = 6, Spacing = 6 };
            settingsModList = split.Add(new ModListView { Width = 170, FillHeight = true });
            settingsModList.Columns.Add(new ModListColumn { Title = "Mod", Width = 154, Kind = ModListColumnKind.Text });
            settingsModList.SelectionChanged += idx =>
            {
                settingsHostContainer.Clear();
                if (idx >= 0 && idx < settingsHosts.Count)
                {
                    var view = settingsHosts[idx].CreateSettingsView?.Invoke();
                    if (view != null)
                        settingsHostContainer.Add(view);
                }
            };

            settingsHostContainer = split.Add(new ModPanel
            {
                LayoutMode = ModLayoutMode.VerticalStack,
                FillWidth = true,
                FillHeight = true,
                Padding = 4,
                BackgroundColor = new ModColor(18, 16, 13, 210),
                BorderColor = new ModColor(78, 62, 36, 255)
            });
            return split;
        }

        private ModControl BuildBarTab(IModContext ctx)
        {
            var panel = new ModPanel { LayoutMode = ModLayoutMode.VerticalStack, FillWidth = true, FillHeight = true, Padding = 6, Spacing = 6 };

            var optsRow = panel.Add(new ModPanel { LayoutMode = ModLayoutMode.HorizontalStack, FillWidth = true, Height = 24, Padding = 0, Spacing = 6 });
            optsRow.Add(new ModLabel { Text = "Orientation:", Width = 80, Height = 22 });
            barOrientationCombo = optsRow.Add(new ModComboBox { Width = 100, Height = 22 });
            barOrientationCombo.Items.AddRange(new[] { "Horizontal", "Vertical" });
            barOrientationCombo.SelectedIndexChanged += idx =>
            {
                if (idx >= 0)
                    ctx.ModBar.Orientation = idx == 1 ? ModBarOrientation.Vertical : ModBarOrientation.Horizontal;
            };

            optsRow.Add(new ModLabel { Text = "Grouping:", Width = 66, Height = 22 });
            barGroupingCombo = optsRow.Add(new ModComboBox { Width = 112, Height = 22 });
            barGroupingCombo.Items.AddRange(new[] { "Inline", "Flyout" });
            barGroupingCombo.SelectedIndexChanged += idx =>
            {
                if (idx >= 0)
                    ctx.ModBar.GroupingMode = idx == 1 ? ModBarGroupingMode.FlyoutGrouped : ModBarGroupingMode.InlineGrouped;
            };

            var sliderRow = panel.Add(new ModPanel { LayoutMode = ModLayoutMode.HorizontalStack, FillWidth = true, Height = 24, Padding = 0, Spacing = 8 });
            sliderRow.Add(new ModLabel { Text = "Bar Opacity:", Width = 80, Height = 22 });
            barOpacitySlider = sliderRow.Add(new ModSlider { Min = 25f, Max = 100f, Step = 5f, Width = 180, Height = 22, ValueFormat = "0" });
            barOpacitySlider.ValueChanged += v => ctx.ModBar.Opacity = v / 100f;

            var btnRow = panel.Add(new ModPanel { LayoutMode = ModLayoutMode.HorizontalStack, FillWidth = true, Height = 24, Padding = 0, Spacing = 8 });
            var resetBarBtn = btnRow.Add(new ModButton { Text = "Reset Bar Position", Width = 136, Height = 22 });
            resetBarBtn.Clicked += () => ctx.ModBar.ResetBarPosition();
            var resetWinBtn = btnRow.Add(new ModButton { Text = "Reset All Window Positions", Width = 180, Height = 22 });
            resetWinBtn.Clicked += () => ctx.Ui.ResetAllWindowPositions();

            panel.Add(new ModLabel { Text = "Pinned Mod Bar Entries", Color = ModColor.Gold, FillWidth = true, Height = 18 });
            barEntriesList = panel.Add(new ModListView { FillWidth = true, FillHeight = true });
            barEntriesList.Columns.Add(new ModListColumn { Title = "Pin", Width = 32, Kind = ModListColumnKind.Checkbox });
            barEntriesList.Columns.Add(new ModListColumn { Title = "Title", Width = 180, Kind = ModListColumnKind.Text });
            barEntriesList.Columns.Add(new ModListColumn { Title = "Group", Width = 140, Kind = ModListColumnKind.Text });
            barEntriesList.Columns.Add(new ModListColumn { Title = "State", Width = 80, Kind = ModListColumnKind.Text });
            barEntriesList.CellCheckboxChanged += (rowIdx, _, pinned) =>
            {
                if (rowIdx < 0 || rowIdx >= cachedBarEntries.Count)
                    return;
                var entry = cachedBarEntries[rowIdx];
                ctx.ModBar.SetEntryPinned(entry.ModId, entry.EntryId, pinned);
                RefreshBarTab();
            };

            return panel;
        }

        private ModProfileScope GetSelectedProfileScope() => scopeCombo?.SelectedIndex switch
        {
            1 => ModProfileScope.Server,
            2 => ModProfileScope.Character,
            _ => ModProfileScope.Global
        };

        private void ApplyProfileAction(IModContext ctx, ModProfileScope scope, bool enable)
        {
            var mods = ctx.Host.GetMods();
            var idx = profileListView.SelectedIndex;
            if (idx < 0 || idx >= mods.Count)
                return;
            var id = mods[idx].Manifest.EffectiveId;
            if (enable)
                ctx.Host.EnableMod(id, scope);
            else
                ctx.Host.DisableMod(id, scope);
            RefreshAll();
        }

        private void RefreshAll()
        {
            if (Context == null)
                return;
            safeBannerLabel.Visible = Context.Host.SafeModeActive;
            RefreshModList();
            RefreshProfilesTab();
            RefreshSettingsTab();
            RefreshBarTab();
        }

        private void RefreshModList()
        {
            if (modListView == null || Context == null)
                return;

            var query = searchBox?.Text?.Trim() ?? string.Empty;
            var filter = filterCombo?.SelectedItem ?? "All";
            var all = Context.Host.GetMods();
            filteredMods.Clear();
            modListView.Rows.Clear();

            var restoreIdx = -1;
            for (var i = 0; i < all.Count; i++)
            {
                var m = all[i];
                if (!string.IsNullOrEmpty(query)
                    && !m.Manifest.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase)
                    && !m.Manifest.EffectiveId.Contains(query, StringComparison.OrdinalIgnoreCase))
                    continue;

                var passFilter = filter switch
                {
                    "Active" => m.Status == ModStatus.Active,
                    "Server" => m.Manifest.Category == ModCategory.Server,
                    "Utility" => m.Manifest.Category == ModCategory.Utility,
                    "Library" => m.Manifest.Category == ModCategory.Library,
                    "Issues" => m.Status is ModStatus.Faulted or ModStatus.LoadFailure or ModStatus.MissingDependency or ModStatus.Conflict or ModStatus.VersionMismatch or ModStatus.NameConflict,
                    _ => true
                };
                if (!passFilter)
                    continue;

                if (string.Equals(m.Manifest.EffectiveId, selectedModId, StringComparison.OrdinalIgnoreCase))
                    restoreIdx = filteredMods.Count;

                filteredMods.Add(m);
                var row = new ModListRow { Tag = m };
                row.Cells.Add(ModListCell.FromCheck(m.IsEnabledInProfile));
                row.Cells.Add(ModListCell.FromText(m.Manifest.DisplayName));
                row.Cells.Add(ModListCell.FromText(m.Manifest.Category.ToString(), ModColor.Gray));
                row.Cells.Add(ModListCell.FromText(m.Status.ToString(), GetStatusColor(m.Status)));
                modListView.Rows.Add(row);
            }

            modListView.SelectedIndex = restoreIdx >= 0 ? restoreIdx : (filteredMods.Count > 0 ? 0 : -1);
            if (modListView.SelectedIndex >= 0 && modListView.SelectedIndex < filteredMods.Count)
                selectedModId = filteredMods[modListView.SelectedIndex].Manifest.EffectiveId;
            RefreshModDetails();
        }

        private void RefreshModDetails()
        {
            if (detailTitle == null || Context == null)
                return;

            var info = !string.IsNullOrEmpty(selectedModId) ? Context.Host.GetMod(selectedModId) : null;
            faultsListView.Rows.Clear();

            if (info == null)
            {
                detailTitle.Text = "Select a mod";
                detailMeta.Text = string.Empty;
                detailStatus.Text = string.Empty;
                detailDeps.Text = string.Empty;
                detailDesc.Text = string.Empty;
                return;
            }

            var m = info.Manifest;
            detailTitle.Text = $"{m.DisplayName} v{m.Version}{(info.IsProtected ? " [Protected]" : string.Empty)}";
            detailMeta.Text = $"Id: {m.EffectiveId}\nAuthor: {(string.IsNullOrWhiteSpace(m.Author) ? "Unknown" : m.Author)}  |  Patches: {info.HarmonyPatchCount}";
            detailStatus.Text = string.IsNullOrWhiteSpace(info.StatusDetail) ? $"Status: {info.Status}" : $"Status: {info.Status} — {info.StatusDetail}";
            detailStatus.Color = GetStatusColor(info.Status);

            var depText = m.Dependencies != null && m.Dependencies.Count > 0
                ? "Deps: " + string.Join(", ", m.Dependencies.Select(d => d.Id))
                : "Deps: none";
            if (m.Conflicts != null && m.Conflicts.Count > 0)
                depText += " | Conflicts: " + string.Join(", ", m.Conflicts);
            detailDeps.Text = depText;
            detailDesc.Text = string.IsNullOrWhiteSpace(m.Description) ? "No description." : m.Description;

            for (var i = 0; i < info.RecentFaults.Count; i++)
            {
                var f = info.RecentFaults[i];
                var r = new ModListRow();
                r.Cells.Add(ModListCell.FromText(f.Source, ModColor.Red));
                r.Cells.Add(ModListCell.FromText(f.Message, ModColor.White));
                faultsListView.Rows.Add(r);
            }
        }

        private void RefreshProfilesTab()
        {
            if (profileListView == null || Context == null)
                return;

            var srv = string.IsNullOrWhiteSpace(Context.Host.ActiveServerKey) ? "(none)" : Context.Host.ActiveServerKey;
            var ch = string.IsNullOrWhiteSpace(Context.Host.ActiveCharacterKey) ? "(pregame)" : Context.Host.ActiveCharacterKey;
            profileSummaryLabel.Text = $"Server: {srv}   |   Character: {ch}";

            var mods = Context.Host.GetMods();
            profileListView.Rows.Clear();
            for (var i = 0; i < mods.Count; i++)
            {
                var m = mods[i];
                var row = new ModListRow { Tag = m };
                row.Cells.Add(ModListCell.FromText(m.Manifest.DisplayName));
                row.Cells.Add(ModListCell.FromText(m.Manifest.Category.ToString(), ModColor.Gray));
                row.Cells.Add(ModListCell.FromText(m.IsEnabledInProfile ? "Enabled" : "Disabled", m.IsEnabledInProfile ? ModColor.Green : ModColor.Gray));
                row.Cells.Add(ModListCell.FromText(m.Status.ToString(), GetStatusColor(m.Status)));
                profileListView.Rows.Add(row);
            }
        }

        private void RefreshSettingsTab()
        {
            if (settingsModList == null || Context == null)
                return;

            var registered = Context.Ui.GetRegisteredSettingsHosts();
            settingsHosts.Clear();
            settingsHosts.AddRange(registered);
            settingsModList.Rows.Clear();
            for (var i = 0; i < settingsHosts.Count; i++)
            {
                var r = new ModListRow();
                r.Cells.Add(ModListCell.FromText(settingsHosts[i].DisplayName));
                settingsModList.Rows.Add(r);
            }

            if (settingsHosts.Count == 0)
            {
                settingsHostContainer.Clear();
                settingsHostContainer.Add(new ModLabel { Text = "No active mods expose settings.", Color = ModColor.Gray, FillWidth = true });
            }
            else if (settingsModList.SelectedIndex < 0 || settingsModList.SelectedIndex >= settingsHosts.Count)
                settingsModList.SelectedIndex = 0;
        }

        private void RefreshBarTab()
        {
            if (barEntriesList == null || Context == null)
                return;

            barOrientationCombo.SelectedIndex = Context.ModBar.Orientation == ModBarOrientation.Vertical ? 1 : 0;
            barGroupingCombo.SelectedIndex = Context.ModBar.GroupingMode == ModBarGroupingMode.FlyoutGrouped ? 1 : 0;
            barOpacitySlider.Value = MathF.Round(Context.ModBar.Opacity * 100f);

            cachedBarEntries.Clear();
            cachedBarEntries.AddRange(Context.ModBar.GetEntries());
            barEntriesList.Rows.Clear();
            for (var i = 0; i < cachedBarEntries.Count; i++)
            {
                var e = cachedBarEntries[i];
                var row = new ModListRow();
                row.Cells.Add(ModListCell.FromCheck(e.PinnedToBar));
                row.Cells.Add(ModListCell.FromText(e.Title));
                row.Cells.Add(ModListCell.FromText(e.GroupId, ModColor.Gray));
                row.Cells.Add(ModListCell.FromText(e.IsActive ? "Open" : "Closed", e.IsActive ? ModColor.Gold : ModColor.Gray));
                barEntriesList.Rows.Add(row);
            }
        }

        private static ModColor GetStatusColor(ModStatus status) => status switch
        {
            ModStatus.Active => ModColor.Green,
            ModStatus.RestartRequired => ModColor.Gold,
            ModStatus.Faulted or ModStatus.LoadFailure or ModStatus.Conflict or ModStatus.MissingDependency or ModStatus.VersionMismatch or ModStatus.NameConflict => ModColor.Red,
            _ => ModColor.Gray
        };

        private static void OpenFolder(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return;
            try
            {
                Directory.CreateDirectory(path);
                Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
            }
            catch
            {
            }
        }
    }
}
