using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using ACE.Entity.Enum;

using Mag_ACClient.Assets;

namespace Mag_ACClient.UI
{
    public sealed partial class CharGenController
    {
        public const uint LayoutCharGenMaster = 0x21000038u;

        private void BindRetailElements()
        {
            retailButtons.Clear();
            retailPages.Clear();
            retailAttrRows.Clear();

            var navBar = root.FindById(TopNavBarId);
            pagesHostEl = root.FindById(PagesHostId);
            foreach (var (pg, btnId, pageElId) in PageMappings)
            {
                var tab = navBar?.FindById(btnId) ?? root.FindById(btnId);
                var pageEl = pagesHostEl?.FindById(pageElId) ?? root.FindById(pageElId);
                retailPages[pg] = (tab, pageEl);
                var captured = pg;
                RegisterRetailButton(tab, () => GoToPage(captured));
            }

            var bottom = root.FindById(BottomBarId);
            backBtnEl = bottom?.FindById(BtnBackId);
            nextBtnEl = bottom?.FindById(BtnNextId);
            finishBtnEl = bottom?.FindById(BtnFinishId);
            helpBtnEl = bottom?.FindById(BtnHelpId);
            exitBtnEl = bottom?.FindById(BtnExitId);
            randomBtnEl = bottom?.FindById(BtnRandomId);
            RegisterRetailButton(backBtnEl, PreviousPage);
            RegisterRetailButton(nextBtnEl, NextPage);
            RegisterRetailButton(finishBtnEl, RequestFinish);
            RegisterRetailButton(helpBtnEl, () => showHelp = !showHelp);
            RegisterRetailButton(exitBtnEl, RequestExitConfirmation);
            RegisterRetailButton(randomBtnEl, RequestRandomize);

            // Page 1 — Heritage.
            if (retailPages.TryGetValue(CharGenPage.Heritage, out var hPair) && hPair.Page != null)
            {
                heritageArtEl = hPair.Page.FindById(HeritageArtId);
                if (heritageArtEl != null)
                    heritageArtEl.MouseVisible = false;
                heritageDescEl = hPair.Page.FindById(HeritageDescId);
                BindScrollbar(heritageDescEl?.FindTextScrollbar(), heritageDescEl?.TextScroll);
                foreach (var (hId, btnId, _, _, _) in HeritageMappings)
                {
                    var btn = hPair.Page.FindById(btnId);
                    if (btn == null)
                        continue;

                    var available = Model.AvailableHeritages.Contains(hId);
                    btn.Visible = available;
                    if (available && string.IsNullOrWhiteSpace(btn.Text) && Model.CharGenTable.HeritageGroups.TryGetValue(hId, out var hg))
                        btn.Text = hg.Name;
                    var capturedId = hId;
                    RegisterRetailButton(btn, () => Model.SetHeritage(capturedId, rng));
                }
            }

            // Page 2 — Profession & Attributes.
            if (retailPages.TryGetValue(CharGenPage.Profession, out var pPair) && pPair.Page != null)
            {
                profArtEl = pPair.Page.FindById(ProfArtId);
                if (profArtEl != null)
                    profArtEl.MouseVisible = false;
                profDescEl = pPair.Page.FindById(ProfDescId);
                profCreditsValEl = pPair.Page.FindById(ProfCreditsContainerId)?.FindById(ProfCreditsValueId);
                profHealthValEl = pPair.Page.FindById(ProfHealthId)?.FindById(ProfStatValueId);
                profStaminaValEl = pPair.Page.FindById(ProfStaminaId)?.FindById(ProfStatValueId);
                profManaValEl = pPair.Page.FindById(ProfManaId)?.FindById(ProfStatValueId);

                foreach (var (tIdx, btnId, _, _) in ProfessionMappings)
                {
                    var btn = pPair.Page.FindById(btnId);
                    var capturedIdx = tIdx;
                    RegisterRetailButton(btn, () => Model.ApplyTemplate(capturedIdx));
                }

                foreach (var (attr, rowId, label) in AttributeRowMappings)
                {
                    var row = pPair.Page.FindById(rowId);
                    if (row == null)
                        continue;

                    var lockBtn = row.FindById(AttrLockId);
                    var labelEl = row.FindById(AttrLabelId);
                    var slider = row.FindById(AttrSliderId);
                    var valEl = row.FindById(AttrValueId);
                    if (labelEl != null)
                        labelEl.Text = label;
                    if (slider != null)
                        slider.Visible = true;
                    var capturedAttr = attr;
                    RegisterRetailButton(lockBtn, () => Model.ToggleLock(capturedAttr));
                    retailAttrRows.Add((attr, row, lockBtn, slider, valEl));
                }
            }

            // Page 3 — Skills.
            if (retailPages.TryGetValue(CharGenPage.Skills, out var sPair) && sPair.Page != null)
            {
                skillsListEl = sPair.Page.FindById(SkillsListId);
                skillsScrollEl = sPair.Page.FindById(SkillsScrollId);
                skillsCreditsValEl = sPair.Page.FindById(SkillsCreditsId)?.FindById(ProfStatValueId);
                skillsInfoTitleEl = sPair.Page.FindById(SkillsInfoTitleId);
                skillsInfoBodyEl = sPair.Page.FindById(SkillsInfoBodyId);
                if (skillsListEl != null)
                {
                    skillsListEl.ClipChildren = true;
                    skillsListEl.PostCustomDraw = DrawRetailSkillsList;
                }
                BindScrollbar(skillsScrollEl, skillScroll);
            }

            // Page 4 — Appearance.
            if (retailPages.TryGetValue(CharGenPage.Appearance, out var aPair) && aPair.Page != null)
            {
                appFemaleBtnEl = aPair.Page.FindById(AppFemaleBtnId);
                appMaleBtnEl = aPair.Page.FindById(AppMaleBtnId);
                appFaceTabEl = aPair.Page.FindById(AppFaceTabId);
                appClothesTabEl = aPair.Page.FindById(AppClothesTabId);
                appHelpTextEl = aPair.Page.FindById(AppHelpTextId);
                BindScrollbar(appHelpTextEl?.FindTextScrollbar(), appHelpTextEl?.TextScroll);
                appFacePanelEl = aPair.Page.FindById(AppFacePanelId);
                appClothesPanelEl = aPair.Page.FindById(AppClothesPanelId);
                appShadeSliderEl = aPair.Page.FindById(AppShadeSliderId);
                appViewportEl = aPair.Page.FindById(AppearanceViewportElementId);
                appRotateCwBtnEl = aPair.Page.FindById(AppRotateCwId);
                appRotateCcwBtnEl = aPair.Page.FindById(AppRotateCcwId);
                appZoomInBtnEl = aPair.Page.FindById(AppZoomInId);
                appZoomOutBtnEl = aPair.Page.FindById(AppZoomOutId);

                RegisterRetailButton(appFemaleBtnEl, () => SelectGenderByIndex(1));
                RegisterRetailButton(appMaleBtnEl, () => SelectGenderByIndex(0));
                RegisterRetailButton(appFaceTabEl, () =>
                {
                    appearanceClothesTab = false;
                    activeAppearanceCategory = AppearanceCategory.Hair;
                    zoomedIn = true;
                    if (Model.HeadgearStyle >= 0)
                    {
                        heldHeadgearStyle = Model.HeadgearStyle;
                        Model.SetHeadgearStyle(-1);
                    }
                });
                RegisterRetailButton(appClothesTabEl, () =>
                {
                    appearanceClothesTab = true;
                    // Retail gmCGAppearancePage selects Headgear (0x100003B5) by default when switching to Clothes tab and restores held headgear.
                    activeAppearanceCategory = AppearanceCategory.Headgear;
                    zoomedIn = false;
                    if (heldHeadgearStyle >= 0 && Model.HeadgearStyle < 0)
                    {
                        Model.SetHeadgearStyle(heldHeadgearStyle);
                        heldHeadgearStyle = -1;
                    }
                });
                RegisterRetailButton(appZoomInBtnEl, () => zoomedIn = true);
                RegisterRetailButton(appZoomOutBtnEl, () => zoomedIn = false);
                // Retail gmCGAppearancePage::Rotate toggles continuous 120 deg/s rotation (+1 CW for 0x10000323, -1 CCW for 0x10000324).
                RegisterRetailButton(appRotateCwBtnEl, () => rotateDirection = rotateDirection == 1 ? 0 : 1);
                RegisterRetailButton(appRotateCcwBtnEl, () => rotateDirection = rotateDirection == -1 ? 0 : -1);

                BindAppearanceSpinner(appFacePanelEl, 0x100003AFu, AppearanceCategory.Hair, () => Model.SetHairStyle(Model.HairStyle - 1), () => Model.SetHairStyle(Model.HairStyle + 1));
                BindAppearanceSpinner(appFacePanelEl, 0x100003B0u, AppearanceCategory.Eyes, () => Model.SetEyesStrip(Model.EyesStrip - 1), () => Model.SetEyesStrip(Model.EyesStrip + 1));
                BindAppearanceSpinner(appFacePanelEl, 0x100003B1u, AppearanceCategory.Nose, () => Model.SetNoseStrip(Model.NoseStrip - 1), () => Model.SetNoseStrip(Model.NoseStrip + 1));
                BindAppearanceSpinner(appFacePanelEl, 0x100003B2u, AppearanceCategory.Mouth, () => Model.SetMouthStrip(Model.MouthStrip - 1), () => Model.SetMouthStrip(Model.MouthStrip + 1));
                // Retail gmCGAppearancePage keeps Skin spinner arrows visible in their dimmed disabled state (0x1000030A/0x1000030B).
                var skinRowEl = appFacePanelEl?.FindById(0x100003B3u);
                if (skinRowEl != null)
                    RegisterRetailButton(skinRowEl, () => activeAppearanceCategory = AppearanceCategory.Skin);

                BindAppearanceSpinner(appClothesPanelEl, 0x100003B5u, AppearanceCategory.Headgear, () => Model.SetHeadgearStyle(Model.HeadgearStyle - 1), () => Model.SetHeadgearStyle(Model.HeadgearStyle + 1));
                BindAppearanceSpinner(appClothesPanelEl, 0x100003B6u, AppearanceCategory.Shirt, () => Model.SetShirtStyle(Model.ShirtStyle - 1), () => Model.SetShirtStyle(Model.ShirtStyle + 1));
                BindAppearanceSpinner(appClothesPanelEl, 0x100003B7u, AppearanceCategory.Trousers, () => Model.SetTrousersStyle(Model.TrousersStyle - 1), () => Model.SetTrousersStyle(Model.TrousersStyle + 1));
                BindAppearanceSpinner(appClothesPanelEl, 0x100003B8u, AppearanceCategory.Footwear, () => Model.SetFootwearStyle(Model.FootwearStyle - 1), () => Model.SetFootwearStyle(Model.FootwearStyle + 1));

                Array.Clear(colorSwatchBtns);
                Array.Clear(colorSwatchArrows);
                var wheel = aPair.Page.FindById(AppColorWheelId);
                if (wheel != null)
                {
                    var shadeDisc = wheel.FindById(AppColorWheelShadeDiscId);
                    if (shadeDisc != null)
                    {
                        shadeDisc.ImageTextureId = 0;
                        shadeDisc.CustomDraw = (el, list, clip) =>
                        {
                            // Retail gmCGAppearancePage::DoGradDisk: Eyes uses unmodified GradientPlug (0x06005DA6); others tint ColorRing (0x06004D45).
                            if (activeAppearanceCategory == AppearanceCategory.Eyes)
                            {
                                list.AddImage(AppColorWheelGradPlugImg, el.Bounds, new Vector4(0f, 0f, 1f, 1f), UiColor.White, clip);
                                return;
                            }
                            var (_, activeIdx) = GetActiveColorWheelRange();
                            var tint = activeIdx >= 0 ? ResolveSwatchColor(activeIdx) : UiColor.White;
                            if (tint.A == 0)
                                tint = UiColor.White;
                            list.AddImage(AppColorWheelShadeDiscImg, el.Bounds, new Vector4(0f, 0f, 1f, 1f), tint, clip);
                        };
                    }
                    for (var i = 0; i < ColorSwatchButtonIds.Length; i++)
                    {
                        var swatchIdx = i;
                        var swatchBtn = wheel.FindById(ColorSwatchButtonIds[i]);
                        colorSwatchBtns[i] = swatchBtn;
                        if (swatchBtn != null)
                        {
                            swatchBtn.ImageTextureId = 0;
                            swatchBtn.CustomDraw = (el, list, clip) => DrawColorSwatchFill(el, swatchIdx, list, clip);
                        }
                        RegisterRetailButton(swatchBtn, () => ApplyColorWheelSwatch(swatchIdx));
                        colorSwatchArrows[i] = wheel.FindById(ColorSwatchArrowIds[i]);
                    }
                }

                if (appViewportEl != null)
                    appViewportEl.CustomDraw = (el, list, clip) =>
                    {
                        if (CurrentPage == CharGenPage.Appearance && !el.Bounds.IsEmpty)
                            list.AddViewport(AppearanceViewportElementId, el.Bounds, clip);
                    };
            }

            // Page 5 — Town.
            if (retailPages.TryGetValue(CharGenPage.Town, out var tPair) && tPair.Page != null)
            {
                townHeaderEl = tPair.Page.FindById(TownHeaderId);
                townDescEl = tPair.Page.FindById(TownDescId);
                foreach (var (areaIdx, pinId, _, _, _) in TownMappings)
                {
                    var pin = tPair.Page.FindById(pinId);
                    var captured = areaIdx;
                    RegisterRetailButton(pin, () => Model.SetStartArea(captured));
                }
            }

            // Page 6 — Summary.
            if (retailPages.TryGetValue(CharGenPage.Summary, out var sumPair) && sumPair.Page != null)
            {
                summaryListEl = sumPair.Page.FindById(SummaryListId);
                summaryScrollEl = sumPair.Page.FindById(SummaryScrollId);
                summaryNameEl = sumPair.Page.FindById(SummaryNameInputId);
                if (summaryNameEl != null)
                {
                    summaryNameEl.MouseVisible = true;
                    summaryNameEl.PostCustomDraw = (el, list, clip) =>
                    {
                        if (!summaryNameFocused || CurrentPage != CharGenPage.Summary)
                            return;
                        var b = el.Bounds;
                        var highlight = new UiColor(235, 198, 108, 220);
                        list.AddSolid(new UiRect(b.X + 2, b.Y + 2, Math.Max(0, b.Width - 4), 1), highlight, clip);
                        list.AddSolid(new UiRect(b.X + 2, b.Bottom - 3, Math.Max(0, b.Width - 4), 1), highlight, clip);
                        list.AddSolid(new UiRect(b.X + 2, b.Y + 2, 1, Math.Max(0, b.Height - 4)), highlight, clip);
                        list.AddSolid(new UiRect(b.Right - 3, b.Y + 2, 1, Math.Max(0, b.Height - 4)), highlight, clip);
                    };
                }
                summaryHowToEl = sumPair.Page.FindById(SummaryHowToId);
                BindScrollbar(summaryHowToEl?.FindTextScrollbar(), summaryHowToEl?.TextScroll);
                summaryViewportEl = sumPair.Page.FindById(SummaryViewportElementId);
                if (summaryListEl != null)
                {
                    summaryListEl.ClipChildren = true;
                    summaryListEl.PostCustomDraw = DrawRetailSummaryList;
                }
                BindScrollbar(summaryScrollEl, summaryScroll);
                if (summaryViewportEl != null)
                    summaryViewportEl.CustomDraw = (el, list, clip) =>
                    {
                        if (CurrentPage == CharGenPage.Summary && !el.Bounds.IsEmpty)
                            list.AddViewport(SummaryViewportElementId, el.Bounds, clip);
                    };
            }
        }

