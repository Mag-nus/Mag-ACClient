using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Numerics;
using System.Text;

using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using Mag_ACClient.Assets;
using Mag_ACClient.Mods;

namespace Mag_ACClient.UI
{
    /// <summary>
    /// Mounts the retail End-of-Retail floaty HUD LayoutDescs (Vitals 0x2100006C, Radar 0x21000074, Chat 0x2100006F, Toolbar 0x21000070, Panels 0x2100006E)
    /// and binds live game state and input to their child elements.
    /// </summary>
    public sealed partial class HudController : IUiScreen
    {
        public const uint LayoutMainHud = 0x21000005u;
        public const uint LayoutVitals = 0x2100006Cu;
        public const uint LayoutSideBySideVitals = 0x21000075u;
        public const uint LayoutEnvironment = 0x2100006Du;
        public const uint LayoutChat = 0x2100006Fu;
        public const uint LayoutFloatyChat = 0x2100005Bu;
        public const uint LayoutRadar = 0x21000074u;
        public const uint LayoutToolbar = 0x21000070u;
        public const uint LayoutExamine = 0x2100006Bu;
        public const uint LayoutPanels = 0x2100006Eu;
        public const uint LayoutSecureTrade = 0x2100000Du;
        public const uint LayoutVendor = 0x21000012u;
        public const uint LayoutInventory = 0x21000022u;
        public const uint LayoutPaperdoll = 0x21000024u;
        public const uint LayoutMapWindow = 0x21000027u;
        public const uint LayoutSpellbook = 0x21000032u;
        public const uint LayoutKeyboard = 0x21000009u;
        public const uint LayoutSalvage = 0x2100000Cu;
        public const uint LayoutSlumlord = 0x2100000Eu;
        public const uint LayoutHouse = 0x21000025u;
        public const uint LayoutBarber = 0x21000068u;
        public const uint LayoutMiniGame = 0x2100001Fu;
        public const uint DefaultFontId = 0x40000001u;
        public const uint BarberViewportElementId = 0x1000059Bu;
        public const uint ExamineCreatureViewportElementId = 0x10000148u;

        // Retail child ElementIds inside the EoR floaty layouts.
        private const uint VitalsRootId = 0x100005F9u;
        private const uint SideBySideVitalsRootId = 0x100006D4u;
        private const uint HpMeterId = 0x100000E6u;
        private const uint StamMeterId = 0x100000ECu;
        private const uint ManaMeterId = 0x100000EEu;
        private const uint MeterFillId = 0x2u;
        private const uint HpTextId = 0x100000EBu;
        private const uint StamTextId = 0x100000EDu;
        private const uint ManaTextId = 0x100000EFu;
        private const uint VitalsOrnamentId = 0x100004A9u;

        // Retail Examine (0x2100006B), Book (0x10000182), Vendor (0x10000062), and SecureTrade (0x1000005F / 0x2100000D) ElementIds.
        private const uint ExamineRootId = 0x100005F2u;
        private const uint ExamineTitleId = 0x1000012Du;
        private const uint ExamineCloseBtnId = 0x100005F3u;
        private const uint ExamineItemPageId = 0x1000012Eu;
        private const uint ExamineCreaturePageId = 0x10000140u;
        private const uint ExamineSpellPageId = 0x10000153u;
        private const uint ExamineIconId = 0x1000013Au;
        private const uint ExamineBodyTextId = 0x1000013Cu;
        private const uint ExamineInscriptionBoxId = 0x1000013Eu;
        private const uint ExamineSignatureId = 0x1000013Fu;
        private const uint ExamineInscriptionPlaceholderState = 0x10000050u;
        private const uint ExamineCreatureStatsListId = 0x10000149u;
        private const uint ExamineCreatureLevelId = 0x1000014Cu;
        private const uint ExamineCreatureSubpanelId = 0x1000014Du;
        private const uint ExamineCreatureSpeciesId = 0x1000014Eu;
        private const uint ExamineCharSubpanelId = 0x1000014Fu;
        private const uint ExamineCharHeritageId = 0x10000150u;
        private const uint ExamineCharProfessionId = 0x10000151u;
        private const uint ExamineCharPkId = 0x10000152u;
        private const uint ExamineCharAllegianceId = 0x1000053Au;
        private const uint ExamineCreatureExtraListId = 0x10000335u;
        private const uint ExamineSpellSchoolId = 0x1000015Eu;
        private const uint ExamineSpellIconId = 0x1000015Fu;
        private const uint ExamineSpellManaId = 0x10000160u;
        private const uint ExamineSpellDurationId = 0x10000161u;
        private const uint ExamineSpellRangeId = 0x10000162u;
        private const uint ExamineSpellTextId = 0x10000163u;
        private const uint ExamineSpellFormulaListId = 0x1000032Du;
        private const uint ExamineScrollGutterId = 0x100005F8u;

        // Retail Book panel (<PANS> -> 0x10000182).
        private const uint PanelsBookSlotId = 0x10000182u;
        private const uint PanelsMiniGameSlotId = 0x10000188u;
        private const uint MiniGameBoardGridId = 0x10000174u;
        private const uint MiniGameResignBtnId = 0x10000175u;
        private const uint MiniGamePassBtnId = 0x10000176u;
        private const uint MiniGameStalemateBtnId = 0x10000177u;
        private const uint BookTitleId = 0x1000010Fu;
        private const uint BookTextId = 0x10000111u;
        private const uint BookPrevBtnId = 0x10000114u;
        private const uint BookNextBtnId = 0x10000115u;
        private const uint BookPageMenuId = 0x10000470u;
        private const uint BookAuthorId = 0x10000473u;
        private const uint BookPageNumberId = 0x1000047Bu;

        // Retail Vendor panel (<ENVP> -> 0x10000062).
        private const uint VendorPageId = 0x10000062u;
        private const uint VendorTabItemsId = 0x100000B9u;
        private const uint VendorTabBuyingId = 0x100000BAu;
        private const uint VendorTabSellingId = 0x100000BBu;
        private const uint VendorPageItemsId = 0x100000BCu;
        private const uint VendorStockListId = 0x100000BDu;
        private const uint VendorStockScrollId = 0x100000BEu;
        private const uint VendorCategoryMenuId = 0x100000BFu;
        private const uint VendorCategoryDisplayId = 0x1000034Du;
        private const uint VendorSelectedNameId = 0x100000C0u;
        private const uint VendorSelectedCostId = 0x100000C1u;
        private const uint VendorBuyNowBtnId = 0x100000C2u;
        private const uint VendorAddToBuyBtnId = 0x100000C3u;
        private const uint VendorPageBuyingId = 0x100000C4u;
        private const uint VendorBuyListId = 0x100000C5u;
        private const uint VendorBuyScrollId = 0x100000C6u;
        private const uint VendorBuyTotalId = 0x100000C7u;
        private const uint VendorBuyPurseId = 0x100000C8u;
        private const uint VendorBuyItemBtnId = 0x100000C9u;
        private const uint VendorBuyAllBtnId = 0x100000CAu;
        private const uint VendorBuyClearItemBtnId = 0x100000CBu;
        private const uint VendorBuyClearListBtnId = 0x100000CCu;
        private const uint VendorPageSellingId = 0x100000CDu;
        private const uint VendorSellListId = 0x100000CEu;
        private const uint VendorSellScrollId = 0x100000CFu;
        private const uint VendorSellTotalId = 0x100000D0u;
        private const uint VendorSellPurseId = 0x100000D1u;
        private const uint VendorSellItemBtnId = 0x100000D2u;
        private const uint VendorSellAllBtnId = 0x100000D3u;
        private const uint VendorSellClearItemBtnId = 0x100000D4u;
        private const uint VendorSellClearListBtnId = 0x100000D5u;
        private const uint VendorCloseBtnId = 0x100000D6u;
        private const uint HorizScrollLeftBtnId = 0x1000036Cu;
        private const uint HorizScrollRightBtnId = 0x1000036Bu;
        private const uint ScrollThumbId = 1u;

        // Retail Secure Trade (<ENVP> -> 0x1000005F / standalone 0x2100000D root 0x1000007A).
        private const uint SecureTradePageId = 0x1000005Fu;
        private const uint TradeRootId = 0x1000007Au;
        private const uint TradePartnerNameId = 0x1000007Eu;
        private const uint TradePartnerIndicatorId = 0x1000007Fu;
        private const uint TradePartnerTotalId = 0x10000080u;
        private const uint TradePartnerListId = 0x10000081u;
        private const uint TradeAcceptButtonId = 0x10000086u;
        private const uint TradeSelfTotalId = 0x10000087u;
        private const uint TradeSelfListId = 0x10000088u;
        private const uint TradeClearAllId = 0x1000008Au;
        private const uint TradeCloseId = 0x1000008Bu;
        private const uint MapWindowRootId = 0x100001F2u;
        private const uint SelectionBorderTextureId = 0x06000F7Eu;

        private const uint RadarRootId = 0x100006D3u;
        private const uint RadarDiscId = 0x1000003Fu;
        private const uint RadarCoordsId = 0x1000003Eu;
        private const uint RadarNorthId = 0x10000040u;
        private const uint RadarEastId = 0x10000041u;
        private const uint RadarSouthId = 0x10000042u;
        private const uint RadarWestId = 0x10000043u;
        private const uint RadarLockBtnId = 0x10000619u;
        private const uint RadarLockStateLocked = 0x10000063u;
        private const uint RadarLockStateUnlocked = 0x10000064u;
        private const uint RadarDragId = 0x100006A3u;

        private const uint ChatRootId = 0x10000600u;
        private const uint ChatLogTextId = 0x10000011u;
        private const uint ChatScrollbarId = 0x10000012u;
        private const uint ChatEntryId = 0x10000016u;
        private const uint ChatTargetMenuBtnId = 0x10000014u;
        private const uint ChatSendBtnId = 0x10000019u;
        private const uint ChatMaximizeBtnId = 0x1000046Fu;
        private const uint ChatMaximizeStateExpanded = 0x10000047u;
        private const uint ChatMaximizeStateRestored = 0x10000048u;
        private const uint ChatUnreadArrowId = 0x1000048Cu;
        private static readonly uint[] ChatLampButtonIds = { 0x10000522u, 0x10000523u, 0x10000524u, 0x10000525u };
        private static readonly uint[] FloatingChatRootIds = { 0x10000505u, 0x1000050Eu, 0x1000050Fu, 0x10000510u };
        private const uint FloatingChatCloseBtnId = 0x100004EAu;
        private const uint FloatingChatTitleId = 0x100004D9u;
        public const uint SmallFontId = 0x40000008u;
        public const uint LargeFontId = 0x4000000Cu;

        private const uint ToolbarRootId = 0x10000602u;
        private const uint TargetNameId = 0x1000019Fu;
        private const uint TargetGlowId = 0x100001A0u;
        private const uint TargetHealthId = 0x100001A1u;
        private const uint TargetItemManaId = 0x100001A2u;
        private const uint TargetStackEntryId = 0x100001A3u;
        private const uint TargetStackSliderId = 0x100001A4u;
        private const uint TabSocialId = 0x10000197u;
        private const uint TabMagicId = 0x10000198u;
        private const uint TabCharId = 0x10000199u;
        private const uint TabJournalId = 0x1000055Au;
        private const uint TabMapId = 0x1000019Au;
        private const uint TabOptionsId = 0x1000019Bu;
        private const uint TabInventoryId = 0x100001B1u;
        private const uint ToolbarInvDragOverlayId = 0x1000046Cu;
        private const uint ToolbarInvDragAcceptState = 0x10000046u;
        private const uint ToolbarSelFieldId = 0x1000019Eu;
        private const uint ToolbarSelFieldHealthState = 0x1000000Bu;
        private const uint ToolbarSelFieldStackState = 0x1000000Cu;
        private const uint ToolbarUseBtnId = 0x1000019Du;
        private const uint ToolbarExamineBtnId = 0x100001A5u;
        private const uint ToolbarStancePeaceId = 0x10000192u;
        private const uint ToolbarStanceMeleeId = 0x10000193u;
        private const uint ToolbarStanceMissileId = 0x10000194u;
        private const uint ToolbarStanceMagicId = 0x10000195u;
        private static readonly uint[] ToolbarShortcutSlotIds =
        {
            0x100001A7u, 0x100001A8u, 0x100001A9u, 0x100001AAu, 0x100001ABu,
            0x100001ACu, 0x100001ADu, 0x100001AEu, 0x100001AFu,
            0x100006B7u, 0x100006B8u, 0x100006B9u, 0x100006BAu, 0x100006BBu,
            0x100006BCu, 0x100006BDu, 0x100006BEu, 0x100006BFu
        };

        // Retail Combat Bar (<COMB> 0x100006B5 -> CombatWindow 0x1000005C & SpellcastingPanel 0x10000061).
        private const uint CombPanelRootId = 0x100006B5u;
        private const uint CombatWindowPageId = 0x1000005Cu;
        private const uint SpellcastingPageId = 0x10000061u;
        private const uint CombatStateMelee = 0x10000003u;
        private const uint CombatStateMissile = 0x10000004u;
        private const uint CombatDesiredPowerId = 0x1000004Fu;
        private const uint CombatActualPowerId = 0x10000050u;
        private const uint CombatRecklessnessId = 0x100005EFu;
        private const uint CombatOptAutoRepeatId = 0x10000053u;
        private const uint CombatOptAutoTargetId = 0x10000054u;
        private const uint CombatOptKeepInViewId = 0x10000055u;
        private const uint CombatHeightHighId = 0x10000057u;
        private const uint CombatHeightMediumId = 0x10000058u;
        private const uint CombatHeightLowId = 0x10000059u;

        // Retail Power Bar (<PBAR> 0x10000613).
        private const uint PowerBarRootId = 0x10000613u;
        private const uint PowerBarMeterId = 0x10000034u;
        private const uint PowerBarTextId = 0x10000035u;
        private const uint PowerBarRecklessnessId = 0x100005EEu;
        private const uint PowerBarStateJump = 0x10000042u;
        private const uint PowerBarStateAdvMelee = 0x10000043u;
        private const uint PowerBarStateAdvOther = 0x10000044u;

        // Retail Indicators (<INDI> 0x10000611), Effects panels (0x10000184/185), & Vitae panel (0x1000018A -> 0x100001C3).
        private const uint IndicatorsRootId = 0x10000611u;
        private const uint MiniGameLampId = 0x100000F3u;
        private const uint VitaeLampId = 0x100000F4u;
        private const uint BuffsLampId = 0x100000F5u;
        private const uint DebuffsLampId = 0x100000F6u;
        private const uint BurdenLampId = 0x100000F7u;
        private const uint LinkLampId = 0x100000F8u;
        private const uint IndicatorsLogoutBtnId = 0x100000FAu;
        private const uint BurdenStateUnder = 0x0Eu;
        private const uint BurdenStateOver = 0x0Fu;
        private const uint BurdenStateWayOver = 0x10u;
        private const uint LinkStateGood = 0x11u;
        private const uint LinkStateYellow = 0x12u;
        private const uint LinkStateWarn = 0x13u;
        private const uint LinkStateDead = 0x14u;
        private const uint PanelsBuffsSlotId = 0x10000184u;
        private const uint PanelsDebuffsSlotId = 0x10000185u;
        private const uint EffectsListBoxId = 0x10000123u;
        private const uint EffectsListScrollId = 0x10000124u;
        private const uint EffectsInfoTextId = 0x10000126u;
        private const uint PanelsVitaeSlotId = 0x1000018Au;
        private const uint VitaeMainTextId = 0x100001C3u;
        private const uint PanelsLinkStatusSlotId = 0x10000187u;
        private const uint LinkStatusMainTextId = 0x10000169u;

        // Retail Spellbook (0x100002AC), SpellComponent (0x10000464), and SpellcastingPanel (0x10000061 -> 0x100000A2) ElementIds.
        private const uint SpellbookListId = 0x10000295u;
        private const uint SpellbookScrollId = 0x10000296u;
        private const uint SpellbookDeleteBtnId = 0x100002A5u;
        private const uint SpellComponentListId = 0x10000464u;
        private const uint SpellComponentScrollId = 0x10000465u;

        // Retail Character Skills header and Options checkbox/slider/divider texture DataIds.
        private const uint SkillGroupHeaderTexId = 0x06000F90u;
        private const uint OptionsCheckboxOffTexId = 0x06004D15u;
        private const uint OptionsCheckboxOnTexId = 0x06004D17u;
        private const uint OptionsDividerTexId = 0x060012C5u;
        private const uint OptionsSliderTrackTexId = 0x06001285u;
        private const uint OptionsSliderThumbTexId = 0x06001286u;
        private static readonly (uint ElementId, SpellBookFilterOptions Bit, string Tooltip)[] SpellbookSchoolButtons =
        {
            (0x10000298u, SpellBookFilterOptions.Creature, "Creature Enchantment"),
            (0x10000299u, SpellBookFilterOptions.Item, "Item Enchantment"),
            (0x1000029Au, SpellBookFilterOptions.Life, "Life Magic"),
            (0x1000029Bu, SpellBookFilterOptions.War, "War Magic"),
            (0x100005C0u, SpellBookFilterOptions.Void, "Void Magic")
        };
        private static readonly (uint ElementId, SpellBookFilterOptions Bit, string Tooltip)[] SpellbookLevelButtons =
        {
            (0x1000029Cu, SpellBookFilterOptions.Level1, "Level 1 Spells"),
            (0x1000029Du, SpellBookFilterOptions.Level2, "Level 2 Spells"),
            (0x1000029Eu, SpellBookFilterOptions.Level3, "Level 3 Spells"),
            (0x1000029Fu, SpellBookFilterOptions.Level4, "Level 4 Spells"),
            (0x100002A0u, SpellBookFilterOptions.Level5, "Level 5 Spells"),
            (0x100002A1u, SpellBookFilterOptions.Level6, "Level 6 Spells"),
            (0x100002A2u, SpellBookFilterOptions.Level7, "Level 7 Spells"),
            (0x1000054Eu, SpellBookFilterOptions.Level8, "Level 8 Spells")
        };
        private static readonly string[] ComponentCategoryNames =
        {
            "Scarabs", "Herbs", "Gems", "Alchemical", "Talismans", "Tapers", "Peas"
        };
        private const uint SpellcastingBackgroundId = 0x100000A0u;
        private const uint SpellcastingCaptionId = 0x1000048Bu;
        private const uint SpellcastingCastBtnId = 0x100000B2u;
        private const uint SpellcastingEndowmentId = 0x100000B1u;
        private const uint SpellcastingEndowmentUnderlayId = 0x10000452u;
        private const uint SpellcastingEndowmentOverlayId = 0x10000453u;
        private const uint SpellcastingEndowmentSelectedId = 0x10000454u;
        private const uint SpellcastingSubMenuScrollId = 0x100000B5u;
        private const uint SpellcastingScrollRightBtnId = 0x10000071u;
        private const uint SpellcastingScrollLeftBtnId = 0x10000072u;
        private const uint SpellcastingSubMenuListId = 0x100000B6u;
        private static readonly uint[] SpellbarTabButtonIds =
        {
            0x100000A3u, 0x100000A4u, 0x100000A5u, 0x100000A6u,
            0x100000A7u, 0x100000A8u, 0x100000A9u, 0x100005C2u
        };
        private static readonly uint[] SpellbarTabPageIds =
        {
            0x100000AAu, 0x100000ABu, 0x100000ACu, 0x100000ADu,
            0x100000AEu, 0x100000AFu, 0x100000B0u, 0x100005C3u
        };

        // Retail Ground Container (<ENVP> 0x100005FD -> ExternalContainerPanel 0x1000005D), Salvage (0x1000005E), Slumlord (0x10000060).
        private const uint EnvPanelRootId = 0x100005FDu;
        private const uint EnvPanelBaseRootId = 0x100005FCu;
        private const uint GroundContainerPageId = 0x1000005Du;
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
        private const uint HousePageId = 0x100001F7u;
        private const uint HouseTextListBoxId = 0x100001E6u;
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
        private const uint GroundContainerTopId = 0x10000064u;
        private const uint GroundContainerSubPacksId = 0x10000067u;
        private const uint GroundContainerCloseBtnId = 0x10000068u;
        private const uint GroundContainerItemGridId = 0x1000006Au;
        private const uint GroundContainerScrollId = 0x1000006Bu;

