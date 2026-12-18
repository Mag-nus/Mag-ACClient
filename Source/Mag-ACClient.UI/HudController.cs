using System;
using System.Collections.Generic;
using System.Text;

namespace Mag_ACClient.UI
{
    public enum HudPanelTab
    {
        Inventory = 0,
        Paperdoll = 1,
        Spellbook = 2,
        Vendor = 3,
        Trade = 4
    }

    public readonly record struct HudVitals(int Health, int MaxHealth, int Stamina, int MaxStamina, int Mana, int MaxMana);

    public readonly record struct RadarBlip(float DeltaX, float DeltaY, UiColor Color);

    /// <summary>
    /// Mounts the retail End-of-Retail floaty HUD LayoutDescs (Vitals 0x2100006C, Radar 0x21000074, Chat 0x2100006F, Toolbar 0x21000070, Panels 0x2100006E)
    /// and binds live game state and input to their child elements.
    /// </summary>
    public sealed class HudController
    {
        public const uint LayoutMainHud = 0x21000005u;
        public const uint LayoutVitals = 0x2100006Cu;
        public const uint LayoutChat = 0x2100006Fu;
        public const uint LayoutRadar = 0x21000074u;
        public const uint LayoutToolbar = 0x21000070u;
        public const uint LayoutExamine = 0x2100006Bu;
        public const uint LayoutPanels = 0x2100006Eu;
        public const uint DefaultFontId = 0x40000001u;

        // Retail child ElementIds inside the EoR floaty layouts.
        private const uint VitalsRootId = 0x100005F9u;
        private const uint HpMeterId = 0x100000E6u;
        private const uint StamMeterId = 0x100000ECu;
        private const uint ManaMeterId = 0x100000EEu;
        private const uint MeterFillId = 0x2u;
        private const uint MeterDepletedId = 0x100000E7u;
        private const uint HpTextId = 0x100000EBu;
        private const uint StamTextId = 0x100000EDu;
        private const uint ManaTextId = 0x100000EFu;
        private const uint VitalsOrnamentId = 0x100004A9u;

        private const uint RadarRootId = 0x100006D3u;
        private const uint RadarDiscId = 0x1000003Fu;
        private const uint RadarCoordsId = 0x1000003Eu;
        private const uint RadarDragId = 0x100006A3u;

        private const uint ChatRootId = 0x10000600u;
        private const uint ChatLogTextId = 0x10000011u;
        private const uint ChatEntryId = 0x10000016u;
        private const uint ChatUnreadArrowId = 0x1000048Cu;

        private const uint ToolbarRootId = 0x10000602u;
        private const uint TargetNameId = 0x1000019Fu;
        private const uint TargetGlowId = 0x100001A0u;
        private const uint TargetHealthId = 0x100001A1u;
        private const uint TargetItemManaId = 0x100001A2u;
        private const uint TargetStackEntryId = 0x100001A3u;
        private const uint TargetStackSliderId = 0x100001A4u;
        private const uint TabSocialId = 0x10000197u;
        private const uint TabMagicId = 0x10000198u;
        private const uint TabCharId = 0x10000199u;
        private const uint TabInventoryId = 0x100001B1u;

        private const uint PanelsRootId = 0x100005FEu;
        private const uint PanelsBodyId = 0x10000180u;
        private const uint PanelsInventorySlotId = 0x1000018Bu;

        private readonly Dictionary<uint, UiFont> fonts = new Dictionary<uint, UiFont>();
        private readonly List<(string Text, UiColor Color)> chatLines = new List<(string, UiColor)>();
        private readonly StringBuilder chatInput = new StringBuilder();
        private readonly List<RadarBlip> radarBlips = new List<RadarBlip>();
        private readonly List<string> panelRows = new List<string>();
        private readonly UiElement root;

        private UiElement vitalsPanel;
        private UiElement hpFill;
        private UiElement stamFill;
        private UiElement manaFill;
        private UiElement hpText;
        private UiElement stamText;
        private UiElement manaText;

        private UiElement radarPanel;
        private UiElement radarCoords;

        private UiElement chatPanel;
        private UiElement chatInputBox;

        private UiElement toolbarPanel;
        private UiElement targetNameEl;
        private UiElement targetHealthEl;

