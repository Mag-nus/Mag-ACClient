using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using System.Text;

using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using Mag_ACClient.Assets;

namespace Mag_ACClient.UI
{
    public sealed partial class HudController
    {
        public void SetRadarBlips(IEnumerable<RadarBlip> blips)
        {
            radarBlips.Clear();
            radarBlips.AddRange(blips);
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

        // CustomDM treasure-map-tab patch (0x80AD80): populates parchment, 4 map tiles, X mark, and caption from GameEvent 0x400.
        private void SyncTreasureMapElements()
        {
            if (mapPanel == null)
                return;

            var page = mapPanel.FindById(TreasureTabPageId);
            if (page == null)
                return;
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

        private bool TryFindRadarBlipAt(int x, int y, out uint objectId, out string name)
        {
            objectId = 0;
            name = null;
            if (radarDiscEl == null || !ReferenceEquals(root.HitTest(x, y), radarDiscEl))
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
                houseTextListEl.CustomDraw = DrawHouseSummaryList;
                houseTextListEl.Scrolled = (_, delta) => houseScrollOffset = Math.Max(0, houseScrollOffset - delta);
            }
        }

        private void SyncMapPanel()
        {
            var isHouseVisible = ShowPanelsDock && ActiveTab == HudPanelTab.Map && housePageEl != null && housePageEl.Visible;
            if (isHouseVisible && !wasHousePageVisible)
            {
                houseScrollOffset = 0;
                HouseTabOpened?.Invoke();
            }
            wasHousePageVisible = isHouseVisible;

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
                {
                    contractListEl.ClipChildren = true;
                    contractListEl.CustomDraw = DrawContractsList;
                    contractListEl.Scrolled = (_, delta) => contractScrollOffset = Math.Max(0, contractScrollOffset - delta);
                }
                BindScrollbarArrows(contractScrollEl, () => contractScrollOffset = Math.Max(0, contractScrollOffset - 1), () => contractScrollOffset++);

                var sortNameBtn = questContractsPageEl.FindById(ContractSortNameBtnId);
                if (sortNameBtn != null)
                    sortNameBtn.Clicked = _ =>
                    {
                        if (Contracts.SortMode == 0)
                            Contracts.SortDescending = !Contracts.SortDescending;
                        else
                        {
                            Contracts.SortMode = 0;
                            Contracts.SortDescending = false;
                        }
                    };
                var sortStatusBtn = questContractsPageEl.FindById(ContractSortStatusBtnId);
                if (sortStatusBtn != null)
                    sortStatusBtn.Clicked = _ =>
                    {
                        if (Contracts.SortMode == 1)
                            Contracts.SortDescending = !Contracts.SortDescending;
                        else
                        {
                            Contracts.SortMode = 1;
                            Contracts.SortDescending = false;
                        }
                    };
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

                BindJournalFocus(journalLabelEntryEl, 1);
                BindJournalFocus(journalTitleEntryEl, 2);
                BindJournalFocus(journalNotesEntryEl, 3);
                BindJournalFocus(journalDaysEntryEl, 5);
                BindJournalFocus(journalHoursEntryEl, 6);
                BindJournalFocus(journalMinutesEntryEl, 7);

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
                {
                    pageListBoxEl.ClipChildren = true;
                    pageListBoxEl.CustomDraw = DrawPageList;
                    pageListBoxEl.Scrolled = (_, delta) => pageListScrollOffset = Math.Max(0, pageListScrollOffset - delta);
                }
                BindScrollbarArrows(pageListScrollEl, () => pageListScrollOffset = Math.Max(0, pageListScrollOffset - 1), () => pageListScrollOffset++);

                BindPageListSort(questPageListPageEl.FindById(PageListSortNumBtnId), 0);
                BindPageListSort(questPageListPageEl.FindById(PageListSortTitleBtnId), 1);
                BindPageListSort(questPageListPageEl.FindById(PageListSortTimerBtnId), 2);
                BindPageListSort(questPageListPageEl.FindById(PageListSortLabelBtnId), 3);

                BindJournalFocus(pageListSearchEntryEl, 8);
                if (searchBtn != null)
                    searchBtn.Clicked = _ =>
                    {
                        BlurTextInputs();
                        Journal.AppliedSearchFilter = Journal.SearchQuery.Trim();
                        pageListScrollOffset = 0;
                    };
                if (resetBtn != null)
                    resetBtn.Clicked = _ =>
                    {
                        BlurTextInputs();
                        Journal.SearchQuery = string.Empty;
                        Journal.AppliedSearchFilter = string.Empty;
                        pageListScrollOffset = 0;
                    };
                if (pageListDeleteBtnEl != null)
                    pageListDeleteBtnEl.Clicked = _ => TriggerDeleteJournalPage();
            }
        }

