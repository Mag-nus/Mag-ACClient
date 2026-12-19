using System;
using System.Collections.Generic;
using System.Text;

using ACE.Entity.Enum;
using Mag_ACClient.Assets;

namespace Mag_ACClient.UI
{
    public enum HudPanelTab
    {
        Inventory = 0,
        Paperdoll = 1,
        Spellbook = 2,
        Vendor = 3,
        Trade = 4,
        Map = 5,
        Journal = 6,
        Options = 7,
        Social = 8
    }

    public readonly record struct HudVitals(
        int Health,
        int MaxHealth,
        int Stamina,
        int MaxStamina,
        int Mana,
        int MaxMana,
        float HealthFoodPool = 0f,
        float StaminaFoodPool = 0f,
        float ManaFoodPool = 0f);

    public readonly record struct RadarBlip(float DeltaX, float DeltaY, UiColor Color);

    public readonly record struct HudConfirmationRequest(ConfirmationType Type, uint ContextId, string Text);

    public sealed class HudScreenNotice
    {
        public string Text { get; init; }
        public UiColor Color { get; init; }
        public double RemainingSeconds { get; set; }
        public double TotalSeconds { get; init; }
    }

    /// <summary>
    /// Mounts the retail End-of-Retail floaty HUD LayoutDescs (Vitals 0x2100006C, Radar 0x21000074, Chat 0x2100006F, Toolbar 0x21000070, Panels 0x2100006E)
    /// and binds live game state and input to their child elements.
    /// </summary>
    public sealed class HudController : IUiScreen
    {
        public const uint LayoutMainHud = 0x21000005u;
        public const uint LayoutVitals = 0x2100006Cu;
        public const uint LayoutChat = 0x2100006Fu;
        public const uint LayoutRadar = 0x21000074u;
        public const uint LayoutToolbar = 0x21000070u;
        public const uint LayoutExamine = 0x2100006Bu;
        public const uint LayoutPanels = 0x2100006Eu;
        public const uint LayoutSecureTrade = 0x2100000Du;
        public const uint LayoutVendor = 0x21000012u;
        public const uint LayoutInventory = 0x21000022u;
        public const uint LayoutPaperdoll = 0x21000024u;
        public const uint LayoutMapWindow = 0x21000027u;
        public const uint LayoutSpellbook = 0x21000032u;
        public const uint LayoutTreasureMapPage = 0x21000077u;
        public const uint DefaultFontId = 0x40000001u;

        // Retail child ElementIds inside the EoR floaty layouts.
        private const uint VitalsRootId = 0x100005F9u;
        private const uint HpMeterId = 0x100000E6u;
        private const uint StamMeterId = 0x100000ECu;
        private const uint ManaMeterId = 0x100000EEu;
        private const uint MeterFillId = 0x2u;
        private const uint MeterDepletedId = 0x100000E7u;
        private const uint HungerTickElementId = 0x10000700u;
        private const uint HpTextId = 0x100000EBu;
        private const uint StamTextId = 0x100000EDu;
        private const uint ManaTextId = 0x100000EFu;
        private const uint VitalsOrnamentId = 0x100004A9u;

        // Retail Examine (0x2100006B), SecureTrade (0x2100000D), and CustomDM TreasureMap (0x21000027 / 0x21000077) ElementIds.
        private const uint ExamineRootId = 0x100005F2u;
        private const uint ExamineTitleId = 0x1000012Du;
        private const uint ExamineCloseBtnId = 0x100005F3u;
        private const uint ExamineItemPageId = 0x1000012Eu;
        private const uint ExamineCreaturePageId = 0x10000140u;
        private const uint ExamineSpellPageId = 0x10000153u;
        private const uint ExamineIconId = 0x1000013Au;
        private const uint ExamineBodyTextId = 0x1000013Cu;
        private const uint ExamineScrollGutterId = 0x100005F8u;
        private const uint TradeRootId = 0x1000007Au;
        private const uint TradePartnerNameId = 0x1000007Eu;
        private const uint TradePartnerIndicatorId = 0x1000007Fu;
        private const uint TradePartnerTotalId = 0x10000080u;
        private const uint TradePartnerListId = 0x10000081u;
        private const uint TradeSelfNameId = 0x10000085u;
        private const uint TradeAcceptButtonId = 0x10000086u;
        private const uint TradeSelfTotalId = 0x10000087u;
        private const uint TradeSelfListId = 0x10000088u;
        private const uint TradeClearAllId = 0x1000008Au;
        private const uint TradeCloseId = 0x1000008Bu;
        private const uint MapWindowRootId = 0x100001F2u;
        private const uint TreasureTabPageId = 0x1000070Cu;
        private const uint TreasureParchmentId = 0x100001E9u;
        private const uint TreasureCaptionId = 0x10000702u;
        private const uint TreasureEmptyTextId = 0x10000703u;
        private const uint TreasureFirstTileId = 0x10000706u;
        private const uint TreasureMarkId = 0x1000070Au;
        private const uint SelectionBorderTextureId = 0x06000F7Eu;

        private const uint RadarRootId = 0x100006D3u;
        private const uint RadarDiscId = 0x1000003Fu;
        private const uint RadarCoordsId = 0x1000003Eu;
        private const uint RadarLockBtnId = 0x10000619u;
        private const uint RadarLockStateLocked = 0x10000063u;
        private const uint RadarLockStateUnlocked = 0x10000064u;
        private const uint RadarDragId = 0x100006A3u;

        private const uint ChatRootId = 0x10000600u;
        private const uint ChatLogTextId = 0x10000011u;
        private const uint ChatScrollbarId = 0x10000012u;
        private const uint ChatEntryId = 0x10000016u;
        private const uint ChatSendBtnId = 0x10000019u;
        private const uint ChatMaximizeBtnId = 0x1000046Fu;
        private const uint ChatMaximizeStateExpanded = 0x10000047u;
        private const uint ChatMaximizeStateRestored = 0x10000048u;
        private const uint ChatUnreadArrowId = 0x1000048Cu;
        private static readonly uint[] ChatLampButtonIds = { 0x10000522u, 0x10000523u, 0x10000524u, 0x10000525u };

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
        private const uint TabJournalId = 0x1000055Au;
        private const uint TabMapId = 0x1000019Au;
        private const uint TabOptionsId = 0x1000019Bu;
        private const uint TabInventoryId = 0x100001B1u;
        private const uint ToolbarExamineBtnId = 0x100001A5u;

        private const uint PanelsRootId = 0x100005FEu;
        private const uint PanelsBodyId = 0x10000180u;
        private const uint PanelsInventorySlotId = 0x1000018Bu;
        private const uint PanelsMapSlotId = 0x1000018Cu;
        private const uint PanelsOptionsSlotId = 0x1000018Du;
        private const uint PanelsCharSlotId = 0x1000018Eu;
        private const uint PanelsJournalSlotId = 0x10000559u;
        private const uint PanelsSocialSlotId = 0x1000018Fu;
        private const uint PanelsMagicSlotId = 0x10000190u;
        private const uint SpellbookPageContentId = 0x100002ACu;
        private const uint InventoryTitleId = 0x100001D3u;
        private const uint InventoryContentsTitleId = 0x100001C5u;
        private const uint InventoryItemGridId = 0x100001C6u;
        private const uint InventoryGridScrollbarId = 0x100001C7u;
        private const uint InventoryTopContainerId = 0x100001C9u;
        private const uint InventoryBurdenTextId = 0x100001D8u;
        private const uint InventoryBurdenMeterId = 0x100001D9u;

        // Retail gmPaperDollUI::PostInit hides the 9 body-armor slot overlays (toggled by the Slots checkbox) and 3 Aetheria sigil slots by default.
        private static readonly uint[] DefaultHiddenPaperDollSlots =
        {
            0x100005ABu, 0x100005ACu, 0x100005ADu, 0x100005AEu, 0x100005AFu, 0x100005B0u, 0x100005B1u, 0x100005B2u, 0x100005B3u,
            0x10000595u, 0x10000596u, 0x10000597u
        };

        private readonly Dictionary<uint, UiFont> fonts = new Dictionary<uint, UiFont>();
        private readonly List<(string Text, UiColor Color)> chatLinesCompat = new List<(string, UiColor)>();
        private readonly List<(UiRect Rect, string TellTarget)> visibleTellLinks = new List<(UiRect, string)>();
        private readonly List<(UiRect Rect, int TabIndex)> visibleChatTabButtons = new List<(UiRect, int)>();
        private readonly List<RadarBlip> radarBlips = new List<RadarBlip>();
        private readonly List<string> panelRows = new List<string>();
        private readonly List<HudItemEntry> inventoryItems = new List<HudItemEntry>();
        private readonly Dictionary<EquipMask, HudItemEntry> equippedItems = new Dictionary<EquipMask, HudItemEntry>();
        private readonly List<SpellbookEntry> spellbookEntries = new List<SpellbookEntry>();
        private readonly UiElement root;

