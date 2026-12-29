using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Mag_ACClient.Mods;
using Mag_ACClient.Mods.UI;

namespace Mag_ACClient.UI.Tests
{
    [TestClass]
    public sealed class ModUiHostTests
    {
        private enum SampleMode { Alpha, Beta, Gamma }

        private static readonly Func<uint, (int Width, int Height)> TextureSize = _ => (16, 16);

        // mod windows are built from dat elements
        private static void LoadDats()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DATs not found.");
        }

        private sealed class SampleSettingsObj
        {
            [ModSetting("Enable Feature", "Turns feature on", "General")]
            public bool Enabled { get; set; } = true;

            [ModSetting("Opacity", "Window opacity", "Display", min: 10f, max: 100f, step: 5f)]
            public float Opacity { get; set; } = 85f;

            [ModSetting("Mode", "Select mode", "Display")]
            public SampleMode Mode { get; set; } = SampleMode.Beta;

            [ModSetting("Label", "Custom label", "General")]
            public string Label { get; set; } = "Hello";
        }

        [TestMethod]
        public void Confirm_TakesAllInputAndAsksOneQuestionAtATime()
        {
            LoadDats();
            var host = new ModUiHost(enablePersistence: false);
            var answers = new List<string>();
            host.ShowConfirm("mod.a", "First?", yes => answers.Add($"first {yes}"));
            host.ShowConfirm("mod.b", "Second?", yes => answers.Add($"second {yes}"));
            host.ShowConfirm("mod.a", "Third?", yes => answers.Add($"third {yes}"));

            void Click(string label)
            {
                host.BuildDrawList(new UiDrawList(), TextureSize, null, 1280, 720, ClientPhase.InWorld);
                var lines = UiOutline.Describe(null, mods: host);
                var at = lines.Select(line => Regex.Match(line, $"\"{label}\".* @(\\d+),(\\d+) .* button$")).FirstOrDefault(m => m.Success);
                Assert.IsNotNull(at, string.Join('\n', lines));
                var (x, y) = (int.Parse(at.Groups[1].Value) + 2, int.Parse(at.Groups[2].Value) + 2);
                Assert.IsTrue(host.HandleMouseDown(x, y, ModMouseButton.Left, ModKeyModifiers.None));
                Assert.IsTrue(host.HandleMouseUp(x, y, ModMouseButton.Left, ModKeyModifiers.None));
            }

            host.BuildDrawList(new UiDrawList(), TextureSize, null, 1280, 720, ClientPhase.InWorld);
            Assert.IsTrue(host.Covers(1, 1));
            Assert.IsTrue(UiOutline.Describe(null, mods: host).Exists(line => line == "modDialog \"First?\""));
            Click("Yes");
            host.UnregisterAllForMod("mod.b");
            Click("No");

            CollectionAssert.AreEqual(new[] { "first True", "third False" }, answers);
            Assert.IsTrue(host.IsDormant);
        }

        [TestMethod]
        public void ModUiHost_IsDormantWhenNoModRegistersAnything()
        {
            var host = new ModUiHost(enablePersistence: false);
            Assert.IsTrue(host.IsDormant);
            Assert.IsFalse(host.HasTextInputFocus);

            var list = new UiDrawList();
            host.BuildDrawList(list, null, null, 1280, 720, ClientPhase.InWorld);
            Assert.AreEqual(0, list.Quads.Count);
            Assert.IsFalse(host.HandleMouseDown(50, 50, ModMouseButton.Left, ModKeyModifiers.None));
            Assert.IsFalse(host.HandleKeyDown("A", ModKeyModifiers.None));
        }

        [TestMethod]
        public void Outline_NamesModWindowsAndControlsAndSaysWhatCanBePressed()
        {
            LoadDats();
            var host = new ModUiHost(enablePersistence: false);
            var win = host.CreateWindow("mod.a", new ModWindowOptions { Title = "One", X = 40, Y = 40, Width = 240, Height = 150, Visible = true });
            var panel = new ModPanel { LayoutMode = ModLayoutMode.VerticalStack, FillWidth = true, FillHeight = true };
            panel.Add(new ModButton { Text = "Go" });
            panel.Add(new ModLabel { Id = "note", Text = "Ready", FillWidth = true });
            win.Content = panel;

            host.BuildDrawList(new UiDrawList(), TextureSize, null, 1280, 720, ClientPhase.InWorld);
            var lines = UiOutline.Describe(null, mods: host);

            Assert.IsTrue(lines.Exists(line => line.TrimStart().StartsWith("modWindow ", StringComparison.Ordinal)));
            Assert.IsTrue(lines.Exists(line => line.Contains("title \"One\"")));
            Assert.IsTrue(lines.Exists(line => line.Contains("modButton \"Go\"") && line.EndsWith(" button", StringComparison.Ordinal)));
            Assert.IsTrue(lines.Exists(line => line.Contains("note \"Ready\"")));

            win.Visible = false;
            host.BuildDrawList(new UiDrawList(), TextureSize, null, 1280, 720, ClientPhase.InWorld);
            Assert.IsFalse(UiOutline.Describe(null, mods: host).Exists(line => line.Contains("modWindow")));
        }

