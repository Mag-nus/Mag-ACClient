using System;
using System.Collections.Generic;
using System.Numerics;

using ACE.Entity.Enum;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Assets;

namespace Mag_ACClient.UI
{
    /// <summary>
    /// Pure renderer-agnostic state describing the live 3D Character Creation preview turntable.
    /// </summary>
    public readonly record struct CharacterPreviewState(
        bool Visible,
        UiRect Viewport,
        uint SetupId,
        uint BackgroundSetupId,
        int AppearanceVersion,
        AppearanceSpec Appearance,
        float HeadingDegrees,
        Vector3 CameraPosition,
        bool IsOlthoi,
        uint InlineElementId = 0,
        uint MotionTableId = 0);

    /// <summary>
    /// 6-page End-of-Retail Character Creation wizard (Heritage, Profession, Skills, Appearance, Town, Summary)
    /// with Olthoi page-skipping, confirmation dialogs, and 3D turntable preview state.
    /// </summary>
    public sealed class CharGenController : IUiScreen
    {
        public const uint LayoutCharGenMaster = 0x21000038u;
        public const uint DefaultFontId = 0x40000000u;
        public const float InitialHeadingDegrees = 180f;

        private enum ModalKind
        {
            None = 0,
            ConfirmExit = 1,
            ConfirmRandomize = 2,
            ConfirmUnspentCredits = 3,
            Error = 4,
            Wait = 5
        }

        private readonly record struct ClickRegion(UiRect Rect, Action OnClick);

        private readonly Dictionary<uint, UiFont> fonts = new Dictionary<uint, UiFont>();
        private readonly List<ClickRegion> regions = new List<ClickRegion>();
        private readonly Random rng;
        private readonly uint targetSlot;

        private int viewportWidth = 1024;
        private int viewportHeight = 768;
        private int skillScrollOffset;
        private bool appearanceClothesTab;
        private bool zoomedIn;
        private float headingDegrees = InitialHeadingDegrees;
        private bool draggingTurntable;
        private int dragStartX;
        private float dragStartHeading;
        private UiRect previewViewportRect;

        private ModalKind activeModal = ModalKind.None;
        private string modalTitle = string.Empty;
        private string modalMessage = string.Empty;
        private UiRect modalOkRect;
        private UiRect modalCancelRect;

        public CharGenModel Model { get; }
        public bool RetailLayoutsLoaded => false;
        public CharGenPage CurrentPage { get; private set; } = CharGenPage.Heritage;
        public bool HasActiveModal => activeModal != ModalKind.None;
        public bool IsZoomedIn => zoomedIn;
        public float HeadingDegrees => headingDegrees;

        public Action<CharacterGenerationResult> CreateSubmitted { get; set; }
        public Action ExitConfirmed { get; set; }
        public Action<uint, uint> UiSoundTriggered { get; set; }

        public CharGenController(CharGenModel model, uint targetSlot = 0, Random rng = null)
        {
            Model = model ?? throw new ArgumentNullException(nameof(model));
            this.targetSlot = targetSlot;
            this.rng = rng ?? Random.Shared;
        }

        public void ShowError(string title, string message)
        {
            activeModal = ModalKind.Error;
            modalTitle = string.IsNullOrWhiteSpace(title) ? "Character Creation Error" : title;
            modalMessage = string.IsNullOrWhiteSpace(message) ? "Could not create character." : message;
        }

        public void ShowWait(string message)
        {
            activeModal = ModalKind.Wait;
            modalTitle = "Please Wait";
            modalMessage = string.IsNullOrWhiteSpace(message) ? "Creating character..." : message;
        }

        public void DismissModal()
        {
            activeModal = ModalKind.None;
            modalTitle = string.Empty;
            modalMessage = string.Empty;
        }

        public void NextPage()
        {
            if (Model.IsOlthoi)
            {
                if (CurrentPage == CharGenPage.Heritage)
                    CurrentPage = CharGenPage.Appearance;
                else if (CurrentPage == CharGenPage.Appearance)
                    CurrentPage = CharGenPage.Summary;
                return;
            }

            if (CurrentPage < CharGenPage.Summary)
                CurrentPage++;
            if (CurrentPage == CharGenPage.Summary)
                Model.FitTemplateToCharacter();
        }

        public void PreviousPage()
        {
            if (CurrentPage == CharGenPage.Heritage)
            {
                activeModal = ModalKind.ConfirmExit;
                modalTitle = "Exit Character Creation";
                modalMessage = "Are you sure you want to exit character creation?";
                return;
            }

            if (Model.IsOlthoi)
            {
                if (CurrentPage == CharGenPage.Summary)
                    CurrentPage = CharGenPage.Appearance;
                else if (CurrentPage == CharGenPage.Appearance)
                    CurrentPage = CharGenPage.Heritage;
                return;
            }

            CurrentPage--;
        }

