using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using ACE.DatLoader;
using ACE.DatLoader.Entity;
using ACE.DatLoader.FileTypes;
using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Assets;

namespace Mag_ACClient.UI
{
    /// <summary>
    /// Pure renderer-agnostic state describing the live 3D Character Creation or Paperdoll preview turntable.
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
        uint MotionTableId = 0,
        uint AnimationId = 0,
        float AnimationFps = 0f);

    /// <summary>
    /// 6-page End-of-Retail Character Creation wizard backed by retail layout <c>0x21000038</c> (Heritage, Profession,
    /// Skills, Appearance, Town, Summary) with Olthoi page-skipping, retail <c>0x2100003C</c> dialogs, Color Wheel,
    /// Dereth map pins, and inline 3D turntable <c>UIElement_Viewport</c> rendering (with headless fallback).
    /// </summary>
    public sealed partial class CharGenController : IUiScreen
    {
        public const uint CharGenRootId = 0x100003CCu;
        public const uint AppearanceViewportElementId = 0x100003BBu;
        public const uint SummaryViewportElementId = 0x10000406u;
        public const uint DefaultFontId = 0x40000000u;
        public const float InitialHeadingDegrees = 180f;

        private const uint TopNavBarId = 0x100003CEu;
        private const uint BottomBarId = 0x100003CFu;
        private const uint PagesHostId = 0x100003D0u;

        // Top nav tab buttons (0x21000039:0x100003EE).
        private static readonly (CharGenPage Page, uint ButtonId, uint PageElementId)[] PageMappings =
        {
            (CharGenPage.Heritage, 0x100003EFu, 0x100003D1u),
            (CharGenPage.Profession, 0x100003F0u, 0x100003D2u),
            (CharGenPage.Skills, 0x100003F1u, 0x100003D3u),
            (CharGenPage.Appearance, 0x100003F2u, 0x100003D4u),
            (CharGenPage.Town, 0x100003F3u, 0x100003D5u),
            (CharGenPage.Summary, 0x100003F4u, 0x100003D6u)
        };

        // Bottom main menu buttons (0x2100003A:0x100003C5).
        private const uint BtnBackId = 0x100003C6u;
        private const uint BtnNextId = 0x100003C7u;
        private const uint BtnFinishId = 0x100003C8u;
        private const uint BtnHelpId = 0x100003C9u;
        private const uint BtnExitId = 0x100003CAu;
        private const uint BtnRandomId = 0x100003CBu;

        // Page 1 — Heritage (0x21000046:0x100003BD); button IDs, art states, and 0x23000002 string IDs match retail gmCGHeritagePage.
        private const uint HeritageArtId = 0x100003BEu;
        private const uint HeritageDescId = 0x100003C4u;
        private const uint HeritageBtnUnselectedState = 0x10000016u;
        private const uint HeritageBtnSelectedState = 0x10000017u;
        private const uint StrHeritageStartingSkillsHeader = 0x0F9C8FC2u; // ID_CharGen_Heritage_StartingSkills_Header
        private const uint StrHeritageStartingSkills = 0x07C77F43u;       // ID_CharGen_Heritage_StartingSkills
        private const uint StrHeritageBonusSkillsHeader = 0x004B7EE2u;    // ID_CharGen_Heritage_BonusSkills_Trained_Header
        private const uint StrCharGenExitWarning = 0x06592947u;           // ID_CharGen_ExitWarning
        private const uint StrCharGenCreditWarning = 0x0BB50507u;         // ID_CharGen_CreditWarning
        private const uint StrCharGenRandomizeWarning = 0x097313D7u;      // ID_CharGen_RandomizeWarning
        private const uint StrCharGenNoNameWarning = 0x041CB807u;         // ID_CharGen_NoNameWarning
        private static readonly (uint HeritageId, uint ButtonId, uint ArtStateId, uint BonusSkillsStringId, uint LoreStringId)[] HeritageMappings =
        {
            (1u, 0x100003BFu, 0x10000021u, 0x0206BBD4u, 0x04BF27A4u),  // Aluvian
            (2u, 0x100003C1u, 0x10000022u, 0x0630F8A4u, 0x03E311E4u),  // Gharu'ndim
            (3u, 0x100003C2u, 0x10000023u, 0x06166A24u, 0x05633754u),  // Sho
            (4u, 0x100003C3u, 0x10000024u, 0x00166F04u, 0x00413754u),  // Viamontian
            (5u, 0x10000590u, 0x10000058u, 0x0335BA44u, 0x050016A4u),  // Umbraen
            (10u, 0x10000591u, 0x10000059u, 0x0335BA44u, 0x050016A4u), // Penumbraen
            (6u, 0x100005A9u, 0x1000005Au, 0x0D30FF94u, 0x00FE11E4u),  // Gear Knight
            (11u, 0x100005BFu, 0x1000005Bu, 0x0D166794u, 0x08FE3754u), // Undead
            (9u, 0x100005C4u, 0x1000005Cu, 0x01163794u, 0x08F23724u),  // Empyrean
            (7u, 0x100005E8u, 0x1000005Fu, 0x0330CE04u, 0x014011B4u),  // Tumerok
            (8u, 0x100005F1u, 0x10000060u, 0x0E162C44u, 0x0F0B3714u),  // Lugian
            (12u, 0x100005C7u, 0x1000005Du, 0x032337A4u, 0x08E00424u), // Olthoi Soldier
            (13u, 0x100005C8u, 0x1000005Eu, 0x006E3E64u, 0x01214F24u)  // Olthoi Spitter
        };

        // Page 2 — Profession (0x21000047:0x100003D7); template index, art state, and description IDs match retail gmCGProfessionPage.
        private const uint ProfArtId = 0x100003D8u;
        private const uint ProfDescId = 0x100003E0u;
        private const uint ProfCreditsContainerId = 0x100003E2u;
        private const uint ProfCreditsValueId = 0x100002F1u;
        private const uint ProfHealthId = 0x100003E3u;
        private const uint ProfStaminaId = 0x100003E4u;
        private const uint ProfManaId = 0x100003E5u;
        private const uint ProfStatValueId = 0x100002F3u;
        private const uint AttrLockId = 0x100002ECu;
        private const uint AttrLabelId = 0x100002EDu;
        private const uint AttrSliderId = 0x100002EEu;
        private const uint AttrValueId = 0x100002EFu;
        private const uint AttrLockUnlockedState = 0x10000018u;
        private const uint AttrLockLockedState = 0x10000019u;
        private static readonly (int TemplateIdx, uint ButtonId, uint ArtStateId, uint DescStringId)[] ProfessionMappings =
        {
            (0, 0x100003D9u, 0x1000002Bu, 0x04FFCB24u), // Custom
            (1, 0x100003DAu, 0x1000002Cu, 0x05DB3724u), // Bow Hunter
            (3, 0x100003DBu, 0x1000002Du, 0x04B31214u), // Life Caster
            (4, 0x100003DCu, 0x1000002Eu, 0x01303754u), // War Mage
            (5, 0x100003DDu, 0x1000002Fu, 0x01393754u), // Wayfarer
            (6, 0x100003DEu, 0x10000030u, 0x046159C4u), // Soldier
            (2, 0x100003DFu, 0x10000031u, 0x0F060A94u)  // Swashbuckler
        };
        private static readonly (CharGenAttr Attr, uint RowId, string Label)[] AttributeRowMappings =
        {
            (CharGenAttr.Strength, 0x100003E6u, "Strength"),
            (CharGenAttr.Endurance, 0x100003E7u, "Endurance"),
            (CharGenAttr.Coordination, 0x100003E8u, "Coordination"),
            (CharGenAttr.Quickness, 0x100003E9u, "Quickness"),
            (CharGenAttr.Focus, 0x100003EAu, "Focus"),
            (CharGenAttr.Self, 0x100003EBu, "Self")
        };

        // Page 3 — Skills (0x21000048:0x100003F5).
        private const uint SkillsListId = 0x100003F7u;
        private const uint SkillsScrollId = 0x100003F8u;
        private const uint SkillsCreditsId = 0x100003F9u;
        private const uint SkillsInfoTitleId = 0x100003FBu;
        private const uint SkillsInfoBodyId = 0x100003FCu;

        private const uint SkillRowIconImg = 0x06004D3Du;
        private const uint SkillHeaderBgImg = 0x06004D0Bu;
        private const uint SkillArrowUpActiveImg = 0x06004CB6u;
        private const uint SkillArrowUpDisabledImg = 0x06004CB7u;
        private const uint SkillArrowDownActiveImg = 0x06004D3Fu;
        private const uint SkillArrowDownDisabledImg = 0x06004D3Eu;
        private const int SkillRowHeight = 26;

        // Page 4 — Appearance (0x21000049:0x100003A6).
        private const uint AppFemaleBtnId = 0x100003A7u;
        private const uint AppMaleBtnId = 0x100003A8u;
        private const uint AppFaceTabId = 0x100003A9u;
        private const uint AppClothesTabId = 0x100003AAu;
        private const uint AppHelpTextId = 0x100003ABu;
        private const uint AppFacePanelId = 0x100003AEu;
        private const uint AppClothesPanelId = 0x100003B4u;
        private const uint AppSpinnerLeftId = 0x1000030Au;
        private const uint AppSpinnerRightId = 0x1000030Bu;
        private const uint AppColorWheelId = 0x100003B9u;
        private const uint AppColorWheelShadeDiscId = 0x1000030Eu;
        private const uint AppColorWheelShadeDiscImg = 0x06004D45u;
        private const uint AppColorWheelGradPlugImg = 0x06005DA6u;
        private const uint AppColorWheelSwatchImg = 0x06004D46u;
        private const uint AppColorWheelSwatchEmptyImg = 0x06005DA5u;
        private const uint AppShadeSliderId = 0x10000321u;
        private const uint AppRotateCwId = 0x10000323u;
        private const uint AppRotateCcwId = 0x10000324u;
        private const uint AppZoomInId = 0x10000325u;
        private const uint AppZoomOutId = 0x10000326u;
        private static readonly uint[] ColorSwatchButtonIds =
        {
            0x1000030Fu, 0x10000310u, 0x10000311u, 0x10000312u, 0x10000313u,
            0x10000314u, 0x10000315u, 0x10000316u, 0x10000317u
        };
        private static readonly uint[] ColorSwatchArrowIds =
        {
            0x10000318u, 0x10000319u, 0x1000031Au, 0x1000031Bu, 0x1000031Cu,
            0x1000031Du, 0x1000031Eu, 0x1000031Fu, 0x10000320u
        };

        // Page 5 — Town (0x2100004A:0x10000407); header states and description IDs match retail gmCGTownPage.
        private const uint TownHeaderId = 0x10000408u;
        private const uint TownDescId = 0x10000409u;
        private const uint StrTownHowTo = 0x0BB6CB7Fu; // ID_CharGen_TownHowTo
        private static readonly (uint StartAreaIdx, uint PinId, uint HeaderStateId, uint DescStringId, string FallbackDescription)[] TownMappings =
        {
            (0u, 0x1000040Du, 0x10000034u, 0x0F4011C4u, "Holtburg is a sturdy Aluvian settlement in the northern plains of Osteth."),
            (1u, 0x1000040Fu, 0x10000037u, 0x024BCDA4u, "Shoushi is a tranquil Sho town nestled in the southern valleys."),
            (2u, 0x1000040Eu, 0x10000036u, 0x0F1D0FC4u, "Yaraq is a warm Gharu'ndim oasis town at the edge of the A'mun Desert."),
            (3u, 0x1000040Bu, 0x10000035u, 0x08227F04u, "Sanamar is the royal port town of the Viamontian domain.")
        };

        // Page 6 — Summary (0x2100004B:0x100003FE).
        private const uint SummaryListId = 0x10000400u;
        private const uint SummaryScrollId = 0x10000401u;
        private const uint SummaryNameInputId = 0x10000402u;
        private const uint SummaryHowToId = 0x10000404u;
        private const uint StrSummaryHowTo = 0x03C0369Fu;    // ID_CharGen_SummaryHowTo
        private const uint StrSummaryHowToEnd = 0x036A0844u; // ID_CharGen_SummaryHowToEnd

        private const float TurntableDegreesPerSecond = 120f; // Retail 3.0s per full revolution.
        private const float ZoomLerpDurationSeconds = 0.6f;
        private const int MaxCharacterNameLength = 32;
        private const uint MasterDidMapperId = 0x25000000u;
        private const uint UiAssetMapperEnum = 7u;
        private const uint CharGenStillAnimEnum = 0x10000005u;
        private const uint CharGenLoopAnimEnum = 0x10000006u;
        private const uint CharGenOlthoiSoldierAnimEnum = 0x10000011u;
        private const uint CharGenOlthoiSpitterAnimEnum = 0x10000013u;

        private enum AppearanceCategory
        {
            Hair = 0,
            Eyes = 1,
            Nose = 2,
            Mouth = 3,
            Skin = 4,
            Headgear = 5,
            Shirt = 6,
            Trousers = 7,
            Footwear = 8
        }

        private readonly record struct ClickRegion(UiRect Rect, Action OnClick);

        private readonly Dictionary<uint, UiFont> fonts = new Dictionary<uint, UiFont>();
        private readonly List<ClickRegion> regions = new List<ClickRegion>();
        private readonly List<(UiRect Rect, string Tooltip)> tooltipRegions = new List<(UiRect, string)>();
        private readonly List<UiElement> retailButtons = new List<UiElement>();
        private readonly Dictionary<CharGenPage, (UiElement Tab, UiElement Page)> retailPages = new Dictionary<CharGenPage, (UiElement, UiElement)>();
        private readonly List<(CharGenAttr Attr, UiElement Row, UiElement LockBtn, UiElement Slider, UiElement ValueEl)> retailAttrRows = new List<(CharGenAttr, UiElement, UiElement, UiElement, UiElement)>();
        private readonly RetailDialogHost dialog;
        private readonly Random rng;
        private readonly uint targetSlot;

        private UiElement root;
        private UiElement pagesHostEl;
        private UiElement backBtnEl;
        private UiElement nextBtnEl;
        private UiElement finishBtnEl;
        private UiElement helpBtnEl;
        private UiElement exitBtnEl;
        private UiElement randomBtnEl;
        private UiElement heritageArtEl;
        private UiElement heritageDescEl;
        private UiElement profArtEl;
        private UiElement profDescEl;
        private UiElement profCreditsValEl;
        private UiElement profHealthValEl;
        private UiElement profStaminaValEl;
        private UiElement profManaValEl;
        private UiElement skillsListEl;
        private UiElement skillsScrollEl;
        private UiElement skillsCreditsValEl;
        private UiElement skillsInfoTitleEl;
        private UiElement skillsInfoBodyEl;
        private UiElement appFemaleBtnEl;
        private UiElement appMaleBtnEl;
        private UiElement appFaceTabEl;
        private UiElement appClothesTabEl;
        private UiElement appHelpTextEl;
        private UiElement appFacePanelEl;
        private UiElement appClothesPanelEl;
        private UiElement appShadeSliderEl;
        private UiElement appViewportEl;
        private UiElement appRotateCwBtnEl;
        private UiElement appRotateCcwBtnEl;
        private UiElement appZoomInBtnEl;
        private UiElement appZoomOutBtnEl;
        private readonly UiElement[] colorSwatchBtns = new UiElement[9];
        private readonly UiElement[] colorSwatchArrows = new UiElement[9];
        private UiElement draggingTextScrollEl;
        private int draggingListScroll; // 0 = none, 1 = skills, 2 = summary
        private int scrollDragGrabY;
        private int scrollDragResetOffset;
        private int scrollDragCenterX;
        private bool summaryNameFocused;
        private bool summaryNamePromptPending = true;
        private CharGenAttr? focusedAttrInput;
        private string attrInputDraft = string.Empty;
        private bool attrInputSelectAll;
        private uint lastHeritageDescId;
        private uint lastAppearanceHeritageId;
        private uint lastSummaryHowToKey;
        private UiElement townHeaderEl;
        private UiElement townDescEl;
        private UiElement summaryListEl;
        private UiElement summaryScrollEl;
        private UiElement summaryNameEl;
        private UiElement summaryHowToEl;
        private UiElement summaryViewportEl;
        private double repeatHoldElapsed;
        private double repeatNextFire;
        private Action repeatAction;
        private UiElement repeatElement;

        private UiElement hoveredBtnEl;
        private UiElement pressedBtnEl;
        private CharGenAttr? draggingAttrSlider;
        private bool draggingShadeSlider;
        private int rotateDirection; // Retail gmCGAppearancePage::Rotate toggle: 0 = stopped, +1 = 0x10000323 CW, -1 = 0x10000324 CCW.
        private readonly Dictionary<uint, uint> charGenAnimCache = new Dictionary<uint, uint>();
        private bool showHelp;

        private int designWidth = 800;
        private int designHeight = 600;
        private int viewportWidth = 1024;
        private int viewportHeight = 768;
        private int lastMouseX;
        private int lastMouseY;
        private int skillScrollOffset;
        private int summaryScrollOffset;
        private uint selectedSkillId;
        private bool appearanceClothesTab;
        private int heldHeadgearStyle = -1;
        private AppearanceCategory activeAppearanceCategory = AppearanceCategory.Hair;
        private bool zoomedIn = true;
        private float zoomFactor = 1f;
        private float headingDegrees = InitialHeadingDegrees;
        private bool draggingTurntable;
        private int dragStartX;
        private float dragStartHeading;
        private UiRect previewViewportRect;
        private Func<uint, UiFont> currentFontResolver;
        private double hoverIdleSeconds;

        public bool ShowTooltips { get; set; } = true;
        public double TooltipDelay { get; set; } = 0.5;
        public string ActiveTooltipText { get; private set; }

        public CharGenModel Model { get; }
        public bool RetailLayoutsLoaded { get; }
        public CharGenPage CurrentPage { get; private set; } = CharGenPage.Heritage;
        public bool HasActiveModal => dialog.IsOpen;
        public bool IsZoomedIn => zoomedIn;
        public float ZoomFactor => zoomFactor;
        public float HeadingDegrees => headingDegrees;

        public Action<CharacterGenerationResult> CreateSubmitted { get; set; }
        public Action ExitConfirmed { get; set; }
        public Action<uint, uint> UiSoundTriggered { get; set; }

        public CharGenController(CharGenModel model, uint targetSlot = 0, Random rng = null, bool loadRetailLayouts = true)
        {
            Model = model ?? throw new ArgumentNullException(nameof(model));
            this.targetSlot = targetSlot;
            this.rng = rng ?? Random.Shared;
            dialog = new RetailDialogHost(loadRetailLayouts);
            dialog.UiSoundTriggered = (tableOrWaveId, soundType) => UiSoundTriggered?.Invoke(tableOrWaveId, soundType);

            if (loadRetailLayouts)
            {
                var mounted = UiElement.FromLayout(LayoutCharGenMaster, out designWidth, out designHeight, CharGenRootId);
                if (mounted != null)
                {
                    root = mounted;
                    RetailLayoutsLoaded = true;
                    BindRetailElements();
                }
            }
        }

        public UiElement RootElement => root;
        public IReadOnlyList<UiElement> InteractiveElements => retailButtons;

        public UiElement FindElement(uint elementId) => root?.FindById(elementId);

        public void ShowError(string title, string message)
        {
            dialog.ShowMessage(string.IsNullOrWhiteSpace(title) ? "Character Creation Error" : title,
                string.IsNullOrWhiteSpace(message) ? "Could not create character." : message);
        }

        public void ShowWait(string message)
        {
            dialog.ShowWait(string.IsNullOrWhiteSpace(message) ? "Creating character..." : message);
        }

        public void DismissModal()
        {
            dialog.Dismiss(invokeCancel: false);
        }

        public void NextPage()
        {
            if (Model.IsOlthoi)
            {
                if (CurrentPage == CharGenPage.Heritage)
                    GoToPage(CharGenPage.Appearance);
                else if (CurrentPage == CharGenPage.Appearance)
                    GoToPage(CharGenPage.Summary);
                return;
            }

            if (CurrentPage < CharGenPage.Summary)
                GoToPage(CurrentPage + 1);
        }

        public void PreviousPage()
        {
            if (CurrentPage == CharGenPage.Heritage)
            {
                RequestExitConfirmation();
                return;
            }

            if (Model.IsOlthoi)
            {
                if (CurrentPage == CharGenPage.Summary)
                    GoToPage(CharGenPage.Appearance);
                else if (CurrentPage == CharGenPage.Appearance)
                    GoToPage(CharGenPage.Heritage);
                return;
            }

            GoToPage(CurrentPage - 1);
        }

        public void GoToPage(CharGenPage page)
        {
            if (Model.IsOlthoi && (page == CharGenPage.Profession || page == CharGenPage.Skills || page == CharGenPage.Town))
                return;

            CommitFocusedAttrInput();
            var prevPage = CurrentPage;
            CurrentPage = page;
            if (page != CharGenPage.Appearance)
                rotateDirection = 0;
            else if (prevPage != CharGenPage.Appearance)
                zoomFactor = zoomedIn ? 1f : 0f;

            if (page == CharGenPage.Profession || page == CharGenPage.Summary)
                Model.FitTemplateToCharacter();

            if (page == CharGenPage.Appearance && !appearanceClothesTab && Model.HeadgearStyle >= 0)
            {
                // Retail gmCGAppearancePage::SetChoice(FACE) holds headgear and clears Model.HeadgearStyle to -1.
                heldHeadgearStyle = Model.HeadgearStyle;
                Model.SetHeadgearStyle(-1);
            }

            if (page == CharGenPage.Summary)
            {
                // Retail gmCGSummaryPage::Update focuses the name box and selects ID_CharGen_NamePrompt if no name has been entered.
                summaryNameFocused = true;
                summaryNamePromptPending = string.IsNullOrEmpty(Model.Name);
            }
            else
                summaryNameFocused = false;
        }

        public void RequestExitConfirmation()
        {
            dialog.ShowConfirm(
                "Exit Character Creation",
                PregameController.GetRetailString(StrCharGenExitWarning, "Are you sure you want to exit character creation?"),
                () => ExitConfirmed?.Invoke());
        }

        public void RequestRandomize()
        {
            if (CurrentPage == CharGenPage.Summary)
            {
                dialog.ShowConfirm(
                    "Randomize Character",
                    PregameController.GetRetailString(StrCharGenRandomizeWarning, "Randomizing your character will reset all customizations. Continue?"),
                    () =>
                    {
                        Model.RandomizePage(CharGenPage.Summary, rng);
                        summaryNamePromptPending = true;
                    });
                return;
            }

            Model.RandomizePage(CurrentPage, rng, clothesTab: appearanceClothesTab);
        }

        public void RequestFinish()
        {
            CommitFocusedAttrInput();
            var formatted = CharGenModel.FormatName(Model.Name);
            if (string.IsNullOrEmpty(formatted))
            {
                ShowError("Name Required", PregameController.GetRetailString(StrCharGenNoNameWarning, "You must enter a name for this character!"));
                return;
            }

            Model.TrySetName(formatted);
            // Retail gmCharGenMainUI::DoFinish warns only on remaining attribute credits (not skill credits).
            if (!Model.IsOlthoi && Model.RemainingAttributeCredits > 0)
            {
                dialog.ShowConfirm(
                    "Unspent Credits",
                    PregameController.GetRetailString(StrCharGenCreditWarning, $"You have {Model.RemainingAttributeCredits} attribute credits left. Continue anyway?"),
                    SubmitCreation);
                return;
            }

            SubmitCreation();
        }

        private void SubmitCreation()
        {
            var result = Model.BuildResult(targetSlot);
            if (!Model.VerifyResult(result, out var verifyErr))
            {
                ShowError("Character Creation Error", verifyErr);
                return;
            }
            ShowWait(PregameController.GetRetailString(PregameController.StrPleaseWait, "Creating character..."));
            CreateSubmitted?.Invoke(result);
        }

        public void Update(double dt)
        {
            if (dt <= 0.0)
                return;

            root?.UpdateAnimations(dt);

            // Retail UIElement_Button / UIElement_Scrollbar HotClick hold-repeat (0.5s initial, 0.125s repeat while cursor stays over target).
            if (repeatAction != null && repeatElement != null)
            {
                repeatHoldElapsed += dt;
                if (repeatHoldElapsed >= repeatNextFire)
                {
                    repeatNextFire = repeatHoldElapsed + 0.125;
                    if (repeatElement.Bounds.Contains(lastMouseX, lastMouseY))
                        repeatAction();
                }
            }

            if (rotateDirection != 0 && CurrentPage == CharGenPage.Appearance)
                headingDegrees = (headingDegrees + rotateDirection * TurntableDegreesPerSecond * (float)dt + 360f) % 360f;

            var targetZoom = CurrentPage == CharGenPage.Appearance && zoomedIn ? 1f : 0f;
            if (MathF.Abs(zoomFactor - targetZoom) > 1e-4f)
            {
                var step = (float)(dt / ZoomLerpDurationSeconds);
                zoomFactor = MathF.Abs(targetZoom - zoomFactor) <= step
                    ? targetZoom
                    : zoomFactor + MathF.Sign(targetZoom - zoomFactor) * step;
            }

            if (ShowTooltips && !HasActiveModal && !showHelp)
            {
                hoverIdleSeconds += dt;
                if (hoverIdleSeconds >= TooltipDelay)
                {
                    string tip = null;
                    for (var i = tooltipRegions.Count - 1; i >= 0; i--)
                        if (tooltipRegions[i].Rect.Contains(lastMouseX, lastMouseY))
                        {
                            tip = tooltipRegions[i].Tooltip;
                            break;
                        }
                    if (tip == null && root != null)
                    {
                        var hit = root.HitTest(lastMouseX, lastMouseY);
                        for (var cur = hit; cur != null; cur = cur.Parent)
                            if (!string.IsNullOrEmpty(cur.EffectiveTooltipText))
                            {
                                tip = cur.EffectiveTooltipText;
                                break;
                            }
                    }
                    ActiveTooltipText = tip;
                }
            }
            else
                ActiveTooltipText = null;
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
            var inlineId = 0u;
            var rect = previewViewportRect;
            if (RetailLayoutsLoaded)
            {
                if (CurrentPage == CharGenPage.Appearance && appViewportEl != null)
                {
                    inlineId = AppearanceViewportElementId;
                    rect = appViewportEl.Bounds;
                }
                else if (CurrentPage == CharGenPage.Summary && summaryViewportEl != null)
                {
                    inlineId = SummaryViewportElementId;
                    rect = summaryViewportEl.Bounds;
                }
            }

            var showPreview = (RetailLayoutsLoaded || !HasActiveModal)
                && (CurrentPage == CharGenPage.Appearance || CurrentPage == CharGenPage.Summary)
                && rect.Width > 0 && rect.Height > 0;
            if (!showPreview)
                return default;

            // Retail gmCGAppearancePage::SetChoice hides headgear on Face tab only (not when zooming in on Clothes tab).
            var isFacePose = CurrentPage == CharGenPage.Appearance && zoomedIn;
            var hideHeadgear = CurrentPage == CharGenPage.Appearance && !appearanceClothesTab;
            var (setupId, bgSetupId, spec) = Model.BuildAppearanceSpec(hideHeadgear: hideHeadgear);
            var bodyCam = GetPreviewCameraPosition(Model.HeritageGroup, faceZoom: false);
            var faceCam = GetPreviewCameraPosition(Model.HeritageGroup, faceZoom: true);
            var effectiveZoom = CurrentPage == CharGenPage.Appearance ? zoomFactor : 0f;
            var camPos = Vector3.Lerp(bodyCam, faceCam, Math.Clamp(effectiveZoom, 0f, 1f));
            var (animId, animFps) = ResolvePreviewAnimation(isFacePose);
            // Retail gmCGSummaryPage uses an independent gmCG3DView fixed at 180 deg heading.
            var previewHeading = CurrentPage == CharGenPage.Summary ? InitialHeadingDegrees : headingDegrees;
            var previewVersion = (Model.AppearanceVersion << 2) | (isFacePose ? 1 : 0) | (hideHeadgear ? 2 : 0);
            return new CharacterPreviewState(
                Visible: true,
                Viewport: rect,
                SetupId: setupId,
                BackgroundSetupId: bgSetupId,
                AppearanceVersion: previewVersion,
                Appearance: spec,
                HeadingDegrees: previewHeading,
                CameraPosition: camPos,
                IsOlthoi: Model.IsOlthoi,
                InlineElementId: inlineId,
                AnimationId: animId,
                AnimationFps: animFps);
        }

        // Retail gmCG3DView::Initialize / StartAnimation / StopAnimation: MasterDidMapper[7] resolves 0x10000005 (still, 0 FPS in Face mode) and 0x10000006 (30 FPS loop in Clothes/Summary), with HG12/13 overrides.
        private (uint AnimId, float Fps) ResolvePreviewAnimation(bool isFacePose)
        {
            uint enumId;
            if (Model.HeritageGroup == CharGenModel.HeritageOlthoi)
                enumId = CharGenOlthoiSoldierAnimEnum;
            else if (Model.HeritageGroup == CharGenModel.HeritageOlthoiAcid)
                enumId = CharGenOlthoiSpitterAnimEnum;
            else
                enumId = isFacePose ? CharGenStillAnimEnum : CharGenLoopAnimEnum;

            var animId = ResolveUiAssetDid(enumId);
            var fps = isFacePose ? 0f : 30f;
            return (animId, fps);
        }

        private uint ResolveUiAssetDid(uint enumId)
        {
            if (charGenAnimCache.TryGetValue(enumId, out var cached))
                return cached;

            var resolved = 0u;
            if (DatManager.PortalDat != null && DatManager.PortalDat.AllFiles.ContainsKey(MasterDidMapperId))
            {
                var master = DatManager.PortalDat.ReadFromDat<DidMapper>(MasterDidMapperId);
                if (master.ClientEnumToID.TryGetValue(UiAssetMapperEnum, out var uiAssetId) && DatManager.PortalDat.AllFiles.ContainsKey(uiAssetId))
                {
                    var uiAsset = DatManager.PortalDat.ReadFromDat<DidMapper>(uiAssetId);
                    uiAsset.ClientEnumToID.TryGetValue(enumId, out resolved);
                }
            }
            charGenAnimCache[enumId] = resolved;
            return resolved;
        }

        private void RegisterRetailButton(UiElement el, Action onClick)
        {
            if (el == null)
                return;

            el.MouseVisible = true;
            el.Clicked = _ => onClick();
            retailButtons.Add(el);
        }

        private void SelectGenderByIndex(int index)
        {
            var genders = Model.GetGenderKeys();
            if (genders.Count == 0)
                return;

            var chosen = index < genders.Count ? genders[index] : genders[0];
            Model.SetGender((uint)chosen);
        }

        private void ApplyColorWheelSwatch(int swatchIndex)
        {
            var sx = Model.CurrentSex;
            if (sx == null)
                return;

            switch (activeAppearanceCategory)
            {
                case AppearanceCategory.Hair:
                    if (sx.HairColorList.Count > 0)
                        Model.SetHairColor(swatchIndex % sx.HairColorList.Count);
                    break;
                case AppearanceCategory.Eyes:
                    if (sx.EyeColorList.Count > 0)
                        Model.SetEyeColor(swatchIndex % sx.EyeColorList.Count);
                    break;
                case AppearanceCategory.Headgear:
                    if (Model.HeadgearPaletteTemplates.Count > 0)
                        Model.SetHeadgearColor(swatchIndex % Model.HeadgearPaletteTemplates.Count);
                    break;
                case AppearanceCategory.Shirt:
                    if (Model.ShirtPaletteTemplates.Count > 0)
                        Model.SetShirtColor(swatchIndex % Model.ShirtPaletteTemplates.Count);
                    break;
                case AppearanceCategory.Trousers:
                    if (Model.TrousersPaletteTemplates.Count > 0)
                        Model.SetTrousersColor(swatchIndex % Model.TrousersPaletteTemplates.Count);
                    break;
                case AppearanceCategory.Footwear:
                    if (Model.FootwearPaletteTemplates.Count > 0)
                        Model.SetFootwearColor(swatchIndex % Model.FootwearPaletteTemplates.Count);
                    break;
            }
        }

        private void ApplyShadeFraction(double shade)
        {
            shade = Math.Clamp(shade, 0.0, 1.0);
            switch (activeAppearanceCategory)
            {
                case AppearanceCategory.Skin:
                case AppearanceCategory.Nose:
                case AppearanceCategory.Mouth:
                    Model.SetSkinShade(shade);
                    break;
                case AppearanceCategory.Hair:
                    Model.SetHairShade(shade);
                    break;
                case AppearanceCategory.Headgear:
                    Model.SetHeadgearShade(shade);
                    break;
                case AppearanceCategory.Shirt:
                    Model.SetShirtShade(shade);
                    break;
                case AppearanceCategory.Trousers:
                    Model.SetTrousersShade(shade);
                    break;
                case AppearanceCategory.Footwear:
                    Model.SetFootwearShade(shade);
                    break;
            }
        }

        private double GetActiveShadeFraction() => activeAppearanceCategory switch
        {
            AppearanceCategory.Skin or AppearanceCategory.Nose or AppearanceCategory.Mouth => Model.SkinShade,
            AppearanceCategory.Hair => Model.HairShade,
            AppearanceCategory.Headgear => Model.HeadgearShade,
            AppearanceCategory.Shirt => Model.ShirtShade,
            AppearanceCategory.Trousers => Model.TrousersShade,
            AppearanceCategory.Footwear => Model.FootwearShade,
            _ => 0.5
        };

        private string BuildSkillInfoBody(uint skillId, SkillAdvancementClass level)
        {
            var sb = DatManager.PortalDat?.SkillTable?.SkillBaseHash != null
                && DatManager.PortalDat.SkillTable.SkillBaseHash.TryGetValue(skillId, out var entry)
                    ? entry
                    : null;
            if (sb == null || string.IsNullOrWhiteSpace(sb.Description))
            {
                var (tCost, sCost) = Model.GetSkillCosts(skillId);
                return $"Level: {level}   Train Cost: {tCost}   Specialize Cost: {sCost}";
            }

            // Retail gmCGSkillsPage::ShowSkillsText: single newline between description, bonus (two spaces), and Formula.
            var text = sb.Description.Trim();
            if (level == SkillAdvancementClass.Specialized)
                text += "\nSpecialization Bonus  +10";
            else if (level == SkillAdvancementClass.Trained)
                text += "\nTraining Bonus  +5";

            var formula = FormatSkillFormula(sb.Formula);
            if (!string.IsNullOrEmpty(formula))
                text += "\nFormula : " + formula;
            return text;
        }

        private static string FormatSkillFormula(SkillFormula f)
        {
            if (f == null || f.Z == 0)
                return string.Empty;

            var hasA1 = f.Attr1 != 0 && f.X >= 1;
            var hasA2 = f.Attr2 != 0 && f.Y >= 1;
            if (!hasA1 && !hasA2 && f.W == 0)
                return string.Empty;

            var term1 = hasA1
                ? (f.X > 1 ? $"({f.X} x {(PropertyAttribute)f.Attr1})" : ((PropertyAttribute)f.Attr1).ToString())
                : string.Empty;
            var term2 = hasA2
                ? (f.Y > 1 ? $"({f.Y} x {(PropertyAttribute)f.Attr2})" : ((PropertyAttribute)f.Attr2).ToString())
                : string.Empty;

            string body;
            if (hasA1 && hasA2)
                body = $"({term1} + {term2})";
            else if (hasA1)
                body = term1;
            else if (hasA2)
                body = term2;
            else
                body = f.W.ToString();

            if (f.Z != 1)
                body += $" / {f.Z}";
            if (f.W != 0 && (hasA1 || hasA2))
                body += $" +{f.W}";
            return body;
        }

        private (int Count, int ActiveIndex) GetActiveColorWheelRange()
        {
            var sx = Model.CurrentSex;
            if (sx == null)
                return (0, -1);

            return activeAppearanceCategory switch
            {
                AppearanceCategory.Hair => (Math.Min(9, sx.HairColorList.Count), Model.HairColor),
                AppearanceCategory.Eyes => (Math.Min(9, sx.EyeColorList.Count), Model.EyeColor),
                AppearanceCategory.Skin or AppearanceCategory.Nose or AppearanceCategory.Mouth => (sx.SkinPalSet != 0 ? 1 : 0, 0),
                AppearanceCategory.Headgear => (Math.Min(9, Model.HeadgearPaletteTemplates.Count), Model.HeadgearColor),
                AppearanceCategory.Shirt => (Math.Min(9, Model.ShirtPaletteTemplates.Count), Model.ShirtColor),
                AppearanceCategory.Trousers => (Math.Min(9, Model.TrousersPaletteTemplates.Count), Model.TrousersColor),
                AppearanceCategory.Footwear => (Math.Min(9, Model.FootwearPaletteTemplates.Count), Model.FootwearColor),
                _ => (0, -1)
            };
        }

        private void PositionRetailSliderThumbs()
        {
            if (CurrentPage == CharGenPage.Profession)
                foreach (var (attr, _, _, slider, _) in retailAttrRows)
                {
                    if (slider == null || !slider.Visible)
                        continue;
                    var thumb = slider.FindById(0x00000001u);
                    if (thumb == null)
                        continue;
                    // Retail maps attribute slider range over 0..100 (thumb at 10% for attr=10, 100% for attr=100)
                    // and updates thumb position live while typing into the Profession attribute textbox (gmCGProfessionPage.c:668-680).
                    var displayVal = Model.GetAttribute(attr);
                    if (focusedAttrInput == attr && !Model.IsLocked(attr) && int.TryParse(attrInputDraft, out var typedVal))
                        displayVal = Math.Clamp(typedVal, CharGenModel.AttrMin, CharGenModel.AttrMax);
                    var frac = Math.Clamp(displayVal / (float)CharGenModel.AttrMax, 0f, 1f);
                    var travel = Math.Max(0, slider.AuthoredWidth - thumb.AuthoredWidth);
                    thumb.AuthoredX = (int)(travel * frac);
                    thumb.AuthoredY = 0;
                    var fillBar = slider.FindById(0x00000004u);
                    if (fillBar != null)
                        fillBar.AuthoredWidth = Math.Clamp(thumb.AuthoredX + thumb.AuthoredWidth / 2, 0, slider.AuthoredWidth);
                }

            if (CurrentPage == CharGenPage.Appearance && appShadeSliderEl != null)
            {
                var thumb = appShadeSliderEl.FindById(0x00000001u);
                if (thumb != null)
                {
                    // Retail gmCGAppearancePage shade slider maps 0.0 (dark) at top to 1.0 (bright) at bottom without inversion.
                    var frac = (float)Math.Clamp(GetActiveShadeFraction(), 0.0, 1.0);
                    var travel = Math.Max(0, appShadeSliderEl.AuthoredHeight - thumb.AuthoredHeight);
                    thumb.AuthoredX = 0;
                    thumb.AuthoredY = (int)(travel * frac);
                }
            }

            if (CurrentPage == CharGenPage.Skills && skillsScrollEl != null)
            {
                var rows = BuildGroupedSkillRows();
                var listH = skillsListEl != null && skillsListEl.Bounds.Height > 0 ? skillsListEl.Bounds.Height : skillsListEl?.AuthoredHeight ?? 300;
                var visibleRows = Math.Max(1, listH / SkillRowHeight);
                var maxScroll = Math.Max(0, rows.Count - visibleRows);
                skillScrollOffset = Math.Clamp(skillScrollOffset, 0, maxScroll);
                PositionVerticalScrollbarThumb(skillsScrollEl, skillScrollOffset, maxScroll);
            }

            if (CurrentPage == CharGenPage.Summary && summaryScrollEl != null)
            {
                var lines = BuildSummaryLines();
                var listH = summaryListEl != null && summaryListEl.Bounds.Height > 0 ? summaryListEl.Bounds.Height : summaryListEl?.AuthoredHeight ?? 435;
                var visibleRows = Math.Max(1, listH / 20);
                var maxScroll = Math.Max(0, lines.Count - visibleRows);
                summaryScrollOffset = Math.Clamp(summaryScrollOffset, 0, maxScroll);
                PositionVerticalScrollbarThumb(summaryScrollEl, summaryScrollOffset, maxScroll);
            }
        }

        private List<(bool IsHeader, string HeaderTitle, uint SkillId)> BuildGroupedSkillRows()
        {
            var avail = Model.GetAvailableSkills();
            var skillTable = DatManager.PortalDat?.SkillTable?.SkillBaseHash;
            var result = new List<(bool, string, uint)>();
            var spec = avail.Where(id => Model.GetSkillLevel(id) == SkillAdvancementClass.Specialized).ToList();
            var trained = avail.Where(id => Model.GetSkillLevel(id) == SkillAdvancementClass.Trained).ToList();
            var untrainedAll = avail.Where(id => Model.GetSkillLevel(id) != SkillAdvancementClass.Specialized && Model.GetSkillLevel(id) != SkillAdvancementClass.Trained).ToList();
            var usable = untrainedAll.Where(id => skillTable == null || !skillTable.TryGetValue(id, out var sb) || sb.MinLevel <= 1).ToList();
            var unusable = untrainedAll.Where(id => skillTable != null && skillTable.TryGetValue(id, out var sb) && sb.MinLevel > 1).ToList();

            result.Add((true, "Specialized Skills", 0u));
            foreach (var id in spec)
                result.Add((false, null, id));
            result.Add((true, "Trained Skills", 0u));
            foreach (var id in trained)
                result.Add((false, null, id));
            result.Add((true, "Useable Untrained Skills", 0u));
            foreach (var id in usable)
                result.Add((false, null, id));
            result.Add((true, "Unuseable Untrained Skills", 0u));
            foreach (var id in unusable)
                result.Add((false, null, id));
            return result;
        }

        private List<(bool Header, string Left, string Right)> BuildSummaryLines()
        {
            var profName = Model.CurrentHeritage != null && Model.TemplateIndex >= 0 && Model.TemplateIndex < Model.CurrentHeritage.Templates.Count
                ? Model.CurrentHeritage.Templates[Model.TemplateIndex].Name
                : "Custom";
            var lines = new List<(bool, string, string)>
            {
                (false, $"Profession: {profName}", string.Empty),
                (false, $"Gender: {Model.CurrentSex?.Name ?? "?"}", string.Empty),
                (false, $"Heritage: {Model.CurrentHeritage?.Name ?? "?"}", string.Empty),
                (false, $"Starting Town: {Model.GetStartAreaName((int)Model.StartArea)}", string.Empty),
                (true, "Attributes", string.Empty),
                (false, "Strength", Model.GetAttribute(CharGenAttr.Strength).ToString()),
                (false, "Endurance", Model.GetAttribute(CharGenAttr.Endurance).ToString()),
                (false, "Coordination", Model.GetAttribute(CharGenAttr.Coordination).ToString()),
                (false, "Quickness", Model.GetAttribute(CharGenAttr.Quickness).ToString()),
                (false, "Focus", Model.GetAttribute(CharGenAttr.Focus).ToString()),
                (false, "Self", Model.GetAttribute(CharGenAttr.Self).ToString()),
                (false, "Health", ((Model.GetAttribute(CharGenAttr.Endurance) + 1) / 2).ToString()),
                (false, "Stamina", Model.GetAttribute(CharGenAttr.Endurance).ToString()),
                (false, "Mana", Model.GetAttribute(CharGenAttr.Self).ToString()),
                (false, "Skill Credits", Model.RemainingSkillCredits.ToString())
            };

            foreach (var item in BuildGroupedSkillRows())
            {
                if (item.IsHeader)
                    lines.Add((true, item.HeaderTitle, string.Empty));
                else
                    lines.Add((false, Model.GetSkillName(item.SkillId), Model.ComputeSkillScore(item.SkillId).ToString()));
            }

            return lines;
        }

        private static void PositionVerticalScrollbarThumb(UiElement scrollEl, int offset, int maxOffset) =>
            UiElement.SyncVerticalScrollbarThumb(scrollEl, offset, maxOffset);

        private UiColor ResolveSwatchColor(int swatchIdx)
        {
            var sx = Model.CurrentSex;
            if (sx == null)
                return UiColor.Transparent;

            var paletteId = 0u;
            var sampleIdx = -1;
            switch (activeAppearanceCategory)
            {
                case AppearanceCategory.Hair:
                    if (swatchIdx < 0 || swatchIdx >= sx.HairColorList.Count)
                        return UiColor.Transparent;
                    paletteId = sx.HairColorList[swatchIdx];
                    sampleIdx = 0xD0;
                    break;
                case AppearanceCategory.Eyes:
                    if (swatchIdx < 0 || swatchIdx >= sx.EyeColorList.Count)
                        return UiColor.Transparent;
                    paletteId = sx.EyeColorList[swatchIdx];
                    sampleIdx = 0x103;
                    break;
                case AppearanceCategory.Skin:
                case AppearanceCategory.Nose:
                case AppearanceCategory.Mouth:
                    if (swatchIdx != 0 || sx.SkinPalSet == 0)
                        return UiColor.Transparent;
                    paletteId = sx.SkinPalSet;
                    sampleIdx = 0xB0;
                    break;
                case AppearanceCategory.Headgear:
                case AppearanceCategory.Shirt:
                case AppearanceCategory.Trousers:
                case AppearanceCategory.Footwear:
                    var (templates, palSets) = activeAppearanceCategory switch
                    {
                        AppearanceCategory.Headgear => (Model.HeadgearPaletteTemplates, Model.HeadgearPalSetIds),
                        AppearanceCategory.Shirt => (Model.ShirtPaletteTemplates, Model.ShirtPalSetIds),
                        AppearanceCategory.Trousers => (Model.TrousersPaletteTemplates, Model.TrousersPalSetIds),
                        _ => (Model.FootwearPaletteTemplates, Model.FootwearPalSetIds)
                    };
                    if (swatchIdx < 0 || swatchIdx >= templates.Count)
                        return UiColor.Transparent;
                    if (swatchIdx < palSets.Count && TrySamplePaletteColor(palSets[swatchIdx], 0x520, out var clothColor))
                        return clothColor;
                    return PaletteTemplatePreviewColor(templates[swatchIdx]);
                default:
                    return UiColor.Transparent;
            }

            return TrySamplePaletteColor(paletteId, sampleIdx, out var resolved) ? resolved : UiColor.Transparent;
        }

        // Retail gmCGAppearancePage::SetSelection averages the target entry across all palettes in a PaletteSet.
        private static bool TrySamplePaletteColor(uint paletteOrSetId, int sampleIdx, out UiColor color)
        {
            color = UiColor.Transparent;
            if (paletteOrSetId == 0 || DatManager.PortalDat == null || !DatManager.PortalDat.AllFiles.ContainsKey(paletteOrSetId))
                return false;

            if ((paletteOrSetId >> 24) == 0x0Fu)
            {
                var set = DatManager.PortalDat.ReadFromDat<PaletteSet>(paletteOrSetId);
                if (set?.PaletteList == null || set.PaletteList.Count == 0)
                    return false;

                long rSum = 0;
                long gSum = 0;
                long bSum = 0;
                var sampled = 0;
                foreach (var palId in set.PaletteList)
                    if (TrySampleSinglePalette(palId, sampleIdx, out var c))
                    {
                        rSum += c.R;
                        gSum += c.G;
                        bSum += c.B;
                        sampled++;
                    }

                if (sampled == 0)
                    return false;
                color = new UiColor((byte)(rSum / sampled), (byte)(gSum / sampled), (byte)(bSum / sampled), 255);
                return true;
            }

            return TrySampleSinglePalette(paletteOrSetId, sampleIdx, out color);
        }

        private static bool TrySampleSinglePalette(uint paletteId, int sampleIdx, out UiColor color)
        {
            color = UiColor.Transparent;
            if ((paletteId >> 24) != 0x04u || !DatManager.PortalDat.AllFiles.ContainsKey(paletteId))
                return false;

            var pal = DatManager.PortalDat.ReadFromDat<Palette>(paletteId);
            if (pal?.Colors == null || pal.Colors.Count == 0)
                return false;

            var rawIdx = sampleIdx >= 0 ? sampleIdx : pal.Colors.Count / 2;
            var idx = Math.Clamp(pal.Colors.Count == 256 ? rawIdx / 8 : rawIdx, 0, pal.Colors.Count - 1);
            var sample = pal.Colors[idx];
            color = new UiColor((byte)(sample >> 16), (byte)(sample >> 8), (byte)sample, 255);
            return true;
        }

        private static UiColor PaletteTemplatePreviewColor(uint templateId) => (templateId % 9u) switch
        {
            0u => new UiColor(168, 42, 42, 255),
            1u => new UiColor(42, 128, 64, 255),
            2u => new UiColor(48, 86, 168, 255),
            3u => new UiColor(178, 146, 48, 255),
            4u => new UiColor(130, 62, 156, 255),
            5u => new UiColor(48, 148, 152, 255),
            6u => new UiColor(166, 98, 46, 255),
            7u => new UiColor(186, 186, 192, 255),
            _ => new UiColor(58, 58, 66, 255)
        };

        private static string GetRetailNamingConventionStringKey(uint heritageGroup, uint gender)
        {
            var isFemale = gender == 2u;
            return heritageGroup switch
            {
                1u => isFemale ? "ID_CharGen_AluFemaleNames" : "ID_CharGen_AluMaleNames",
                2u => isFemale ? "ID_CharGen_GharuFemaleNames" : "ID_CharGen_GharuMaleNames",
                3u => isFemale ? "ID_CharGen_ShoFemaleNames" : "ID_CharGen_ShoMaleNames",
                4u => isFemale ? "ID_CharGen_ViaFemaleNames" : "ID_CharGen_ViaMaleNames",
                5u or 10u => isFemale ? "ID_CharGen_ShadFemaleNames" : "ID_CharGen_ShadMaleNames",
                6u => isFemale ? "ID_CharGen_GearFemaleNames" : "ID_CharGen_GearMaleNames",
                7u => isFemale ? "ID_CharGen_AunTFemaleNames" : "ID_CharGen_AunTMaleNames",
                8u => isFemale ? "ID_CharGen_LugFemaleNames" : "ID_CharGen_LugMaleNames",
                9u => isFemale ? "ID_CharGen_EmpFemaleNames" : "ID_CharGen_EmpMaleNames",
                11u => isFemale ? "ID_CharGen_UndFemaleNames" : "ID_CharGen_UndMaleNames",
                12u or 13u => isFemale ? "ID_CharGen_OlthoiFemaleNames" : "ID_CharGen_OlthoiMaleNames",
                _ => null
            };
        }

        public static uint ComputeRetailStringHash(string key)
        {
            uint h = 0;
            for (var i = 0; i < key.Length; i++)
            {
                h = (h << 4) + key[i];
                var g = h & 0xF0000000u;
                if (g != 0)
                    h ^= g >> 24;
                h &= ~g;
            }
            return h;
        }

        private UiElement GetActiveScrollableTextElement() => CurrentPage switch
        {
            CharGenPage.Heritage => heritageDescEl,
            CharGenPage.Appearance => appHelpTextEl,
            CharGenPage.Summary => summaryHowToEl,
            _ => null
        };
    }
}
