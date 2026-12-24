using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using ACE.Entity.Enum;

namespace Mag_ACClient.UI
{
    public sealed partial class HudController
    {
        public void OpenSalvagePanel(uint toolId, string toolName = "Ust")
        {
            if (toolId == 0)
                return;

            Slumlord.Close();
            Salvage.Open(toolId, toolName);
            SyncGroundContainerElements();
        }

        public void CloseSalvagePanel(bool notify = false)
        {
            if (!Salvage.IsOpen)
                return;

            Salvage.Close();
            SyncGroundContainerElements();
            if (notify)
                SalvageClosed?.Invoke();
        }

        public void CloseSlumlordPanel(bool notify = false)
        {
            if (!Slumlord.IsOpen)
                return;

            Slumlord.Close();
            SyncGroundContainerElements();
            if (notify)
                SlumlordClosed?.Invoke();
        }

        public void CloseBarberModal(bool notifyCancelled = false)
        {
            if (!Barber.IsOpen)
                return;

            Barber.Close();
            draggingBarberShade = false;
            barberRotateDir = 0;
            if (barberModalPanel != null)
                barberModalPanel.Visible = false;
            if (notifyCancelled)
                BarberCancelled?.Invoke();
        }

        private void BindSalvageElements(UiElement page)
        {
            salvageItemsListEl = page.FindById(SalvageItemsListId);
            salvageScrollEl = page.FindById(SalvageScrollId);
            salvageBtnEl = page.FindById(SalvageButtonId);
            var closeBtn = page.FindById(SalvageCloseBtnId);

            BindScroll(salvageItemsListEl, salvageScrollEl, Salvage.Scroll);

            if (salvageBtnEl != null)
                salvageBtnEl.Clicked = _ => ExecuteSalvageAction();

            if (closeBtn != null)
                closeBtn.Clicked = _ => CloseSalvagePanel(notify: true);
        }

        private void ExecuteSalvageAction()
        {
            if (!Salvage.CanSalvage)
                return;

            var toolId = Salvage.ToolId;
            var ids = new List<uint>(Salvage.Items.Count);
            for (var i = 0; i < Salvage.Items.Count; i++)
                ids.Add(Salvage.Items[i].ObjectId);

            Salvage.ClearItems();
            SalvageRequested?.Invoke(toolId, ids);
        }

        private void SyncSalvageElements()
        {
            if (salvageBtnEl != null)
            {
                salvageBtnEl.Enabled = Salvage.CanSalvage;
                var state = Salvage.CanSalvage ? UiElement.StateNormal : UiElement.StateDisabled;
                if (salvageBtnEl.HasState(state))
                    salvageBtnEl.SetState(state);
            }

            if (salvageItemsListEl != null && salvageItemsListEl.Children.Count > 0)
            {
                salvageItemsListEl.ScrollItemListSlots(Salvage.Scroll, Salvage.Items.Count);
                salvageScrollEl?.SyncScrollbar(Salvage.Scroll);
                for (var i = 0; i < salvageItemsListEl.Children.Count; i++)
                {
                    var slot = salvageItemsListEl.Children[i];
                    var idx = salvageItemsListEl.ItemListFirstIndex + i;
                    if (idx < Salvage.Items.Count)
                    {
                        var item = Salvage.Items[idx];
                        UiElement.SetItemSlotContent(
                            slot,
                            ResolveIcon(item.Icon),
                            dragAcceptState: StagingDragState(slot, HudItemDragSource.Salvage, SalvageAccepts),
                            tooltip: item.Name);
                    }
                    else
                    {
                        UiElement.ResetItemSlotEmpty(slot);
                        var dragState = StagingDragState(slot, HudItemDragSource.Salvage, SalvageAccepts);
                        if (dragState != 0u)
                            ShowEmptySlotDragAccept(slot, dragState);
                    }
                }
            }
        }

        // retail: the OnItemListDragOver of gmSalvageUI and gmSlumlordUI
        private uint StagingDragState(UiElement slot, HudItemDragSource? own, Func<uint, bool> accepts)
        {
            if (!activeItemDrag.HasValue || activeItemDrag.Value.Source == own || activeItemDrag.Value.Item == null
                || !slot.Visible || !slot.Bounds.Contains(lastMouseX, lastMouseY))
                return 0u;
            return accepts?.Invoke(activeItemDrag.Value.Item.ObjectId) != false
                ? UiElement.DragAcceptStateAccept
                : UiElement.DragAcceptStateRefuse;
        }

        // retail: gmHouseUI::AddHousePanelText, a row of the dat's template per paragraph, as high as its text
        private void SyncHouseText()
        {
            if (houseTextListEl == null)
                return;

            var nowUnix = CurrentUnixSeconds > 0 ? CurrentUnixSeconds : DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var lines = House.BuildSummaryLines(nowUnix);
            if (!lines.SequenceEqual(shownHouseLines))
            {
                shownHouseLines = lines;
                houseTextListEl.Children.Clear();
                foreach (var line in lines)
                {
                    var row = UiElement.FromLayoutElement(LayoutHouse, HouseTextRowId);
                    if (row == null)
                        return;

                    row.Text = line.Text;
                    if (row.FontColors != null && line.ColorIndex < row.FontColors.Count)
                        row.TextColor = row.FontColors[line.ColorIndex];
                    row.LeftEdge = row.TopEdge = row.RightEdge = row.BottomEdge = 0;
                    row.MouseVisible = false;
                    houseTextListEl.AddChild(row);
                }
            }

            var y = 0;
            var lineHeight = 0;
            foreach (var row in houseTextListEl.Children)
            {
                var font = ResolveFontCached(row.FontId);
                if (font == null)
                    return;

                var textHeight = font.Measure(row.Text, row.AuthoredWidth - row.MarginLeft - row.MarginRight).Height;
                row.ResizeAuthored(row.AuthoredWidth, row.MarginTop + textHeight + row.MarginBottom);
                row.AuthoredY = y - houseScroll.Offset;
                y += row.AuthoredHeight;
                lineHeight = font.LineHeight;
            }
            houseScroll.Measure(y, lineHeight, houseTextListEl.AuthoredHeight);
        }