        private UiElement dockPanel;
        private UiElement[] fallbackTabs;

        private UiElement draggingElement;
        private int dragOffsetX;
        private int dragOffsetY;
        private int chatScroll;
        private int viewportWidth = 1280;
        private int viewportHeight = 720;
        private Func<uint, UiFont> currentFontResolver;

        public bool RetailLayoutsLoaded { get; }
        public bool LockUi { get; set; } = true;
        public bool ChatFocused { get; set; }
        public HudVitals Vitals { get; set; } = new HudVitals(100, 100, 100, 100, 100, 100);
        public string TargetName { get; set; }
        public float TargetHealthFraction { get; set; } = 1f;
        public string CoordinatesText { get; set; } = "42.1N, 33.6E";
        public float PlayerHeadingRadians { get; set; }
        public HudPanelTab ActiveTab { get; private set; } = HudPanelTab.Inventory;
        public bool ShowPanelsDock { get; set; }
        public Action<string> ChatSubmitted { get; set; }
        public IReadOnlyList<(string Text, UiColor Color)> ChatLines => chatLines;
        public string ChatInputText => chatInput.ToString();

        public HudController(bool loadRetailLayouts = true)
        {
            root = new UiElement
            {
                ElementId = LayoutMainHud,
                AuthoredWidth = 800,
                AuthoredHeight = 600,
                RightEdge = 1,
                BottomEdge = 1
            };

            if (loadRetailLayouts && TryMountRetailHud())
                RetailLayoutsLoaded = true;
            else
                BuildFallbackHud();
        }

