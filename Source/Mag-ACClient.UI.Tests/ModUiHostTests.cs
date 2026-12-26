using System;
using System.IO;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Mag_ACClient.Mods;
using Mag_ACClient.Mods.UI;

namespace Mag_ACClient.UI.Tests
{
    [TestClass]
    public sealed class ModUiHostTests
    {
        private enum SampleMode { Alpha, Beta, Gamma }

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
        public void WindowZOrder_DualModeHud_AndClickThroughBehavior()
        {
            var host = new ModUiHost(enablePersistence: false) { UiLocked = false };
            var w1 = host.CreateWindow("mod.a", new ModWindowOptions { WindowId = "w1", Title = "One", X = 40, Y = 40, Width = 200, Height = 150, Visible = true });
            var w2 = host.CreateWindow("mod.b", new ModWindowOptions { WindowId = "w2", Title = "Two", X = 80, Y = 60, Width = 200, Height = 150, Visible = true, KeepContentVisibleWhenClosed = true });

            var list = new UiDrawList();
            host.BuildDrawList(list, null, null, 1280, 720, ClientPhase.InWorld);
            Assert.IsTrue(list.Quads.Count > 0);

            // Clicking inside w1 (outside w2) consumes click and brings w1 to front.
            Assert.IsTrue(host.HandleMouseDown(50, 50, ModMouseButton.Left, ModKeyModifiers.None));
            Assert.IsTrue(host.HandleMouseUp(50, 50, ModMouseButton.Left, ModKeyModifiers.None));

            // Closing w2 fully hides it (does not silently bounce to HudMode); explicitly setting HudMode pins it as click-through.
            w2.Visible = false;
            Assert.IsFalse(w2.Visible);
            Assert.IsFalse(w2.HudMode);

            var hudEvents = 0;
            w2.HudModeChanged += _ => hudEvents++;
            w2.HudMode = true;
            Assert.IsTrue(w2.HudMode);
            Assert.AreEqual(1, hudEvents);
            Assert.IsFalse(host.HandleMouseDown(260, 180, ModMouseButton.Left, ModKeyModifiers.None), "Click-through HUD mode must pass clicks to the 3D world.");

            w1.Dispose();
            w2.Dispose();
            Assert.IsTrue(host.IsDormant);
        }

        [TestMethod]
        public void Controls_TabsListViewTextBoxCheckboxSliderComboAndCanvas_HandleInputAndFocus()
        {
            var host = new ModUiHost(enablePersistence: false);
            var win = host.CreateWindow("mod.ctrl", new ModWindowOptions { WindowId = "main", Title = "Controls", X = 20, Y = 20, Width = 420, Height = 360, Visible = true });

            var tabs = new ModTabControl { FillWidth = true, FillHeight = true };
            var page1 = new ModPanel { LayoutMode = ModLayoutMode.VerticalStack, FillWidth = true, FillHeight = true, Padding = 4, Spacing = 4 };
            var box = page1.Add(new ModTextBox { FillWidth = true, Height = 22 });
            var cb = page1.Add(new ModCheckbox { Label = "Toggle", FillWidth = true, Height = 20 });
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
            host.BuildDrawList(list, null, null, 1280, 720, ClientPhase.InWorld);

            // Click TextBox -> focus captured, typing & Backspace work.
            Assert.IsTrue(host.HandleMouseDown(box.ComputedBounds.X + 10, box.ComputedBounds.Y + 10, ModMouseButton.Left, ModKeyModifiers.None));
            Assert.IsTrue(host.HasTextInputFocus);
            Assert.IsTrue(host.HandleChar('A'));
            Assert.IsTrue(host.HandleChar('B'));
            Assert.IsTrue(host.HandleKeyDown("Backspace", ModKeyModifiers.None));
            Assert.AreEqual("A", box.Text);

            // Click Checkbox -> toggles state.
            Assert.IsTrue(host.HandleMouseDown(cb.ComputedBounds.X + 8, cb.ComputedBounds.Y + 8, ModMouseButton.Left, ModKeyModifiers.None));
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
            host.BuildDrawList(list, null, null, 1280, 720, ClientPhase.InWorld);
            Assert.IsTrue(host.HandleMouseDown(canvas.ComputedBounds.X + 15, canvas.ComputedBounds.Y + 15, ModMouseButton.Right, ModKeyModifiers.Shift));
            Assert.AreEqual(1, canvasClicks);
            Assert.AreEqual(ModMouseButton.Right, lastBtn);
            Assert.AreEqual(ModKeyModifiers.Shift, lastMods);
        }