        private void BindSlumlordElements(UiElement page)
        {
            slumlordBuyTabBtn = page.FindById(SlumlordBuyTabId);
            slumlordMaintTabBtn = page.FindById(SlumlordMaintTabId);
            slumlordBuyPageEl = page.FindById(SlumlordBuyPageId);
            slumlordBuyReqEl = page.FindById(SlumlordBuyReqTextId);
            slumlordBuyOwnerEl = page.FindById(SlumlordBuyOwnerId);
            slumlordBuyBtnEl = page.FindById(SlumlordBuyBtnId);
            slumlordBuyListEl = page.FindById(SlumlordBuyListId);
            slumlordBuyScrollEl = page.FindById(SlumlordBuyScrollId);
            slumlordMaintPageEl = page.FindById(SlumlordMaintPageId);
            slumlordMaintReqEl = page.FindById(SlumlordMaintReqTextId);
            slumlordMaintOwnerEl = page.FindById(SlumlordMaintOwnerId);
            slumlordMaintBtnEl = page.FindById(SlumlordMaintBtnId);
            slumlordMaintListEl = page.FindById(SlumlordMaintListId);
            slumlordMaintScrollEl = page.FindById(SlumlordMaintScrollId);
            var closeBtn = page.FindById(SlumlordCloseBtnId);

            if (slumlordBuyTabBtn != null)
                slumlordBuyTabBtn.Clicked = _ => Slumlord.ActiveTab = 0;
            if (slumlordMaintTabBtn != null)
                slumlordMaintTabBtn.Clicked = _ => Slumlord.ActiveTab = 1;
            if (slumlordBuyBtnEl != null)
                slumlordBuyBtnEl.Clicked = _ => ExecuteSlumlordBuy();
            if (slumlordMaintBtnEl != null)
                slumlordMaintBtnEl.Clicked = _ => ExecuteSlumlordRent();
            if (closeBtn != null)
                closeBtn.Clicked = _ => CloseSlumlordPanel(notify: true);

            BindScroll(slumlordBuyListEl, slumlordBuyScrollEl, Slumlord.BuyScroll);
            BindScroll(slumlordMaintListEl, slumlordMaintScrollEl, Slumlord.RentScroll);
        }

        private void ExecuteSlumlordBuy()
        {
            if (!Slumlord.IsBuyEnabled())
                return;

            var slumlordId = Slumlord.SlumlordId;
            var ids = new List<uint>(Slumlord.BuyStagedItems.Count);
            for (var i = 0; i < Slumlord.BuyStagedItems.Count; i++)
                ids.Add(Slumlord.BuyStagedItems[i].ObjectId);

            if (!Slumlord.IsApartment)
            {
                ShowLocalConfirmation(
                    "When you buy a landscape house like this one, you are restricted from buying another for 30 days. Are you sure you want to buy this house?",
                    accepted =>
                    {
                        if (!accepted)
                        {
                            CloseSlumlordPanel();
                            return;
                        }
                        if (!Slumlord.IsOpen || Slumlord.SlumlordId != slumlordId)
                            return;
                        Slumlord.BuyStagedItems.Clear();
                        SlumlordBuyRequested?.Invoke(slumlordId, ids);
                    });
                return;
            }

            Slumlord.BuyStagedItems.Clear();
            SlumlordBuyRequested?.Invoke(slumlordId, ids);
        }

        private void ExecuteSlumlordRent()
        {
            if (!Slumlord.IsRentEnabled())
                return;

            var slumlordId = Slumlord.SlumlordId;
            var ids = new List<uint>(Slumlord.RentStagedItems.Count);
            for (var i = 0; i < Slumlord.RentStagedItems.Count; i++)
                ids.Add(Slumlord.RentStagedItems[i].ObjectId);

            var isProxyRent = Slumlord.OwnerId != 0 && MainPackId != 0 && Slumlord.OwnerId != MainPackId;
            if (isProxyRent)
            {
                ShowLocalConfirmation(
                    "You are paying maintenance on someone else's house. Are you sure you wish to continue?",
                    accepted =>
                    {
                        if (!accepted)
                        {
                            CloseSlumlordPanel();
                            return;
                        }
                        if (!Slumlord.IsOpen || Slumlord.SlumlordId != slumlordId)
                            return;
                        Slumlord.RentStagedItems.Clear();
                        SlumlordRentRequested?.Invoke(slumlordId, ids);
                    });
                return;
            }

            Slumlord.RentStagedItems.Clear();
            SlumlordRentRequested?.Invoke(slumlordId, ids);
        }