        private bool TryMountRetailHud()
        {
            var vitals = UiElement.FromLayoutElement(LayoutVitals, VitalsRootId);
            var radar = UiElement.FromLayoutElement(LayoutRadar, RadarRootId);
            var chat = UiElement.FromLayoutElement(LayoutChat, ChatRootId);
            var toolbar = UiElement.FromLayoutElement(LayoutToolbar, ToolbarRootId);
            if (vitals == null && radar == null && chat == null && toolbar == null)
                return false;

            // Vitals 0x2100006C (160x58, top-center).
            if (vitals != null)
            {
                vitalsPanel = vitals;
                vitals.AuthoredX = 320;
                vitals.AuthoredY = 0;
                vitals.AuthoredWidth = 160;
                vitals.AuthoredHeight = 58;
                vitals.LeftEdge = 3;
                vitals.TopEdge = 1;
                vitals.RightEdge = 3;
                vitals.BottomEdge = 0;
                vitals.ZLevel = 10;
                vitals.Draggable = true;
                vitals.ApplyFloatyLockState(LockUi);

                HideById(vitals, VitalsOrnamentId);
                hpFill = BindMeter(vitals, HpMeterId);
                stamFill = BindMeter(vitals, StamMeterId);
                manaFill = BindMeter(vitals, ManaMeterId);
                hpText = vitals.FindById(HpTextId);
                stamText = vitals.FindById(StamTextId);
                manaText = vitals.FindById(ManaTextId);
                root.AddChild(vitals);
            }

            // Radar 0x21000074 (120x140, top-right).
            if (radar != null)
            {
                radarPanel = radar;
                radar.AuthoredX = 680;
                radar.AuthoredY = 0;
                radar.AuthoredWidth = 120;
                radar.AuthoredHeight = 140;
                radar.LeftEdge = 2;
                radar.TopEdge = 1;
                radar.RightEdge = 1;
                radar.BottomEdge = 0;
                radar.ZLevel = 10;
                radar.Draggable = true;
                radar.ApplyFloatyLockState(LockUi);

                if (LockUi)
                    HideById(radar, RadarDragId);
                var disc = radar.FindById(RadarDiscId);
                if (disc != null)
                    disc.CustomDraw = DrawRadarBlips;
                radarCoords = radar.FindById(RadarCoordsId);
                root.AddChild(radar);
            }

            // Chat 0x2100006F (410x100, bottom-left).
            if (chat != null)
            {
                chatPanel = chat;
                chat.AuthoredX = 0;
                chat.AuthoredY = 500;
                chat.AuthoredWidth = 410;
                chat.AuthoredHeight = 100;
                chat.LeftEdge = 1;
                chat.TopEdge = 2;
                chat.RightEdge = 0;
                chat.BottomEdge = 1;
                chat.ZLevel = 10;
                chat.ClipChildren = true;
                chat.Draggable = true;
                chat.ApplyFloatyLockState(LockUi);
                chat.Scrolled = (_, delta) => chatScroll = Math.Clamp(chatScroll + delta, 0, Math.Max(0, chatLines.Count - 1));

                HideById(chat, ChatUnreadArrowId);
                var logEl = chat.FindById(ChatLogTextId);
                if (logEl != null)
                {
                    logEl.ClipChildren = true;
                    logEl.CustomDraw = DrawChatLog;
                }

                chatInputBox = chat.FindById(ChatEntryId);
                if (chatInputBox != null)
                    chatInputBox.Clicked = _ => ChatFocused = true;
                root.AddChild(chat);
            }

            // Toolbar 0x21000070 (310x100, bottom-right, clipped to row 1 at height 100).
            if (toolbar != null)
            {
                toolbarPanel = toolbar;
                toolbar.AuthoredX = 490;
                toolbar.AuthoredY = 500;
                toolbar.AuthoredWidth = 310;
                toolbar.AuthoredHeight = 100;
                toolbar.LeftEdge = 2;
                toolbar.TopEdge = 2;
                toolbar.RightEdge = 1;
                toolbar.BottomEdge = 1;
                toolbar.ZLevel = 10;
                toolbar.ClipChildren = true;
                toolbar.ApplyFloatyLockState(LockUi);

                HideById(toolbar, TargetGlowId);
                HideById(toolbar, TargetItemManaId);
                HideById(toolbar, TargetStackEntryId);
                HideById(toolbar, TargetStackSliderId);

                targetNameEl = toolbar.FindById(TargetNameId);
                targetHealthEl = toolbar.FindById(TargetHealthId);

                BindTabClick(toolbar, TabInventoryId, HudPanelTab.Inventory);
                BindTabClick(toolbar, TabCharId, HudPanelTab.Paperdoll);
                BindTabClick(toolbar, TabMagicId, HudPanelTab.Spellbook);
                BindTabClick(toolbar, TabSocialId, HudPanelTab.Trade);
                root.AddChild(toolbar);
            }

            // Panels dock 0x2100006E (310x372, right-flush above toolbar, bottom: 100).
            var panels = UiElement.FromLayoutElement(LayoutPanels, PanelsRootId);
            if (panels != null)
            {
                dockPanel = panels;
                panels.AuthoredX = 490;
                panels.AuthoredY = 128;
                panels.AuthoredWidth = 310;
                panels.AuthoredHeight = 372;
                panels.LeftEdge = 2;
                panels.TopEdge = 2;
                panels.RightEdge = 1;
                panels.BottomEdge = 1;
                panels.ZLevel = 11;
                panels.ClipChildren = true;
                panels.Visible = ShowPanelsDock;
                panels.ApplyFloatyLockState(LockUi);

                var body = panels.FindById(PanelsBodyId);
                if (body != null)
                {
                    foreach (var child in body.Children)
                        child.Visible = child.ElementId == PanelsInventorySlotId;
                }
                root.AddChild(panels);
            }

            return true;
        }