        private const uint PanelsRootId = 0x100005FEu;
        private const uint PanelsBodyId = 0x10000180u;
        private const uint PanelsInventorySlotId = 0x1000018Bu;
        private const uint PanelsMapSlotId = 0x1000018Cu;
        private const uint PanelsOptionsSlotId = 0x1000018Du;
        private const uint PanelsCharSlotId = 0x1000018Eu;
        private const uint PanelsCharInfoSlotId = 0x10000183u;
        public const uint CharAttrPageId = 0x1000022Bu;
        public const uint CharSkillPageId = 0x1000022Cu;
        private const uint CharTitlePageId = 0x10000539u;
        private const uint CharHeaderNameId = 0x10000231u;
        private const uint CharHeaderTitleId = 0x10000232u;
        private const uint CharHeaderPkId = 0x10000233u;
        private const uint CharHeaderLumLabelId = 0x100005C5u;
        private const uint CharHeaderLumValueId = 0x100005C6u;
        private const uint CharHeaderTotalXpId = 0x10000235u;
        private const uint CharHeaderXpMeterId = 0x10000236u;
        private const uint CharHeaderXpRemainId = 0x10000238u;
        private const uint CharHeaderLevelId = 0x1000023Bu;
        private const uint CharStatListId = 0x1000023Du;
        private const uint CharStatScrollId = 0x1000023Eu;
        private const uint CharFooterDefaultContainerId = 0x10000240u;
        private const uint CharFooterBasicContainerId = 0x10000241u;
        private const uint CharFooterSkillContainerId = 0x10000247u;
        private const uint CharFooterTitleId = 0x1000024Eu;
        private const uint CharFooterLine1LabelId = 0x10000242u;
        private const uint CharFooterLine1ValId = 0x10000243u;
        private const uint CharFooterLine2LabelId = 0x10000244u;
        private const uint CharFooterLine2ValId = 0x10000245u;
        private const uint CharFooterProgressId = 0x10000247u;
        private const uint CharFooterRaiseBtnId = 0x10000246u;
        private const uint CharFooterRaise10BtnId = 0x100005EBu;
        private const uint CharFooterStateDefault = 0x10000011u;
        private const uint CharFooterStateBasic = 0x10000012u;
        private const uint CharFooterStateSkill = 0x10000013u;
        private const uint CharCurrentTitleId = 0x1000052Fu;
        private const uint CharTitleListId = 0x10000532u;
        private const uint CharTitleScrollId = 0x10000533u;
        private const uint CharSetTitleBtnId = 0x10000535u;
        private const uint CharInfoTitleId = 0x100000FEu;
        private const uint CharInfoTextId = 0x1000011Du;
        private const uint CharInfoScrollId = 0x1000011Eu;
        private const uint PanelsJournalSlotId = 0x10000559u;
        private const uint PanelsSocialSlotId = 0x1000018Fu;
        private const uint SocialCloseBtnId = 0x10000290u;
        public const uint SocialAllegiancePageId = 0x10000291u;
        public const uint SocialFellowshipPageId = 0x10000292u;
        private const uint SocialFriendsPageId = 0x10000513u;
        private const uint SocialSquelchPageId = 0x1000054Au;
        private const uint AllegPlayerNameId = 0x10000251u;
        private const uint AllegPlayerFollowersId = 0x10000252u;
        private const uint AllegPlayerRankId = 0x10000253u;
        private const uint AllegRankStateBuffed = 0x10000014u;
        private const uint AllegMonarchFieldId = 0x10000255u;
        private const uint AllegMonarchLabelId = 0x10000256u;
        private const uint AllegMonarchNameId = 0x10000257u;
        private const uint AllegMonarchFollowersId = 0x10000258u;
        private const uint AllegPatronFieldId = 0x1000025Au;
        private const uint AllegPatronLabelId = 0x1000025Bu;
        private const uint AllegPatronNameId = 0x1000025Cu;
        private const uint AllegXpFrameId = 0x10000490u;
        private const uint AllegXpValId = 0x10000492u;
        private const uint AllegVassalsListId = 0x10000260u;
        private const uint AllegVassalsScrollId = 0x10000261u;
        private const uint AllegIgnoreOptId = 0x10000262u;
        private const uint AllegSwearBtnId = 0x10000263u;
        private const uint AllegBreakBtnId = 0x10000264u;
        private const uint AllegKickBtnId = 0x10000265u;
        private const uint FellowNotInFrameId = 0x1000026Bu;
        private const uint FellowNameEntryId = 0x1000026Fu;
        private const uint FellowOptIgnoreId = 0x10000270u;
        private const uint FellowOptAutoAcceptId = 0x10000271u;
        private const uint FellowOptShareXpId = 0x10000272u;
        private const uint FellowOptShareLootId = 0x10000273u;
        private const uint FellowCreateBtnId = 0x10000274u;
        private const uint FellowInFrameId = 0x10000275u;
        private const uint FellowTitleNameId = 0x10000276u;
        private const uint FellowListId = 0x10000279u;
        private const uint FellowScrollId = 0x1000027Au;
        private const uint FellowLeaderBtnId = 0x1000027Bu;
        private const uint FellowQuitBtnId = 0x1000027Cu;
        private const uint FellowOpenBtnId = 0x1000027Du;
        private const uint FellowRecruitBtnId = 0x1000027Eu;
        private const uint FellowDismissBtnId = 0x1000027Fu;
        private const uint FellowDisbandBtnId = 0x10000280u;
        private const uint FriendsListId = 0x10000517u;
        private const uint FriendsScrollId = 0x10000518u;
        private const uint FriendsAppearOfflineId = 0x1000052Cu;
        private const uint FriendsTellBtnId = 0x10000516u;
        private const uint FriendsRemoveBtnId = 0x10000515u;
        private const uint FriendsNameEntryId = 0x1000051Bu;
        private const uint FriendsAddBtnId = 0x10000514u;
        private const uint SquelchListId = 0x1000053Eu;
        private const uint SquelchScrollId = 0x10000543u;
        private const uint SquelchRemoveBtnId = 0x10000547u;
        private const uint SquelchNameEntryId = 0x10000540u;
        private const uint SquelchCharBtnId = 0x1000054Bu;
        private const uint SquelchAccountBtnId = 0x1000054Cu;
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
        private const uint OptionsGameplayPageId = 0x10000212u;
        private const uint OptionsCharPageId = 0x10000211u;
        private const uint OptionsChatPageId = 0x1000050Cu;
        private const uint OptionsConfigPageId = 0x10000213u;
        private const uint OptionsLeaveWorldBtnId = 0x10000203u;
        private const uint OptionsQuitBtnId = 0x10000617u;
        private const uint OptionsKeyboardBtnId = 0x10000204u;
        private const uint OptionsMouseTurningBtnId = 0x100005CCu;
        private const uint OptionsHelpBtnId = 0x10000205u;
        private const uint OptionsUrgentBtnId = 0x10000206u;
        private const uint OptionsAbuseBtnId = 0x10000207u;
        private const uint OptionsCharListId = 0x100001FAu;
        private const uint OptionsCharScrollId = 0x100001FBu;
        private const uint OptionsConfigListId = 0x10000200u;
        private const uint OptionsConfigScrollId = 0x10000201u;
        private const uint OptionsChatListId = 0x1000050Du;
        private const uint OptionsApplyBtnId = 0x100001FCu;
        private const uint OptionsResetBtnId = 0x100001FDu;
        private const uint OptionsDefaultBtnId = 0x100001FEu;
        private const uint KeyboardRootId = 0x1000001Fu;
        private const uint KeyboardPagesContainerId = 0x1000049Bu;
        private const uint KeyboardListId = 0x10000025u;
        private const uint KeyboardScrollId = 0x10000026u;
        private const uint KeyboardLoadBtnId = 0x10000027u;
        private const uint KeyboardFileLabelId = 0x10000028u;
        private const uint KeyboardSaveAsBtnId = 0x10000029u;
        private const uint KeyboardDefaultsBtnId = 0x1000002Au;
        private const uint KeyboardRevertBtnId = 0x1000002Bu;
        private const uint KeyboardOkBtnId = 0x1000002Cu;
        private const uint KeyboardCancelBtnId = 0x1000002Du;
        private static readonly (uint TabId, uint PageId)[] KeyboardCategoryTabs =
        {
            (0x1000049Cu, 0x1000049Du),
            (0x1000049Eu, 0x1000049Fu),
            (0x100004A0u, 0x100004A1u),
            (0x100004A2u, 0x100004A3u),
            (0x1000020Eu, 0x10000211u),
            (0x100004A4u, 0x100004A5u)
        };
        private const uint PanelsMagicSlotId = 0x10000190u;
        public const uint SpellbookPageContentId = 0x100002ACu;
        public const uint SpellComponentsPageId = 0x100002ADu;
        private const uint InventoryTitleId = 0x100001D3u;
        private const uint InventoryContentsTitleId = 0x100001C5u;
        private const uint InventoryItemGridId = 0x100001C6u;
        private const uint InventoryGridScrollbarId = 0x100001C7u;
        private const uint InventoryTopContainerId = 0x100001C9u;
        private const uint InventorySidePacksId = 0x100001CAu;
        private const uint InventoryBurdenTextId = 0x100001D8u;
        private const uint InventoryBurdenMeterId = 0x100001D9u;
        public const uint PaperdollViewportElementId = PaperdollViewportId;
        public const float PaperdollHeadingDegrees = 191.3679f;

        private const uint PaperdollPanelId = 0x100001CDu;
        private const uint PaperdollViewportId = 0x100001D5u;
        private const uint PaperdollDragMaskId = 0x100001D6u;
        private const uint PaperdollDragOverlayId = 0x1000046Du;
        private const uint PaperdollDragLegalState = 0x10000040u;
        private const uint PaperdollDragIllegalState = 0x10000041u;
        private const EquipMask PaperdollBodyWearMask = (EquipMask)0x08007FFFu;
        private const uint PaperdollSlotsCheckboxId = 0x100005BEu;

        /// <summary>
        /// Retail gmPaperDollUI::UpdateForRace camera framing per heritage group (looking along +Y).
        /// </summary>
        public static Vector3 GetPaperdollCameraPosition(HeritageGroup heritage, float zoomOffset = 0f)
        {
            var basePos = heritage switch
            {
                HeritageGroup.Gearknight or HeritageGroup.Tumerok => new Vector3(0.12f, -3.00f, 0.88f),
                HeritageGroup.Lugian => new Vector3(0.12f, -3.40f, 1.00f),
                HeritageGroup.Empyrean or HeritageGroup.Olthoi or HeritageGroup.OlthoiAcid => new Vector3(0.12f, -3.40f, 0.88f),
                _ => new Vector3(0.12f, -2.40f, 0.88f)
            };
            var y = Math.Clamp(basePos.Y - zoomOffset, -4.50f, -1.10f);
            return new Vector3(basePos.X, y, basePos.Z);
        }

        private const EquipMask WeaponReadySlotMask = EquipMask.MeleeWeapon | EquipMask.MissileWeapon | EquipMask.Held | EquipMask.TwoHanded;

        // Retail gmPaperDollUI 24 EquipMask slots.
        private static readonly (uint ElementId, EquipMask Mask, string Label)[] PaperdollSlotDefinitions =
        {
            (0x100001DAu, EquipMask.NeckWear, "Necklace"),
            (0x100001DBu, EquipMask.WristWearLeft, "Left Bracelet"),
            (0x100001DCu, EquipMask.FingerWearLeft, "Left Ring"),
            (0x100001DDu, EquipMask.WristWearRight, "Right Bracelet"),
            (0x100001DEu, EquipMask.FingerWearRight, "Right Ring"),
            (0x100001DFu, WeaponReadySlotMask, "Weapon"),
            (0x100001E0u, EquipMask.MissileAmmo, "Ammunition"),
            (0x100001E1u, EquipMask.Shield, "Shield / Offhand"),
            (0x100001E2u, EquipMask.ChestWear, "Shirt"),
            (0x100001E3u, EquipMask.UpperLegWear, "Pants"),
            (0x1000058Eu, EquipMask.TrinketOne, "Trinket"),
            (0x10000595u, EquipMask.SigilOne, "Blue Aetheria"),
            (0x10000596u, EquipMask.SigilTwo, "Yellow Aetheria"),
            (0x10000597u, EquipMask.SigilThree, "Red Aetheria"),
            (0x100005ABu, EquipMask.HeadWear, "Head"),
            (0x100005ACu, EquipMask.ChestArmor, "Chest Armor"),
            (0x100005ADu, EquipMask.AbdomenArmor, "Abdomen Armor"),
            (0x100005AEu, EquipMask.UpperArmArmor, "Upper Arms"),
            (0x100005AFu, EquipMask.LowerArmArmor, "Lower Arms"),
            (0x100005B0u, EquipMask.HandWear, "Hands"),
            (0x100005B1u, EquipMask.UpperLegArmor, "Upper Legs"),
            (0x100005B2u, EquipMask.LowerLegArmor, "Lower Legs"),
            (0x100005B3u, EquipMask.FootWear, "Feet"),
            (0x100005E9u, EquipMask.Cloak, "Cloak")
        };

        private static readonly uint[] PaperdollBodySlotIds =
        {
            0x100005ABu, 0x100005ACu, 0x100005ADu, 0x100005AEu, 0x100005AFu, 0x100005B0u, 0x100005B1u, 0x100005B2u, 0x100005B3u
        };

        private static readonly uint[] PaperdollAetheriaSlotIds =
        {
            0x10000595u, 0x10000596u, 0x10000597u
        };

        // Retail gmPaperDollUI::PostInit hides the 9 body-armor slot overlays (toggled by the Slots checkbox) and 3 Aetheria sigil slots by default.
        private static readonly uint[] DefaultHiddenPaperDollSlots =
        {
            0x100005ABu, 0x100005ACu, 0x100005ADu, 0x100005AEu, 0x100005AFu, 0x100005B0u, 0x100005B1u, 0x100005B2u, 0x100005B3u,
            0x10000595u, 0x10000596u, 0x10000597u
        };

        private readonly Dictionary<uint, UiFont> fonts = new Dictionary<uint, UiFont>();
        private readonly List<(string Text, UiColor Color)> chatLinesCompat = new List<(string, UiColor)>();
        private readonly List<(UiRect Rect, uint LinkId, string TellTarget)> visibleTellLinks = new List<(UiRect, uint, string)>();
        private readonly List<RadarBlip> radarBlips = new List<RadarBlip>();
        private readonly List<string> panelRows = new List<string>();
        private readonly List<HudItemEntry> inventoryItems = new List<HudItemEntry>();
        private readonly List<HudItemEntry> sidePacks = new List<HudItemEntry>();
        private readonly Dictionary<uint, List<HudItemEntry>> sidePackContents = new Dictionary<uint, List<HudItemEntry>>();
        private readonly Dictionary<EquipMask, HudItemEntry> equippedItems = new Dictionary<EquipMask, HudItemEntry>();
        private readonly List<HudItemEntry> equippedItemList = new List<HudItemEntry>();
        private readonly HudShortcutEntry[] toolbarShortcuts = new HudShortcutEntry[18];
        private readonly List<SpellbookEntry> spellbookEntries = new List<SpellbookEntry>();
        private readonly Dictionary<uint, SpellbookEntry> spellbookById = new Dictionary<uint, SpellbookEntry>();
        private readonly List<SpellComponentEntry> spellComponents = new List<SpellComponentEntry>();
        private readonly List<uint>[] spellBars = CreateEmptySpellBars();
        private readonly uint[] selectedSpellPerTab = new uint[8];
        private readonly bool[] endowmentSelectedPerTab = new bool[8];
        private readonly List<HudEnchantmentEntry> beneficialEnchantments = new List<HudEnchantmentEntry>();
        private readonly List<HudEnchantmentEntry> harmfulEnchantments = new List<HudEnchantmentEntry>();
        private readonly List<(UiRect Rect, uint SpellId)> visibleSpellbookRows = new List<(UiRect, uint)>();
        private readonly List<(UiElement Slot, UiRect FallbackRect, uint SpellId, int SlotIndex)> visibleSpellbarSlots = new List<(UiElement, UiRect, uint, int)>();
        private readonly List<(UiRect RowRect, UiRect MinusRect, UiRect DesiredRect, UiRect PlusRect, uint Wcid, int CurrentDesired, uint SampleObjectId)> visibleComponentRows = new List<(UiRect, UiRect, UiRect, UiRect, uint, int, uint)>();
        private readonly List<(UiRect Rect, uint SpellId, bool IsBeneficial)> visibleEffectRows = new List<(UiRect, uint, bool)>();
        private readonly List<(UiRect Rect, int AttrIndex)> visibleCharAttrRows = new List<(UiRect, int)>();
        private readonly List<(UiRect Rect, uint SkillId)> visibleCharSkillRows = new List<(UiRect, uint)>();
        private readonly List<(UiRect Rect, uint TitleId)> visibleCharTitleRows = new List<(UiRect, uint)>();
        private readonly List<(UiRect Rect, uint VassalId)> visibleSocialVassalRows = new List<(UiRect, uint)>();
        private readonly List<(UiRect Rect, uint FellowId)> visibleSocialFellowRows = new List<(UiRect, uint)>();
        private readonly List<(UiRect Rect, uint FriendId)> visibleSocialFriendRows = new List<(UiRect, uint)>();
        private readonly List<(UiRect Rect, int SquelchIndex)> visibleSocialSquelchRows = new List<(UiRect, int)>();
        private readonly List<(UiRect Rect, uint ContractId)> visibleContractRows = new List<(UiRect, uint)>();
        private readonly List<(UiRect Rect, int PageNumber)> visibleJournalListRows = new List<(UiRect, int)>();
        private readonly List<(int ScreenX, int ScreenY, uint ObjectId, string Name)> visibleRadarBlips = new List<(int, int, uint, string)>();
        private readonly List<(UiRect Rect, CharacterOption Option)> visibleCharOptionRows = new List<(UiRect, CharacterOption)>();
        private readonly List<(UiRect Rect, UiRect SliderRect, int RowIndex)> visibleChatOptionRows = new List<(UiRect, UiRect, int)>();
        private readonly List<(UiRect Rect, UiRect ToggleRect, UiRect SliderRect, int RowIndex)> visibleConfigOptionRows = new List<(UiRect, UiRect, UiRect, int)>();
        private readonly List<(UiRect Rect, HudKeyBindingEntry Entry, int Slot)> visibleKeybindCells = new List<(UiRect, HudKeyBindingEntry, int)>();
        private readonly List<(UiRect Rect, HudKeyBindingEntry Entry)> visibleKeybindClearButtons = new List<(UiRect, HudKeyBindingEntry)>();
        private readonly List<(UiElement Slot, UiRect FallbackRect, int Index)> visibleVendorStockSlots = new List<(UiElement, UiRect, int)>();
        private readonly List<(UiElement Slot, UiRect FallbackRect, int Index)> visibleVendorBuySlots = new List<(UiElement, UiRect, int)>();
        private readonly List<(UiElement Slot, UiRect FallbackRect, int Index)> visibleVendorSellSlots = new List<(UiElement, UiRect, int)>();

        private readonly record struct DropdownEntry(string Label, string SecondaryLabel, int Tag, bool Selected);

        private sealed class ActiveDropdownState
        {
            public UiElement Anchor;
            public UiRect? AnchorRect;
            public List<DropdownEntry> Entries;
            public Action<int> OnSelected;
            public int ScrollOffset;
            public int HoveredIndex = -1;
            public int RowHeight = 18;
            public int MaxVisibleRows = 6;
            public uint RowBgTextureId;
            public uint RowSelectedBgTextureId;
            public UiColor BgColor = new UiColor(24, 34, 24, 245);
            public UiColor HoverBgColor = new UiColor(58, 86, 52, 245);
            public UiColor BorderColor = new UiColor(168, 148, 92, 255);
            public UiColor TextColor = UiColor.White;
            public UiColor? OutlineColor = UiColor.Black;
            public uint FontId = DefaultFontId;
        }

        private ActiveDropdownState activeDropdown;
        public bool HasOpenDropdown => activeDropdown != null;
        private readonly UiElement root;

        private UiElement vitalsPanel;
        private UiElement hpFill;
        private UiElement stamFill;
        private UiElement manaFill;
        private UiElement hpText;
        private UiElement stamText;
        private UiElement manaText;
        private UiElement sideVitalsPanel;
        private UiElement sideHpFill;
        private UiElement sideStamFill;
        private UiElement sideManaFill;
        private UiElement sideHpText;
        private UiElement sideStamText;
        private UiElement sideManaText;

        private UiElement radarPanel;
        private UiElement radarDiscEl;
        private UiElement radarCoords;
        private UiElement radarLockBtn;
        private UiElement radarNorthEl;
        private UiElement radarEastEl;
        private UiElement radarSouthEl;
        private UiElement radarWestEl;
        private float radarCompassRadius = 54.5f;

        private UiElement chatPanel;
        private UiElement chatLogEl;
        private UiElement chatInputBox;
        private UiElement chatTargetMenuBtn;
        private UiElement chatUnreadArrow;
        private readonly UiElement[] chatLampButtons = new UiElement[4];
        private readonly UiElement[] floatingChatPanels = new UiElement[4];
        private readonly UiElement[] floatingChatScrollEls = new UiElement[4];
        private readonly float[] chatWindowOpacities = { 0.45f, 0.45f, 0.45f, 0.45f, 0.45f };
        public int ActiveChatWindowIndex { get; set; }
        private UiElement chatMaximizeBtn;
        private bool chatMaximized;
        private int chatSavedY;
        private int chatSavedHeight;
        private bool awaitingStatRaise;
        private double awaitingStatRaiseElapsed;

        private UiElement toolbarPanel;
        private UiElement toolbarSelFieldEl;
        private UiElement toolbarUseBtn;
        private UiElement toolbarInvDragOverlayEl;
        private UiElement targetNameEl;
        private UiElement targetHealthEl;
        private UiElement targetItemManaEl;
        private UiElement targetStackEntryEl;
        private UiElement targetStackSliderEl;
        private UiElement stancePeaceEl;
        private UiElement stanceMeleeEl;
        private UiElement stanceMissileEl;
        private UiElement stanceMagicEl;
        private readonly UiElement[] toolbarShortcutEls = new UiElement[18];

        private UiElement combPanel;
        private UiElement combatWindowPage;
        private UiElement spellcastingPage;
        private UiElement combatDesiredPowerEl;
        private UiElement combatActualPowerEl;
        private UiElement combatRecklessnessEl;
        private UiElement combatOptAutoRepeatEl;
        private UiElement combatOptAutoTargetEl;
        private UiElement combatOptKeepInViewEl;
        private UiElement combatHighBtn;
        private UiElement combatMedBtn;
        private UiElement combatLowBtn;
        private bool draggingPowerSlider;
        private bool mouseChargingAttack;
        private int draggingPortraitTarget; // 1 = paperdoll, 2 = examine creature
        private int portraitDragLastX;
        private double lastPaperdollClickTime = -10.0;

        private UiElement powerBarPanel;
        private UiElement powerBarMeterEl;
        private UiElement powerBarTextEl;
        private UiElement powerBarRecklessnessEl;

        private UiElement indicatorsPanel;
        private UiElement linkLampEl;
        private UiElement buffsLampEl;
        private UiElement debuffsLampEl;
        private UiElement vitaeLampEl;
        private UiElement burdenLampEl;
        private UiElement miniGameLampEl;
        private UiElement vitaeTextEl;
        private UiElement linkStatusTextEl;
        private UiElement buffsListEl;
        private UiElement buffsScrollEl;
        private UiElement buffsInfoEl;
        private UiElement debuffsListEl;
        private UiElement debuffsScrollEl;
        private UiElement debuffsInfoEl;

        private UiElement spellbookPanelEl;
        private UiElement spellbookListEl;
        private UiElement spellbookScrollEl;
        private UiElement spellbookDeleteBtn;
        private UiElement chatScrollEl;
        private readonly Dictionary<HudPanelTab, UiElement> toolbarTabButtons = new Dictionary<HudPanelTab, UiElement>();
        private readonly List<(UiElement Button, SpellBookFilterOptions Bit)> spellbookFilterButtons = new List<(UiElement, SpellBookFilterOptions)>();
        private UiElement spellComponentListEl;
        private UiElement spellComponentScrollEl;

        private UiElement spellcastingBackgroundEl;
        private UiElement spellcastingCaptionEl;
        private UiElement spellcastingCastBtn;
        private UiElement spellcastingEndowmentEl;
        private UiElement spellcastingEndowmentUnderlayEl;
        private UiElement spellcastingEndowmentOverlayEl;
        private UiElement spellcastingEndowmentSelectedEl;
        private readonly UiElement[] spellbarTabButtons = new UiElement[8];
        private readonly UiElement[] spellbarTabPages = new UiElement[8];
        private readonly UiElement[] spellbarTabLists = new UiElement[8];
        private readonly UiElement[] spellbarTabScrolls = new UiElement[8];

        private UiElement envPanel;
        private UiElement groundContainerPage;
        private UiElement groundTopEl;
        private UiElement groundSubPacksEl;
        private UiElement groundItemsEl;
        private UiElement groundItemsScrollEl;
        private int groundScrollRow;
        private UiElement vendorPage;
        private UiElement vendorTabItemsBtn;
        private UiElement vendorTabBuyingBtn;
        private UiElement vendorTabSellingBtn;
        private UiElement vendorPageItems;
        private UiElement vendorPageBuying;
        private UiElement vendorPageSelling;
        private UiElement vendorStockListEl;
        private UiElement vendorStockScrollEl;
        private UiElement vendorCategoryMenuEl;
        private UiElement vendorCategoryLabelEl;
        private UiElement vendorSelectedNameEl;
        private UiElement vendorSelectedCostEl;
        private UiElement vendorBuyNowBtn;
        private UiElement vendorAddToBuyBtn;
        private UiElement vendorBuyListEl;
        private UiElement vendorBuyScrollEl;
        private UiElement vendorBuyTotalEl;
        private UiElement vendorBuyPurseEl;
        private UiElement vendorBuyItemBtn;
        private UiElement vendorBuyAllBtn;
        private UiElement vendorBuyClearItemBtn;
        private UiElement vendorBuyClearListBtn;
        private UiElement vendorSellListEl;
        private UiElement vendorSellScrollEl;
        private UiElement vendorSellTotalEl;
        private UiElement vendorSellPurseEl;
        private UiElement vendorSellItemBtn;
        private UiElement vendorSellAllBtn;
        private UiElement vendorSellClearItemBtn;
        private UiElement vendorSellClearListBtn;
        private int vendorStockScroll;
        private int vendorBuyScroll;
        private int vendorSellScroll;
        private uint lastVendorId;
        private bool tradeHostedInEnvPanel;
        private UiElement tradePartnerListEl;
        private UiElement tradeSelfListEl;

        private UiElement bookTitleEl;
        private UiElement bookTextEl;
        private UiElement bookPrevBtn;
        private UiElement bookNextBtn;
        private UiElement bookPageMenuEl;
        private UiElement bookPageNumEl;
        private UiElement bookAuthorEl;
        private int bookTextScroll;