        private void SyncSlumlordElements()
        {
            var isBuy = Slumlord.ActiveTab == 0;
            if (slumlordBuyPageEl != null)
                slumlordBuyPageEl.Visible = isBuy;
            if (slumlordMaintPageEl != null)
                slumlordMaintPageEl.Visible = !isBuy;
            SyncButtonSelected(slumlordBuyTabBtn, isBuy);
            SyncButtonSelected(slumlordMaintTabBtn, !isBuy);

            var ownerText = Slumlord.FormatOwnerText();
            if (slumlordBuyOwnerEl != null)
                slumlordBuyOwnerEl.Text = ownerText;
            if (slumlordMaintOwnerEl != null)
                slumlordMaintOwnerEl.Text = ownerText;

            if (slumlordBuyReqEl != null)
                slumlordBuyReqEl.Text = Slumlord.FormatRequirementsText(buyTab: true);
            if (slumlordMaintReqEl != null)
                slumlordMaintReqEl.Text = Slumlord.FormatRequirementsText(buyTab: false);

            var buyEnabled = Slumlord.IsBuyEnabled();
            if (slumlordBuyBtnEl != null)
            {
                slumlordBuyBtnEl.Enabled = buyEnabled;
                var state = buyEnabled ? UiElement.StateNormal : UiElement.StateDisabled;
                if (slumlordBuyBtnEl.HasState(state))
                    slumlordBuyBtnEl.SetState(state);
            }

            var rentEnabled = Slumlord.IsRentEnabled();
            if (slumlordMaintBtnEl != null)
            {
                slumlordMaintBtnEl.Enabled = rentEnabled;
                var state = rentEnabled ? UiElement.StateNormal : UiElement.StateDisabled;
                if (slumlordMaintBtnEl.HasState(state))
                    slumlordMaintBtnEl.SetState(state);
            }

            SyncHorizontalStagedList(slumlordBuyListEl, slumlordBuyScrollEl, Slumlord.BuyStagedItems, Slumlord.BuyScroll);
            SyncHorizontalStagedList(slumlordMaintListEl, slumlordMaintScrollEl, Slumlord.RentStagedItems, Slumlord.RentScroll);
        }

        private void SyncHorizontalStagedList(UiElement listEl, UiElement scrollEl, List<HudItemEntry> items, ScrollState scroll)
        {
            if (listEl == null || listEl.Children.Count == 0)
                return;

            listEl.ScrollItemListSlots(scroll, items.Count);
            scrollEl?.SyncScrollbar(scroll);
            for (var i = 0; i < listEl.Children.Count; i++)
            {
                var slot = listEl.Children[i];
                var idx = listEl.ItemListFirstIndex + i;
                if (idx < items.Count)
                {
                    var item = items[idx];
                    UiElement.SetItemSlotContent(slot, ResolveIcon(item.Icon),
                        dragAcceptState: StagingDragState(slot, null, SlumlordAccepts), tooltip: item.Name);
                }
                else
                {
                    UiElement.ResetItemSlotEmpty(slot);
                    var dragState = StagingDragState(slot, null, SlumlordAccepts);
                    if (dragState != 0u)
                        ShowEmptySlotDragAccept(slot, dragState);
                }
            }
        }