        private void BuildFallbackHud()
        {
            vitalsPanel = new UiElement
            {
                ElementId = LayoutVitals,
                AuthoredX = 12,
                AuthoredY = 12,
                AuthoredWidth = 210,
                AuthoredHeight = 68,
                ZLevel = 10,
                Draggable = true,
                BackgroundColor = new UiColor(16, 18, 24, 200),
                BorderColor = new UiColor(120, 105, 72, 230),
                CustomDraw = DrawFallbackVitals
            };
            root.AddChild(vitalsPanel);

            chatPanel = new UiElement
            {
                ElementId = LayoutChat,
                AuthoredX = 12,
                AuthoredY = 432,
                AuthoredWidth = 420,
                AuthoredHeight = 156,
                ZLevel = 10,
                TopEdge = 2,
                BottomEdge = 1,
                ClipChildren = true,
                Draggable = true,
                BackgroundColor = new UiColor(12, 14, 18, 195),
                BorderColor = new UiColor(120, 105, 72, 230),
                CustomDraw = DrawChatLog,
                Scrolled = (_, delta) => chatScroll = Math.Clamp(chatScroll + delta, 0, Math.Max(0, chatLines.Count - 1))
            };
            chatInputBox = new UiElement
            {
                ElementId = LayoutChat + 1,
                AuthoredX = 4,
                AuthoredY = 130,
                AuthoredWidth = 412,
                AuthoredHeight = 22,
                ZLevel = 5,
                TopEdge = 2,
                RightEdge = 1,
                BottomEdge = 1,
                BackgroundColor = new UiColor(24, 28, 36, 230),
                BorderColor = new UiColor(95, 85, 62, 230),
                Clicked = _ => ChatFocused = true
            };
            chatPanel.AddChild(chatInputBox);
            root.AddChild(chatPanel);

            dockPanel = new UiElement
            {
                ElementId = LayoutPanels,
                AuthoredX = 538,
                AuthoredY = 340,
                AuthoredWidth = 250,
                AuthoredHeight = 248,
                ZLevel = 10,
                LeftEdge = 2,
                TopEdge = 2,
                RightEdge = 1,
                BottomEdge = 1,
                ClipChildren = true,
                Draggable = true,
                BackgroundColor = new UiColor(16, 18, 24, 205),
                BorderColor = new UiColor(120, 105, 72, 230)
            };

            string[] tabLabels = { "Inv", "Gear", "Spell", "Vend", "Trade" };
            fallbackTabs = new UiElement[tabLabels.Length];
            for (var i = 0; i < tabLabels.Length; i++)
            {
                var tab = (HudPanelTab)i;
                var btn = new UiElement
                {
                    ElementId = LayoutPanels + 10u + (uint)i,
                    AuthoredX = 4 + i * 48,
                    AuthoredY = 4,
                    AuthoredWidth = 46,
                    AuthoredHeight = 20,
                    ZLevel = 5,
                    Text = tabLabels[i],
                    TextColor = UiColor.White,
                    BackgroundColor = i == 0 ? new UiColor(72, 62, 42, 235) : new UiColor(30, 32, 40, 220),
                    BorderColor = new UiColor(120, 105, 72, 230),
                    Clicked = _ => SelectTab(tab)
                };
                fallbackTabs[i] = btn;
                dockPanel.AddChild(btn);
            }
            root.AddChild(dockPanel);
        }

        private static UiElement BindMeter(UiElement rootEl, uint meterId)
        {
            var meter = rootEl.FindById(meterId);
            if (meter == null)
                return null;

            HideById(meter, MeterDepletedId);
            return meter.FindById(MeterFillId) ?? meter;
        }

        private void BindTabClick(UiElement toolbar, uint buttonId, HudPanelTab tab)
        {
            var btn = toolbar.FindById(buttonId);
            if (btn != null)
                btn.Clicked = _ =>
                {
                    if (ShowPanelsDock && ActiveTab == tab)
                        ShowPanelsDock = false;
                    else
                    {
                        ShowPanelsDock = true;
                        SelectTab(tab);
                    }
                };
        }

        private static void HideById(UiElement parent, uint elementId)
        {
            var el = parent.FindById(elementId);
            if (el != null)
                el.Visible = false;
        }

        public void SelectTab(HudPanelTab tab)
        {
            ActiveTab = tab;
            if (fallbackTabs != null)
                for (var i = 0; i < fallbackTabs.Length; i++)
                    fallbackTabs[i].BackgroundColor = i == (int)tab ? new UiColor(72, 62, 42, 235) : new UiColor(30, 32, 40, 220);
        }

        public void AddChatMessage(string text, UiColor? color = null)
        {
            if (string.IsNullOrEmpty(text))
                return;

            chatLines.Add((text, color ?? new UiColor(230, 230, 230, 255)));
            if (chatLines.Count > 200)
                chatLines.RemoveAt(0);
            chatScroll = 0;
        }

        public void SetRadarBlips(IEnumerable<RadarBlip> blips)
        {
            radarBlips.Clear();
            radarBlips.AddRange(blips);
        }

        public void SetPanelRows(IEnumerable<string> rows)
        {
            panelRows.Clear();
            panelRows.AddRange(rows);
        }