        [TestMethod]
        public void WrappedLabelBesideAButtonGetsItsLines_AndCtrlClickInAWindowLeavesTheOverlayBelow()
        {
            LoadDats();
            var host = new ModUiHost(enablePersistence: false);
            var overlay = host.CreateHudOverlay("mod.a", new ModHudOverlayOptions { X = 60, Y = 60, Width = 100, Height = 100, Visible = true });
            var win = host.CreateWindow("mod.a", new ModWindowOptions { X = 40, Y = 40, Width = 260, Height = 200, Visible = true });
            var panel = new ModPanel { LayoutMode = ModLayoutMode.VerticalStack, FillWidth = true, FillHeight = true };
            var row = panel.Add(new ModPanel { LayoutMode = ModLayoutMode.HorizontalStack, FillWidth = true });
            row.Add(new ModButton { Text = "Go", Width = 120 });
            var label = row.Add(new ModLabel { Text = "one two three four five six seven eight nine ten", Wrap = true, FillWidth = true });
            var single = panel.Add(new ModLabel { Text = "one", FillWidth = true });
            win.Content = panel;

            host.BuildDrawList(new UiDrawList(), TextureSize, null, 1280, 720, ClientPhase.InWorld);
            Assert.IsTrue(label.ComputedBounds.Height >= single.ComputedBounds.Height * 2);
            Assert.IsTrue(row.ComputedBounds.Height >= label.ComputedBounds.Height);

            host.HandleMouseDown(70, 90, ModMouseButton.Left, ModKeyModifiers.Control);
            host.HandleMouseMove(100, 120, ModKeyModifiers.Control);
            host.HandleMouseUp(100, 120, ModMouseButton.Left, ModKeyModifiers.Control);
            Assert.AreEqual(60, overlay.X);
        }

        [TestMethod]
        public void WindowZOrder_ClickConsumedAndClosedWindowPassesClicks()
        {
            LoadDats();
            var host = new ModUiHost(enablePersistence: false) { UiLocked = false };
            var w1 = host.CreateWindow("mod.a", new ModWindowOptions { WindowId = "w1", Title = "One", X = 40, Y = 40, Width = 200, Height = 150, Visible = true });
            var w2 = host.CreateWindow("mod.b", new ModWindowOptions { WindowId = "w2", Title = "Two", X = 80, Y = 60, Width = 200, Height = 150, Visible = true });

            var list = new UiDrawList();
            host.BuildDrawList(list, TextureSize, null, 1280, 720, ClientPhase.InWorld);
            Assert.IsTrue(list.Quads.Count > 0);

            // Clicking inside w1 (outside w2) consumes click and brings w1 to front.
            Assert.IsTrue(host.HandleMouseDown(50, 50, ModMouseButton.Left, ModKeyModifiers.None));
            Assert.IsTrue(host.HandleMouseUp(50, 50, ModMouseButton.Left, ModKeyModifiers.None));

            w2.Visible = false;
            Assert.IsFalse(host.HandleMouseDown(260, 180, ModMouseButton.Left, ModKeyModifiers.None), "A closed window must pass clicks to the 3D world.");

            w1.Dispose();
            w2.Dispose();
            Assert.IsTrue(host.IsDormant);
        }