        private void BindJournalFocus(UiElement el, int slot)
        {
            if (el == null)
                return;
            el.Clicked = _ =>
            {
                BlurTextInputs(keepJournal: true);
                journalFocusedInput = slot;
            };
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
                if (totalSec <= 0.0)
                    return;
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

        private void HandleJournalInputChar(char c)
        {
            if (c == '\x1B')
            {
                BlurTextInputs();
                return;
            }

            if (journalFocusedInput == 8)
            {
                if (c == '\r' || c == '\n')
                {
                    Journal.AppliedSearchFilter = Journal.SearchQuery.Trim();
                    pageListScrollOffset = 0;
                    journalFocusedInput = 0;
                    return;
                }
                if (c == '\b')
                {
                    if (Journal.SearchQuery.Length > 0)
                        Journal.SearchQuery = Journal.SearchQuery.Substring(0, Journal.SearchQuery.Length - 1);
                }
                else if (!char.IsControl(c) && Journal.SearchQuery.Length < 48)
                    Journal.SearchQuery += c;
                return;
            }

            var page = Journal.CurrentPage;
            if (journalFocusedInput == 3)
            {
                if (c == '\r' || c == '\n')
                {
                    if (page.Notes.Length < 1000)
                    {
                        page.Notes += '\n';
                        Journal.Dirty = true;
                    }
                    return;
                }
                if (c == '\b')
                {
                    if (page.Notes.Length > 0)
                    {
                        page.Notes = page.Notes.Substring(0, page.Notes.Length - 1);
                        Journal.Dirty = true;
                    }
                }
                else if (!char.IsControl(c) && page.Notes.Length < 1000)
                {
                    page.Notes += c;
                    Journal.Dirty = true;
                }
                return;
            }

            if (c == '\r' || c == '\n')
            {
                BlurTextInputs();
                return;
            }

            if (journalFocusedInput is 5 or 6 or 7)
            {
                if (page.TimerRunning)
                    return;
                var val = journalFocusedInput == 5 ? page.Days : journalFocusedInput == 6 ? page.Hours : page.Minutes;
                if (c == '\b')
                    val /= 10;
                else if (c >= '0' && c <= '9')
                    val = Math.Clamp(val * 10 + (c - '0'), 0, 99);
                else
                    return;

                if (journalFocusedInput == 5)
                    page.Days = val;
                else if (journalFocusedInput == 6)
                    page.Hours = val;
                else
                    page.Minutes = val;
                Journal.Dirty = true;
                return;
            }

            var current = journalFocusedInput == 1 ? page.Label : page.Title;
            var maxLen = journalFocusedInput == 1 ? 32 : 48;
            if (c == '\b')
            {
                if (current.Length > 0)
                {
                    current = current.Substring(0, current.Length - 1);
                    Journal.Dirty = true;
                }
            }
            else if (!char.IsControl(c) && current.Length < maxLen)
            {
                current += c;
                Journal.Dirty = true;
            }
            else
                return;

            if (journalFocusedInput == 1)
                page.Label = current;
            else
                page.Title = current;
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
            var idx = Contracts.SelectedContractId != 0
                ? Contracts.Contracts.FindIndex(c => c.ContractId == Contracts.SelectedContractId)
                : -1;
            if (idx < 0 && Contracts.Contracts.Count > 0)
            {
                idx = 0;
                Contracts.SelectedContractId = Contracts.Contracts[0].ContractId;
            }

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
            if (journalLabelEntryEl != null)
                journalLabelEntryEl.Text = journalFocusedInput == 1 ? page.Label + "_" : page.Label;
            if (journalTitleEntryEl != null)
                journalTitleEntryEl.Text = journalFocusedInput == 2 ? page.Title + "_" : page.Title;
            if (journalNotesEntryEl != null)
                journalNotesEntryEl.Text = journalFocusedInput == 3 ? page.Notes + "_" : page.Notes;
            if (journalNotesScrollEl != null)
                journalNotesScrollEl.Visible = false;
            if (journalLocationEntryEl != null)
                journalLocationEntryEl.Text = page.HasLocation
                    ? HudMapState.FormatCoordinates(page.LocX, page.LocY, spaceAfterComma: true)
                    : "None";

            var running = page.TimerRunning;
            if (journalDaysEntryEl != null)
            {
                journalDaysEntryEl.Visible = !running;
                journalDaysEntryEl.Text = journalFocusedInput == 5 ? $"{page.Days}_" : page.Days.ToString(CultureInfo.InvariantCulture);
            }
            if (journalDaysLabelEl != null)
                journalDaysLabelEl.Visible = !running;
            if (journalHoursEntryEl != null)
            {
                journalHoursEntryEl.Visible = !running;
                journalHoursEntryEl.Text = journalFocusedInput == 6 ? $"{page.Hours}_" : page.Hours.ToString(CultureInfo.InvariantCulture);
            }
            if (journalHoursLabelEl != null)
                journalHoursLabelEl.Visible = !running;
            if (journalMinutesEntryEl != null)
            {
                journalMinutesEntryEl.Visible = !running;
                journalMinutesEntryEl.Text = journalFocusedInput == 7 ? $"{page.Minutes}_" : page.Minutes.ToString(CultureInfo.InvariantCulture);
            }
            if (journalMinutesLabelEl != null)
                journalMinutesLabelEl.Visible = !running;
            if (journalTimerTextEl != null)
            {
                journalTimerTextEl.Visible = running;
                journalTimerTextEl.Text = running ? page.FormatTimerStatus(nowClock) : string.Empty;
            }
            if (journalTimerBtnEl != null)
                journalTimerBtnEl.Text = running ? "Reset" : "Start";

            var atFirst = Journal.CurrentPageIndex <= 0;
            var atLast = Journal.CurrentPageIndex >= Journal.Pages.Count - 1;
            // Retail leaves First/Last text links in StateNormal (#00FF7F) and only disables Prev/Next arrows at bounds.
            if (journalFirstBtnEl != null && journalFirstBtnEl.HasState(UiElement.StateNormal))
                journalFirstBtnEl.SetState(UiElement.StateNormal);
            if (journalPrevBtnEl != null && journalPrevBtnEl.HasState(atFirst ? UiElement.StateDisabled : UiElement.StateNormal))
                journalPrevBtnEl.SetState(atFirst ? UiElement.StateDisabled : UiElement.StateNormal);
            if (journalNextBtnEl != null && journalNextBtnEl.HasState(atLast ? UiElement.StateDisabled : UiElement.StateNormal))
                journalNextBtnEl.SetState(atLast ? UiElement.StateDisabled : UiElement.StateNormal);
            if (journalLastBtnEl != null && journalLastBtnEl.HasState(UiElement.StateNormal))
                journalLastBtnEl.SetState(UiElement.StateNormal);
        }

        private void SyncPageListPage()
        {
            if (pageListSearchEntryEl != null)
                pageListSearchEntryEl.Text = journalFocusedInput == 8 ? Journal.SearchQuery + "_" : Journal.SearchQuery;
            // Retail keeps Page List Delete text link in StateNormal (#00FF7F); click handler guards on selection.
            if (pageListDeleteBtnEl != null && pageListDeleteBtnEl.HasState(UiElement.StateNormal))
                pageListDeleteBtnEl.SetState(UiElement.StateNormal);
        }

        private void DrawContractsList(UiElement el, UiDrawList list, UiRect clip)
        {
            var font = currentFontResolver?.Invoke(DefaultFontId);
            var sorted = Contracts.GetSortedContracts();
            if (font == null || sorted.Count == 0)
            {
                if (contractScrollEl != null)
                {
                    contractScrollEl.Visible = true;
                    UiElement.SyncVerticalScrollbarThumb(contractScrollEl, 0, 0, 1);
                }
                return;
            }

            const int RowH = 20;
            var visibleRows = Math.Max(1, el.Bounds.Height / RowH);
            var maxScroll = Math.Max(0, sorted.Count - visibleRows);
            contractScrollOffset = Math.Clamp(contractScrollOffset, 0, maxScroll);
            if (contractScrollEl != null)
            {
                contractScrollEl.Visible = true;
                UiElement.SyncVerticalScrollbarThumb(contractScrollEl, contractScrollOffset, maxScroll, visibleRows);
            }

            var y = el.Bounds.Y + 2;
            var statusW = Math.Min(92, Math.Max(48, el.Bounds.Width / 3));
            var nameW = Math.Max(20, el.Bounds.Width - statusW - 10);
            for (var i = contractScrollOffset; i < sorted.Count && y + RowH <= el.Bounds.Bottom; i++)
            {
                var c = sorted[i];
                var rowRect = new UiRect(el.Bounds.X + 2, y, Math.Max(0, el.Bounds.Width - 4), RowH);
                var selected = Contracts.SelectedContractId == c.ContractId;
                if (selected)
                    list.AddSolid(rowRect, new UiColor(72, 62, 34, 215), clip);

                var status = Contracts.FormatStatus(c);
                var nameColor = selected ? new UiColor(255, 240, 175, 255) : UiColor.White;
                var statusColor = c.Stage == 3u
                    ? new UiColor(135, 235, 145, 255)
                    : c.Stage == 1u ? new UiColor(235, 225, 145, 255) : new UiColor(170, 210, 255, 255);
                font.EmitText(list, c.Name, rowRect.X + 3, y + 2, nameW, nameColor, UiColor.Black, clip, oneLine: true);
                font.EmitText(list, status, rowRect.Right - statusW - 2, y + 2, statusW, statusColor, UiColor.Black, clip, horizontalJustification: 3u, oneLine: true);

                var clipped = rowRect.Intersect(clip);
                if (!clipped.IsEmpty)
                    visibleContractRows.Add((clipped, c.ContractId));
                y += RowH;
            }
        }

        private void DrawPageList(UiElement el, UiDrawList list, UiRect clip)
        {
            var font = currentFontResolver?.Invoke(DefaultFontId);
            var nowClock = JournalClockSeconds;
            var pages = Journal.GetFilteredSortedPages(nowClock);
            if (font == null || pages.Count == 0)
            {
                if (pageListScrollEl != null)
                    pageListScrollEl.Visible = false;
                return;
            }

            const int RowH = 20;
            var visibleRows = Math.Max(1, el.Bounds.Height / RowH);
            var maxScroll = Math.Max(0, pages.Count - visibleRows);
            pageListScrollOffset = Math.Clamp(pageListScrollOffset, 0, maxScroll);
            if (pageListScrollEl != null)
            {
                pageListScrollEl.Visible = maxScroll > 0;
                if (maxScroll > 0)
                    UiElement.SyncVerticalScrollbarThumb(pageListScrollEl, pageListScrollOffset, maxScroll);
            }

            var y = el.Bounds.Y + 2;
            const int NumW = 24;
            const int TimerW = 58;
            const int LabelW = 56;
            var titleW = Math.Max(20, el.Bounds.Width - NumW - TimerW - LabelW - 12);
            for (var i = pageListScrollOffset; i < pages.Count && y + RowH <= el.Bounds.Bottom; i++)
            {
                var p = pages[i];
                var rowRect = new UiRect(el.Bounds.X + 2, y, Math.Max(0, el.Bounds.Width - 4), RowH);
                var selected = Journal.SelectedListPageNumber == p.PageNumber;
                if (selected)
                    list.AddSolid(rowRect, new UiColor(72, 62, 34, 215), clip);

                var fg = selected ? new UiColor(255, 240, 175, 255) : UiColor.White;
                var title = string.IsNullOrEmpty(p.Title) ? "(Untitled)" : p.Title;
                var timer = p.FormatTimerStatus(nowClock);
                font.EmitText(list, p.PageNumber.ToString(CultureInfo.InvariantCulture), rowRect.X + 2, y + 2, NumW, fg, UiColor.Black, clip, oneLine: true);
                font.EmitText(list, title, rowRect.X + NumW + 4, y + 2, titleW, fg, UiColor.Black, clip, oneLine: true);
                font.EmitText(list, timer, rowRect.X + NumW + titleW + 6, y + 2, TimerW, new UiColor(185, 215, 245, 255), UiColor.Black, clip, oneLine: true);
                font.EmitText(list, p.Label, rowRect.Right - LabelW - 2, y + 2, LabelW, new UiColor(215, 200, 155, 255), UiColor.Black, clip, horizontalJustification: 3u, oneLine: true);

                var clipped = rowRect.Intersect(clip);
                if (!clipped.IsEmpty)
                    visibleJournalListRows.Add((clipped, p.PageNumber));
                y += RowH;
            }
        }

        private void DrawRadarBlips(UiElement el, UiDrawList list, UiRect clip)
        {
            visibleRadarBlips.Clear();
            var cx = el.Bounds.X + el.Bounds.Width / 2;
            var cy = el.Bounds.Y + el.Bounds.Height / 2;
            if (RadarBlank)
                return;
            var range = MathF.Max(1f, RadarRangeMeters);
            var radius = MathF.Max(10f, Math.Min(el.Bounds.Width, el.Bounds.Height) * 0.5f - 10f);
            var scale = radius / range;
            var maxDistSq = (range - 1f) * (range - 1f);

            for (var i = 0; i < radarBlips.Count; i++)
            {
                var blip = radarBlips[i];
                var distSq = blip.DeltaX * blip.DeltaX + blip.DeltaY * blip.DeltaY;
                if (distSq >= maxDistSq)
                    continue;

                var sx = cx + (int)MathF.Round(blip.DeltaX * scale);
                var sy = cy - (int)MathF.Round(blip.DeltaY * scale);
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
                        list.AddSolid(new UiRect(sx, sy - 1, 1, 1), col, clip);
                        list.AddSolid(new UiRect(sx - 1, sy, 3, 1), col, clip);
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

                if (blip.ObjectId != 0)
                    visibleRadarBlips.Add((sx, sy, blip.ObjectId, blip.Name ?? string.Empty));
            }

            // Retail gmRadarUI::Draw draws the player 5x5 bright-green '+' on top after all blips.
            var playerGreen = new UiColor(0, 255, 0, 255);
            list.AddSolid(new UiRect(cx - 2, cy, 5, 1), playerGreen, clip);
            list.AddSolid(new UiRect(cx, cy - 2, 1, 5), playerGreen, clip);
        }
    }
}
