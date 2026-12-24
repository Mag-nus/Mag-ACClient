using System;
using System.Collections.Generic;

namespace Mag_ACClient.UI
{
    public sealed partial class HudController
    {
        // Retail Book panel (<PANS> -> 0x10000182).
        private const uint PanelsBookSlotId = 0x10000182u;

        private const uint PanelsMiniGameSlotId = 0x10000188u;

        // Retail Ground Container (<ENVP> 0x100005FD -> ExternalContainerPanel 0x1000005D), Salvage (0x1000005E), Slumlord (0x10000060).
        private const uint EnvPanelRootId = 0x100005FDu;

        private const uint EnvPanelBaseRootId = 0x100005FCu;

        private const uint PanelsRootId = 0x100005FEu;
        private const uint PanelsBodyId = 0x10000180u;
        private const uint PanelsInventorySlotId = 0x1000018Bu;
        private const uint PanelsMapSlotId = 0x1000018Cu;
        private const uint PanelsOptionsSlotId = 0x1000018Du;

        private const uint PanelsJournalSlotId = 0x10000559u;
        private const uint PanelsSocialSlotId = 0x1000018Fu;

        private const uint PanelsMagicSlotId = 0x10000190u;

        private readonly List<string> panelRows = new List<string>();

        private UiElement envPanel;

        private bool tradeHostedInEnvPanel;

        private UiElement dockPanel;
        private UiElement panelsBody;
        private UiElement dockContent;
        private readonly Dictionary<HudPanelTab, UiElement> panelPages = new Dictionary<HudPanelTab, UiElement>();

        private UiElement[] fallbackTabs;

        public HudPanelTab ActiveTab { get; private set; } = HudPanelTab.Inventory;
        public bool ShowPanelsDock { get; set; }

        private HudPanelTab? previouslyShownPanelTab;
        private int lastActiveEnvPanel;

        private readonly Dictionary<uint, Action<uint>> panelSubTabSelectors = new Dictionary<uint, Action<uint>>();
        private readonly Dictionary<uint, uint> activeSubPageByPanel = new Dictionary<uint, uint>();

        public void TogglePanelSubPage(HudPanelTab tab, uint subPageId)
        {
            var slotId = tab switch
            {
                HudPanelTab.Paperdoll => PanelsCharSlotId,
                HudPanelTab.Social => PanelsSocialSlotId,
                HudPanelTab.Spellbook => PanelsMagicSlotId,
                HudPanelTab.Options => PanelsOptionsSlotId,
                HudPanelTab.Journal => PanelsJournalSlotId,
                HudPanelTab.Map => PanelsMapSlotId,
                _ => 0u
            };
            if (ShowPanelsDock && ActiveTab == tab && (slotId == 0 || (activeSubPageByPanel.TryGetValue(slotId, out var cur) && cur == subPageId)))
            {
                ShowPanelsDock = false;
                return;
            }
            SelectTab(tab);
            ShowPanelsDock = true;
            if (slotId != 0 && panelSubTabSelectors.TryGetValue(slotId, out var selector))
                selector(subPageId);
        }

        public void ToggleDockTab(HudPanelTab tab)
        {
            if (ShowPanelsDock && ActiveTab == tab)
                ShowPanelsDock = false;
            else
            {
                SelectTab(tab);
                ShowPanelsDock = true;
            }
        }

