using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;

using StbImageSharp;

using ACE.DatLoader;

namespace Mag_ACClient.UI
{
    /// <summary>
    /// The help windows of F1 and the Help button, built from the game folder's <c>helpcontent</c> files:
    /// one with the Contents, Index and News tabs, and one that shows a page.
    /// </summary>
    // retail: plugins/ACHelpPlugin.dll, whose window layouts are .ksml files read by Keystone.dll
    public sealed class HelpWindow
    {
        // the dat font of retail's sizes: its lists and tabs, and the larger one of its pages
        private const uint FontId = 0x40000008u;
        private const uint PageFontId = 0x4000000Au;
        private const uint ArrowUpId = 0x10000072u;
        private const uint ArrowDownId = 0x10000071u;
        private const int IconSize = 16;
        private const int PageLineHeight = 16;
        private static readonly UiColor LinkColor = new UiColor(0x33, 0x99, 0xFF);
        private static readonly UiColor SelectedTextColor = new UiColor(0xDB, 0xD6, 0xA8);

        private sealed class Button
        {
            public uint Up;
            public uint Down;
            public uint Disabled;
            public bool Enabled = true;
            public Action Click;
        }

        private sealed class Row
        {
            public string Label;
            public string Page;
            public int Depth;
            public uint IconClosed;
            public uint IconOpen;
            public bool Expanded;
            public readonly List<Row> Children = new List<Row>();
        }

        // A tree or a list: rows that scroll, one of them selected.
        private sealed class RowList
        {
            public readonly List<Row> Roots = new List<Row>();
            public readonly ScrollState Scroll = new ScrollState();
            public UiElement Element;
            public UiElement Scrollbar;
            public readonly ScrollState Across = new ScrollState();
            public UiElement AcrossScrollbar;
            public UiElement Joiner;
            public UiColor TextColor = UiColor.White;
            public UiColor SelectedColor = SelectedTextColor;
            public bool HasIcons;
            public Row Selected;
            public int ViewWidth;
            public int ViewHeight;

            public int RowHeight => HasIcons ? 17 : 13;

            // from the inner edge of the frame
            public int TextLeft(Row row) => HasIcons ? row.Depth * IconSize + IconSize + 5 : 5;

            public IEnumerable<Row> Shown => Flatten(Roots);

            private static IEnumerable<Row> Flatten(List<Row> rows)
            {
                foreach (var row in rows)
                {
                    yield return row;
                    if (row.Expanded)
                        foreach (var child in Flatten(row.Children))
                            yield return child;
                }
            }
        }

        private sealed class Tab
        {
            public UiElement Radio;
            public uint Checked;
            public uint Unchecked;
            public UiElement Pane;
            public RowList Rows;
        }

        private readonly Func<string> gameFolder;
        // shared by the screens, each of which has its own window: a renderer gets a picture once
        private static readonly Dictionary<(Func<uint, int, int, byte[], uint>, string), (uint Id, int Width, int Height)> Images =
            new Dictionary<(Func<uint, int, int, byte[], uint>, string), (uint, int, int)>();
        private readonly Dictionary<uint, (int Width, int Height)> imageSizes = new Dictionary<uint, (int, int)>();
        private readonly Dictionary<UiElement, Button> buttons = new Dictionary<UiElement, Button>();
        private readonly List<Tab> tabs = new List<Tab>();
        private readonly ScrollbarDrag scrollbarDrag = new ScrollbarDrag();
        private readonly Stack<string> back = new Stack<string>();
        private readonly Stack<string> forward = new Stack<string>();

        private HelpFolder folder;
        private UiElement root;
        private UiElement mainWindow;
        private UiElement pageWindow;
        private HudWindowManager windows;
        private Tab tab;

        private UiElement pageElement;
        private UiElement pageScrollbar;
        private Button backButton;
        private Button forwardButton;
        private readonly ScrollState pageScroll = new ScrollState(isText: true);
        private string page;
        private XElement pageBody;
        private IReadOnlyList<IReadOnlyList<HelpRun>> pageLines;
        private UiFont font;
        private UiFont pageFont;

        private UiElement editElement;
        private readonly TextEditor edit = new TextEditor();
        private bool editFocused;
        private bool focused;