        private void BindBarberModalElements(UiElement modal)
        {
            barberViewportEl = modal.FindById(BarberViewportElementId);
            if (barberViewportEl != null)
                barberViewportEl.CustomDraw = (el, list, clip) => list.AddViewport(BarberViewportElementId, el.Bounds, clip);

            barberRotateCwBtn = modal.FindById(BarberRotateCwId);
            barberRotateCcwBtn = modal.FindById(BarberRotateCcwId);

            uint[] spinnerIds = { BarberHairSpinId, BarberEyesSpinId, BarberNoseSpinId, BarberMouthSpinId, BarberSkinSpinId };
            for (var i = 0; i < spinnerIds.Length; i++)
            {
                var category = i;
                var spinner = modal.FindById(spinnerIds[i]);
                barberSpinners[i] = spinner;
                if (spinner == null)
                    continue;

                spinner.Clicked = _ => Barber.ActiveCategory = category;
                var left = spinner.FindById(BarberSpinLeftId);
                var right = spinner.FindById(BarberSpinRightId);
                if (category == HudBarberState.CategorySkin)
                {
                    barberSkinDefaultY = spinner.AuthoredY;
                    // Retail gmBarberUI keeps Skin spinner arrows visible in their dimmed disabled state (0x1000030A/0x1000030B).
                    if (left != null)
                    {
                        left.Enabled = false;
                        if (left.HasState(UiElement.StateDisabled))
                            left.SetState(UiElement.StateDisabled);
                    }
                    if (right != null)
                    {
                        right.Enabled = false;
                        if (right.HasState(UiElement.StateDisabled))
                            right.SetState(UiElement.StateDisabled);
                    }
                }
                else
                {
                    if (left != null)
                        left.Clicked = _ => Barber.CycleCategory(category, -1);
                    if (right != null)
                        right.Clicked = _ => Barber.CycleCategory(category, 1);
                }
            }

            barberColorWheelEl = modal.FindById(BarberColorWheelId);
            if (barberColorWheelEl != null)
            {
                var shadeDisc = barberColorWheelEl.FindById(BarberShadeDiscId);
                if (shadeDisc != null)
                {
                    shadeDisc.ImageTextureId = 0;
                    shadeDisc.CustomDraw = (el, list, clip) =>
                    {
                        // Retail gmBarberUI::DoGradDisk: Eyes uses unmodified GradientPlug (0x06005DA6); others tint ColorRing (0x06004D45).
                        if (Barber.ActiveCategory == HudBarberState.CategoryEyes)
                        {
                            list.AddImage(BarberGradPlugImg, el.Bounds, new Vector4(0f, 0f, 1f, 1f), UiColor.White, clip);
                            return;
                        }
                        var activeIdx = Barber.ActiveColorIndex;
                        var tint = activeIdx >= 0 ? Barber.GetSwatchColor(activeIdx) : UiColor.White;
                        if (tint.A == 0)
                            tint = UiColor.White;
                        list.AddImage(BarberShadeDiscImg, el.Bounds, new Vector4(0f, 0f, 1f, 1f), tint, clip);
                    };
                }
                for (var i = 0; i < BarberColorSpotIds.Length; i++)
                {
                    var spotIdx = i;
                    var spot = barberColorWheelEl.FindById(BarberColorSpotIds[i]);
                    barberColorSpots[i] = spot;
                    if (spot != null)
                    {
                        spot.ImageTextureId = 0;
                        spot.Clicked = _ => Barber.SelectColorSpot(spotIdx);
                        spot.CustomDraw = (el, list, clip) =>
                        {
                            if (el.Bounds.Width < 10 || el.Bounds.Height < 10)
                                return;
                            // Retail gmBarberUI::DoColorSpots: unused slots draw ColorEmpty (0x06005DA5); active slots draw ColorBullet (0x06004D46) replacing black with swatch color.
                            var color = spotIdx < Barber.ActiveColorCount ? Barber.GetSwatchColor(spotIdx) : UiColor.Transparent;
                            if (color.A == 0)
                            {
                                list.AddImage(BarberSwatchEmptyImg, el.Bounds, new Vector4(0f, 0f, 1f, 1f), UiColor.White, clip);
                                return;
                            }
                            list.AddImage(BarberSwatchOrbImg, el.Bounds, new Vector4(0f, 0f, 1f, 1f), UiColor.White, clip, replaceBlackColor: color);
                        };
                    }
                    barberColorArrows[i] = barberColorWheelEl.FindById(BarberColorArrowIds[i]);
                }
                barberShadeScrollEl = barberColorWheelEl.FindById(BarberShadeScrollId);
            }

            barberOption1Btn = modal.FindById(BarberOption1Id);
            if (barberOption1Btn != null)
                barberOption1Btn.Clicked = _ => Barber.ToggleOption1();
            var opt2 = modal.FindById(BarberOption2Id);
            if (opt2 != null)
                opt2.Visible = false;
            var opt3 = modal.FindById(BarberOption3Id);
            if (opt3 != null)
                opt3.Visible = false;

            barberApplyBtn = modal.FindById(BarberApplyBtnId);
            if (barberApplyBtn != null)
                barberApplyBtn.Clicked = _ =>
                {
                    if (!Barber.IsOpen)
                        return;
                    var finish = Barber.BuildFinishData();
                    CloseBarberModal(notifyCancelled: false);
                    BarberApplied?.Invoke(finish);
                };

            barberCancelBtn = modal.FindById(BarberCancelBtnId);
            if (barberCancelBtn != null)
                barberCancelBtn.Clicked = _ => CloseBarberModal(notifyCancelled: true);
        }

        private void UpdateBarberShadeFromY(int y)
        {
            if (barberShadeScrollEl == null || barberShadeScrollEl.Bounds.Height <= 0)
                return;

            Barber.SetShade(barberShadeScrollEl.VerticalSliderPosition(y));
        }

        // retail: gmBarberUI::Rotate, a second click on the same button stops the turn
        private void ToggleBarberRotation(int direction)
            => barberRotateDir = barberRotateDir == direction ? 0 : direction;