        private UiElement vitalsPanel;
        private UiElement hpMeter;
        private UiElement stamMeter;
        private UiElement manaMeter;
        private UiElement hpFill;
        private UiElement stamFill;
        private UiElement manaFill;
        private UiElement hpText;
        private UiElement stamText;
        private UiElement manaText;

        private UiElement radarPanel;
        private UiElement radarCoords;
        private UiElement radarLockBtn;

        private UiElement chatPanel;
        private UiElement chatLogEl;
        private UiElement chatInputBox;
        private UiElement chatUnreadArrow;
        private UiElement chatMaximizeBtn;
        private bool chatMaximized;
        private int chatSavedY;
        private int chatSavedHeight;

        private UiElement toolbarPanel;
        private UiElement targetNameEl;
        private UiElement targetHealthEl;

        private UiElement dockPanel;
        private UiElement panelsBody;
        private UiElement dockContent;
        private readonly Dictionary<HudPanelTab, UiElement> panelPages = new Dictionary<HudPanelTab, UiElement>();
        private UiElement invTitleEl;
        private UiElement invContentsEl;
        private UiElement invBurdenTextEl;
        private UiElement invBurdenMeterEl;
        private UiElement invTopContainerEl;
        private UiElement invItemGridEl;
        private UiElement examinePanel;
        private UiElement examineTitleEl;
        private UiElement examineIconEl;
        private UiElement examineBodyEl;
        private UiElement tradePanel;
        private UiElement mapPanel;
        private UiElement[] fallbackTabs;

        private UiElement draggingElement;
        private int dragOffsetX;
        private int dragOffsetY;
        private UiElement hoveredElement;
        private uint hoveredSavedState;
        private UiElement pressedElement;
        private uint pressedSavedState;
        private int lastMouseX;
        private int lastMouseY;
        private double hoverIdleSeconds;
        private readonly List<HudScreenNotice> screenNotices = new List<HudScreenNotice>();
        private readonly List<HudConfirmationRequest> confirmationQueue = new List<HudConfirmationRequest>();
        private readonly HashSet<UiElement> userMovedPanels = new HashSet<UiElement>();
        private bool draggedThisGesture;
        private int viewportWidth = 1280;
        private int viewportHeight = 720;
        private Func<uint, UiFont> currentFontResolver;
        private Func<ItemIconSpec, uint> currentIconResolver;

        public ClientFeatureFlags Flags { get; }
        public bool RetailLayoutsLoaded { get; }
        public bool LockUi { get; set; } = true;
        public bool ShiftHeld { get; set; }
        public bool ShowTooltips { get; set; } = true;
        public float DefaultTooltipDelay { get; set; } = 0.25f;
        public string WorldHoverTooltip { get; set; }
        public bool ChatFocused { get; set; }
        public bool LocalEchoSubmittedChat { get; set; } = true;
        public bool HasActiveConfirmation => confirmationQueue.Count > 0;
        public IReadOnlyList<HudScreenNotice> ScreenNotices => screenNotices;
        public string ActiveTooltipText { get; private set; }
        public Action<ConfirmationType, uint, bool> ConfirmationResponded { get; set; }
        public Action LockUiChanged { get; set; }
        public Action LayoutChanged { get; set; }
        public string CharacterName { get; set; } = "Character";
        public int BurdenPercent { get; set; }
        public HudVitals Vitals { get; set; } = new HudVitals(100, 100, 100, 100, 100, 100);
        public string TargetName { get; set; }
        public float TargetHealthFraction { get; set; } = 1f;
        public string CoordinatesText { get; set; } = "42.1N, 33.6E";
        public float PlayerHeadingRadians { get; set; }
        public HudPanelTab ActiveTab { get; private set; } = HudPanelTab.Inventory;
        public bool ShowPanelsDock { get; set; }
        public bool ShowExaminePanel { get; set; }
        public TargetIndicatorState TargetIndicator { get; set; }
        public AppraisalData CurrentExamine { get; set; }
        public ItemIconSpec CurrentExamineIcon { get; set; }
        public VendorState Vendor { get; } = new VendorState();
        public SecureTradeState Trade { get; } = new SecureTradeState();
        public TreasureMapState TreasureMap { get; private set; } = TreasureMapState.Empty;
        public MagicSchool SpellbookFilter { get; set; } = MagicSchool.None;
        public Action<string> ChatSubmitted { get; set; }
        public Action ExamineTargetRequested { get; set; }
        public Action<HudItemEntry> InventoryItemClicked { get; set; }
        public Action<uint, uint> UiSoundTriggered { get; set; }
        public ChatManager Chat { get; } = new ChatManager();
        public IReadOnlyList<(string Text, UiColor Color)> ChatLines => chatLinesCompat;
        public string ChatInputText => Chat.InputText;
        public bool ChatMaximized => chatMaximized;
        public IReadOnlyList<HudItemEntry> InventoryItems => inventoryItems;
        public IReadOnlyDictionary<EquipMask, HudItemEntry> EquippedItems => equippedItems;
        public IReadOnlyList<SpellbookEntry> SpellbookEntries => spellbookEntries;