        public bool HandleMouseDown(int x, int y)
        {
            var hit = root.HitTest(x, y);
            if (hit == null || hit == root)
            {
                ChatFocused = false;
                return false;
            }

            if (hit != chatInputBox)
                ChatFocused = false;

            hit.Clicked?.Invoke(hit);
            if (hit.Draggable && !LockUi)
            {
                draggingElement = hit;
                dragOffsetX = x - hit.Bounds.X;
                dragOffsetY = y - hit.Bounds.Y;
            }
            return true;
        }

        public void HandleMouseUp()
        {
            draggingElement = null;
        }

        public void HandleMouseMove(int x, int y)
        {
            if (draggingElement == null)
                return;

            var dx = (x - dragOffsetX) - draggingElement.Bounds.X;
            var dy = (y - dragOffsetY) - draggingElement.Bounds.Y;
            if (draggingElement.LeftEdge == 3)
            {
                draggingElement.AuthoredX = draggingElement.Bounds.X;
                draggingElement.LeftEdge = 1;
                draggingElement.RightEdge = 0;
            }
            if (draggingElement.TopEdge == 3)
            {
                draggingElement.AuthoredY = draggingElement.Bounds.Y;
                draggingElement.TopEdge = 1;
                draggingElement.BottomEdge = 0;
            }
            draggingElement.AuthoredX += dx;
            draggingElement.AuthoredY += dy;
            Layout(viewportWidth, viewportHeight);
        }

        public bool HandleScroll(int x, int y, int delta)
        {
            var hit = root.HitTest(x, y);
            while (hit != null)
            {
                if (hit.Scrolled != null)
                {
                    hit.Scrolled(hit, delta);
                    return true;
                }
                hit = hit.Parent;
            }
            return false;
        }

        public bool HandleChar(char c)
        {
            if (!ChatFocused)
                return false;

            if (c == '\r' || c == '\n')
            {
                var line = chatInput.ToString();
                chatInput.Clear();
                if (!string.IsNullOrWhiteSpace(line))
                {
                    AddChatMessage("> " + line, new UiColor(160, 220, 255, 255));
                    ChatSubmitted?.Invoke(line);
                }
                return true;
            }

            if (c == '\b')
            {
                if (chatInput.Length > 0)
                    chatInput.Length--;
                return true;
            }

            if (!char.IsControl(c) && chatInput.Length < 180)
                chatInput.Append(c);
            return true;
        }

        public void Layout(int width, int height)
        {
            viewportWidth = Math.Max(1, width);
            viewportHeight = Math.Max(1, height);
            root.Layout(new UiRect(0, 0, viewportWidth, viewportHeight), 800, 600);
        }

        public void BuildDrawList(UiDrawList list, Func<uint, (int Width, int Height)> getTextureSize, Func<uint, UiFont> fontResolver = null)
        {
            list.Clear();
            SyncLiveElements();
            Layout(viewportWidth, viewportHeight);

            UiFont ResolveFont(uint id)
            {
                if (fontResolver != null)
                    return fontResolver(id);

                if (!fonts.TryGetValue(id, out var font))
                    fonts[id] = font = UiFont.LoadFromDat(id, getTextureSize);
                return font;
            }

            currentFontResolver = ResolveFont;
            root.EmitDraws(list, getTextureSize, ResolveFont, new UiRect(0, 0, viewportWidth, viewportHeight));
        }

        private void SyncLiveElements()
        {
            if (hpFill != null)
                hpFill.FillFraction = Vitals.MaxHealth > 0 ? Math.Clamp(Vitals.Health / (float)Vitals.MaxHealth, 0f, 1f) : 0f;
            if (stamFill != null)
                stamFill.FillFraction = Vitals.MaxStamina > 0 ? Math.Clamp(Vitals.Stamina / (float)Vitals.MaxStamina, 0f, 1f) : 0f;
            if (manaFill != null)
                manaFill.FillFraction = Vitals.MaxMana > 0 ? Math.Clamp(Vitals.Mana / (float)Vitals.MaxMana, 0f, 1f) : 0f;

            if (hpText != null)
                hpText.Text = $"{Vitals.Health}/{Vitals.MaxHealth}";
            if (stamText != null)
                stamText.Text = $"{Vitals.Stamina}/{Vitals.MaxStamina}";
            if (manaText != null)
                manaText.Text = $"{Vitals.Mana}/{Vitals.MaxMana}";

            if (radarCoords != null)
                radarCoords.Text = CoordinatesText;

            if (chatInputBox != null)
                chatInputBox.Text = ChatFocused ? chatInput + "_" : chatInput.ToString();

            var hasTarget = !string.IsNullOrEmpty(TargetName);
            if (targetNameEl != null)
                targetNameEl.Text = hasTarget ? TargetName : string.Empty;
            if (targetHealthEl != null)
            {
                targetHealthEl.Visible = hasTarget;
                var fill = targetHealthEl.FindById(MeterFillId) ?? targetHealthEl;
                fill.FillFraction = Math.Clamp(TargetHealthFraction, 0f, 1f);
            }

            if (dockPanel != null && RetailLayoutsLoaded)
                dockPanel.Visible = ShowPanelsDock;
        }