        private void BindAppearanceSpinner(UiElement panel, uint rowId, AppearanceCategory cat, Action onLeft, Action onRight)
        {
            var row = panel?.FindById(rowId);
            if (row == null)
                return;

            RegisterRetailButton(row, () => activeAppearanceCategory = cat);
            RegisterRetailButton(row.FindById(AppSpinnerLeftId), () =>
            {
                activeAppearanceCategory = cat;
                onLeft();
            });
            RegisterRetailButton(row.FindById(AppSpinnerRightId), () =>
            {
                activeAppearanceCategory = cat;
                onRight();
            });
        }

        public void Layout(int width, int height)
        {
            viewportWidth = Math.Max(640, width);
            viewportHeight = Math.Max(480, height);
            root?.Layout(new UiRect(0, 0, viewportWidth, viewportHeight), designWidth, designHeight);
        }

        public void BuildDrawList(UiDrawList list, Func<uint, (int Width, int Height)> getTextureSize, Func<uint, UiFont> fontResolver = null, Func<ItemIconSpec, uint> iconResolver = null)
        {
            list.Clear();
            regions.Clear();
            tooltipRegions.Clear();
            previewViewportRect = default;

            var full = new UiRect(0, 0, viewportWidth, viewportHeight);
            UiFont Resolve(uint id) => ResolveFont(id, getTextureSize, fontResolver);
            currentFontResolver = Resolve;

            if (RetailLayoutsLoaded && root != null)
            {
                SyncRetailTree();
                PositionRetailSliderThumbs();
                root.Layout(full, designWidth, designHeight);
                root.EmitDraws(list, getTextureSize, Resolve, full);
                if (showHelp)
                    DrawHelpOverlay(list, Resolve(DefaultFontId), full);
                var tooltipText = HasActiveModal || showHelp ? null : ActiveTooltipText;
                tooltip.Draw(list, string.IsNullOrEmpty(tooltipText) ? null : root.HitTest(lastMouseX, lastMouseY), tooltipText, lastMouseX, lastMouseY, viewportWidth, viewportHeight, getTextureSize, Resolve, full);
                if (HasActiveModal)
                    dialog.Draw(list, viewportWidth, viewportHeight, getTextureSize, Resolve, full);
                return;
            }

            var font = Resolve(DefaultFontId);
            list.AddSolid(full, new UiColor(14, 16, 22, 255), full);

            var pad = 20;
            var headerH = 54;
            var footerH = 52;
            var contentRect = new UiRect(pad, pad + headerH + 8, viewportWidth - pad * 2, viewportHeight - headerH - footerH - pad * 2 - 16);

            DrawHeader(list, font, new UiRect(pad, pad, viewportWidth - pad * 2, headerH), full);
            DrawBorderedPanel(list, contentRect, new UiColor(22, 24, 34, 245), new UiColor(135, 115, 75, 255), full);

            switch (CurrentPage)
            {
                case CharGenPage.Heritage: DrawHeritagePage(list, font, contentRect); break;
                case CharGenPage.Profession: DrawProfessionPage(list, font, contentRect); break;
                case CharGenPage.Skills: DrawSkillsPage(list, font, contentRect); break;
                case CharGenPage.Appearance: DrawAppearancePage(list, font, contentRect); break;
                case CharGenPage.Town: DrawTownPage(list, font, contentRect); break;
                case CharGenPage.Summary: DrawSummaryPage(list, font, contentRect); break;
            }

            DrawFooter(list, font, new UiRect(pad, viewportHeight - pad - footerH, viewportWidth - pad * 2, footerH), full);
            if (HasActiveModal)
                dialog.Draw(list, viewportWidth, viewportHeight, getTextureSize, Resolve, full);
        }

