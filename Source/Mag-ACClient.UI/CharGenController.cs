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
    public sealed class CharGenController : IUiScreen
    {
        public const uint LayoutCharGenMaster = 0x21000038u;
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
        private const uint SkillsDescId = 0x100003FDu;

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
        private UiElement skillsDescEl;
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
        private AppearanceCategory activeAppearanceCategory = AppearanceCategory.Hair;
        private bool zoomedIn = true;
        private float zoomFactor = 1f;
        private float headingDegrees = InitialHeadingDegrees;
        private bool draggingTurntable;
        private int dragStartX;
        private float dragStartHeading;
        private UiRect previewViewportRect;
        private Func<uint, UiFont> currentFontResolver;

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
            CurrentPage = page;
            if (page != CharGenPage.Appearance)
                rotateDirection = 0;

            if (page == CharGenPage.Profession || page == CharGenPage.Summary)
                Model.FitTemplateToCharacter();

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
            if (!Model.IsOlthoi && (Model.RemainingAttributeCredits > 0 || Model.RemainingSkillCredits > 0))
            {
                dialog.ShowConfirm(
                    "Unspent Credits",
                    PregameController.GetRetailString(StrCharGenCreditWarning, $"You have {Model.RemainingAttributeCredits} attribute and {Model.RemainingSkillCredits} skill credits left. Continue anyway?"),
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
                BindScrollableTextButtons(heritageDescEl);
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
                skillsDescEl = sPair.Page.FindById(SkillsDescId);
                if (skillsListEl != null)
                {
                    skillsListEl.ClipChildren = true;
                    skillsListEl.PostCustomDraw = DrawRetailSkillsList;
                }
                if (skillsScrollEl != null)
                {
                    skillsScrollEl.Visible = true;
                    RegisterRetailButton(skillsScrollEl.FindById(0x10000071u), () => skillScrollOffset = Math.Max(0, skillScrollOffset - 1));
                    RegisterRetailButton(skillsScrollEl.FindById(0x10000072u), () => skillScrollOffset++);
                }
            }

            // Page 4 — Appearance.
            if (retailPages.TryGetValue(CharGenPage.Appearance, out var aPair) && aPair.Page != null)
            {
                appFemaleBtnEl = aPair.Page.FindById(AppFemaleBtnId);
                appMaleBtnEl = aPair.Page.FindById(AppMaleBtnId);
                appFaceTabEl = aPair.Page.FindById(AppFaceTabId);
                appClothesTabEl = aPair.Page.FindById(AppClothesTabId);
                appHelpTextEl = aPair.Page.FindById(AppHelpTextId);
                BindScrollableTextButtons(appHelpTextEl);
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
                });
                RegisterRetailButton(appClothesTabEl, () =>
                {
                    appearanceClothesTab = true;
                    // Retail gmCGAppearancePage selects Headgear (0x100003B5) by default when switching to Clothes tab.
                    activeAppearanceCategory = AppearanceCategory.Headgear;
                    zoomedIn = false;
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
                // Retail gmCGAppearancePage::InitializePage permanently hides Skin row spinner arrows (0x1000030A/0x1000030B).
                var skinRowEl = appFacePanelEl?.FindById(0x100003B3u);
                if (skinRowEl != null)
                {
                    RegisterRetailButton(skinRowEl, () => activeAppearanceCategory = AppearanceCategory.Skin);
                    var skinLeft = skinRowEl.FindById(AppSpinnerLeftId);
                    var skinRight = skinRowEl.FindById(AppSpinnerRightId);
                    if (skinLeft != null)
                        skinLeft.Visible = false;
                    if (skinRight != null)
                        skinRight.Visible = false;
                }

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
                BindScrollableTextButtons(summaryHowToEl);
                summaryViewportEl = sumPair.Page.FindById(SummaryViewportElementId);
                if (summaryListEl != null)
                {
                    summaryListEl.ClipChildren = true;
                    summaryListEl.PostCustomDraw = DrawRetailSummaryList;
                }
                if (summaryScrollEl != null)
                {
                    summaryScrollEl.Visible = true;
                    RegisterRetailButton(summaryScrollEl.FindById(0x10000071u), () => summaryScrollOffset = Math.Max(0, summaryScrollOffset - 1));
                    RegisterRetailButton(summaryScrollEl.FindById(0x10000072u), () => summaryScrollOffset++);
                }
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
                        heritageDescEl.TextScrollOffsetPx = 0;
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
                    valEl.Text = editing ? attrInputDraft : Model.GetAttribute(attr).ToString();
                    valEl.SelectionStart = editing && attrInputSelectAll ? 0 : -1;
                    valEl.SelectionEnd = editing && attrInputSelectAll ? valEl.Text.Length : -1;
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
            leftBtn?.SyncButtonState(hasSpinner, hasSpinner && hoveredBtnEl == leftBtn, hasSpinner && pressedBtnEl == leftBtn);
            rightBtn?.SyncButtonState(hasSpinner, hasSpinner && hoveredBtnEl == rightBtn, hasSpinner && pressedBtnEl == rightBtn);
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
                summaryNameEl.Text = placeholder
                    ? prompt
                    : Model.Name + (summaryNameFocused ? "_" : string.Empty);
                // Retail selects ID_CharGen_NamePrompt via UIElement_Text selection highlight (inverts RGB over glyph advance span).
                summaryNameEl.TextColor = UiColor.White;
                summaryNameEl.SelectionStart = placeholder ? 0 : -1;
                summaryNameEl.SelectionEnd = placeholder ? summaryNameEl.Text.Length : -1;
            }

            var howToKey = (Model.HeritageGroup << 4) | (Model.Gender & 0xFu);
            if (summaryHowToEl != null && lastSummaryHowToKey != howToKey)
            {
                lastSummaryHowToKey = howToKey;
                summaryHowToEl.TextScrollOffsetPx = 0;
                var intro = UiElement.ResolveStringTableText(PregameController.PregameStringTableId, StrSummaryHowTo, "Review your character summary and enter your character's name above, then click FINISH.");
                var namesKey = GetRetailNamingConventionStringKey(Model.HeritageGroup, Model.Gender);
                var namesText = namesKey != null
                    ? UiElement.ResolveStringTableText(PregameController.PregameStringTableId, ComputeRetailStringHash(namesKey), string.Empty)
                    : string.Empty;
                var outro = UiElement.ResolveStringTableText(PregameController.PregameStringTableId, StrSummaryHowToEnd, string.Empty);
                summaryHowToEl.Text = string.Concat(intro, namesText, outro);
            }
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
                    // Retail maps attribute slider range over 0..100 (thumb at 10% for attr=10, 100% for attr=100).
                    var frac = Math.Clamp(Model.GetAttribute(attr) / (float)CharGenModel.AttrMax, 0f, 1f);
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
            var fullVisibleRows = Math.Max(1, el.Bounds.Height / rowH);
            var drawRows = Math.Max(1, (el.Bounds.Height + rowH - 1) / rowH);
            var maxScroll = Math.Max(0, rows.Count - fullVisibleRows);
            skillScrollOffset = Math.Clamp(skillScrollOffset, 0, maxScroll);
            var retailGrey = new UiColor(163, 163, 163, 255);

            for (var r = 0; r < drawRows && r + skillScrollOffset < rows.Count; r++)
            {
                var item = rows[r + skillScrollOffset];
                var y = el.Bounds.Y + r * rowH;
                var rowRect = new UiRect(el.Bounds.X, y, el.Bounds.Width, rowH);
                var textY = rowRect.Y + ((rowH >> 1) - (lineH >> 1));
                if (item.IsHeader)
                {
                    list.AddImage(SkillHeaderBgImg, rowRect, new Vector4(0f, 0f, 1f, 1f), UiColor.White, clip);
                    font?.EmitText(list, item.HeaderTitle, rowRect.X + SX(7), textY, SX(175), UiColor.White, null, clip, oneLine: true);
                    font?.EmitText(list, "Skill Level", rowRect.X + SX(232), textY, SX(107), UiColor.White, null, clip, oneLine: true);
                    // Retail gmCGSkillsPage::ShowSkillsText clears the info box when a section header is clicked.
                    var hdrClip = rowRect.Intersect(clip);
                    if (!hdrClip.IsEmpty)
                        regions.Add(new ClickRegion(hdrClip, () => selectedSkillId = 0));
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
            var fullVisibleRows = Math.Max(1, el.Bounds.Height / rowH);
            var drawRows = Math.Max(1, (el.Bounds.Height + rowH - 1) / rowH);
            var maxScroll = Math.Max(0, lines.Count - fullVisibleRows);
            summaryScrollOffset = Math.Clamp(summaryScrollOffset, 0, maxScroll);

            for (var r = 0; r < drawRows && r + summaryScrollOffset < lines.Count; r++)
            {
                var (header, left, right) = lines[r + summaryScrollOffset];
                var y = el.Bounds.Y + r * rowH;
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

        private void BindScrollableTextButtons(UiElement textEl)
        {
            var sb = textEl?.FindTextScrollbar();
            if (sb == null)
                return;

            RegisterRetailButton(sb.FindById(0x10000071u), () => textEl.ScrollText(-48));
            RegisterRetailButton(sb.FindById(0x10000072u), () => textEl.ScrollText(48));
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
            var visibleRows = Math.Max(1, listRect.Height / rowH);
            skillScrollOffset = Math.Clamp(skillScrollOffset, 0, Math.Max(0, avail.Count - visibleRows));
            for (var r = 0; r < visibleRows && r + skillScrollOffset < avail.Count; r++)
            {
                var skillId = avail[r + skillScrollOffset];
                var rowRect = new UiRect(listRect.X, listRect.Y + r * rowH, listRect.Width - 34, rowH - 2);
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

        public bool ContainsPoint(int x, int y) => true;

        public bool HandleMouseDown(int x, int y)
        {
            lastMouseX = x;
            lastMouseY = y;
            if (HasActiveModal)
                return dialog.HandleMouseDown(x, y);

            if (showHelp)
            {
                showHelp = false;
                return true;
            }

            // Custom-drawn inline regions (skill +/- arrows, fallback controls) take priority if hit.
            for (var i = regions.Count - 1; i >= 0; i--)
                if (regions[i].Rect.Contains(x, y))
                {
                    regions[i].OnClick();
                    return true;
                }

            // Retail gmCGSummaryPage 3D preview is fixed at 180 deg and non-draggable; only Appearance turntable drags.
            var activePreviewRect = RetailLayoutsLoaded
                ? (CurrentPage == CharGenPage.Appearance ? appViewportEl?.Bounds ?? default : default)
                : (CurrentPage == CharGenPage.Appearance ? previewViewportRect : default);
            if (!activePreviewRect.IsEmpty && activePreviewRect.Contains(x, y))
            {
                rotateDirection = 0;
                draggingTurntable = true;
                dragStartX = x;
                dragStartHeading = headingDegrees;
                return true;
            }

            if (RetailLayoutsLoaded && root != null)
            {
                if (CurrentPage == CharGenPage.Summary && summaryNameEl != null && summaryNameEl.Visible)
                {
                    if (summaryNameEl.Bounds.Contains(x, y))
                    {
                        summaryNameFocused = true;
                        summaryNamePromptPending = false;
                        return true;
                    }
                    summaryNameFocused = false;
                    if (string.IsNullOrEmpty(Model.Name))
                        summaryNamePromptPending = true;
                }

                if (CurrentPage == CharGenPage.Profession)
                {
                    foreach (var (attr, _, _, slider, valEl) in retailAttrRows)
                    {
                        if (valEl != null && valEl.Visible && valEl.Bounds.Contains(x, y))
                        {
                            if (!Model.IsLocked(attr))
                            {
                                CommitFocusedAttrInput();
                                focusedAttrInput = attr;
                                attrInputDraft = Model.GetAttribute(attr).ToString();
                                attrInputSelectAll = true;
                            }
                            return true;
                        }
                        if (slider != null && slider.Visible && slider.Bounds.Contains(x, y))
                        {
                            CommitFocusedAttrInput();
                            if (!Model.IsLocked(attr))
                            {
                                draggingAttrSlider = attr;
                                ApplyAttrSliderAtX(attr, slider, x);
                            }
                            return true;
                        }
                    }
                    CommitFocusedAttrInput();
                }

                if (CurrentPage == CharGenPage.Appearance && appShadeSliderEl != null && appShadeSliderEl.Visible && appShadeSliderEl.Bounds.Contains(x, y))
                {
                    draggingShadeSlider = true;
                    ApplyShadeSliderAtY(y);
                    return true;
                }

                if (CurrentPage == CharGenPage.Skills && skillsScrollEl != null && skillsScrollEl.Visible && skillsScrollEl.Bounds.Contains(x, y))
                {
                    if (TryBeginListScrollbarInteraction(skillsScrollEl, isSummary: false, x, y))
                        return true;
                }

                if (CurrentPage == CharGenPage.Summary && summaryScrollEl != null && summaryScrollEl.Visible && summaryScrollEl.Bounds.Contains(x, y))
                {
                    if (TryBeginListScrollbarInteraction(summaryScrollEl, isSummary: true, x, y))
                        return true;
                }

                var scrollTextEl = GetActiveScrollableTextElement();
                var textSb = scrollTextEl?.FindTextScrollbar();
                if (textSb != null && textSb.Visible && textSb.Bounds.Contains(x, y))
                {
                    if (TryBeginTextScrollbarInteraction(scrollTextEl, textSb, x, y))
                        return true;
                }

                var btn = FindRetailButtonAt(x, y);
                if (btn != null)
                {
                    if (!btn.Enabled)
                        return true;

                    pressedBtnEl = btn;
                    hoveredBtnEl = btn;

                    // Retail UIElement_Scrollbar enables HotClick (0.5s initial, 0.125s repeat) on scrollbar arrows.
                    if (btn.ElementId == 0x10000071u || btn.ElementId == 0x10000072u)
                    {
                        btn.Clicked?.Invoke(btn);
                        StartRepeat(btn, () => btn.Clicked?.Invoke(btn));
                        pressedBtnEl = null;
                    }

                    foreach (var (tableOrWaveId, soundType) in btn.GetPressSounds())
                        UiSoundTriggered?.Invoke(tableOrWaveId, soundType);
                    return true;
                }
            }

            return true;
        }

        public void HandleMouseMove(int x, int y)
        {
            lastMouseX = x;
            lastMouseY = y;
            if (HasActiveModal)
            {
                hoveredBtnEl = null;
                dialog.HandleMouseMove(x, y);
                return;
            }

            if (draggingTurntable)
            {
                headingDegrees = (dragStartHeading - (x - dragStartX) * 0.75f) % 360f;
                if (headingDegrees < 0f)
                    headingDegrees += 360f;
                return;
            }

            if (draggingAttrSlider is CharGenAttr attr)
            {
                foreach (var row in retailAttrRows)
                    if (row.Attr == attr && row.Slider != null)
                    {
                        ApplyAttrSliderAtX(attr, row.Slider, x);
                        return;
                    }
            }

            if (draggingShadeSlider && appShadeSliderEl != null)
            {
                ApplyShadeSliderAtY(y);
                return;
            }

            if (draggingTextScrollEl != null)
            {
                DragTextScrollbar(draggingTextScrollEl, x, y);
                return;
            }

            if (draggingListScroll == 1 && skillsScrollEl != null)
            {
                DragListScrollbar(skillsScrollEl, isSummary: false, x, y);
                return;
            }

            if (draggingListScroll == 2 && summaryScrollEl != null)
            {
                DragListScrollbar(summaryScrollEl, isSummary: true, x, y);
                return;
            }

            if (RetailLayoutsLoaded)
                hoveredBtnEl = FindRetailButtonAt(x, y);
        }

        public void HandleMouseUp()
        {
            draggingTurntable = false;
            draggingAttrSlider = null;
            draggingShadeSlider = false;
            draggingTextScrollEl = null;
            draggingListScroll = 0;
            repeatAction = null;
            repeatElement = null;

            if (HasActiveModal)
            {
                dialog.HandleMouseUp(lastMouseX, lastMouseY);
                return;
            }

            var released = pressedBtnEl;
            pressedBtnEl = null;
            if (released != null && released.Enabled && FindRetailButtonAt(lastMouseX, lastMouseY) == released)
                released.Clicked?.Invoke(released);
        }

        public bool HandleScroll(int x, int y, int delta)
        {
            if (HasActiveModal)
                return true;

            var scrollTextEl = GetActiveScrollableTextElement();
            if (scrollTextEl != null && scrollTextEl.Bounds.Contains(x, y) && scrollTextEl.MaxTextScrollPx > 0)
            {
                scrollTextEl.ScrollText(-delta * 48);
                return true;
            }

            if (CurrentPage == CharGenPage.Skills)
            {
                skillScrollOffset = Math.Max(0, skillScrollOffset - delta * 2);
                return true;
            }
            if (CurrentPage == CharGenPage.Summary)
            {
                summaryScrollOffset = Math.Max(0, summaryScrollOffset - delta * 2);
                return true;
            }
            return false;
        }

        public bool HandleChar(char c)
        {
            if (HasActiveModal)
                return dialog.HandleChar(c);

            if (showHelp && c == '\x1B')
            {
                showHelp = false;
                return true;
            }

            // Retail gmCharGenMainUI::ListenToGlobalMessage maps Escape directly to DoExit() from any page.
            if (c == '\x1B')
            {
                if (focusedAttrInput.HasValue)
                {
                    focusedAttrInput = null;
                    return true;
                }
                RequestExitConfirmation();
                return true;
            }

            if (CurrentPage == CharGenPage.Profession && focusedAttrInput is CharGenAttr editAttr)
            {
                if (c == '\r' || c == '\n')
                {
                    CommitFocusedAttrInput();
                    return true;
                }
                if (c == '\b')
                {
                    if (attrInputSelectAll)
                    {
                        attrInputDraft = string.Empty;
                        attrInputSelectAll = false;
                    }
                    else if (attrInputDraft.Length > 0)
                        attrInputDraft = attrInputDraft.Substring(0, attrInputDraft.Length - 1);
                    return true;
                }
                if (c >= '0' && c <= '9')
                {
                    if (attrInputSelectAll)
                    {
                        attrInputDraft = string.Empty;
                        attrInputSelectAll = false;
                    }
                    if (attrInputDraft.Length < 3)
                        attrInputDraft += c;
                    return true;
                }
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
                    summaryNameFocused = true;
                    summaryNamePromptPending = false;
                    if (Model.Name.Length > 0)
                        Model.SetRawNameDraft(Model.Name.Substring(0, Model.Name.Length - 1));
                    return true;
                }
                // Retail NameInputFilter accepts ASCII letters, space, hyphen, and apostrophe; >32 chars triggers ID_CharGen_NameTooLong.
                if ((c < 128 && char.IsAsciiLetter(c)) || c == ' ' || c == '-' || c == '\'')
                {
                    summaryNameFocused = true;
                    summaryNamePromptPending = false;
                    if (Model.Name.Length >= MaxCharacterNameLength)
                    {
                        ShowError("Name Too Long", PregameController.GetRetailString(ComputeRetailStringHash("ID_CharGen_NameTooLong"), "Character names cannot exceed 32 characters."));
                        return true;
                    }
                    Model.SetRawNameDraft(Model.Name + c);
                    return true;
                }
            }

            return false;
        }

        private void CommitFocusedAttrInput()
        {
            if (focusedAttrInput is not CharGenAttr attr)
                return;

            focusedAttrInput = null;
            attrInputSelectAll = false;
            if (!Model.IsLocked(attr) && int.TryParse(attrInputDraft, out var parsed))
            {
                Model.SetAttribute(attr, Math.Clamp(parsed, CharGenModel.AttrMin, CharGenModel.AttrMax));
                Model.FitTemplateToCharacter();
            }
        }

        private void StartRepeat(UiElement target, Action action)
        {
            repeatElement = target;
            repeatAction = action;
            repeatHoldElapsed = 0.0;
            repeatNextFire = 0.5;
        }

        private void ApplyAttrSliderAtX(CharGenAttr attr, UiElement slider, int x)
        {
            if (slider.Bounds.Width <= 0 || Model.IsLocked(attr))
                return;

            // Retail UIElement_Scrollbar::PointToPosition centers on thumb half-width.
            var thumb = slider.FindById(0x00000001u);
            var thumbW = thumb != null ? thumb.Bounds.Width : 0;
            var activeW = Math.Max(1, slider.Bounds.Width - thumbW);
            var frac = Math.Clamp((x - slider.Bounds.X - thumbW * 0.5f) / activeW, 0f, 1f);
            var targetVal = Math.Clamp((int)MathF.Round(frac * CharGenModel.AttrMax), CharGenModel.AttrMin, CharGenModel.AttrMax);
            Model.SetAttribute(attr, targetVal);
            Model.FitTemplateToCharacter();
        }

        private void ApplyShadeSliderAtY(int y)
        {
            if (appShadeSliderEl == null || appShadeSliderEl.Bounds.Height <= 0)
                return;

            var thumb = appShadeSliderEl.FindById(0x00000001u);
            var thumbH = thumb != null ? thumb.Bounds.Height : 0;
            var activeH = Math.Max(1, appShadeSliderEl.Bounds.Height - thumbH);
            var frac = Math.Clamp((y - appShadeSliderEl.Bounds.Y - thumbH * 0.5f) / activeH, 0f, 1f);
            ApplyShadeFraction(frac);
        }

        private bool TryBeginListScrollbarInteraction(UiElement scrollEl, bool isSummary, int x, int y)
        {
            var upBtn = scrollEl.FindById(0x10000072u);
            var downBtn = scrollEl.FindById(0x10000071u);
            if ((upBtn != null && upBtn.Bounds.Contains(x, y)) || (downBtn != null && downBtn.Bounds.Contains(x, y)))
                return false;

            var thumb = scrollEl.FindById(0x00000001u);
            if (thumb != null && thumb.Visible && thumb.Bounds.Contains(x, y))
            {
                draggingListScroll = isSummary ? 2 : 1;
                scrollDragGrabY = y;
                scrollDragResetOffset = isSummary ? summaryScrollOffset : skillScrollOffset;
                scrollDragCenterX = scrollEl.Bounds.X + scrollEl.Bounds.Width / 2;
                return true;
            }

            // Retail UIElement_Scrollbar::HandlePageClick pages up/down when clicking the track above or below the thumb.
            var pageDir = thumb != null && y < thumb.Bounds.Y ? -1 : 1;
            Action pageStep = () => PageListScrollbar(isSummary, pageDir);
            pageStep();
            StartRepeat(scrollEl, pageStep);
            return true;
        }

        private void PageListScrollbar(bool isSummary, int dir)
        {
            if (!isSummary)
            {
                var rows = BuildGroupedSkillRows();
                var listH = skillsListEl != null && skillsListEl.Bounds.Height > 0 ? skillsListEl.Bounds.Height : skillsListEl?.AuthoredHeight ?? 300;
                var visibleRows = Math.Max(1, listH / SkillRowHeight);
                var maxScroll = Math.Max(0, rows.Count - visibleRows);
                skillScrollOffset = Math.Clamp(skillScrollOffset + dir * Math.Max(1, visibleRows - 1), 0, maxScroll);
            }
            else
            {
                var lines = BuildSummaryLines();
                var listH = summaryListEl != null && summaryListEl.Bounds.Height > 0 ? summaryListEl.Bounds.Height : summaryListEl?.AuthoredHeight ?? 435;
                var visibleRows = Math.Max(1, listH / 20);
                var maxScroll = Math.Max(0, lines.Count - visibleRows);
                summaryScrollOffset = Math.Clamp(summaryScrollOffset + dir * Math.Max(1, visibleRows - 1), 0, maxScroll);
            }
        }

        private void DragListScrollbar(UiElement scrollEl, bool isSummary, int x, int y)
        {
            // Retail UIElement_Scrollbar::ScrollNPixelsFromReset snaps back if cursor pulls >100px off-axis.
            if (Math.Abs(x - scrollDragCenterX) > 100)
            {
                if (isSummary)
                    summaryScrollOffset = scrollDragResetOffset;
                else
                    skillScrollOffset = scrollDragResetOffset;
                return;
            }

            var btnA = scrollEl.FindById(0x10000072u);
            var btnB = scrollEl.FindById(0x10000071u);
            var topBtn = btnA != null && btnB != null ? (btnA.Bounds.Y <= btnB.Bounds.Y ? btnA : btnB) : btnA ?? btnB;
            var botBtn = btnA != null && btnB != null ? (btnA.Bounds.Y <= btnB.Bounds.Y ? btnB : btnA) : null;
            var thumb = scrollEl.FindById(0x00000001u);
            var trackTop = topBtn != null ? topBtn.Bounds.Bottom : scrollEl.Bounds.Y;
            var trackBottom = botBtn != null ? botBtn.Bounds.Y : scrollEl.Bounds.Bottom;
            var activeH = Math.Max(1, trackBottom - trackTop - (thumb?.Bounds.Height ?? 0));
            var deltaFrac = (y - scrollDragGrabY) / (float)activeH;

            if (!isSummary)
            {
                var rows = BuildGroupedSkillRows();
                var listH = skillsListEl != null && skillsListEl.Bounds.Height > 0 ? skillsListEl.Bounds.Height : skillsListEl?.AuthoredHeight ?? 300;
                var visibleRows = Math.Max(1, listH / SkillRowHeight);
                var maxScroll = Math.Max(0, rows.Count - visibleRows);
                skillScrollOffset = Math.Clamp(scrollDragResetOffset + (int)MathF.Round(deltaFrac * maxScroll), 0, maxScroll);
            }
            else
            {
                var lines = BuildSummaryLines();
                var listH = summaryListEl != null && summaryListEl.Bounds.Height > 0 ? summaryListEl.Bounds.Height : summaryListEl?.AuthoredHeight ?? 435;
                var visibleRows = Math.Max(1, listH / 20);
                var maxScroll = Math.Max(0, lines.Count - visibleRows);
                summaryScrollOffset = Math.Clamp(scrollDragResetOffset + (int)MathF.Round(deltaFrac * maxScroll), 0, maxScroll);
            }
        }

        private bool TryBeginTextScrollbarInteraction(UiElement textEl, UiElement textSb, int x, int y)
        {
            var upBtn = textSb.FindById(0x10000072u);
            var downBtn = textSb.FindById(0x10000071u);
            if ((upBtn != null && upBtn.Bounds.Contains(x, y)) || (downBtn != null && downBtn.Bounds.Contains(x, y)))
                return false;

            var thumb = textSb.FindById(0x00000001u);
            if (thumb != null && thumb.Visible && thumb.Bounds.Contains(x, y))
            {
                draggingTextScrollEl = textEl;
                scrollDragGrabY = y;
                scrollDragResetOffset = textEl.TextScrollOffsetPx;
                scrollDragCenterX = textSb.Bounds.X + textSb.Bounds.Width / 2;
                return true;
            }

            var pageDir = thumb != null && y < thumb.Bounds.Y ? -1 : 1;
            var pagePx = Math.Max(48, textEl.Bounds.Height - 24);
            Action pageStep = () => textEl.ScrollText(pageDir * pagePx);
            pageStep();
            StartRepeat(textSb, pageStep);
            return true;
        }

        private void DragTextScrollbar(UiElement textEl, int x, int y)
        {
            var sb = textEl.FindTextScrollbar();
            if (sb == null || textEl.MaxTextScrollPx <= 0)
                return;

            if (Math.Abs(x - scrollDragCenterX) > 100)
            {
                textEl.TextScrollOffsetPx = scrollDragResetOffset;
                return;
            }

            var btnA = sb.FindById(0x10000072u);
            var btnB = sb.FindById(0x10000071u);
            var topBtn = btnA != null && btnB != null ? (btnA.Bounds.Y <= btnB.Bounds.Y ? btnA : btnB) : btnA ?? btnB;
            var botBtn = btnA != null && btnB != null ? (btnA.Bounds.Y <= btnB.Bounds.Y ? btnB : btnA) : null;
            var thumb = sb.FindById(0x00000001u);
            var trackTop = topBtn != null ? topBtn.Bounds.Bottom : sb.Bounds.Y;
            var trackBottom = botBtn != null ? botBtn.Bounds.Y : sb.Bounds.Bottom;
            var activeH = Math.Max(1, trackBottom - trackTop - (thumb?.Bounds.Height ?? 0));
            var deltaPx = (int)MathF.Round((y - scrollDragGrabY) / (float)activeH * textEl.MaxTextScrollPx);
            textEl.TextScrollOffsetPx = Math.Clamp(scrollDragResetOffset + deltaPx, 0, textEl.MaxTextScrollPx);
        }

        private UiElement FindRetailButtonAt(int x, int y)
        {
            var hit = root?.HitTest(x, y);
            for (var cur = hit; cur != null; cur = cur.Parent)
                if (retailButtons.Contains(cur))
                    return cur;
            return null;
        }
    }
}
