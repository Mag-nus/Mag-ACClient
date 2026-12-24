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
            SyncListRows(contractListEl, contractScrollEl, contractScroll, Contracts.GetSortedContracts(), LayoutContractRows, ContractRowId,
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
            SyncListRows(pageListBoxEl, pageListScrollEl, pageListScroll, Journal.GetFilteredSortedPages(nowClock), LayoutPageListRows, PageListRowId,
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
    }
}