        private UiElement pressed;
        private int mouseX;
        private int mouseY;
        private Action repeat;
        private UiElement repeatElement;
        private long repeatAt;

        public Func<uint, int, int, byte[], uint> ImageUploader { get; set; }

        public HelpWindow(Func<string> gameFolder = null)
        {
            this.gameFolder = gameFolder ?? (() => Path.GetDirectoryName(DatManager.PortalDat?.FilePath));
        }

        /// <summary>
        /// What to tell the player when <see cref="Open"/> finds no help.
        /// </summary>
        public string MissingMessage => $"The help window needs the helpcontent folder, which is missing from {gameFolder()}. Copy it there from an Asheron's Call installation to use the window.";

        public bool IsOpen => root != null && (mainWindow.Visible || pageWindow.Visible);

        /// <summary>
        /// Whether the help has the keyboard, from its opening until a press outside it. No key of the game's works then,
        /// though what is typed still reaches the field that had the input.
        /// </summary>
        // retail: CInputManager_WIN32::FireInputEvent fires no action while KeyStone::IsHelpFocused, and WM_CHAR does not ask
        public bool HasFocus => IsOpen && focused;

        /// <summary>
        /// Whether typing goes to the Index tab's box.
        /// </summary>
        public bool WantsKeyboard => HasFocus && editFocused && mainWindow.Visible && tab?.Pane == editElement?.Parent;

        /// <summary>
        /// A press of any button gives the help the keyboard, or takes it away.
        /// </summary>
        public bool FocusAt(int x, int y)
        {
            focused = Contains(x, y);
            return focused;
        }

        public UiElement RootElement => IsOpen ? root : null;

        /// <summary>
        /// Closes any open help window and opens a fresh one. Returns false when the game folder has no help.
        /// </summary>
        public bool Open()
        {
            Close();
            folder = HelpFolder.TryOpen(gameFolder());
            var main = folder?.Load("ac-help.ksml");
            var content = folder?.Load("ac-help-content.ksml");
            if (main?.Element("body") == null || content?.Element("body") == null)
                return false;

            root = new UiElement { MouseVisible = false };
            windows = new HudWindowManager(root);
            mainWindow = BuildWindow(main, () => mainWindow.Visible = false);
            pageWindow = BuildWindow(content, () => pageWindow.Visible = false);
            pageWindow.Visible = false;
            BuildPageWindow(content.Element("body"));
            BuildTabs(main.Element("body"));
            focused = true;
            return true;
        }

        public void Close()
        {
            root = null;
            mainWindow = pageWindow = pageElement = pageScrollbar = editElement = null;
            backButton = forwardButton = null;
            tab = null;
            tabs.Clear();
            buttons.Clear();
            back.Clear();
            forward.Clear();
            page = null;
            pageBody = null;
            pageLines = null;
            editFocused = false;
            focused = false;
            edit.SetText("");
            EndPress();
        }

        public bool Contains(int x, int y)
        {
            if (!IsOpen)
                return false;
            var hit = root.HitTest(x, y);
            return hit != null && hit != root;
        }

        public bool HandleMouseDown(int x, int y)
        {
            mouseX = x;
            mouseY = y;
            editFocused = false;
            if (!FocusAt(x, y))
                return false;

            var hit = root.HitTest(x, y);
            BringToFront(hit);

            if (buttons.TryGetValue(hit, out var button))
            {
                if (!button.Enabled)
                    return true;
                pressed = hit;
                hit.ImageTextureId = button.Down;
                // retail: a scrollbar's arrow acts when pressed, and again while held
                if (hit.ElementId is ArrowUpId or ArrowDownId)
                    StartRepeat(hit, () => hit.Clicked?.Invoke(hit));
                return true;
            }

            var scrollbar = HudController.FindAncestorByType(hit, UiElement.ScrollbarElementType);
            if (scrollbar != null)
            {
                scrollbarDrag.TryPress(scrollbar, x, y, () => (mouseX, mouseY), StartRepeatKeepingFirst);
                return true;
            }

            if (hit == editElement)
            {
                editFocused = true;
                return true;
            }

            var rows = tab?.Rows;
            if (hit == rows?.Element)
            {
                var row = rows.Shown.ElementAtOrDefault((rows.Scroll.Offset + y - hit.Bounds.Y - 1) / rows.RowHeight);
                if (row != null)
                    Select(rows, row);
                return true;
            }

            if (hit == pageElement)
            {
                pressed = hit;
                return true;
            }

            var tabHit = tabs.FirstOrDefault(t => t.Radio == hit);
            if (tabHit != null)
            {
                ShowTab(tabHit);
                return true;
            }

            windows.BeginDrag(hit, x, y);
            return true;
        }

