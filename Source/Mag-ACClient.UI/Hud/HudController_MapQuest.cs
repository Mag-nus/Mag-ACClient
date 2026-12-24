using System;
using System.Collections.Generic;
using System.Globalization;

namespace Mag_ACClient.UI
{
    public sealed partial class HudController
    {
        public void SetRadarBlips(IEnumerable<RadarBlip> blips)
        {
            radarBlips.Clear();
            if (blips is IReadOnlyList<RadarBlip> list)
                for (var i = 0; i < list.Count; i++)
                    radarBlips.Add(list[i]);
            else if (blips != null)
                radarBlips.AddRange(blips);
        }

        private bool TryFindRadarBlipAt(int x, int y, out uint objectId, out string name)
        {
            objectId = 0;
            name = null;
            // retail: gmRadarUI::DrawObjects finds the blip under the mouse anywhere on the radar; its buttons keep their clicks
            var hit = root.HitTest(x, y);
            if (radarPanel == null || hit == null || hit == radarLockBtn || hit.Type == UiElement.DragbarElementType
                || !UiAutomation.IsDescendantOrSelf(hit, radarPanel))
                return false;

            var bestDistSq = 37;
            for (var i = 0; i < visibleRadarBlips.Count; i++)
            {
                var b = visibleRadarBlips[i];
                var dx = x - b.ScreenX;
                var dy = y - b.ScreenY;
                var d2 = dx * dx + dy * dy;
                if (d2 < bestDistSq)
                {
                    bestDistSq = d2;
                    objectId = b.ObjectId;
                    name = b.Name;
                }
            }
            return objectId != 0;
        }

        private void SyncRadarOverlay()
        {
            if (radarCoords != null)
                radarCoords.Visible = !RadarIndoor && ShowRadarCoords;

            if (radarNorthEl != null)
                PositionRadarCompassToken(radarNorthEl, 0f);
            if (radarEastEl != null)
                PositionRadarCompassToken(radarEastEl, 90f);
            if (radarSouthEl != null)
                PositionRadarCompassToken(radarSouthEl, 180f);
            if (radarWestEl != null)
                PositionRadarCompassToken(radarWestEl, 270f);
        }

        private void PositionRadarCompassToken(UiElement token, float cardinalAzimuthDeg)
        {
            var relRad = (cardinalAzimuthDeg - PlayerHeadingDegrees) * (MathF.PI / 180f);
            var cx = radarDiscEl != null ? radarDiscEl.AuthoredX + radarDiscEl.AuthoredWidth * 0.5f : 60f;
            var cy = radarDiscEl != null ? radarDiscEl.AuthoredY + radarDiscEl.AuthoredHeight * 0.5f : 60f;
            token.LeftEdge = 1;
            token.TopEdge = 1;
            token.RightEdge = 0;
            token.BottomEdge = 0;
            token.AuthoredX = (int)MathF.Round(cx + MathF.Sin(relRad) * radarCompassRadius - token.AuthoredWidth * 0.5f);
            token.AuthoredY = (int)MathF.Round(cy - MathF.Cos(relRad) * radarCompassRadius - token.AuthoredHeight * 0.5f);
        }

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

        private void DrawRadarBlips(UiElement el, UiDrawList list, UiRect clip)
        {
            visibleRadarBlips.Clear();
            var disc = radarDiscEl.Bounds;
            var cx = disc.X + disc.Width / 2;
            var cy = disc.Y + disc.Height / 2;
            var range = MathF.Max(1f, RadarRangeMeters);
            var radius = MathF.Max(10f, Math.Min(disc.Width, disc.Height) * 0.5f - 10f);
            var scale = radius / range;
            var maxDistSq = (range - 1f) * (range - 1f);

            for (var i = 0; i < radarBlips.Count; i++)
            {
                var blip = radarBlips[i];
                var distSq = blip.DeltaX * blip.DeltaX + blip.DeltaY * blip.DeltaY;
                if (distSq >= maxDistSq)
                    continue;

                var sx = (int)(cx + blip.DeltaX * scale);
                var sy = (int)(cy - blip.DeltaY * scale);
                if (blip.ObjectId != 0)
                    visibleRadarBlips.Add((sx, sy, blip.ObjectId, blip.Name ?? string.Empty));

                // A blank radar draws no blips, but they can still be pointed at.
                if (RadarBlank)
                    continue;

                var col = MathF.Abs(blip.DeltaZ) >= 5f
                    ? new UiColor((byte)(blip.Color.R * 65 / 100), (byte)(blip.Color.G * 65 / 100), (byte)(blip.Color.B * 65 / 100), blip.Color.A)
                    : blip.Color;

                switch (blip.Shape)
                {
                    case RadarBlipShape.Point:
                        list.AddSolid(new UiRect(sx, sy, 1, 1), col, clip);
                        break;
                    case RadarBlipShape.Hollow:
                        list.AddSolid(new UiRect(sx - 1, sy - 1, 3, 1), col, clip);
                        list.AddSolid(new UiRect(sx - 1, sy + 1, 3, 1), col, clip);
                        list.AddSolid(new UiRect(sx - 1, sy, 1, 1), col, clip);
                        list.AddSolid(new UiRect(sx + 1, sy, 1, 1), col, clip);
                        break;
                    case RadarBlipShape.X:
                        list.AddSolid(new UiRect(sx - 1, sy - 1, 1, 1), col, clip);
                        list.AddSolid(new UiRect(sx + 1, sy - 1, 1, 1), col, clip);
                        list.AddSolid(new UiRect(sx, sy, 1, 1), col, clip);
                        list.AddSolid(new UiRect(sx - 1, sy + 1, 1, 1), col, clip);
                        list.AddSolid(new UiRect(sx + 1, sy + 1, 1, 1), col, clip);
                        break;
                    case RadarBlipShape.Triangle:
                        list.AddSolid(new UiRect(sx, sy, 1, 1), col, clip);
                        list.AddSolid(new UiRect(sx - 1, sy + 1, 3, 1), col, clip);
                        break;
                    case RadarBlipShape.InvertedTriangle:
                        list.AddSolid(new UiRect(sx - 1, sy - 1, 3, 1), col, clip);
                        list.AddSolid(new UiRect(sx, sy, 1, 1), col, clip);
                        break;
                    default:
                        list.AddSolid(new UiRect(sx - 1, sy, 3, 1), col, clip);
                        list.AddSolid(new UiRect(sx, sy - 1, 1, 3), col, clip);
                        break;
                }

                if (blip.Selected)
                {
                    // Retail gmRadarUI draws a 7x7 open square (5px edges at +/-3) in the blip's own color.
                    list.AddSolid(new UiRect(sx - 2, sy - 3, 5, 1), col, clip);
                    list.AddSolid(new UiRect(sx - 2, sy + 3, 5, 1), col, clip);
                    list.AddSolid(new UiRect(sx - 3, sy - 2, 1, 5), col, clip);
                    list.AddSolid(new UiRect(sx + 3, sy - 2, 1, 5), col, clip);
                }
            }

            // Retail gmRadarUI::Draw always draws the player 5x5 bright-green '+' on top (even when RadarBlank is set).
            var playerGreen = new UiColor(0, 255, 0, 255);
            list.AddSolid(new UiRect(cx - 2, cy, 5, 1), playerGreen, clip);
            list.AddSolid(new UiRect(cx, cy - 2, 1, 5), playerGreen, clip);
        }
    }
}
