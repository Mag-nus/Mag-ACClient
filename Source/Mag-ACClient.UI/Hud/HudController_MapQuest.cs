using System;
using System.Collections.Generic;
using System.Globalization;

namespace Mag_ACClient.UI
{
    public sealed partial class HudController
    {

        private void BindMapPanelElements(UiElement mapPage)
        {
            mapDateTimeEl = mapPage.FindById(MapDateTimeLabelId);
            mapImageEl = mapPage.FindById(MapImageId);
            if (mapImageEl != null)
            {
                // The box the map names is retail's template for a town note; the notes show their name in this one.
                mapImageEl.TooltipRootId = RetailTooltip.MapNoteRootId;
                mapImageEl.TooltipLayoutId = RetailTooltip.LayoutTooltips;
                AddMapNotes();
            }
            mapPlayerIconEl = mapPage.FindById(MapPlayerIconId);
            mapHouseIconEl = mapPage.FindById(MapHouseIconId);
            mapCoordsEl = mapPage.FindById(MapCoordsLabelId);
            if (mapPlayerIconEl != null)
            {
                mapPlayerIconEl.LeftEdge = 1;
                mapPlayerIconEl.TopEdge = 1;
                mapPlayerIconEl.RightEdge = 0;
                mapPlayerIconEl.BottomEdge = 0;
            }
            if (mapHouseIconEl != null)
            {
                mapHouseIconEl.LeftEdge = 1;
                mapHouseIconEl.TopEdge = 1;
                mapHouseIconEl.RightEdge = 0;
                mapHouseIconEl.BottomEdge = 0;
            }

            housePageEl = mapPage.FindById(HousePageId);
            houseTextListEl = mapPage.FindById(HouseTextListBoxId);
            if (houseTextListEl != null)
            {
                houseTextListEl.ClipChildren = true;
                BindScroll(houseTextListEl, null, houseScroll);
            }
        }

        // retail: gmMapUI::AddMapNote, a button per place from the map's template, whose outline shows under the mouse
        private void AddMapNotes()
        {
            var at = 0;
            foreach (var place in HudMapState.Locations)
            {
                var note = UiElement.FromLayoutElement(0x21000026u, 0x100001F0u);
                if (note == null)
                    return;

                note.LeftEdge = note.TopEdge = note.RightEdge = note.BottomEdge = 0;
                note.AuthoredX = place.X;
                note.AuthoredY = place.Y;
                note.AuthoredWidth = place.Width;
                note.AuthoredHeight = place.Height;
                note.TooltipText = place.Name;
                note.SetState(UiElement.StateNormal);
                // under the markers
                mapImageEl.InsertChild(at++, note);
            }
        }

        private void SyncMapPanel()
        {
            var isHouseVisible = ShowPanelsDock && ActiveTab == HudPanelTab.Map && housePageEl != null && housePageEl.Visible;
            if (isHouseVisible && !wasHousePageVisible)
            {
                houseScroll.Offset = 0;
                HouseTabOpened?.Invoke();
            }
            wasHousePageVisible = isHouseVisible;
            if (isHouseVisible)
                SyncHouseText();

            if (!ShowPanelsDock || ActiveTab != HudPanelTab.Map)
                return;

            if (mapDateTimeEl != null)
                mapDateTimeEl.Text = Map.DateTimeText;

            if (mapCoordsEl != null)
                mapCoordsEl.Text = Map.HasPlayerPosition && !Map.IsIndoors
                    ? HudMapState.FormatCoordinates(Map.PlayerCoordX, Map.PlayerCoordY)
                    : string.Empty;

            PositionMapMarker(mapPlayerIconEl, Map.HasPlayerPosition && !Map.IsIndoors, Map.PlayerCoordX, Map.PlayerCoordY);
            PositionMapMarker(mapHouseIconEl, Map.HasHousePosition, Map.HouseCoordX, Map.HouseCoordY);
        }