        private void SyncRetailTree()
        {
            // Retail gmCharGenMainUI::SetProgressState sets 0x10000025..0x1000002A on m_pMasterPage (0x100003D0).
            if (pagesHostEl != null)
            {
                var progressState = CurrentPage switch
                {
                    CharGenPage.Heritage => 0x10000025u,
                    CharGenPage.Profession => 0x10000026u,
                    CharGenPage.Skills => 0x10000027u,
                    CharGenPage.Appearance => 0x10000028u,
                    CharGenPage.Town => 0x10000029u,
                    CharGenPage.Summary => 0x1000002Au,
                    _ => 0x10000025u
                };
                if (pagesHostEl.HasState(progressState) && pagesHostEl.StateId != progressState)
                    pagesHostEl.SetState(progressState);
            }

            foreach (var (pg, pair) in retailPages)
            {
                var skipped = Model.IsOlthoi && (pg == CharGenPage.Profession || pg == CharGenPage.Skills || pg == CharGenPage.Town);
                if (pair.Tab != null)
                {
                    pair.Tab.Visible = !skipped;
                    pair.Tab.SyncButtonState(!skipped, hoveredBtnEl == pair.Tab, pressedBtnEl == pair.Tab, selected: CurrentPage == pg);
                }
                if (pair.Page != null)
                    pair.Page.Visible = CurrentPage == pg;
            }

            backBtnEl?.SyncButtonState(true, hoveredBtnEl == backBtnEl, pressedBtnEl == backBtnEl);
            if (nextBtnEl != null)
            {
                var canNext = CurrentPage != CharGenPage.Summary;
                nextBtnEl.Visible = canNext;
                nextBtnEl.SyncButtonState(canNext, hoveredBtnEl == nextBtnEl, pressedBtnEl == nextBtnEl);
            }
            if (finishBtnEl != null)
            {
                var onSummary = CurrentPage == CharGenPage.Summary;
                finishBtnEl.Visible = onSummary;
                finishBtnEl.SyncButtonState(onSummary, hoveredBtnEl == finishBtnEl, pressedBtnEl == finishBtnEl);
            }
            helpBtnEl?.SyncButtonState(true, hoveredBtnEl == helpBtnEl, pressedBtnEl == helpBtnEl, selected: showHelp);
            exitBtnEl?.SyncButtonState(true, hoveredBtnEl == exitBtnEl, pressedBtnEl == exitBtnEl);
            randomBtnEl?.SyncButtonState(true, hoveredBtnEl == randomBtnEl, pressedBtnEl == randomBtnEl);

            if (CurrentPage == CharGenPage.Heritage)
                SyncRetailHeritagePage();
            else if (CurrentPage == CharGenPage.Profession)
                SyncRetailProfessionPage();
            else if (CurrentPage == CharGenPage.Skills)
                SyncRetailSkillsPage();
            else if (CurrentPage == CharGenPage.Appearance)
                SyncRetailAppearancePage();
            else if (CurrentPage == CharGenPage.Town)
                SyncRetailTownPage();
            else if (CurrentPage == CharGenPage.Summary)
                SyncRetailSummaryPage();
        }

        private void SyncRetailHeritagePage()
        {
            if (!retailPages.TryGetValue(CharGenPage.Heritage, out var hPair) || hPair.Page == null)
                return;

            foreach (var (hId, btnId, artState, bonusSkillsId, loreId) in HeritageMappings)
            {
                var btn = hPair.Page.FindById(btnId);
                var selected = Model.HeritageGroup == hId;
                if (btn != null && btn.Visible)
                {
                    var state = selected ? HeritageBtnSelectedState : HeritageBtnUnselectedState;
                    if (btn.HasState(state) && btn.StateId != state)
                        btn.SetState(state);
                }

                if (selected)
                {
                    if (heritageArtEl != null && heritageArtEl.HasState(artState) && heritageArtEl.StateId != artState)
                        heritageArtEl.SetState(artState);
                    if (heritageDescEl != null && lastHeritageDescId != hId)
                    {
                        lastHeritageDescId = hId;
                        heritageDescEl.TextScroll.Offset = 0;
                        var startHdr = UiElement.ResolveStringTableText(PregameController.PregameStringTableId, StrHeritageStartingSkillsHeader, string.Empty);
                        var startSkills = UiElement.ResolveStringTableText(PregameController.PregameStringTableId, StrHeritageStartingSkills, string.Empty);
                        var bonusHdr = UiElement.ResolveStringTableText(PregameController.PregameStringTableId, StrHeritageBonusSkillsHeader, string.Empty);
                        var bonusSkills = UiElement.ResolveStringTableText(PregameController.PregameStringTableId, bonusSkillsId, string.Empty);
                        var lore = UiElement.ResolveStringTableText(PregameController.PregameStringTableId, loreId, string.Empty);

                        var green = new UiColor(0, 255, 0, 255);
                        var runs = new List<(int Start, int Length, UiColor Color)>();
                        var sb = new System.Text.StringBuilder();
                        if (!string.IsNullOrEmpty(startHdr))
                        {
                            runs.Add((sb.Length, startHdr.Length, green));
                            sb.Append(startHdr);
                        }
                        if (!string.IsNullOrEmpty(startSkills))
                            sb.Append(startSkills);
                        if (!string.IsNullOrEmpty(bonusHdr))
                        {
                            runs.Add((sb.Length, bonusHdr.Length, green));
                            sb.Append(bonusHdr);
                        }
                        if (!string.IsNullOrEmpty(bonusSkills))
                            sb.Append(bonusSkills);
                        if (sb.Length > 0 && !sb.ToString().EndsWith("\n\n\n", StringComparison.Ordinal))
                            sb.Append('\n');
                        if (!string.IsNullOrEmpty(lore))
                            sb.Append(lore);

                        heritageDescEl.Text = sb.ToString();
                        heritageDescEl.TextColorRuns = runs.Count > 0 ? runs : null;
                    }
                }
            }
        }