        private UiElement dockPanel;
        private UiElement panelsBody;
        private UiElement dockContent;
        private readonly Dictionary<HudPanelTab, UiElement> panelPages = new Dictionary<HudPanelTab, UiElement>();
        private UiElement invTitleEl;
        private UiElement invContentsEl;
        private UiElement invBurdenTextEl;
        private UiElement invBurdenMeterEl;
        private UiElement invTopContainerEl;
        private UiElement invSidePacksEl;
        private UiElement invItemGridEl;
        private UiElement invGridScrollEl;
        private int invScrollRow;
        private UiElement paperdollPanelEl;
        private UiElement paperdollViewportEl;
        private UiElement paperdollDragMaskEl;
        private UiElement paperdollDragOverlayEl;
        private UiElement paperdollSlotsCheckboxEl;
        private readonly List<(UiElement SlotList, EquipMask Mask, string Label)> paperdollSlots = new List<(UiElement, EquipMask, string)>();
        private UiElement examinePanel;
        private UiElement examineTitleEl;
        private UiElement examineItemPage;
        private UiElement examineCreaturePage;
        private UiElement examineSpellPage;
        private UiElement examineIconEl;
        private UiElement examineBodyEl;
        private UiElement examineInscriptionEl;
        private UiElement examineSignatureEl;
        private UiElement examineCreatureLevelEl;
        private UiElement examineCreatureViewportEl;
        private UiElement examineCreatureStatsEl;
        private UiElement examineCreatureExtraEl;
        private UiElement examineCreatureSubpanelEl;
        private UiElement examineCreatureSpeciesEl;
        private UiElement examineCharSubpanelEl;
        private UiElement examineCharHeritageEl;
        private UiElement examineCharProfessionEl;
        private UiElement examineCharPkEl;
        private UiElement examineCharAllegianceEl;
        private UiElement examineSpellSchoolEl;
        private UiElement examineSpellIconEl;
        private UiElement examineSpellManaEl;
        private UiElement examineSpellDurationEl;
        private UiElement examineSpellRangeEl;
        private UiElement examineSpellTextEl;
        private UiElement examineSpellFormulaEl;
        private int examineScrollOffset;
        private AppraisalData lastExamineData;
        private string inscriptionEditText = string.Empty;
        private UiElement tradePanel;
        private UiElement mapPanel;
        private UiElement charAttrPageEl;
        private UiElement charAttrListEl;
        private UiElement charAttrScrollEl;
        private UiElement charSkillPageEl;
        private UiElement charSkillListEl;
        private UiElement charSkillScrollEl;
        private UiElement charTitlePageEl;
        private UiElement charCurrentTitleEl;
        private UiElement charTitleListEl;
        private UiElement charTitleScrollEl;
        private UiElement charSetTitleBtn;
        private UiElement charInfoTitleEl;
        private UiElement charInfoTextEl;
        private UiElement charInfoScrollEl;
        private int charAttrScrollOffset;
        private int charSkillScrollOffset;
        private int charTitleScrollOffset;
        private UiElement socialAllegiancePageEl;
        private UiElement socialFellowshipPageEl;
        private UiElement socialFriendsPageEl;
        private UiElement socialSquelchPageEl;
        private UiElement allegVassalsListEl;
        private UiElement allegVassalsScrollEl;
        private UiElement allegIgnoreOptEl;
        private UiElement allegSwearBtn;
        private UiElement allegBreakBtn;
        private UiElement allegKickBtn;
        private UiElement fellowNotInFrameEl;
        private UiElement fellowInFrameEl;
        private UiElement fellowNameEntryEl;
        private UiElement fellowOptIgnoreEl;
        private UiElement fellowOptAutoAcceptEl;
        private UiElement fellowOptShareXpEl;
        private UiElement fellowOptShareLootEl;
        private UiElement fellowCreateBtn;
        private UiElement fellowListEl;
        private UiElement fellowScrollEl;
        private UiElement fellowLeaderBtn;
        private UiElement fellowQuitBtn;
        private UiElement fellowOpenBtn;
        private UiElement fellowRecruitBtn;
        private UiElement fellowDismissBtn;
        private UiElement fellowDisbandBtn;
        private UiElement friendsListEl;
        private UiElement friendsScrollEl;
        private UiElement friendsAppearOfflineEl;
        private UiElement friendsTellBtn;
        private UiElement friendsRemoveBtn;
        private UiElement friendsNameEntryEl;
        private UiElement friendsAddBtn;
        private UiElement squelchListEl;
        private UiElement squelchScrollEl;
        private UiElement squelchRemoveBtn;
        private UiElement squelchNameEntryEl;
        private UiElement squelchCharBtn;
        private UiElement squelchAccountBtn;
        private int socialVassalScrollOffset;
        private int socialFellowScrollOffset;
        private int socialFriendScrollOffset;
        private int socialSquelchScrollOffset;
        private int socialFocusedInput;
        private bool lastAllegiancePanelVisible;
        private bool lastFellowshipPanelVisible;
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
        private int contractScrollOffset;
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
        private int pageListScrollOffset;
        private int journalFocusedInput;
        private int lastPageListClickNum;
        private double lastPageListClickTime = -10.0;
        private UiElement optionsCharPageEl;
        private UiElement optionsCharListEl;
        private UiElement optionsCharScrollEl;
        private UiElement optionsCharApplyBtn;
        private UiElement optionsCharResetBtn;
        private UiElement optionsChatPageEl;
        private UiElement optionsChatListEl;
        private UiElement optionsChatScrollEl;
        private UiElement optionsChatApplyBtn;
        private UiElement optionsChatResetBtn;
        private UiElement optionsConfigPageEl;
        private UiElement optionsConfigListEl;
        private UiElement optionsConfigScrollEl;
        private UiElement optionsConfigApplyBtn;
        private UiElement optionsConfigResetBtn;
        private int optionsCharScrollOffset;
        private int optionsChatScrollOffset;
        private int optionsConfigScrollOffset;
        private UiElement keyboardModalPanel;
        private UiElement keyboardFileLabelEl;
        private UiElement keyboardRevertBtn;
        private readonly UiElement[] keyboardTabBtns = new UiElement[6];
        private readonly UiElement[] keyboardTabPages = new UiElement[6];
        private readonly UiElement[] keyboardListScrolls = new UiElement[6];
        private readonly int[] keyboardScrollOffsets = new int[6];
        private UiElement salvagePage;
        private bool salvageHostedInEnvPanel;
        private UiElement salvageItemsListEl;
        private UiElement salvageScrollEl;
        private UiElement salvageBtnEl;
        private UiElement housePageEl;
        private UiElement houseTextListEl;
        private int houseScrollOffset;
        private bool wasHousePageVisible;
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
        private UiElement[] fallbackTabs;

        private UiElement draggingElement;
        private int dragOffsetX;
        private int dragOffsetY;
        private UiElement hoveredElement;
        private uint hoveredSavedState;
        private bool hasHoveredSavedState;
        private UiElement pressedElement;
        private uint pressedSavedState;
        private UiElement resizingHandle;
        private UiElement resizingPanel;
        private int resizeStartMouseX;
        private int resizeStartMouseY;
        private int resizeStartX;
        private int resizeStartY;
        private int resizeStartW;
        private int resizeStartH;
        private bool resizedThisGesture;
        private UiElement draggingDragbar;
        private UiElement draggingHudScrollbar;
        private int hudScrollGrabX;
        private int hudScrollGrabY;
        private int hudScrollResetOffset;
        private int hudScrollAppliedOffset;
        private int hudScrollCenterX;
        private int hudScrollCenterY;
        private uint nextFloatyFrontOrder = 100u;
        private double lastLinkPingRequestSeconds = -1000.0;
        private UiElement hudRepeatElement;
        private Action hudRepeatAction;
        private double hudRepeatElapsed;
        private double hudRepeatNextFire;
        private double hudRepeatInterval = 0.125;
        private int lastMouseX;
        private int lastMouseY;
        private double hoverIdleSeconds;
        private double hudElapsedSeconds;
        private double lastItemClickTime = -10.0;
        private uint lastItemClickObjectId;
        private bool draggingStackSlider;
        private PendingItemDrag? pendingItemDrag;
        private HudItemDragPayload? activeItemDrag;
        private PendingSpellDrag? pendingSpellDrag;
        private HudSpellDragPayload? activeSpellDrag;
        private HudUseTargetState? useTargetState;
        private uint selectedItemObjectId;
        private int spellbookScrollOffset;
        private int componentScrollOffset;
        private int spellbarScrollOffset;
        private int buffsScrollOffset;
        private int debuffsScrollOffset;
        private uint selectedBuffSpellId;
        private uint selectedDebuffSpellId;
        private double lastSpellbookClickTime = -10.0;
        private uint lastSpellbookClickSpellId;
        private double lastSpellbarClickTime = -10.0;
        private uint lastSpellbarClickSpellId;
        private double lastEndowmentClickTime = -10.0;
        private double lastVendorStockClickTime = -10.0;
        private uint lastVendorStockClickId;
        private double lastVendorBuyClickTime = -10.0;
        private uint lastVendorBuyClickId;
        private double lastVendorSellClickTime = -10.0;
        private uint lastVendorSellClickId;
        private string stackSplitEditText = string.Empty;
        private bool stackSplitReplaceOnType;
        private uint componentKeepFocusedWcid;
        private string componentKeepEditText = string.Empty;
        private bool componentKeepReplaceOnType;
        private bool chargingAttack;
        private bool finishingClassicCharge;
        private float targetClassicPower;
        private bool cosmeticAutoRepeatBar;
        private double attackChargeStartTime;
        private float attackChargeLevel;
        private AttackHeight chargingAttackHeight = AttackHeight.Medium;
        private HudPowerBarMode activePowerBarMode;
        private float powerBarLevel;

        private readonly record struct PendingItemDrag(
            HudItemDragPayload Payload,
            int StartX,
            int StartY);

        private readonly record struct PendingSpellDrag(
            HudSpellDragPayload Payload,
            int StartX,
            int StartY);

        private readonly record struct ItemSlotHit(
            HudItemDragSource Source,
            UiElement SlotElement,
            HudItemEntry Item,
            uint ContainerId,
            int SlotIndex,
            EquipMask EquipMask,
            bool IsDropOnlyMask = false);
        private readonly List<HudScreenNotice> screenNotices = new List<HudScreenNotice>();
        private readonly List<HudConfirmationRequest> confirmationQueue = new List<HudConfirmationRequest>();
        private readonly RetailDialogHost confirmationDialog;
        private readonly HashSet<UiElement> userMovedPanels = new HashSet<UiElement>();
        private bool draggedThisGesture;
        private int viewportWidth = 1280;
        private int viewportHeight = 720;
        private Func<uint, UiFont> currentFontResolver;
        private Func<ItemIconSpec, uint> currentIconResolver;
        private Func<uint, (int Width, int Height)> activeGetTextureSize;
        private Func<uint, UiFont> activeFontResolver;
        private readonly Func<uint, UiFont> cachedResolveFontDelegate;
        private readonly List<(ChatEntry Entry, int Height)> visibleChatScratch = new List<(ChatEntry, int)>(32);
        private int lastHp = int.MinValue;
        private int lastMaxHp = int.MinValue;
        private int lastStam = int.MinValue;
        private int lastMaxStam = int.MinValue;
        private int lastMana = int.MinValue;
        private int lastMaxMana = int.MinValue;
        private string cachedHpText = string.Empty;
        private string cachedStamText = string.Empty;
        private string cachedManaText = string.Empty;

        public int ViewportWidth => viewportWidth;
        public int ViewportHeight => viewportHeight;

        public bool RetailLayoutsLoaded { get; }
        public bool LockUi { get; set; } = true;
        public bool ShiftHeld { get; set; }
        public ModKeyModifiers CurrentKeyModifiers { get; set; }
        public Func<uint, string, ModKeyModifiers, bool> ChatLinkClicked { get; set; }
        public bool ShowTooltips { get; set; } = true;
        public float DefaultTooltipDelay { get; set; } = 0.25f;
        public string WorldHoverTooltip { get; set; }
        public bool ChatFocused { get; set; }
        public bool InscriptionFocused { get; set; }
        public bool BookEditFocused { get; set; }
        public bool StackSplitFocused { get; set; }
        public bool SocialInputFocused => socialFocusedInput != 0;
        public bool JournalInputFocused => journalFocusedInput != 0;
        public bool ComponentKeepFocused => componentKeepFocusedWcid != 0;
        public bool AnyTextInputFocused => ChatFocused || InscriptionFocused || BookEditFocused || StackSplitFocused || ComponentKeepFocused || SocialInputFocused || JournalInputFocused;
        public bool LocalEchoSubmittedChat { get; set; } = true;
        public bool HasActiveConfirmation => confirmationQueue.Count > 0;
        public string ActiveConfirmationText => confirmationQueue.Count > 0 ? confirmationQueue[0].Text : null;
        public float? LinkRoundTripMs { get; set; }
        public float LinkPacketLossPercent { get; set; }
        public long LinkDatagramsSent { get; set; }
        public long LinkDatagramsReceived { get; set; }
        public long LinkPacketsResent { get; set; }
        public IReadOnlyList<HudScreenNotice> ScreenNotices => screenNotices;
        public string ActiveTooltipText { get; private set; }
        public Action<ConfirmationType, uint, bool> ConfirmationResponded { get; set; }
        public Action LockUiChanged { get; set; }
        public Action LayoutChanged { get; set; }
        public string CharacterName { get; set; } = "Character";
        public int BurdenPercent { get; set; }
        public HudVitals Vitals { get; set; } = new HudVitals(100, 100, 100, 100, 100, 100);
        public bool SideBySideVitals { get; set; }
        public string TargetName { get; set; }
        public float TargetHealthFraction { get; set; } = 1f;
        public string CoordinatesText { get; set; } = "42.1N,33.6E";
        public HudPanelTab ActiveTab { get; private set; } = HudPanelTab.Inventory;
        public bool ShowPanelsDock { get; set; }
        public bool ShowExaminePanel { get; set; }
        public string PreferencesDirectory { get; set; }
        public string ChatFontFace { get; set; } = "PalatinoLinotype";
        public int ChatFontSize { get; set; } = 1;
        public bool ShowFramerateDisplay { get; set; }
        public float CurrentFps { get; private set; }
        private double fpsAccumSeconds;
        private int fpsAccumFrames;
        public TargetIndicatorState TargetIndicator { get; set; }
        public AppraisalData CurrentExamine { get; set; }
        public ItemIconSpec CurrentExamineIcon { get; set; }
        public VendorState Vendor { get; } = new VendorState();
        public SecureTradeState Trade { get; } = new SecureTradeState();
        public BookState Book { get; } = new BookState();
        public HudCharacterSheetState CharacterSheet { get; } = new HudCharacterSheetState();
        public HudSocialState Social { get; } = new HudSocialState();
        public HudMapState Map { get; } = new HudMapState();
        public HudContractsState Contracts { get; } = new HudContractsState();
        public HudJournalState Journal { get; } = new HudJournalState();
        public HudOptionsState Options { get; } = new HudOptionsState();
        public HudKeyboardState Keyboard { get; } = new HudKeyboardState();
        public HudSalvageState Salvage { get; } = new HudSalvageState();
        public HudHouseState House { get; } = new HudHouseState();
        public HudSlumlordState Slumlord { get; } = new HudSlumlordState();
        public HudBarberState Barber { get; } = new HudBarberState();
        public HudChessState Chess { get; } = new HudChessState();
        public long CurrentUnixSeconds { get; set; }
        public bool IsAwaitingKeybind => Keyboard.IsOpen && Keyboard.AwaitingEntry != null && Keyboard.AwaitingSlot >= 0;
        public bool IsBarberViewportActive => Barber.IsOpen && barberViewportEl != null && barberViewportEl.Visible;
        public UiRect BarberViewportRect => IsBarberViewportActive ? barberViewportEl.Bounds : default;
        public Action<HudItemDragPayload> ItemDroppedOnSalvage { get; set; }
        public Action<uint, IReadOnlyList<uint>> SalvageRequested { get; set; }
        public Action SalvageClosed { get; set; }
        public Action HouseTabOpened { get; set; }
        public Action<HudItemDragPayload> ItemDroppedOnSlumlord { get; set; }
        public Action<uint, IReadOnlyList<uint>> SlumlordBuyRequested { get; set; }
        public Action<uint, IReadOnlyList<uint>> SlumlordRentRequested { get; set; }
        public Action SlumlordClosed { get; set; }
        public Action<HudBarberFinishData> BarberApplied { get; set; }
        public Action BarberCancelled { get; set; }
        public Action<int, int, int, int> ChessMoveRequested { get; set; }
        public Action ChessPassRequested { get; set; }
        public Action<bool> ChessStalemateRequested { get; set; }
        public Action ChessQuitRequested { get; set; }
        public float PlayerHeadingDegrees { get; set; }
        public double ServerClockSeconds { get; set; }
        public float RadarRangeMeters { get; set; } = 75f;
        public bool RadarIndoor { get; set; }
        public bool RadarBlank { get; set; }
        public bool ShowRadarCoords { get; set; } = true;
        public Action<uint> AbandonContractRequested { get; set; }
        public Action JournalChanged { get; set; }
        public Action LeaveWorldRequested { get; set; }
        public Action QuitGameRequested { get; set; }
        public Action<CharacterOptions1, CharacterOptions2> CharacterOptionsApplied { get; set; }
        public Action ChatOptionsApplied { get; set; }
        public Action ConfigOptionsApplied { get; set; }
        public Action KeyboardBindingsSaved { get; set; }
        public MagicSchool SpellbookFilter { get; set; } = MagicSchool.None;
        public SpellBookFilterOptions SpellbookFilterMask { get; set; } = (SpellBookFilterOptions)0x3FFFu;
        public uint SelectedSpellbookSpellId { get; set; }
        public int ActiveSpellBarIndex { get; private set; }
        public uint SelectedSpellBarSpellId
        {
            get => selectedSpellPerTab[ActiveSpellBarIndex];
            private set => selectedSpellPerTab[ActiveSpellBarIndex] = value;
        }
        public bool EndowmentSelected
        {
            get => endowmentSelectedPerTab[ActiveSpellBarIndex];
            private set => endowmentSelectedPerTab[ActiveSpellBarIndex] = value;
        }
        public bool SelectedSpellRequiresTarget { get; set; }
        public bool IsSelectedSpellTargetCompatible { get; set; } = true;
        public HudEndowmentInfo? CurrentEndowment { get; set; }
        public bool ShowSpellDurations { get; set; } = true;
        public bool MiniGameActive { get; set; }
        public double SecondsSinceLastServerPacket { get; set; }
        public bool IsDraggingSpell => activeSpellDrag.HasValue;
        public Action<string> ChatSubmitted { get; set; }
        public Action<string> TalkFocusSquelchToggled { get; set; }
        public HudChatTalkFocus ActiveTalkFocus { get; private set; } = HudChatTalkFocus.Say;
        public bool IsPlayerOlthoi { get; set; }
        public Action ExamineTargetRequested { get; set; }
        public Action UseSelectedRequested { get; set; }
        public Action PingRequested { get; set; }
        public bool SelectedTargetUseable { get; set; } = true;
        public bool TargetHasHealthBar { get; set; }
        public int? MissileAmmoCount { get; set; }
        public Action<HudItemEntry> InventoryItemClicked { get; set; }
        public Action<HudItemEntry> ItemRightClicked { get; set; }
        public Action<HudItemEntry> ItemActivated { get; set; }
        public Action<uint> GroundContainerClosed { get; set; }
        public Action<uint> GroundContainerSubPackSelected { get; set; }
        public Action<int> ShortcutActivated { get; set; }
        public Action<int> ShortcutRemoved { get; set; }
        public Action<HudItemDragPayload, uint, int> ItemDroppedOnContainer { get; set; }
        public Action<HudItemDragPayload, HudItemEntry> ItemDroppedOnItem { get; set; }
        public Action<HudItemDragPayload, EquipMask> ItemDroppedOnPaperdoll { get; set; }
        public Action<HudItemDragPayload, int> ItemDroppedOnShortcut { get; set; }
        public Action<HudItemDragPayload, int, int> ItemDroppedOnWorld { get; set; }
        public Action<uint> UseTargetSelected { get; set; }
        public Action<uint> ActionTargetUseSelected { get; set; }
        public Action<uint> ActionTargetExamineSelected { get; set; }
        public Action<SpellBookFilterOptions> SpellbookFilterChanged { get; set; }
        public Action<uint, int, int> SpellAddedToBar { get; set; }
        public Action<uint, int> SpellRemovedFromBar { get; set; }
        public Action<uint> SpellRemoveRequested { get; set; }
        public Action<uint> SpellCastRequested { get; set; }
        public Action<uint> SpellRightClicked { get; set; }
        public Action<uint> EndowmentRightClicked { get; set; }
        public Action<uint, int> SpellDroppedOnShortcut { get; set; }
        public Action EndowmentUseRequested { get; set; }
        public Action<uint> ComponentRowClicked { get; set; }
        public Action<uint, uint> DesiredComponentLevelChanged { get; set; }
        public Action<uint, string> InscriptionSubmitted { get; set; }
        public Action<uint> BookDataRequested { get; set; }
        public Action<uint, int> BookPageRequested { get; set; }
        public Action<uint> BookPageAddRequested { get; set; }
        public Action<uint, int> BookPageDeleteRequested { get; set; }
        public Action<uint, int, string> BookPageModifyRequested { get; set; }
        public Action<uint, IReadOnlyList<(uint ObjectId, int Count)>> VendorBuyRequested { get; set; }
        public Action<uint, IReadOnlyList<(uint ObjectId, int Count)>> VendorSellRequested { get; set; }
        public Action VendorClosed { get; set; }
        public Action<HudItemDragPayload> ItemDroppedOnVendor { get; set; }
        public Action<bool> TradeAcceptToggled { get; set; }
        public Action TradeResetRequested { get; set; }
        public Action TradeCloseRequested { get; set; }
        public Action<HudItemDragPayload, int> ItemDroppedOnTrade { get; set; }
        public Action CombatToggleRequested { get; set; }
        public Func<bool, bool> CanBeginAttackCharge { get; set; }
        public Func<bool> IsCombatAttackActiveOrRepeating { get; set; }
        public uint SelectedItemWeenieClassId { get; set; }
        public Action<AttackHeight, float> AttackRequested { get; set; }
        public Action<AttackHeight, float> RepeatPowerFollowUpRequested { get; set; }
        public Action<float> DesiredAttackPowerChanged { get; set; }
        public Action<CharacterOption, bool> CombatOptionToggled { get; set; }
        public Action<PropertyAttribute, uint> RaiseAttributeRequested { get; set; }
        public Action<PropertyAttribute2nd, uint> RaiseVitalRequested { get; set; }
        public Action<Skill, uint> RaiseSkillRequested { get; set; }
        public Action<Skill, int> TrainSkillRequested { get; set; }
        public Action<uint> SetDisplayTitleRequested { get; set; }
        public Action<string, bool> CreateFellowshipRequested { get; set; }
        public Action<bool> QuitFellowshipRequested { get; set; }
        public Action<uint> DismissFellowRequested { get; set; }
        public Action<uint> RecruitFellowRequested { get; set; }
        public Action<uint> AssignFellowshipLeaderRequested { get; set; }
        public Action<bool> SetFellowshipOpenRequested { get; set; }
        public Action<bool> FellowshipPanelVisibilityChanged { get; set; }
        public Action<uint> SwearAllegianceRequested { get; set; }
        public Action<uint> BreakAllegianceRequested { get; set; }
        public Action<bool> AllegiancePanelVisibilityChanged { get; set; }
        public Action<string> AddFriendRequested { get; set; }
        public Action<uint> RemoveFriendRequested { get; set; }
        public Action<bool, uint, string> SetCharacterSquelchRequested { get; set; }
        public Action<bool, string> SetAccountSquelchRequested { get; set; }
        public Action<uint> SelectWorldObjectRequested { get; set; }
        public Action<uint, uint> UiSoundTriggered { get; set; }
        public CombatMode CurrentCombatMode { get; set; } = CombatMode.NonCombat;
        public bool AdvancedCombatUi { get; set; }
        public bool RecklessnessTrained { get; set; }
        public bool IsDualWieldStance { get; set; }
        public bool AutoRepeatAttackOption { get; set; } = true;
        public bool AutoTargetOption { get; set; } = true;
        public bool KeepTargetInViewOption { get; set; }
        public AttackHeight SelectedAttackHeight { get; set; } = AttackHeight.Medium;
        public float DesiredAttackPower { get; set; } = 0.5f;
        public bool IsChargingAttack => chargingAttack || finishingClassicCharge;
        public float AttackChargeLevel => attackChargeLevel;
        public HudPowerBarMode ActivePowerBarMode => activePowerBarMode;
        public float VitaeMultiplier { get; set; } = 1f;
        public int VitaePenaltyPercent { get; private set; }
        public string VitaePanelText { get; private set; } = "Your Vitae, or life force, is at full strength.";
        public ChatManager Chat { get; } = new ChatManager();
        public IReadOnlyList<(string Text, UiColor Color)> ChatLines => chatLinesCompat;
        public string ChatInputText => Chat.InputText;
        public bool ChatMaximized => chatMaximized;
        public uint MainPackId { get; private set; }
        public uint ActiveInventoryContainerId { get; set; }
        public IReadOnlyList<HudItemEntry> InventoryItems => inventoryItems;
        public IReadOnlyList<HudItemEntry> SidePacks => sidePacks;
        public IReadOnlyDictionary<EquipMask, HudItemEntry> EquippedItems => equippedItems;
        public IReadOnlyList<HudShortcutEntry> ToolbarShortcuts => toolbarShortcuts;
        public HudGroundContainerState GroundContainer { get; } = new HudGroundContainerState();
        public bool ShowPaperdollBodySlots { get; set; }
        public bool IsPaperdollViewportActive => ShowPanelsDock && ActiveTab == HudPanelTab.Inventory && !ShowPaperdollBodySlots && paperdollViewportEl != null && paperdollViewportEl.Visible;
        public UiRect PaperdollViewportRect => IsPaperdollViewportActive ? paperdollViewportEl.Bounds : default;
        public float PaperdollCurrentHeading { get; set; } = PaperdollHeadingDegrees;
        public float PaperdollZoomOffset { get; set; }
        public bool IsExamineCreatureViewportActive => ShowExaminePanel && CurrentExamine != null && CurrentExamine.EffectiveKind == AppraisalKind.Creature && examineCreatureViewportEl != null && examineCreatureViewportEl.Visible && examineCreatureViewportEl.Bounds.Width > 0;
        public UiRect ExamineCreatureViewportRect => IsExamineCreatureViewportActive ? examineCreatureViewportEl.Bounds : default;
        public float ExamineCurrentHeading { get; set; } = PaperdollHeadingDegrees;