        private void PositionMapMarker(UiElement icon, bool visible, double coordX, double coordY)
        {
            if (icon == null)
                return;

            icon.Visible = visible;
            if (!visible || mapImageEl == null)
                return;

            var w = icon.AuthoredWidth > 0 ? icon.AuthoredWidth : 8;
            var h = icon.AuthoredHeight > 0 ? icon.AuthoredHeight : 8;
            var (px, py) = HudMapState.ComputeMarkerPixel(coordX, coordY, w, h);
            var offsetX = ReferenceEquals(icon.Parent, mapImageEl) ? 0 : mapImageEl.AuthoredX;
            var offsetY = ReferenceEquals(icon.Parent, mapImageEl) ? 0 : mapImageEl.AuthoredY;
            icon.AuthoredX = offsetX + px;
            icon.AuthoredY = offsetY + py;
        }

        private void BindQuestPanelElements(UiElement questPage)
        {
            questRootPanelEl = questPage;
            questContractsPageEl = questPage.FindById(QuestContractsPageId);
            if (questContractsPageEl != null)
            {
                contractListEl = questContractsPageEl.FindById(ContractListId);
                contractScrollEl = questContractsPageEl.FindById(ContractScrollId);
                contractStatusEl = questContractsPageEl.FindById(ContractStatusTextId);
                contractContactEl = questContractsPageEl.FindById(ContractContactTextId);
                contractContactLocEl = questContractsPageEl.FindById(ContractContactLocTextId);
                contractAreaEl = questContractsPageEl.FindById(ContractAreaTextId);
                contractNotesEl = questContractsPageEl.FindById(ContractNotesTextId);
                contractTimerEl = questContractsPageEl.FindById(ContractTimerTextId);
                contractAbandonBtn = questContractsPageEl.FindById(ContractAbandonBtnId);

                if (contractListEl != null)
                    contractListEl.ClipChildren = true;
                BindScroll(contractListEl, contractScrollEl, contractScroll);

                var sortNameBtn = questContractsPageEl.FindById(ContractSortNameBtnId);
                if (sortNameBtn != null)
                    sortNameBtn.Clicked = _ => SortContracts(0);
                var sortStatusBtn = questContractsPageEl.FindById(ContractSortStatusBtnId);
                if (sortStatusBtn != null)
                    sortStatusBtn.Clicked = _ => SortContracts(1);
                if (contractAbandonBtn != null)
                    contractAbandonBtn.Clicked = _ => TriggerAbandonContract();
            }

            questJournalPageEl = questPage.FindById(QuestJournalPageId);
            if (questJournalPageEl != null)
            {
                journalPrevBtnEl = questJournalPageEl.FindById(JournalPrevBtnId);
                journalNextBtnEl = questJournalPageEl.FindById(JournalNextBtnId);
                var newBtn = questJournalPageEl.FindById(JournalNewBtnId);
                journalLabelEntryEl = questJournalPageEl.FindById(JournalLabelEntryId);
                journalTitleEntryEl = questJournalPageEl.FindById(JournalTitleEntryId);
                journalNotesEntryEl = questJournalPageEl.FindById(JournalNotesEntryId);
                journalNotesScrollEl = questJournalPageEl.FindById(JournalNotesScrollId);
                BindScroll(journalNotesEntryEl, journalNotesScrollEl, journalNotesEntryEl?.TextScroll);
                journalFirstBtnEl = questJournalPageEl.FindById(JournalFirstBtnId);
                journalPageNumEl = questJournalPageEl.FindById(JournalPageNumLabelId);
                journalLastBtnEl = questJournalPageEl.FindById(JournalLastBtnId);
                journalLocationEntryEl = questJournalPageEl.FindById(JournalLocationEntryId);
                var recordBtn = questJournalPageEl.FindById(JournalRecordBtnId);
                journalDaysEntryEl = questJournalPageEl.FindById(JournalDaysEntryId);
                journalDaysLabelEl = questJournalPageEl.FindById(JournalDaysLabelId);
                journalHoursEntryEl = questJournalPageEl.FindById(JournalHoursEntryId);
                journalHoursLabelEl = questJournalPageEl.FindById(JournalHoursLabelId);
                journalMinutesEntryEl = questJournalPageEl.FindById(JournalMinutesEntryId);
                journalMinutesLabelEl = questJournalPageEl.FindById(JournalMinutesLabelId);
                journalTimerTextEl = questJournalPageEl.FindById(JournalTimerTextId);
                journalTimerBtnEl = questJournalPageEl.FindById(JournalTimerBtnId);

                if (journalFirstBtnEl != null)
                    journalFirstBtnEl.Clicked = _ => NavigateJournalPage(0);
                if (journalPrevBtnEl != null)
                    journalPrevBtnEl.Clicked = _ => NavigateJournalPage(Journal.CurrentPageIndex - 1);
                if (journalNextBtnEl != null)
                    journalNextBtnEl.Clicked = _ => NavigateJournalPage(Journal.CurrentPageIndex + 1);
                if (journalLastBtnEl != null)
                    journalLastBtnEl.Clicked = _ => NavigateJournalPage(Journal.Pages.Count - 1);
                if (newBtn != null)
                    newBtn.Clicked = _ =>
                    {
                        BlurTextInputs();
                        Journal.AddNewPage();
                        JournalChanged?.Invoke();
                    };

                foreach (var timerEl in new[] { journalDaysEntryEl, journalHoursEntryEl, journalMinutesEntryEl })
                    if (timerEl != null)
                    {
                        // DAT 20x18 timer boxes with 3px side margins clip the second digit; tighten side margins so 2-digit values fit.
                        timerEl.MarginLeft = 1;
                        timerEl.MarginRight = 1;
                        timerEl.HorizontalJustification = 1u;
                    }

                if (recordBtn != null)
                    recordBtn.Clicked = _ =>
                    {
                        BlurTextInputs();
                        var page = Journal.CurrentPage;
                        if (Map.HasPlayerPosition && !Map.IsIndoors)
                        {
                            page.HasLocation = true;
                            page.LocX = Map.PlayerCoordX;
                            page.LocY = Map.PlayerCoordY;
                        }
                        else
                            page.HasLocation = false;
                        Journal.Dirty = true;
                        JournalChanged?.Invoke();
                    };

                if (journalTimerBtnEl != null)
                    journalTimerBtnEl.Clicked = _ => ToggleJournalPageTimer();
            }

            questPageListPageEl = questPage.FindById(QuestPageListPageId);
            if (questPageListPageEl != null)
            {
                pageListBoxEl = questPageListPageEl.FindById(PageListBoxId);
                pageListScrollEl = questPageListPageEl.FindById(PageListScrollId);
                pageListDeleteBtnEl = questPageListPageEl.FindById(PageListDeleteBtnId);
                pageListSearchEntryEl = questPageListPageEl.FindById(PageListSearchEntryId);
                var searchBtn = questPageListPageEl.FindById(PageListSearchBtnId);
                var resetBtn = questPageListPageEl.FindById(PageListResetBtnId);

                if (pageListBoxEl != null)
                    pageListBoxEl.ClipChildren = true;
                BindScroll(pageListBoxEl, pageListScrollEl, pageListScroll);

                BindPageListSort(questPageListPageEl.FindById(PageListSortNumBtnId), 0);
                BindPageListSort(questPageListPageEl.FindById(PageListSortTitleBtnId), 1);
                BindPageListSort(questPageListPageEl.FindById(PageListSortTimerBtnId), 2);
                BindPageListSort(questPageListPageEl.FindById(PageListSortLabelBtnId), 3);

                if (searchBtn != null)
                    searchBtn.Clicked = _ =>
                    {
                        BlurTextInputs();
                        RebuildPageList(Journal.SearchQuery);
                    };
                if (resetBtn != null)
                    resetBtn.Clicked = _ =>
                    {
                        BlurTextInputs();
                        Journal.SearchQuery = string.Empty;
                        RebuildPageList(string.Empty);
                    };
                if (pageListDeleteBtnEl != null)
                    pageListDeleteBtnEl.Clicked = _ => TriggerDeleteJournalPage();
            }
        }