        private void SyncRetailProfessionPage()
        {
            if (!retailPages.TryGetValue(CharGenPage.Profession, out var pPair) || pPair.Page == null)
                return;

            var hg = Model.CurrentHeritage;
            uint activeDescId = 0;
            foreach (var (tIdx, btnId, artState, descId) in ProfessionMappings)
            {
                var btn = pPair.Page.FindById(btnId);
                var available = hg != null && tIdx < hg.Templates.Count;
                var selected = Model.TemplateIndex == tIdx;
                if (btn != null)
                {
                    btn.Visible = available;
                    if (available && string.IsNullOrWhiteSpace(btn.Text) && !string.IsNullOrWhiteSpace(hg.Templates[tIdx].Name))
                        btn.Text = hg.Templates[tIdx].Name;
                    SyncRadioOrButtonState(btn, available, selected);
                }
                if (selected)
                {
                    activeDescId = descId;
                    if (profArtEl != null && profArtEl.HasState(artState) && profArtEl.StateId != artState)
                        profArtEl.SetState(artState);
                }
            }

            if (profDescEl != null && hg != null && Model.TemplateIndex >= 0 && Model.TemplateIndex < hg.Templates.Count)
            {
                var fallback = $"{hg.Templates[Model.TemplateIndex].Name}\n\nAdjust attributes using the sliders or lock individual attributes to preserve them while rebalancing.";
                profDescEl.Text = activeDescId != 0
                    ? PregameController.GetRetailString(activeDescId, fallback)
                    : fallback;
            }

            if (profCreditsValEl != null)
                profCreditsValEl.Text = Model.RemainingAttributeCredits.ToString();
            // Retail gmCGProfessionPage::UpdateAttributeValues computes Health = (int)(Endurance * 0.5 + 0.5).
            if (profHealthValEl != null)
                profHealthValEl.Text = ((Model.GetAttribute(CharGenAttr.Endurance) + 1) / 2).ToString();
            if (profStaminaValEl != null)
                profStaminaValEl.Text = Model.GetAttribute(CharGenAttr.Endurance).ToString();
            if (profManaValEl != null)
                profManaValEl.Text = Model.GetAttribute(CharGenAttr.Self).ToString();

            foreach (var (attr, _, lockBtn, slider, valEl) in retailAttrRows)
            {
                var locked = Model.IsLocked(attr);
                if (valEl != null)
                {
                    var editing = focusedAttrInput == attr && !locked;
                    valEl.Text = editing ? attrEditor.Text : Model.GetAttribute(attr).ToString();
                    valEl.CaretVisible = editing;
                    valEl.CaretIndex = attrEditor.CaretIndex;
                    var (from, to) = attrEditor.SelectionRange;
                    valEl.SelectionStart = editing && attrEditor.HasSelection ? from : -1;
                    valEl.SelectionEnd = editing && attrEditor.HasSelection ? to : -1;
                }
                // Retail gmCGProfessionPage::SetLock applies 0x10000018/0x10000019 to both lock button and slider.
                var state = locked ? AttrLockLockedState : AttrLockUnlockedState;
                if (lockBtn != null && lockBtn.HasState(state) && lockBtn.StateId != state)
                    lockBtn.SetState(state);
                if (slider != null && slider.HasState(state) && slider.StateId != state)
                    slider.SetState(state);
            }
        }

        private void SyncRetailSkillsPage()
        {
            if (skillsCreditsValEl != null)
                skillsCreditsValEl.Text = Model.RemainingSkillCredits.ToString();

            if (selectedSkillId != 0)
            {
                var level = Model.GetSkillLevel(selectedSkillId);
                if (skillsInfoTitleEl != null)
                    skillsInfoTitleEl.Text = $"{Model.GetSkillName(selectedSkillId)} ({Model.ComputeSkillScore(selectedSkillId)})";
                if (skillsInfoBodyEl != null)
                    skillsInfoBodyEl.Text = BuildSkillInfoBody(selectedSkillId, level);
            }
            else
            {
                if (skillsInfoTitleEl != null)
                    skillsInfoTitleEl.Text = string.Empty;
                if (skillsInfoBodyEl != null)
                    skillsInfoBodyEl.Text = string.Empty;
            }
        }

        private void SyncRetailAppearancePage()
        {
            var genders = Model.GetGenderKeys();
            var isFemale = genders.Count > 1 && Model.Gender == (uint)genders[1];
            if (appFemaleBtnEl != null)
                SyncRadioOrButtonState(appFemaleBtnEl, genders.Count > 1, isFemale);
            if (appMaleBtnEl != null)
                SyncRadioOrButtonState(appMaleBtnEl, genders.Count > 0, !isFemale);

            var canShowClothes = !Model.IsOlthoi && !Model.IsGearKnight;
            if (!canShowClothes)
                appearanceClothesTab = false;
            if (appClothesTabEl != null)
            {
                appClothesTabEl.Visible = canShowClothes;
                SyncRadioOrButtonState(appClothesTabEl, canShowClothes, appearanceClothesTab);
            }
            if (appFaceTabEl != null)
                SyncRadioOrButtonState(appFaceTabEl, true, !appearanceClothesTab);

            if (appFacePanelEl != null)
            {
                appFacePanelEl.Visible = !appearanceClothesTab;
                var hairEl = appFacePanelEl.FindById(0x100003AFu);
                var eyesEl = appFacePanelEl.FindById(0x100003B0u);
                var noseEl = appFacePanelEl.FindById(0x100003B1u);
                var mouthEl = appFacePanelEl.FindById(0x100003B2u);
                var skinEl = appFacePanelEl.FindById(0x100003B3u);
                if (noseEl != null)
                    noseEl.Visible = canShowClothes;
                if (mouthEl != null)
                    mouthEl.Visible = canShowClothes;

                // Retail gmCGAppearancePage::Update relabels Hair/Eyes/Skin, disables Eyes arrows, and shifts Skin Y=90 for Gear Knight/Olthoi.
                if (lastAppearanceHeritageId != Model.HeritageGroup)
                {
                    // retail: gmCGAppearancePage::Update re-rolls the look on switching to Gear Knight and on leaving it
                    if (Model.IsGearKnight || lastAppearanceHeritageId == CharGenModel.HeritageGearKnight)
                    {
                        Model.RandomizePage(CharGenPage.Appearance, rng, clothesTab: false);
                        Model.RandomizePage(CharGenPage.Appearance, rng, clothesTab: true);
                    }
                    lastAppearanceHeritageId = Model.HeritageGroup;
                    if (Model.IsGearKnight)
                    {
                        if (hairEl != null)
                            hairEl.Text = PregameController.GetRetailString(ComputeRetailStringHash("ID_CharGen_GearText_HairButton"), "Head");
                        if (eyesEl != null)
                            eyesEl.Text = PregameController.GetRetailString(ComputeRetailStringHash("ID_CharGen_GearText_EyesButton"), "Core");
                        if (skinEl != null)
                        {
                            skinEl.Text = PregameController.GetRetailString(ComputeRetailStringHash("ID_CharGen_GearText_SkinButton"), "Armor");
                            skinEl.AuthoredY = 90;
                        }
                        zoomedIn = true;
                        appearanceClothesTab = false;
                        activeAppearanceCategory = AppearanceCategory.Hair;
                    }
                    else if (Model.IsOlthoi)
                    {
                        if (hairEl != null)
                            hairEl.Text = PregameController.GetRetailString(ComputeRetailStringHash("ID_CharGen_OlthoiText_HairButton"), "Head");
                        if (eyesEl != null)
                            eyesEl.Text = PregameController.GetRetailString(ComputeRetailStringHash("ID_CharGen_OlthoiText_EyesButton"), "Eyes");
                        if (skinEl != null)
                        {
                            skinEl.Text = PregameController.GetRetailString(ComputeRetailStringHash("ID_CharGen_OlthoiText_SkinButton"), "Carapace");
                            skinEl.AuthoredY = 90;
                        }
                        zoomedIn = true;
                        appearanceClothesTab = false;
                        activeAppearanceCategory = AppearanceCategory.Hair;
                    }
                    else
                    {
                        if (hairEl != null)
                            hairEl.Text = PregameController.GetRetailString(ComputeRetailStringHash("ID_CharGen_HairStyle"), "Hair Style");
                        if (eyesEl != null)
                            eyesEl.Text = PregameController.GetRetailString(ComputeRetailStringHash("ID_CharGen_Eyes"), "Eyes");
                        if (skinEl != null)
                        {
                            skinEl.Text = PregameController.GetRetailString(ComputeRetailStringHash("ID_CharGen_Skin"), "Skin");
                            skinEl.AuthoredY = 180;
                        }
                    }
                }

                SyncAppearanceCategoryRow(appFacePanelEl, 0x100003AFu, AppearanceCategory.Hair, hasSpinner: true);
                SyncAppearanceCategoryRow(appFacePanelEl, 0x100003B0u, AppearanceCategory.Eyes, hasSpinner: canShowClothes);
                SyncAppearanceCategoryRow(appFacePanelEl, 0x100003B1u, AppearanceCategory.Nose, hasSpinner: true);
                SyncAppearanceCategoryRow(appFacePanelEl, 0x100003B2u, AppearanceCategory.Mouth, hasSpinner: true);
                SyncAppearanceCategoryRow(appFacePanelEl, 0x100003B3u, AppearanceCategory.Skin, hasSpinner: false);
            }
            if (appClothesPanelEl != null)
            {
                appClothesPanelEl.Visible = appearanceClothesTab && canShowClothes;
                SyncAppearanceCategoryRow(appClothesPanelEl, 0x100003B5u, AppearanceCategory.Headgear, hasSpinner: true);
                SyncAppearanceCategoryRow(appClothesPanelEl, 0x100003B6u, AppearanceCategory.Shirt, hasSpinner: true);
                SyncAppearanceCategoryRow(appClothesPanelEl, 0x100003B7u, AppearanceCategory.Trousers, hasSpinner: true);
                SyncAppearanceCategoryRow(appClothesPanelEl, 0x100003B8u, AppearanceCategory.Footwear, hasSpinner: true);
            }

            var (swatchCount, activeSwatchIdx) = GetActiveColorWheelRange();
            for (var i = 0; i < colorSwatchBtns.Length; i++)
            {
                if (colorSwatchBtns[i] != null)
                {
                    colorSwatchBtns[i].Visible = true;
                    colorSwatchBtns[i].Enabled = i < swatchCount;
                }
                if (colorSwatchArrows[i] != null)
                    colorSwatchArrows[i].Visible = i < swatchCount && i == activeSwatchIdx;
            }
            if (appShadeSliderEl != null)
                appShadeSliderEl.Visible = activeAppearanceCategory != AppearanceCategory.Eyes;

            // Retail gmCGAppearancePage::ZoomIn/ZoomOut toggle Selected (6) vs Normal (1), never Disabled (13).
            appRotateCwBtnEl?.SyncButtonState(true, hoveredBtnEl == appRotateCwBtnEl, pressedBtnEl == appRotateCwBtnEl, selected: rotateDirection == 1);
            appRotateCcwBtnEl?.SyncButtonState(true, hoveredBtnEl == appRotateCcwBtnEl, pressedBtnEl == appRotateCcwBtnEl, selected: rotateDirection == -1);
            appZoomInBtnEl?.SyncButtonState(true, hoveredBtnEl == appZoomInBtnEl, pressedBtnEl == appZoomInBtnEl, selected: zoomedIn);
            appZoomOutBtnEl?.SyncButtonState(true, hoveredBtnEl == appZoomOutBtnEl, pressedBtnEl == appZoomOutBtnEl, selected: !zoomedIn);
        }