        public void ResetPaperdollCamera()
        {
            PaperdollCurrentHeading = PaperdollHeadingDegrees;
            PaperdollZoomOffset = 0f;
        }

        public void AdjustPaperdollZoom(int scrollDelta)
        {
            PaperdollZoomOffset = Math.Clamp(PaperdollZoomOffset - scrollDelta * 0.15f, -0.9f, 1.0f);
        }
        public int AetheriaSlotsMask { get; set; }
        public float? TargetItemManaFraction { get; set; }
        public int SelectedItemStackCount { get; private set; }
        public int SelectedStackSplitAmount { get; set; } = 1;
        public HudUseTargetState? UseTarget => useTargetState;
        public bool IsUseTargetMode => useTargetState.HasValue;
        public bool StayInChatMode { get; set; }
        public bool IsDraggingItem => activeItemDrag.HasValue;
        public HudItemDragPayload? ActiveItemDrag => activeItemDrag;
        public IReadOnlyList<SpellbookEntry> SpellbookEntries => spellbookEntries;
        public IReadOnlyList<SpellComponentEntry> SpellComponents => spellComponents;
        public IReadOnlyList<HudEnchantmentEntry> BeneficialEnchantments => beneficialEnchantments;
        public IReadOnlyList<HudEnchantmentEntry> HarmfulEnchantments => harmfulEnchantments;

        public HudController(bool loadRetailLayouts = true)
        {
            cachedResolveFontDelegate = ResolveFontCached;
            confirmationDialog = new RetailDialogHost(loadRetailLayouts);
            confirmationDialog.UiSoundTriggered = (a, b) => UiSoundTriggered?.Invoke(a, b);
            root = new UiElement
            {
                ElementId = LayoutMainHud,
                AuthoredWidth = 800,
                AuthoredHeight = 600,
                RightEdge = 1,
                BottomEdge = 1,
                MouseVisible = false
            };

            if (loadRetailLayouts && TryMountRetailHud())
                RetailLayoutsLoaded = true;
            else
                BuildFallbackHud();
        }