        [TestMethod]
        public void Controls_TabsListViewTextBoxCheckboxSliderComboAndCanvas_HandleInputAndFocus()
        {
            LoadDats();
            var host = new ModUiHost(enablePersistence: false);
            var win = host.CreateWindow("mod.ctrl", new ModWindowOptions { WindowId = "main", Title = "Controls", X = 20, Y = 20, Width = 420, Height = 360, Visible = true });

            var tabs = new ModTabControl { FillWidth = true, FillHeight = true };
            var page1 = new ModPanel { LayoutMode = ModLayoutMode.VerticalStack, FillWidth = true, FillHeight = true, Padding = 4, Spacing = 4 };
            var box = page1.Add(new ModTextBox { FillWidth = true });
            var cb = page1.Add(new ModCheckbox { Label = "Toggle", FillWidth = true });
            var lv = page1.Add(new ModListView { FillWidth = true, Height = 100 });
            lv.Columns.Add(new ModListColumn { Title = "On", Width = 30, Kind = ModListColumnKind.Checkbox });
            lv.Columns.Add(new ModListColumn { Title = "Name", Width = 140, Kind = ModListColumnKind.Text });
            var row = new ModListRow();
            row.Cells.Add(ModListCell.FromCheck(false));
            row.Cells.Add(ModListCell.FromText("Holtburg"));
            lv.Rows.Add(row);

            var canvas = new ModCanvas { FillWidth = true, FillHeight = true };
            var canvasClicks = 0;
            ModMouseButton lastBtn = default;
            ModKeyModifiers lastMods = default;
            canvas.MouseDown += (_, _, btn, mods) => { canvasClicks++; lastBtn = btn; lastMods = mods; };
            canvas.Draw += c => c.DrawSolid(new ModRect(0, 0, 10, 10), ModColor.Gold);

            tabs.AddTab("Controls", page1);
            tabs.AddTab("Canvas", canvas);
            win.Content = tabs;

            var list = new UiDrawList();
            host.BuildDrawList(list, TextureSize, null, 1280, 720, ClientPhase.InWorld);

            // Click TextBox -> focus captured, typing & Backspace work.
            Assert.IsTrue(host.HandleMouseDown(box.ComputedBounds.X + 10, box.ComputedBounds.Y + 10, ModMouseButton.Left, ModKeyModifiers.None));
            Assert.IsTrue(host.HasTextInputFocus);
            Assert.IsTrue(host.HandleChar('A'));
            Assert.IsTrue(host.HandleChar('B'));
            Assert.IsTrue(host.HandleKeyDown("Backspace", ModKeyModifiers.None));
            Assert.AreEqual("A", box.Text);

            // Click Checkbox -> toggles state, as the game's does when let go.
            Assert.IsTrue(host.HandleMouseDown(cb.ComputedBounds.X + 8, cb.ComputedBounds.Y + 8, ModMouseButton.Left, ModKeyModifiers.None));
            Assert.IsFalse(cb.IsChecked);
            Assert.IsTrue(host.HandleMouseUp(cb.ComputedBounds.X + 8, cb.ComputedBounds.Y + 8, ModMouseButton.Left, ModKeyModifiers.None));
            Assert.IsTrue(cb.IsChecked);

            // Click ListView row 0 col 0 checkbox -> toggles row cell.
            var checkToggled = false;
            lv.CellCheckboxChanged += (_, _, val) => checkToggled = val;
            Assert.IsTrue(host.HandleMouseDown(lv.ComputedBounds.X + 10, lv.ComputedBounds.Y + 25, ModMouseButton.Left, ModKeyModifiers.None));
            Assert.IsTrue(checkToggled);
            Assert.IsTrue(row.Cells[0].Checked);

            // Switch to tab 1 (Canvas) and click with Right + Shift.
            tabs.SelectTab(1);
            list.Clear();
            host.BuildDrawList(list, TextureSize, null, 1280, 720, ClientPhase.InWorld);
            Assert.IsTrue(host.HandleMouseDown(canvas.ComputedBounds.X + 15, canvas.ComputedBounds.Y + 15, ModMouseButton.Right, ModKeyModifiers.Shift));
            Assert.AreEqual(1, canvasClicks);
            Assert.AreEqual(ModMouseButton.Right, lastBtn);
            Assert.AreEqual(ModKeyModifiers.Shift, lastMods);
        }