        private void SyncAppearanceCategoryRow(UiElement panel, uint rowId, AppearanceCategory cat, bool hasSpinner)
        {
            var row = panel?.FindById(rowId);
            if (row == null)
                return;

            var wantState = activeAppearanceCategory == cat ? UiElement.StateSelected : UiElement.StateNormal;
            if (row.StateId != wantState)
                row.SetState(wantState);

            var leftBtn = row.FindById(AppSpinnerLeftId);
            var rightBtn = row.FindById(AppSpinnerRightId);
            SyncSpinnerArrow(leftBtn, hasSpinner);
            SyncSpinnerArrow(rightBtn, hasSpinner);
        }

        private void SyncSpinnerArrow(UiElement arrowBtn, bool enabled)
        {
            if (arrowBtn == null)
                return;
            arrowBtn.SyncButtonState(enabled, enabled && hoveredBtnEl == arrowBtn, enabled && pressedBtnEl == arrowBtn);
            if (!enabled && arrowBtn.ImageTextureId == 0 && arrowBtn.HasState(UiElement.StateNormal))
            {
                // Keep dimmed arrow visible when StateDisabled omits an image (e.g., Skin row).
                arrowBtn.SetState(UiElement.StateNormal);
                arrowBtn.Enabled = false;
                arrowBtn.Alpha = 0.35f;
            }
            else if (enabled)
                arrowBtn.Alpha = 1f;
        }

        private void SyncRetailTownPage()
        {
            if (!retailPages.TryGetValue(CharGenPage.Town, out var tPair) || tPair.Page == null)
                return;

            // Retail gmCGTownPage::SetTown keeps all 4 town pins visible and sets states 0x10000034..0x10000037 on gmCGTownPage (0x100003D5).
            foreach (var (areaIdx, pinId, headerState, descStringId, fallbackDesc) in TownMappings)
            {
                var pin = tPair.Page.FindById(pinId);
                var selected = Model.StartArea == areaIdx;
                if (pin != null)
                {
                    pin.Visible = true;
                    pin.SyncButtonState(true, hoveredBtnEl == pin, pressedBtnEl == pin, selected: selected);
                }
                if (selected)
                {
                    if (tPair.Page.HasState(headerState) && tPair.Page.StateId != headerState)
                        tPair.Page.SetState(headerState);
                    if (townHeaderEl != null)
                    {
                        if (townHeaderEl.HasState(headerState) && townHeaderEl.StateId != headerState)
                            townHeaderEl.SetState(headerState);
                        if (string.IsNullOrWhiteSpace(townHeaderEl.Text))
                            townHeaderEl.Text = Model.GetStartAreaName((int)areaIdx);
                    }
                    if (townDescEl != null)
                    {
                        var townText = PregameController.GetRetailString(descStringId, fallbackDesc);
                        var howTo = PregameController.GetRetailString(StrTownHowTo, string.Empty);
                        townDescEl.Text = string.IsNullOrWhiteSpace(howTo) ? townText : $"{townText}\n\n{howTo}";
                    }
                }
            }
        }

        private void SyncRetailSummaryPage()
        {
            if (summaryNameEl != null)
            {
                var placeholder = string.IsNullOrEmpty(Model.Name) && (summaryNamePromptPending || !summaryNameFocused);
                var prompt = PregameController.GetRetailString(ComputeRetailStringHash("ID_CharGen_NamePrompt"), "[ Name ]");
                summaryNameEl.Text = placeholder ? prompt : Model.Name;
                summaryNameEl.CaretVisible = summaryNameFocused && !placeholder;
                var editor = SyncedNameEditor();
                summaryNameEl.CaretIndex = editor.CaretIndex;
                var (selectionFrom, selectionTo) = editor.SelectionRange;
                // Retail selects ID_CharGen_NamePrompt via UIElement_Text selection highlight (inverts RGB over glyph advance span).
                summaryNameEl.TextColor = UiColor.White;
                summaryNameEl.SelectionStart = placeholder ? 0 : editor.HasSelection ? selectionFrom : -1;
                summaryNameEl.SelectionEnd = placeholder ? summaryNameEl.Text.Length : editor.HasSelection ? selectionTo : -1;
            }

            var howToKey = (Model.HeritageGroup << 4) | (Model.Gender & 0xFu);
            if (summaryHowToEl != null && lastSummaryHowToKey != howToKey)
            {
                lastSummaryHowToKey = howToKey;
                summaryHowToEl.TextScroll.Offset = 0;
                if (summaryHowToEl.MarginTop < 8)
                    summaryHowToEl.MarginTop = 8;
                var intro = UiElement.ResolveStringTableText(PregameController.PregameStringTableId, StrSummaryHowTo, "Review your character summary and enter your character's name above, then click FINISH.");
                var namesKey = GetRetailNamingConventionStringKey(Model.HeritageGroup, Model.Gender);
                var namesText = namesKey != null
                    ? UiElement.ResolveStringTableText(PregameController.PregameStringTableId, ComputeRetailStringHash(namesKey), string.Empty)
                    : string.Empty;
                var outro = UiElement.ResolveStringTableText(PregameController.PregameStringTableId, StrSummaryHowToEnd, string.Empty);
                summaryHowToEl.Text = string.Concat(intro, namesText, outro);
            }
        }

