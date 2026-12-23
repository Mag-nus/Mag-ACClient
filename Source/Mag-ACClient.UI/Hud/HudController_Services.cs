using System;
using System.Collections.Generic;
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

            if (salvageItemsListEl != null)
                salvageItemsListEl.Scrolled = (_, delta) =>
                {
                    var max = Math.Max(0, Salvage.Items.Count - Math.Max(1, salvageItemsListEl.Children.Count));
                    Salvage.ScrollOffset = Math.Clamp(Salvage.ScrollOffset - delta, 0, max);
                };

            BindScrollbarArrows(
                salvageScrollEl,
                () => Salvage.ScrollOffset = Math.Max(0, Salvage.ScrollOffset - 1),
                () =>
                {
                    var visible = Math.Max(1, salvageItemsListEl?.Children.Count ?? 1);
                    Salvage.ScrollOffset = Math.Min(Math.Max(0, Salvage.Items.Count - visible), Salvage.ScrollOffset + 1);
                });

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
                var maxScroll = Math.Max(0, Salvage.Items.Count - salvageItemsListEl.Children.Count);
                Salvage.ScrollOffset = Math.Clamp(Salvage.ScrollOffset, 0, maxScroll);
                for (var i = 0; i < salvageItemsListEl.Children.Count; i++)
                {
                    var slot = salvageItemsListEl.Children[i];
                    var idx = Salvage.ScrollOffset + i;
                    if (idx < Salvage.Items.Count)
                    {
                        var item = Salvage.Items[idx];
                        UiElement.SetItemSlotContent(
                            slot,
                            ResolveIcon(item.Icon),
                            dragAcceptState: SalvageDragState(slot),
                            tooltip: item.Name);
                    }
                    else
                    {
                        UiElement.ResetItemSlotEmpty(slot);
                        var dragState = SalvageDragState(slot);
                        if (dragState != 0u)
                            ShowEmptySlotDragAccept(slot, dragState);
                    }
                }
            }
        }

        private uint SalvageDragState(UiElement slot)
        {
            if (!activeItemDrag.HasValue || activeItemDrag.Value.Source == HudItemDragSource.Salvage || activeItemDrag.Value.Item == null
                || !slot.Visible || !slot.Bounds.Contains(lastMouseX, lastMouseY))
                return 0u;
            return SalvageAccepts?.Invoke(activeItemDrag.Value.Item.ObjectId) != false
                ? UiElement.DragAcceptStateAccept
                : UiElement.DragAcceptStateRefuse;
        }

        private void DrawHouseSummaryList(UiElement el, UiDrawList list, UiRect clip)
        {
            var font = currentFontResolver?.Invoke(DefaultFontId);
            if (font == null)
                return;

            var nowUnix = CurrentUnixSeconds > 0 ? CurrentUnixSeconds : DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var lines = House.BuildSummaryLines(nowUnix);
            var lineH = Math.Max(14, font.LineHeight + 2);
            var maxW = Math.Max(40, el.Bounds.Width - 12);
            var visibleLines = Math.Max(1, (el.Bounds.Height - 8) / lineH);
            var maxScroll = Math.Max(0, lines.Count - visibleLines);
            houseScrollOffset = Math.Clamp(houseScrollOffset, 0, maxScroll);

            var y = el.Bounds.Y + 4;
            for (var i = houseScrollOffset; i < lines.Count && y < el.Bounds.Bottom - 4; i++)
            {
                var text = lines[i];
                if (string.IsNullOrEmpty(text))
                {
                    y += lineH / 2;
                    continue;
                }
                var color = text.StartsWith("Maintenance Status: Payment due", StringComparison.Ordinal)
                    ? new UiColor(255, 130, 110, 255)
                    : text.EndsWith(':')
                        ? new UiColor(245, 220, 145, 255)
                        : UiColor.White;
                font.EmitText(list, text, el.Bounds.X + 6, y, maxW, color, UiColor.Black, clip);
                var h = Math.Max(lineH, font.Measure(text, maxW).Height + 2);
                y += h;
            }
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

            if (slumlordBuyListEl != null)
                slumlordBuyListEl.Scrolled = (_, delta) =>
                {
                    var max = Math.Max(0, Slumlord.BuyStagedItems.Count - Math.Max(1, slumlordBuyListEl.Children.Count));
                    Slumlord.BuyScrollOffset = Math.Clamp(Slumlord.BuyScrollOffset - delta, 0, max);
                };
            if (slumlordMaintListEl != null)
                slumlordMaintListEl.Scrolled = (_, delta) =>
                {
                    var max = Math.Max(0, Slumlord.RentStagedItems.Count - Math.Max(1, slumlordMaintListEl.Children.Count));
                    Slumlord.RentScrollOffset = Math.Clamp(Slumlord.RentScrollOffset - delta, 0, max);
                };

            BindScrollbarArrows(
                slumlordBuyScrollEl,
                () => Slumlord.BuyScrollOffset = Math.Max(0, Slumlord.BuyScrollOffset - 1),
                () => Slumlord.BuyScrollOffset = Math.Min(Math.Max(0, Slumlord.BuyStagedItems.Count - Math.Max(1, slumlordBuyListEl?.Children.Count ?? 1)), Slumlord.BuyScrollOffset + 1));
            BindScrollbarArrows(
                slumlordMaintScrollEl,
                () => Slumlord.RentScrollOffset = Math.Max(0, Slumlord.RentScrollOffset - 1),
                () => Slumlord.RentScrollOffset = Math.Min(Math.Max(0, Slumlord.RentStagedItems.Count - Math.Max(1, slumlordMaintListEl?.Children.Count ?? 1)), Slumlord.RentScrollOffset + 1));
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
                    "Purchasing this house starts a 30-day cooldown before you can purchase another landscape dwelling. Continue?",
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
                var owner = string.IsNullOrWhiteSpace(Slumlord.OwnerName) ? "another player" : Slumlord.OwnerName;
                ShowLocalConfirmation(
                    $"You are about to pay maintenance for {owner}'s house. Continue?",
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

            SyncHorizontalStagedList(slumlordBuyListEl, Slumlord.BuyStagedItems, Slumlord.BuyScrollOffset);
            SyncHorizontalStagedList(slumlordMaintListEl, Slumlord.RentStagedItems, Slumlord.RentScrollOffset);
        }

        private void SyncHorizontalStagedList(UiElement listEl, List<HudItemEntry> items, int scrollOffset)
        {
            if (listEl == null || listEl.Children.Count == 0)
                return;

            var clampedScroll = Math.Clamp(scrollOffset, 0, Math.Max(0, items.Count - listEl.Children.Count));
            for (var i = 0; i < listEl.Children.Count; i++)
            {
                var slot = listEl.Children[i];
                var idx = clampedScroll + i;
                if (idx < items.Count)
                {
                    var item = items[idx];
                    UiElement.SetItemSlotContent(slot, ResolveIcon(item.Icon), tooltip: item.Name);
                }
                else
                    UiElement.ResetItemSlotEmpty(slot);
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

            var frac = 1.0 - Math.Clamp((y - barberShadeScrollEl.Bounds.Y) / (double)barberShadeScrollEl.Bounds.Height, 0.0, 1.0);
            Barber.SetShade(frac);
        }

        private void SyncBarberModal()
        {
            if (barberModalPanel == null)
                return;

            barberModalPanel.Visible = Barber.IsOpen;
            if (!Barber.IsOpen)
                return;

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
                if (left != null)
                    left.Visible = Barber.ShowEyesArrows;
                if (right != null)
                    right.Visible = Barber.ShowEyesArrows;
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
                var thumb = barberShadeScrollEl.FindById(0x00000001u);
                if (thumb != null)
                {
                    var frac = (float)Math.Clamp(1.0 - Barber.ActiveShade, 0.0, 1.0);
                    var travel = Math.Max(0, barberShadeScrollEl.AuthoredHeight - thumb.AuthoredHeight);
                    thumb.AuthoredX = 0;
                    thumb.AuthoredY = (int)MathF.Round(travel * frac);
                }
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
            ShowPanelsDock = true;
            SelectTab(HudPanelTab.MiniGame);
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
                chessBoardGridEl.Clicked = el => HandleChessBoardClick(el, lastMouseX, lastMouseY);
            }

            if (chessResignBtnEl != null)
                chessResignBtnEl.Clicked = _ =>
                {
                    if (!Chess.IsActive)
                        return;
                    ShowLocalConfirmation(
                        "If a game is in progress, resigning will be recorded as your loss. Are you sure you want to resign?",
                        accepted =>
                        {
                            if (!accepted)
                                return;
                            Chess.Resign();
                            MiniGameActive = false;
                            ChessQuitRequested?.Invoke();
                            if (ActiveTab == HudPanelTab.MiniGame)
                                CloseDockOrRestorePrevious();
                        });
                };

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

        private void HandleChessBoardClick(UiElement gridEl, int mouseX, int mouseY)
        {
            if (gridEl == null || gridEl.Bounds.Width <= 0 || gridEl.Bounds.Height <= 0)
                return;

            var col = Math.Clamp((mouseX - gridEl.Bounds.X) * 8 / gridEl.Bounds.Width, 0, 7);
            var row = Math.Clamp((mouseY - gridEl.Bounds.Y) * 8 / gridEl.Bounds.Height, 0, 7);
            var (bx, by) = Chess.ScreenToBoard(col, row);
            if (Chess.ClickSquare(bx, by) is var (fx, fy, tx, ty))
                ChessMoveRequested?.Invoke(fx, fy, tx, ty);
        }

        private void DrawChessBoardGrid(UiElement el, UiDrawList list, UiRect clip)
        {
            var bounds = el.Bounds;
            if (bounds.Width < 16 || bounds.Height < 16)
                return;

            var cellW = bounds.Width / 8f;
            var cellH = bounds.Height / 8f;
            var selColor = new UiColor(255, 224, 64, 240);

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
                        var iconId = HudChessState.GetPieceIconId(piece);
                        if (iconId != 0)
                            list.AddImage(iconId, cellRect, new Vector4(0f, 0f, 1f, 1f), UiColor.White, clip);
                    }

                    if (Chess.SelectedSquare is var (sx, sy) && sx == bx && sy == by)
                    {
                        list.AddSolid(new UiRect(cellRect.X, cellRect.Y, cellRect.Width, 2), selColor, clip);
                        list.AddSolid(new UiRect(cellRect.X, cellRect.Bottom - 2, cellRect.Width, 2), selColor, clip);
                        list.AddSolid(new UiRect(cellRect.X, cellRect.Y, 2, cellRect.Height), selColor, clip);
                        list.AddSolid(new UiRect(cellRect.Right - 2, cellRect.Y, 2, cellRect.Height), selColor, clip);
                    }
                }
        }
    }
}