        /// <summary>Opens or closes what a key bound to an interface action stands for. False for any other action.</summary>
        public bool HandlePanelKey(string actionKey)
        {
            switch (actionKey)
            {
                case "ToggleInventory": ToggleDockTab(HudPanelTab.Inventory); break;
                case "ToggleCharacter": ToggleDockTab(HudPanelTab.Paperdoll); break;
                case "ToggleAttributes": TogglePanelSubPage(HudPanelTab.Paperdoll, CharAttrPageId); break;
                case "ToggleSkills": TogglePanelSubPage(HudPanelTab.Paperdoll, CharSkillPageId); break;
                case "ToggleTitles": TogglePanelSubPage(HudPanelTab.Paperdoll, CharTitlePageId); break;
                case "ToggleSpellManagement": ToggleDockTab(HudPanelTab.Spellbook); break;
                case "ToggleSpellbook": TogglePanelSubPage(HudPanelTab.Spellbook, SpellbookPageContentId); break;
                case "ToggleComponents": TogglePanelSubPage(HudPanelTab.Spellbook, SpellComponentsPageId); break;
                case "ToggleWorld": ToggleDockTab(HudPanelTab.Map); break;
                case "ToggleMap": TogglePanelSubPage(HudPanelTab.Map, MapPageId); break;
                case "ToggleHouse": TogglePanelSubPage(HudPanelTab.Map, HousePageId); break;
                case "ToggleQuest": ToggleDockTab(HudPanelTab.Journal); break;
                case "ToggleContracts": TogglePanelSubPage(HudPanelTab.Journal, QuestContractsPageId); break;
                case "ToggleJournalPage": TogglePanelSubPage(HudPanelTab.Journal, QuestJournalPageId); break;
                case "ToggleJournalPageList": TogglePanelSubPage(HudPanelTab.Journal, QuestPageListPageId); break;
                case "ToggleSocial": ToggleDockTab(HudPanelTab.Social); break;
                case "ToggleAllegiance": TogglePanelSubPage(HudPanelTab.Social, SocialAllegiancePageId); break;
                case "ToggleFellowship": TogglePanelSubPage(HudPanelTab.Social, SocialFellowshipPageId); break;
                case "ToggleFriends": TogglePanelSubPage(HudPanelTab.Social, SocialFriendsPageId); break;
                case "ToggleOptions": ToggleDockTab(HudPanelTab.Options); break;
                case "ToggleGameplayOptions": TogglePanelSubPage(HudPanelTab.Options, OptionsGameplayPageId); break;
                case "ToggleCharacterOptions": TogglePanelSubPage(HudPanelTab.Options, OptionsCharPageId); break;
                case "ToggleConfigOptions": TogglePanelSubPage(HudPanelTab.Options, OptionsConfigPageId); break;
                case "ToggleCharacterInfo": ToggleDockTab(HudPanelTab.CharacterInfo); break;
                case "TogglePositiveMagic": ToggleDockTab(HudPanelTab.Buffs); break;
                case "ToggleNegativeMagic": ToggleDockTab(HudPanelTab.Debuffs); break;
                case "ToggleVitae": ToggleDockTab(HudPanelTab.Vitae); break;
                case "ToggleLinkStatus": ToggleDockTab(HudPanelTab.LinkStatus); break;
                case "ToggleKeyboard": SetKeyboardModalOpen(true); break;
                case "OpenHelp": ShowHelp(); break;
                case "ToggleUrgentAssistance": ShowUrgentAssistance(); break;
                case "ToggleAbuse": ShowAbuseReport(); break;
                default: return false;
            }
            return true;
        }

        private static bool IsTransientDockTab(HudPanelTab tab) =>
            tab is HudPanelTab.Book or HudPanelTab.Vitae or HudPanelTab.Buffs or HudPanelTab.Debuffs or HudPanelTab.CharacterInfo or HudPanelTab.MiniGame or HudPanelTab.LinkStatus;

        public void CloseDockOrRestorePrevious()
        {
            if (ActiveTab == HudPanelTab.Book)
                CloseBook();

            if (IsTransientDockTab(ActiveTab) && previouslyShownPanelTab is HudPanelTab prev && prev != ActiveTab)
            {
                previouslyShownPanelTab = null;
                SelectTab(prev);
                ShowPanelsDock = true;
                return;
            }

            previouslyShownPanelTab = null;
            ShowPanelsDock = false;
        }