        private void DrawRetailSkillsList(UiElement el, UiDrawList list, UiRect clip)
        {
            var font = currentFontResolver?.Invoke(0x40000008u) ?? currentFontResolver?.Invoke(DefaultFontId);
            var lineH = font?.LineHeight ?? 14;
            var sx = el.AuthoredWidth > 0 ? el.Bounds.Width / (float)el.AuthoredWidth : 1f;
            var sy = el.AuthoredHeight > 0 ? el.Bounds.Height / (float)el.AuthoredHeight : 1f;
            int SX(int v) => (int)MathF.Round(v * sx);
            int SY(int v) => Math.Max(1, (int)MathF.Round(v * sy));
            var rowH = SY(SkillRowHeight);
            var rows = BuildGroupedSkillRows();
            skillScroll.Measure(rows.Count * rowH, rowH, el.Bounds.Height);
            skillsScrollEl?.SyncScrollbar(skillScroll);
            var firstRow = skillScroll.Offset / rowH;
            var top = el.Bounds.Y - skillScroll.Offset % rowH;
            var retailGrey = new UiColor(163, 163, 163, 255);

            for (var r = 0; top + r * rowH < el.Bounds.Bottom && firstRow + r < rows.Count; r++)
            {
                var item = rows[firstRow + r];
                var y = top + r * rowH;
                var rowRect = new UiRect(el.Bounds.X, y, el.Bounds.Width, rowH);
                var textY = rowRect.Y + ((rowH >> 1) - (lineH >> 1));
                if (item.IsHeader)
                {
                    list.AddImage(SkillHeaderBgImg, rowRect, new Vector4(0f, 0f, 1f, 1f), UiColor.White, clip);
                    font?.EmitText(list, item.HeaderTitle, rowRect.X + SX(7), textY, SX(175), UiColor.White, null, clip, oneLine: true);
                    font?.EmitText(list, "Skill Level", rowRect.X + SX(232), textY, SX(107), UiColor.White, null, clip, oneLine: true);
                    // Retail gmCGSkillsPage::ShowSkillsText clears the info box when a section header is clicked,
                    // and binds ID_CharGen_*_Tooltip on each skill category header.
                    var hdrClip = rowRect.Intersect(clip);
                    if (!hdrClip.IsEmpty)
                    {
                        regions.Add(new ClickRegion(hdrClip, () => selectedSkillId = 0));
                        var tipKey = item.HeaderTitle switch
                        {
                            "Specialized Skills" => "ID_CharGen_Specialized_Tooltip",
                            "Trained Skills" => "ID_CharGen_Trained_Tooltip",
                            "Useable Untrained Skills" => "ID_CharGen_UseableUntrained_Tooltip",
                            "Unuseable Untrained Skills" => "ID_CharGen_UnuseableUntrained_Tooltip",
                            _ => null
                        };
                        if (tipKey != null)
                        {
                            var tipText = PregameController.GetRetailString(ComputeRetailStringHash(tipKey), item.HeaderTitle);
                            if (!string.IsNullOrEmpty(tipText))
                                tooltipRegions.Add((hdrClip, tipText));
                        }
                    }
                    continue;
                }

                var skillId = item.SkillId;
                var isSelected = selectedSkillId == skillId;
                var rowClip = rowRect.Intersect(clip);
                if (!rowClip.IsEmpty)
                    regions.Add(new ClickRegion(rowClip, () => selectedSkillId = skillId));

                list.AddImage(SkillRowIconImg, new UiRect(rowRect.X, rowRect.Y, SX(26), rowH), new Vector4(0f, 0f, 1f, 1f), UiColor.White, clip);

                var level = Model.GetSkillLevel(skillId);
                var (tCost, sCost) = Model.GetSkillCosts(skillId);
                // Retail selected skill row turns text pure white with no background fill bar; unselected rows stay #A3A3A3 grey.
                var rowColor = isSelected ? UiColor.White : retailGrey;
                font?.EmitText(list, Model.GetSkillName(skillId), rowRect.X + SX(37), textY, SX(200), rowColor, null, clip, oneLine: true);
                font?.EmitText(list, Model.ComputeSkillScore(skillId).ToString(), rowRect.X + SX(255), textY, SX(34), rowColor, null, clip, oneLine: true);

                var upForbidden = (level == SkillAdvancementClass.Trained && sCost >= 999) || (level == SkillAdvancementClass.Untrained && tCost >= 999);
                var specDelta = sCost >= 999 || tCost < 0 ? 0 : Math.Max(0, sCost - tCost);
                var upCost = level == SkillAdvancementClass.Trained ? specDelta : level == SkillAdvancementClass.Untrained && tCost < 999 ? Math.Max(0, tCost) : 0;
                var downCost = level == SkillAdvancementClass.Specialized ? specDelta : level == SkillAdvancementClass.Trained ? Math.Max(0, tCost) : 0;
                var canUp = upCost > 0 && Model.RemainingSkillCredits >= upCost;
                var canDown = downCost > 0;

                if (!upForbidden)
                    font?.EmitText(list, upCost.ToString(), rowRect.X + SX(325), textY, SX(34), retailGrey, null, clip, oneLine: true);
                var upRect = new UiRect(rowRect.X + SX(346), rowRect.Y, SX(30), rowH);
                list.AddImage(canUp ? SkillArrowUpActiveImg : SkillArrowUpDisabledImg, upRect, new Vector4(0f, 0f, 1f, 1f), UiColor.White, clip);
                var upHit = new UiRect(rowRect.X + SX(346), rowRect.Y, SX(27), rowH).Intersect(clip);
                if (canUp && !upHit.IsEmpty)
                    regions.Add(new ClickRegion(upHit, () =>
                    {
                        selectedSkillId = skillId;
                        Model.UpgradeSkill(skillId);
                        UiSoundTriggered?.Invoke(0x2000004Bu, 0x10000001u);
                    }));

                var downRect = new UiRect(rowRect.X + SX(373), rowRect.Y, SX(30), rowH);
                list.AddImage(canDown ? SkillArrowDownActiveImg : SkillArrowDownDisabledImg, downRect, new Vector4(0f, 0f, 1f, 1f), UiColor.White, clip);
                var downHit = downRect.Intersect(clip);
                if (canDown && !downHit.IsEmpty)
                    regions.Add(new ClickRegion(downHit, () =>
                    {
                        selectedSkillId = skillId;
                        Model.DowngradeSkill(skillId);
                        UiSoundTriggered?.Invoke(0x2000004Bu, 0x10000001u);
                    }));
                font?.EmitText(list, downCost.ToString(), rowRect.X + SX(403), textY, SX(34), retailGrey, null, clip, oneLine: true);
            }
        }