        [TestMethod]
        public void ModBar_SupportsPinningCustomIconsAndPregameTrigger()
        {
            LoadDats();
            var host = new ModUiHost(enablePersistence: false);
            var clicks = 0;
            var e1 = host.RegisterBarEntry("mod.goarrow", new ModBarEntryOptions { EntryId = "main", GroupId = "mod.goarrow", Title = "GoArrow", ShowInPregame = false, OnClick = () => clicks++ });
            var e2 = host.RegisterBarEntry("mod.goarrow", new ModBarEntryOptions { EntryId = "map", GroupId = "mod.goarrow", Title = "Dereth Map", ShowInPregame = false, OnClick = () => clicks += 10 });
            var customIcon = new ModTextureHandle(0xF0001234u, 20, 20, null);
            var mgr = host.RegisterBarEntry("core.mgr", new ModBarEntryOptions { EntryId = "mgr", Title = "Mod Manager", IconTexture = customIcon, ShowInPregame = true, OnClick = () => clicks += 100 });

            // Pregame renders the MODS button for ShowInPregame entries only.
            var list = new UiDrawList();
            host.BuildDrawList(list, TextureSize, null, 800, 600, ClientPhase.Pregame);
            Assert.IsTrue(host.HandleMouseDown(97, 61, ModMouseButton.Left, ModKeyModifiers.None));
            Assert.IsTrue(host.HandleMouseUp(97, 61, ModMouseButton.Left, ModKeyModifiers.None));
            Assert.AreEqual(100, clicks);

            // EnteringWorld (the login portal space) already shows the in-world bar; logoff hides it.
            list.Clear();
            host.BuildDrawList(list, TextureSize, null, 800, 600, ClientPhase.EnteringWorld);
            Assert.IsTrue(list.Quads.Count > 0);
            list.Clear();
            host.BuildDrawList(list, TextureSize, null, 800, 600, ClientPhase.LoggingOut);
            Assert.AreEqual(0, list.Quads.Count);

            // In-world renders full VVS bar with custom icon texture id.
            list.Clear();
            host.BuildDrawList(list, TextureSize, null, 1280, 720, ClientPhase.InWorld);
            Assert.IsTrue(list.Quads.Count > 0);
            var drewCustomIcon = false;
            for (var i = 0; i < list.Quads.Count; i++)
                if (list.Quads[i].TextureId == 0xF0001234u)
                    drewCustomIcon = true;
            Assert.IsTrue(drewCustomIcon);

            // A slot is the logout lamp's element: a press is heard, and the lamp's own picture stays away after it.
            var icon = list.Quads.ToList().First(q => q.TextureId == 0xF0001234u).Dest;
            var drawnBefore = list.Quads.ToList().Select(q => q.TextureId).Distinct().OrderBy(id => id).ToArray();
            var sounds = 0;
            host.UiSoundTriggered = (_, _) => sounds++;
            // the slot's media start on a frame with time passed, and the tick count only steps every 16 ms or so
            System.Threading.Thread.Sleep(20);
            list.Clear();
            host.BuildDrawList(list, TextureSize, null, 1280, 720, ClientPhase.InWorld);
            host.HandleMouseDown(icon.X + icon.Width / 2, icon.Y + icon.Height / 2, ModMouseButton.Left, ModKeyModifiers.None);
            host.HandleMouseUp(5, 700, ModMouseButton.Left, ModKeyModifiers.None);
            host.HandleMouseMove(5, 700, ModKeyModifiers.None);
            list.Clear();
            host.BuildDrawList(list, TextureSize, null, 1280, 720, ClientPhase.InWorld);
            Assert.AreEqual(1, sounds);
            CollectionAssert.AreEqual(drawnBefore, list.Quads.ToList().Select(q => q.TextureId).Distinct().OrderBy(id => id).ToArray());

            // Unpinning e2 hides it from bar.
            host.SetEntryPinned("mod.goarrow", "map", false);
            Assert.IsFalse(e2.PinnedToBar);

            e1.Dispose();
            e2.Dispose();
            mgr.Dispose();
            Assert.IsTrue(host.IsDormant);
        }