        public void GoToPage(CharGenPage page)
        {
            if (Model.IsOlthoi && (page == CharGenPage.Profession || page == CharGenPage.Skills || page == CharGenPage.Town))
                return;

            CurrentPage = page;
            if (page == CharGenPage.Summary)
                Model.FitTemplateToCharacter();
        }

        public void RequestRandomize()
        {
            if (CurrentPage == CharGenPage.Summary)
            {
                activeModal = ModalKind.ConfirmRandomize;
                modalTitle = "Randomize Character";
                modalMessage = "Randomizing your character will reset all customizations. Continue?";
                return;
            }

            Model.RandomizePage(CurrentPage, rng);
        }

        public void RequestFinish()
        {
            var formatted = CharGenModel.FormatName(Model.Name);
            if (string.IsNullOrEmpty(formatted))
            {
                ShowError("Name Required", "Please enter a valid character name before finishing.");
                return;
            }

            Model.TrySetName(formatted);
            if (!Model.IsOlthoi && (Model.RemainingAttributeCredits > 0 || Model.RemainingSkillCredits > 0))
            {
                activeModal = ModalKind.ConfirmUnspentCredits;
                modalTitle = "Unspent Credits";
                modalMessage = $"You have {Model.RemainingAttributeCredits} attribute and {Model.RemainingSkillCredits} skill credits left. Continue anyway?";
                return;
            }

            SubmitCreation();
        }

        private void SubmitCreation()
        {
            var result = Model.BuildResult(targetSlot);
            ShowWait("Creating character...");
            CreateSubmitted?.Invoke(result);
        }

        /// <summary>
        /// Retail EoR camera position for the current heritage and face/body framing.
        /// </summary>
        public static Vector3 GetPreviewCameraPosition(uint heritageGroup, bool faceZoom) => (heritageGroup, faceZoom) switch
        {
            (CharGenModel.HeritageOlthoi, true) => new Vector3(0f, -1.85f, 1.85f),
            (CharGenModel.HeritageOlthoiAcid, true) => new Vector3(0f, -3.05f, 2.75f),
            (CharGenModel.HeritageTumerok, true) => new Vector3(0f, -0.85f, 1.65f),
            (_, true) => new Vector3(0f, -0.55f, 1.65f),
            (CharGenModel.HeritageOlthoi, false) => new Vector3(0f, -3.8f, 1.15f),
            (CharGenModel.HeritageOlthoiAcid, false) => new Vector3(0f, -5.7f, 1.65f),
            _ => new Vector3(0f, -2.5f, 0.95f)
        };

        public CharacterPreviewState GetPreviewState()
        {
            var showPreview = !HasActiveModal && (CurrentPage == CharGenPage.Appearance || CurrentPage == CharGenPage.Summary) && previewViewportRect.Width > 0 && previewViewportRect.Height > 0;
            if (!showPreview)
                return default;

            var (setupId, bgSetupId, spec) = Model.BuildAppearanceSpec();
            var faceZoom = CurrentPage == CharGenPage.Appearance && zoomedIn;
            return new CharacterPreviewState(
                Visible: true,
                Viewport: previewViewportRect,
                SetupId: setupId,
                BackgroundSetupId: bgSetupId,
                AppearanceVersion: Model.AppearanceVersion,
                Appearance: spec,
                HeadingDegrees: headingDegrees,
                CameraPosition: GetPreviewCameraPosition(Model.HeritageGroup, faceZoom),
                IsOlthoi: Model.IsOlthoi);
        }

        public void Layout(int width, int height)
        {
            viewportWidth = Math.Max(640, width);
            viewportHeight = Math.Max(480, height);
        }