        private bool TryMountRetailHud()
        {
            var vitals = UiElement.FromLayoutElement(LayoutVitals, VitalsRootId);
            var radar = UiElement.FromLayoutElement(LayoutRadar, RadarRootId);
            var chat = UiElement.FromLayoutElement(LayoutChat, ChatRootId);
            var toolbar = UiElement.FromLayoutElement(LayoutToolbar, ToolbarRootId);
            if (vitals == null && radar == null && chat == null && toolbar == null)
                return false;

            // Vitals 0x2100006C (160x58, top-center).
            if (vitals != null)
            {
                vitalsPanel = vitals;
                vitals.AuthoredX = 320;
                vitals.AuthoredY = 0;
                vitals.AuthoredWidth = 160;
                vitals.AuthoredHeight = 58;
                vitals.LeftEdge = 3;
                vitals.TopEdge = 1;
                vitals.RightEdge = 3;
                vitals.BottomEdge = 0;
                vitals.ZLevel = 10;
                vitals.Draggable = true;
                vitals.ApplyFloatyLockState(LockUi);

                HideById(vitals, VitalsOrnamentId);
                hpFill = BindMeter(vitals, HpMeterId);
                stamFill = BindMeter(vitals, StamMeterId);
                manaFill = BindMeter(vitals, ManaMeterId);
                hpText = vitals.FindById(HpTextId);
                stamText = vitals.FindById(StamTextId);
                manaText = vitals.FindById(ManaTextId);
                root.AddChild(vitals);
            }

            // Side-by-Side Vitals 0x21000075 (460x26, top-center; retail gmFloatySideVitalsUI).
            var sideVitals = UiElement.FromLayoutElement(LayoutSideBySideVitals, SideBySideVitalsRootId);
            if (sideVitals != null)
            {
                sideVitalsPanel = sideVitals;
                sideVitals.AuthoredX = 170;
                sideVitals.AuthoredY = 0;
                sideVitals.AuthoredWidth = 460;
                sideVitals.AuthoredHeight = 26;
                sideVitals.LeftEdge = 3;
                sideVitals.TopEdge = 1;
                sideVitals.RightEdge = 3;
                sideVitals.BottomEdge = 0;
                sideVitals.ZLevel = 10;
                sideVitals.Draggable = true;
                sideVitals.Visible = SideBySideVitals;
                sideVitals.ApplyFloatyLockState(LockUi);

                HideById(sideVitals, VitalsOrnamentId);
                sideHpFill = BindMeter(sideVitals, HpMeterId);
                sideStamFill = BindMeter(sideVitals, StamMeterId);
                sideManaFill = BindMeter(sideVitals, ManaMeterId);
                sideHpText = sideVitals.FindById(HpTextId);
                sideStamText = sideVitals.FindById(StamTextId);
                sideManaText = sideVitals.FindById(ManaTextId);
                root.AddChild(sideVitals);
            }

            // Radar 0x21000074 (120x140, top-right).
            if (radar != null)
            {
                radarPanel = radar;
                radar.AuthoredX = 680;
                radar.AuthoredY = 0;
                radar.AuthoredWidth = 120;
                radar.AuthoredHeight = 140;
                radar.LeftEdge = 2;
                radar.TopEdge = 1;
                radar.RightEdge = 1;
                radar.BottomEdge = 0;
                radar.ZLevel = 10;
                radar.Draggable = true;
                radar.ApplyFloatyLockState(LockUi);

                if (LockUi)
                    HideById(radar, RadarDragId);
                radarLockBtn = radar.FindById(RadarLockBtnId);
                if (radarLockBtn != null)
                {
                    radarLockBtn.SetState(LockUi ? RadarLockStateLocked : RadarLockStateUnlocked);
                    if (string.IsNullOrEmpty(radarLockBtn.TooltipText))
                        radarLockBtn.TooltipText = "Lock / Unlock UI";
                    radarLockBtn.Clicked = _ => SetLockUi(!LockUi);
                }
                radarDiscEl = radar.FindById(RadarDiscId);
                if (radarDiscEl != null)
                    radarDiscEl.PostCustomDraw = DrawRadarBlips;
                radarCoords = radar.FindById(RadarCoordsId);
                radarNorthEl = radar.FindById(RadarNorthId);
                radarEastEl = radar.FindById(RadarEastId);
                radarSouthEl = radar.FindById(RadarSouthId);
                radarWestEl = radar.FindById(RadarWestId);
                if (radarNorthEl != null)
                {
                    var discCx = radarDiscEl != null ? radarDiscEl.AuthoredX + radarDiscEl.AuthoredWidth * 0.5f : 60f;
                    var discCy = radarDiscEl != null ? radarDiscEl.AuthoredY + radarDiscEl.AuthoredHeight * 0.5f : 60f;
                    var dx = (radarNorthEl.AuthoredX + radarNorthEl.AuthoredWidth * 0.5f) - discCx;
                    var dy = (radarNorthEl.AuthoredY + radarNorthEl.AuthoredHeight * 0.5f) - discCy;
                    var r = MathF.Sqrt(dx * dx + dy * dy);
                    if (r > 10f)
                        radarCompassRadius = r;
                }
                root.AddChild(radar);
            }

            // Chat 0x2100006F (410x100, bottom-left).
            if (chat != null)
            {
                chatPanel = chat;
                chat.AuthoredX = 0;
                chat.AuthoredY = 500;
                chat.AuthoredWidth = 410;
                chat.AuthoredHeight = 100;
                chat.LeftEdge = 1;
                chat.TopEdge = 2;
                chat.RightEdge = 0;
                chat.BottomEdge = 1;
                chat.ZLevel = 10;
                chat.ClipChildren = true;
                chat.Draggable = true;
                chat.ApplyFloatyLockState(LockUi);
                chat.Scrolled = (_, delta) => Chat.ScrollActiveTab(delta);

                chatUnreadArrow = chat.FindById(ChatUnreadArrowId);
                if (chatUnreadArrow != null)
                {
                    chatUnreadArrow.Visible = false;
                    chatUnreadArrow.Clicked = _ => Chat.JumpActiveTabToBottom();
                    if (string.IsNullOrEmpty(chatUnreadArrow.TooltipText))
                        chatUnreadArrow.TooltipText = "Jump to latest chat";
                }
                chatMaximizeBtn = chat.FindById(ChatMaximizeBtnId);
                if (chatMaximizeBtn != null)
                {
                    chatMaximizeBtn.Clicked = _ => ToggleChatMaximize();
                    if (string.IsNullOrEmpty(chatMaximizeBtn.TooltipText))
                        chatMaximizeBtn.TooltipText = "Expand / Collapse Chat";
                }
                var sendBtn = chat.FindById(ChatSendBtnId);
                if (sendBtn != null)
                    sendBtn.Clicked = _ => SubmitCurrentChatInput();
                chatTargetMenuBtn = chat.FindById(ChatTargetMenuBtnId);
                if (chatTargetMenuBtn != null)
                {
                    chatTargetMenuBtn.Clicked = _ => ToggleTalkFocusDropdown();
                    if (string.IsNullOrEmpty(chatTargetMenuBtn.TooltipText))
                        chatTargetMenuBtn.TooltipText = "Select Chat Target";
                }
                for (var i = 0; i < ChatLampButtonIds.Length; i++)
                {
                    var tabIdx = i + 1;
                    var lamp = chat.FindById(ChatLampButtonIds[i]);
                    chatLampButtons[i] = lamp;
                    if (lamp != null)
                    {
                        lamp.Clicked = _ => ToggleFloatingChatWindow(tabIdx);
                        if (string.IsNullOrEmpty(lamp.TooltipText))
                            lamp.TooltipText = $"Toggle Chat Window {tabIdx} ({Chat.Tabs[tabIdx].Name})";
                    }
                }
                ShowScrollbar(chat, ChatScrollbarId);
                chatScrollEl = chat.FindById(ChatScrollbarId);
                BindScrollbarArrows(chatScrollEl, () => Chat.ScrollActiveTab(1), () => Chat.ScrollActiveTab(-1));
                chatLogEl = chat.FindById(ChatLogTextId);
                if (chatLogEl != null)
                {
                    chatLogEl.ClipChildren = true;
                    chatLogEl.CustomDraw = DrawChatLog;
                }

                chatInputBox = chat.FindById(ChatEntryId);
                if (chatInputBox != null)
                    chatInputBox.Clicked = _ => ChatFocused = true;
                root.AddChild(chat);
            }

            MountFloatingChatWindows(loadRetailLayouts: true);

            // Toolbar 0x21000070 (310x100, bottom-right, clipped to row 1 at height 100).
            if (toolbar != null)
            {
                toolbarPanel = toolbar;
                toolbar.AuthoredX = 490;
                toolbar.AuthoredY = 500;
                toolbar.AuthoredWidth = 310;
                toolbar.AuthoredHeight = 100;
                toolbar.LeftEdge = 2;
                toolbar.TopEdge = 2;
                toolbar.RightEdge = 1;
                toolbar.BottomEdge = 1;
                toolbar.ZLevel = 10;
                toolbar.ClipChildren = true;
                toolbar.Draggable = true;
                toolbar.ApplyFloatyLockState(LockUi);
                toolbar.PopulateItemListSlots();

                HideById(toolbar, TargetGlowId);
                toolbarSelFieldEl = toolbar.FindById(ToolbarSelFieldId);
                toolbarInvDragOverlayEl = toolbar.FindById(ToolbarInvDragOverlayId);
                if (toolbarInvDragOverlayEl != null)
                    toolbarInvDragOverlayEl.Visible = false;
                targetNameEl = toolbar.FindById(TargetNameId);
                targetHealthEl = toolbar.FindById(TargetHealthId);
                targetItemManaEl = toolbar.FindById(TargetItemManaId);
                targetStackEntryEl = toolbar.FindById(TargetStackEntryId);
                targetStackSliderEl = toolbar.FindById(TargetStackSliderId);
                if (targetItemManaEl != null)
                    targetItemManaEl.Visible = false;
                if (targetStackEntryEl != null)
                {
                    targetStackEntryEl.Visible = false;
                    targetStackEntryEl.Clicked = _ => FocusStackSplitEntry();
                }
                if (targetStackSliderEl != null)
                    targetStackSliderEl.Visible = false;

                for (var i = 0; i < ToolbarShortcutSlotIds.Length; i++)
                    toolbarShortcutEls[i] = toolbar.FindById(ToolbarShortcutSlotIds[i]);

                stancePeaceEl = BindStanceIcon(toolbar, ToolbarStancePeaceId, "Peace Mode (~)");
                stanceMeleeEl = BindStanceIcon(toolbar, ToolbarStanceMeleeId, "Melee Mode (~)");
                stanceMissileEl = BindStanceIcon(toolbar, ToolbarStanceMissileId, "Missile Mode (~)");
                stanceMagicEl = BindStanceIcon(toolbar, ToolbarStanceMagicId, "Magic Mode (~)");

                BindTabClick(toolbar, TabInventoryId, HudPanelTab.Inventory);
                BindTabClick(toolbar, TabCharId, HudPanelTab.Paperdoll);
                BindTabClick(toolbar, TabMagicId, HudPanelTab.Spellbook);
                BindTabClick(toolbar, TabJournalId, HudPanelTab.Journal);
                BindTabClick(toolbar, TabMapId, HudPanelTab.Map);
                BindTabClick(toolbar, TabOptionsId, HudPanelTab.Options);
                BindTabClick(toolbar, TabSocialId, HudPanelTab.Social);
                toolbarUseBtn = toolbar.FindById(ToolbarUseBtnId);
                if (toolbarUseBtn != null)
                {
                    if (string.IsNullOrEmpty(toolbarUseBtn.TooltipText))
                        toolbarUseBtn.TooltipText = "Use Selected";
                    toolbarUseBtn.Clicked = _ => UseSelectedRequested?.Invoke();
                }
                var examineBtn = toolbar.FindById(ToolbarExamineBtnId);
                if (examineBtn != null)
                {
                    if (string.IsNullOrEmpty(examineBtn.TooltipText))
                        examineBtn.TooltipText = "Examine Selected (E)";
                    examineBtn.Clicked = _ => ExamineTargetRequested?.Invoke();
                }
                AssignDefaultTooltip(toolbar, TabInventoryId, "Inventory");
                AssignDefaultTooltip(toolbar, TabCharId, "Character / Paperdoll");
                AssignDefaultTooltip(toolbar, TabMagicId, "Spellbook");
                AssignDefaultTooltip(toolbar, TabJournalId, "Quest Journal");
                AssignDefaultTooltip(toolbar, TabMapId, "Map");
                AssignDefaultTooltip(toolbar, TabOptionsId, "Options");
                AssignDefaultTooltip(toolbar, TabSocialId, "Social / Fellowship");
                root.AddChild(toolbar);
            }

            // Panels dock 0x2100006E (retail 310x372, right-flush above the 100px toolbar).
            var panels = UiElement.FromLayoutElement(LayoutPanels, PanelsRootId);
            if (panels != null)
            {
                dockPanel = panels;
                panels.ResizeAuthored(310, 372);
                panels.AuthoredX = 490;
                panels.AuthoredY = 128;
                panels.LeftEdge = 2;
                panels.TopEdge = 2;
                panels.RightEdge = 1;
                panels.BottomEdge = 1;
                panels.ZLevel = 11;
                panels.ClipChildren = true;
                panels.Draggable = true;
                panels.Visible = ShowPanelsDock;
                panels.ApplyFloatyLockState(LockUi);

                var body = panels.FindById(PanelsBodyId);
                if (body != null)
                {
                    panelsBody = body;
                    foreach (var child in body.Children)
                    {
                        child.Visible = child.ElementId == PanelsInventorySlotId;
                        WireDockPageTabsAndClose(child);
                    }

                    RegisterPanelPage(body, HudPanelTab.Inventory, PanelsInventorySlotId);
                    RegisterPanelPage(body, HudPanelTab.Paperdoll, PanelsCharSlotId);
                    RegisterPanelPage(body, HudPanelTab.Spellbook, PanelsMagicSlotId);
                    RegisterPanelPage(body, HudPanelTab.Journal, PanelsJournalSlotId);
                    RegisterPanelPage(body, HudPanelTab.Map, PanelsMapSlotId);
                    RegisterPanelPage(body, HudPanelTab.Options, PanelsOptionsSlotId);
                    RegisterPanelPage(body, HudPanelTab.Social, PanelsSocialSlotId);
                    RegisterPanelPage(body, HudPanelTab.Vitae, PanelsVitaeSlotId);
                    RegisterPanelPage(body, HudPanelTab.Buffs, PanelsBuffsSlotId);
                    RegisterPanelPage(body, HudPanelTab.Debuffs, PanelsDebuffsSlotId);
                    RegisterPanelPage(body, HudPanelTab.Book, PanelsBookSlotId);
                    RegisterPanelPage(body, HudPanelTab.CharacterInfo, PanelsCharInfoSlotId);
                    RegisterPanelPage(body, HudPanelTab.MiniGame, PanelsMiniGameSlotId);
                    RegisterPanelPage(body, HudPanelTab.LinkStatus, PanelsLinkStatusSlotId);
                    vitaeTextEl = body.FindById(VitaeMainTextId);
                    linkStatusTextEl = body.FindById(LinkStatusMainTextId);

                    if (panelPages.TryGetValue(HudPanelTab.MiniGame, out var miniGamePage))
                        BindMiniGamePanelElements(miniGamePage);

                    if (panelPages.TryGetValue(HudPanelTab.Paperdoll, out var charPage))
                        BindCharacterPanelElements(charPage);

                    if (panelPages.TryGetValue(HudPanelTab.Social, out var socialPage))
                        BindSocialPanelElements(socialPage);

                    if (panelPages.TryGetValue(HudPanelTab.Map, out var mapPage))
                        BindMapPanelElements(mapPage);

                    if (panelPages.TryGetValue(HudPanelTab.Journal, out var questPage))
                        BindQuestPanelElements(questPage);

                    if (panelPages.TryGetValue(HudPanelTab.Options, out var optionsPage))
                        BindOptionsPanelElements(optionsPage);

                    if (panelPages.TryGetValue(HudPanelTab.CharacterInfo, out var charInfoPage))
                    {
                        charInfoTitleEl = charInfoPage.FindById(CharInfoTitleId);
                        charInfoTextEl = charInfoPage.FindById(CharInfoTextId);
                        charInfoScrollEl = charInfoPage.FindById(CharInfoScrollId);
                        if (charInfoTitleEl != null && string.IsNullOrWhiteSpace(charInfoTitleEl.Text))
                            charInfoTitleEl.Text = "Character Information";
                        if (charInfoTextEl != null)
                        {
                            charInfoTextEl.ClipChildren = true;
                            charInfoTextEl.HorizontalJustification = 1u;
                            charInfoTextEl.VerticalJustification = 0u;
                            charInfoTextEl.Scrolled = (_, delta) => charInfoTextEl.ScrollText(-delta * 48);
                        }
                        if (charInfoScrollEl != null)
                        {
                            charInfoScrollEl.Visible = false;
                            BindScrollbarArrows(charInfoScrollEl, () => charInfoTextEl?.ScrollText(-48), () => charInfoTextEl?.ScrollText(48));
                        }
                    }

                    if (panelPages.TryGetValue(HudPanelTab.Book, out var bookPage))
                    {
                        bookTitleEl = bookPage.FindById(BookTitleId);
                        bookTextEl = bookPage.FindById(BookTextId);
                        bookPrevBtn = bookPage.FindById(BookPrevBtnId);
                        bookNextBtn = bookPage.FindById(BookNextBtnId);
                        bookPageMenuEl = bookPage.FindById(BookPageMenuId);
                        bookPageNumEl = bookPageMenuEl?.FindById(BookPageNumberId) ?? bookPage.FindById(BookPageNumberId);
                        bookAuthorEl = bookPageMenuEl?.FindById(BookAuthorId) ?? bookPage.FindById(BookAuthorId);
                        if (bookPageMenuEl != null)
                            bookPageMenuEl.Clicked = _ => ToggleBookPageDropdown();
                        if (bookTextEl != null)
                        {
                            bookTextEl.ClipChildren = true;
                            bookTextEl.CustomDraw = DrawBookBody;
                            bookTextEl.Scrolled = (_, delta) => bookTextScroll = Math.Max(0, bookTextScroll - delta);
                            bookTextEl.Clicked = _ =>
                            {
                                if (Book.IsOpen && Book.CanEditCurrentPage)
                                {
                                    BlurTextInputs(keepBook: true);
                                    BookEditFocused = true;
                                }
                            };
                        }
                        if (bookPrevBtn != null)
                            bookPrevBtn.Clicked = _ => TurnBookPage(-1);
                        if (bookNextBtn != null)
                            bookNextBtn.Clicked = _ => TurnBookPage(1);
                    }

                    if (panelPages.TryGetValue(HudPanelTab.Buffs, out var buffsPage))
                    {
                        BindIndicatorPanelCloseButton(buffsPage);
                        buffsListEl = buffsPage.FindById(EffectsListBoxId);
                        buffsScrollEl = buffsPage.FindById(EffectsListScrollId);
                        buffsInfoEl = buffsPage.FindById(EffectsInfoTextId);
                        if (buffsListEl != null)
                        {
                            buffsListEl.ClipChildren = true;
                            buffsListEl.CustomDraw = (el, list, clip) => DrawEffectsList(beneficialEnchantments, isBeneficial: true, el, list, clip);
                            buffsListEl.Scrolled = (_, delta) => buffsScrollOffset = Math.Max(0, buffsScrollOffset - delta);
                        }
                        BindScrollbarArrows(buffsScrollEl, () => buffsScrollOffset = Math.Max(0, buffsScrollOffset - 1), () => buffsScrollOffset++);
                    }
                    if (panelPages.TryGetValue(HudPanelTab.Debuffs, out var debuffsPage))
                    {
                        BindIndicatorPanelCloseButton(debuffsPage);
                        debuffsListEl = debuffsPage.FindById(EffectsListBoxId);
                        debuffsScrollEl = debuffsPage.FindById(EffectsListScrollId);
                        debuffsInfoEl = debuffsPage.FindById(EffectsInfoTextId);
                        if (debuffsListEl != null)
                        {
                            debuffsListEl.ClipChildren = true;
                            debuffsListEl.CustomDraw = (el, list, clip) => DrawEffectsList(harmfulEnchantments, isBeneficial: false, el, list, clip);
                            debuffsListEl.Scrolled = (_, delta) => debuffsScrollOffset = Math.Max(0, debuffsScrollOffset - delta);
                        }
                        BindScrollbarArrows(debuffsScrollEl, () => debuffsScrollOffset = Math.Max(0, debuffsScrollOffset - 1), () => debuffsScrollOffset++);
                    }

                    dockContent = body.FindById(PanelsInventorySlotId) ?? body;
                    dockContent.ClipChildren = true;
                    dockContent.PopulateItemListSlots();
                    dockContent.PostCustomDraw = DrawActiveDockPanel;

                    foreach (var hiddenSlot in DefaultHiddenPaperDollSlots)
                        HideById(dockContent, hiddenSlot);

                    ShowScrollbar(dockContent, InventoryGridScrollbarId);
                    invGridScrollEl = dockContent.FindById(InventoryGridScrollbarId);
                    BindScrollbarArrows(invGridScrollEl, () => ScrollInventoryGrid(1), () => ScrollInventoryGrid(-1));

                    invTitleEl = dockContent.FindById(InventoryTitleId);
                    invContentsEl = dockContent.FindById(InventoryContentsTitleId);
                    invBurdenTextEl = dockContent.FindById(InventoryBurdenTextId);
                    invBurdenMeterEl = dockContent.FindById(InventoryBurdenMeterId);
                    invTopContainerEl = dockContent.FindById(InventoryTopContainerId);
                    invSidePacksEl = dockContent.FindById(InventorySidePacksId);
                    invItemGridEl = dockContent.FindById(InventoryItemGridId);
                    if (invItemGridEl != null)
                        invItemGridEl.Scrolled = (_, delta) => ScrollInventoryGrid(delta);

                    paperdollPanelEl = dockContent.FindById(PaperdollPanelId) ?? dockContent;
                    paperdollViewportEl = paperdollPanelEl.FindById(PaperdollViewportId);
                    if (paperdollViewportEl != null)
                        paperdollViewportEl.CustomDraw = (el, list, clip) =>
                        {
                            if (IsPaperdollViewportActive && !el.Bounds.IsEmpty)
                                list.AddViewport(PaperdollViewportElementId, el.Bounds, clip);
                        };
                    paperdollDragMaskEl = paperdollPanelEl.FindById(PaperdollDragMaskId);
                    paperdollDragOverlayEl = paperdollPanelEl.FindById(PaperdollDragOverlayId);
                    if (paperdollDragOverlayEl != null)
                        paperdollDragOverlayEl.Visible = false;
                    paperdollSlotsCheckboxEl = paperdollPanelEl.FindById(PaperdollSlotsCheckboxId);
                    if (paperdollSlotsCheckboxEl != null)
                    {
                        if (string.IsNullOrEmpty(paperdollSlotsCheckboxEl.TooltipText))
                            paperdollSlotsCheckboxEl.TooltipText = "Toggle armor body slots";
                        paperdollSlotsCheckboxEl.Clicked = _ => SetShowPaperdollBodySlots(!ShowPaperdollBodySlots);
                    }
                    paperdollSlots.Clear();
                    foreach (var (slotId, mask, label) in PaperdollSlotDefinitions)
                    {
                        var slotList = paperdollPanelEl.FindById(slotId);
                        if (slotList != null)
                            paperdollSlots.Add((slotList, mask, label));
                    }
                    ApplyPaperdollSlotVisibility();

                    var magicPage = body.FindById(PanelsMagicSlotId);
                    if (magicPage != null)
                    {
                        spellbookPanelEl = magicPage.FindById(SpellbookPageContentId);
                        if (spellbookPanelEl != null)
                        {
                            spellbookFilterButtons.Clear();
                            foreach (var (btnId, bit, tip) in SpellbookSchoolButtons)
                                BindSpellbookFilterButton(spellbookPanelEl, btnId, bit, tip);
                            foreach (var (btnId, bit, tip) in SpellbookLevelButtons)
                            {
                                BindSpellbookFilterButton(spellbookPanelEl, btnId, bit, tip);
                                // Retail level checkboxes inherit a 90px template whose empty right half overlaps Delete (0x100002A5).
                                var lvlBtn = spellbookPanelEl.FindById(btnId);
                                if (lvlBtn != null && lvlBtn.AuthoredWidth > 38)
                                    lvlBtn.AuthoredWidth = 38;
                            }

                            spellbookDeleteBtn = spellbookPanelEl.FindById(SpellbookDeleteBtnId);
                            if (spellbookDeleteBtn != null)
                            {
                                if (string.IsNullOrEmpty(spellbookDeleteBtn.TooltipText))
                                    spellbookDeleteBtn.TooltipText = "Remove selected spell from spellbook";
                                spellbookDeleteBtn.Clicked = _ => RequestDeleteSelectedSpell();
                            }

                            spellbookListEl = spellbookPanelEl.FindById(SpellbookListId) ?? spellbookPanelEl;
                            spellbookListEl.ClipChildren = true;
                            spellbookListEl.PostCustomDraw = DrawSpellbookList;
                            spellbookListEl.Scrolled = (_, delta) => ScrollSpellbook(delta);
                            ShowScrollbar(spellbookPanelEl, SpellbookScrollId);
                            spellbookScrollEl = spellbookPanelEl.FindById(SpellbookScrollId);
                            BindScrollbarArrows(spellbookScrollEl, () => ScrollSpellbook(1), () => ScrollSpellbook(-1));
                        }

                        spellComponentListEl = magicPage.FindById(SpellComponentListId);
                        if (spellComponentListEl != null)
                        {
                            spellComponentListEl.ClipChildren = true;
                            spellComponentListEl.CustomDraw = DrawSpellComponentsList;
                            spellComponentListEl.Scrolled = (_, delta) => ScrollSpellComponents(delta);
                        }
                        spellComponentScrollEl = magicPage.FindById(SpellComponentScrollId);
                        if (spellComponentScrollEl != null)
                            BindScrollbarArrows(spellComponentScrollEl, () => ScrollSpellComponents(1), () => ScrollSpellComponents(-1));
                    }

                    mapPanel = body.FindById(PanelsMapSlotId);
                }
                root.AddChild(panels);
            }

            // Ground Container (<ENVP> 0x100005FD -> ExternalContainerPanel 0x1000005D).
            var env = UiElement.FromLayoutChild(LayoutMainHud, EnvPanelRootId)
                ?? UiElement.FromLayoutElement(LayoutEnvironment, EnvPanelBaseRootId);
            if (env != null)
            {
                envPanel = env;
                env.ZLevel = 8;
                env.Draggable = true;
                env.Visible = false;
                env.ApplyFloatyLockState(LockUi);
                env.PopulateItemListSlots();

                groundContainerPage = env.FindById(GroundContainerPageId);
                if (groundContainerPage != null)
                {
                    // Hide sibling environment pages (vendor, salvage, slumlord) until their own slices mount them.
                    var containerParent = groundContainerPage.Parent;
                    if (containerParent != null)
                        foreach (var sibling in containerParent.Children)
                            sibling.Visible = sibling == groundContainerPage;

                    groundTopEl = groundContainerPage.FindById(GroundContainerTopId);
                    groundSubPacksEl = groundContainerPage.FindById(GroundContainerSubPacksId);
                    groundItemsEl = groundContainerPage.FindById(GroundContainerItemGridId);
                    if (groundItemsEl != null)
                        groundItemsEl.Scrolled = (_, delta) => ScrollGroundGrid(delta);
                    groundItemsScrollEl = groundContainerPage.FindById(GroundContainerScrollId);
                    if (groundItemsScrollEl != null)
                    {
                        groundItemsScrollEl.ScrollbarIsHorizontal = true;
                        BindScrollbarArrows(groundItemsScrollEl, () => ScrollGroundGrid(1), () => ScrollGroundGrid(-1));
                    }
                    var groundCloseBtn = groundContainerPage.FindById(GroundContainerCloseBtnId);
                    if (groundCloseBtn != null)
                        groundCloseBtn.Clicked = _ => CloseGroundContainer(notify: true);
                }

                // Vendor page (<ENVP> -> 0x10000062).
                vendorPage = env.FindById(VendorPageId);
                if (vendorPage != null)
                {
                    vendorPage.Visible = false;
                    BindVendorElements(vendorPage);
                }

                // Secure Trade page (<ENVP> -> 0x1000005F).
                var envTrade = env.FindById(SecureTradePageId);
                if (envTrade != null)
                {
                    envTrade.Visible = false;
                    tradePanel = envTrade;
                    tradeHostedInEnvPanel = true;
                    BindTradeElements(envTrade);
                }

                // Salvage page (<ENVP> -> 0x1000005E).
                var envSalvage = env.FindById(SalvagePageId);
                if (envSalvage != null)
                {
                    envSalvage.Visible = false;
                    salvagePage = envSalvage;
                    salvageHostedInEnvPanel = true;
                    BindSalvageElements(envSalvage);
                }

                // Slumlord page (<ENVP> -> 0x10000060).
                var envSlumlord = env.FindById(SlumlordPageId);
                if (envSlumlord != null)
                {
                    envSlumlord.Visible = false;
                    slumlordPage = envSlumlord;
                    slumlordHostedInEnvPanel = true;
                    BindSlumlordElements(envSlumlord);
                }

                root.AddChild(env);
            }

            // Combat Bar (<COMB> 0x100006B5 -> CombatWindow 0x1000005C + SpellcastingPanel 0x10000061).
            var comb = UiElement.FromLayoutChild(LayoutMainHud, CombPanelRootId);
            if (comb != null)
            {
                combPanel = comb;
                comb.ZLevel = 9;
                comb.Draggable = true;
                comb.Visible = false;
                comb.PopulateItemListSlots();
                comb.ApplyFloatyLockState(LockUi);

                combatWindowPage = comb.FindById(CombatWindowPageId);
                spellcastingPage = comb.FindById(SpellcastingPageId);
                if (spellcastingPage != null)
                {
                    spellcastingPage.Visible = false;
                    spellcastingBackgroundEl = spellcastingPage.FindById(SpellcastingBackgroundId) ?? comb.FindById(SpellcastingBackgroundId);
                    spellcastingCaptionEl = spellcastingPage.FindById(SpellcastingCaptionId) ?? comb.FindById(SpellcastingCaptionId);
                    spellcastingCastBtn = spellcastingPage.FindById(SpellcastingCastBtnId) ?? comb.FindById(SpellcastingCastBtnId);
                    if (spellcastingCastBtn != null)
                        spellcastingCastBtn.Clicked = _ => CastSelectedSpell();

                    spellcastingEndowmentEl = spellcastingPage.FindById(SpellcastingEndowmentId) ?? comb.FindById(SpellcastingEndowmentId);
                    if (spellcastingEndowmentEl != null)
                    {
                        spellcastingEndowmentUnderlayEl = spellcastingEndowmentEl.FindById(SpellcastingEndowmentUnderlayId);
                        spellcastingEndowmentOverlayEl = spellcastingEndowmentEl.FindById(SpellcastingEndowmentOverlayId);
                        spellcastingEndowmentSelectedEl = spellcastingEndowmentEl.FindById(SpellcastingEndowmentSelectedId);
                        spellcastingEndowmentEl.MouseVisible = true;
                        spellcastingEndowmentEl.Visible = false;
                        spellcastingEndowmentEl.Clicked = _ => HandleEndowmentClick();
                    }

                    for (var i = 0; i < SpellbarTabButtonIds.Length; i++)
                    {
                        var tabIdx = i;
                        var tabBtn = spellcastingPage.FindById(SpellbarTabButtonIds[i]) ?? comb.FindById(SpellbarTabButtonIds[i]);
                        spellbarTabButtons[i] = tabBtn;
                        if (tabBtn != null)
                        {
                            if (string.IsNullOrEmpty(tabBtn.TooltipText))
                                tabBtn.TooltipText = $"Spell Bar Tab {i + 1}";
                            tabBtn.Clicked = _ => SelectSpellBarTab(tabIdx);
                        }

                        var tabPage = spellcastingPage.FindById(SpellbarTabPageIds[i]) ?? comb.FindById(SpellbarTabPageIds[i]);
                        spellbarTabPages[i] = tabPage;
                        if (tabPage != null)
                        {
                            tabPage.Visible = i == ActiveSpellBarIndex;
                            var scrollEl = tabPage.FindById(SpellcastingSubMenuScrollId);
                            spellbarTabScrolls[i] = scrollEl;
                            if (scrollEl != null)
                            {
                                scrollEl.Visible = true;
                                scrollEl.MouseVisible = false;
                                var leftBtn = scrollEl.FindById(SpellcastingScrollLeftBtnId);
                                if (leftBtn != null)
                                    leftBtn.Clicked = _ => ScrollSpellbar(1);
                                var rightBtn = scrollEl.FindById(SpellcastingScrollRightBtnId);
                                if (rightBtn != null)
                                    rightBtn.Clicked = _ => ScrollSpellbar(-1);
                            }

                            var listEl = tabPage.FindById(SpellcastingSubMenuListId);
                            spellbarTabLists[i] = listEl;
                            if (listEl != null)
                            {
                                listEl.ClipChildren = true;
                                if (listEl.Children.Count == 0)
                                    listEl.PostCustomDraw = (el, list, clip) => DrawSpellbarStrip(tabIdx, el, list, clip);
                                listEl.Scrolled = (_, delta) => ScrollSpellbar(delta);
                            }
                        }
                    }
                }

                if (combatWindowPage != null)
                {
                    combatWindowPage.Visible = false;
                    combatDesiredPowerEl = combatWindowPage.FindById(CombatDesiredPowerId);
                    combatActualPowerEl = combatWindowPage.FindById(CombatActualPowerId);
                    combatRecklessnessEl = combatWindowPage.FindById(CombatRecklessnessId);
                    if (combatRecklessnessEl != null)
                        combatRecklessnessEl.Visible = false;

                    combatHighBtn = combatWindowPage.FindById(CombatHeightHighId);
                    combatMedBtn = combatWindowPage.FindById(CombatHeightMediumId);
                    combatLowBtn = combatWindowPage.FindById(CombatHeightLowId);
                    AssignDefaultTooltip(combatWindowPage, CombatHeightHighId, "High Attack (hold to charge)");
                    AssignDefaultTooltip(combatWindowPage, CombatHeightMediumId, "Medium Attack (hold to charge)");
                    AssignDefaultTooltip(combatWindowPage, CombatHeightLowId, "Low Attack (hold to charge)");

                    // Retail gmCombatUI sets 0x10000053 ("Repeat Attacks") & 0x10000054 ("Auto Target") from StringTable 0x23000003.
                    combatOptAutoRepeatEl = BindCombatOptionBox(combatWindowPage, CombatOptAutoRepeatId, CharacterOption.AutoRepeatAttacks, "Repeat Attacks", "Auto-Repeat Attacks");
                    combatOptAutoTargetEl = BindCombatOptionBox(combatWindowPage, CombatOptAutoTargetId, CharacterOption.AutoTarget, "Auto Target", "Auto-Target");
                    combatOptKeepInViewEl = BindCombatOptionBox(combatWindowPage, CombatOptKeepInViewId, CharacterOption.KeepCombatTargetsInView, "Keep in View", "Keep Combat Target in View");
                }
                root.AddChild(comb);
            }

            // Power / Accuracy / Jump Bar (<PBAR> 0x10000613).
            var pbar = UiElement.FromLayoutChild(LayoutMainHud, PowerBarRootId);
            if (pbar != null)
            {
                powerBarPanel = pbar;
                pbar.ZLevel = 8;
                pbar.Draggable = true;
                pbar.Visible = false;
                pbar.ApplyFloatyLockState(LockUi);

                powerBarMeterEl = pbar.FindById(PowerBarMeterId);
                powerBarTextEl = pbar.FindById(PowerBarTextId);
                powerBarRecklessnessEl = pbar.FindById(PowerBarRecklessnessId);
                if (powerBarRecklessnessEl != null)
                    powerBarRecklessnessEl.Visible = false;
                root.AddChild(pbar);
            }

            // Indicators Bar (<INDI> 0x10000611) — Link, Buffs, Debuffs, Vitae, Burden, MiniGame lamps.
            var indi = UiElement.FromLayoutChild(LayoutMainHud, IndicatorsRootId);
            if (indi != null)
            {
                indicatorsPanel = indi;
                indi.ZLevel = 9;
                indi.Draggable = true;
                indi.ApplyFloatyLockState(LockUi);

                linkLampEl = indi.FindById(LinkLampId);
                if (linkLampEl != null)
                    linkLampEl.Clicked = _ => ToggleIndicatorPanel(HudPanelTab.LinkStatus);
                buffsLampEl = indi.FindById(BuffsLampId);
                if (buffsLampEl != null)
                    buffsLampEl.Clicked = _ => ToggleIndicatorPanel(HudPanelTab.Buffs);
                debuffsLampEl = indi.FindById(DebuffsLampId);
                if (debuffsLampEl != null)
                    debuffsLampEl.Clicked = _ => ToggleIndicatorPanel(HudPanelTab.Debuffs);
                vitaeLampEl = indi.FindById(VitaeLampId);
                if (vitaeLampEl != null)
                    vitaeLampEl.Clicked = _ => ToggleIndicatorPanel(HudPanelTab.Vitae);
                burdenLampEl = indi.FindById(BurdenLampId);
                if (burdenLampEl != null)
                    burdenLampEl.Clicked = _ => ToggleIndicatorPanel(HudPanelTab.CharacterInfo);
                miniGameLampEl = indi.FindById(MiniGameLampId);
                if (miniGameLampEl != null)
                    miniGameLampEl.Clicked = _ => ToggleIndicatorPanel(HudPanelTab.MiniGame);
                var logoutBtn = indi.FindById(IndicatorsLogoutBtnId);
                if (logoutBtn != null)
                    logoutBtn.Clicked = _ => RequestLogoffWithConfirmation();
                root.AddChild(indi);
            }

            // Floaty Examine panel 0x2100006B (root 0x100005F2, retail 310x400 with 8-piece borders, title bar, close button, and 3 examine pages).
            var examine = UiElement.FromLayoutElement(LayoutExamine, ExamineRootId);
            if (examine != null)
            {
                examinePanel = examine;
                examine.AuthoredX = 16;
                examine.AuthoredY = 96;
                examine.LeftEdge = 1;
                examine.TopEdge = 1;
                examine.RightEdge = 0;
                examine.BottomEdge = 0;
                examine.ZLevel = 6;
                examine.Draggable = true;
                examine.Visible = ShowExaminePanel;
                examine.ApplyFloatyLockState(LockUi);

                examineItemPage = examine.FindById(ExamineItemPageId);
                examineCreaturePage = examine.FindById(ExamineCreaturePageId);
                examineSpellPage = examine.FindById(ExamineSpellPageId);
                if (examineCreaturePage != null)
                    examineCreaturePage.Visible = false;
                if (examineSpellPage != null)
                    examineSpellPage.Visible = false;
                // 0x100005F8 overlays the same semi-transparent scrim (0x06004CC2) over 0x1000012E via retail Blit_Normal copy; hide to avoid double-blending in alpha pass.
                HideById(examine, ExamineScrollGutterId);

                examineTitleEl = examine.FindById(ExamineTitleId);
                var examineCloseBtn = examine.FindById(ExamineCloseBtnId);
                if (examineCloseBtn != null)
                    examineCloseBtn.Clicked = _ => CloseExaminePanel();
                examineIconEl = examine.FindById(ExamineIconId);
                examineBodyEl = examine.FindById(ExamineBodyTextId);
                if (examineBodyEl != null)
                {
                    examineBodyEl.ClipChildren = true;
                    examineBodyEl.PostCustomDraw = DrawExamineBody;
                    examineBodyEl.Scrolled = (_, delta) => examineScrollOffset = Math.Max(0, examineScrollOffset - delta);
                }
                examineInscriptionEl = examine.FindById(ExamineInscriptionBoxId);
                if (examineInscriptionEl != null)
                {
                    examineInscriptionEl.Clicked = _ =>
                    {
                        if (CurrentExamine != null && CurrentExamine.CanEditInscription)
                        {
                            BlurTextInputs(keepInscription: true);
                            InscriptionFocused = true;
                        }
                    };
                }
                examineSignatureEl = examine.FindById(ExamineSignatureId);

                if (examineCreaturePage != null)
                {
                    examineCreatureLevelEl = examineCreaturePage.FindById(ExamineCreatureLevelId);
                    examineCreatureViewportEl = examine.FindById(ExamineCreatureViewportElementId);
                    examineCreatureStatsEl = examineCreaturePage.FindById(ExamineCreatureStatsListId);
                    if (examineCreatureStatsEl != null)
                    {
                        examineCreatureStatsEl.ClipChildren = true;
                        examineCreatureStatsEl.CustomDraw = DrawExamineCreatureStats;
                    }
                    examineCreatureExtraEl = examineCreaturePage.FindById(ExamineCreatureExtraListId);
                    if (examineCreatureExtraEl != null)
                    {
                        examineCreatureExtraEl.ClipChildren = true;
                        examineCreatureExtraEl.CustomDraw = DrawExamineCreatureExtra;
                        examineCreatureExtraEl.Scrolled = (_, delta) => examineScrollOffset = Math.Max(0, examineScrollOffset - delta);
                    }
                    examineCreatureSubpanelEl = examineCreaturePage.FindById(ExamineCreatureSubpanelId);
                    examineCreatureSpeciesEl = examineCreaturePage.FindById(ExamineCreatureSpeciesId);
                    examineCharSubpanelEl = examineCreaturePage.FindById(ExamineCharSubpanelId);
                    examineCharHeritageEl = examineCreaturePage.FindById(ExamineCharHeritageId);
                    examineCharProfessionEl = examineCreaturePage.FindById(ExamineCharProfessionId);
                    examineCharPkEl = examineCreaturePage.FindById(ExamineCharPkId);
                    examineCharAllegianceEl = examineCreaturePage.FindById(ExamineCharAllegianceId);
                }

                if (examineSpellPage != null)
                {
                    examineSpellSchoolEl = examineSpellPage.FindById(ExamineSpellSchoolId);
                    examineSpellIconEl = examineSpellPage.FindById(ExamineSpellIconId);
                    examineSpellManaEl = examineSpellPage.FindById(ExamineSpellManaId);
                    examineSpellDurationEl = examineSpellPage.FindById(ExamineSpellDurationId);
                    examineSpellRangeEl = examineSpellPage.FindById(ExamineSpellRangeId);
                    examineSpellTextEl = examineSpellPage.FindById(ExamineSpellTextId);
                    if (examineSpellTextEl != null)
                    {
                        examineSpellTextEl.ClipChildren = true;
                        examineSpellTextEl.CustomDraw = DrawExamineSpellText;
                        examineSpellTextEl.Scrolled = (_, delta) => examineScrollOffset = Math.Max(0, examineScrollOffset - delta);
                    }
                    examineSpellFormulaEl = examineSpellPage.FindById(ExamineSpellFormulaListId);
                    if (examineSpellFormulaEl != null)
                    {
                        examineSpellFormulaEl.ClipChildren = true;
                        examineSpellFormulaEl.CustomDraw = DrawExamineSpellFormula;
                    }
                }
                root.AddChild(examine);
            }

            // Fallback standalone Secure Trade panel 0x2100000D (root 0x1000007A) when <ENVP> did not provide 0x1000005F.
            if (tradePanel == null)
            {
                var trade = UiElement.FromLayoutElement(LayoutSecureTrade, TradeRootId);
                if (trade != null)
                {
                    tradePanel = trade;
                    trade.AuthoredX = 180;
                    trade.AuthoredY = 120;
                    trade.LeftEdge = 3;
                    trade.TopEdge = 3;
                    trade.RightEdge = 3;
                    trade.BottomEdge = 3;
                    trade.ZLevel = 5;
                    trade.Draggable = true;
                    trade.Visible = Trade.Visible;
                    BindTradeElements(trade);
                    root.AddChild(trade);
                }
            }

            var kb = UiElement.FromLayoutElement(LayoutKeyboard, KeyboardRootId);
            if (kb != null)
            {
                keyboardModalPanel = kb;
                kb.Visible = false;
                kb.LeftEdge = 3;
                kb.TopEdge = 3;
                kb.RightEdge = 3;
                kb.BottomEdge = 3;
                kb.ZLevel = 1;
                kb.ClipChildren = true;
                kb.Draggable = true;
                BindKeyboardModalElements(kb);
                root.AddChild(kb);
            }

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

            return true;
        }