        public void SelectTab(HudPanelTab tab)
        {
            if (ActiveTab == HudPanelTab.Book && tab != HudPanelTab.Book)
                CloseBook();

            // retail: gmPanelUI::RecvNotice_SetPanelVisibility remembers the showing panel only when a transient one replaces a non-transient one.
            // So a caller opens the dock after this, not before.
            if (tab != ActiveTab)
                previouslyShownPanelTab = ShowPanelsDock && IsTransientDockTab(tab) && !IsTransientDockTab(ActiveTab) ? ActiveTab : null;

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
                    child.Clicked = _ => CloseDockOrRestorePrevious();

            // Retail tabbed pages (type 0x8) declare explicit tab->page pairs in property 46 (UIElement_Panel).
            if (page.Type != 0x8u)
                return;

            var pairs = new List<(UiElement Tab, UiElement Page, bool DefaultOpen)>();
            if (page.PanelTabPairs != null && page.PanelTabPairs.Count > 0)
                foreach (var (tabId, pageId, defaultOpen) in page.PanelTabPairs)
                {
                    var tabEl = page.FindById(tabId);
                    var pageEl = page.FindById(pageId);
                    if (tabEl != null && pageEl != null)
                        pairs.Add((tabEl, pageEl, defaultOpen));
                }

            if (pairs.Count == 0)
            {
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
                var fallbackCount = Math.Min(tabButtons.Count, subPages.Count);
                for (var i = 0; i < fallbackCount; i++)
                    pairs.Add((tabButtons[i], subPages[i], i == 0));
            }

            if (pairs.Count == 0)
                return;

            void ShowSubTab(int activeIdx)
            {
                for (var i = 0; i < pairs.Count; i++)
                {
                    pairs[i].Page.Visible = i == activeIdx;
                    SyncButtonSelected(pairs[i].Tab, i == activeIdx);
                }
                if (activeIdx >= 0 && activeIdx < pairs.Count)
                {
                    var activeId = pairs[activeIdx].Page.ElementId;
                    activeSubPageByPanel[page.ElementId] = activeId;
                    if (page.ElementId == PanelsOptionsSlotId)
                        activeOptionsSubPageId = activeId;
                }
            }

            Action<uint> selectSubPage = targetPageId =>
            {
                var idx = pairs.FindIndex(p => p.Page.ElementId == targetPageId);
                if (idx >= 0)
                    ShowSubTab(idx);
            };
            panelSubTabSelectors[page.ElementId] = selectSubPage;
            if (page.ElementId == PanelsOptionsSlotId)
                optionsSubTabSelector = selectSubPage;

            var initialIdx = pairs.FindIndex(p => p.DefaultOpen);
            ShowSubTab(initialIdx >= 0 ? initialIdx : 0);
            for (var i = 0; i < pairs.Count; i++)
            {
                var tabIdx = i;
                pairs[i].Tab.Clicked = _ => ShowSubTab(tabIdx);
            }
        }

        public void SetPanelRows(IEnumerable<string> rows)
        {
            panelRows.Clear();
            panelRows.AddRange(rows);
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

        private void MountPanelsDock()
        {
            // Panels dock 0x2100006E (retail 310x372, right-flush above the 100px toolbar).
            var panels = UiElement.FromLayoutElement(LayoutPanels, PanelsRootId);
            if (panels != null)
            {
                dockPanel = panels;
                panels.ResizeAuthored(310, 372);
                panels.AuthoredX = 490;
                panels.AuthoredY = 128;
                panels.LeftEdge = 2;
                panels.TopEdge = 2;
                panels.RightEdge = 1;
                panels.BottomEdge = 1;
                panels.ZLevel = 11;
                panels.ClipChildren = true;
                panels.Draggable = true;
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
                    RegisterPanelPage(body, HudPanelTab.Vitae, PanelsVitaeSlotId);
                    RegisterPanelPage(body, HudPanelTab.Buffs, PanelsBuffsSlotId);
                    RegisterPanelPage(body, HudPanelTab.Debuffs, PanelsDebuffsSlotId);
                    RegisterPanelPage(body, HudPanelTab.Book, PanelsBookSlotId);
                    RegisterPanelPage(body, HudPanelTab.CharacterInfo, PanelsCharInfoSlotId);
                    RegisterPanelPage(body, HudPanelTab.MiniGame, PanelsMiniGameSlotId);
                    RegisterPanelPage(body, HudPanelTab.LinkStatus, PanelsLinkStatusSlotId);
                    vitaeTextEl = body.FindById(VitaeMainTextId);
                    linkStatusTextEl = body.FindById(LinkStatusMainTextId);

                    if (panelPages.TryGetValue(HudPanelTab.MiniGame, out var miniGamePage))
                        BindMiniGamePanelElements(miniGamePage);

                    if (panelPages.TryGetValue(HudPanelTab.Paperdoll, out var charPage))
                        BindCharacterPanelElements(charPage);

                    if (panelPages.TryGetValue(HudPanelTab.Social, out var socialPage))
                        BindSocialPanelElements(socialPage);

                    if (panelPages.TryGetValue(HudPanelTab.Map, out var mapPage))
                        BindMapPanelElements(mapPage);

                    if (panelPages.TryGetValue(HudPanelTab.Journal, out var questPage))
                        BindQuestPanelElements(questPage);

                    if (panelPages.TryGetValue(HudPanelTab.Options, out var optionsPage))
                        BindOptionsPanelElements(optionsPage);

                    if (panelPages.TryGetValue(HudPanelTab.CharacterInfo, out var charInfoPage))
                    {
                        BindCharacterInfoPanelElements(charInfoPage);
                    }

                    if (panelPages.TryGetValue(HudPanelTab.Book, out var bookPage))
                    {
                        BindBookPanelElements(bookPage);
                    }

                    BindEffectsPanelElements();

                    BindInventoryPanelElements(body);

                    BindSpellbookPanelElements(body);

                    mapPanel = body.FindById(PanelsMapSlotId);
                }
                root.AddChild(panels);
            }
        }