        public void BuildDrawList(UiDrawList list, Func<uint, (int Width, int Height)> getTextureSize, Func<uint, UiFont> fontResolver = null, Func<ItemIconSpec, uint> iconResolver = null)
        {
            list.Clear();
            regions.Clear();
            previewViewportRect = default;

            var full = new UiRect(0, 0, viewportWidth, viewportHeight);
            var font = ResolveFont(DefaultFontId, getTextureSize, fontResolver);

            list.AddSolid(full, new UiColor(14, 16, 22, 255), full);

            var pad = 20;
            var headerH = 54;
            var footerH = 52;
            var contentRect = new UiRect(pad, pad + headerH + 8, viewportWidth - pad * 2, viewportHeight - headerH - footerH - pad * 2 - 16);

            DrawHeader(list, font, new UiRect(pad, pad, viewportWidth - pad * 2, headerH), full);
            DrawBorderedPanel(list, contentRect, new UiColor(22, 24, 34, 245), new UiColor(135, 115, 75, 255), full);

            switch (CurrentPage)
            {
                case CharGenPage.Heritage:
                    DrawHeritagePage(list, font, contentRect);
                    break;
                case CharGenPage.Profession:
                    DrawProfessionPage(list, font, contentRect);
                    break;
                case CharGenPage.Skills:
                    DrawSkillsPage(list, font, contentRect);
                    break;
                case CharGenPage.Appearance:
                    DrawAppearancePage(list, font, contentRect);
                    break;
                case CharGenPage.Town:
                    DrawTownPage(list, font, contentRect);
                    break;
                case CharGenPage.Summary:
                    DrawSummaryPage(list, font, contentRect);
                    break;
            }

            DrawFooter(list, font, new UiRect(pad, viewportHeight - pad - footerH, viewportWidth - pad * 2, footerH), full);

            if (HasActiveModal)
                DrawModal(list, font, full);
        }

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
            DrawButton(list, font, new UiRect(rect.X + 12, btnY, 96, btnH), "Exit", new UiColor(95, 42, 42, 255), UiColor.White, () =>
            {
                activeModal = ModalKind.ConfirmExit;
                modalTitle = "Exit Character Creation";
                modalMessage = "Are you sure you want to exit character creation?";
            }, clip);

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
                var col = i % cols;
                var row = i / cols;
                var card = new UiRect(area.X + 16 + col * (cardW + 8), y0 + row * (cardH + 8), cardW, cardH);
                var selected = Model.HeritageGroup == hId;
                DrawButton(
                    list,
                    font,
                    card,
                    hg.Name,
                    selected ? new UiColor(102, 80, 44, 255) : new UiColor(36, 38, 52, 240),
                    selected ? new UiColor(255, 242, 190, 255) : UiColor.White,
                    () => Model.SetHeritage(hId),
                    area);
            }

            var genderY = y0 + ((Model.AvailableHeritages.Count + cols - 1) / cols) * (cardH + 8) + 18;
            font?.EmitText(list, "Gender:", area.X + 16, genderY + 6, 80, new UiColor(220, 210, 180, 255), null, area, oneLine: true);
            var genders = Model.GetGenderKeys();
            var hgCur = Model.CurrentHeritage;
            for (var i = 0; i < genders.Count; i++)
            {
                var gKey = (uint)genders[i];
                var gName = hgCur != null && hgCur.Genders.TryGetValue((int)gKey, out var sx) && !string.IsNullOrEmpty(sx.Name) ? sx.Name : $"Gender {gKey}";
                var selected = Model.Gender == gKey;
                DrawButton(
                    list,
                    font,
                    new UiRect(area.X + 100 + i * 130, genderY, 120, 32),
                    gName,
                    selected ? new UiColor(102, 80, 44, 255) : new UiColor(36, 38, 52, 240),
                    UiColor.White,
                    () => Model.SetGender(gKey),
                    area);
            }