        private void SortContracts(int mode) => Contracts.Rebuild(() =>
        {
            Contracts.SortDescending = Contracts.SortMode == mode && !Contracts.SortDescending;
            Contracts.SortMode = mode;
        });

        // retail: gmPageListUI::RebuildPageList, no row stays selected
        private void RebuildPageList(string search)
        {
            Journal.AppliedSearchFilter = search;
            Journal.SelectedListPageNumber = 0;
            pageListScroll.Offset = 0;
        }

        private void BindPageListSort(UiElement btn, int col)
        {
            if (btn == null)
                return;
            btn.Clicked = _ =>
            {
                if (Journal.SortColumn == col)
                    Journal.SortDescending = !Journal.SortDescending;
                else
                {
                    Journal.SortColumn = col;
                    Journal.SortDescending = false;
                }
                RebuildPageList(Journal.AppliedSearchFilter);
            };
        }

        private void NavigateJournalPage(int targetIndex)
        {
            BlurTextInputs();
            if (Journal.Pages.Count == 0)
                return;
            Journal.CurrentPageIndex = Math.Clamp(targetIndex, 0, Journal.Pages.Count - 1);
        }

        private void OpenJournalPageInEditor(int pageNumber)
        {
            var idx = Journal.Pages.FindIndex(p => p.PageNumber == pageNumber);
            if (idx >= 0)
                Journal.CurrentPageIndex = idx;

            var journalTab = questRootPanelEl?.FindById(QuestJournalTabId);
            if (journalTab != null)
                journalTab.Clicked?.Invoke(journalTab);
        }