        public void HandleMouseMove(int x, int y, int viewportWidth, int viewportHeight, bool snapToGrid = false)
        {
            mouseX = x;
            mouseY = y;
            if (!IsOpen)
                return;
            if (scrollbarDrag.IsActive)
                scrollbarDrag.Move(x, y);
            else
                windows.TryDrag(x, y, viewportWidth, viewportHeight, snapToGrid);
        }

        public void HandleMouseUp()
        {
            var released = pressed;
            EndPress();
            if (!IsOpen || released == null || !released.Bounds.Contains(mouseX, mouseY))
                return;

            if (released == pageElement)
            {
                var link = LinkAt(mouseX, mouseY);
                if (link != null)
                    ShowPage(link);
            }
            else if (buttons.TryGetValue(released, out var button) && released.ElementId is not (ArrowUpId or ArrowDownId))
                button.Click?.Invoke();
        }

        public bool HandleScroll(int x, int y, int delta)
        {
            if (!Contains(x, y))
                return false;

            var hit = root.HitTest(x, y);
            var window = WindowOf(hit);
            var scroll = window == pageWindow ? pageScroll : tab?.Rows?.Scroll;
            scroll?.StepBy(-delta);
            return true;
        }

        // True when the character goes no further: an editing key works on the help alone, a typed one reaches the game's field too.
        public bool HandleChar(char c)
        {
            if (!HasFocus)
                return false;
            if (c == '\b')
                HandleEditKey(ChatEditKey.Backspace);
            else if (c == '\x1B')
                editFocused = false;
            else if (WantsKeyboard && !char.IsControl(c))
            {
                edit.InsertChar(c);
                FindInIndex();
            }
            return char.IsControl(c);
        }

        public bool HandleEditKey(ChatEditKey key, bool extendSelection = false)
        {
            if (!HasFocus)
                return false;
            if (!WantsKeyboard)
                return true;
            var before = edit.Text;
            switch (key)
            {
                case ChatEditKey.Backspace: edit.Backspace(); break;
                case ChatEditKey.Delete: edit.Delete(); break;
                case ChatEditKey.Left: edit.MoveLeft(extendSelection); break;
                case ChatEditKey.Right: edit.MoveRight(extendSelection); break;
                case ChatEditKey.Home: edit.MoveCaret(0, extendSelection); break;
                case ChatEditKey.End: edit.MoveCaret(edit.Length, extendSelection); break;
                case ChatEditKey.WordLeft: edit.MoveWordLeft(extendSelection); break;
                case ChatEditKey.WordRight: edit.MoveWordRight(extendSelection); break;
                case ChatEditKey.SelectAll: edit.SelectAll(); break;
                case ChatEditKey.Escape: editFocused = false; break;
            }
            if (edit.Text != before)
                FindInIndex();
            return true;
        }

        public string CopySelectedText(bool cut)
        {
            if (!WantsKeyboard)
                return null;
            var before = edit.Text;
            var copied = cut ? edit.CutSelection() : edit.SelectedText;
            if (edit.Text != before)
                FindInIndex();
            return copied;
        }

        public void PasteText(string text)
        {
            if (!WantsKeyboard)
                return;
            edit.InsertText(text);
            FindInIndex();
        }