        private void DrawRadarBlips(UiElement el, UiDrawList list, UiRect clip)
        {
            var cx = el.Bounds.X + el.Bounds.Width / 2;
            var cy = el.Bounds.Y + el.Bounds.Height / 2;
            var radius = Math.Min(el.Bounds.Width, el.Bounds.Height) / 2 - 10;
            list.AddSolid(new UiRect(cx - 2, cy - 2, 4, 4), UiColor.White, clip);

            foreach (var blip in radarBlips)
            {
                var bx = (int)MathF.Round(blip.DeltaX / 100f * radius);
                var by = (int)MathF.Round(-blip.DeltaY / 100f * radius);
                if (bx * bx + by * by > radius * radius)
                    continue;
                list.AddSolid(new UiRect(cx + bx - 2, cy + by - 2, 4, 4), blip.Color, clip);
            }
        }

        private void DrawChatLog(UiElement el, UiDrawList list, UiRect clip)
        {
            var font = currentFontResolver?.Invoke(el.FontId != 0 ? el.FontId : DefaultFontId);
            if (font == null || chatLines.Count == 0)
                return;

            var lineH = Math.Max(12, font.LineHeight);
            var availableH = Math.Max(0, el.Bounds.Height - 4);
            var maxVisible = Math.Max(1, availableH / lineH);
            var end = Math.Max(0, chatLines.Count - chatScroll);
            var start = Math.Max(0, end - maxVisible);

            var y = el.Bounds.Y + 2;
            for (var i = start; i < end; i++)
            {
                var (text, color) = chatLines[i];
                font.EmitText(list, text, el.Bounds.X + 4, y, Math.Max(0, el.Bounds.Width - 8), color, UiColor.Black, clip);
                y += lineH;
            }
        }

        private void DrawFallbackVitals(UiElement el, UiDrawList list, UiRect clip)
        {
            var font = currentFontResolver?.Invoke(DefaultFontId);
            DrawBar(list, font, el.Bounds.X + 8, el.Bounds.Y + 8, el.Bounds.Width - 16, 14, Vitals.Health, Vitals.MaxHealth, new UiColor(190, 42, 42, 240), "HP", clip);
            DrawBar(list, font, el.Bounds.X + 8, el.Bounds.Y + 27, el.Bounds.Width - 16, 14, Vitals.Stamina, Vitals.MaxStamina, new UiColor(195, 170, 40, 240), "ST", clip);
            DrawBar(list, font, el.Bounds.X + 8, el.Bounds.Y + 46, el.Bounds.Width - 16, 14, Vitals.Mana, Vitals.MaxMana, new UiColor(45, 95, 200, 240), "MN", clip);
        }

        private static void DrawBar(UiDrawList list, UiFont font, int x, int y, int w, int h, int value, int max, UiColor fill, string label, UiRect clip)
        {
            list.AddSolid(new UiRect(x, y, w, h), new UiColor(24, 24, 30, 230), clip);
            var frac = max > 0 ? Math.Clamp(value / (float)max, 0f, 1f) : 0f;
            var fillW = (int)MathF.Round(w * frac);
            if (fillW > 0)
                list.AddSolid(new UiRect(x, y, fillW, h), fill, clip);
            font?.EmitText(list, $"{label} {value}/{max}", x + 4, y, w - 8, UiColor.White, UiColor.Black, clip);
        }
    }
}