        private void DrawRetailSummaryList(UiElement el, UiDrawList list, UiRect clip)
        {
            var font = currentFontResolver?.Invoke(0x40000009u) ?? currentFontResolver?.Invoke(DefaultFontId);
            var lineH = font?.LineHeight ?? 16;
            var sx = el.AuthoredWidth > 0 ? el.Bounds.Width / (float)el.AuthoredWidth : 1f;
            var sy = el.AuthoredHeight > 0 ? el.Bounds.Height / (float)el.AuthoredHeight : 1f;
            int SX(int v) => (int)MathF.Round(v * sx);
            int SY(int v) => Math.Max(1, (int)MathF.Round(v * sy));
            var lines = BuildSummaryLines();
            var rowH = SY(20);
            summaryScroll.Measure(lines.Count * rowH, rowH, el.Bounds.Height);
            summaryScrollEl?.SyncScrollbar(summaryScroll);
            var firstRow = summaryScroll.Offset / rowH;
            var top = el.Bounds.Y - summaryScroll.Offset % rowH;

            for (var r = 0; top + r * rowH < el.Bounds.Bottom && firstRow + r < lines.Count; r++)
            {
                var (header, left, right) = lines[firstRow + r];
                var y = top + r * rowH;
                var rowRect = new UiRect(el.Bounds.X, y, el.Bounds.Width, rowH);
                var textY = rowRect.Y + ((rowH >> 1) - (lineH >> 1));
                if (header)
                {
                    list.AddImage(SkillHeaderBgImg, rowRect, new Vector4(0f, 0f, 1f, 1f), UiColor.White, clip);
                    font?.EmitText(list, left, rowRect.X, textY, SX(250), new UiColor(255, 255, 0, 255), null, clip, horizontalJustification: 1u, oneLine: true);
                }
                else
                {
                    var textColor = string.IsNullOrEmpty(right) ? UiColor.White : new UiColor(163, 163, 163, 255);
                    font?.EmitText(list, left, rowRect.X + SX(7), textY, SX(175), textColor, null, clip, oneLine: true);
                    if (!string.IsNullOrEmpty(right))
                        font?.EmitText(list, right, rowRect.X + SX(150), textY, SX(80), new UiColor(163, 163, 163, 255), null, clip, horizontalJustification: 3u, oneLine: true);
                }
            }
        }

        private void BindScrollbar(UiElement scrollEl, ScrollState scroll)
        {
            if (scrollEl == null)
                return;

            scrollEl.BindScrollbar(scroll);
            var (first, last) = scrollEl.GetScrollbarButtons();
            foreach (var arrow in new[] { first, last })
                if (arrow != null)
                {
                    arrow.MouseVisible = true;
                    retailButtons.Add(arrow);
                }
        }

        private void SyncRadioOrButtonState(UiElement btn, bool enabled, bool selected)
        {
            if (btn.HasState(HeritageBtnSelectedState))
            {
                btn.Enabled = enabled;
                var state = selected ? HeritageBtnSelectedState : HeritageBtnUnselectedState;
                if (btn.StateId != state)
                    btn.SetState(state);
            }
            else
                btn.SyncButtonState(enabled, hoveredBtnEl == btn, pressedBtnEl == btn, selected: selected);
        }

        // Retail gmCGAppearancePage::DoColorSpots: unused slots draw ColorEmpty (0x06005DA5); active slots draw ColorBullet (0x06004D46) replacing 0xFF000000 black pixels with swatch color.
        private void DrawColorSwatchFill(UiElement el, int swatchIdx, UiDrawList list, UiRect clip)
        {
            if (el.Bounds.Width < 10 || el.Bounds.Height < 10)
                return;

            var (swatchCount, _) = GetActiveColorWheelRange();
            var color = swatchIdx < swatchCount ? ResolveSwatchColor(swatchIdx) : UiColor.Transparent;
            if (color.A == 0)
            {
                list.AddImage(AppColorWheelSwatchEmptyImg, el.Bounds, new Vector4(0f, 0f, 1f, 1f), UiColor.White, clip);
                return;
            }
            list.AddImage(AppColorWheelSwatchImg, el.Bounds, new Vector4(0f, 0f, 1f, 1f), UiColor.White, clip, replaceBlackColor: color);
        }

        private void DrawHelpOverlay(UiDrawList list, UiFont font, UiRect full)
        {
            var box = new UiRect(Math.Max(20, (viewportWidth - 520) / 2), Math.Max(60, (viewportHeight - 240) / 2), Math.Min(520, viewportWidth - 40), 220);
            DrawBorderedPanel(list, box, new UiColor(18, 16, 22, 240), new UiColor(168, 145, 92, 255), full);
            font?.EmitText(list, "Character Creation Help", box.X + 14, box.Y + 12, box.Width - 28, new UiColor(245, 220, 150, 255), UiColor.Black, box, oneLine: true);
            var helpText = "Use the top bar or arrows at the bottom to move through Heritage, Profession, Skills, Appearance, Town, and Summary.\n\nOn Appearance, drag the 3D character or hold the rotate arrows to spin, and use the Color Wheel & shade slider to tint hair, eyes, skin, and clothing.\n\nClick Help or press Escape to close this panel.";
            font?.EmitText(list, helpText, box.X + 14, box.Y + 40, box.Width - 28, UiColor.White, UiColor.Black, new UiRect(box.X + 14, box.Y + 40, box.Width - 28, box.Height - 54), oneLine: false);
        }

        // --- Headless / Fallback rendering when retail DATs are unavailable ---

        private void DrawHeader(UiDrawList list, UiFont font, UiRect rect, UiRect clip)
        {
            DrawBorderedPanel(list, rect, new UiColor(26, 24, 34, 250), new UiColor(150, 128, 82, 255), clip);
            font?.EmitText(list, "Character Creation", rect.X + 14, rect.Y + 8, 220, new UiColor(245, 220, 150, 255), null, rect, oneLine: true);

            var pages = new[]
            {
                (CharGenPage.Heritage, "1. Heritage"),
                (CharGenPage.Profession, "2. Profession"),
                (CharGenPage.Skills, "3. Skills"),
                (CharGenPage.Appearance, "4. Appearance"),
                (CharGenPage.Town, "5. Town"),
                (CharGenPage.Summary, "6. Summary")
            };

            var tabX = rect.X + 200;
            var tabW = Math.Max(80, (rect.Width - 216) / pages.Length);
            for (var i = 0; i < pages.Length; i++)
            {
                var (pg, label) = pages[i];
                var skipped = Model.IsOlthoi && (pg == CharGenPage.Profession || pg == CharGenPage.Skills || pg == CharGenPage.Town);
                var tabRect = new UiRect(tabX + i * tabW, rect.Y + 10, tabW - 6, rect.Height - 20);
                var active = CurrentPage == pg;
                var bg = active ? new UiColor(95, 76, 44, 255) : skipped ? new UiColor(24, 24, 30, 180) : new UiColor(38, 40, 54, 235);
                var fg = skipped ? new UiColor(100, 100, 105, 255) : active ? new UiColor(255, 240, 185, 255) : new UiColor(215, 215, 215, 255);
                DrawButton(list, font, tabRect, label, bg, fg, skipped ? null : () => GoToPage(pg), clip);
            }
        }

        private void DrawFooter(UiDrawList list, UiFont font, UiRect rect, UiRect clip)
        {
            DrawBorderedPanel(list, rect, new UiColor(26, 24, 34, 250), new UiColor(150, 128, 82, 255), clip);

            var btnY = rect.Y + 10;
            var btnH = rect.Height - 20;
            DrawButton(list, font, new UiRect(rect.X + 12, btnY, 96, btnH), "Exit", new UiColor(95, 42, 42, 255), UiColor.White, RequestExitConfirmation, clip);
            DrawButton(list, font, new UiRect(rect.X + 120, btnY, 110, btnH), "Random", new UiColor(55, 65, 92, 255), UiColor.White, RequestRandomize, clip);

            var backLabel = CurrentPage == CharGenPage.Heritage ? "< Exit" : "< Back";
            DrawButton(list, font, new UiRect(rect.Right - 228, btnY, 102, btnH), backLabel, new UiColor(55, 62, 82, 255), UiColor.White, PreviousPage, clip);

            if (CurrentPage == CharGenPage.Summary)
                DrawButton(list, font, new UiRect(rect.Right - 114, btnY, 102, btnH), "Finish", new UiColor(46, 108, 62, 255), UiColor.White, RequestFinish, clip);
            else
                DrawButton(list, font, new UiRect(rect.Right - 114, btnY, 102, btnH), "Next >", new UiColor(72, 92, 54, 255), UiColor.White, NextPage, clip);
        }

        private void DrawHeritagePage(UiDrawList list, UiFont font, UiRect area)
        {
            font?.EmitText(list, "Choose Heritage & Gender", area.X + 16, area.Y + 14, area.Width - 32, new UiColor(245, 220, 150, 255), null, area, oneLine: true);
            var cols = 3;
            var cardW = Math.Max(150, (area.Width - 48) / cols);
            var cardH = 38;
            var y0 = area.Y + 48;
            for (var i = 0; i < Model.AvailableHeritages.Count; i++)
            {
                var hId = Model.AvailableHeritages[i];
                var hg = Model.CharGenTable.HeritageGroups[hId];
                var card = new UiRect(area.X + 16 + (i % cols) * (cardW + 8), y0 + (i / cols) * (cardH + 8), cardW, cardH);
                var selected = Model.HeritageGroup == hId;
                DrawButton(list, font, card, hg.Name, selected ? new UiColor(102, 80, 44, 255) : new UiColor(36, 38, 52, 240), selected ? new UiColor(255, 242, 190, 255) : UiColor.White, () => Model.SetHeritage(hId), area);
            }
        }

