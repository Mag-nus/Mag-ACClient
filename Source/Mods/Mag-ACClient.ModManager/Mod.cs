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
        private ModScrollPanel detailScroll;
        private ModSectionHeader faultsHeader;
        private ModLabel detailFaults;

        // Profiles tab
        private ModLabel profileSummaryLabel;
        private ModListView profileListView;
        private readonly List<ModInfo> profileMods = new List<ModInfo>();
        private readonly List<ModButton> profileButtons = new List<ModButton>();
        private ModButton reloadOneButton;
        private ModButton resetScopeButton;
        private ModButton clearFaultsButton;
        private (int Column, bool Descending) modSort = (-1, false);
        private (int Column, bool Descending) profileSort = (-1, false);

        // Settings tab
        private ModListView settingsModList;
        private ModPanel settingsHostContainer;
        private readonly List<ModSettingsHostInfo> settingsHosts = new List<ModSettingsHostInfo>();

        // Bar & Windows tab
        private ModComboBox barOrientationCombo;
        private ModSlider barOpacitySlider;
        private ModListView barEntriesList;
        private readonly List<IModBarEntry> cachedBarEntries = new List<IModBarEntry>();

        protected override void OnInitialize(IModContext context)
        {
            window = context.Ui.CreateWindow(new ModWindowOptions
            {
                WindowId = "modmanager",
                Title = "Mod Manager",
                X = 40,
                Y = 60,
                Width = 720,
                Height = 480,
                MinWidth = 640,
                MinHeight = 360,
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

            var topBar = panel.Add(new ModPanel { LayoutMode = ModLayoutMode.HorizontalStack, FillWidth = true, Padding = 0, Spacing = 6 });
            searchBox = topBar.Add(new ModTextBox { Placeholder = "Search mods...", Width = 150 });
            searchBox.TextChanged += _ => RefreshModList();

            filterCombo = topBar.Add(new ModComboBox { Width = 92 });
            filterCombo.Items.AddRange(new[] { "All", "Active", "Server", "Utility", "Library", "Issues" });
            filterCombo.SelectedIndex = 0;
            filterCombo.SelectedIndexChanged += _ => RefreshModList();

            scopeCombo = topBar.Add(new ModComboBox { Width = 92, Tooltip = "Profile scope updated when toggling mods" });
            scopeCombo.Items.AddRange(new[] { "Global", "Server", "Character" });
            scopeCombo.SelectedIndex = 0;
            scopeCombo.SelectedIndexChanged += _ => RefreshModList();

            var reloadBtn = topBar.Add(new ModButton { Text = "Reload All", Width = 80 });
            reloadBtn.Clicked += () => ctx.Host.ReloadAll();

            var folderBtn = topBar.Add(new ModButton { Text = "Mods Dir", Width = 74 });
            folderBtn.Clicked += () => OpenFolder(ctx.Host.ModsDirectory);

            var split = panel.Add(new ModPanel { LayoutMode = ModLayoutMode.HorizontalStack, FillWidth = true, FillHeight = true, Padding = 0, Spacing = 6 });

            modListView = split.Add(new ModListView { Width = 346, FillHeight = true });
            modListView.Columns.Add(new ModListColumn { Title = "On", Width = 36, Kind = ModListColumnKind.Checkbox });
            modListView.Columns.Add(new ModListColumn { Title = "Name", Width = 108, Kind = ModListColumnKind.Text });
            modListView.Columns.Add(new ModListColumn { Title = "Type", Width = 54, Kind = ModListColumnKind.Text });
            modListView.Columns.Add(new ModListColumn { Title = "Status", Width = 126, Kind = ModListColumnKind.Text });
            modListView.HeaderClicked += column =>
            {
                modSort = SortBy(modListView, modSort, column);
                RefreshModList();
            };
            modListView.SelectionChanged += idx =>
            {
                selectedModId = idx >= 0 && idx < filteredMods.Count ? filteredMods[idx].Manifest.EffectiveId : string.Empty;
                detailScroll.ScrollOffset = 0;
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

            var details = split.Add(new ModPanel { LayoutMode = ModLayoutMode.VerticalStack, FillWidth = true, FillHeight = true, Padding = 6, Spacing = 5 });
            detailTitle = details.Add(new ModLabel { Text = "Select a mod", Color = ModColor.Gold, FillWidth = true });

            detailScroll = details.Add(new ModScrollPanel { LayoutMode = ModLayoutMode.VerticalStack, FillWidth = true, FillHeight = true, Padding = 2, Spacing = 4 });
            detailMeta = detailScroll.Add(new ModLabel { Text = string.Empty, Color = ModColor.Gray, Wrap = true, FillWidth = true });
            detailStatus = detailScroll.Add(new ModLabel { Text = string.Empty, Color = ModColor.White, Wrap = true, FillWidth = true });
            detailDeps = detailScroll.Add(new ModLabel { Text = string.Empty, Color = ModColor.Cyan, Wrap = true, FillWidth = true });
            detailDesc = detailScroll.Add(new ModLabel { Text = string.Empty, Color = ModColor.White, Wrap = true, FillWidth = true });
            faultsHeader = detailScroll.Add(new ModSectionHeader { Text = "Fault Log", FillWidth = true, Visible = false });
            detailFaults = detailScroll.Add(new ModLabel { Text = string.Empty, Color = ModColor.White, Wrap = true, FillWidth = true });

            var actionRow = details.Add(new ModPanel { LayoutMode = ModLayoutMode.HorizontalStack, FillWidth = true, Padding = 0, Spacing = 6 });
            reloadOneButton = actionRow.Add(new ModButton { Text = "Reload", Width = 66 });
            reloadOneButton.Clicked += () =>
            {
                if (!string.IsNullOrEmpty(selectedModId))
                {
                    var reloadingSelf = string.Equals(selectedModId, ctx.Manifest.EffectiveId, StringComparison.OrdinalIgnoreCase);
                    ctx.Host.ReloadMod(selectedModId);
                    if (!reloadingSelf)
                        RefreshAll();
                }
            };
            resetScopeButton = actionRow.Add(new ModButton { Text = "Reset Scope", Width = 86 });
            resetScopeButton.Clicked += () =>
            {
                if (!string.IsNullOrEmpty(selectedModId))
                {
                    ctx.Host.ClearProfileOverride(selectedModId, GetSelectedProfileScope());
                    RefreshAll();
                }
            };
            clearFaultsButton = actionRow.Add(new ModButton { Text = "Clear Faults", Width = 84 });
            clearFaultsButton.Clicked += () =>
            {
                if (!string.IsNullOrEmpty(selectedModId))
                {
                    ctx.Host.ClearFaults(selectedModId);
                    RefreshModDetails();
                }
            };

            return panel;
        }

        private ModControl BuildProfilesTab(IModContext ctx)
        {
            var panel = new ModPanel { LayoutMode = ModLayoutMode.VerticalStack, FillWidth = true, FillHeight = true, Padding = 6, Spacing = 6 };
            profileSummaryLabel = panel.Add(new ModLabel { Text = string.Empty, Color = ModColor.Gold, FillWidth = true });
            panel.Add(new ModLabel
            {
                Text = "Precedence: CLI flags > Character override > Server override > Global override > Meta.json DefaultEnabled.",
                Color = ModColor.Gray,
                Wrap = true,
                FillWidth = true
            });

            profileListView = panel.Add(new ModListView { FillWidth = true, FillHeight = true });
            profileListView.Columns.Add(new ModListColumn { Title = "Mod", Width = 180, Kind = ModListColumnKind.Text });
            profileListView.Columns.Add(new ModListColumn { Title = "Category", Width = 80, Kind = ModListColumnKind.Text });
            profileListView.Columns.Add(new ModListColumn { Title = "Effective", Width = 80, Kind = ModListColumnKind.Text });
            profileListView.Columns.Add(new ModListColumn { Title = "Status", Width = 130, Kind = ModListColumnKind.Text });

            var row = panel.Add(new ModPanel { LayoutMode = ModLayoutMode.HorizontalStack, FillWidth = true, Padding = 0, Spacing = 6 });
            var enableServerBtn = row.Add(new ModButton { Text = "Enable on Server", Width = 120 });
            enableServerBtn.Clicked += () => ApplyProfileAction(ctx, ModProfileScope.Server, true);
            var disableServerBtn = row.Add(new ModButton { Text = "Disable on Server", Width = 124 });
            disableServerBtn.Clicked += () => ApplyProfileAction(ctx, ModProfileScope.Server, false);
            var enableCharBtn = row.Add(new ModButton { Text = "Enable on Char", Width = 112 });
            enableCharBtn.Clicked += () => ApplyProfileAction(ctx, ModProfileScope.Character, true);
            var disableCharBtn = row.Add(new ModButton { Text = "Disable on Char", Width = 116 });
            disableCharBtn.Clicked += () => ApplyProfileAction(ctx, ModProfileScope.Character, false);
            profileButtons.AddRange(new[] { enableServerBtn, disableServerBtn, enableCharBtn, disableCharBtn });
            profileListView.SelectionChanged += _ => SyncProfileButtons();
            profileListView.HeaderClicked += column =>
            {
                profileSort = SortBy(profileListView, profileSort, column);
                RefreshProfilesTab();
            };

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
                Padding = 4
            });
            return split;
        }

        private ModControl BuildBarTab(IModContext ctx)
        {
            var panel = new ModPanel { LayoutMode = ModLayoutMode.VerticalStack, FillWidth = true, FillHeight = true, Padding = 6, Spacing = 6 };

            var optsRow = panel.Add(new ModPanel { LayoutMode = ModLayoutMode.HorizontalStack, FillWidth = true, Padding = 0, Spacing = 6 });
            optsRow.Add(new ModLabel { Text = "Orientation:", Width = 80 });
            barOrientationCombo = optsRow.Add(new ModComboBox { Width = 100 });
            barOrientationCombo.Items.AddRange(new[] { "Horizontal", "Vertical" });
            barOrientationCombo.SelectedIndexChanged += idx =>
            {
                if (idx >= 0)
                    ctx.ModBar.Orientation = idx == 1 ? ModBarOrientation.Vertical : ModBarOrientation.Horizontal;
            };

            var sliderRow = panel.Add(new ModPanel { LayoutMode = ModLayoutMode.HorizontalStack, FillWidth = true, Padding = 0, Spacing = 8 });
            sliderRow.Add(new ModLabel { Text = "Bar Opacity:", Width = 80 });
            barOpacitySlider = sliderRow.Add(new ModSlider { Min = 25f, Max = 100f, Step = 5f, Width = 180, ValueFormat = "0" });
            barOpacitySlider.ValueChanged += v => ctx.ModBar.Opacity = v / 100f;

            var btnRow = panel.Add(new ModPanel { LayoutMode = ModLayoutMode.HorizontalStack, FillWidth = true, Padding = 0, Spacing = 8 });
            var resetBarBtn = btnRow.Add(new ModButton { Text = "Reset Bar Position", Width = 136 });
            resetBarBtn.Clicked += () => ctx.ModBar.ResetBarPosition();
            var resetWinBtn = btnRow.Add(new ModButton { Text = "Reset All Window Positions", Width = 200 });
            resetWinBtn.Clicked += () => ctx.Ui.ResetAllWindowPositions();

            panel.Add(new ModSectionHeader { Text = "Pinned Mod Bar Entries", FillWidth = true });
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
            var idx = profileListView.SelectedIndex;
            if (idx < 0 || idx >= profileMods.Count)
                return;
            var id = profileMods[idx].Manifest.EffectiveId;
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
            foreach (var m in Sorted(all, modSort, ModListKeys))
            {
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
                row.Cells.Add(ModListCell.FromText(StatusName(m.Status), GetStatusColor(m.Status)));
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
            faultsHeader.Visible = info?.RecentFaults.Count > 0;
            reloadOneButton.Enabled = resetScopeButton.Enabled = info != null;
            clearFaultsButton.Enabled = faultsHeader.Visible;
            detailFaults.Text = info == null ? string.Empty : string.Join("\n", info.RecentFaults.Select(f => $"{f.Source}: {f.Message}"));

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
            detailStatus.Text = string.IsNullOrWhiteSpace(info.StatusDetail) ? $"Status: {StatusName(info.Status)}" : $"Status: {StatusName(info.Status)} — {info.StatusDetail}";
            detailStatus.Color = GetStatusColor(info.Status);

            var depText = m.Dependencies != null && m.Dependencies.Count > 0
                ? "Deps: " + string.Join(", ", m.Dependencies.Select(d => d.Id))
                : "Deps: none";
            if (m.Conflicts != null && m.Conflicts.Count > 0)
                depText += " | Conflicts: " + string.Join(", ", m.Conflicts);
            detailDeps.Text = depText;
            detailDesc.Text = string.IsNullOrWhiteSpace(m.Description) ? "No description." : m.Description;
        }

        private void RefreshProfilesTab()
        {
            if (profileListView == null || Context == null)
                return;

            var srv = string.IsNullOrWhiteSpace(Context.Host.ActiveServerKey) ? "(none)" : Context.Host.ActiveServerKey;
            var ch = string.IsNullOrWhiteSpace(Context.Host.ActiveCharacterKey) ? "(pregame)" : Context.Host.ActiveCharacterKey;
            profileSummaryLabel.Text = $"Server: {srv}   |   Character: {ch}";

            // the selection stays on its mod, not on its row
            var selected = profileListView.SelectedIndex;
            var selectedId = selected >= 0 && selected < profileMods.Count ? profileMods[selected].Manifest.EffectiveId : null;
            profileMods.Clear();
            profileMods.AddRange(Sorted(Context.Host.GetMods(), profileSort, ProfileListKeys));
            profileListView.Rows.Clear();
            foreach (var m in profileMods)
            {
                var row = new ModListRow { Tag = m };
                row.Cells.Add(ModListCell.FromText(m.Manifest.DisplayName));
                row.Cells.Add(ModListCell.FromText(m.Manifest.Category.ToString(), ModColor.Gray));
                row.Cells.Add(ModListCell.FromText(m.IsEnabledInProfile ? "Enabled" : "Disabled", m.IsEnabledInProfile ? ModColor.Green : ModColor.Gray));
                row.Cells.Add(ModListCell.FromText(StatusName(m.Status), GetStatusColor(m.Status)));
                profileListView.Rows.Add(row);
            }
            profileListView.SelectedIndex = profileMods.FindIndex(m => string.Equals(m.Manifest.EffectiveId, selectedId, StringComparison.OrdinalIgnoreCase));
            SyncProfileButtons();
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

        private void SyncProfileButtons()
        {
            var selected = profileListView.SelectedIndex >= 0 && profileListView.SelectedIndex < profileListView.Rows.Count;
            foreach (var button in profileButtons)
                button.Enabled = selected;
        }

        // A click on the sorted column turns it round; the titles show which one it is.
        private static (int Column, bool Descending) SortBy(ModListView list, (int Column, bool Descending) sort, int column)
        {
            var next = (Column: column, Descending: sort.Column == column && !sort.Descending);
            for (var c = 0; c < list.Columns.Count; c++)
            {
                var title = list.Columns[c].Title;
                if (title.EndsWith(" ^") || title.EndsWith(" v"))
                    title = title[..^2];
                list.Columns[c].Title = c != column ? title : title + (next.Descending ? " v" : " ^");
            }
            return next;
        }

        // a sort key for each column of its list
        private static readonly Func<ModInfo, string>[] ModListKeys = { EnabledKey, NameKey, CategoryKey, StatusKey };
        private static readonly Func<ModInfo, string>[] ProfileListKeys = { NameKey, CategoryKey, EnabledKey, StatusKey };

        private static string NameKey(ModInfo m) => m.Manifest.DisplayName;
        private static string CategoryKey(ModInfo m) => m.Manifest.Category.ToString();
        private static string EnabledKey(ModInfo m) => m.IsEnabledInProfile ? "Enabled" : "Disabled";
        private static string StatusKey(ModInfo m) => StatusName(m.Status);

        private static IEnumerable<ModInfo> Sorted(IReadOnlyList<ModInfo> mods, (int Column, bool Descending) sort, Func<ModInfo, string>[] keys)
        {
            if (sort.Column < 0)
                return mods;

            return sort.Descending
                ? mods.OrderByDescending(keys[sort.Column], StringComparer.OrdinalIgnoreCase)
                : mods.OrderBy(keys[sort.Column], StringComparer.OrdinalIgnoreCase);
        }

        // "MissingDependency" reads as "Missing dependency"
        private static string StatusName(ModStatus status) =>
            string.Concat(status.ToString().Select((c, i) => i > 0 && char.IsUpper(c) ? " " + char.ToLowerInvariant(c) : c.ToString()));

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