        public void Draw(UiDrawList list, int viewportWidth, int viewportHeight,
            Func<uint, (int Width, int Height)> getTextureSize, Func<uint, UiFont> getFont, UiRect clip)
        {
            if (!IsOpen)
                return;

            font = getFont(FontId) ?? font;
            pageFont = getFont(PageFontId) ?? pageFont;
            if (repeat != null && Environment.TickCount64 >= repeatAt)
            {
                // retail: no click while the mouse is off the button
                if (repeatElement.Bounds.Contains(mouseX, mouseY))
                    repeat();
                repeatAt = Environment.TickCount64 + 125;
            }

            if (editElement != null)
            {
                editElement.Text = edit.Text;
                editElement.CaretIndex = editFocused ? edit.CaretIndex : -1;
                editElement.CaretVisible = editFocused && Environment.TickCount64 / 530 % 2 == 0;
                (editElement.SelectionStart, editElement.SelectionEnd) = edit.HasSelection ? edit.SelectionRange : (-1, -1);
            }

            if (tab?.Rows is { } rows)
                ArrangeRows(rows);

            root.AuthoredWidth = viewportWidth;
            root.AuthoredHeight = viewportHeight;
            root.Layout(new UiRect(0, 0, viewportWidth, viewportHeight), viewportWidth, viewportHeight);

            if (pageWindow.Visible && pageFont != null && pageBody != null)
            {
                pageLines ??= HelpPageLayout.Build(pageBody, pageElement.Bounds.Width, text => pageFont.Measure(text, oneLine: true).Width);
                pageScroll.Measure(pageLines.Count * PageLineHeight, PageLineHeight, pageElement.Bounds.Height);
                pageScrollbar?.SyncScrollbar(pageScroll);
            }

            tab?.Rows?.Scrollbar.SyncScrollbar(tab.Rows.Scroll);
            tab?.Rows?.AcrossScrollbar.SyncScrollbar(tab.Rows.Across);

            root.EmitDraws(list, id => imageSizes.TryGetValue(id, out var size) ? size : getTextureSize(id), getFont, clip);
        }

        // A scrollbar shows only when the rows don't fit, and takes its place from the view, which can call for the other one.
        private void ArrangeRows(RowList rows)
        {
            var thickness = rows.Scrollbar.AuthoredWidth;
            var width = rows.Element.AuthoredWidth - 2;
            var height = rows.Element.AuthoredHeight - 2;
            var shown = rows.Shown.ToList();
            var contentHeight = shown.Count * rows.RowHeight;
            var contentWidth = font == null ? 0 : shown.Select(row => rows.TextLeft(row) + font.Measure(row.Label, oneLine: true).Width).DefaultIfEmpty().Max();

            var down = contentHeight > height;
            var across = contentWidth > width - (down ? thickness : 0);
            down = down || across && contentHeight > height - thickness;
            rows.ViewWidth = width - (down ? thickness : 0);
            rows.ViewHeight = height - (across ? thickness : 0);
            rows.Scroll.Measure(contentHeight, rows.RowHeight, rows.ViewHeight);
            rows.Across.Measure(contentWidth, IconSize, rows.ViewWidth);

            rows.Scrollbar.AuthoredHeight = rows.ViewHeight;
            var (_, bottom) = rows.Scrollbar.GetScrollbarButtons();
            bottom.AuthoredY = rows.ViewHeight - bottom.AuthoredHeight;
            rows.AcrossScrollbar.AuthoredWidth = rows.ViewWidth;
            var (_, right) = rows.AcrossScrollbar.GetScrollbarButtons();
            right.AuthoredX = rows.ViewWidth - right.AuthoredWidth;
            rows.Joiner.Visible = down && across;
        }

        private void EndPress()
        {
            if (pressed != null && buttons.TryGetValue(pressed, out var button))
                pressed.ImageTextureId = button.Enabled ? button.Up : button.Disabled;
            pressed = null;
            repeat = null;
            repeatElement = null;
            scrollbarDrag.End();
            windows?.EndDrag();
        }

        private void StartRepeat(UiElement element, Action action)
        {
            action();
            StartRepeatKeepingFirst(element, action);
        }

        // The caller has already done the action once.
        private void StartRepeatKeepingFirst(UiElement element, Action action)
        {
            repeatElement = element;
            repeat = action;
            repeatAt = Environment.TickCount64 + 500;
        }

        private UiElement WindowOf(UiElement element)
        {
            while (element != null && element.Parent != root)
                element = element.Parent;
            return element;
        }

        private void BringToFront(UiElement hit)
        {
            var window = WindowOf(hit);
            if (window != null && root.Children.Remove(window))
                root.Children.Add(window);
        }

        private void Select(RowList rows, Row row)
        {
            rows.Selected = row;
            row.Expanded = !row.Expanded && row.Children.Count > 0;
            if (!string.IsNullOrEmpty(row.Page))
                ShowPage(row.Page);
        }