        [TestMethod]
        public void PopupsChooseAndCloseAndTheUnlockedBarIsDraggedByItsFrame()
        {
            LoadDats();
            var host = new ModUiHost(enablePersistence: false) { UiLocked = false };
            var win = host.CreateWindow("mod.pop", new ModWindowOptions { WindowId = "w", Title = "Popups", X = 100, Y = 100, Width = 240, Height = 160, Visible = true });
            var page = new ModPanel { LayoutMode = ModLayoutMode.VerticalStack, FillWidth = true, FillHeight = true };
            var combo = page.Add(new ModComboBox { Width = 140 });
            combo.Items.AddRange(new[] { "Global", "Server", "Character" });
            combo.SelectedIndex = 0;
            win.Content = page;
            host.RegisterBarEntry("mod.pop", new ModBarEntryOptions { Title = "Popups" });

            var list = new UiDrawList();
            void Draw()
            {
                list.Clear();
                host.BuildDrawList(list, TextureSize, null, 1280, 720, ClientPhase.InWorld);
            }
            void Click(int x, int y)
            {
                host.HandleMouseDown(x, y, ModMouseButton.Left, ModKeyModifiers.None);
                host.HandleMouseUp(x, y, ModMouseButton.Left, ModKeyModifiers.None);
                Draw();
            }
            Draw();

            var closedQuads = list.Quads.Count;

            // the rows are 18 high and hang under the combo box
            var box = combo.ComputedBounds;
            Click(box.X + 20, box.Y + 8);
            Click(box.X + 20, box.Y + box.Height + 18 + 9);
            Assert.AreEqual(1, combo.SelectedIndex);
            Assert.AreEqual(closedQuads, list.Quads.Count, "Choosing a row closes the drop-down.");

            var chosen = string.Empty;
            host.ShowContextMenu(600, 400, new[]
            {
                new ModContextMenuItem { Label = "First", OnClick = () => chosen = "First" },
                new ModContextMenuItem { Label = "Second", OnClick = () => chosen = "Second" }
            });
            Draw();
            Click(610, 400 + 18 + 9);
            Assert.AreEqual("Second", chosen);
            Assert.AreEqual(closedQuads, list.Quads.Count);

            // Escape closes without choosing
            host.ShowContextMenu(600, 400, new[] { new ModContextMenuItem { Label = "First" } });
            Draw();
            Assert.IsTrue(host.HandleKeyDown("Escape", ModKeyModifiers.None));
            Draw();
            Assert.AreEqual(closedQuads, list.Quads.Count);

            var (barX, barY) = host.BarPosition;
            Assert.IsTrue(host.HandleMouseDown(barX + 2, barY + 15, ModMouseButton.Left, ModKeyModifiers.None));
            host.HandleMouseMove(barX + 52, barY + 45, ModKeyModifiers.None);
            host.HandleMouseUp(barX + 52, barY + 45, ModMouseButton.Left, ModKeyModifiers.None);
            Assert.AreEqual((barX + 50, barY + 30), host.BarPosition);

            win.Dispose();
            host.UnregisterAllForMod("mod.pop");
            Assert.IsTrue(host.IsDormant);
        }

        [TestMethod]
        public void ModSettingsUiBuilder_BuildsTwoWayBoundControlsFromAttributes()
        {
            var settings = new SampleSettingsObj();
            var changes = 0;
            var root = ModSettingsUiBuilder.Build(settings, () => changes++) as ModScrollPanel;

            Assert.IsNotNull(root);
            Assert.IsTrue(root.Children.Count >= 5);

            var foundCheckbox = false;
            foreach (var child in root.Children)
            {
                if (child is ModCheckbox cb && cb.Label == "Enable Feature")
                {
                    foundCheckbox = true;
                    Assert.IsTrue(cb.IsChecked);
                    cb.IsChecked = false;
                    Assert.IsFalse(settings.Enabled);
                    Assert.AreEqual(1, changes);
                }
            }
            Assert.IsTrue(foundCheckbox);
        }