        private void ToggleJournalPageTimer()
        {
            BlurTextInputs();
            var page = Journal.CurrentPage;
            if (page.TimerRunning)
                page.TimerRunning = false;
            else
            {
                var totalSec = page.Days * 86400.0 + page.Hours * 3600.0 + page.Minutes * 60.0;
                page.TimerRunning = true;
                page.TimerEndUnixSeconds = JournalClockSeconds + totalSec;
            }
            Journal.Dirty = true;
            JournalChanged?.Invoke();
        }

        private void TriggerAbandonContract()
        {
            if (Contracts.SelectedContractId == 0)
                return;
            var id = Contracts.SelectedContractId;
            var idx = Contracts.Contracts.FindIndex(c => c.ContractId == id);
            if (idx < 0)
                return;
            var name = Contracts.Contracts[idx].Name;
            ShowLocalConfirmation($"Are you sure you want to abandon the contract \"{name}\"?", accepted =>
            {
                if (accepted)
                    AbandonContractRequested?.Invoke(id);
            });
        }

        private void TriggerDeleteJournalPage()
        {
            var pageNum = Journal.SelectedListPageNumber;
            if (pageNum <= 0)
                return;
            ShowLocalConfirmation($"Are you sure you want to delete Journal Page {pageNum}?", accepted =>
            {
                if (accepted && Journal.DeletePageByNumber(pageNum))
                    JournalChanged?.Invoke();
            });
        }

        private void SyncQuestPanels()
        {
            if (!ShowPanelsDock || ActiveTab != HudPanelTab.Journal)
                return;

            if (questContractsPageEl != null && questContractsPageEl.Visible)
                SyncContractsPage();
            if (questJournalPageEl != null && questJournalPageEl.Visible)
                SyncJournalPage();
            if (questPageListPageEl != null && questPageListPageEl.Visible)
                SyncPageListPage();
        }

        private void SyncContractsPage()
        {
            SyncListRows(contractListEl, contractScrollEl, contractScroll, Contracts.GetSortedContracts(), 
                c => c.ContractId == Contracts.SelectedContractId, (row, c) =>
                {
                    SetChildText(row, ContractRowNameId, c.Name);
                    SetChildText(row, ContractRowStatusId, Contracts.FormatStatus(c));
                });

            var idx = Contracts.SelectedContractId != 0
                ? Contracts.Contracts.FindIndex(c => c.ContractId == Contracts.SelectedContractId)
                : -1;
            var hasSelection = idx >= 0;
            if (hasSelection)
            {
                var c = Contracts.Contracts[idx];
                if (contractStatusEl != null)
                    contractStatusEl.Text = Contracts.FormatStatus(c);
                if (contractContactEl != null)
                    contractContactEl.Text = c.ContactName;
                if (contractContactLocEl != null)
                    contractContactLocEl.Text = c.ContactLocationText;
                if (contractAreaEl != null)
                    contractAreaEl.Text = c.AreaLocationText;
                if (contractNotesEl != null)
                    contractNotesEl.Text = c.Description;
                if (contractTimerEl != null)
                    contractTimerEl.Text = Contracts.FormatTimer(c);
            }
            else
            {
                if (contractStatusEl != null)
                    contractStatusEl.Text = string.Empty;
                if (contractContactEl != null)
                    contractContactEl.Text = string.Empty;
                if (contractContactLocEl != null)
                    contractContactLocEl.Text = string.Empty;
                if (contractAreaEl != null)
                    contractAreaEl.Text = string.Empty;
                if (contractNotesEl != null)
                    contractNotesEl.Text = string.Empty;
                if (contractTimerEl != null)
                    contractTimerEl.Text = string.Empty;
            }

            // Retail keeps Contract Abandon in StateNormal (#00FF7F) even when no contract is selected; click handler guards on selection.
            if (contractAbandonBtn != null && contractAbandonBtn.HasState(UiElement.StateNormal))
                contractAbandonBtn.SetState(UiElement.StateNormal);
        }