        private void SyncBarberModal()
        {
            if (barberModalPanel == null)
                return;

            barberModalPanel.Visible = Barber.IsOpen;
            if (!Barber.IsOpen)
            {
                barberRotateDir = 0;
                return;
            }

            SyncButtonSelected(barberRotateCwBtn, barberRotateDir == 1);
            SyncButtonSelected(barberRotateCcwBtn, barberRotateDir == -1);

            if (barberSpinners[HudBarberState.CategoryHair] != null)
                barberSpinners[HudBarberState.CategoryHair].Text = Barber.HairLabel;
            if (barberSpinners[HudBarberState.CategoryEyes] != null)
                barberSpinners[HudBarberState.CategoryEyes].Text = Barber.EyesLabel;
            if (barberSpinners[HudBarberState.CategorySkin] != null)
            {
                barberSpinners[HudBarberState.CategorySkin].Text = Barber.SkinLabel;
                if (barberSkinDefaultY >= 0)
                    barberSpinners[HudBarberState.CategorySkin].AuthoredY = Barber.ShowNoseAndMouth ? barberSkinDefaultY : 88;
            }
            if (barberSpinners[HudBarberState.CategoryNose] != null)
                barberSpinners[HudBarberState.CategoryNose].Visible = Barber.ShowNoseAndMouth;
            if (barberSpinners[HudBarberState.CategoryMouth] != null)
                barberSpinners[HudBarberState.CategoryMouth].Visible = Barber.ShowNoseAndMouth;
            if (barberSpinners[HudBarberState.CategoryEyes] is UiElement eyesSpin)
            {
                var left = eyesSpin.FindById(BarberSpinLeftId);
                var right = eyesSpin.FindById(BarberSpinRightId);
                SyncButtonEnabled(left, Barber.ShowEyesArrows);
                SyncButtonEnabled(right, Barber.ShowEyesArrows);
            }

            for (var i = 0; i < barberSpinners.Length; i++)
                if (barberSpinners[i] != null)
                    SyncButtonSelected(barberSpinners[i], Barber.ActiveCategory == i);

            var activeColorCount = Barber.ActiveColorCount;
            var activeColorIdx = Barber.ActiveColorIndex;
            for (var i = 0; i < barberColorSpots.Length; i++)
            {
                if (barberColorSpots[i] != null)
                    barberColorSpots[i].Visible = true;
                if (barberColorArrows[i] != null)
                    barberColorArrows[i].Visible = i < activeColorCount && i == activeColorIdx;
            }

            if (barberShadeScrollEl != null)
            {
                barberShadeScrollEl.Visible = Barber.ShowShadeSlider;
                barberShadeScrollEl.PlaceVerticalSliderThumb(Barber.ActiveShade);
            }

            if (barberOption1Btn != null)
            {
                barberOption1Btn.Visible = Barber.SupportsOption1;
                if (Barber.SupportsOption1)
                {
                    if (!string.IsNullOrEmpty(Barber.Option1Label))
                        barberOption1Btn.Text = Barber.Option1Label;
                    SyncButtonSelected(barberOption1Btn, Barber.Option1);
                }
            }

            // Retail gmBarberUI::InitializePage shifts Apply/Cancel down to y=298 when Option1 is shown so they don't overlap 0x100005C9.
            var actionY = Barber.SupportsOption1 ? 298 : 274;
            if (barberApplyBtn != null && barberApplyBtn.AuthoredY != actionY)
                barberApplyBtn.AuthoredY = actionY;
            if (barberCancelBtn != null && barberCancelBtn.AuthoredY != actionY)
                barberCancelBtn.AuthoredY = actionY;
        }

        public bool BeginChessGame(uint boardId)
        {
            var err = Chess.BeginJoin(boardId);
            if (!string.IsNullOrEmpty(err))
            {
                AddChatMessage(err, null, (ChatMessageType)ChatManager.TransientNoticeChannel);
                return false;
            }

            MiniGameActive = true;
            SelectTab(HudPanelTab.MiniGame);
            ShowPanelsDock = true;
            AddChatMessage(Chess.StatusText, ChatManager.GetChannelColor(ChatMessageType.Broadcast), ChatMessageType.Broadcast);
            return true;
        }

        private void BindMiniGamePanelElements(UiElement page)
        {
            chessPageEl = page;
            chessBoardGridEl = page.FindById(MiniGameBoardGridId);
            chessResignBtnEl = page.FindById(MiniGameResignBtnId);
            chessPassBtnEl = page.FindById(MiniGamePassBtnId);
            chessStalemateBtnEl = page.FindById(MiniGameStalemateBtnId);

            if (chessBoardGridEl != null)
            {
                for (var cur = chessBoardGridEl; cur != null && cur != page; cur = cur.Parent)
                    cur.Visible = true;
                chessBoardGridEl.ClipChildren = true;
                chessBoardGridEl.CustomDraw = DrawChessBoardGrid;
                if (chessBoardGridEl.RowTemplates is { Length: > 0 } squares)
                    chessSelectedSquareImage = UiElement.FromLayoutElement(squares[0].LayoutId, squares[0].ElementId)?.FindById(ChessSquareSelectedId)?.ImageTextureId ?? 0;
                chessBoardGridEl.Clicked = el => HandleChessBoardClick(el, lastMouseX, lastMouseY);
            }

            if (chessResignBtnEl != null)
                chessResignBtnEl.Clicked = _ => AskOnce("resign",
                    "If a game is in progress, resigning will be recorded as your loss. Are you sure you want to resign?",
                    accepted =>
                    {
                        if (!accepted)
                            return;
                        ChessQuitRequested?.Invoke();
                        // retail: without a game the quit is sent and the panel stays
                        if (!Chess.IsActive)
                            return;
                        AddChatMessage(Chess.Resign());
                        CloseMiniGame();
                    }, queue: DialogQueueNone);

            if (chessPassBtnEl != null)
            {
                // Retail gmMiniGameUI::PostInit hides Pass button until needed, but supports click dispatch.
                chessPassBtnEl.Visible = false;
                chessPassBtnEl.Clicked = _ =>
                {
                    if (!Chess.IsActive)
                    {
                        AddChatMessage("You are not currently playing a game.", null, (ChatMessageType)ChatManager.TransientNoticeChannel);
                        return;
                    }
                    ChessPassRequested?.Invoke();
                };
            }

            if (chessStalemateBtnEl != null)
                chessStalemateBtnEl.Clicked = _ =>
                {
                    if (!Chess.IsActive)
                    {
                        AddChatMessage("You are not currently playing a game.", null, (ChatMessageType)ChatManager.TransientNoticeChannel);
                        return;
                    }
                    var offered = Chess.ToggleStalemateOffer();
                    ChessStalemateRequested?.Invoke(offered);
                };
        }

        private void CloseMiniGame()
        {
            MiniGameActive = false;
            if (ActiveTab == HudPanelTab.MiniGame)
                CloseDockOrRestorePrevious();
        }