        public HudController(bool loadRetailLayouts = true, ClientFeatureFlags flags = null)
        {
            Flags = flags ?? ClientFeatureFlags.CreateRetail();
            root = new UiElement
            {
                ElementId = LayoutMainHud,
                AuthoredWidth = 800,
                AuthoredHeight = 600,
                RightEdge = 1,
                BottomEdge = 1,
                MouseVisible = false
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
                hpMeter = vitals.FindById(HpMeterId);
                stamMeter = vitals.FindById(StamMeterId);
                manaMeter = vitals.FindById(ManaMeterId);
                hpFill = BindMeter(vitals, HpMeterId);
                stamFill = BindMeter(vitals, StamMeterId);
                manaFill = BindMeter(vitals, ManaMeterId);
                if (hpMeter != null)
                    hpMeter.CustomDraw = (el, list, clip) => DrawFallbackHungerTick(el, Vitals.HealthFoodPool, list, clip);
                if (stamMeter != null)
                    stamMeter.CustomDraw = (el, list, clip) => DrawFallbackHungerTick(el, Vitals.StaminaFoodPool, list, clip);
                if (manaMeter != null)
                    manaMeter.CustomDraw = (el, list, clip) => DrawFallbackHungerTick(el, Vitals.ManaFoodPool, list, clip);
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
                radarLockBtn = radar.FindById(RadarLockBtnId);
                if (radarLockBtn != null)
                {
                    radarLockBtn.SetState(LockUi ? RadarLockStateLocked : RadarLockStateUnlocked);
                    if (string.IsNullOrEmpty(radarLockBtn.TooltipText))
                        radarLockBtn.TooltipText = "Lock / Unlock UI";
                    radarLockBtn.Clicked = _ => SetLockUi(!LockUi);
                }
                var disc = radar.FindById(RadarDiscId);
                if (disc != null)
                    disc.PostCustomDraw = DrawRadarBlips;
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
                chat.Scrolled = (_, delta) => Chat.ScrollActiveTab(delta);

                chatUnreadArrow = chat.FindById(ChatUnreadArrowId);
                if (chatUnreadArrow != null)
                {
                    chatUnreadArrow.Visible = false;
                    chatUnreadArrow.Clicked = _ => Chat.JumpActiveTabToBottom();
                    if (string.IsNullOrEmpty(chatUnreadArrow.TooltipText))
                        chatUnreadArrow.TooltipText = "Jump to latest chat";
                }
                chatMaximizeBtn = chat.FindById(ChatMaximizeBtnId);
                if (chatMaximizeBtn != null)
                {
                    chatMaximizeBtn.Clicked = _ => ToggleChatMaximize();
                    if (string.IsNullOrEmpty(chatMaximizeBtn.TooltipText))
                        chatMaximizeBtn.TooltipText = "Expand / Collapse Chat";
                }
                var sendBtn = chat.FindById(ChatSendBtnId);
                if (sendBtn != null)
                    sendBtn.Clicked = _ => SubmitCurrentChatInput();
                for (var i = 0; i < ChatLampButtonIds.Length; i++)
                {
                    var tabIdx = i + 1;
                    var lamp = chat.FindById(ChatLampButtonIds[i]);
                    if (lamp != null)
                    {
                        lamp.Clicked = _ => Chat.SelectTab(Chat.ActiveTabIndex == tabIdx ? 0 : tabIdx);
                        if (string.IsNullOrEmpty(lamp.TooltipText))
                            lamp.TooltipText = $"Chat Tab {tabIdx} ({Chat.Tabs[tabIdx].Name})";
                    }
                }
                ShowScrollbar(chat, ChatScrollbarId);
                chatLogEl = chat.FindById(ChatLogTextId);
                if (chatLogEl != null)
                {
                    chatLogEl.ClipChildren = true;
                    chatLogEl.CustomDraw = DrawChatLog;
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
                toolbar.PopulateItemListSlots();

                HideById(toolbar, TargetGlowId);
                HideById(toolbar, TargetItemManaId);
                HideById(toolbar, TargetStackEntryId);
                HideById(toolbar, TargetStackSliderId);

                targetNameEl = toolbar.FindById(TargetNameId);
                targetHealthEl = toolbar.FindById(TargetHealthId);

                BindTabClick(toolbar, TabInventoryId, HudPanelTab.Inventory);
                BindTabClick(toolbar, TabCharId, HudPanelTab.Paperdoll);
                BindTabClick(toolbar, TabMagicId, HudPanelTab.Spellbook);
                BindTabClick(toolbar, TabJournalId, HudPanelTab.Journal);
                BindTabClick(toolbar, TabMapId, HudPanelTab.Map);
                BindTabClick(toolbar, TabOptionsId, HudPanelTab.Options);
                BindTabClick(toolbar, TabSocialId, HudPanelTab.Social);
                var examineBtn = toolbar.FindById(ToolbarExamineBtnId);
                if (examineBtn != null)
                {
                    if (string.IsNullOrEmpty(examineBtn.TooltipText))
                        examineBtn.TooltipText = "Examine Selected (E)";
                    examineBtn.Clicked = _ => ExamineTargetRequested?.Invoke();
                }
                AssignDefaultTooltip(toolbar, TabInventoryId, "Inventory");
                AssignDefaultTooltip(toolbar, TabCharId, "Character / Paperdoll");
                AssignDefaultTooltip(toolbar, TabMagicId, "Spellbook");
                AssignDefaultTooltip(toolbar, TabJournalId, "Quest Journal");
                AssignDefaultTooltip(toolbar, TabMapId, "Map");
                AssignDefaultTooltip(toolbar, TabOptionsId, "Options");
                AssignDefaultTooltip(toolbar, TabSocialId, "Social / Fellowship");
                root.AddChild(toolbar);
            }

            // Panels dock 0x2100006E (310x440, right-flush above toolbar, bottom: 100).
            var panels = UiElement.FromLayoutElement(LayoutPanels, PanelsRootId);
            if (panels != null)
            {
                dockPanel = panels;
                panels.ResizeAuthored(310, 440);
                panels.AuthoredX = 490;
                panels.AuthoredY = 60;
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
                    panelsBody = body;
                    foreach (var child in body.Children)
                    {
                        child.Visible = child.ElementId == PanelsInventorySlotId;
                        WireDockPageTabsAndClose(child);
                    }

                    RegisterPanelPage(body, HudPanelTab.Inventory, PanelsInventorySlotId);
                    RegisterPanelPage(body, HudPanelTab.Paperdoll, PanelsCharSlotId);
                    RegisterPanelPage(body, HudPanelTab.Spellbook, PanelsMagicSlotId);
                    RegisterPanelPage(body, HudPanelTab.Journal, PanelsJournalSlotId);
                    RegisterPanelPage(body, HudPanelTab.Map, PanelsMapSlotId);
                    RegisterPanelPage(body, HudPanelTab.Options, PanelsOptionsSlotId);
                    RegisterPanelPage(body, HudPanelTab.Social, PanelsSocialSlotId);

                    dockContent = body.FindById(PanelsInventorySlotId) ?? body;
                    dockContent.ClipChildren = true;
                    dockContent.PopulateItemListSlots();
                    dockContent.PostCustomDraw = DrawActiveDockPanel;

                    foreach (var hiddenSlot in DefaultHiddenPaperDollSlots)
                        HideById(dockContent, hiddenSlot);

                    ShowScrollbar(dockContent, InventoryGridScrollbarId);

                    invTitleEl = dockContent.FindById(InventoryTitleId);
                    invContentsEl = dockContent.FindById(InventoryContentsTitleId);
                    invBurdenTextEl = dockContent.FindById(InventoryBurdenTextId);
                    invBurdenMeterEl = dockContent.FindById(InventoryBurdenMeterId);
                    invTopContainerEl = dockContent.FindById(InventoryTopContainerId);
                    invItemGridEl = dockContent.FindById(InventoryItemGridId);
                    if (invItemGridEl != null)
                    {
                        for (var i = 0; i < invItemGridEl.Children.Count; i++)
                        {
                            var slotIndex = i;
                            invItemGridEl.Children[i].Clicked = _ => OnInventorySlotClicked(slotIndex);
                        }
                    }

                    var spellbookContent = body.FindById(SpellbookPageContentId);
                    if (spellbookContent != null)
                    {
                        spellbookContent.ClipChildren = true;
                        spellbookContent.PostCustomDraw = DrawSpellbookList;
                    }

                    mapPanel = body.FindById(PanelsMapSlotId);
                }
                root.AddChild(panels);
            }

            // Floaty Examine panel 0x2100006B (root 0x100005F2, retail 310x400 with 8-piece borders, title bar, close button, and 3 examine pages).
            var examine = UiElement.FromLayoutElement(LayoutExamine, ExamineRootId);
            if (examine != null)
            {
                examinePanel = examine;
                examine.AuthoredX = 16;
                examine.AuthoredY = 96;
                examine.LeftEdge = 1;
                examine.TopEdge = 1;
                examine.RightEdge = 0;
                examine.BottomEdge = 0;
                examine.ZLevel = 6;
                examine.Draggable = true;
                examine.Visible = ShowExaminePanel;
                examine.ApplyFloatyLockState(LockUi);

                // Hide only the non-item examine sub-pages so borders, title bar (0x1000012D), and close button (0x100005F3) remain intact.
                HideById(examine, ExamineCreaturePageId);
                HideById(examine, ExamineSpellPageId);
                // 0x100005F8 overlays the same semi-transparent scrim (0x06004CC2) over 0x1000012E via retail Blit_Normal copy; hide to avoid double-blending in alpha pass.
                HideById(examine, ExamineScrollGutterId);

                examineTitleEl = examine.FindById(ExamineTitleId);
                var examineCloseBtn = examine.FindById(ExamineCloseBtnId);
                if (examineCloseBtn != null)
                    examineCloseBtn.Clicked = _ => ShowExaminePanel = false;
                examineIconEl = examine.FindById(ExamineIconId);
                examineBodyEl = examine.FindById(ExamineBodyTextId);
                if (examineBodyEl != null)
                {
                    examineBodyEl.ClipChildren = true;
                    examineBodyEl.PostCustomDraw = DrawExamineBody;
                }
                root.AddChild(examine);
            }

            // Secure Trade panel 0x2100000D (root 0x1000007A).
            var trade = UiElement.FromLayoutElement(LayoutSecureTrade, TradeRootId);
            if (trade != null)
            {
                tradePanel = trade;
                trade.AuthoredX = 180;
                trade.AuthoredY = 120;
                trade.LeftEdge = 3;
                trade.TopEdge = 3;
                trade.RightEdge = 3;
                trade.BottomEdge = 3;
                trade.ZLevel = 5;
                trade.Draggable = true;
                trade.Visible = Trade.Visible;

                var partnerList = trade.FindById(TradePartnerListId);
                if (partnerList != null)
                    partnerList.CustomDraw = (el, list, clip) => DrawItemStrip(Trade.PartnerItems, el, list, clip);
                var selfList = trade.FindById(TradeSelfListId);
                if (selfList != null)
                    selfList.CustomDraw = (el, list, clip) => DrawItemStrip(Trade.SelfItems, el, list, clip);
                var acceptBtn = trade.FindById(TradeAcceptButtonId);
                if (acceptBtn != null)
                    acceptBtn.Clicked = _ =>
                    {
                        if (Trade.TradeButtonState != UiElement.StateDisabled)
                            Trade.SelfAccepted = !Trade.SelfAccepted;
                    };
                var clearBtn = trade.FindById(TradeClearAllId);
                if (clearBtn != null)
                    clearBtn.Clicked = _ => Trade.Reset();
                var closeBtn = trade.FindById(TradeCloseId);
                if (closeBtn != null)
                    closeBtn.Clicked = _ => Trade.Visible = false;
                root.AddChild(trade);
            }

            // Fallback standalone Map window 0x21000027 if PanelsBody did not provide 0x1000018C.
            if (mapPanel == null)
            {
                var map = UiElement.FromLayoutElement(LayoutMapWindow, MapWindowRootId);
                if (map != null)
                {
                    mapPanel = map;
                    map.AuthoredX = 490;
                    map.AuthoredY = 128;
                    map.LeftEdge = 2;
                    map.TopEdge = 2;
                    map.RightEdge = 1;
                    map.BottomEdge = 1;
                    map.ZLevel = 7;
                    map.Visible = false;
                    root.AddChild(map);
                }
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
                Scrolled = (_, delta) => Chat.ScrollActiveTab(delta)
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

        private static void ShowScrollbar(UiElement parent, uint scrollbarId)
        {
            var sb = parent.FindById(scrollbarId);
            if (sb == null)
                return;

            sb.Visible = true;
            var thumb = sb.FindById(1u);
            if (thumb != null)
            {
                var trackH = Math.Max(16, sb.AuthoredHeight - 32);
                thumb.AuthoredY = 16;
                thumb.ResizeAuthored(thumb.AuthoredWidth, Math.Min(trackH, Math.Max(16, trackH / 2)));
            }
        }

        public void SelectTab(HudPanelTab tab)
        {
            ActiveTab = tab;
            if (panelsBody != null)
            {
                panelPages.TryGetValue(tab, out var target);
                target ??= dockContent;
                foreach (var child in panelsBody.Children)
                    child.Visible = child == target;
            }
            if (fallbackTabs != null)
                for (var i = 0; i < fallbackTabs.Length; i++)
                    fallbackTabs[i].BackgroundColor = i == (int)tab ? new UiColor(72, 62, 42, 235) : new UiColor(30, 32, 40, 220);
        }

        private void RegisterPanelPage(UiElement body, HudPanelTab tab, uint slotElementId)
        {
            var page = body.FindById(slotElementId);
            if (page != null)
                panelPages[tab] = page;
        }

        private void WireDockPageTabsAndClose(UiElement page)
        {
            // Close button on every retail dock page sits at top-right (~x=276, y=0, type=1).
            foreach (var child in page.Children)
                if (child.Type == 1 && child.AuthoredX >= 250 && child.AuthoredY <= 4 && child.AuthoredWidth <= 32)
                    child.Clicked = _ => ShowPanelsDock = false;

            // Retail tabbed pages (type 0x8) pair top-row tab buttons (type 0xC at y=0) with stacked content sub-pages (y>=20, w>=250).
            if (page.Type != 0x8u)
                return;

            var tabButtons = new List<UiElement>();
            var subPages = new List<UiElement>();
            foreach (var child in page.Children)
            {
                if (child.Type == 0xCu && child.AuthoredY <= 4 && child.AuthoredHeight <= 30)
                    tabButtons.Add(child);
                else if (child.AuthoredY >= 20 && child.AuthoredWidth >= 250)
                    subPages.Add(child);
            }

            if (tabButtons.Count == 0 || subPages.Count == 0)
                return;

            tabButtons.Sort((a, b) => a.AuthoredX.CompareTo(b.AuthoredX));
            subPages.Sort((a, b) => a.UiReadOrder.CompareTo(b.UiReadOrder));

            void ShowSubTab(int activeIdx)
            {
                for (var i = 0; i < subPages.Count; i++)
                    subPages[i].Visible = i == activeIdx;
            }

            ShowSubTab(0);
            var pairCount = Math.Min(tabButtons.Count, subPages.Count);
            for (var i = 0; i < pairCount; i++)
            {
                var tabIdx = i;
                tabButtons[i].Clicked = _ => ShowSubTab(tabIdx);
            }
        }

        private void OnInventorySlotClicked(int slotIndex)
        {
            if (slotIndex < 0 || slotIndex >= inventoryItems.Count)
                return;

            for (var i = 0; i < inventoryItems.Count; i++)
                inventoryItems[i].Selected = i == slotIndex;

            InventoryItemClicked?.Invoke(inventoryItems[slotIndex]);
        }

        public void AddChatMessage(string text, UiColor? color = null, ChatMessageType type = ChatMessageType.Broadcast, string senderName = null)
        {
            if (string.IsNullOrEmpty(text))
                return;

            if ((int)type == ChatManager.TransientNoticeChannel)
            {
                var (clean, _) = ChatManager.ParseMarkup(text);
                AddScreenNotice(clean, color ?? ChatManager.GetChannelColor(type));
                return;
            }

            Chat.AddMessage(text, type, color, senderName);
            chatLinesCompat.Clear();
            foreach (var entry in Chat.Tabs[0].Lines)
                chatLinesCompat.Add((entry.Text, entry.Color));
        }

        public void ToggleChatMaximize()
        {
            if (chatPanel == null)
                return;

            const int ExpandedHeight = 260;
            if (!chatMaximized)
            {
                chatSavedY = chatPanel.AuthoredY;
                chatSavedHeight = chatPanel.AuthoredHeight;
                chatMaximized = true;
                var newH = Math.Max(ExpandedHeight, chatSavedHeight);
                var deltaH = newH - chatSavedHeight;
                chatPanel.ResizeAuthored(chatPanel.AuthoredWidth, newH);

                // Retail gmMainChatUI::OnMaximizeButton grows down only when in upper half with room; otherwise shifts up clamped to viewport.
                var growDown = chatPanel.Bounds.Y + newH < viewportHeight && chatPanel.Bounds.Y < viewportHeight / 2;
                if (!growDown)
                    chatPanel.AuthoredY = Math.Max(0, chatSavedY - deltaH);
            }
            else
            {
                chatMaximized = false;
                var restoreH = chatSavedHeight > 0 ? chatSavedHeight : 100;
                chatPanel.ResizeAuthored(chatPanel.AuthoredWidth, restoreH);
                chatPanel.AuthoredY = chatSavedY;
            }

            if (chatMaximizeBtn != null)
            {
                var state = chatMaximized ? ChatMaximizeStateExpanded : ChatMaximizeStateRestored;
                if (chatMaximizeBtn.HasState(state))
                    chatMaximizeBtn.SetState(state);
            }
            Layout(viewportWidth, viewportHeight);
        }

        public bool HandleChatKey(ChatEditKey key)
        {
            if (HasActiveConfirmation)
            {
                if (key == ChatEditKey.Enter)
                    RespondToConfirmation(true);
                else if (key == ChatEditKey.Escape)
                    RespondToConfirmation(false);
                return true;
            }

            if (!ChatFocused)
                return false;

            switch (key)
            {
                case ChatEditKey.Enter:
                    SubmitCurrentChatInput();
                    return true;
                case ChatEditKey.Escape:
                    ChatFocused = false;
                    return true;
                case ChatEditKey.Backspace:
                    Chat.Backspace();
                    return true;
                case ChatEditKey.Delete:
                    Chat.Delete();
                    return true;
                case ChatEditKey.Left:
                    Chat.MoveLeft();
                    return true;
                case ChatEditKey.Right:
                    Chat.MoveRight();
                    return true;
                case ChatEditKey.Home:
                    Chat.MoveHome();
                    return true;
                case ChatEditKey.End:
                    Chat.MoveEnd();
                    return true;
                case ChatEditKey.Up:
                    Chat.HistoryUp();
                    return true;
                case ChatEditKey.Down:
                    Chat.HistoryDown();
                    return true;
                default:
                    return false;
            }
        }

        private void SubmitCurrentChatInput()
        {
            var submitted = Chat.Submit();
            ChatFocused = false;
            if (!string.IsNullOrWhiteSpace(submitted))
            {
                if (LocalEchoSubmittedChat)
                    AddChatMessage("> " + submitted, ChatManager.GetChannelColor(ChatMessageType.OutgoingTell), ChatMessageType.OutgoingTell);
                ChatSubmitted?.Invoke(submitted);
            }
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

        public void SetInventoryItems(IEnumerable<HudItemEntry> items)
        {
            inventoryItems.Clear();
            inventoryItems.AddRange(items);
        }

        public void SetEquippedItems(IEnumerable<HudItemEntry> items)
        {
            equippedItems.Clear();
            foreach (var item in items)
                if (item != null && item.EquipSlot != EquipMask.None)
                    equippedItems[item.EquipSlot] = item;
        }

        public void SetSpellbookEntries(IEnumerable<SpellbookEntry> spells)
        {
            spellbookEntries.Clear();
            spellbookEntries.AddRange(spells);
        }

        /// <summary>
        /// Applies a CustomDM GameEvent 0x400 treasure map update when <see cref="ClientFeatureFlags.EnableTreasureMapTab"/> is set.
        /// </summary>
        public bool ApplyTreasureMapEvent(ReadOnlySpan<byte> payload)
        {
            if (!Flags.EnableTreasureMapTab)
                return false;

            TreasureMap = TreasureMapState.ParseGameEventPayload(payload);
            SyncTreasureMapElements();
            return true;
        }

        public void SetLockUi(bool locked)
        {
            RestoreHoverState();
            LockUi = locked;
            if (radarLockBtn != null)
                radarLockBtn.SetState(LockUi ? RadarLockStateLocked : RadarLockStateUnlocked);
            root.ApplyFloatyLockState(LockUi);
            var drag = radarPanel?.FindById(RadarDragId);
            if (drag != null)
                drag.Visible = !LockUi;
            LockUiChanged?.Invoke();
        }

        public void AddScreenNotice(string text, UiColor? color = null, double durationSeconds = 5.0)
        {
            if (string.IsNullOrWhiteSpace(text))
                return;

            var dur = Math.Max(0.5, durationSeconds);
            screenNotices.Add(new HudScreenNotice
            {
                Text = text.Trim(),
                Color = color ?? new UiColor(255, 232, 145, 255),
                RemainingSeconds = dur,
                TotalSeconds = dur
            });
            while (screenNotices.Count > 5)
                screenNotices.RemoveAt(0);
        }

        public void ShowConfirmation(ConfirmationType type, uint contextId, string text) =>
            confirmationQueue.Add(new HudConfirmationRequest(type, contextId, string.IsNullOrWhiteSpace(text) ? "Confirm action?" : text.Trim()));

        public void CancelConfirmation(ConfirmationType type, uint contextId)
        {
            for (var i = confirmationQueue.Count - 1; i >= 0; i--)
                if (confirmationQueue[i].Type == type && (contextId == 0 || confirmationQueue[i].ContextId == contextId))
                    confirmationQueue.RemoveAt(i);
        }

        public void RespondToConfirmation(bool accepted)
        {
            if (confirmationQueue.Count == 0)
                return;

            var req = confirmationQueue[0];
            confirmationQueue.RemoveAt(0);
            ConfirmationResponded?.Invoke(req.Type, req.ContextId, accepted);
        }

        /// <summary>
        /// Advances tooltip hover delay/expiry (delay..delay+10s) and screen-notice fade timers.
        /// </summary>
        public void Update(double dt)
        {
            if (dt <= 0.0)
                return;

            for (var i = screenNotices.Count - 1; i >= 0; i--)
            {
                screenNotices[i].RemainingSeconds -= dt;
                if (screenNotices[i].RemainingSeconds <= 0.0)
                    screenNotices.RemoveAt(i);
            }

            if (draggingElement != null || pressedElement != null || HasActiveConfirmation || !ShowTooltips)
            {
                hoverIdleSeconds = 0.0;
                ActiveTooltipText = null;
                return;
            }

            hoverIdleSeconds += dt;
            var tipElement = FindTooltipElement(hoveredElement);
            var tipText = tipElement != null ? tipElement.TooltipText : hoveredElement == null ? WorldHoverTooltip : null;
            var delay = tipElement != null ? tipElement.TooltipDelay : DefaultTooltipDelay;
            if (!string.IsNullOrEmpty(tipText) && hoverIdleSeconds >= delay && hoverIdleSeconds <= delay + 10.0)
                ActiveTooltipText = tipText;
            else
                ActiveTooltipText = null;
        }

        public void ApplyPreferences(ClientPreferencesStore prefs)
        {
            if (prefs == null)
                return;

            ShowTooltips = prefs.ShowTooltips;
            DefaultTooltipDelay = prefs.TooltipDelay;
            Chat.ShowTimestamps = prefs.ShowChatTimestamps;
            SetLockUi(prefs.LockUi);
            ApplyPanelPos(vitalsPanel, prefs.GetPanelPosition("Vitals"));
            ApplyPanelPos(radarPanel, prefs.GetPanelPosition("Radar"));
            ApplyPanelPos(chatPanel, prefs.GetPanelPosition("Chat"));
        }

        public void SavePreferences(ClientPreferencesStore prefs)
        {
            if (prefs == null)
                return;

            prefs.LockUi = LockUi;
            prefs.ShowTooltips = ShowTooltips;
            prefs.TooltipDelay = DefaultTooltipDelay;
            prefs.ShowChatTimestamps = Chat.ShowTimestamps;
            SavePanelPos(prefs, "Vitals", vitalsPanel);
            SavePanelPos(prefs, "Radar", radarPanel);
            SavePanelPos(prefs, "Chat", chatPanel);
        }

        private void ApplyPanelPos(UiElement panel, (int X, int Y)? pos)
        {
            if (panel == null || pos == null)
                return;

            var maxX = Math.Max(0, viewportWidth - Math.Max(panel.Bounds.Width, panel.AuthoredWidth));
            var maxY = Math.Max(0, viewportHeight - Math.Max(panel.Bounds.Height, panel.AuthoredHeight));
            panel.LeftEdge = 1;
            panel.TopEdge = 1;
            panel.RightEdge = 0;
            panel.BottomEdge = 0;
            panel.AuthoredX = Math.Clamp(pos.Value.X, 0, maxX);
            panel.AuthoredY = Math.Clamp(pos.Value.Y, 0, maxY);
            userMovedPanels.Add(panel);
        }

        private void SavePanelPos(ClientPreferencesStore prefs, string key, UiElement panel)
        {
            if (panel != null && userMovedPanels.Contains(panel) && panel.Bounds.Width > 0)
            {
                var saveY = ReferenceEquals(panel, chatPanel) && chatMaximized ? chatSavedY : panel.Bounds.Y;
                prefs.SetPanelPosition(key, panel.Bounds.X, saveY);
            }
        }

        private static void AssignDefaultTooltip(UiElement parent, uint elementId, string text)
        {
            var el = parent.FindById(elementId);
            if (el != null && string.IsNullOrEmpty(el.TooltipText))
                el.TooltipText = text;
        }

        private static UiElement FindTooltipElement(UiElement start)
        {
            for (var cur = start; cur != null; cur = cur.Parent)
                if (cur.TooltipEnabled && !string.IsNullOrEmpty(cur.TooltipText))
                    return cur;
            return null;
        }

        public bool ContainsPoint(int x, int y)
        {
            if (HasActiveConfirmation)
                return true;

            var hit = root.HitTest(x, y);
            return hit != null && hit != root;
        }

        public bool HandleMouseDown(int x, int y)
        {
            lastMouseX = x;
            lastMouseY = y;
            hoverIdleSeconds = 0.0;
            ActiveTooltipText = null;

            if (HasActiveConfirmation)
            {
                ComputeConfirmationRects(out _, out var yesRect, out var noRect);
                if (yesRect.Contains(x, y))
                    RespondToConfirmation(true);
                else if (noRect.Contains(x, y))
                    RespondToConfirmation(false);
                return true;
            }

            var hit = root.HitTest(x, y);
            if (hit == null || hit == root)
            {
                ChatFocused = false;
                return false;
            }

            if (ReferenceEquals(hit, chatLogEl) || ReferenceEquals(hit, chatPanel))
            {
                foreach (var (tabRect, tabIndex) in visibleChatTabButtons)
                    if (tabRect.Contains(x, y))
                    {
                        Chat.SelectTab(tabIndex);
                        return true;
                    }

                foreach (var (linkRect, tellTarget) in visibleTellLinks)
                    if (linkRect.Contains(x, y))
                    {
                        Chat.BeginTell(tellTarget);
                        ChatFocused = true;
                        return true;
                    }
            }

            if (hit != chatInputBox)
                ChatFocused = false;

            foreach (var (tableOrWaveId, soundType) in hit.GetPressSounds())
                UiSoundTriggered?.Invoke(tableOrWaveId, soundType);

            for (var cur = hit; cur != null; cur = cur.Parent)
                if (cur.Clicked != null)
                {
                    if (cur.HasPressedState)
                    {
                        RestoreHoverState();
                        pressedElement = cur;
                        pressedSavedState = cur.StateId;
                        var pressedState = cur.StateId >= UiElement.StateSelected && cur.StateId <= UiElement.StateSelectedPressed
                            ? UiElement.StateSelectedPressed
                            : UiElement.StatePressed;
                        if (cur.HasState(pressedState))
                            cur.SetState(pressedState);
                    }
                    else
                        cur.Clicked(cur);
                    break;
                }

            if (!LockUi && pressedElement == null)
                for (var cur = hit; cur != null; cur = cur.Parent)
                    if (cur.Draggable)
                    {
                        draggingElement = cur;
                        draggedThisGesture = false;
                        dragOffsetX = x - cur.Bounds.X;
                        dragOffsetY = y - cur.Bounds.Y;
                        break;
                    }
            return true;
        }

        public void HandleMouseUp()
        {
            var finishedDrag = draggingElement != null && draggedThisGesture;
            draggingElement = null;
            draggedThisGesture = false;
            if (finishedDrag)
                LayoutChanged?.Invoke();

            if (pressedElement == null)
                return;

            var target = pressedElement;
            var savedState = pressedSavedState;
            pressedElement = null;
            if (target.HasState(savedState))
                target.SetState(savedState);
            if (target.Visible && target.Enabled && target.Bounds.Contains(lastMouseX, lastMouseY))
                target.Clicked?.Invoke(target);
        }

        public void HandleMouseMove(int x, int y)
        {
            if (Math.Abs(x - lastMouseX) >= 2 || Math.Abs(y - lastMouseY) >= 2)
            {
                hoverIdleSeconds = 0.0;
                ActiveTooltipText = null;
            }
            lastMouseX = x;
            lastMouseY = y;

            if (draggingElement != null)
            {
                var targetX = x - dragOffsetX;
                var targetY = y - dragOffsetY;
                if (ShiftHeld)
                {
                    targetX = (int)Math.Round(targetX / 10.0) * 10;
                    targetY = (int)Math.Round(targetY / 10.0) * 10;
                }

                var maxX = Math.Max(0, viewportWidth - draggingElement.Bounds.Width);
                var maxY = Math.Max(0, viewportHeight - draggingElement.Bounds.Height);
                targetX = Math.Clamp(targetX, 0, maxX);
                targetY = Math.Clamp(targetY, 0, maxY);

                draggingElement.LeftEdge = 1;
                draggingElement.RightEdge = 0;
                draggingElement.TopEdge = 1;
                draggingElement.BottomEdge = 0;
                draggingElement.AuthoredX = targetX;
                draggingElement.AuthoredY = targetY;
                userMovedPanels.Add(draggingElement);
                draggedThisGesture = true;
                Layout(viewportWidth, viewportHeight);
                return;
            }

            if (pressedElement != null)
            {
                var inside = pressedElement.Bounds.Contains(x, y);
                var isSelected = pressedSavedState >= UiElement.StateSelected && pressedSavedState <= UiElement.StateSelectedPressed;
                var targetState = inside
                    ? (isSelected ? UiElement.StateSelectedPressed : UiElement.StatePressed)
                    : (isSelected ? UiElement.StateSelectedHover : UiElement.StateHover);
                if (pressedElement.HasState(targetState))
                    pressedElement.SetState(targetState);
                else if (!inside && pressedElement.HasState(pressedSavedState))
                    pressedElement.SetState(pressedSavedState);
                return;
            }

            if (HasActiveConfirmation)
                return;

            var hit = root.HitTest(x, y);
            if (hit == root)
                hit = null;
            var hoverTarget = FindHoverTarget(hit);
            if (!ReferenceEquals(hoverTarget, hoveredElement))
            {
                RestoreHoverState();
                hoveredElement = hoverTarget;
                hoverIdleSeconds = 0.0;
                ActiveTooltipText = null;
                if (hoveredElement != null)
                {
                    var hoverState = hoveredElement.StateId >= UiElement.StateSelected && hoveredElement.StateId <= UiElement.StateSelectedPressed
                        ? UiElement.StateSelectedHover
                        : UiElement.StateHover;
                    if (hoveredElement.HasState(hoverState))
                    {
                        hoveredSavedState = hoveredElement.StateId;
                        hoveredElement.SetState(hoverState);
                    }
                    else
                        hoveredSavedState = 0;
                }
            }
        }

        private static UiElement FindHoverTarget(UiElement leaf)
        {
            for (var cur = leaf; cur != null; cur = cur.Parent)
                if (cur.HasState(UiElement.StateHover) || cur.HasState(UiElement.StateSelectedHover) || cur.Clicked != null)
                    return cur;
            return leaf;
        }

        private void RestoreHoverState()
        {
            if (hoveredElement != null && hoveredSavedState != 0 && hoveredElement.HasState(hoveredSavedState))
                hoveredElement.SetState(hoveredSavedState);
            hoveredElement = null;
            hoveredSavedState = 0;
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
            if (HasActiveConfirmation)
            {
                if (c == '\r' || c == '\n')
                    RespondToConfirmation(true);
                else if (c == '\x1B')
                    RespondToConfirmation(false);
                return true;
            }

            if (!ChatFocused)
                return false;

            if (c == '\r' || c == '\n')
                return HandleChatKey(ChatEditKey.Enter);
            if (c == '\b')
                return HandleChatKey(ChatEditKey.Backspace);
            if (c == '\x1B')
                return HandleChatKey(ChatEditKey.Escape);

            if (!char.IsControl(c))
                Chat.InsertChar(c);
            return true;
        }

        public void Layout(int width, int height)
        {
            viewportWidth = Math.Max(1, width);
            viewportHeight = Math.Max(1, height);
            root.Layout(new UiRect(0, 0, viewportWidth, viewportHeight), 800, 600);
        }

        public void BuildDrawList(
            UiDrawList list,
            Func<uint, (int Width, int Height)> getTextureSize,
            Func<uint, UiFont> fontResolver = null,
            Func<ItemIconSpec, uint> iconResolver = null)
        {
            list.Clear();
            visibleTellLinks.Clear();
            visibleChatTabButtons.Clear();
            currentIconResolver = iconResolver;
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
            var fullClip = new UiRect(0, 0, viewportWidth, viewportHeight);
            UI.TargetIndicator.Emit(list, TargetIndicator, viewportWidth, viewportHeight);
            root.EmitDraws(list, getTextureSize, ResolveFont, fullClip);

            var overlayFont = ResolveFont(DefaultFontId);
            DrawScreenNotices(list, overlayFont, fullClip);
            if (HasActiveConfirmation)
                DrawConfirmationModal(list, overlayFont, fullClip);
            else if (!string.IsNullOrEmpty(ActiveTooltipText))
                DrawTooltip(list, overlayFont, fullClip);
        }

        private void DrawScreenNotices(UiDrawList list, UiFont font, UiRect fullClip)
        {
            if (screenNotices.Count == 0 || font == null)
                return;

            var y = 74;
            for (var i = 0; i < screenNotices.Count; i++)
            {
                var n = screenNotices[i];
                var alpha = n.RemainingSeconds < 1.0 ? (float)Math.Clamp(n.RemainingSeconds, 0.0, 1.0) : 1f;
                var (measuredW, measuredH) = font.Measure(n.Text, Math.Max(120, viewportWidth - 60), oneLine: true);
                var textW = Math.Min(viewportWidth - 40, Math.Max(120, measuredW + 20));
                var x = (viewportWidth - textW) / 2;
                var rect = new UiRect(x, y, textW, Math.Max(font.LineHeight, measuredH) + 8);
                list.AddSolid(rect, new UiColor(12, 14, 20, (byte)(185 * alpha)), fullClip);
                font.EmitText(list, n.Text, rect.X + 8, rect.Y + 4, rect.Width - 16, n.Color.WithAlpha(alpha), UiColor.Black.WithAlpha(alpha), rect, horizontalJustification: 1, oneLine: true);
                y += rect.Height + 4;
            }
        }

        private void DrawTooltip(UiDrawList list, UiFont font, UiRect fullClip)
        {
            if (font == null || string.IsNullOrEmpty(ActiveTooltipText))
                return;

            const int Pad = 6;
            const int MaxWrapWidth = 256;
            var (measuredW, measuredH) = font.Measure(ActiveTooltipText, MaxWrapWidth, oneLine: false);
            var tipW = Math.Min(MaxWrapWidth + Pad * 2, Math.Max(60, measuredW + Pad * 2));
            var tipH = Math.Max(font.LineHeight, measuredH) + Pad * 2;
            var tx = Math.Clamp(lastMouseX + 14, 4, Math.Max(4, viewportWidth - tipW - 4));
            var ty = Math.Clamp(lastMouseY + 18, 4, Math.Max(4, viewportHeight - tipH - 4));
            var box = new UiRect(tx, ty, tipW, tipH);

            list.AddSolid(box, new UiColor(18, 18, 26, 238), fullClip);
            list.AddSolid(new UiRect(box.X, box.Y, box.Width, 1), new UiColor(175, 152, 96, 255), fullClip);
            list.AddSolid(new UiRect(box.X, box.Bottom - 1, box.Width, 1), new UiColor(175, 152, 96, 255), fullClip);
            list.AddSolid(new UiRect(box.X, box.Y, 1, box.Height), new UiColor(175, 152, 96, 255), fullClip);
            list.AddSolid(new UiRect(box.Right - 1, box.Y, 1, box.Height), new UiColor(175, 152, 96, 255), fullClip);
            font.EmitText(list, ActiveTooltipText, box.X + Pad, box.Y + Pad, box.Width - Pad * 2, new UiColor(248, 236, 192, 255), null, box, oneLine: false);
        }

        private void ComputeConfirmationRects(out UiRect box, out UiRect yesRect, out UiRect noRect)
        {
            var boxW = Math.Min(420, Math.Max(260, viewportWidth - 40));
            var boxH = 148;
            var bx = (viewportWidth - boxW) / 2;
            var by = (viewportHeight - boxH) / 2;
            box = new UiRect(bx, by, boxW, boxH);
            yesRect = new UiRect(bx + boxW - 186, by + boxH - 38, 80, 26);
            noRect = new UiRect(bx + boxW - 96, by + boxH - 38, 80, 26);
        }

        private void DrawConfirmationModal(UiDrawList list, UiFont font, UiRect fullClip)
        {
            if (confirmationQueue.Count == 0)
                return;

            var req = confirmationQueue[0];
            list.AddSolid(fullClip, new UiColor(0, 0, 0, 145), fullClip);
            ComputeConfirmationRects(out var box, out var yesRect, out var noRect);

            list.AddSolid(box, new UiColor(24, 22, 30, 248), fullClip);
            list.AddSolid(new UiRect(box.X, box.Y, box.Width, 2), new UiColor(168, 145, 92, 255), fullClip);
            list.AddSolid(new UiRect(box.X, box.Bottom - 2, box.Width, 2), new UiColor(168, 145, 92, 255), fullClip);
            list.AddSolid(new UiRect(box.X, box.Y, 2, box.Height), new UiColor(168, 145, 92, 255), fullClip);
            list.AddSolid(new UiRect(box.Right - 2, box.Y, 2, box.Height), new UiColor(168, 145, 92, 255), fullClip);

            font?.EmitText(list, "Confirmation", box.X + 14, box.Y + 12, box.Width - 28, new UiColor(245, 220, 150, 255), null, box, oneLine: true);
            font?.EmitText(list, req.Text, box.X + 14, box.Y + 40, box.Width - 28, UiColor.White, null, new UiRect(box.X + 14, box.Y + 40, box.Width - 28, box.Height - 86), oneLine: false);

            list.AddSolid(yesRect, new UiColor(52, 98, 62, 255), box);
            list.AddSolid(noRect, new UiColor(92, 48, 52, 255), box);
            font?.EmitText(list, "Yes", yesRect.X + 26, yesRect.Y + 6, yesRect.Width - 8, UiColor.White, null, yesRect, oneLine: true);
            font?.EmitText(list, "No", noRect.X + 30, noRect.Y + 6, noRect.Width - 8, UiColor.White, null, noRect, oneLine: true);
        }

        public UiElement FindElement(uint elementId) => root.FindById(elementId);

        private void SyncLiveElements()
        {
            if (hpFill != null)
                hpFill.FillFraction = Vitals.MaxHealth > 0 ? Math.Clamp(Vitals.Health / (float)Vitals.MaxHealth, 0f, 1f) : 0f;
            if (stamFill != null)
                stamFill.FillFraction = Vitals.MaxStamina > 0 ? Math.Clamp(Vitals.Stamina / (float)Vitals.MaxStamina, 0f, 1f) : 0f;
            if (manaFill != null)
                manaFill.FillFraction = Vitals.MaxMana > 0 ? Math.Clamp(Vitals.Mana / (float)Vitals.MaxMana, 0f, 1f) : 0f;

            SyncHungerTickElement(hpMeter, Vitals.HealthFoodPool);
            SyncHungerTickElement(stamMeter, Vitals.StaminaFoodPool);
            SyncHungerTickElement(manaMeter, Vitals.ManaFoodPool);

            if (hpText != null)
                hpText.Text = $"{Vitals.Health}/{Vitals.MaxHealth}";
            if (stamText != null)
                stamText.Text = $"{Vitals.Stamina}/{Vitals.MaxStamina}";
            if (manaText != null)
                manaText.Text = $"{Vitals.Mana}/{Vitals.MaxMana}";

            if (radarCoords != null)
                radarCoords.Text = CoordinatesText;

            if (chatInputBox != null)
                chatInputBox.Text = Chat.FormatInputWithCaret(ChatFocused);
            if (chatUnreadArrow != null)
                chatUnreadArrow.Visible = Chat.ActiveTab.ScrollOffset > 0 && Chat.ActiveTab.HasUnread;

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
            {
                dockPanel.Visible = ShowPanelsDock;
                SyncInventoryElements();
            }
            if (mapPanel != null)
            {
                if (panelsBody == null)
                    mapPanel.Visible = ShowPanelsDock && ActiveTab == HudPanelTab.Map;
                SyncTreasureMapElements();
            }

            if (examinePanel != null)
            {
                examinePanel.Visible = ShowExaminePanel && CurrentExamine != null;
                if (CurrentExamine != null)
                {
                    if (examineTitleEl != null)
                        examineTitleEl.Text = CurrentExamine.Name ?? string.Empty;
                    if (examineIconEl != null)
                        examineIconEl.ImageTextureId = ResolveIcon(CurrentExamineIcon);
                }
            }

            if (tradePanel != null)
            {
                tradePanel.Visible = Trade.Visible;
                var partnerName = tradePanel.FindById(TradePartnerNameId);
                if (partnerName != null)
                    partnerName.Text = Trade.PartnerName;
                var partnerTotal = tradePanel.FindById(TradePartnerTotalId);
                if (partnerTotal != null)
                    partnerTotal.Text = $"Total Items: {Trade.PartnerItems.Count}";
                var selfName = tradePanel.FindById(TradeSelfNameId);
                if (selfName != null)
                    selfName.Text = "You";
                var selfTotal = tradePanel.FindById(TradeSelfTotalId);
                if (selfTotal != null)
                    selfTotal.Text = $"Total Items: {Trade.SelfItems.Count}";
                tradePanel.FindById(TradeAcceptButtonId)?.SetState(Trade.TradeButtonState);
                tradePanel.FindById(TradePartnerIndicatorId)?.SetState(Trade.PartnerIndicatorState);
            }
        }

        // CustomDM hunger-ticks patch (0x80AC80): moves element 0x10000700 along each vital meter to clamp(pool/1000) * (meterW - tickW).
        private void SyncHungerTickElement(UiElement meter, float foodPool)
        {
            if (meter == null)
                return;

            var tick = meter.FindById(HungerTickElementId);
            if (tick == null)
                return;

            if (!Flags.ShowHungerTicks || foodPool <= 0f)
            {
                tick.Visible = false;
                return;
            }

            var frac = Math.Clamp(foodPool / 1000f, 0f, 1f);
            var span = Math.Max(0, meter.AuthoredWidth - tick.AuthoredWidth);
            tick.AuthoredX = (int)MathF.Floor(span * frac);
            tick.AuthoredY = 0;
            tick.Visible = true;
        }

        private void DrawFallbackHungerTick(UiElement meter, float foodPool, UiDrawList list, UiRect clip)
        {
            if (!Flags.ShowHungerTicks || foodPool <= 0f || meter.FindById(HungerTickElementId) != null)
                return;

            var frac = Math.Clamp(foodPool / 1000f, 0f, 1f);
            var x = meter.Bounds.X + (int)MathF.Floor(Math.Max(0, meter.Bounds.Width - 2) * frac);
            list.AddSolid(new UiRect(x, meter.Bounds.Y, 2, meter.Bounds.Height), new UiColor(255, 225, 110, 235), clip);
        }

        // CustomDM treasure-map-tab patch (0x80AD80): populates parchment, 4 map tiles, X mark, and caption from GameEvent 0x400.
        private void SyncTreasureMapElements()
        {
            if (mapPanel == null)
                return;

            var page = mapPanel.FindById(TreasureTabPageId) ?? mapPanel;
            var parchment = page.FindById(TreasureParchmentId);
            var emptyText = page.FindById(TreasureEmptyTextId);
            if (!Flags.EnableTreasureMapTab || !TreasureMap.HasMap)
            {
                if (parchment != null)
                    parchment.Visible = false;
                if (emptyText != null)
                    emptyText.Visible = true;
                return;
            }

            if (parchment != null)
                parchment.Visible = true;
            if (emptyText != null)
                emptyText.Visible = false;

            for (var i = 0; i < 4; i++)
            {
                var tileEl = page.FindById(TreasureFirstTileId + (uint)i);
                if (tileEl == null || i >= TreasureMap.TileTextureIds.Length)
                    continue;

                tileEl.ImageTextureId = TreasureMap.TileTextureIds[i];
                tileEl.AuthoredX = (i & 1) * TreasureMapState.TileSize + TreasureMap.TilesX;
                tileEl.AuthoredY = (i >> 1) * TreasureMapState.TileSize + TreasureMap.TilesY;
            }

            var mark = page.FindById(TreasureMarkId);
            if (mark != null)
            {
                mark.AuthoredX = TreasureMap.MarkX;
                mark.AuthoredY = TreasureMap.MarkY;
            }

            var caption = page.FindById(TreasureCaptionId);
            if (caption != null)
                caption.Text = TreasureMap.Name;
        }

        private uint ResolveIcon(ItemIconSpec spec) =>
            currentIconResolver != null ? currentIconResolver(spec) : spec.IconId;

        private void SyncInventoryElements()
        {
            if (invTitleEl != null)
                invTitleEl.Text = $"Inventory of {CharacterName}";
            if (invContentsEl != null)
                invContentsEl.Text = "Contents of Back-pack";
            if (invBurdenTextEl != null)
                invBurdenTextEl.Text = $"{Math.Clamp(BurdenPercent, 0, 300)}%";
            if (invBurdenMeterEl != null)
                invBurdenMeterEl.FillFraction = Math.Clamp(BurdenPercent / 300f, 0f, 1f);

            if (invTopContainerEl != null && invTopContainerEl.Children.Count > 0)
            {
                var mainPackIcon = ResolveIcon(new ItemIconSpec(0, IsPlayer: true));
                UiElement.SetItemSlotContent(invTopContainerEl.Children[0], mainPackIcon, selected: true, openContainer: true);
            }

            if (invItemGridEl != null && invItemGridEl.Children.Count > 0)
            {
                for (var i = 0; i < invItemGridEl.Children.Count; i++)
                {
                    var slot = invItemGridEl.Children[i];
                    if (i < inventoryItems.Count)
                    {
                        var item = inventoryItems[i];
                        UiElement.SetItemSlotContent(slot, ResolveIcon(item.Icon), item.Selected);
                    }
                    else
                        UiElement.ResetItemSlotEmpty(slot);
                }
            }
        }

        private void DrawActiveDockPanel(UiElement el, UiDrawList list, UiRect clip)
        {
            switch (ActiveTab)
            {
                case HudPanelTab.Inventory:
                case HudPanelTab.Paperdoll:
                    if (invItemGridEl == null || invItemGridEl.Children.Count == 0)
                        DrawItemGrid(ActiveTab == HudPanelTab.Paperdoll ? equippedItems.Values : inventoryItems, el, list, clip);
                    break;
                case HudPanelTab.Spellbook:
                    DrawSpellbookList(el, list, clip);
                    break;
                case HudPanelTab.Vendor:
                    DrawItemGrid(Vendor.BuyItems, el, list, clip);
                    break;
                case HudPanelTab.Trade:
                    DrawItemStrip(Trade.SelfItems, el, list, clip);
                    break;
            }
        }

        private void DrawItemGrid(IEnumerable<HudItemEntry> items, UiElement el, UiDrawList list, UiRect clip)
        {
            const int cell = 36;
            var cols = Math.Max(1, (el.Bounds.Width - 8) / cell);
            var font = currentFontResolver?.Invoke(DefaultFontId);
            var idx = 0;
            foreach (var item in items)
            {
                var col = idx % cols;
                var row = idx / cols;
                var x = el.Bounds.X + 4 + col * cell;
                var y = el.Bounds.Y + 4 + row * cell;
                if (y >= el.Bounds.Bottom)
                    break;

                DrawItemCell(item, x, y, font, list, clip);
                idx++;
            }
        }

        private void DrawItemStrip(IEnumerable<HudItemEntry> items, UiElement el, UiDrawList list, UiRect clip)
        {
            const int cell = 34;
            var font = currentFontResolver?.Invoke(DefaultFontId);
            var x = el.Bounds.X + 2;
            var y = el.Bounds.Y + 2;
            foreach (var item in items)
            {
                if (x + 32 > el.Bounds.Right)
                    break;

                DrawItemCell(item, x, y, font, list, clip);
                x += cell;
            }
        }

        private void DrawItemCell(HudItemEntry item, int x, int y, UiFont font, UiDrawList list, UiRect clip)
        {
            var dest = new UiRect(x, y, ItemIconComposite.IconSize, ItemIconComposite.IconSize);
            var texId = ResolveIcon(item.Icon);
            if (texId != 0)
                list.AddImage(texId, dest, new System.Numerics.Vector4(0f, 0f, 1f, 1f), UiColor.White, clip);
            else
                list.AddSolid(dest, new UiColor(42, 46, 56, 220), clip);

            if (item.Selected)
                list.AddImage(SelectionBorderTextureId, dest, new System.Numerics.Vector4(0f, 0f, 1f, 1f), UiColor.White, clip);
        }

        private void DrawSpellbookList(UiElement el, UiDrawList list, UiRect clip)
        {
            var font = currentFontResolver?.Invoke(DefaultFontId);
            if (font == null)
                return;

            var y = el.Bounds.Y + 4;
            foreach (var spell in spellbookEntries)
            {
                if (SpellbookFilter != MagicSchool.None && spell.School != SpellbookFilter)
                    continue;
                if (y + 24 > el.Bounds.Bottom)
                    break;

                if (spell.IconId != 0)
                    list.AddImage(spell.IconId, new UiRect(el.Bounds.X + 4, y, 20, 20), new System.Numerics.Vector4(0f, 0f, 1f, 1f), UiColor.White, clip);
                font.EmitText(list, spell.Name, el.Bounds.X + 28, y + 3, Math.Max(0, el.Bounds.Width - 34), UiColor.White, UiColor.Black, clip);
                y += 24;
            }
        }

        private void DrawExamineBody(UiElement el, UiDrawList list, UiRect clip)
        {
            if (CurrentExamine == null)
                return;

            var font = currentFontResolver?.Invoke(el.FontId != 0 ? el.FontId : DefaultFontId);
            if (font == null)
                return;

            var lineH = Math.Max(12, font.LineHeight);
            var y = el.Bounds.Y + 4;
            var maxW = Math.Max(0, el.Bounds.Width - 8);
            if (examineTitleEl == null && !string.IsNullOrEmpty(CurrentExamine.Name))
            {
                font.EmitText(list, CurrentExamine.Name, el.Bounds.X + 4, y, maxW, new UiColor(245, 225, 130, 255), null, clip);
                y += Math.Max(lineH, font.Measure(CurrentExamine.Name, maxW).Height) + 2;
            }

            foreach (var line in ItemAppraisalFormatter.Format(CurrentExamine, Flags))
            {
                if (y >= el.Bounds.Bottom)
                    break;

                font.EmitText(list, line.Text, el.Bounds.X + 4, y, maxW, ItemAppraisalFormatter.ToneColor(line.Tone), null, clip);
                y += Math.Max(lineH, font.Measure(line.Text, maxW).Height);
            }
        }

        private void DrawRadarBlips(UiElement el, UiDrawList list, UiRect clip)
        {
            var cx = el.Bounds.X + el.Bounds.Width / 2;
            var cy = el.Bounds.Y + el.Bounds.Height / 2;
            var radius = Math.Min(el.Bounds.Width, el.Bounds.Height) / 2 - 12;

            // Retail radar center dot (1x1 white) + crisp 3x3 cross blips drawn after dial children.
            list.AddSolid(new UiRect(cx, cy, 1, 1), UiColor.White, clip);

            foreach (var blip in radarBlips)
            {
                var bx = (int)MathF.Truncate(blip.DeltaX / 100f * radius);
                var by = (int)MathF.Truncate(-blip.DeltaY / 100f * radius);
                if (bx * bx + by * by > radius * radius)
                    continue;
                list.AddSolid(new UiRect(cx + bx - 1, cy + by, 3, 1), blip.Color, clip);
                list.AddSolid(new UiRect(cx + bx, cy + by - 1, 1, 3), blip.Color, clip);
            }
        }

        private void DrawChatLog(UiElement el, UiDrawList list, UiRect clip)
        {
            visibleTellLinks.Clear();
            visibleChatTabButtons.Clear();

            var font = currentFontResolver?.Invoke(el.FontId != 0 ? el.FontId : DefaultFontId);
            if (font == null)
                return;

            // Compact tab strip along the top edge of the chat log for direct switching & unread indicators.
            const int TabStripH = 16;
            var tx = el.Bounds.X + 2;
            for (var t = 0; t < Chat.Tabs.Count; t++)
            {
                var tab = Chat.Tabs[t];
                var label = t == 0 ? "Main" : $"{t}:{tab.Name}";
                var pillW = Math.Max(34, font.Measure(label, 120, oneLine: true).Width + 8);
                if (tx + pillW > el.Bounds.Right - 2)
                    break;

                var pillRect = new UiRect(tx, el.Bounds.Y + 1, pillW, TabStripH - 2);
                var active = t == Chat.ActiveTabIndex;
                var bg = active
                    ? new UiColor(84, 68, 38, 220)
                    : tab.HasUnread ? new UiColor(58, 72, 42, 215) : new UiColor(22, 24, 32, 185);
                var fg = active
                    ? new UiColor(255, 238, 175, 255)
                    : tab.HasUnread ? new UiColor(175, 255, 160, 255) : new UiColor(185, 185, 185, 225);
                list.AddSolid(pillRect, bg, clip);
                font.EmitText(list, label, pillRect.X + 4, pillRect.Y + 1, pillRect.Width - 6, fg, null, pillRect, oneLine: true);
                var clippedPill = pillRect.Intersect(clip);
                if (!clippedPill.IsEmpty)
                    visibleChatTabButtons.Add((clippedPill, t));
                tx += pillW + 3;
            }

            var activeTab = Chat.ActiveTab;
            if (activeTab.Lines.Count == 0)
                return;

            var logTop = el.Bounds.Y + TabStripH + 2;
            var lineH = Math.Max(12, font.LineHeight);
            var maxW = Math.Max(0, el.Bounds.Width - 8);
            var availableH = Math.Max(0, el.Bounds.Bottom - logTop - 2);
            var end = Math.Max(0, activeTab.Lines.Count - activeTab.ScrollOffset);

            // Walk backward from the bottom-most visible message so wrapped multi-line messages never overlap or push off-screen.
            var visible = new List<(ChatEntry Entry, int Height)>();
            var usedH = 0;
            for (var i = end - 1; i >= 0; i--)
            {
                var entry = activeTab.Lines[i];
                var h = Math.Max(lineH, font.Measure(entry.Text, maxW).Height);
                if (visible.Count > 0 && usedH + h > availableH)
                    break;
                visible.Add((entry, h));
                usedH += h;
            }

            var y = logTop;
            var logClip = clip.Intersect(new UiRect(el.Bounds.X, logTop, el.Bounds.Width, Math.Max(0, el.Bounds.Bottom - logTop)));
            for (var i = visible.Count - 1; i >= 0; i--)
            {
                var (entry, h) = visible[i];
                font.EmitText(list, entry.Text, el.Bounds.X + 4, y, maxW, entry.Color, null, logClip);
                if (!string.IsNullOrEmpty(entry.TellTarget))
                {
                    var clippedLink = new UiRect(el.Bounds.X + 4, y, maxW, h).Intersect(logClip);
                    if (!clippedLink.IsEmpty)
                        visibleTellLinks.Add((clippedLink, entry.TellTarget));
                }
                y += h;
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