        private void BuildFallbackHud()
        {
            vitalsPanel = new UiElement
            {
                ElementId = LayoutVitals,
                AuthoredX = 12,
                AuthoredY = 12,
                AuthoredWidth = 210,
                AuthoredHeight = 68,
                ZLevel = 10,
                Draggable = true,
                BackgroundColor = new UiColor(16, 18, 24, 200),
                BorderColor = new UiColor(120, 105, 72, 230),
                CustomDraw = DrawFallbackVitals
            };
            root.AddChild(vitalsPanel);

            chatPanel = new UiElement
            {
                ElementId = LayoutChat,
                AuthoredX = 12,
                AuthoredY = 432,
                AuthoredWidth = 420,
                AuthoredHeight = 156,
                ZLevel = 10,
                TopEdge = 2,
                BottomEdge = 1,
                ClipChildren = true,
                Draggable = true,
                BackgroundColor = new UiColor(12, 14, 18, 195),
                BorderColor = new UiColor(120, 105, 72, 230),
                CustomDraw = DrawChatLog,
                Scrolled = (_, delta) => Chat.ScrollActiveTab(delta)
            };
            chatInputBox = new UiElement
            {
                ElementId = LayoutChat + 1,
                AuthoredX = 4,
                AuthoredY = 130,
                AuthoredWidth = 412,
                AuthoredHeight = 22,
                ZLevel = 5,
                TopEdge = 2,
                RightEdge = 1,
                BottomEdge = 1,
                BackgroundColor = new UiColor(24, 28, 36, 230),
                BorderColor = new UiColor(95, 85, 62, 230),
                Clicked = _ => ChatFocused = true
            };
            chatPanel.AddChild(chatInputBox);
            root.AddChild(chatPanel);
            MountFloatingChatWindows(loadRetailLayouts: false);

            dockPanel = new UiElement
            {
                ElementId = LayoutPanels,
                AuthoredX = 538,
                AuthoredY = 340,
                AuthoredWidth = 250,
                AuthoredHeight = 248,
                ZLevel = 10,
                LeftEdge = 2,
                TopEdge = 2,
                RightEdge = 1,
                BottomEdge = 1,
                ClipChildren = true,
                Draggable = true,
                BackgroundColor = new UiColor(16, 18, 24, 205),
                BorderColor = new UiColor(120, 105, 72, 230)
            };

            string[] tabLabels = { "Inv", "Gear", "Spell", "Vend", "Trade" };
            fallbackTabs = new UiElement[tabLabels.Length];
            for (var i = 0; i < tabLabels.Length; i++)
            {
                var tab = (HudPanelTab)i;
                var btn = new UiElement
                {
                    ElementId = LayoutPanels + 10u + (uint)i,
                    AuthoredX = 4 + i * 48,
                    AuthoredY = 4,
                    AuthoredWidth = 46,
                    AuthoredHeight = 20,
                    ZLevel = 5,
                    Text = tabLabels[i],
                    TextColor = UiColor.White,
                    BackgroundColor = i == 0 ? new UiColor(72, 62, 42, 235) : new UiColor(30, 32, 40, 220),
                    BorderColor = new UiColor(120, 105, 72, 230),
                    Clicked = _ => SelectTab(tab)
                };
                fallbackTabs[i] = btn;
                dockPanel.AddChild(btn);
            }
            root.AddChild(dockPanel);
        }

        private static UiElement BindMeter(UiElement rootEl, uint meterId) =>
            rootEl.FindById(meterId);

        private void BindTabClick(UiElement toolbar, uint buttonId, HudPanelTab tab)
        {
            var btn = toolbar.FindById(buttonId);
            if (btn != null)
            {
                toolbarTabButtons[tab] = btn;
                btn.Clicked = _ =>
                {
                    if (ShowPanelsDock && ActiveTab == tab)
                        ShowPanelsDock = false;
                    else
                    {
                        ShowPanelsDock = true;
                        SelectTab(tab);
                    }
                };
            }
        }

        private static void HideById(UiElement parent, uint elementId)
        {
            var el = parent.FindById(elementId);
            if (el != null)
                el.Visible = false;
        }

        private static void ShowScrollbar(UiElement parent, uint scrollbarId)
        {
            var sb = parent.FindById(scrollbarId);
            if (sb == null)
                return;

            sb.Visible = true;
            var thumb = sb.FindById(1u);
            if (thumb != null)
            {
                var trackH = Math.Max(16, sb.AuthoredHeight - 32);
                thumb.AuthoredY = 16;
                thumb.ResizeAuthored(thumb.AuthoredWidth, Math.Min(trackH, Math.Max(16, trackH / 2)));
            }
        }

        private HudPanelTab? previouslyShownPanelTab;
        private int lastActiveEnvPanel;

        private readonly Dictionary<uint, Action<uint>> panelSubTabSelectors = new Dictionary<uint, Action<uint>>();
        private readonly Dictionary<uint, uint> activeSubPageByPanel = new Dictionary<uint, uint>();

        private void RequestLogoffWithConfirmation()
        {
            var prompt = UiElement.ResolveStringTableText(
                0x23000001u,
                0x0EB1C41Du,
                "This will exit your character from the game world.\n\nAre you sure?");
            ShowLocalConfirmation(prompt, accepted =>
            {
                if (accepted)
                    LeaveWorldRequested?.Invoke();
            });
        }

        private void RequestQuitWithConfirmation()
        {
            var prompt = UiElement.ResolveStringTableText(
                0x23000001u,
                0x09CF778Du,
                "This will exit your character from the game world and close the application.\n\nAre you sure?");
            ShowLocalConfirmation(prompt, accepted =>
            {
                if (accepted)
                    QuitGameRequested?.Invoke();
            });
        }

        public void TogglePanelSubPage(HudPanelTab tab, uint subPageId)
        {
            var slotId = tab switch
            {
                HudPanelTab.Paperdoll => PanelsCharSlotId,
                HudPanelTab.Social => PanelsSocialSlotId,
                HudPanelTab.Spellbook => PanelsMagicSlotId,
                HudPanelTab.Options => PanelsOptionsSlotId,
                _ => 0u
            };
            if (ShowPanelsDock && ActiveTab == tab && (slotId == 0 || (activeSubPageByPanel.TryGetValue(slotId, out var cur) && cur == subPageId)))
            {
                ShowPanelsDock = false;
                return;
            }
            ShowPanelsDock = true;
            SelectTab(tab);
            if (slotId != 0 && panelSubTabSelectors.TryGetValue(slotId, out var selector))
                selector(subPageId);
        }

        private static bool IsTransientDockTab(HudPanelTab tab) =>
            tab is HudPanelTab.Book or HudPanelTab.Vitae or HudPanelTab.Buffs or HudPanelTab.Debuffs or HudPanelTab.CharacterInfo or HudPanelTab.MiniGame or HudPanelTab.LinkStatus;

        public void CloseDockOrRestorePrevious()
        {
            if (ActiveTab == HudPanelTab.Book)
            {
                CommitBookPageIfDirty();
                Book.Clear();
            }

            if (IsTransientDockTab(ActiveTab) && previouslyShownPanelTab is HudPanelTab prev && prev != ActiveTab)
            {
                previouslyShownPanelTab = null;
                ShowPanelsDock = true;
                SelectTab(prev);
                return;
            }

            previouslyShownPanelTab = null;
            ShowPanelsDock = false;
        }

        public void SelectTab(HudPanelTab tab)
        {
            if (ActiveTab == HudPanelTab.Book && tab != HudPanelTab.Book)
            {
                CommitBookPageIfDirty();
                Book.Clear();
            }

            // Retail gmPanelUI remembers the previous non-transient panel when a transient panel opens over it.
            if (ShowPanelsDock && IsTransientDockTab(tab) && !IsTransientDockTab(ActiveTab))
                previouslyShownPanelTab = ActiveTab;
            else if (!IsTransientDockTab(tab))
                previouslyShownPanelTab = null;

            ActiveTab = tab;
            if (panelsBody != null)
            {
                panelPages.TryGetValue(tab, out var target);
                target ??= dockContent;
                foreach (var child in panelsBody.Children)
                    child.Visible = child == target;
            }
            if (fallbackTabs != null)
                for (var i = 0; i < fallbackTabs.Length; i++)
                    fallbackTabs[i].BackgroundColor = i == (int)tab ? new UiColor(72, 62, 42, 235) : new UiColor(30, 32, 40, 220);
        }

        private void OpenDropdown(ActiveDropdownState dropdown)
        {
            CloseDropdown();
            if (dropdown == null || dropdown.Anchor == null || dropdown.Entries == null || dropdown.Entries.Count == 0)
                return;

            activeDropdown = dropdown;
            if (dropdown.Anchor.HasState(UiElement.StateSelected))
                dropdown.Anchor.SetState(UiElement.StateSelected);
            var selectedIdx = dropdown.Entries.FindIndex(e => e.Selected);
            if (selectedIdx >= dropdown.MaxVisibleRows)
                dropdown.ScrollOffset = Math.Clamp(selectedIdx - dropdown.MaxVisibleRows + 1, 0, Math.Max(0, dropdown.Entries.Count - dropdown.MaxVisibleRows));
        }

        public void CloseDropdown()
        {
            if (activeDropdown == null)
                return;

            var anchor = activeDropdown.Anchor;
            activeDropdown = null;
            if (anchor != null && anchor.HasState(UiElement.StateNormal))
                anchor.SetState(UiElement.StateNormal);
        }

        private UiRect ComputeDropdownRect(ActiveDropdownState dropdown)
        {
            var anchor = dropdown.AnchorRect ?? dropdown.Anchor.Bounds;
            var visRows = Math.Clamp(dropdown.Entries.Count, 1, dropdown.MaxVisibleRows);
            var width = Math.Max(anchor.Width, 120);
            var height = visRows * dropdown.RowHeight + 2;
            var x = Math.Clamp(anchor.X, 0, Math.Max(0, viewportWidth - width));
            var y = anchor.Bottom + height <= viewportHeight
                ? anchor.Bottom
                : Math.Max(0, anchor.Y - height);
            return new UiRect(x, y, width, height);
        }

        private static bool TryGetDropdownRowAt(ActiveDropdownState dropdown, UiRect popupRect, int y, out int rowIdx)
        {
            rowIdx = -1;
            if (dropdown == null || dropdown.Entries == null || dropdown.Entries.Count == 0 || dropdown.RowHeight <= 0)
                return false;
            if (y < popupRect.Y + 1 || y >= popupRect.Bottom - 1)
                return false;

            var visRows = Math.Clamp(dropdown.Entries.Count, 1, dropdown.MaxVisibleRows);
            var visRow = (y - (popupRect.Y + 1)) / dropdown.RowHeight;
            if (visRow < 0 || visRow >= visRows)
                return false;

            var idx = dropdown.ScrollOffset + visRow;
            if (idx < 0 || idx >= dropdown.Entries.Count)
                return false;

            rowIdx = idx;
            return true;
        }

        private static UiElement BindClick(UiElement parent, uint elementId, Action action)
        {
            var el = parent.FindById(elementId);
            if (el != null)
                el.Clicked = _ => action();
            return el;
        }

        private void RegisterPanelPage(UiElement body, HudPanelTab tab, uint slotElementId)
        {
            var page = body.FindById(slotElementId);
            if (page != null)
                panelPages[tab] = page;
        }

        private void WireDockPageTabsAndClose(UiElement page)
        {
            // Close button on every retail dock page sits at top-right (~x=276, y=0, type=1).
            foreach (var child in page.Children)
                if (child.Type == 1 && child.AuthoredX >= 250 && child.AuthoredY <= 4 && child.AuthoredWidth <= 32)
                    child.Clicked = _ => CloseDockOrRestorePrevious();

            // Retail tabbed pages (type 0x8) declare explicit tab->page pairs in property 46 (UIElement_Panel).
            if (page.Type != 0x8u)
                return;

            var pairs = new List<(UiElement Tab, UiElement Page, bool DefaultOpen)>();
            if (page.PanelTabPairs != null && page.PanelTabPairs.Count > 0)
                foreach (var (tabId, pageId, defaultOpen) in page.PanelTabPairs)
                {
                    var tabEl = page.FindById(tabId);
                    var pageEl = page.FindById(pageId);
                    if (tabEl != null && pageEl != null)
                        pairs.Add((tabEl, pageEl, defaultOpen));
                }

            if (pairs.Count == 0)
            {
                var tabButtons = new List<UiElement>();
                var subPages = new List<UiElement>();
                foreach (var child in page.Children)
                {
                    if (child.Type == 0xCu && child.AuthoredY <= 4 && child.AuthoredHeight <= 30)
                        tabButtons.Add(child);
                    else if (child.AuthoredY >= 20 && child.AuthoredWidth >= 250)
                        subPages.Add(child);
                }

                if (tabButtons.Count == 0 || subPages.Count == 0)
                    return;

                tabButtons.Sort((a, b) => a.AuthoredX.CompareTo(b.AuthoredX));
                subPages.Sort((a, b) => a.UiReadOrder.CompareTo(b.UiReadOrder));
                var fallbackCount = Math.Min(tabButtons.Count, subPages.Count);
                for (var i = 0; i < fallbackCount; i++)
                    pairs.Add((tabButtons[i], subPages[i], i == 0));
            }

            if (pairs.Count == 0)
                return;

            void ShowSubTab(int activeIdx)
            {
                for (var i = 0; i < pairs.Count; i++)
                {
                    pairs[i].Page.Visible = i == activeIdx;
                    SyncButtonSelected(pairs[i].Tab, i == activeIdx);
                }
                if (activeIdx >= 0 && activeIdx < pairs.Count)
                {
                    var activeId = pairs[activeIdx].Page.ElementId;
                    activeSubPageByPanel[page.ElementId] = activeId;
                    if (page.ElementId == PanelsOptionsSlotId)
                        activeOptionsSubPageId = activeId;
                }
            }

            Action<uint> selectSubPage = targetPageId =>
            {
                var idx = pairs.FindIndex(p => p.Page.ElementId == targetPageId);
                if (idx >= 0)
                    ShowSubTab(idx);
            };
            panelSubTabSelectors[page.ElementId] = selectSubPage;
            if (page.ElementId == PanelsOptionsSlotId)
                optionsSubTabSelector = selectSubPage;

            var initialIdx = pairs.FindIndex(p => p.DefaultOpen);
            ShowSubTab(initialIdx >= 0 ? initialIdx : 0);
            for (var i = 0; i < pairs.Count; i++)
            {
                var tabIdx = i;
                pairs[i].Tab.Clicked = _ => ShowSubTab(tabIdx);
            }
        }

        public void SetPanelRows(IEnumerable<string> rows)
        {
            panelRows.Clear();
            panelRows.AddRange(rows);
        }

        public void SetLockUi(bool locked, bool notify = true)
        {
            RestoreHoverState();
            LockUi = locked;
            if (radarLockBtn != null)
                radarLockBtn.SetState(LockUi ? RadarLockStateLocked : RadarLockStateUnlocked);
            root.ApplyFloatyLockState(LockUi);
            var drag = radarPanel?.FindById(RadarDragId);
            if (drag != null)
                drag.Visible = !LockUi;
            if (notify)
                LockUiChanged?.Invoke();
        }

        public void AddScreenNotice(string text, UiColor? color = null, double durationSeconds = 5.0)
        {
            if (string.IsNullOrWhiteSpace(text))
                return;

            var trimmed = text.Trim();
            var dur = Math.Max(0.5, durationSeconds);
            var noticeColor = color ?? new UiColor(255, 255, 0, 255);
            // Retail gmSpewBoxUI::Update deduplicates identical consecutive top notices.
            if (screenNotices.Count > 0 && string.Equals(screenNotices[^1].Text, trimmed, StringComparison.Ordinal))
            {
                screenNotices[^1] = new HudScreenNotice
                {
                    Text = trimmed,
                    Color = noticeColor,
                    RemainingSeconds = dur,
                    TotalSeconds = dur
                };
                return;
            }

            screenNotices.Add(new HudScreenNotice
            {
                Text = trimmed,
                Color = noticeColor,
                RemainingSeconds = dur,
                TotalSeconds = dur
            });
            while (screenNotices.Count > 5)
                screenNotices.RemoveAt(0);
        }

        private double activeConfirmationRemainingSeconds;
        private int activeConfirmationDisplaySeconds = -1;

        public void ShowPopupNotice(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return;

            confirmationQueue.Add(new HudConfirmationRequest(ConfirmationType.Undefined, 0, text.Trim(), IsLocal: true, LocalCallback: null, IsMessageOnly: true));
            SyncConfirmationDialog();
        }

        public void ShowConfirmation(ConfirmationType type, uint contextId, string text)
        {
            confirmationQueue.Add(new HudConfirmationRequest(type, contextId, string.IsNullOrWhiteSpace(text) ? "Confirm action?" : text.Trim()));
            SyncConfirmationDialog();
        }

        public void ShowLocalConfirmation(string text, Action<bool> callback, double? autoCancelSeconds = null)
        {
            confirmationQueue.Add(new HudConfirmationRequest(
                ConfirmationType.Undefined,
                0,
                string.IsNullOrWhiteSpace(text) ? "Confirm action?" : text.Trim(),
                IsLocal: true,
                LocalCallback: callback,
                AutoCancelSeconds: autoCancelSeconds));
            SyncConfirmationDialog();
        }

        public void ShowLocalTextPrompt(string text, string initialInput, Action<string> onAccept)
        {
            confirmationQueue.Add(new HudConfirmationRequest(
                ConfirmationType.Undefined,
                0,
                string.IsNullOrWhiteSpace(text) ? "Enter value:" : text.Trim(),
                IsLocal: true,
                IsTextPrompt: true,
                InitialInput: initialInput ?? string.Empty,
                TextPromptCallback: onAccept));
            SyncConfirmationDialog();
        }

        public void CancelConfirmation(ConfirmationType type, uint contextId)
        {
            var headChanged = false;
            for (var i = confirmationQueue.Count - 1; i >= 0; i--)
                if (!confirmationQueue[i].IsLocal && confirmationQueue[i].Type == type && (contextId == 0 || confirmationQueue[i].ContextId == contextId))
                {
                    if (i == 0)
                        headChanged = true;
                    confirmationQueue.RemoveAt(i);
                }

            if (headChanged || confirmationQueue.Count == 0)
            {
                confirmationDialog.Dismiss(invokeCancel: false);
                SyncConfirmationDialog();
            }
        }

        public void RespondToConfirmation(bool accepted, string enteredText = null)
        {
            if (confirmationQueue.Count == 0)
                return;

            var req = confirmationQueue[0];
            var text = enteredText ?? confirmationDialog.InputText;
            confirmationQueue.RemoveAt(0);
            activeConfirmationRemainingSeconds = 0.0;
            activeConfirmationDisplaySeconds = -1;
            confirmationDialog.Dismiss(invokeCancel: false);
            SyncConfirmationDialog();
            if (req.IsTextPrompt)
            {
                if (accepted)
                    req.TextPromptCallback?.Invoke(text);
                return;
            }
            if (req.IsLocal)
            {
                req.LocalCallback?.Invoke(accepted);
                return;
            }

            ConfirmationResponded?.Invoke(req.Type, req.ContextId, accepted);
        }

        private void SyncConfirmationDialog()
        {
            if (confirmationQueue.Count == 0)
            {
                activeConfirmationRemainingSeconds = 0.0;
                activeConfirmationDisplaySeconds = -1;
                if (confirmationDialog.IsOpen)
                    confirmationDialog.Dismiss(invokeCancel: false);
                return;
            }

            var req = confirmationQueue[0];
            var desiredKind = req.IsTextPrompt
                ? RetailDialogKind.TextInputConfirm
                : req.IsMessageOnly ? RetailDialogKind.Message : RetailDialogKind.Confirm;
            if (confirmationDialog.IsOpen && confirmationDialog.Kind == desiredKind
                && (req.AutoCancelSeconds.HasValue || string.Equals(confirmationDialog.Message, req.Text, StringComparison.Ordinal)))
                return;

            if (req.IsTextPrompt)
            {
                confirmationDialog.ShowTextPrompt("Input", req.Text, req.InitialInput, text => RespondToConfirmation(true, text), () => RespondToConfirmation(false));
                return;
            }

            if (req.IsMessageOnly)
            {
                confirmationDialog.ShowMessage("Notice", req.Text, () => RespondToConfirmation(true));
                return;
            }

            if (req.AutoCancelSeconds.HasValue)
            {
                activeConfirmationRemainingSeconds = Math.Max(1.0, req.AutoCancelSeconds.Value);
                activeConfirmationDisplaySeconds = (int)Math.Ceiling(activeConfirmationRemainingSeconds);
                confirmationDialog.ShowConfirm("Confirmation", FormatTimedConfirmation(req.Text, activeConfirmationDisplaySeconds), () => RespondToConfirmation(true), () => RespondToConfirmation(false));
                return;
            }

            confirmationDialog.ShowConfirm("Confirmation", req.Text, () => RespondToConfirmation(true), () => RespondToConfirmation(false));
        }

        private static string FormatTimedConfirmation(string baseText, int secondsRemaining) =>
            $"{baseText}\n\nReverting in {Math.Max(0, secondsRemaining)} seconds...";