        public void ApplyChessGameOver(uint boardId, int winner)
        {
            if (boardId != Chess.BoardId)
                return;

            AddChatMessage(Chess.HandleGameOver(boardId, winner));
            // retail: only an aborted game closes the panel and puts out the indicator
            if (winner == -2)
                CloseMiniGame();
        }

        private void HandleChessBoardClick(UiElement gridEl, int mouseX, int mouseY)
        {
            if (gridEl == null || gridEl.Bounds.Width <= 0 || gridEl.Bounds.Height <= 0)
                return;

            var col = Math.Clamp((mouseX - gridEl.Bounds.X) * 8 / gridEl.Bounds.Width, 0, 7);
            var row = Math.Clamp((mouseY - gridEl.Bounds.Y) * 8 / gridEl.Bounds.Height, 0, 7);
            var (bx, by) = Chess.ScreenToBoard(col, row);
            var move = Chess.ClickSquare(bx, by, out var message);
            AddChatMessage(message);
            if (move is var (fx, fy, tx, ty))
                ChessMoveRequested?.Invoke(fx, fy, tx, ty);
        }

        // the square template's selection child
        private const uint ChessSquareSelectedId = 0x10000179u;
        private uint chessSelectedSquareImage;

        private void DrawChessBoardGrid(UiElement el, UiDrawList list, UiRect clip)
        {
            var bounds = el.Bounds;
            if (bounds.Width < 16 || bounds.Height < 16)
                return;

            var cellW = bounds.Width / 8f;
            var cellH = bounds.Height / 8f;

            for (var row = 0; row < 8; row++)
                for (var col = 0; col < 8; col++)
                {
                    var x0 = bounds.X + (int)MathF.Round(col * cellW);
                    var y0 = bounds.Y + (int)MathF.Round(row * cellH);
                    var x1 = bounds.X + (int)MathF.Round((col + 1) * cellW);
                    var y1 = bounds.Y + (int)MathF.Round((row + 1) * cellH);
                    var cellRect = new UiRect(x0, y0, Math.Max(1, x1 - x0), Math.Max(1, y1 - y0));

                    var (bx, by) = Chess.ScreenToBoard(col, row);
                    var piece = Chess.GetPiece(bx, by);
                    if (piece.Kind != HudChessPieceKind.None)
                    {
                        var index = HudChessState.GetPieceImageIndex(piece);
                        if (index >= 0 && index < el.BoardPieceTextures?.Length)
                            list.AddImage(el.BoardPieceTextures[index], cellRect, new Vector4(0f, 0f, 1f, 1f), UiColor.White, clip);
                    }

                    if (chessSelectedSquareImage != 0 && Chess.SelectedSquare is var (sx, sy) && sx == bx && sy == by)
                        list.AddImage(chessSelectedSquareImage, cellRect, new Vector4(0f, 0f, 1f, 1f), UiColor.White, clip);
                }
        }

        public const uint BarberViewportElementId = 0x1000059Bu;

        private const uint MiniGameBoardGridId = 0x10000174u;
        private const uint MiniGameResignBtnId = 0x10000175u;
        private const uint MiniGamePassBtnId = 0x10000176u;
        private const uint MiniGameStalemateBtnId = 0x10000177u;

        private const uint SalvagePageId = 0x1000005Eu;
        private const uint SalvageRootId = 0x10000073u;
        private const uint SalvageItemsListId = 0x10000074u;
        private const uint SalvageScrollId = 0x10000075u;
        private const uint SalvageButtonId = 0x10000076u;
        private const uint SalvageCloseBtnId = 0x10000078u;
        private const uint SlumlordPageId = 0x10000060u;
        private const uint SlumlordRootId = 0x1000008Cu;
        private const uint SlumlordBuyTabId = 0x1000008Eu;
        private const uint SlumlordMaintTabId = 0x1000008Fu;
        private const uint SlumlordBuyPageId = 0x10000090u;
        private const uint SlumlordBuyReqTextId = 0x10000091u;
        private const uint SlumlordBuyOwnerId = 0x10000093u;
        private const uint SlumlordBuyBtnId = 0x10000094u;
        private const uint SlumlordBuyListId = 0x10000095u;
        private const uint SlumlordBuyScrollId = 0x10000096u;
        private const uint SlumlordMaintPageId = 0x10000097u;
        private const uint SlumlordMaintReqTextId = 0x10000098u;
        private const uint SlumlordMaintOwnerId = 0x1000009Au;
        private const uint SlumlordMaintBtnId = 0x1000009Bu;
        private const uint SlumlordMaintListId = 0x1000009Cu;
        private const uint SlumlordMaintScrollId = 0x1000009Du;
        private const uint SlumlordCloseBtnId = 0x1000009Eu;
        private const uint HouseTextRowId = 0x100001E7u;
        private const uint BarberRootId = 0x10000599u;
        private const uint BarberColorWheelId = 0x1000059Cu;
        private const uint BarberHairSpinId = 0x1000059Eu;
        private const uint BarberEyesSpinId = 0x1000059Fu;
        private const uint BarberNoseSpinId = 0x100005A0u;
        private const uint BarberMouthSpinId = 0x100005A1u;
        private const uint BarberSkinSpinId = 0x100005A2u;
        private const uint BarberRotateCwId = 0x100005A4u;
        private const uint BarberRotateCcwId = 0x100005A5u;
        private const uint BarberApplyBtnId = 0x100005A6u;
        private const uint BarberCancelBtnId = 0x100005A7u;
        private const uint BarberOption1Id = 0x100005C9u;
        private const uint BarberOption2Id = 0x100005CAu;
        private const uint BarberOption3Id = 0x100005CBu;
        private const uint BarberSpinLeftId = 0x1000030Au;
        private const uint BarberSpinRightId = 0x1000030Bu;
        private const uint BarberShadeDiscId = 0x1000030Eu;
        private const uint BarberShadeScrollId = 0x10000321u;
        private const uint BarberShadeDiscImg = 0x06004D45u;
        private const uint BarberGradPlugImg = 0x06005DA6u;
        private const uint BarberSwatchOrbImg = 0x06004D46u;
        private const uint BarberSwatchEmptyImg = 0x06005DA5u;