        private void MountEnvironmentPanel()
        {
            // Ground Container (<ENVP> 0x100005FD -> ExternalContainerPanel 0x1000005D).
            var env = UiElement.FromLayoutChild(LayoutMainHud, EnvPanelRootId)
                ?? UiElement.FromLayoutElement(LayoutEnvironment, EnvPanelBaseRootId);
            if (env != null)
            {
                envPanel = env;
                env.ZLevel = 8;
                env.Draggable = true;
                env.Visible = false;
                env.ApplyFloatyLockState(LockUi);
                env.PopulateItemListSlots();

                groundContainerPage = env.FindById(GroundContainerPageId);
                if (groundContainerPage != null)
                {
                    BindGroundContainerElements();
                }

                // Vendor page (<ENVP> -> 0x10000062).
                vendorPage = env.FindById(VendorPageId);
                if (vendorPage != null)
                {
                    vendorPage.Visible = false;
                    BindVendorElements(vendorPage);
                }

                // Secure Trade page (<ENVP> -> 0x1000005F).
                var envTrade = env.FindById(SecureTradePageId);
                if (envTrade != null)
                {
                    envTrade.Visible = false;
                    tradePanel = envTrade;
                    tradeHostedInEnvPanel = true;
                    BindTradeElements(envTrade);
                }

                // Salvage page (<ENVP> -> 0x1000005E).
                var envSalvage = env.FindById(SalvagePageId);
                if (envSalvage != null)
                {
                    envSalvage.Visible = false;
                    salvagePage = envSalvage;
                    salvageHostedInEnvPanel = true;
                    BindSalvageElements(envSalvage);
                }

                // Slumlord page (<ENVP> -> 0x10000060).
                var envSlumlord = env.FindById(SlumlordPageId);
                if (envSlumlord != null)
                {
                    envSlumlord.Visible = false;
                    slumlordPage = envSlumlord;
                    slumlordHostedInEnvPanel = true;
                    BindSlumlordElements(envSlumlord);
                }

                root.AddChild(env);
            }
        }

        private void SyncDockElements()
        {
            if (dockPanel != null && RetailLayoutsLoaded)
            {
                if (!ShowPanelsDock && ActiveTab == HudPanelTab.Book)
                    CloseBook();
                dockPanel.Visible = ShowPanelsDock;
                if (ShowPanelsDock)
                {
                    if (ActiveTab == HudPanelTab.Inventory)
                        SyncInventoryElements();
                    else if (ActiveTab == HudPanelTab.Book)
                        SyncBookElements();
                }
            }
            if (mapPanel != null && panelsBody == null)
                mapPanel.Visible = ShowPanelsDock && ActiveTab == HudPanelTab.Map;
        }

        private bool HandleDockMouseDown(int x, int y)
        {
            // Spellbook rows, Component desired-level buttons, and Effects panel rows inside dock panel.
            if (dockPanel == null || !dockPanel.Visible || !dockPanel.Bounds.Contains(x, y))
                return false;

            return ActiveTab switch
            {
                HudPanelTab.Spellbook => HandleSpellbookListMouseDown(x, y),
                HudPanelTab.Buffs or HudPanelTab.Debuffs => HandleEffectRowMouseDown(x, y),
                HudPanelTab.Paperdoll => TrySelectCharacterRow(x, y),
                HudPanelTab.Social => HandleSocialListMouseDown(x, y),
                HudPanelTab.Journal => HandleQuestListMouseDown(x, y),
                HudPanelTab.Options => HandleOptionsListClick(x, y),
                _ => false
            };
        }
    }
}