        private void DrawProfessionPage(UiDrawList list, UiFont font, UiRect area)
        {
            var leftW = Math.Min(250, area.Width / 3);
            font?.EmitText(list, "Profession Template", area.X + 16, area.Y + 14, leftW, new UiColor(245, 220, 150, 255), null, area, oneLine: true);
            var hg = Model.CurrentHeritage;
            if (hg != null)
                for (var i = 0; i < hg.Templates.Count; i++)
                {
                    var idx = i;
                    var t = hg.Templates[i];
                    var selected = Model.TemplateIndex == i;
                    DrawButton(list, font, new UiRect(area.X + 16, area.Y + 46 + i * 38, leftW - 16, 32), string.IsNullOrWhiteSpace(t.Name) ? $"Template {i}" : t.Name, selected ? new UiColor(102, 80, 44, 255) : new UiColor(36, 38, 52, 240), UiColor.White, () => Model.ApplyTemplate(idx), area);
                }

            var rightX = area.X + leftW + 24;
            var rightW = area.Right - rightX - 16;
            font?.EmitText(list, $"Attributes (Remaining Credits: {Model.RemainingAttributeCredits} / {Model.TotalAttributeCredits})", rightX, area.Y + 14, rightW, new UiColor(245, 220, 150, 255), null, area, oneLine: true);
            for (var i = 0; i < CharGenModel.BalanceOrder.Length; i++)
            {
                var attr = CharGenModel.BalanceOrder[i];
                var rowY = area.Y + 54 + i * 44;
                var val = Model.GetAttribute(attr);
                var locked = Model.IsLocked(attr);
                font?.EmitText(list, attr.ToString(), rightX, rowY + 6, 115, UiColor.White, null, area, oneLine: true);
                DrawButton(list, font, new UiRect(rightX + 120, rowY, 28, 30), "-", new UiColor(55, 48, 58, 255), UiColor.White, () => Model.SetAttribute(attr, val - 1), area);
                DrawButton(list, font, new UiRect(rightX + 154, rowY, 28, 30), "+", new UiColor(46, 72, 56, 255), UiColor.White, () => Model.SetAttribute(attr, val + 1), area);
                DrawButton(list, font, new UiRect(rightX + 190, rowY, 64, 30), locked ? "Locked" : "Lock", locked ? new UiColor(120, 82, 40, 255) : new UiColor(42, 46, 62, 255), UiColor.White, () => Model.ToggleLock(attr), area);
            }
        }

        private void DrawSkillsPage(UiDrawList list, UiFont font, UiRect area)
        {
            font?.EmitText(list, $"Skills — Remaining Credits: {Model.RemainingSkillCredits} / {Model.TotalSkillCredits}", area.X + 16, area.Y + 14, area.Width - 180, new UiColor(245, 220, 150, 255), null, area, oneLine: true);
            var avail = Model.GetAvailableSkills();
            var listRect = new UiRect(area.X + 16, area.Y + 46, area.Width - 32, area.Height - 62);
            var rowH = 30;
            skillScroll.Measure(avail.Count * rowH, rowH, listRect.Height);
            var top = listRect.Y - skillScroll.Offset % rowH;
            for (var r = 0; top + r * rowH < listRect.Bottom && skillScroll.Offset / rowH + r < avail.Count; r++)
            {
                var skillId = avail[skillScroll.Offset / rowH + r];
                var rowRect = new UiRect(listRect.X, top + r * rowH, listRect.Width - 34, rowH - 2);
                list.AddSolid(rowRect, new UiColor(28, 30, 40, 220), listRect);
                font?.EmitText(list, Model.GetSkillName(skillId), rowRect.X + 8, rowRect.Y + 6, 220, UiColor.White, null, rowRect, oneLine: true);
                DrawButton(list, font, new UiRect(rowRect.Right - 66, rowRect.Y + 2, 28, rowRect.Height - 4), "-", new UiColor(72, 46, 46, 255), UiColor.White, () => Model.DowngradeSkill(skillId), listRect);
                DrawButton(list, font, new UiRect(rowRect.Right - 32, rowRect.Y + 2, 28, rowRect.Height - 4), "+", new UiColor(46, 76, 52, 255), UiColor.White, () => Model.UpgradeSkill(skillId), listRect);
            }
        }

        private void DrawAppearancePage(UiDrawList list, UiFont font, UiRect area)
        {
            var controlsW = Math.Min(380, area.Width / 2);
            var previewX = area.X + controlsW + 24;
            var previewW = Math.Max(180, area.Right - previewX - 16);
            previewViewportRect = new UiRect(previewX, area.Y + 46, previewW, Math.Max(180, area.Height - 98));
            DrawBorderedPanel(list, previewViewportRect, new UiColor(16, 18, 26, 255), new UiColor(135, 115, 75, 255), area);
        }

        private void DrawTownPage(UiDrawList list, UiFont font, UiRect area)
        {
            var towns = Model.GetAvailableStartAreas();
            for (var i = 0; i < towns.Count; i++)
            {
                var townIdx = towns[i];
                var selected = Model.StartArea == (uint)townIdx;
                DrawButton(list, font, new UiRect(area.X + 24, area.Y + 52 + i * 42, 260, 34), Model.GetStartAreaName(townIdx), selected ? new UiColor(102, 80, 44, 255) : new UiColor(36, 38, 52, 240), UiColor.White, () => Model.SetStartArea((uint)townIdx), area);
            }
        }

        private void DrawSummaryPage(UiDrawList list, UiFont font, UiRect area)
        {
            var leftW = Math.Min(420, (area.Width * 55) / 100);
            var previewX = area.X + leftW + 24;
            var previewW = Math.Max(180, area.Right - previewX - 16);
            previewViewportRect = new UiRect(previewX, area.Y + 46, previewW, Math.Max(180, area.Height - 66));
            DrawBorderedPanel(list, previewViewportRect, new UiColor(16, 18, 26, 255), new UiColor(135, 115, 75, 255), area);
            var nameBox = new UiRect(area.X + 16, area.Y + 44, leftW - 16, 30);
            DrawBorderedPanel(list, nameBox, new UiColor(10, 12, 18, 255), new UiColor(165, 145, 95, 255), area);
            font?.EmitText(list, Model.Name + "_", nameBox.X + 8, nameBox.Y + 6, nameBox.Width - 16, UiColor.White, null, nameBox, oneLine: true);
        }

        private void DrawButton(UiDrawList list, UiFont font, UiRect rect, string label, UiColor bg, UiColor fg, Action onClick, UiRect clip)
        {
            var clipped = rect.Intersect(clip);
            if (clipped.IsEmpty)
                return;

            DrawBorderedPanel(list, rect, bg, new UiColor(140, 122, 82, 230), clip);
            font?.EmitText(list, label, rect.X + 4, rect.Y + Math.Max(2, (rect.Height - (font.LineHeight)) / 2), Math.Max(0, rect.Width - 8), fg, null, clipped, horizontalJustification: 1u, oneLine: true);
            if (onClick != null)
                regions.Add(new ClickRegion(clipped, onClick));
        }

        private static void DrawBorderedPanel(UiDrawList list, UiRect rect, UiColor bg, UiColor border, UiRect clip)
        {
            list.AddSolid(rect, bg, clip);
            if (rect.Width < 2 || rect.Height < 2)
                return;

            list.AddSolid(new UiRect(rect.X, rect.Y, rect.Width, 1), border, clip);
            list.AddSolid(new UiRect(rect.X, rect.Bottom - 1, rect.Width, 1), border, clip);
            list.AddSolid(new UiRect(rect.X, rect.Y, 1, rect.Height), border, clip);
            list.AddSolid(new UiRect(rect.Right - 1, rect.Y, 1, rect.Height), border, clip);
        }

        private UiFont ResolveFont(uint id, Func<uint, (int Width, int Height)> getTextureSize, Func<uint, UiFont> fontResolver)
        {
            if (fontResolver != null)
                return fontResolver(id);

            if (!fonts.TryGetValue(id, out var font))
                fonts[id] = font = UiFont.LoadFromDat(id, getTextureSize);
            return font;
        }
    }
}