        private static readonly uint[] BarberColorSpotIds =
        {
            0x1000030Fu, 0x10000310u, 0x10000311u, 0x10000312u, 0x10000313u,
            0x10000314u, 0x10000315u, 0x10000316u, 0x10000317u
        };

        private static readonly uint[] BarberColorArrowIds =
        {
            0x10000318u, 0x10000319u, 0x1000031Au, 0x1000031Bu, 0x1000031Cu,
            0x1000031Du, 0x1000031Eu, 0x1000031Fu, 0x10000320u
        };

        private UiElement salvagePage;
        private bool salvageHostedInEnvPanel;
        private UiElement salvageItemsListEl;
        private UiElement salvageScrollEl;
        private UiElement salvageBtnEl;

        private List<HudHouseLine> shownHouseLines = new List<HudHouseLine>();
        private UiElement slumlordPage;
        private bool slumlordHostedInEnvPanel;
        private UiElement slumlordBuyTabBtn;
        private UiElement slumlordMaintTabBtn;
        private UiElement slumlordBuyPageEl;
        private UiElement slumlordBuyReqEl;
        private UiElement slumlordBuyOwnerEl;
        private UiElement slumlordBuyBtnEl;
        private UiElement slumlordBuyListEl;
        private UiElement slumlordBuyScrollEl;
        private UiElement slumlordMaintPageEl;
        private UiElement slumlordMaintReqEl;
        private UiElement slumlordMaintOwnerEl;
        private UiElement slumlordMaintBtnEl;
        private UiElement slumlordMaintListEl;
        private UiElement slumlordMaintScrollEl;
        private UiElement barberModalPanel;
        private UiElement barberViewportEl;
        private UiElement barberColorWheelEl;
        private UiElement barberShadeScrollEl;
        private UiElement barberOption1Btn;
        private UiElement barberApplyBtn;
        private UiElement barberCancelBtn;
        private UiElement barberRotateCwBtn;
        private UiElement barberRotateCcwBtn;
        private readonly UiElement[] barberSpinners = new UiElement[5];
        private readonly UiElement[] barberColorSpots = new UiElement[9];
        private readonly UiElement[] barberColorArrows = new UiElement[9];
        private bool draggingBarberShade;
        private int barberRotateDir;
        private int barberSkinDefaultY = -1;
        private UiElement chessPageEl;
        private UiElement chessBoardGridEl;
        private UiElement chessResignBtnEl;
        private UiElement chessPassBtnEl;
        private UiElement chessStalemateBtnEl;

        public HudSalvageState Salvage { get; } = new HudSalvageState();
        public HudHouseState House { get; } = new HudHouseState();
        public HudSlumlordState Slumlord { get; } = new HudSlumlordState();
        public HudBarberState Barber { get; } = new HudBarberState();
        public HudChessState Chess { get; } = new HudChessState();
        public long CurrentUnixSeconds { get; set; }
        public bool IsBarberViewportActive => Barber.IsOpen && barberViewportEl != null && barberViewportEl.Visible;
        public UiRect BarberViewportRect => IsBarberViewportActive ? barberViewportEl.Bounds : default;

        public Func<uint, bool> SalvageAccepts { get; set; }
        public Func<uint, bool> SlumlordAccepts { get; set; }
        public Action<uint, IReadOnlyList<uint>> SalvageRequested { get; set; }
        public Action SalvageClosed { get; set; }

        public Action<uint, IReadOnlyList<uint>> SlumlordBuyRequested { get; set; }
        public Action<uint, IReadOnlyList<uint>> SlumlordRentRequested { get; set; }
        public Action SlumlordClosed { get; set; }
        public Action<HudBarberFinishData> BarberApplied { get; set; }
        public Action BarberCancelled { get; set; }
        public Action<int, int, int, int> ChessMoveRequested { get; set; }
        public Action ChessPassRequested { get; set; }
        public Action<bool> ChessStalemateRequested { get; set; }
        public Action ChessQuitRequested { get; set; }

        public bool MiniGameActive { get; set; }

        private UiFont ResolveFontCached(uint id)
        {
            if (activeFontResolver != null)
                return activeFontResolver(id);

            if (!fonts.TryGetValue(id, out var font))
                fonts[id] = font = UiFont.LoadFromDat(id, activeGetTextureSize);
            return font;
        }