            if (hgCur != null)
            {
                var infoY = genderY + 52;
                font?.EmitText(list, $"Selected: {hgCur.Name} — Attribute Credits: {hgCur.AttributeCredits}, Skill Credits: {hgCur.SkillCredits}", area.X + 16, infoY, area.Width - 32, new UiColor(210, 220, 235, 255), null, area, oneLine: true);
                if (Model.IsOlthoi)
                    font?.EmitText(list, "Olthoi characters use fixed attributes, skills, and starting location (Profession, Skills, and Town steps are skipped).", area.X + 16, infoY + 24, area.Width - 32, new UiColor(240, 195, 120, 255), null, area, oneLine: false);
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
                    DrawButton(
                        list,
                        font,
                        new UiRect(area.X + 16, area.Y + 46 + i * 38, leftW - 16, 32),
                        string.IsNullOrWhiteSpace(t.Name) ? $"Template {i}" : t.Name,
                        selected ? new UiColor(102, 80, 44, 255) : new UiColor(36, 38, 52, 240),
                        UiColor.White,
                        () => Model.ApplyTemplate(idx),
                        area);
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
                DrawButton(list, font, new UiRect(rightX + 120, rowY, 32, 30), "-10", new UiColor(55, 48, 58, 255), UiColor.White, () => Model.SetAttribute(attr, val - 10), area);
                DrawButton(list, font, new UiRect(rightX + 156, rowY, 26, 30), "-", new UiColor(55, 48, 58, 255), UiColor.White, () => Model.SetAttribute(attr, val - 1), area);

                var barRect = new UiRect(rightX + 188, rowY + 4, Math.Max(80, rightW - 340), 22);
                list.AddSolid(barRect, new UiColor(14, 15, 22, 255), area);
                var fillW = (int)Math.Round(barRect.Width * ((val - CharGenModel.AttrMin) / (double)(CharGenModel.AttrMax - CharGenModel.AttrMin)));
                if (fillW > 0)
                    list.AddSolid(new UiRect(barRect.X, barRect.Y, fillW, barRect.Height), locked ? new UiColor(135, 95, 55, 255) : new UiColor(72, 130, 185, 255), area);
                font?.EmitText(list, val.ToString(), barRect.X + 6, barRect.Y + 3, barRect.Width - 12, UiColor.White, null, barRect, oneLine: true);

                var plusX = barRect.Right + 6;
                DrawButton(list, font, new UiRect(plusX, rowY, 26, 30), "+", new UiColor(46, 72, 56, 255), UiColor.White, () => Model.SetAttribute(attr, val + 1), area);
                DrawButton(list, font, new UiRect(plusX + 30, rowY, 34, 30), "+10", new UiColor(46, 72, 56, 255), UiColor.White, () => Model.SetAttribute(attr, val + 10), area);
                DrawButton(list, font, new UiRect(plusX + 70, rowY, 56, 30), locked ? "Locked" : "Lock", locked ? new UiColor(120, 82, 40, 255) : new UiColor(42, 46, 62, 255), UiColor.White, () => Model.ToggleLock(attr), area);
            }
        }

        private void DrawSkillsPage(UiDrawList list, UiFont font, UiRect area)
        {
            font?.EmitText(list, $"Skills — Remaining Credits: {Model.RemainingSkillCredits} / {Model.TotalSkillCredits}", area.X + 16, area.Y + 14, area.Width - 180, new UiColor(245, 220, 150, 255), null, area, oneLine: true);
            DrawButton(list, font, new UiRect(area.Right - 140, area.Y + 10, 124, 28), "Reset Skills", new UiColor(80, 48, 48, 255), UiColor.White, Model.ResetSkillLevels, area);

            var avail = Model.GetAvailableSkills();
            var listRect = new UiRect(area.X + 16, area.Y + 46, area.Width - 32, area.Height - 62);
            var rowH = 30;
            var visibleRows = Math.Max(1, listRect.Height / rowH);
            var maxScroll = Math.Max(0, avail.Count - visibleRows);
            skillScrollOffset = Math.Clamp(skillScrollOffset, 0, maxScroll);

            for (var r = 0; r < visibleRows && r + skillScrollOffset < avail.Count; r++)
            {
                var skillId = avail[r + skillScrollOffset];
                var rowY = listRect.Y + r * rowH;
                var rowRect = new UiRect(listRect.X, rowY, listRect.Width - 34, rowH - 2);
                var level = Model.GetSkillLevel(skillId);
                var (tCost, sCost) = Model.GetSkillCosts(skillId);

                var rowBg = level switch
                {
                    SkillAdvancementClass.Specialized => new UiColor(64, 52, 28, 240),
                    SkillAdvancementClass.Trained => new UiColor(36, 52, 44, 240),
                    _ => new UiColor(28, 30, 40, 220)
                };
                list.AddSolid(rowRect, rowBg, listRect);
                font?.EmitText(list, Model.GetSkillName(skillId), rowRect.X + 8, rowRect.Y + 6, 220, UiColor.White, null, rowRect, oneLine: true);
                font?.EmitText(list, level.ToString(), rowRect.X + 235, rowRect.Y + 6, 95, new UiColor(235, 215, 145, 255), null, rowRect, oneLine: true);
                font?.EmitText(list, $"T:{tCost}  S:{sCost}", rowRect.X + 340, rowRect.Y + 6, 95, new UiColor(180, 195, 215, 255), null, rowRect, oneLine: true);
                font?.EmitText(list, $"Score: {Model.ComputeSkillScore(skillId)}", rowRect.X + 445, rowRect.Y + 6, 95, new UiColor(195, 235, 195, 255), null, rowRect, oneLine: true);

                DrawButton(list, font, new UiRect(rowRect.Right - 66, rowRect.Y + 2, 28, rowRect.Height - 4), "-", new UiColor(72, 46, 46, 255), UiColor.White, () => Model.DowngradeSkill(skillId), listRect);
                DrawButton(list, font, new UiRect(rowRect.Right - 32, rowRect.Y + 2, 28, rowRect.Height - 4), "+", new UiColor(46, 76, 52, 255), UiColor.White, () => Model.UpgradeSkill(skillId), listRect);
            }

            if (maxScroll > 0)
            {
                DrawButton(list, font, new UiRect(listRect.Right - 28, listRect.Y, 26, 28), "^", new UiColor(50, 54, 70, 255), UiColor.White, () => skillScrollOffset = Math.Max(0, skillScrollOffset - 3), listRect);
                DrawButton(list, font, new UiRect(listRect.Right - 28, listRect.Bottom - 28, 26, 28), "v", new UiColor(50, 54, 70, 255), UiColor.White, () => skillScrollOffset = Math.Min(maxScroll, skillScrollOffset + 3), listRect);
            }
        }

        private void DrawAppearancePage(UiDrawList list, UiFont font, UiRect area)
        {
            var controlsW = Math.Min(380, area.Width / 2);
            var previewX = area.X + controlsW + 24;
            var previewW = Math.Max(180, area.Right - previewX - 16);
            previewViewportRect = new UiRect(previewX, area.Y + 46, previewW, Math.Max(180, area.Height - 98));
            DrawBorderedPanel(list, previewViewportRect, new UiColor(16, 18, 26, 255), new UiColor(135, 115, 75, 255), area);

            font?.EmitText(list, "3D Character Preview (drag to rotate)", previewX, area.Y + 14, previewW, new UiColor(245, 220, 150, 255), null, area, oneLine: true);

            var ctrlY = previewViewportRect.Bottom + 8;
            DrawButton(list, font, new UiRect(previewX, ctrlY, 68, 28), "< Rot", new UiColor(48, 52, 68, 255), UiColor.White, () => headingDegrees = (headingDegrees - 30f + 360f) % 360f, area);
            DrawButton(list, font, new UiRect(previewX + 74, ctrlY, 68, 28), "Rot >", new UiColor(48, 52, 68, 255), UiColor.White, () => headingDegrees = (headingDegrees + 30f) % 360f, area);
            DrawButton(list, font, new UiRect(previewX + 148, ctrlY, 92, 28), zoomedIn ? "Zoom Out" : "Zoom Face", new UiColor(64, 74, 98, 255), UiColor.White, () => zoomedIn = !zoomedIn, area);

            var canShowClothes = !Model.IsOlthoi && !Model.IsGearKnight;
            if (!canShowClothes)
                appearanceClothesTab = false;

            DrawButton(list, font, new UiRect(area.X + 16, area.Y + 12, 110, 28), "Face & Body", !appearanceClothesTab ? new UiColor(102, 80, 44, 255) : new UiColor(38, 40, 54, 255), UiColor.White, () => appearanceClothesTab = false, area);
            if (canShowClothes)
                DrawButton(list, font, new UiRect(area.X + 132, area.Y + 12, 110, 28), "Clothing", appearanceClothesTab ? new UiColor(102, 80, 44, 255) : new UiColor(38, 40, 54, 255), UiColor.White, () => appearanceClothesTab = true, area);

            var sx = Model.CurrentSex;
            if (sx == null)
                return;

            var y = area.Y + 52;
            var x = area.X + 16;
            if (!appearanceClothesTab)
            {
                DrawSpinnerRow(list, font, x, ref y, controlsW, Model.IsOlthoi ? "Carapace Style" : "Hair Style", $"{Model.HairStyle + 1} / {Math.Max(1, sx.HairStyleList.Count)}", () => Model.SetHairStyle(Model.HairStyle - 1), () => Model.SetHairStyle(Model.HairStyle + 1), area);
                DrawSpinnerRow(list, font, x, ref y, controlsW, Model.IsOlthoi ? "Carapace Color" : "Hair Color", $"{Model.HairColor + 1} / {Math.Max(1, sx.HairColorList.Count)}", () => Model.SetHairColor(Model.HairColor - 1), () => Model.SetHairColor(Model.HairColor + 1), area);
                DrawSpinnerRow(list, font, x, ref y, controlsW, "Hair Shade", $"{(int)Math.Round(Model.HairShade * 100)}%", () => Model.SetHairShade(Model.HairShade - 0.1), () => Model.SetHairShade(Model.HairShade + 0.1), area);
                DrawSpinnerRow(list, font, x, ref y, controlsW, "Eyes", $"{Model.EyesStrip + 1} / {Math.Max(1, sx.EyeStripList.Count)}", () => Model.SetEyesStrip(Model.EyesStrip - 1), () => Model.SetEyesStrip(Model.EyesStrip + 1), area);
                DrawSpinnerRow(list, font, x, ref y, controlsW, "Eye Color", $"{Model.EyeColor + 1} / {Math.Max(1, sx.EyeColorList.Count)}", () => Model.SetEyeColor(Model.EyeColor - 1), () => Model.SetEyeColor(Model.EyeColor + 1), area);
                if (!Model.IsOlthoi && !Model.IsGearKnight)
                {
                    DrawSpinnerRow(list, font, x, ref y, controlsW, "Nose", $"{Model.NoseStrip + 1} / {Math.Max(1, sx.NoseStripList.Count)}", () => Model.SetNoseStrip(Model.NoseStrip - 1), () => Model.SetNoseStrip(Model.NoseStrip + 1), area);
                    DrawSpinnerRow(list, font, x, ref y, controlsW, "Mouth", $"{Model.MouthStrip + 1} / {Math.Max(1, sx.MouthStripList.Count)}", () => Model.SetMouthStrip(Model.MouthStrip - 1), () => Model.SetMouthStrip(Model.MouthStrip + 1), area);
                }
                DrawSpinnerRow(list, font, x, ref y, controlsW, "Skin Shade", $"{(int)Math.Round(Model.SkinShade * 100)}%", () => Model.SetSkinShade(Model.SkinShade - 0.1), () => Model.SetSkinShade(Model.SkinShade + 0.1), area);
            }
            else
            {
                var hatLabel = Model.HeadgearStyle < 0 ? "None" : $"{Model.HeadgearStyle + 1} / {sx.HeadgearList.Count}";
                DrawSpinnerRow(list, font, x, ref y, controlsW, "Headgear", hatLabel, () => Model.SetHeadgearStyle(Model.HeadgearStyle - 1), () => Model.SetHeadgearStyle(Model.HeadgearStyle + 1), area);
                if (Model.HeadgearPaletteTemplates.Count > 0)
                    DrawSpinnerRow(list, font, x, ref y, controlsW, "Headgear Color", $"{Model.HeadgearColor + 1} / {Model.HeadgearPaletteTemplates.Count}", () => Model.SetHeadgearColor(Model.HeadgearColor - 1), () => Model.SetHeadgearColor(Model.HeadgearColor + 1), area);
                DrawSpinnerRow(list, font, x, ref y, controlsW, "Shirt", $"{Model.ShirtStyle + 1} / {Math.Max(1, sx.ShirtList.Count)}", () => Model.SetShirtStyle(Model.ShirtStyle - 1), () => Model.SetShirtStyle(Model.ShirtStyle + 1), area);
                if (Model.ShirtPaletteTemplates.Count > 0)
                    DrawSpinnerRow(list, font, x, ref y, controlsW, "Shirt Color", $"{Model.ShirtColor + 1} / {Model.ShirtPaletteTemplates.Count}", () => Model.SetShirtColor(Model.ShirtColor - 1), () => Model.SetShirtColor(Model.ShirtColor + 1), area);
                DrawSpinnerRow(list, font, x, ref y, controlsW, "Trousers", $"{Model.TrousersStyle + 1} / {Math.Max(1, sx.PantsList.Count)}", () => Model.SetTrousersStyle(Model.TrousersStyle - 1), () => Model.SetTrousersStyle(Model.TrousersStyle + 1), area);
                if (Model.TrousersPaletteTemplates.Count > 0)
                    DrawSpinnerRow(list, font, x, ref y, controlsW, "Trousers Color", $"{Model.TrousersColor + 1} / {Model.TrousersPaletteTemplates.Count}", () => Model.SetTrousersColor(Model.TrousersColor - 1), () => Model.SetTrousersColor(Model.TrousersColor + 1), area);
                DrawSpinnerRow(list, font, x, ref y, controlsW, "Footwear", $"{Model.FootwearStyle + 1} / {Math.Max(1, sx.FootwearList.Count)}", () => Model.SetFootwearStyle(Model.FootwearStyle - 1), () => Model.SetFootwearStyle(Model.FootwearStyle + 1), area);
                if (Model.FootwearPaletteTemplates.Count > 0)
                    DrawSpinnerRow(list, font, x, ref y, controlsW, "Footwear Color", $"{Model.FootwearColor + 1} / {Model.FootwearPaletteTemplates.Count}", () => Model.SetFootwearColor(Model.FootwearColor - 1), () => Model.SetFootwearColor(Model.FootwearColor + 1), area);
            }
        }

        private void DrawTownPage(UiDrawList list, UiFont font, UiRect area)
        {
            font?.EmitText(list, "Choose Starting Town", area.X + 16, area.Y + 14, area.Width - 32, new UiColor(245, 220, 150, 255), null, area, oneLine: true);
            var towns = Model.GetAvailableStartAreas();
            for (var i = 0; i < towns.Count; i++)
            {
                var townIdx = towns[i];
                var selected = Model.StartArea == (uint)townIdx;
                DrawButton(
                    list,
                    font,
                    new UiRect(area.X + 24, area.Y + 52 + i * 42, 260, 34),
                    Model.GetStartAreaName(townIdx),
                    selected ? new UiColor(102, 80, 44, 255) : new UiColor(36, 38, 52, 240),
                    UiColor.White,
                    () => Model.SetStartArea((uint)townIdx),
                    area);
            }
        }

        private void DrawSummaryPage(UiDrawList list, UiFont font, UiRect area)
        {
            var leftW = Math.Min(420, (area.Width * 55) / 100);
            var previewX = area.X + leftW + 24;
            var previewW = Math.Max(180, area.Right - previewX - 16);
            previewViewportRect = new UiRect(previewX, area.Y + 46, previewW, Math.Max(180, area.Height - 66));
            DrawBorderedPanel(list, previewViewportRect, new UiColor(16, 18, 26, 255), new UiColor(135, 115, 75, 255), area);

            font?.EmitText(list, "Character Summary — Type Name Below", area.X + 16, area.Y + 14, leftW, new UiColor(245, 220, 150, 255), null, area, oneLine: true);

            var nameBox = new UiRect(area.X + 16, area.Y + 44, leftW - 16, 30);
            DrawBorderedPanel(list, nameBox, new UiColor(10, 12, 18, 255), new UiColor(165, 145, 95, 255), area);
            font?.EmitText(list, Model.Name + "_", nameBox.X + 8, nameBox.Y + 6, nameBox.Width - 16, UiColor.White, null, nameBox, oneLine: true);

            var hg = Model.CurrentHeritage;
            var sx = Model.CurrentSex;
            var y = area.Y + 86;
            font?.EmitText(list, $"Heritage: {hg?.Name ?? "?"} ({sx?.Name ?? "?"})", area.X + 16, y, leftW, UiColor.White, null, area, oneLine: true);
            y += 22;
            font?.EmitText(list, $"Starting Town: {Model.GetStartAreaName((int)Model.StartArea)}", area.X + 16, y, leftW, UiColor.White, null, area, oneLine: true);
            y += 26;

            font?.EmitText(list, $"STR {Model.GetAttribute(CharGenAttr.Strength)}  END {Model.GetAttribute(CharGenAttr.Endurance)}  CRD {Model.GetAttribute(CharGenAttr.Coordination)}", area.X + 16, y, leftW, new UiColor(210, 225, 245, 255), null, area, oneLine: true);
            y += 20;
            font?.EmitText(list, $"QCK {Model.GetAttribute(CharGenAttr.Quickness)}  FOC {Model.GetAttribute(CharGenAttr.Focus)}  SLF {Model.GetAttribute(CharGenAttr.Self)}", area.X + 16, y, leftW, new UiColor(210, 225, 245, 255), null, area, oneLine: true);
            y += 28;

            font?.EmitText(list, "Trained & Specialized Skills:", area.X + 16, y, leftW, new UiColor(245, 220, 150, 255), null, area, oneLine: true);
            y += 22;
            foreach (var skillId in Model.GetAvailableSkills())
            {
                var lvl = Model.GetSkillLevel(skillId);
                if (lvl != SkillAdvancementClass.Trained && lvl != SkillAdvancementClass.Specialized)
                    continue;
                if (y + 18 > area.Bottom - 10)
                    break;
                var tag = lvl == SkillAdvancementClass.Specialized ? "[Spec]" : "[Train]";
                font?.EmitText(list, $"{tag} {Model.GetSkillName(skillId)} ({Model.ComputeSkillScore(skillId)})", area.X + 20, y, leftW - 20, lvl == SkillAdvancementClass.Specialized ? new UiColor(255, 225, 130, 255) : new UiColor(205, 230, 205, 255), null, area, oneLine: true);
                y += 18;
            }
        }

        private void DrawSpinnerRow(UiDrawList list, UiFont font, int x, ref int y, int width, string label, string value, Action onPrev, Action onNext, UiRect clip)
        {
            font?.EmitText(list, label, x, y + 6, 145, UiColor.White, null, clip, oneLine: true);
            DrawButton(list, font, new UiRect(x + 150, y, 28, 28), "<", new UiColor(48, 52, 68, 255), UiColor.White, onPrev, clip);
            font?.EmitText(list, value, x + 186, y + 6, Math.Max(60, width - 230), new UiColor(235, 220, 165, 255), null, clip, oneLine: true);
            DrawButton(list, font, new UiRect(x + width - 36, y, 28, 28), ">", new UiColor(48, 52, 68, 255), UiColor.White, onNext, clip);
            y += 36;
        }

        private void DrawButton(UiDrawList list, UiFont font, UiRect rect, string text, UiColor bg, UiColor fg, Action onClick, UiRect clip)
        {
            list.AddSolid(rect, bg, clip);
            list.AddSolid(new UiRect(rect.X, rect.Y, rect.Width, 1), new UiColor(160, 145, 105, 200), clip);
            list.AddSolid(new UiRect(rect.X, rect.Bottom - 1, rect.Width, 1), new UiColor(90, 80, 58, 200), clip);
            font?.EmitText(list, text, rect.X + 8, rect.Y + Math.Max(2, (rect.Height - font.LineHeight) / 2), Math.Max(0, rect.Width - 16), fg, null, rect, oneLine: true);
            if (onClick != null)
                regions.Add(new ClickRegion(rect, onClick));
        }

        private static void DrawBorderedPanel(UiDrawList list, UiRect rect, UiColor fill, UiColor border, UiRect clip)
        {
            list.AddSolid(rect, fill, clip);
            list.AddSolid(new UiRect(rect.X, rect.Y, rect.Width, 2), border, clip);
            list.AddSolid(new UiRect(rect.X, rect.Bottom - 2, rect.Width, 2), border, clip);
            list.AddSolid(new UiRect(rect.X, rect.Y, 2, rect.Height), border, clip);
            list.AddSolid(new UiRect(rect.Right - 2, rect.Y, 2, rect.Height), border, clip);
        }

        private void DrawModal(UiDrawList list, UiFont font, UiRect full)
        {
            list.AddSolid(full, new UiColor(0, 0, 0, 165), full);
            var boxW = Math.Min(440, Math.Max(280, viewportWidth - 40));
            var boxH = 152;
            var bx = (viewportWidth - boxW) / 2;
            var by = (viewportHeight - boxH) / 2;
            var box = new UiRect(bx, by, boxW, boxH);

            DrawBorderedPanel(list, box, new UiColor(24, 22, 30, 248), new UiColor(168, 145, 92, 255), full);
            font?.EmitText(list, modalTitle, bx + 14, by + 12, boxW - 28, new UiColor(245, 220, 150, 255), null, box, oneLine: true);
            font?.EmitText(list, modalMessage, bx + 14, by + 42, boxW - 28, UiColor.White, null, new UiRect(bx + 14, by + 42, boxW - 28, boxH - 88), oneLine: false);

            modalOkRect = default;
            modalCancelRect = default;
            if (activeModal == ModalKind.Wait)
                return;

            if (activeModal == ModalKind.Error)
            {
                modalOkRect = new UiRect(bx + (boxW - 84) / 2, by + boxH - 38, 84, 26);
                list.AddSolid(modalOkRect, new UiColor(65, 72, 92, 255), box);
                font?.EmitText(list, "OK", modalOkRect.X + 30, modalOkRect.Y + 6, modalOkRect.Width - 8, UiColor.White, null, modalOkRect, oneLine: true);
                return;
            }

            modalOkRect = new UiRect(bx + boxW - 186, by + boxH - 38, 80, 26);
            modalCancelRect = new UiRect(bx + boxW - 96, by + boxH - 38, 80, 26);
            list.AddSolid(modalOkRect, new UiColor(52, 98, 62, 255), box);
            list.AddSolid(modalCancelRect, new UiColor(72, 54, 58, 255), box);
            font?.EmitText(list, "Yes", modalOkRect.X + 26, modalOkRect.Y + 6, modalOkRect.Width - 8, UiColor.White, null, modalOkRect, oneLine: true);
            font?.EmitText(list, "Cancel", modalCancelRect.X + 16, modalCancelRect.Y + 6, modalCancelRect.Width - 8, UiColor.White, null, modalCancelRect, oneLine: true);
        }

        private UiFont ResolveFont(uint id, Func<uint, (int Width, int Height)> getTextureSize, Func<uint, UiFont> fontResolver)
        {
            if (fontResolver != null)
                return fontResolver(id);
            if (!fonts.TryGetValue(id, out var font))
                fonts[id] = font = UiFont.LoadFromDat(id, getTextureSize);
            return font;
        }

        public bool ContainsPoint(int x, int y) => true;

        public bool HandleMouseDown(int x, int y)
        {
            if (HasActiveModal)
            {
                if (activeModal == ModalKind.Wait)
                    return true;

                if (modalOkRect.Contains(x, y))
                    ConfirmActiveModal();
                else if (modalCancelRect.Contains(x, y))
                    DismissModal();
                return true;
            }

            if (previewViewportRect.Width > 0 && previewViewportRect.Contains(x, y))
            {
                draggingTurntable = true;
                dragStartX = x;
                dragStartHeading = headingDegrees;
                return true;
            }

            for (var i = regions.Count - 1; i >= 0; i--)
                if (regions[i].Rect.Contains(x, y))
                {
                    regions[i].OnClick();
                    return true;
                }
            return true;
        }

        public void HandleMouseUp() => draggingTurntable = false;

        public void HandleMouseMove(int x, int y)
        {
            if (!draggingTurntable)
                return;

            headingDegrees = (dragStartHeading + (x - dragStartX) * 0.65f) % 360f;
            if (headingDegrees < 0f)
                headingDegrees += 360f;
        }

        public bool HandleScroll(int x, int y, int delta)
        {
            if (HasActiveModal || CurrentPage != CharGenPage.Skills)
                return false;

            skillScrollOffset = Math.Max(0, skillScrollOffset - Math.Sign(delta) * 2);
            return true;
        }

        public bool HandleChar(char c)
        {
            if (HasActiveModal)
            {
                if (activeModal == ModalKind.Wait)
                    return true;

                if (c == '\x1B')
                    DismissModal();
                else if (c == '\r' || c == '\n')
                    ConfirmActiveModal();
                return true;
            }

            if (c == '\x1B')
            {
                PreviousPage();
                return true;
            }

            if (CurrentPage == CharGenPage.Summary)
            {
                if (c == '\r' || c == '\n')
                {
                    RequestFinish();
                    return true;
                }
                if (c == '\b')
                {
                    if (Model.Name.Length > 0)
                        Model.SetRawNameDraft(Model.Name.Substring(0, Model.Name.Length - 1));
                    return true;
                }
                if (!char.IsControl(c) && Model.Name.Length < CharGenModel.NameMaxChars)
                {
                    Model.SetRawNameDraft(Model.Name + c);
                    return true;
                }
            }
            return false;
        }

        private void ConfirmActiveModal()
        {
            var kind = activeModal;
            DismissModal();
            switch (kind)
            {
                case ModalKind.ConfirmExit:
                    ExitConfirmed?.Invoke();
                    break;
                case ModalKind.ConfirmRandomize:
                    Model.RandomizeAll(rng);
                    break;
                case ModalKind.ConfirmUnspentCredits:
                    SubmitCreation();
                    break;
            }
        }
    }
}