        private void SyncJournalPage()
        {
            var page = Journal.CurrentPage;
            var nowClock = JournalClockSeconds;
            if (journalPageNumEl != null)
                journalPageNumEl.Text = $"~ {page.PageNumber} ~";
            SyncTextField(HudTextField.JournalLabel, page.Label);
            SyncTextField(HudTextField.JournalTitle, page.Title);
            SyncTextField(HudTextField.JournalNotes, page.Notes);
            if (journalNotesEntryEl != null)
                journalNotesScrollEl?.SyncScrollbar(journalNotesEntryEl.TextScroll);
            if (journalLocationEntryEl != null)
                journalLocationEntryEl.Text = page.HasLocation
                    ? HudMapState.FormatCoordinates(page.LocX, page.LocY, spaceAfterComma: true)
                    : "None";

            var running = page.TimerRunning;
            if (journalDaysEntryEl != null)
                journalDaysEntryEl.Visible = !running;
            SyncTextField(HudTextField.JournalDays, page.Days.ToString(CultureInfo.InvariantCulture));
            if (journalDaysLabelEl != null)
                journalDaysLabelEl.Visible = !running;
            if (journalHoursEntryEl != null)
                journalHoursEntryEl.Visible = !running;
            SyncTextField(HudTextField.JournalHours, page.Hours.ToString(CultureInfo.InvariantCulture));
            if (journalHoursLabelEl != null)
                journalHoursLabelEl.Visible = !running;
            if (journalMinutesEntryEl != null)
                journalMinutesEntryEl.Visible = !running;
            SyncTextField(HudTextField.JournalMinutes, page.Minutes.ToString(CultureInfo.InvariantCulture));
            if (journalMinutesLabelEl != null)
                journalMinutesLabelEl.Visible = !running;
            if (journalTimerTextEl != null)
            {
                journalTimerTextEl.Visible = running;
                journalTimerTextEl.Text = running ? page.FormatTimerStatus(nowClock) : string.Empty;
            }
            if (journalTimerBtnEl != null)
                journalTimerBtnEl.Text = running ? "Reset" : "Start";

            // retail: the page arrows and the First and Last links are never disabled
            foreach (var button in new[] { journalFirstBtnEl, journalPrevBtnEl, journalNextBtnEl, journalLastBtnEl })
                if (button != null && button.HasState(UiElement.StateNormal))
                    button.SetState(UiElement.StateNormal);
        }

        private void SyncPageListPage()
        {
            SyncTextField(HudTextField.JournalSearch, Journal.SearchQuery);
            var nowClock = JournalClockSeconds;
            SyncListRows(pageListBoxEl, pageListScrollEl, pageListScroll, Journal.GetFilteredSortedPages(nowClock), 
                p => p.PageNumber == Journal.SelectedListPageNumber, (row, p) =>
                {
                    SetChildText(row, PageListRowNumberId, p.PageNumber.ToString(CultureInfo.InvariantCulture));
                    SetChildText(row, PageListRowTitleId, p.Title);
                    SetChildText(row, PageListRowTimerId, p.FormatTimerStatus(nowClock));
                    SetChildText(row, PageListRowLabelId, p.Label);
                });
            // Retail keeps Page List Delete text link in StateNormal (#00FF7F); click handler guards on selection.
            if (pageListDeleteBtnEl != null && pageListDeleteBtnEl.HasState(UiElement.StateNormal))
                pageListDeleteBtnEl.SetState(UiElement.StateNormal);
        }