        private void ShowPage(string name)
        {
            if (!pageWindow.Visible)
            {
                back.Clear();
                forward.Clear();
                page = null;
                pageWindow.Visible = true;
            }
            BringToFront(pageWindow);

            if (page != null && !page.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                back.Push(page);
                forward.Clear();
            }
            Load(name);
        }

        private void Go(Stack<string> from, Stack<string> to)
        {
            if (from.Count == 0)
                return;
            to.Push(page);
            Load(from.Pop());
        }

        private void Load(string name)
        {
            page = name;
            pageBody = folder.Load(name)?.Element("body")
                ?? new XElement("body", "404 Error!", new XElement("br"), "There was an error trying to open the KSML file:", new XElement("br"), name);
            pageLines = null;
            pageScroll.Offset = 0;
            Enable(backButton, back.Count > 0);
            Enable(forwardButton, forward.Count > 0);
        }

        private void Enable(Button button, bool enabled)
        {
            if (button == null)
                return;
            button.Enabled = enabled;
            foreach (var (element, candidate) in buttons)
                if (candidate == button)
                    element.ImageTextureId = enabled ? button.Up : button.Disabled;
        }

        private string LinkAt(int x, int y)
        {
            if (pageLines == null)
                return null;
            var index = (pageScroll.Offset + y - pageElement.Bounds.Y) / PageLineHeight;
            if (index < 0 || index >= pageLines.Count)
                return null;
            var left = x - pageElement.Bounds.X;
            return pageLines[index].FirstOrDefault(run => run.Link != null && left >= run.X && left < run.X + run.Width)?.Link;
        }

        // retail: the plugin's LB_FINDSTRING on each change of the box, which matches from the start of an entry
        private void FindInIndex()
        {
            var rows = tab?.Rows;
            if (rows == null || edit.Length == 0 || char.IsWhiteSpace(edit.Text[0]))
                return;

            var shown = rows.Shown.ToList();
            var found = shown.FindIndex(row => row.Label.StartsWith(edit.Text, StringComparison.OrdinalIgnoreCase));
            rows.Selected = found < 0 ? null : shown[found];
            if (found >= 0)
                rows.Scroll.MoveTo(found * rows.RowHeight);
        }

        private void ShowTab(Tab shown)
        {
            tab = shown;
            editFocused = false;
            foreach (var each in tabs)
            {
                each.Radio.ImageTextureId = each == shown ? each.Checked : each.Unchecked;
                if (each.Pane != null)
                    each.Pane.Visible = each == shown;
            }
        }