        [TestMethod]
        public void ModBar_SupportsGroupedEntriesFlyoutPinningAndPregameTrigger()
        {
            var host = new ModUiHost(enablePersistence: false);
            var clicks = 0;
            var e1 = host.RegisterBarEntry("mod.goarrow", new ModBarEntryOptions { EntryId = "main", GroupId = "mod.goarrow", Title = "GoArrow", ShowInPregame = false, OnClick = () => clicks++ });
            var e2 = host.RegisterBarEntry("mod.goarrow", new ModBarEntryOptions { EntryId = "map", GroupId = "mod.goarrow", Title = "Dereth Map", ShowInPregame = false, OnClick = () => clicks += 10 });
            var customIcon = new ModTextureHandle(0xF0001234u, 20, 20, null);
            var mgr = host.RegisterBarEntry("core.mgr", new ModBarEntryOptions { EntryId = "mgr", Title = "Mod Manager", IconTexture = customIcon, ShowInPregame = true, OnClick = () => clicks += 100 });

            // Pregame renders compact "Mods" button for ShowInPregame entries only.
            var list = new UiDrawList();
            host.BuildDrawList(list, null, null, 800, 600, ClientPhase.Pregame);
            Assert.IsTrue(host.HandleMouseDown(20, 20, ModMouseButton.Left, ModKeyModifiers.None));
            Assert.AreEqual(100, clicks);

            // EnteringWorld (the login portal space) already shows the in-world bar; logoff hides it.
            list.Clear();
            host.BuildDrawList(list, null, null, 800, 600, ClientPhase.EnteringWorld);
            Assert.IsTrue(list.Quads.Count > 0);
            list.Clear();
            host.BuildDrawList(list, null, null, 800, 600, ClientPhase.LoggingOut);
            Assert.AreEqual(0, list.Quads.Count);

            // In-world renders full VVS bar with custom icon texture id; FlyoutGrouped collapses GoArrow's 2 entries into 1 group button.
            host.BarGrouping = ModBarGroupingMode.FlyoutGrouped;
            list.Clear();
            host.BuildDrawList(list, null, null, 1280, 720, ClientPhase.InWorld);
            Assert.IsTrue(list.Quads.Count > 0);
            var drewCustomIcon = false;
            for (var i = 0; i < list.Quads.Count; i++)
                if (list.Quads[i].TextureId == 0xF0001234u)
                    drewCustomIcon = true;
            Assert.IsTrue(drewCustomIcon);

            // Unpinning e2 hides it from bar.
            host.SetEntryPinned("mod.goarrow", "map", false);
            Assert.IsFalse(e2.PinnedToBar);

            e1.Dispose();
            e2.Dispose();
            mgr.Dispose();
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
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DATs not found.");

            var host = new ModUiHost(enablePersistence: false);
            var win = host.CreateWindow("mod.ux", new ModWindowOptions { WindowId = "main", Title = "UX", X = 100, Y = 80, Width = 300, Height = 200, Visible = true });

            var root = new ModPanel { LayoutMode = ModLayoutMode.VerticalStack, FillWidth = true, FillHeight = true, Padding = 4, Spacing = 4 };
            var combo = root.Add(new ModComboBox { Width = 140, Height = 22 });
            combo.Items.AddRange(new[] { "Global", "Server", "Character" });
            combo.SelectedIndex = 0;

            var btnClicks = 0;
            var btn = root.Add(new ModButton { Text = "Apply", Width = 90, Height = 22 });
            btn.Clicked += () => btnClicks++;

            var scroll = root.Add(new ModScrollPanel { LayoutMode = ModLayoutMode.VerticalStack, FillWidth = true, FillHeight = true, Padding = 2, Spacing = 4 });
            for (var i = 0; i < 15; i++)
                scroll.Add(new ModLabel { Text = $"Row {i}", FillWidth = true, Height = 24 });
            win.Content = root;

            var list = new UiDrawList();
            host.UiLocked = true;
            host.BuildDrawList(list, null, null, 1280, 720, ClientPhase.InWorld);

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
            host.BuildDrawList(list, null, null, 1280, 720, ClientPhase.InWorld);

            // Dropdown opens on first click and closes cleanly on second click of the same combo box.
            var cx = combo.ComputedBounds.X + 20;
            var cy = combo.ComputedBounds.Y + 10;
            Assert.IsTrue(host.HandleMouseDown(cx, cy, ModMouseButton.Left, ModKeyModifiers.None));
            list.Clear();
            host.BuildDrawList(list, null, null, 1280, 720, ClientPhase.InWorld);
            var openQuadCount = list.Quads.Count;
            Assert.IsTrue(host.HandleMouseDown(cx, cy, ModMouseButton.Left, ModKeyModifiers.None));
            list.Clear();
            host.BuildDrawList(list, null, null, 1280, 720, ClientPhase.InWorld);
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
            var tb = new ModTextBox { X = 8, Y = 8, Width = 140, Height = 22 };
            var tbPanel = new ModPanel { FillWidth = true, FillHeight = true };
            tbPanel.Add(tb);
            textWin.Content = tbPanel;
            list.Clear();
            host.BuildDrawList(list, null, null, 1280, 720, ClientPhase.InWorld);
            Assert.IsTrue(host.HandleMouseDown(tb.ComputedBounds.X + 10, tb.ComputedBounds.Y + 10, ModMouseButton.Left, ModKeyModifiers.None));
            Assert.IsTrue(host.HasTextInputFocus);
            host.UnregisterAllForMod("mod.unload");
            Assert.IsFalse(host.HasTextInputFocus);
        }
    }
}