        [TestMethod]
        public void UiLock_DropdownToggle_ScrollbarThumbDrag_AndButtonReleaseClick_WorkCleanly()
        {
            LoadDats();

            var host = new ModUiHost(enablePersistence: false);
            var win = host.CreateWindow("mod.ux", new ModWindowOptions { WindowId = "main", Title = "UX", X = 100, Y = 80, Width = 300, Height = 200, Visible = true });

            var root = new ModPanel { LayoutMode = ModLayoutMode.VerticalStack, FillWidth = true, FillHeight = true, Padding = 4, Spacing = 4 };
            var combo = root.Add(new ModComboBox { Width = 140 });
            combo.Items.AddRange(new[] { "Global", "Server", "Character" });
            combo.SelectedIndex = 0;

            var btnClicks = 0;
            var btn = root.Add(new ModButton { Text = "Apply", Width = 90 });
            btn.Clicked += () => btnClicks++;

            var scroll = root.Add(new ModScrollPanel { LayoutMode = ModLayoutMode.VerticalStack, FillWidth = true, FillHeight = true, Padding = 2, Spacing = 4 });
            for (var i = 0; i < 15; i++)
                scroll.Add(new ModLabel { Text = $"Row {i}", FillWidth = true });
            win.Content = root;

            var list = new UiDrawList();
            host.UiLocked = true;
            host.BuildDrawList(list, TextureSize, null, 1280, 720, ClientPhase.InWorld);

            // Locked in-world: dragging titlebar does not move window.
            Assert.IsTrue(host.HandleMouseDown(160, 92, ModMouseButton.Left, ModKeyModifiers.None));
            host.HandleMouseMove(220, 140, ModKeyModifiers.None);
            host.HandleMouseUp(220, 140, ModMouseButton.Left, ModKeyModifiers.None);
            Assert.AreEqual(100, win.X);
            Assert.AreEqual(80, win.Y);

            // Unlocked: dragging titlebar moves window smoothly.
            host.UiLocked = false;
            Assert.IsTrue(host.HandleMouseDown(160, 92, ModMouseButton.Left, ModKeyModifiers.None));
            host.HandleMouseMove(210, 132, ModKeyModifiers.None);
            host.HandleMouseUp(210, 132, ModMouseButton.Left, ModKeyModifiers.None);
            Assert.AreEqual(150, win.X);
            Assert.AreEqual(120, win.Y);

            list.Clear();
            host.BuildDrawList(list, TextureSize, null, 1280, 720, ClientPhase.InWorld);

            // Dropdown opens on first click and closes cleanly on second click of the same combo box.
            var cx = combo.ComputedBounds.X + 20;
            var cy = combo.ComputedBounds.Y + 10;
            Assert.IsTrue(host.HandleMouseDown(cx, cy, ModMouseButton.Left, ModKeyModifiers.None));
            list.Clear();
            host.BuildDrawList(list, TextureSize, null, 1280, 720, ClientPhase.InWorld);
            var openQuadCount = list.Quads.Count;
            Assert.IsTrue(host.HandleMouseDown(cx, cy, ModMouseButton.Left, ModKeyModifiers.None));
            list.Clear();
            host.BuildDrawList(list, TextureSize, null, 1280, 720, ClientPhase.InWorld);
            Assert.IsTrue(list.Quads.Count < openQuadCount, "Clicking open ComboBox again must close its popup.");

            // Button fires on MouseUp inside button (not MouseDown), and cancels if released outside.
            var bx = btn.ComputedBounds.X + 10;
            var by = btn.ComputedBounds.Y + 10;
            Assert.IsTrue(host.HandleMouseDown(bx, by, ModMouseButton.Left, ModKeyModifiers.None));
            Assert.AreEqual(0, btnClicks);
            Assert.IsTrue(host.HandleMouseUp(bx + 200, by + 200, ModMouseButton.Left, ModKeyModifiers.None));
            Assert.AreEqual(0, btnClicks);
            Assert.IsTrue(host.HandleMouseDown(bx, by, ModMouseButton.Left, ModKeyModifiers.None));
            Assert.IsTrue(host.HandleMouseUp(bx, by, ModMouseButton.Left, ModKeyModifiers.None));
            Assert.AreEqual(1, btnClicks);

            // The game's scrollbar: its thumb starts under the 16 pixel up arrow.
            var sbX = scroll.ComputedBounds.Right - 8;
            var sbY = scroll.ComputedBounds.Y + 22;
            Assert.AreEqual(0, scroll.ScrollOffset);
            Assert.IsTrue(host.HandleMouseDown(sbX, sbY, ModMouseButton.Left, ModKeyModifiers.None));
            Assert.IsTrue(host.HandleMouseMove(sbX, sbY + 40, ModKeyModifiers.None));
            Assert.IsTrue(scroll.ScrollOffset > 0);
            Assert.IsTrue(host.HandleMouseUp(sbX, sbY + 40, ModMouseButton.Left, ModKeyModifiers.None));

            win.Dispose();

            // Focused textbox clears cleanly when its owning mod unloads so keyboard focus is never stuck.
            var textWin = host.CreateWindow("mod.unload", new ModWindowOptions { WindowId = "t", Title = "T", X = 40, Y = 40, Width = 220, Height = 100, Visible = true });
            var tb = new ModTextBox { X = 8, Y = 8, Width = 140 };
            var tbPanel = new ModPanel { FillWidth = true, FillHeight = true };
            tbPanel.Add(tb);
            textWin.Content = tbPanel;
            list.Clear();
            host.BuildDrawList(list, TextureSize, null, 1280, 720, ClientPhase.InWorld);
            Assert.IsTrue(host.HandleMouseDown(tb.ComputedBounds.X + 10, tb.ComputedBounds.Y + 10, ModMouseButton.Left, ModKeyModifiers.None));
            Assert.IsTrue(host.HasTextInputFocus);
            host.UnregisterAllForMod("mod.unload");
            Assert.IsFalse(host.HasTextInputFocus);
        }
    }
}