        // A window from its layout file: placed by its region, with its background, title bar and pictures.
        private UiElement BuildWindow(XElement ksml, Action close)
        {
            var region = ksml.Element("head")?.Elements("meta")
                .FirstOrDefault(meta => ((string)meta.Attribute("name"))?.StartsWith("Region#", StringComparison.OrdinalIgnoreCase) == true);
            var parts = ((string)region?.Attribute("content"))?.Split(',');
            var edges = parts?.Length == 4 && parts.All(part => int.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
                ? parts.Select(part => int.Parse(part, CultureInfo.InvariantCulture)).ToArray()
                : new[] { 0, 0, 255, 383 };

            var body = ksml.Element("body");
            var window = Add(root, edges[0], edges[1], edges[2] - edges[0] + 1, edges[3] - edges[1] + 1);
            window.ImageTextureId = Image((string)body.Attribute("background")).Id;

            var title = body.Element("title");
            if (title != null)
            {
                var bar = Add(window, 0, 0, Int(title, "width", window.AuthoredWidth), Int(title, "height", 30));
                bar.Type = UiElement.DragbarElementType;
                bar.ImageTextureId = Image((string)title.Attribute("imagebackground")).Id;
                var up = Image((string)title.Attribute("imageclosebuttonup"));
                AddButton(bar, Int(title, "imageclosebuttonleft", 0), Int(title, "imageclosebuttontop", 0), up,
                    Image((string)title.Attribute("imageclosebuttondown")).Id, 0, close);
            }
            return window;
        }

        private void BuildPageWindow(XElement body)
        {
            foreach (var spec in body.Elements("button").Where(b => (string)b.Attribute("id") is "oButtonBack" or "oButtonForward"))
            {
                var isBack = (string)spec.Attribute("id") == "oButtonBack";
                var up = Image((string)spec.Attribute("imageup"));
                var button = AddButton(pageWindow, Int(spec, "left", 0), Int(spec, "top", 0), up,
                    Image((string)spec.Attribute("imagedown")).Id, Image((string)spec.Attribute("imagedisabled")).Id,
                    isBack ? () => Go(back, forward) : () => Go(forward, back));
                if (isBack)
                    backButton = button;
                else
                    forwardButton = button;
                Enable(button, false);
            }

            var frame = body.Element("iframe");
            if (frame == null)
                return;
            pageElement = Add(pageWindow, Int(frame, "left", 16), Int(frame, "top", 82), Int(frame, "width", 220), Int(frame, "height", 254));
            pageElement.CustomDraw = DrawPage;

            var bar = body.Element("scroll");
            if (bar != null)
                pageScrollbar = AddScrollbar(pageWindow, Int(bar, "left", 236), Int(bar, "top", 82), Int(bar, "height", 254), bar, "", pageScroll);
        }

        private void BuildTabs(XElement body)
        {
            var frame = body.Element("iframe");
            if (frame == null)
                return;
            foreach (var radio in body.Elements("radiobutton"))
            {
                var added = new Tab
                {
                    Checked = Image((string)radio.Attribute("imagechecked")).Id,
                    Unchecked = Image((string)radio.Attribute("imageunchecked")).Id
                };
                var size = Image((string)radio.Attribute("imagechecked"));
                added.Radio = Add(mainWindow, Int(radio, "left", 0), Int(radio, "top", 0), size.Width, size.Height);
                var label = Add(added.Radio, 0, 0, size.Width, size.Height);
                label.Text = (string)radio.Attribute("text");
                label.TextColor = Color((string)radio.Attribute("textcolor"), SelectedTextColor);
                label.FontId = FontId;
                label.TextOneLine = true;
                label.HorizontalJustification = 1u;
                label.VerticalJustification = 1u;
                label.MouseVisible = false;

                var pane = folder.Load((string)radio.Attribute("href"))?.Element("body");
                if (pane != null)
                {
                    added.Pane = Add(mainWindow, Int(frame, "left", 11), Int(frame, "top", 67), Int(frame, "width", 230), Int(frame, "height", 280));
                    added.Pane.MouseVisible = false;
                    added.Rows = BuildPane(added.Pane, pane);
                }
                tabs.Add(added);
            }

            var checkedTab = body.Elements("radiobutton").ToList().FindIndex(radio => (string)radio.Attribute("checked") == "true");
            if (tabs.Count > 0)
                ShowTab(tabs[Math.Max(0, checkedTab)]);
        }

        // A tab's page: a tree or a list, with an edit box over the Index.
        private RowList BuildPane(UiElement pane, XElement body)
        {
            var box = body.Element("editbox");
            if (box != null)
            {
                var background = Image((string)box.Attribute("background"));
                editElement = Add(pane, Int(box, "left", 0), Int(box, "top", 0), Int(box, "width", background.Width), background.Height);
                editElement.ImageTextureId = background.Id;
                editElement.FontId = FontId;
                editElement.TextOneLine = true;
                editElement.TextEditable = true;
                editElement.VerticalJustification = 1u;
                editElement.MarginLeft = editElement.MarginRight = 4;
            }

            var spec = body.Element("treeview") ?? body.Element("listbox");
            if (spec == null)
                return null;

            var rows = new RowList
            {
                HasIcons = spec.Name.LocalName == "treeview",
                TextColor = Color((string)spec.Attribute("textcolor"), UiColor.White),
                SelectedColor = Color((string)spec.Attribute("texthighlightcolor"), SelectedTextColor)
            };
            AddRows(rows.Roots, spec, 0);

            int left = Int(spec, "left", 0), top = Int(spec, "top", 0), width = Int(spec, "width", 202), height = Int(spec, "height", 252);
            rows.Element = Add(pane, left, top, width, height);
            rows.Element.CustomDraw = (element, list, clip) => DrawRows(rows, list, clip);
            rows.Scrollbar = AddScrollbar(pane, 0, top + 1, height - 2, spec, "vs_", rows.Scroll);
            var thickness = rows.Scrollbar.AuthoredWidth;
            rows.Scrollbar.AuthoredX = left + width - 1 - thickness;
            rows.AcrossScrollbar = AddScrollbar(pane, left + 1, top + height - 1 - thickness, width - 2, spec, "hs_", rows.Across, horizontal: true);
            rows.Joiner = Add(pane, rows.Scrollbar.AuthoredX, rows.AcrossScrollbar.AuthoredY, thickness, thickness);
            rows.Joiner.ImageTextureId = Image((string)spec.Attribute("vs_joiner")).Id;
            rows.Joiner.MouseVisible = false;
            return rows;
        }

        private void AddRows(List<Row> rows, XElement parent, int depth)
        {
            foreach (var option in parent.Elements("option"))
            {
                var row = new Row
                {
                    Label = (string)option.Element("text")?.Attribute("text") ?? "",
                    Page = (string)option.Attribute("value"),
                    Depth = depth,
                    IconClosed = Image((string)option.Attribute("iconclosed")).Id,
                    IconOpen = Image((string)option.Attribute("iconopen")).Id
                };
                AddRows(row.Children, option, depth + 1);
                rows.Add(row);
            }
        }

        private void DrawRows(RowList rows, UiDrawList list, UiRect clip)
        {
            var bounds = rows.Element.Bounds;
            list.AddRectOutline(bounds, 1, new UiColor(0, 0, 0), clip);
            if (font == null)
                return;
            var area = clip.Intersect(new UiRect(bounds.X + 1, bounds.Y + 1, rows.ViewWidth, rows.ViewHeight));
            var left = bounds.X + 1 - rows.Across.Offset;
            var y = bounds.Y + 1 - rows.Scroll.Offset;
            foreach (var row in rows.Shown)
            {
                if (y + rows.RowHeight > area.Y && y < area.Bottom)
                {
                    if (rows.HasIcons)
                    {
                        var icon = row.Expanded || (row == rows.Selected && row.Children.Count == 0) ? row.IconOpen : row.IconClosed;
                        if (icon != 0)
                            list.AddImage(icon, new UiRect(left + 1 + row.Depth * IconSize, y, IconSize, IconSize), new System.Numerics.Vector4(0, 0, 1, 1), UiColor.White, area);
                    }
                    font.EmitText(list, row.Label, left + rows.TextLeft(row), y + (rows.RowHeight - font.LineHeight) / 2, int.MaxValue,
                        row == rows.Selected ? rows.SelectedColor : rows.TextColor, null, area, oneLine: true);
                }
                y += rows.RowHeight;
            }
        }

        private void DrawPage(UiElement element, UiDrawList list, UiRect clip)
        {
            if (pageLines == null)
                return;
            var area = clip.Intersect(element.Bounds);
            var y = element.Bounds.Y - pageScroll.Offset;
            foreach (var line in pageLines)
            {
                if (y + PageLineHeight > area.Y && y < area.Bottom)
                    foreach (var run in line)
                    {
                        var x = element.Bounds.X + run.X;
                        var top = y + (PageLineHeight - pageFont.LineHeight) / 2;
                        var color = run.Link != null || run.Text == HelpPageLayout.Bullet ? LinkColor : UiColor.White;
                        pageFont.EmitText(list, run.Text, x, top, int.MaxValue, color, null, area, oneLine: true);
                        if (run.Bold)
                            pageFont.EmitText(list, run.Text, x + 1, top, int.MaxValue, color, null, area, oneLine: true);
                        if (run.Link != null)
                            list.AddSolid(new UiRect(x, y + PageLineHeight - 2, run.Width, 1), color, area);
                    }
                y += PageLineHeight;
            }
        }

        // A scrollbar made of the help's own pictures, named by attributes of the element they are on.
        private UiElement AddScrollbar(UiElement parent, int x, int y, int length, XElement spec, string prefix, ScrollState scroll, bool horizontal = false)
        {
            (uint Id, int Width, int Height) Named(string name) => Image((string)spec.Attribute(prefix + name));
            int Along((uint Id, int Width, int Height) image) => horizontal ? image.Width : image.Height;

            var up = Named("uparrowimageup");
            var down = Named("downarrowimageup");
            var head = Named("sliderimagehead");
            var middle = Named("sliderimage");
            var foot = Named("sliderimagefoot");
            var thickness = up.Width > 0 ? up.Width : 15;

            // a part of the bar, placed along it
            UiElement Part(UiElement owner, int start, int size) =>
                horizontal ? Add(owner, start, 0, size, thickness) : Add(owner, 0, start, thickness, size);

            var bar = horizontal ? Add(parent, x, y, length, thickness) : Add(parent, x, y, thickness, length);
            bar.Type = UiElement.ScrollbarElementType;
            bar.ImageTextureId = Named("background").Id;
            bar.ScrollbarIsHorizontal = horizontal;
            bar.ScrollbarProportional = true;
            bar.ScrollbarHideDisabled = true;
            bar.ScrollbarMinThumbSize = Along(head) + Along(foot);

            var first = Part(bar, 0, Along(up));
            first.ElementId = ArrowUpId;
            var last = Part(bar, length - Along(down), Along(down));
            last.ElementId = ArrowDownId;
            foreach (var (arrow, image, pressedName) in new[] { (first, up, "uparrowimagedown"), (last, down, "downarrowimagedown") })
            {
                arrow.ImageTextureId = image.Id;
                buttons[arrow] = new Button { Up = image.Id, Down = Named(pressedName).Id };
            }

            var thumb = Part(bar, Along(up), Along(head) + Along(middle) + Along(foot));
            thumb.ElementId = 1u;
            Part(thumb, 0, Along(head)).ImageTextureId = head.Id;
            var center = Part(thumb, Along(head), Along(middle));
            center.ImageTextureId = middle.Id;
            var end = Part(thumb, Along(head) + Along(middle), Along(foot));
            end.ImageTextureId = foot.Id;
            if (horizontal)
            {
                center.RightEdge = end.RightEdge = 1;
                end.LeftEdge = 2;
            }
            else
            {
                center.BottomEdge = end.BottomEdge = 1;
                end.TopEdge = 2;
            }

            bar.BindScrollbar(scroll);
            return bar;
        }

        private static UiElement Add(UiElement parent, int x, int y, int width, int height)
        {
            var element = new UiElement { AuthoredX = x, AuthoredY = y, AuthoredWidth = width, AuthoredHeight = height };
            parent.AddChild(element);
            return element;
        }

        private Button AddButton(UiElement parent, int x, int y, (uint Id, int Width, int Height) up, uint down, uint disabled, Action click)
        {
            var element = Add(parent, x, y, up.Width, up.Height);
            element.ImageTextureId = up.Id;
            return buttons[element] = new Button { Up = up.Id, Down = down, Disabled = disabled, Click = click };
        }

        // Uploads a picture once for a renderer. Without an uploader (tests) it still has an id and a size, so the layout is the same.
        private (uint Id, int Width, int Height) Image(string name)
        {
            var path = folder.Resolve(name);
            if (path == null)
                return default;
            if (!Images.TryGetValue((ImageUploader, path), out var image))
            {
                try
                {
                    var decoded = ImageResult.FromMemory(File.ReadAllBytes(path), ColorComponents.RedGreenBlueAlpha);
                    var id = ImageUploader?.Invoke(0, decoded.Width, decoded.Height, decoded.Data) ?? 0;
                    image = (id, decoded.Width, decoded.Height);
                }
                catch (Exception)
                {
                    image = default;
                }
                Images[(ImageUploader, path)] = image;
            }
            if (image.Id != 0)
                imageSizes[image.Id] = (image.Width, image.Height);
            return image;
        }

        private static int Int(XElement element, string name, int fallback) =>
            int.TryParse((string)element.Attribute(name), out var value) ? value : fallback;

        // #rrggbb or #aarrggbb
        private static UiColor Color(string text, UiColor fallback)
        {
            if (text == null || text.Length is not (7 or 9) || !uint.TryParse(text.AsSpan(1), NumberStyles.HexNumber, null, out var value))
                return fallback;
            var alpha = text.Length == 9 ? (byte)(value >> 24) : (byte)255;
            return new UiColor((byte)(value >> 16), (byte)(value >> 8), (byte)value, alpha);
        }
    }
}