        private void MountServiceWindows()
        {
            if (salvagePage == null)
            {
                var standaloneSalvage = UiElement.FromLayoutElement(LayoutSalvage, SalvageRootId);
                if (standaloneSalvage != null)
                {
                    salvagePage = standaloneSalvage;
                    standaloneSalvage.Visible = false;
                    standaloneSalvage.ZLevel = 8;
                    standaloneSalvage.Draggable = true;
                    standaloneSalvage.PopulateItemListSlots();
                    BindSalvageElements(standaloneSalvage);
                    root.AddChild(standaloneSalvage);
                }
            }

            if (slumlordPage == null)
            {
                var standaloneSlumlord = UiElement.FromLayoutElement(LayoutSlumlord, SlumlordRootId);
                if (standaloneSlumlord != null)
                {
                    slumlordPage = standaloneSlumlord;
                    standaloneSlumlord.Visible = false;
                    standaloneSlumlord.ZLevel = 8;
                    standaloneSlumlord.Draggable = true;
                    standaloneSlumlord.PopulateItemListSlots();
                    BindSlumlordElements(standaloneSlumlord);
                    root.AddChild(standaloneSlumlord);
                }
            }

            var barber = UiElement.FromLayoutElement(LayoutBarber, BarberRootId);
            if (barber != null)
            {
                barberModalPanel = barber;
                barber.Visible = false;
                barber.LeftEdge = 3;
                barber.TopEdge = 3;
                barber.RightEdge = 3;
                barber.BottomEdge = 3;
                barber.ZLevel = 1;
                barber.ClipChildren = true;
                barber.Draggable = true;
                BindBarberModalElements(barber);
                root.AddChild(barber);
            }
        }

        private bool HandleSalvageListMouseDown(int x, int y)
        {
            // Salvage item list drag-out removal (<ENVP> -> 0x10000496).
            if (Salvage.IsOpen && salvageItemsListEl != null && salvageItemsListEl.Visible && salvageItemsListEl.Bounds.Contains(x, y))
            {
                for (var i = 0; i < salvageItemsListEl.Children.Count; i++)
                {
                    var slot = salvageItemsListEl.Children[i];
                    if (!slot.Bounds.Contains(x, y))
                        continue;
                    var itemIdx = salvageItemsListEl.ItemListFirstIndex + i;
                    if (itemIdx >= 0 && itemIdx < Salvage.Items.Count)
                    {
                        BlurTextInputs();
                        var entry = Salvage.Items[itemIdx];
                        pendingItemDrag = new PendingItemDrag(
                            new HudItemDragPayload(entry, HudItemDragSource.Salvage, 0, itemIdx, EquipMask.None, 0),
                            x,
                            y);
                        return true;
                    }
                }
            }
            return false;
        }

        private bool HandleBarberMouseDown(int x, int y)
        {
            if (barberShadeScrollEl != null && barberShadeScrollEl.Visible && barberShadeScrollEl.Bounds.Contains(x, y))
            {
                draggingBarberShade = true;
                UpdateBarberShadeFromY(y);
                return true;
            }
            if (barberRotateCwBtn != null && barberRotateCwBtn.Visible && barberRotateCwBtn.Bounds.Contains(x, y))
            {
                ToggleBarberRotation(1);
                return true;
            }
            if (barberRotateCcwBtn != null && barberRotateCcwBtn.Visible && barberRotateCcwBtn.Bounds.Contains(x, y))
            {
                ToggleBarberRotation(-1);
                return true;
            }

            var barberHit = barberModalPanel?.HitTest(x, y);
            for (var cur = barberHit; cur != null; cur = cur.Parent)
                if (cur.Clicked != null)
                {
                    if (cur.Enabled && cur.StateId != UiElement.StateDisabled)
                        cur.Clicked(cur);
                    return true;
                }
            return true;
        }

        private bool HandleSalvageListRightClick(int x, int y)
        {
            if (Salvage.IsOpen && salvageItemsListEl != null && salvageItemsListEl.Visible && salvageItemsListEl.Bounds.Contains(x, y))
            {
                for (var i = 0; i < salvageItemsListEl.Children.Count; i++)
                {
                    var slot = salvageItemsListEl.Children[i];
                    if (!slot.Bounds.Contains(x, y))
                        continue;
                    var itemIdx = salvageItemsListEl.ItemListFirstIndex + i;
                    if (itemIdx >= 0 && itemIdx < Salvage.Items.Count)
                    {
                        SelectHudItem(Salvage.Items[itemIdx]);
                        ItemRightClicked?.Invoke(Salvage.Items[itemIdx]);
                    }
                    return true;
                }
            }
            return false;
        }

        private bool HandleSlumlordRightClick(int x, int y)
        {
            if (Slumlord.IsOpen && slumlordPage != null && slumlordPage.Visible && slumlordPage.Bounds.Contains(x, y))
            {
                var listEl = Slumlord.ActiveTab == 0 ? slumlordBuyListEl : slumlordMaintListEl;
                var staged = Slumlord.ActiveStagedItems;
                if (listEl != null && listEl.Visible && listEl.Bounds.Contains(x, y))
                    for (var i = 0; i < listEl.Children.Count; i++)
                    {
                        var slot = listEl.Children[i];
                        if (!slot.Bounds.Contains(x, y))
                            continue;
                        var itemIdx = listEl.ItemListFirstIndex + i;
                        if (itemIdx >= 0 && itemIdx < staged.Count)
                            Slumlord.RemoveStagedItem(staged[itemIdx].ObjectId);
                        return true;
                    }
            }
            return false;
        }
    }
}