        private const uint MapWindowRootId = 0x100001F2u;

        private const uint MapPageId = 0x100001F6u;
        private const uint HousePageId = 0x100001F7u;
        private const uint HouseTextListBoxId = 0x100001E6u;

        private const uint MapDateTimeLabelId = 0x100001EBu;
        private const uint MapImageId = 0x100001ECu;
        private const uint MapPlayerIconId = 0x100001EDu;
        private const uint MapHouseIconId = 0x100001EEu;
        private const uint MapCoordsLabelId = 0x100001EFu;
        private const uint QuestContractsPageId = 0x100005D4u;
        private const uint QuestJournalTabId = 0x10000560u;
        private const uint QuestJournalPageId = 0x10000563u;
        private const uint QuestPageListPageId = 0x10000564u;
        private const uint ContractSortNameBtnId = 0x100005CEu;
        private const uint ContractSortStatusBtnId = 0x100005D6u;

        private const uint ContractRowNameId = 0x100005D1u;
        private const uint ContractRowStatusId = 0x100005D2u;

        private const uint PageListRowNumberId = 0x1000058Au;
        private const uint PageListRowTitleId = 0x1000058Bu;
        private const uint PageListRowTimerId = 0x1000058Cu;
        private const uint PageListRowLabelId = 0x1000058Du;

        private const uint ContractListId = 0x100005CFu;
        private const uint ContractScrollId = 0x100005D0u;
        private const uint ContractStatusTextId = 0x100005DFu;
        private const uint ContractContactTextId = 0x100005E0u;
        private const uint ContractContactLocTextId = 0x100005E1u;
        private const uint ContractAreaTextId = 0x100005E2u;
        private const uint ContractNotesTextId = 0x100005DEu;
        private const uint ContractTimerTextId = 0x100005E3u;
        private const uint ContractAbandonBtnId = 0x100005DCu;
        private const uint JournalPrevBtnId = 0x10000565u;
        private const uint JournalNextBtnId = 0x10000566u;
        private const uint JournalNewBtnId = 0x10000567u;
        private const uint JournalLabelEntryId = 0x10000569u;
        private const uint JournalTitleEntryId = 0x1000056Bu;
        private const uint JournalNotesEntryId = 0x1000056Du;
        private const uint JournalNotesScrollId = 0x1000056Eu;
        private const uint JournalFirstBtnId = 0x1000056Fu;
        private const uint JournalPageNumLabelId = 0x10000570u;
        private const uint JournalLastBtnId = 0x10000571u;
        private const uint JournalLocationEntryId = 0x10000573u;
        private const uint JournalRecordBtnId = 0x10000574u;
        private const uint JournalDaysEntryId = 0x10000576u;
        private const uint JournalDaysLabelId = 0x10000577u;
        private const uint JournalHoursEntryId = 0x10000578u;
        private const uint JournalHoursLabelId = 0x10000579u;
        private const uint JournalMinutesEntryId = 0x1000057Au;
        private const uint JournalMinutesLabelId = 0x1000057Bu;
        private const uint JournalTimerTextId = 0x1000057Cu;
        private const uint JournalTimerBtnId = 0x1000057Du;
        private const uint PageListSortNumBtnId = 0x1000057Fu;
        private const uint PageListSortTitleBtnId = 0x10000580u;
        private const uint PageListSortTimerBtnId = 0x10000581u;
        private const uint PageListSortLabelBtnId = 0x10000582u;
        private const uint PageListBoxId = 0x10000583u;
        private const uint PageListScrollId = 0x10000584u;
        private const uint PageListDeleteBtnId = 0x10000585u;
        private const uint PageListSearchBtnId = 0x10000586u;
        private const uint PageListSearchEntryId = 0x10000587u;
        private const uint PageListResetBtnId = 0x10000588u;