        /// <summary>
        /// Advances tooltip hover delay/expiry (delay..delay+10s) and screen-notice fade timers.
        /// </summary>
        public void Update(double dt)
        {
            if (dt <= 0.0)
                return;

            hudElapsedSeconds += dt;
            if (confirmationQueue.Count > 0 && confirmationQueue[0].AutoCancelSeconds.HasValue)
            {
                activeConfirmationRemainingSeconds -= dt;
                if (activeConfirmationRemainingSeconds <= 0.0)
                    RespondToConfirmation(false);
                else
                {
                    var nextSecs = (int)Math.Ceiling(activeConfirmationRemainingSeconds);
                    if (nextSecs != activeConfirmationDisplaySeconds)
                    {
                        activeConfirmationDisplaySeconds = nextSecs;
                        confirmationDialog.UpdateMessage(FormatTimedConfirmation(confirmationQueue[0].Text, nextSecs));
                    }
                }
            }
            if (ChatFocused)
                caretBlinkElapsed += dt;
            fpsAccumSeconds += dt;
            fpsAccumFrames++;
            if (fpsAccumSeconds >= 0.25 - 1e-6)
            {
                CurrentFps = (float)(fpsAccumFrames / fpsAccumSeconds);
                fpsAccumSeconds = 0.0;
                fpsAccumFrames = 0;
            }
            else if (CurrentFps <= 0f && dt > 1e-6)
                CurrentFps = (float)(1.0 / dt);
            if (awaitingStatRaise)
            {
                awaitingStatRaiseElapsed += dt;
                if (awaitingStatRaiseElapsed >= 2.5)
                    ClearAwaitingStatRaise();
            }
            // Retail UIElementManager::UseTime ticks Global_Loop (3) every frame for MediaType.Animation, Fade, and UIElement_Meter.
            root?.UpdateAnimations(dt);

            if (activeDropdown != null && !IsElementHierarchyVisible(activeDropdown.Anchor))
                CloseDropdown();

            // Retail UIElement_Button / UIElement_Scrollbar HotClick hold-repeat (0.5s initial, 0.125s repeat while cursor stays over target).
            if (hudRepeatAction != null && hudRepeatElement != null)
            {
                hudRepeatElapsed += dt;
                if (hudRepeatElapsed >= hudRepeatNextFire)
                {
                    hudRepeatNextFire = hudRepeatElapsed + hudRepeatInterval;
                    if (hudRepeatElement.Visible && hudRepeatElement.Bounds.Contains(lastMouseX, lastMouseY))
                        hudRepeatAction();
                }
            }

            if (Barber.IsOpen && barberRotateDir != 0)
                Barber.HeadingDegrees = (Barber.HeadingDegrees + barberRotateDir * 120f * (float)dt + 360f) % 360f;
            if (chargingAttack)
            {
                var duration = IsDualWieldStance ? 0.8 : 1.0;
                attackChargeLevel = Math.Clamp((float)((hudElapsedSeconds - attackChargeStartTime) / duration), 0f, 1f);
                powerBarLevel = attackChargeLevel;
            }
            else if (finishingClassicCharge)
            {
                var duration = IsDualWieldStance ? 0.8 : 1.0;
                attackChargeLevel = Math.Clamp((float)((hudElapsedSeconds - attackChargeStartTime) / duration), 0f, targetClassicPower);
                powerBarLevel = attackChargeLevel;
                if (attackChargeLevel >= targetClassicPower - 0.0001f)
                {
                    finishingClassicCharge = false;
                    AttackRequested?.Invoke(chargingAttackHeight, targetClassicPower);
                }
            }
            else if (cosmeticAutoRepeatBar && activePowerBarMode == HudPowerBarMode.Combat)
            {
                var duration = IsDualWieldStance ? 0.8 : 1.0;
                powerBarLevel = Math.Clamp((float)((hudElapsedSeconds - attackChargeStartTime) / duration), 0f, Math.Clamp(DesiredAttackPower, 0f, 1f));
            }
            UpdateChatWindowOpacities(dt);
            for (var i = screenNotices.Count - 1; i >= 0; i--)
            {
                screenNotices[i].RemainingSeconds -= dt;
                if (screenNotices[i].RemainingSeconds <= 0.0)
                    screenNotices.RemoveAt(i);
            }

            if (draggingElement != null || resizingPanel != null || draggingHudScrollbar != null || pressedElement != null || activeSpellDrag.HasValue || HasActiveConfirmation || !ShowTooltips)
            {
                hoverIdleSeconds = 0.0;
                ActiveTooltipText = null;
                return;
            }

            // Retail UIElement_SmartBoxWrapper::RecvNotice_SmartBoxObjectFound shows 3D world tooltips immediately while dragging an item.
            if (activeItemDrag.HasValue)
            {
                hoverIdleSeconds = 0.0;
                ActiveTooltipText = hoveredElement == null && !string.IsNullOrEmpty(WorldHoverTooltip) ? WorldHoverTooltip : null;
                return;
            }

            hoverIdleSeconds += dt;
            var tipElement = FindTooltipElement(hoveredElement);
            var tipText = ResolveDynamicTooltip(lastMouseX, lastMouseY)
                ?? (tipElement != null ? tipElement.EffectiveTooltipText : hoveredElement == null ? WorldHoverTooltip : null);
            var delay = tipElement != null ? tipElement.TooltipDelay : DefaultTooltipDelay;
            if (!string.IsNullOrEmpty(tipText) && hoverIdleSeconds >= delay && hoverIdleSeconds <= delay + 10.0)
                ActiveTooltipText = tipText;
            else
                ActiveTooltipText = null;
        }

        public void ApplyPreferences(ClientPreferencesStore prefs)
        {
            if (prefs == null)
                return;

            ShowTooltips = prefs.ShowTooltips;
            DefaultTooltipDelay = prefs.TooltipDelay;
            ChatFontFace = prefs.ChatFontFace;
            ChatFontSize = prefs.ChatFontSize;
            Options.LoadPreferences(prefs);
            LoadKeyboardBindings(prefs);
            SyncChatOptionsToManager();
        }

        public void SavePreferences(ClientPreferencesStore prefs)
        {
            if (prefs == null)
                return;

            prefs.ShowTooltips = ShowTooltips;
            prefs.TooltipDelay = DefaultTooltipDelay;
            prefs.ChatFontFace = ChatFontFace;
            prefs.ChatFontSize = ChatFontSize;
        }

        private void ApplyPanelPos(UiElement panel, (int X, int Y)? pos, (int W, int H)? size = null)
        {
            if (panel == null || (pos == null && size == null))
                return;

            if (size != null)
                panel.ResizeAuthored(size.Value.W, size.Value.H);

            if (pos != null)
            {
                var w = Math.Max(panel.Bounds.Width, panel.AuthoredWidth);
                var h = Math.Max(panel.Bounds.Height, panel.AuthoredHeight);
                var maxX = Math.Max(0, viewportWidth - w);
                var maxY = Math.Max(0, viewportHeight - h);
                panel.LeftEdge = 1;
                panel.TopEdge = 1;
                panel.RightEdge = 0;
                panel.BottomEdge = 0;
                panel.AuthoredX = Math.Clamp(pos.Value.X, 0, maxX);
                panel.AuthoredY = Math.Clamp(pos.Value.Y, 0, maxY);
            }
            userMovedPanels.Add(panel);
        }

        /// <summary>
        /// Resolves a retail gmGamePlayUI::CreateScreenLayoutPath path: "#auto" -> UI-{world}-{char}-{w}-{h}.txt,
        /// empty -> UI-Default.txt, otherwise {name}.txt in the preferences directory.
        /// </summary>
        public static string ResolveScreenLayoutPath(string preferencesPath, string name, string worldName, string characterName, int width, int height)
        {
            var dir = !string.IsNullOrWhiteSpace(preferencesPath) ? Path.GetDirectoryName(preferencesPath) : null;
            if (string.IsNullOrWhiteSpace(dir))
                dir = Environment.CurrentDirectory;

            if (string.Equals(name, "#auto", StringComparison.OrdinalIgnoreCase))
            {
                var safeWorld = SanitizeLayoutToken(string.IsNullOrWhiteSpace(worldName) ? "Dereth" : worldName);
                var safeChar = SanitizeLayoutToken(string.IsNullOrWhiteSpace(characterName) ? "Character" : characterName);
                return Path.Combine(dir, string.Create(CultureInfo.InvariantCulture, $"UI-{safeWorld}-{safeChar}-{width}-{height}.txt"));
            }

            if (string.IsNullOrWhiteSpace(name))
                return Path.Combine(dir, "UI-Default.txt");

            var safeName = SanitizeLayoutToken(name.Trim());
            if (!safeName.EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
                safeName += ".txt";
            return Path.Combine(dir, safeName);
        }

        private static string SanitizeLayoutToken(string value)
        {
            var invalid = Path.GetInvalidFileNameChars();
            var chars = value.ToCharArray();
            for (var i = 0; i < chars.Length; i++)
                if (Array.IndexOf(invalid, chars[i]) >= 0 || chars[i] == '/' || chars[i] == '\\')
                    chars[i] = '_';
            return new string(chars);
        }

        /// <summary>
        /// Formats panel positions and sizes in retail gmGamePlayUI::SaveScreenLayout format.
        /// </summary>
        public string FormatScreenLayout()
        {
            var sb = new StringBuilder();
            void AppendTag(string tag, UiElement panel)
            {
                if (panel == null)
                    return;

                int x, y, w, h;
                if (panel.Bounds.Width > 0 && panel.Bounds.Height > 0)
                {
                    x = panel.Bounds.X;
                    y = panel.Bounds.Y;
                    w = panel.Bounds.Width;
                    h = panel.Bounds.Height;
                }
                else
                {
                    // Resolve hidden panels against the current viewport so edge-anchored docks do not export raw 800x600 coordinates.
                    var resolved = UiAnchor.Resolve(
                        panel.AuthoredX, panel.AuthoredY, panel.AuthoredWidth, panel.AuthoredHeight,
                        panel.LeftEdge, panel.TopEdge, panel.RightEdge, panel.BottomEdge,
                        800, 600, viewportWidth, viewportHeight);
                    x = resolved.X;
                    y = resolved.Y;
                    w = resolved.Width;
                    h = resolved.Height;
                }
                if (ReferenceEquals(panel, chatPanel) && chatMaximized)
                {
                    y = chatSavedY;
                    if (chatSavedHeight > 0)
                        h = chatSavedHeight;
                }
                sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"{tag} X:{x} Y: {y} W: {w} H: {h}"));
            }

            sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"<SBOX> X:0 Y: 0 W: {viewportWidth} H: {viewportHeight}"));
            AppendTag("<CHAT>", chatPanel);
            AppendTag("<FCH1>", floatingChatPanels[0]);
            AppendTag("<FCH2>", floatingChatPanels[1]);
            AppendTag("<FCH3>", floatingChatPanels[2]);
            AppendTag("<FCH4>", floatingChatPanels[3]);
            AppendTag("<EXAM>", examinePanel);
            AppendTag("<VITS>", vitalsPanel);
            AppendTag("<SVIT>", sideVitalsPanel);
            AppendTag("<ENVP>", envPanel);
            AppendTag("<PANS>", dockPanel);
            AppendTag("<TBAR>", toolbarPanel);
            AppendTag("<INDI>", indicatorsPanel);
            AppendTag("<PBAR>", powerBarPanel);
            AppendTag("<COMB>", combPanel);
            AppendTag("<RADA>", radarPanel);
            return sb.ToString();
        }

        /// <summary>
        /// Applies panel rects from retail gmGamePlayUI::LoadScreenLayout text, returning how many known panels were updated.
        /// </summary>
        public int ApplyScreenLayout(string content)
        {
            if (string.IsNullOrWhiteSpace(content))
                return 0;

            var applied = 0;
            using var reader = new StringReader(content);
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                if (!TryParseScreenLayoutLine(line, out var tag, out var x, out var y, out var w, out var h))
                    continue;

                if (tag == "<SBOX>")
                {
                    applied++;
                    continue;
                }

                var panel = tag switch
                {
                    "<CHAT>" => chatPanel,
                    "<FCH1>" => floatingChatPanels[0],
                    "<FCH2>" => floatingChatPanels[1],
                    "<FCH3>" => floatingChatPanels[2],
                    "<FCH4>" => floatingChatPanels[3],
                    "<EXAM>" => examinePanel,
                    "<VITS>" => vitalsPanel,
                    "<SVIT>" => sideVitalsPanel,
                    "<ENVP>" => envPanel,
                    "<PANS>" => dockPanel,
                    "<TBAR>" => toolbarPanel,
                    "<INDI>" => indicatorsPanel,
                    "<PBAR>" => powerBarPanel,
                    "<COMB>" => combPanel,
                    "<RADA>" => radarPanel,
                    _ => null
                };
                if (panel == null)
                    continue;

                ApplyPanelRect(panel, x, y, w, h);
                applied++;
            }

            if (applied > 0)
            {
                Layout(viewportWidth, viewportHeight);
                LayoutChanged?.Invoke();
            }
            return applied;
        }

        private void ApplyPanelRect(UiElement panel, int x, int y, int width, int height)
        {
            if (ReferenceEquals(panel, chatPanel) && chatMaximized)
                chatMaximized = false;

            if (width > 0 && height > 0)
            {
                var clampedW = panel.MinWidth > 0 ? Math.Max(panel.MinWidth, width) : width;
                var clampedH = panel.MinHeight > 0 ? Math.Max(panel.MinHeight, height) : height;
                if (panel.MaxWidth > 0)
                    clampedW = Math.Min(panel.MaxWidth, clampedW);
                if (panel.MaxHeight > 0)
                    clampedH = Math.Min(panel.MaxHeight, clampedH);
                panel.ResizeAuthored(clampedW, clampedH);
            }

            var maxX = Math.Max(0, viewportWidth - Math.Max(1, panel.AuthoredWidth));
            var maxY = Math.Max(0, viewportHeight - Math.Max(1, panel.AuthoredHeight));
            panel.LeftEdge = 1;
            panel.TopEdge = 1;
            panel.RightEdge = 0;
            panel.BottomEdge = 0;
            panel.AuthoredX = Math.Clamp(x, 0, maxX);
            panel.AuthoredY = Math.Clamp(y, 0, maxY);
            userMovedPanels.Add(panel);
        }

        private static bool TryParseScreenLayoutLine(string line, out string tag, out int x, out int y, out int w, out int h)
        {
            tag = null;
            x = y = w = h = 0;
            if (string.IsNullOrWhiteSpace(line))
                return false;

            var trimmed = line.Trim();
            var spaceIdx = trimmed.IndexOf(' ');
            if (spaceIdx <= 0)
                return false;

            tag = trimmed.Substring(0, spaceIdx);
            var rest = trimmed.AsSpan(spaceIdx + 1);
            return TryParseTaggedInt(rest, "X:", out x)
                && TryParseTaggedInt(rest, "Y:", out y)
                && TryParseTaggedInt(rest, "W:", out w)
                && TryParseTaggedInt(rest, "H:", out h);
        }

        private static bool TryParseTaggedInt(ReadOnlySpan<char> span, string label, out int value)
        {
            value = 0;
            var idx = span.IndexOf(label, StringComparison.OrdinalIgnoreCase);
            if (idx < 0)
                return false;

            var num = span.Slice(idx + label.Length).TrimStart();
            var end = 0;
            if (end < num.Length && (num[end] == '-' || num[end] == '+'))
                end++;
            while (end < num.Length && char.IsDigit(num[end]))
                end++;
            return end > 0 && int.TryParse(num.Slice(0, end), NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
        }

        private static void AssignDefaultTooltip(UiElement parent, uint elementId, string text)
        {
            var el = parent.FindById(elementId);
            if (el != null && string.IsNullOrEmpty(el.TooltipText))
                el.TooltipText = text;
        }

        private static UiElement FindTooltipElement(UiElement start)
        {
            for (var cur = start; cur != null; cur = cur.Parent)
                if (cur.TooltipEnabled && !string.IsNullOrEmpty(cur.EffectiveTooltipText))
                    return cur;
            return null;
        }

        public Action<HudController> CustomSync { get; set; }
        public Action<UiDrawList, UiFont, UiRect> CustomOverlayDraw { get; set; }

        public void Layout(int width, int height)
        {
            viewportWidth = Math.Max(1, width);
            viewportHeight = Math.Max(1, height);
            root.Layout(new UiRect(0, 0, viewportWidth, viewportHeight), 800, 600);
        }

        public void BuildDrawList(
            UiDrawList list,
            Func<uint, (int Width, int Height)> getTextureSize,
            Func<uint, UiFont> fontResolver = null,
            Func<ItemIconSpec, uint> iconResolver = null)
        {
            list.Clear();
            visibleTellLinks.Clear();
            visibleSpellbookRows.Clear();
            visibleSpellbarSlots.Clear();
            visibleComponentRows.Clear();
            visibleEffectRows.Clear();
            visibleCharAttrRows.Clear();
            visibleCharSkillRows.Clear();
            visibleCharTitleRows.Clear();
            visibleSocialVassalRows.Clear();
            visibleSocialFellowRows.Clear();
            visibleSocialFriendRows.Clear();
            visibleSocialSquelchRows.Clear();
            visibleContractRows.Clear();
            visibleJournalListRows.Clear();
            visibleRadarBlips.Clear();
            visibleCharOptionRows.Clear();
            visibleChatOptionRows.Clear();
            visibleConfigOptionRows.Clear();
            visibleKeybindCells.Clear();
            visibleKeybindClearButtons.Clear();
            visibleVendorStockSlots.Clear();
            visibleVendorBuySlots.Clear();
            visibleVendorSellSlots.Clear();
            visibleChatLogLines.Clear();
            visibleTellLinks.Clear();
            currentIconResolver = iconResolver;
            activeGetTextureSize = getTextureSize;
            activeFontResolver = fontResolver;
            SyncLiveElements();
            Layout(viewportWidth, viewportHeight);

            currentFontResolver = cachedResolveFontDelegate;
            var fullClip = new UiRect(0, 0, viewportWidth, viewportHeight);
            var overlayFont = ResolveFontCached(DefaultFontId);
            DrawFramerateOverlay(list, overlayFont, fullClip);
            UI.TargetIndicator.Emit(list, TargetIndicator, viewportWidth, viewportHeight);
            root.EmitDraws(list, getTextureSize, cachedResolveFontDelegate, fullClip);

            CustomOverlayDraw?.Invoke(list, overlayFont, fullClip);
            DrawScreenNotices(list, overlayFont, fullClip);
            if (activeSpellDrag.HasValue)
                DrawDraggedSpellOverlay(list, fullClip);
            else if (activeItemDrag.HasValue)
                DrawDraggedItemOverlay(list, overlayFont, fullClip);
            else if (useTargetState.HasValue)
                DrawUseTargetCursorOverlay(list, overlayFont, fullClip);

            if (HasActiveConfirmation)
                DrawConfirmationModal(list, getTextureSize, cachedResolveFontDelegate, fullClip);
            else if (activeDropdown != null)
                DrawActiveDropdown(list, getTextureSize, cachedResolveFontDelegate, fullClip);
            else if (!string.IsNullOrEmpty(ActiveTooltipText))
                DrawTooltip(list, overlayFont, fullClip);
        }

        private UiFont ResolveFontCached(uint id)
        {
            if (activeFontResolver != null)
                return activeFontResolver(id);

            if (!fonts.TryGetValue(id, out var font))
                fonts[id] = font = UiFont.LoadFromDat(id, activeGetTextureSize);
            return font;
        }

        private void DrawActiveDropdown(
            UiDrawList list,
            Func<uint, (int Width, int Height)> getTextureSize,
            Func<uint, UiFont> resolveFont,
            UiRect fullClip)
        {
            var dd = activeDropdown;
            if (dd == null || dd.Anchor == null || dd.Entries == null || dd.Entries.Count == 0)
                return;

            var rect = ComputeDropdownRect(dd);
            list.AddSolid(rect, dd.BgColor, fullClip);

            var font = resolveFont(dd.FontId) ?? resolveFont(DefaultFontId);
            var visRows = Math.Clamp(dd.Entries.Count, 1, dd.MaxVisibleRows);
            var maxScroll = Math.Max(0, dd.Entries.Count - visRows);
            dd.ScrollOffset = Math.Clamp(dd.ScrollOffset, 0, maxScroll);

            var innerClip = new UiRect(rect.X + 1, rect.Y + 1, Math.Max(0, rect.Width - 2), Math.Max(0, rect.Height - 2)).Intersect(fullClip);
            for (var i = 0; i < visRows; i++)
            {
                var idx = dd.ScrollOffset + i;
                if (idx >= dd.Entries.Count)
                    break;

                var entry = dd.Entries[idx];
                var rowRect = new UiRect(rect.X + 1, rect.Y + 1 + i * dd.RowHeight, Math.Max(0, rect.Width - 2), dd.RowHeight);
                var highlight = idx == dd.HoveredIndex || entry.Selected;
                var bgTex = highlight && dd.RowSelectedBgTextureId != 0 ? dd.RowSelectedBgTextureId : dd.RowBgTextureId;
                if (bgTex != 0)
                {
                    var (tw, th) = getTextureSize(bgTex);
                    if (tw > 0 && th > 0)
                    {
                        if (rowRect.Width > tw && tw > 8)
                        {
                            // Preserve crisp 4px left/right sprite borders while stretching the interior to avoid a 100px tiling seam.
                            const int BorderPx = 4;
                            var uL = BorderPx / (float)tw;
                            var uR = 1f - uL;
                            var midW = Math.Max(0, rowRect.Width - BorderPx * 2);
                            list.AddImage(bgTex, new UiRect(rowRect.X, rowRect.Y, BorderPx, rowRect.Height), new System.Numerics.Vector4(0f, 0f, uL, 1f), UiColor.White, innerClip);
                            if (midW > 0)
                                list.AddImage(bgTex, new UiRect(rowRect.X + BorderPx, rowRect.Y, midW, rowRect.Height), new System.Numerics.Vector4(uL, 0f, uR, 1f), UiColor.White, innerClip);
                            list.AddImage(bgTex, new UiRect(rowRect.Right - BorderPx, rowRect.Y, BorderPx, rowRect.Height), new System.Numerics.Vector4(uR, 0f, 1f, 1f), UiColor.White, innerClip);
                        }
                        else
                            list.AddImage(bgTex, rowRect, new System.Numerics.Vector4(0f, 0f, 1f, 1f), UiColor.White, innerClip);
                    }
                }
                if (highlight && dd.RowSelectedBgTextureId == 0)
                    list.AddSolid(rowRect, dd.HoverBgColor, innerClip);

                if (font != null)
                {
                    var textY = rowRect.Y + Math.Max(0, (rowRect.Height - font.LineHeight) / 2);
                    var availW = Math.Max(0, rowRect.Width - 10);
                    font.EmitText(list, entry.Label, rowRect.X + 6, textY, availW, dd.TextColor, dd.OutlineColor, innerClip, oneLine: true);
                    if (!string.IsNullOrEmpty(entry.SecondaryLabel))
                        font.EmitText(list, entry.SecondaryLabel, rowRect.X + 6, textY, availW, dd.TextColor, dd.OutlineColor, innerClip, horizontalJustification: 3u, oneLine: true);
                }
            }

            // Draw crisp 1px popup border matching retail dropdown chrome.
            var bc = dd.BorderColor;
            list.AddSolid(new UiRect(rect.X, rect.Y, rect.Width, 1), bc, fullClip);
            list.AddSolid(new UiRect(rect.X, rect.Bottom - 1, rect.Width, 1), bc, fullClip);
            list.AddSolid(new UiRect(rect.X, rect.Y, 1, rect.Height), bc, fullClip);
            list.AddSolid(new UiRect(rect.Right - 1, rect.Y, 1, rect.Height), bc, fullClip);
        }

        private void DrawDraggedSpellOverlay(UiDrawList list, UiRect fullClip)
        {
            if (!activeSpellDrag.HasValue)
                return;

            var drag = activeSpellDrag.Value;
            var size = ItemIconComposite.IconSize;
            var dest = new UiRect(lastMouseX - size / 2, lastMouseY - size / 2, size, size);
            var iconId = ResolveSpellIcon(drag.SpellId, drag.IconId);
            if (iconId != 0)
                list.AddImage(iconId, dest, new System.Numerics.Vector4(0f, 0f, 1f, 1f), UiColor.White.WithAlpha(0.92f), fullClip);
            else
                list.AddSolid(dest, new UiColor(58, 48, 96, 225), fullClip);
        }

        private void DrawDraggedItemOverlay(UiDrawList list, UiFont font, UiRect fullClip)
        {
            if (!activeItemDrag.HasValue)
                return;

            var drag = activeItemDrag.Value;
            var iconId = ResolveIcon(drag.Item.Icon with { ForDrag = true });
            var size = ItemIconComposite.IconSize;
            var dest = new UiRect(lastMouseX - size / 2, lastMouseY - size / 2, size, size);
            if (iconId != 0)
                list.AddImage(iconId, dest, new System.Numerics.Vector4(0f, 0f, 1f, 1f), UiColor.White.WithAlpha(0.92f), fullClip);
            else
                list.AddSolid(dest, new UiColor(64, 72, 92, 220), fullClip);

            var count = drag.SplitAmount > 0 ? drag.SplitAmount : drag.Item.StackCount;
            if (count > 1 && font != null)
                font.EmitText(list, count.ToString(), dest.X + 2, dest.Bottom - font.LineHeight, size, UiColor.White, UiColor.Black, fullClip, oneLine: true);
        }

        private void DrawUseTargetCursorOverlay(UiDrawList list, UiFont font, UiRect fullClip)
        {
            if (!useTargetState.HasValue)
                return;

            var target = useTargetState.Value;
            var label = $"Use {target.SourceName} on...";
            var x = Math.Clamp(lastMouseX + 16, 4, Math.Max(4, viewportWidth - 220));
            var y = Math.Clamp(lastMouseY + 14, 4, Math.Max(4, viewportHeight - 36));
            var textW = font != null ? font.Measure(label, 210, oneLine: true).Width : 120;
            var boxW = Math.Min(230, textW + 34);
            var box = new UiRect(x, y, boxW, 24);
            list.AddSolid(box, new UiColor(20, 26, 36, 232), fullClip);
            list.AddSolid(new UiRect(box.X, box.Y, box.Width, 1), new UiColor(220, 196, 108, 255), fullClip);
            list.AddSolid(new UiRect(box.X, box.Bottom - 1, box.Width, 1), new UiColor(220, 196, 108, 255), fullClip);
            list.AddSolid(new UiRect(box.X, box.Y, 1, box.Height), new UiColor(220, 196, 108, 255), fullClip);
            list.AddSolid(new UiRect(box.Right - 1, box.Y, 1, box.Height), new UiColor(220, 196, 108, 255), fullClip);

            var iconId = ResolveIcon(target.SourceIcon);
            if (iconId != 0)
                list.AddImage(iconId, new UiRect(box.X + 3, box.Y + 3, 18, 18), new System.Numerics.Vector4(0f, 0f, 1f, 1f), UiColor.White, box);
            font?.EmitText(list, label, box.X + 24, box.Y + 4, box.Width - 28, new UiColor(255, 238, 170, 255), UiColor.Black, box, oneLine: true);
        }

        private void DrawScreenNotices(UiDrawList list, UiFont font, UiRect fullClip)
        {
            if (screenNotices.Count == 0 || font == null)
                return;

            // Retail gmSpewBoxUI draws centered floating yellow text with drop shadow and no background box.
            var y = 74;
            for (var i = 0; i < screenNotices.Count; i++)
            {
                var n = screenNotices[i];
                var alpha = n.RemainingSeconds < 1.0 ? (float)Math.Clamp(n.RemainingSeconds, 0.0, 1.0) : 1f;
                var maxW = Math.Max(120, viewportWidth - 40);
                var (measuredW, measuredH) = font.Measure(n.Text, maxW, oneLine: true);
                var textW = Math.Min(maxW, Math.Max(120, measuredW + 16));
                var lineH = Math.Max(font.LineHeight, measuredH);
                var x = (viewportWidth - textW) / 2;
                var rect = new UiRect(x, y, textW, lineH + 2);
                font.EmitText(list, n.Text, rect.X, rect.Y, rect.Width, n.Color.WithAlpha(alpha), UiColor.Black.WithAlpha(alpha), fullClip, horizontalJustification: 1, oneLine: true);
                y += rect.Height + 2;
            }
        }

        private void DrawFramerateOverlay(UiDrawList list, UiFont font, UiRect fullClip)
        {
            if (!ShowFramerateDisplay || font == null)
                return;

            // Retail SceneTool renders FPS at viewport (1, 1) before the UI layer, even if covered by default top-left Indicators.
            var fpsInt = Math.Max(0, (int)CurrentFps);
            var fpsColor = fpsInt >= 30
                ? new UiColor(217, 217, 242, 255)
                : fpsInt >= 20
                    ? new UiColor(230, 230, 51, 255)
                    : fpsInt >= 10
                        ? new UiColor(230, 128, 51, 255)
                        : new UiColor(255, 51, 51, 255);
            font.EmitText(list, "FPS:", 1, 1, 40, new UiColor(170, 204, 224, 255), UiColor.Black, fullClip, oneLine: true);
            font.EmitText(list, fpsInt.ToString(CultureInfo.InvariantCulture), 35, 1, 80, fpsColor, UiColor.Black, fullClip, oneLine: true);
        }

        private void DrawTooltip(UiDrawList list, UiFont font, UiRect fullClip) =>
            DrawTooltipBox(list, font, ActiveTooltipText, lastMouseX, lastMouseY, viewportWidth, viewportHeight, fullClip);

        internal static void DrawTooltipBox(UiDrawList list, UiFont font, string text, int mouseX, int mouseY, int viewportW, int viewportH, UiRect fullClip)
        {
            if (font == null || string.IsNullOrEmpty(text))
                return;

            const int Pad = 6;
            const int MaxWrapWidth = 256;
            var (measuredW, measuredH) = font.Measure(text, MaxWrapWidth, oneLine: false);
            var tipW = Math.Min(MaxWrapWidth + Pad * 2, Math.Max(60, measuredW + Pad * 2));
            var tipH = Math.Max(font.LineHeight, measuredH) + Pad * 2;
            // Retail UIElementManager::StartTooltip offsets by (+32, +32) clamped to [0, display - size].
            var tx = Math.Clamp(mouseX + 32, 0, Math.Max(0, viewportW - tipW));
            var ty = Math.Clamp(mouseY + 32, 0, Math.Max(0, viewportH - tipH));
            var box = new UiRect(tx, ty, tipW, tipH);

            list.AddSolid(box, new UiColor(18, 18, 26, 238), fullClip);
            list.AddSolid(new UiRect(box.X, box.Y, box.Width, 1), new UiColor(175, 152, 96, 255), fullClip);
            list.AddSolid(new UiRect(box.X, box.Bottom - 1, box.Width, 1), new UiColor(175, 152, 96, 255), fullClip);
            list.AddSolid(new UiRect(box.X, box.Y, 1, box.Height), new UiColor(175, 152, 96, 255), fullClip);
            list.AddSolid(new UiRect(box.Right - 1, box.Y, 1, box.Height), new UiColor(175, 152, 96, 255), fullClip);
            font.EmitText(list, text, box.X + Pad, box.Y + Pad, box.Width - Pad * 2, new UiColor(248, 236, 192, 255), null, box, oneLine: false);
        }

        private void DrawConfirmationModal(
            UiDrawList list,
            Func<uint, (int Width, int Height)> getTextureSize,
            Func<uint, UiFont> resolveFont,
            UiRect fullClip)
        {
            if (confirmationQueue.Count == 0)
                return;

            SyncConfirmationDialog();
            confirmationDialog.Draw(list, viewportWidth, viewportHeight, getTextureSize, resolveFont, fullClip);
        }

        public UiElement RootElement => root;

        public UiElement FindElement(uint elementId) => root.FindById(elementId);

        private void SyncLiveElements()
        {
            if (sideVitalsPanel != null)
            {
                sideVitalsPanel.Visible = SideBySideVitals;
                if (vitalsPanel != null)
                    vitalsPanel.Visible = !SideBySideVitals;
            }
            else if (vitalsPanel != null)
                vitalsPanel.Visible = true;

            // Retail gmVitalsUI::Update / gmFloatySideVitalsUI::Update writes meter position (0x69) directly on each vital UIElement_Meter.
            var hpFrac = Vitals.MaxHealth > 0 ? Math.Clamp(Vitals.Health / (float)Vitals.MaxHealth, 0f, 1f) : 0f;
            var stamFrac = Vitals.MaxStamina > 0 ? Math.Clamp(Vitals.Stamina / (float)Vitals.MaxStamina, 0f, 1f) : 0f;
            var manaFrac = Vitals.MaxMana > 0 ? Math.Clamp(Vitals.Mana / (float)Vitals.MaxMana, 0f, 1f) : 0f;
            if (hpFill != null)
            {
                hpFill.FillFraction = hpFrac;
                hpFill.UpdateMeterFrame();
            }
            if (sideHpFill != null)
            {
                sideHpFill.FillFraction = hpFrac;
                sideHpFill.UpdateMeterFrame();
            }
            if (stamFill != null)
            {
                stamFill.FillFraction = stamFrac;
                stamFill.UpdateMeterFrame();
            }
            if (sideStamFill != null)
            {
                sideStamFill.FillFraction = stamFrac;
                sideStamFill.UpdateMeterFrame();
            }
            if (manaFill != null)
            {
                manaFill.FillFraction = manaFrac;
                manaFill.UpdateMeterFrame();
            }
            if (sideManaFill != null)
            {
                sideManaFill.FillFraction = manaFrac;
                sideManaFill.UpdateMeterFrame();
            }

            if (hpText != null || sideHpText != null)
            {
                if (Vitals.Health != lastHp || Vitals.MaxHealth != lastMaxHp)
                {
                    lastHp = Vitals.Health;
                    lastMaxHp = Vitals.MaxHealth;
                    cachedHpText = string.Create(CultureInfo.InvariantCulture, $"{Vitals.Health:N0}/{Vitals.MaxHealth:N0}");
                }
                if (hpText != null)
                    hpText.Text = cachedHpText;
                if (sideHpText != null)
                    sideHpText.Text = cachedHpText;
            }
            if (stamText != null || sideStamText != null)
            {
                if (Vitals.Stamina != lastStam || Vitals.MaxStamina != lastMaxStam)
                {
                    lastStam = Vitals.Stamina;
                    lastMaxStam = Vitals.MaxStamina;
                    cachedStamText = string.Create(CultureInfo.InvariantCulture, $"{Vitals.Stamina:N0}/{Vitals.MaxStamina:N0}");
                }
                if (stamText != null)
                    stamText.Text = cachedStamText;
                if (sideStamText != null)
                    sideStamText.Text = cachedStamText;
            }
            if (manaText != null || sideManaText != null)
            {
                if (Vitals.Mana != lastMana || Vitals.MaxMana != lastMaxMana)
                {
                    lastMana = Vitals.Mana;
                    lastMaxMana = Vitals.MaxMana;
                    cachedManaText = string.Create(CultureInfo.InvariantCulture, $"{Vitals.Mana:N0}/{Vitals.MaxMana:N0}");
                }
                if (manaText != null)
                    manaText.Text = cachedManaText;
                if (sideManaText != null)
                    sideManaText.Text = cachedManaText;
            }

            if (radarCoords != null)
                radarCoords.Text = CoordinatesText;

            if (chatInputBox != null)
            {
                chatInputBox.Text = Chat.InputText;
                if (ChatFocused && Chat.HasSelection)
                {
                    var (selStart, selEnd) = Chat.SelectionRange;
                    chatInputBox.SelectionStart = selStart;
                    chatInputBox.SelectionEnd = selEnd;
                }
                else
                {
                    chatInputBox.SelectionStart = -1;
                    chatInputBox.SelectionEnd = -1;
                }
                chatInputBox.CaretIndex = ChatFocused ? Chat.CaretIndex : -1;
                chatInputBox.CaretVisible = IsChatCaretVisible();
            }
            if (chatUnreadArrow != null)
                chatUnreadArrow.Visible = Chat.ActiveTab.ScrollOffset > 0 && Chat.ActiveTab.HasUnread;
            for (var i = 0; i < chatLampButtons.Length; i++)
            {
                var lamp = chatLampButtons[i];
                if (lamp == null || i + 1 >= Chat.Tabs.Count)
                    continue;
                // Retail gmChatUI: lamp lights (StateSelected = 6) when its corresponding floating chat window is visible.
                var lit = floatingChatPanels[i]?.Visible == true;
                var desiredState = lit && lamp.HasState(UiElement.StateSelected) ? UiElement.StateSelected : UiElement.StateNormal;
                if (lamp.StateId != desiredState && !ReferenceEquals(pressedElement, lamp))
                    lamp.SetState(desiredState);
            }

            var hasTarget = !string.IsNullOrEmpty(TargetName);
            if (targetNameEl != null)
                targetNameEl.Text = hasTarget ? TargetName : string.Empty;

            var showSplitter = hasTarget && SelectedItemStackCount >= 2;
            var showItemMana = hasTarget && !showSplitter && TargetItemManaFraction.HasValue;
            if (targetHealthEl != null)
            {
                // Retail gmToolbarUI hides the target health meter for non-attackable/non-creature items.
                targetHealthEl.Visible = hasTarget && !showSplitter && !showItemMana && (TargetHasHealthBar || TargetHealthFraction > 0f);
                targetHealthEl.SetMeterTarget(Math.Clamp(TargetHealthFraction, 0f, 1f));
            }
            if (targetItemManaEl != null)
            {
                targetItemManaEl.Visible = showItemMana;
                if (showItemMana)
                    targetItemManaEl.SetMeterTarget(Math.Clamp(TargetItemManaFraction.Value, 0f, 1f));
            }
            if (targetStackEntryEl != null)
            {
                targetStackEntryEl.Visible = showSplitter;
                if (showSplitter)
                    targetStackEntryEl.Text = StackSplitFocused
                        ? stackSplitEditText + "|"
                        : Math.Clamp(SelectedStackSplitAmount, 1, SelectedItemStackCount).ToString();
            }
            if (targetStackSliderEl != null)
            {
                targetStackSliderEl.Visible = showSplitter;
                if (showSplitter && SelectedItemStackCount > 1)
                {
                    var frac = (Math.Clamp(SelectedStackSplitAmount, 1, SelectedItemStackCount) - 1f) / (SelectedItemStackCount - 1f);
                    var thumb = targetStackSliderEl.FindById(ScrollThumbId);
                    if (thumb != null)
                    {
                        var trackW = Math.Max(0, targetStackSliderEl.AuthoredWidth - thumb.AuthoredWidth);
                        thumb.AuthoredX = (int)MathF.Round(frac * trackW);
                        targetStackSliderEl.FillFraction = 1f;
                    }
                    else
                        targetStackSliderEl.FillFraction = frac;
                }
            }

            if (toolbarUseBtn != null)
            {
                var canUse = !hasTarget || SelectedTargetUseable;
                toolbarUseBtn.SyncButtonState(canUse, ReferenceEquals(hoveredElement, toolbarUseBtn), ReferenceEquals(pressedElement, toolbarUseBtn));
            }
            if (toolbarSelFieldEl != null)
            {
                var showMeter = hasTarget && !showSplitter && (showItemMana || TargetHasHealthBar || TargetHealthFraction > 0f);
                var fieldState = showSplitter ? ToolbarSelFieldStackState : showMeter ? ToolbarSelFieldHealthState : UiElement.StateNormal;
                if (toolbarSelFieldEl.HasState(fieldState) && toolbarSelFieldEl.StateId != fieldState)
                    toolbarSelFieldEl.SetState(fieldState);
            }
            if (toolbarInvDragOverlayEl != null)
            {
                var hoverInvTab = activeItemDrag.HasValue
                    && activeItemDrag.Value.Source != HudItemDragSource.ToolbarShortcut
                    && toolbarTabButtons.TryGetValue(HudPanelTab.Inventory, out var invTabBtn)
                    && invTabBtn != null && invTabBtn.Visible && invTabBtn.Bounds.Contains(lastMouseX, lastMouseY);
                toolbarInvDragOverlayEl.Visible = hoverInvTab;
                if (hoverInvTab && toolbarInvDragOverlayEl.HasState(ToolbarInvDragAcceptState) && toolbarInvDragOverlayEl.StateId != ToolbarInvDragAcceptState)
                    toolbarInvDragOverlayEl.SetState(ToolbarInvDragAcceptState);
            }

            SyncToolbarShortcuts();
            SyncCombatAndIndicatorElements();
            SyncGroundContainerElements();

            if (dockPanel != null && RetailLayoutsLoaded)
            {
                if (!ShowPanelsDock && ActiveTab == HudPanelTab.Book)
                    CommitBookPageIfDirty();
                dockPanel.Visible = ShowPanelsDock;
                if (ShowPanelsDock)
                {
                    if (ActiveTab == HudPanelTab.Inventory)
                        SyncInventoryElements();
                    else if (ActiveTab == HudPanelTab.Book)
                        SyncBookElements();
                }
            }
            if (mapPanel != null && panelsBody == null)
                mapPanel.Visible = ShowPanelsDock && ActiveTab == HudPanelTab.Map;

            SyncExamineElements();
            SyncTradeElements();
            CustomSync?.Invoke(this);
        }

        private uint ResolveIcon(ItemIconSpec spec) =>
            currentIconResolver != null ? currentIconResolver(spec) : spec.IconId;

        private uint ResolveSpellIcon(uint spellId, uint fallbackIconId)
        {
            var baseId = spellId & 0xFFFFu;
            return baseId != 0 ? ResolveIcon(new ItemIconSpec(fallbackIconId, SpellId: baseId)) : fallbackIconId;
        }

        private string ResolveDynamicTooltip(int x, int y)
        {
            foreach (var (slot, fallbackRect, spellId, _) in visibleSpellbarSlots)
                if (HitSlotOrRect(slot, fallbackRect, x, y, out _) && spellbookById.TryGetValue(spellId & 0xFFFFu, out var sb))
                    return $"{sb.Name}\nDouble-click to cast this spell";

            foreach (var (rect, spellId) in visibleSpellbookRows)
                if (rect.Contains(x, y) && spellbookById.TryGetValue(spellId & 0xFFFFu, out var sb))
                    return sb.ManaCost > 0 ? $"{sb.Name} (L{sb.Level}, {sb.ManaCost} Mana)" : $"{sb.Name} (L{sb.Level})";

            foreach (var (rect, spellId, isBeneficial) in visibleEffectRows)
                if (rect.Contains(x, y))
                {
                    var list = isBeneficial ? beneficialEnchantments : harmfulEnchantments;
                    var eff = list.Find(e => e.SpellId == spellId);
                    if (eff != null)
                    {
                        var dur = SpellFormulaResolver.FormatEnchantmentDuration(eff.RemainingSeconds, ShowSpellDurations);
                        return string.IsNullOrEmpty(dur) ? eff.Name : $"{eff.Name} ({dur})";
                    }
                }

            foreach (var (rect, attrIdx) in visibleCharAttrRows)
                if (rect.Contains(x, y) && attrIdx >= 0 && attrIdx < CharacterSheet.Attributes.Count)
                {
                    var attr = CharacterSheet.Attributes[attrIdx];
                    return string.IsNullOrEmpty(attr.Description) ? attr.Name : $"{attr.Name}\n{attr.Description}";
                }

            foreach (var (rect, skillId) in visibleCharSkillRows)
                if (rect.Contains(x, y))
                {
                    var skIdx = CharacterSheet.Skills.FindIndex(s => s.SkillId == skillId);
                    if (skIdx >= 0)
                    {
                        var sk = CharacterSheet.Skills[skIdx];
                        var header = string.IsNullOrEmpty(sk.FormulaText) ? sk.Name : $"{sk.Name}\nFormula: {sk.FormulaText}";
                        return string.IsNullOrEmpty(sk.Description) ? header : $"{header}\n{sk.Description}";
                    }
                }

            if (IsPaperdollViewportActive && PaperdollViewportRect.Contains(x, y) && (!TryFindItemSlotAt(x, y, out var pdTipSlot) || pdTipSlot.IsDropOnlyMask)
                && TryPickPaperdollModelItem(x, y, out var paperdollTipItem, out _))
                return FormatItemTooltip(paperdollTipItem);

            if (TryFindRadarBlipAt(x, y, out _, out var blipName) && !string.IsNullOrEmpty(blipName))
                return blipName;

            if (ShowPanelsDock && ActiveTab == HudPanelTab.Map && mapImageEl != null && mapImageEl.Visible && mapImageEl.Bounds.Contains(x, y))
            {
                var town = HudMapState.FindTownAt(x - mapImageEl.Bounds.X, y - mapImageEl.Bounds.Y);
                if (!string.IsNullOrEmpty(town))
                    return town;
            }

            return null;
        }

        private void SyncButtonSelected(UiElement el, bool selected)
        {
            if (el == null || ReferenceEquals(pressedElement, el))
                return;

            if (el.HasState(UiElement.StateTabSelected) || el.HasState(UiElement.StateTabUnselected))
            {
                var tabState = selected ? UiElement.StateTabSelected : UiElement.StateTabUnselected;
                if (el.HasState(tabState))
                    el.SetState(tabState);
                return;
            }

            var state = selected ? UiElement.StateSelected : UiElement.StateNormal;
            if (el.HasState(state))
                el.SetState(state);
        }

        private static UiElement FindDescendantById(UiElement parent, uint elementId)
        {
            foreach (var child in parent.Children)
            {
                var found = child.FindById(elementId);
                if (found != null)
                    return found;
            }
            return null;
        }

        private static void BindScrollbarArrows(UiElement scrollEl, Action onUp, Action onDown)
        {
            if (scrollEl == null)
                return;

            scrollEl.ScrollbarStepUp = onUp;
            scrollEl.ScrollbarStepDown = onDown;

            // Retail scrollbar layouts vary in which arrow sits at top vs bottom; resolve via 0x77/0x78 with 0x10000072/71 fallback and order by AuthoredY.
            var decId = scrollEl.ScrollbarDecButtonId != 0 ? scrollEl.ScrollbarDecButtonId : 0x10000072u;
            var incId = scrollEl.ScrollbarIncButtonId != 0 ? scrollEl.ScrollbarIncButtonId : 0x10000071u;
            var btnA = scrollEl.FindById(decId) ?? scrollEl.FindById(0x10000072u);
            var btnB = scrollEl.FindById(incId) ?? scrollEl.FindById(0x10000071u);
            if (btnA == btnB)
                btnB = null;
            var upBtn = btnA != null && btnB != null ? (btnA.AuthoredY <= btnB.AuthoredY ? btnA : btnB) : btnA;
            var downBtn = btnA != null && btnB != null ? (btnA.AuthoredY <= btnB.AuthoredY ? btnB : btnA) : btnB;
            if (upBtn != null)
            {
                upBtn.ButtonHotClick = true;
                upBtn.Clicked = _ => onUp();
            }
            if (downBtn != null)
            {
                downBtn.ButtonHotClick = true;
                downBtn.Clicked = _ => onDown();
            }
        }

        private void SyncButtonEnabled(UiElement btn, bool enabled)
        {
            if (btn == null || ReferenceEquals(pressedElement, btn))
                return;

            var state = enabled ? UiElement.StateNormal : UiElement.StateDisabled;
            if (btn.HasState(state))
                btn.SetState(state);
        }

        private double JournalClockSeconds => ServerClockSeconds > 0.0 ? ServerClockSeconds : hudElapsedSeconds;

        private static readonly string[] KeyboardCategoryTitles = { "Movement", "Camera", "Combat", "UI", "CharacterSettings", "Emotes" };
    }
}