        private UiElement mapPanel;
        private UiElement mapDateTimeEl;
        private UiElement mapImageEl;
        private UiElement mapPlayerIconEl;
        private UiElement mapHouseIconEl;
        private UiElement mapCoordsEl;
        private UiElement questRootPanelEl;
        private UiElement questContractsPageEl;
        private UiElement questJournalPageEl;
        private UiElement questPageListPageEl;
        private UiElement contractListEl;
        private UiElement contractScrollEl;
        private UiElement contractStatusEl;
        private UiElement contractContactEl;
        private UiElement contractContactLocEl;
        private UiElement contractAreaEl;
        private UiElement contractNotesEl;
        private UiElement contractTimerEl;
        private UiElement contractAbandonBtn;
        private readonly ScrollState contractScroll = new ScrollState();
        private UiElement journalLabelEntryEl;
        private UiElement journalTitleEntryEl;
        private UiElement journalNotesEntryEl;
        private UiElement journalNotesScrollEl;
        private UiElement journalPageNumEl;
        private UiElement journalLocationEntryEl;
        private UiElement journalDaysEntryEl;
        private UiElement journalDaysLabelEl;
        private UiElement journalHoursEntryEl;
        private UiElement journalHoursLabelEl;
        private UiElement journalMinutesEntryEl;
        private UiElement journalMinutesLabelEl;
        private UiElement journalTimerTextEl;
        private UiElement journalTimerBtnEl;
        private UiElement journalPrevBtnEl;
        private UiElement journalNextBtnEl;
        private UiElement journalFirstBtnEl;
        private UiElement journalLastBtnEl;
        private UiElement pageListBoxEl;
        private UiElement pageListScrollEl;
        private UiElement pageListDeleteBtnEl;
        private UiElement pageListSearchEntryEl;
        private readonly ScrollState pageListScroll = new ScrollState();

        private UiElement housePageEl;

        private bool wasHousePageVisible;

        public HudMapState Map { get; } = new HudMapState();
        public HudContractsState Contracts { get; } = new HudContractsState();
        public HudJournalState Journal { get; } = new HudJournalState();

        public Action HouseTabOpened { get; set; }

        public Action<uint> AbandonContractRequested { get; set; }
        public Action JournalChanged { get; set; }

        /// <summary>
        /// A press on the world map, as the land coordinate it is on.
        /// </summary>
        public Action<int, int> MapPressed { get; set; }

        private double JournalClockSeconds => ServerClockSeconds > 0.0 ? ServerClockSeconds : hudElapsedSeconds;

        private void MountStandaloneMap()
        {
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
                    map.Draggable = true;
                    map.Visible = false;
                    root.AddChild(map);
                }
            }
        }

        private bool HandleQuestListMouseDown(int x, int y)
        {
            if (questContractsPageEl != null && questContractsPageEl.Visible && ListRowAt(contractListEl, x, y) is var contractRow && contractRow >= 0)
            {
                var sorted = Contracts.GetSortedContracts();
                if (contractRow < sorted.Count)
                {
                    BlurTextInputs();
                    Contracts.SelectedContractId = sorted[contractRow].ContractId;
                    return true;
                }
            }
            if (questPageListPageEl != null && questPageListPageEl.Visible && ListRowAt(pageListBoxEl, x, y) is var pageRow && pageRow >= 0)
            {
                var pages = Journal.GetFilteredSortedPages(JournalClockSeconds);
                if (pageRow < pages.Count)
                {
                    var pageNum = pages[pageRow].PageNumber;
                    BlurTextInputs();
                    Journal.SelectedListPageNumber = pageNum;
                    var isDouble = hudElapsedSeconds - lastPageListClickTime <= 1.0 && lastPageListClickNum == pageNum;
                    lastPageListClickTime = isDouble ? -10.0 : hudElapsedSeconds;
                    lastPageListClickNum = pageNum;
                    if (isDouble)
                        OpenJournalPageInEditor(pageNum);
                    return true;
                }
            }
            return false;
        }

        private bool HandleMapMouseDown(int x, int y)
        {
            if (ShowPanelsDock && ActiveTab == HudPanelTab.Map && mapImageEl != null && mapImageEl.Visible && mapImageEl.Bounds.Contains(x, y)
                && UiAutomation.IsDescendantOrSelf(root.HitTest(x, y), mapImageEl.Parent)
                && HudMapState.TryGetLandCoordAt(x - mapImageEl.Bounds.X, y - mapImageEl.Bounds.Y, out var landX, out var landY))
            {
                BlurTextInputs();
                MapPressed?.Invoke(landX, landY);
                return true;
            }
            return false;
        }
    }
}
