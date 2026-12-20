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
    public enum HudPanelTab
    {
        Inventory = 0,
        Paperdoll = 1,
        Spellbook = 2,
        Vendor = 3,
        Trade = 4,
        Map = 5,
        Journal = 6,
        Options = 7,
        Social = 8,
        Vitae = 9,
        Buffs = 10,
        Debuffs = 11,
        Book = 12,
        CharacterInfo = 13
    }

    public enum HudPowerBarMode
    {
        None = 0,
        Combat = 1,
        AdvancedCombat = 2,
        Jump = 3
    }

    public readonly record struct HudVitals(
        int Health,
        int MaxHealth,
        int Stamina,
        int MaxStamina,
        int Mana,
        int MaxMana,
        float HealthFoodPool = 0f,
        float StaminaFoodPool = 0f,
        float ManaFoodPool = 0f);

    public enum RadarBlipShape
    {
        Point = 1,
        Hollow = 2,
        X = 3,
        Cross = 4,
        Triangle = 5,
        InvertedTriangle = 6
    }

    public readonly record struct RadarBlip(
        float DeltaX,
        float DeltaY,
        UiColor Color,
        uint ObjectId = 0,
        string Name = null,
        float DeltaZ = 0f,
        RadarBlipShape Shape = RadarBlipShape.Cross,
        bool Selected = false);

    public readonly record struct HudConfirmationRequest(
        ConfirmationType Type,
        uint ContextId,
        string Text,
        bool IsLocal = false,
        Action<bool> LocalCallback = null);

    public sealed class HudScreenNotice
    {
        public string Text { get; init; }
        public UiColor Color { get; init; }
        public double RemainingSeconds { get; set; }
        public double TotalSeconds { get; init; }
    }

    /// <summary>
    /// Mounts the retail End-of-Retail floaty HUD LayoutDescs (Vitals 0x2100006C, Radar 0x21000074, Chat 0x2100006F, Toolbar 0x21000070, Panels 0x2100006E)
    /// and binds live game state and input to their child elements.
    /// </summary>
    public sealed class HudController : IUiScreen
    {
        public const uint LayoutMainHud = 0x21000005u;
        public const uint LayoutVitals = 0x2100006Cu;
        public const uint LayoutEnvironment = 0x2100006Du;
        public const uint LayoutChat = 0x2100006Fu;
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
        public const uint LayoutTreasureMapPage = 0x21000077u;
        public const uint DefaultFontId = 0x40000001u;
        public const uint BarberViewportElementId = 0x1000059Bu;

        // Retail child ElementIds inside the EoR floaty layouts.
        private const uint VitalsRootId = 0x100005F9u;
        private const uint HpMeterId = 0x100000E6u;
        private const uint StamMeterId = 0x100000ECu;
        private const uint ManaMeterId = 0x100000EEu;
        private const uint MeterFillId = 0x2u;
        private const uint MeterDepletedId = 0x100000E7u;
        private const uint HungerTickElementId = 0x10000700u;
        private const uint HpTextId = 0x100000EBu;
        private const uint StamTextId = 0x100000EDu;
        private const uint ManaTextId = 0x100000EFu;
        private const uint VitalsOrnamentId = 0x100004A9u;

        // Retail Examine (0x2100006B), Book (0x10000182), Vendor (0x10000062), SecureTrade (0x1000005F / 0x2100000D), and CustomDM TreasureMap ElementIds.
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
        private const uint TradeSelfNameId = 0x10000085u;
        private const uint TradeAcceptButtonId = 0x10000086u;
        private const uint TradeSelfTotalId = 0x10000087u;
        private const uint TradeSelfListId = 0x10000088u;
        private const uint TradeClearAllId = 0x1000008Au;
        private const uint TradeCloseId = 0x1000008Bu;
        private const uint MapWindowRootId = 0x100001F2u;
        private const uint TreasureTabPageId = 0x1000070Cu;
        private const uint TreasureParchmentId = 0x100001E9u;
        private const uint TreasureCaptionId = 0x10000702u;
        private const uint TreasureEmptyTextId = 0x10000703u;
        private const uint TreasureFirstTileId = 0x10000706u;
        private const uint TreasureMarkId = 0x1000070Au;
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
        private const uint ToolbarUseBtnId = 0x1000019Du;
        private const uint ToolbarExamineBtnId = 0x100001A5u;
        private const uint ToolbarStancePeaceId = 0x10000192u;
        private const uint ToolbarStanceMeleeId = 0x10000193u;
        private const uint ToolbarStanceMissileId = 0x10000194u;
        private const uint ToolbarStanceMagicId = 0x10000195u;
        private static readonly uint[] ToolbarShortcutSlotIds =
        {
            0x100001A7u, 0x100001A8u, 0x100001A9u, 0x100001AAu, 0x100001ABu,
            0x100001ACu, 0x100001ADu, 0x100001AEu, 0x100001AFu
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
        private const uint EffectsInfoTextId = 0x10000126u;
        private const uint PanelsVitaeSlotId = 0x1000018Au;
        private const uint VitaeMainTextId = 0x100001C3u;

        // Retail Spellbook (0x100002AC), SpellComponent (0x10000464), and SpellcastingPanel (0x10000061 -> 0x100000A2) ElementIds.
        private const uint SpellbookListId = 0x10000295u;
        private const uint SpellbookScrollId = 0x10000296u;
        private const uint SpellbookDeleteBtnId = 0x100002A5u;
        private const uint SpellComponentListId = 0x10000464u;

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
        private const uint SpellcastingPanelId = 0x100000A2u;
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
        private const uint SalvageWarningTextId = 0x10000077u;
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
        private const uint BarberShadeScrollId = 0x10000321u;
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

        private const uint PanelsRootId = 0x100005FEu;
        private const uint PanelsBodyId = 0x10000180u;
        private const uint PanelsInventorySlotId = 0x1000018Bu;
        private const uint PanelsMapSlotId = 0x1000018Cu;
        private const uint PanelsOptionsSlotId = 0x1000018Du;
        private const uint PanelsCharSlotId = 0x1000018Eu;
        private const uint PanelsCharInfoSlotId = 0x10000183u;
        private const uint CharAttrPageId = 0x1000022Bu;
        private const uint CharSkillPageId = 0x1000022Cu;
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
        private const uint SocialAllegiancePageId = 0x10000291u;
        private const uint SocialFellowshipPageId = 0x10000292u;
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
        private const uint QuestContractsTabId = 0x100005D3u;
        private const uint QuestContractsPageId = 0x100005D4u;
        private const uint QuestJournalTabId = 0x10000560u;
        private const uint QuestJournalPageId = 0x10000563u;
        private const uint QuestPageListTabId = 0x10000561u;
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
        private const uint SpellbookPageContentId = 0x100002ACu;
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
        private const uint PaperdollSlotsCheckboxId = 0x100005BEu;

        /// <summary>
        /// Retail gmPaperDollUI::UpdateForRace camera framing per heritage group (looking along +Y).
        /// </summary>
        public static Vector3 GetPaperdollCameraPosition(HeritageGroup heritage) => heritage switch
        {
            HeritageGroup.Gearknight or HeritageGroup.Tumerok => new Vector3(0.12f, -3.00f, 0.88f),
            HeritageGroup.Lugian => new Vector3(0.12f, -3.40f, 1.00f),
            HeritageGroup.Empyrean or HeritageGroup.Olthoi or HeritageGroup.OlthoiAcid => new Vector3(0.12f, -3.40f, 0.88f),
            _ => new Vector3(0.12f, -2.40f, 0.88f)
        };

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
        private readonly List<(UiRect Rect, string TellTarget)> visibleTellLinks = new List<(UiRect, string)>();
        private readonly List<RadarBlip> radarBlips = new List<RadarBlip>();
        private readonly List<string> panelRows = new List<string>();
        private readonly List<HudItemEntry> inventoryItems = new List<HudItemEntry>();
        private readonly List<HudItemEntry> sidePacks = new List<HudItemEntry>();
        private readonly Dictionary<uint, List<HudItemEntry>> sidePackContents = new Dictionary<uint, List<HudItemEntry>>();
        private readonly Dictionary<EquipMask, HudItemEntry> equippedItems = new Dictionary<EquipMask, HudItemEntry>();
        private readonly List<HudItemEntry> equippedItemList = new List<HudItemEntry>();
        private readonly HudShortcutEntry[] toolbarShortcuts = new HudShortcutEntry[9];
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
        private readonly List<(UiRect RowRect, UiRect MinusRect, UiRect PlusRect, uint Wcid, int CurrentDesired, uint SampleObjectId)> visibleComponentRows = new List<(UiRect, UiRect, UiRect, uint, int, uint)>();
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
        private readonly List<(UiElement Slot, UiRect FallbackRect, int Index)> visibleVendorStockSlots = new List<(UiElement, UiRect, int)>();
        private readonly List<(UiElement Slot, UiRect FallbackRect, int Index)> visibleVendorBuySlots = new List<(UiElement, UiRect, int)>();
        private readonly List<(UiElement Slot, UiRect FallbackRect, int Index)> visibleVendorSellSlots = new List<(UiElement, UiRect, int)>();

        private readonly record struct DropdownEntry(string Label, string SecondaryLabel, int Tag, bool Selected);

        private sealed class ActiveDropdownState
        {
            public UiElement Anchor;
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
        private UiElement hpMeter;
        private UiElement stamMeter;
        private UiElement manaMeter;
        private UiElement hpFill;
        private UiElement stamFill;
        private UiElement manaFill;
        private UiElement hpText;
        private UiElement stamText;
        private UiElement manaText;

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
        private UiElement chatMaximizeBtn;
        private bool chatMaximized;
        private int chatSavedY;
        private int chatSavedHeight;
        private bool awaitingStatRaise;
        private double awaitingStatRaiseElapsed;

        private UiElement toolbarPanel;
        private UiElement targetNameEl;
        private UiElement targetHealthEl;
        private UiElement targetItemManaEl;
        private UiElement targetStackEntryEl;
        private UiElement targetStackSliderEl;
        private UiElement stancePeaceEl;
        private UiElement stanceMeleeEl;
        private UiElement stanceMissileEl;
        private UiElement stanceMagicEl;
        private readonly UiElement[] toolbarShortcutEls = new UiElement[9];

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
        private UiElement buffsListEl;
        private UiElement buffsInfoEl;
        private UiElement debuffsListEl;
        private UiElement debuffsInfoEl;

        private UiElement spellbookPanelEl;
        private UiElement spellbookListEl;
        private UiElement spellbookScrollEl;
        private UiElement spellbookDeleteBtn;
        private UiElement chatScrollEl;
        private readonly Dictionary<HudPanelTab, UiElement> toolbarTabButtons = new Dictionary<HudPanelTab, UiElement>();
        private readonly List<(UiElement Button, SpellBookFilterOptions Bit)> spellbookFilterButtons = new List<(UiElement, SpellBookFilterOptions)>();
        private UiElement spellComponentListEl;

        private UiElement spellcastingPanelEl;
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
        private int invScrollRow;
        private UiElement paperdollPanelEl;
        private UiElement paperdollViewportEl;
        private UiElement paperdollDragMaskEl;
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
        private UiElement salvageWarningTextEl;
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
        private UiElement barberRotateCwBtn;
        private UiElement barberRotateCcwBtn;
        private readonly UiElement[] barberSpinners = new UiElement[5];
        private readonly UiElement[] barberColorSpots = new UiElement[9];
        private readonly UiElement[] barberColorArrows = new UiElement[9];
        private bool draggingBarberShade;
        private int barberRotateDir;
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
        private int hudScrollGrabY;
        private int hudScrollResetOffset;
        private int hudScrollAppliedOffset;
        private int hudScrollCenterX;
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

        public ClientFeatureFlags Flags { get; }
        public bool RetailLayoutsLoaded { get; }
        public bool LockUi { get; set; } = true;
        public bool ShiftHeld { get; set; }
        public bool ShowTooltips { get; set; } = true;
        public float DefaultTooltipDelay { get; set; } = 0.25f;
        public string WorldHoverTooltip { get; set; }
        public bool ChatFocused { get; set; }
        public bool InscriptionFocused { get; set; }
        public bool BookEditFocused { get; set; }
        public bool StackSplitFocused { get; set; }
        public bool SocialInputFocused => socialFocusedInput != 0;
        public bool JournalInputFocused => journalFocusedInput != 0;
        public bool AnyTextInputFocused => ChatFocused || InscriptionFocused || BookEditFocused || StackSplitFocused || SocialInputFocused || JournalInputFocused;
        public bool LocalEchoSubmittedChat { get; set; } = true;
        public bool HasActiveConfirmation => confirmationQueue.Count > 0;
        public IReadOnlyList<HudScreenNotice> ScreenNotices => screenNotices;
        public string ActiveTooltipText { get; private set; }
        public Action<ConfirmationType, uint, bool> ConfirmationResponded { get; set; }
        public Action LockUiChanged { get; set; }
        public Action LayoutChanged { get; set; }
        public string CharacterName { get; set; } = "Character";
        public int BurdenPercent { get; set; }
        public HudVitals Vitals { get; set; } = new HudVitals(100, 100, 100, 100, 100, 100);
        public string TargetName { get; set; }
        public float TargetHealthFraction { get; set; } = 1f;
        public string CoordinatesText { get; set; } = "42.1N,33.6E";
        public HudPanelTab ActiveTab { get; private set; } = HudPanelTab.Inventory;
        public bool ShowPanelsDock { get; set; }
        public bool ShowExaminePanel { get; set; }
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
        public TreasureMapState TreasureMap { get; private set; } = TreasureMapState.Empty;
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
        public Func<bool> CanBeginAttackCharge { get; set; }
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
        public int AetheriaSlotsMask { get; set; }
        public float? TargetItemManaFraction { get; set; }
        public int SelectedItemStackCount { get; private set; }
        public int SelectedStackSplitAmount { get; set; } = 1;
        public HudUseTargetState? UseTarget => useTargetState;
        public bool IsUseTargetMode => useTargetState.HasValue;
        public bool StayInChatMode { get; set; }
        public void ClearAwaitingStatRaise()
        {
            awaitingStatRaise = false;
            awaitingStatRaiseElapsed = 0.0;
        }
        public bool IsDraggingItem => activeItemDrag.HasValue;
        public HudItemDragPayload? ActiveItemDrag => activeItemDrag;
        public IReadOnlyList<SpellbookEntry> SpellbookEntries => spellbookEntries;
        public IReadOnlyList<SpellComponentEntry> SpellComponents => spellComponents;
        public IReadOnlyList<HudEnchantmentEntry> BeneficialEnchantments => beneficialEnchantments;
        public IReadOnlyList<HudEnchantmentEntry> HarmfulEnchantments => harmfulEnchantments;

        public HudController(bool loadRetailLayouts = true, ClientFeatureFlags flags = null)
        {
            Flags = flags ?? ClientFeatureFlags.CreateRetail();
            cachedResolveFontDelegate = ResolveFontCached;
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
                hpMeter = vitals.FindById(HpMeterId);
                stamMeter = vitals.FindById(StamMeterId);
                manaMeter = vitals.FindById(ManaMeterId);
                hpFill = BindMeter(vitals, HpMeterId);
                stamFill = BindMeter(vitals, StamMeterId);
                manaFill = BindMeter(vitals, ManaMeterId);
                if (hpMeter != null)
                    hpMeter.CustomDraw = (el, list, clip) => DrawFallbackHungerTick(el, Vitals.HealthFoodPool, list, clip);
                if (stamMeter != null)
                    stamMeter.CustomDraw = (el, list, clip) => DrawFallbackHungerTick(el, Vitals.StaminaFoodPool, list, clip);
                if (manaMeter != null)
                    manaMeter.CustomDraw = (el, list, clip) => DrawFallbackHungerTick(el, Vitals.ManaFoodPool, list, clip);
                hpText = vitals.FindById(HpTextId);
                stamText = vitals.FindById(StamTextId);
                manaText = vitals.FindById(ManaTextId);
                root.AddChild(vitals);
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
                        lamp.Clicked = _ => Chat.SelectTab(Chat.ActiveTabIndex == tabIdx ? 0 : tabIdx);
                        if (string.IsNullOrEmpty(lamp.TooltipText))
                            lamp.TooltipText = $"Chat Tab {tabIdx} ({Chat.Tabs[tabIdx].Name})";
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
                toolbar.ApplyFloatyLockState(LockUi);
                toolbar.PopulateItemListSlots();

                HideById(toolbar, TargetGlowId);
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
                var useBtn = toolbar.FindById(ToolbarUseBtnId);
                if (useBtn != null)
                {
                    if (string.IsNullOrEmpty(useBtn.TooltipText))
                        useBtn.TooltipText = "Use Selected";
                    useBtn.Clicked = _ => UseSelectedRequested?.Invoke();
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
                    vitaeTextEl = body.FindById(VitaeMainTextId);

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
                            charInfoTextEl.HorizontalJustification = 0u;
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
                        buffsListEl = buffsPage.FindById(EffectsListBoxId);
                        buffsInfoEl = buffsPage.FindById(EffectsInfoTextId);
                        if (buffsListEl != null)
                        {
                            buffsListEl.ClipChildren = true;
                            buffsListEl.CustomDraw = (el, list, clip) => DrawEffectsList(beneficialEnchantments, isBeneficial: true, el, list, clip);
                            buffsListEl.Scrolled = (_, delta) => buffsScrollOffset = Math.Max(0, buffsScrollOffset - delta);
                        }
                    }
                    if (panelPages.TryGetValue(HudPanelTab.Debuffs, out var debuffsPage))
                    {
                        debuffsListEl = debuffsPage.FindById(EffectsListBoxId);
                        debuffsInfoEl = debuffsPage.FindById(EffectsInfoTextId);
                        if (debuffsListEl != null)
                        {
                            debuffsListEl.ClipChildren = true;
                            debuffsListEl.CustomDraw = (el, list, clip) => DrawEffectsList(harmfulEnchantments, isBeneficial: false, el, list, clip);
                            debuffsListEl.Scrolled = (_, delta) => debuffsScrollOffset = Math.Max(0, debuffsScrollOffset - delta);
                        }
                    }

                    dockContent = body.FindById(PanelsInventorySlotId) ?? body;
                    dockContent.ClipChildren = true;
                    dockContent.PopulateItemListSlots();
                    dockContent.PostCustomDraw = DrawActiveDockPanel;

                    foreach (var hiddenSlot in DefaultHiddenPaperDollSlots)
                        HideById(dockContent, hiddenSlot);

                    ShowScrollbar(dockContent, InventoryGridScrollbarId);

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
                    spellcastingPanelEl = spellcastingPage.FindById(SpellcastingPanelId) ?? spellcastingPage;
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
                var logoutBtn = indi.FindById(IndicatorsLogoutBtnId);
                if (logoutBtn != null)
                    logoutBtn.Clicked = _ => LeaveWorldRequested?.Invoke();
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

        private UiElement BindStanceIcon(UiElement toolbar, uint elementId, string tooltip)
        {
            var el = toolbar.FindById(elementId);
            if (el != null)
            {
                if (string.IsNullOrEmpty(el.TooltipText))
                    el.TooltipText = tooltip;
                el.Clicked = _ => CombatToggleRequested?.Invoke();
            }
            return el;
        }

        private UiElement BindCombatOptionBox(UiElement page, uint elementId, CharacterOption option, string defaultLabel, string tooltip)
        {
            var el = page.FindById(elementId);
            if (el != null)
            {
                if (!string.IsNullOrEmpty(defaultLabel))
                    el.Text = defaultLabel;
                if (string.IsNullOrEmpty(el.TooltipText))
                    el.TooltipText = tooltip;
                el.Clicked = _ =>
                {
                    bool next;
                    if (option == CharacterOption.AutoRepeatAttacks)
                        next = AutoRepeatAttackOption = !AutoRepeatAttackOption;
                    else if (option == CharacterOption.AutoTarget)
                        next = AutoTargetOption = !AutoTargetOption;
                    else
                        next = KeepTargetInViewOption = !KeepTargetInViewOption;
                    CombatOptionToggled?.Invoke(option, next);
                };
            }
            return el;
        }

        public void BeginAttackCharge(AttackHeight height)
        {
            if (CurrentCombatMode != CombatMode.Melee && CurrentCombatMode != CombatMode.Missile)
                return;
            // Ignore OS key-repeat presses while already charging the same height.
            if (chargingAttack && chargingAttackHeight == height)
                return;
            if (CanBeginAttackCharge != null && !CanBeginAttackCharge())
                return;

            SelectedAttackHeight = height;
            chargingAttackHeight = height;
            chargingAttack = true;
            finishingClassicCharge = false;
            cosmeticAutoRepeatBar = false;
            attackChargeStartTime = hudElapsedSeconds;
            attackChargeLevel = 0f;
            activePowerBarMode = AdvancedCombatUi ? HudPowerBarMode.AdvancedCombat : HudPowerBarMode.Combat;
            powerBarLevel = 0f;
        }

        public void ReleaseAttackCharge()
        {
            if (!chargingAttack)
                return;

            var height = chargingAttackHeight;
            var level = attackChargeLevel;
            chargingAttack = false;
            mouseChargingAttack = false;

            if (AdvancedCombatUi)
            {
                // Retail Advanced Combat sends raw power (down to 0.0) and keeps <PBAR> visible until AttackDone.
                AttackRequested?.Invoke(height, Math.Clamp(level, 0f, 1f));
                return;
            }

            // Retail Classic Combat: releasing early finishes filling to DesiredAttackPower before firing;
            // holding past DesiredAttackPower fires at held power and queues a slider-power repeat follow-up.
            var desired = Math.Clamp(DesiredAttackPower, 0f, 1f);
            if (level < desired - 0.0001f)
            {
                finishingClassicCharge = true;
                targetClassicPower = desired;
            }
            else
            {
                var fired = Math.Clamp(level, 0f, 1f);
                AttackRequested?.Invoke(height, fired);
                if (fired > desired + 0.001f)
                    RepeatPowerFollowUpRequested?.Invoke(height, desired);
            }
        }

        public void FreezeAttackPowerBar(float requestedPower)
        {
            cosmeticAutoRepeatBar = false;
            finishingClassicCharge = false;
            var clamped = Math.Clamp(requestedPower, 0f, 1f);
            attackChargeLevel = clamped;
            powerBarLevel = clamped;
            if (activePowerBarMode == HudPowerBarMode.None)
                activePowerBarMode = AdvancedCombatUi ? HudPowerBarMode.AdvancedCombat : HudPowerBarMode.Combat;
        }

        public void CancelAttackCharge()
        {
            chargingAttack = false;
            finishingClassicCharge = false;
            cosmeticAutoRepeatBar = false;
            mouseChargingAttack = false;
            attackChargeLevel = 0f;
            if (activePowerBarMode is HudPowerBarMode.Combat or HudPowerBarMode.AdvancedCombat)
            {
                activePowerBarMode = HudPowerBarMode.None;
                powerBarLevel = 0f;
            }
        }

        public void RestartAutoRepeatPowerBar()
        {
            if (CurrentCombatMode != CombatMode.Melee && CurrentCombatMode != CombatMode.Missile)
                return;

            cosmeticAutoRepeatBar = !AdvancedCombatUi;
            finishingClassicCharge = false;
            attackChargeStartTime = hudElapsedSeconds;
            attackChargeLevel = 0f;
            powerBarLevel = 0f;
            if (!AdvancedCombatUi)
                activePowerBarMode = HudPowerBarMode.Combat;
        }

        public void StepDesiredAttackPower(int notchDelta)
        {
            if (CurrentCombatMode != CombatMode.Melee && CurrentCombatMode != CombatMode.Missile)
                return;

            // Retail snaps to the nearest 1/6 notch before stepping.
            var notch = (int)MathF.Floor((DesiredAttackPower + 1f / 12f) * 6f) + notchDelta;
            var next = Math.Clamp(notch / 6f, 0f, 1f);
            if (MathF.Abs(next - DesiredAttackPower) > 0.001f)
            {
                DesiredAttackPower = next;
                DesiredAttackPowerChanged?.Invoke(next);
            }
        }

        public void SetJumpPowerBar(bool active, float level)
        {
            if (active)
            {
                activePowerBarMode = HudPowerBarMode.Jump;
                powerBarLevel = Math.Clamp(level, 0f, 1f);
            }
            else if (activePowerBarMode == HudPowerBarMode.Jump)
            {
                activePowerBarMode = HudPowerBarMode.None;
                powerBarLevel = 0f;
            }
        }

        public void UpdateVitae(float multiplier, int deathLevel, int characterLevel, long vitaeCpPool)
        {
            var prevMult = VitaeMultiplier;
            VitaeMultiplier = Math.Clamp(multiplier, 0f, 1f);
            var (penalty, _, text) = CombatMessageFormatter.FormatVitaePanel(VitaeMultiplier, deathLevel, characterLevel, vitaeCpPool);
            VitaePenaltyPercent = penalty;
            VitaePanelText = text;

            // Retail gmVitaeUI::RecvNotice_VitaeChanged auto-opens the Vitae panel when Vitae worsens.
            if (VitaeMultiplier < prevMult - 0.0001f && (!ShowPanelsDock || ActiveTab != HudPanelTab.Vitae))
            {
                ShowPanelsDock = true;
                SelectTab(HudPanelTab.Vitae);
            }
        }

        private static UiElement BindMeter(UiElement rootEl, uint meterId)
        {
            var meter = rootEl.FindById(meterId);
            if (meter == null)
                return null;

            HideById(meter, MeterDepletedId);
            return meter.FindById(MeterFillId) ?? meter;
        }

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

        private static bool IsTransientDockTab(HudPanelTab tab) =>
            tab is HudPanelTab.Book or HudPanelTab.Vitae or HudPanelTab.Buffs or HudPanelTab.Debuffs or HudPanelTab.CharacterInfo;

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

        public void CloseExaminePanel()
        {
            CommitInscriptionIfChanged();
            InscriptionFocused = false;
            ShowExaminePanel = false;
        }

        public void OpenBook(uint bookId, string title, int maxPages, int maxCharsPerPage, uint playerId, IEnumerable<BookPageEntry> pages)
        {
            CommitBookPageIfDirty();
            Book.Clear();
            Book.BookId = bookId;
            Book.Title = title ?? string.Empty;
            Book.MaxPages = maxPages;
            Book.MaxCharactersPerPage = maxCharsPerPage > 0 ? maxCharsPerPage : 1000;
            Book.PlayerId = playerId;
            if (pages != null)
                Book.Pages.AddRange(pages);
            Book.CurrentPageIndex = 0;
            Book.EditText = Book.CurrentPage?.Text ?? string.Empty;
            Book.Dirty = false;
            bookTextScroll = 0;
            ShowPanelsDock = true;
            SelectTab(HudPanelTab.Book);
            if (Book.Pages.Count == 0 && Book.MaxPages > 0)
                BookPageAddRequested?.Invoke(Book.BookId);
            else if (Book.CurrentPage != null && !Book.CurrentPage.Loaded)
                BookPageRequested?.Invoke(Book.BookId, 0);
        }

        public void ApplyBookPageData(uint bookId, int pageIndex, BookPageEntry data)
        {
            if (Book.BookId != bookId || pageIndex < 0)
                return;
            while (Book.Pages.Count <= pageIndex)
                Book.Pages.Add(new BookPageEntry());
            Book.Pages[pageIndex] = data;
            if (Book.CurrentPageIndex == pageIndex)
            {
                Book.EditText = data.Text ?? string.Empty;
                Book.Dirty = false;
                bookTextScroll = 0;
            }
        }

        public void ApplyBookPageAdded(uint bookId, int pageIndex, bool success)
        {
            if (Book.BookId != bookId)
                return;
            if (!success)
            {
                BookDataRequested?.Invoke(bookId);
                return;
            }
            while (Book.Pages.Count <= pageIndex)
                Book.Pages.Add(new BookPageEntry { AuthorId = Book.PlayerId, AuthorName = CharacterName ?? string.Empty, Loaded = true, Text = string.Empty });
            Book.CurrentPageIndex = pageIndex;
            Book.EditText = Book.CurrentPage?.Text ?? string.Empty;
            Book.Dirty = false;
            Book.IsCurrentPageNewlyAddedBlank = string.IsNullOrWhiteSpace(Book.EditText);
            bookTextScroll = 0;
        }

        public void ApplyBookPageDeleted(uint bookId, int pageIndex, bool success)
        {
            if (!success || Book.BookId != bookId || pageIndex < 0 || pageIndex >= Book.Pages.Count)
                return;
            Book.Pages.RemoveAt(pageIndex);
            Book.CurrentPageIndex = Math.Clamp(Book.CurrentPageIndex, 0, Math.Max(0, Book.Pages.Count - 1));
            Book.EditText = Book.CurrentPage?.Text ?? string.Empty;
            Book.Dirty = false;
            bookTextScroll = 0;
            if (Book.CurrentPage != null && !Book.CurrentPage.Loaded)
                BookPageRequested?.Invoke(Book.BookId, Book.CurrentPageIndex);
        }

        public void TurnBookPage(int delta)
        {
            if (!Book.IsOpen || delta == 0)
                return;

            var deletedCurrent = CommitBookPageIfDirty();
            if (deletedCurrent)
            {
                if (delta < 0 && Book.CurrentPageIndex > 0)
                    Book.CurrentPageIndex--;
                return;
            }

            var next = Book.CurrentPageIndex + delta;
            if (next < 0)
                return;

            if (next >= Book.Pages.Count)
            {
                if (delta > 0 && Book.CanAddPage)
                    BookPageAddRequested?.Invoke(Book.BookId);
                return;
            }

            Book.CurrentPageIndex = next;
            Book.EditText = Book.CurrentPage?.Text ?? string.Empty;
            Book.Dirty = false;
            bookTextScroll = 0;
            if (Book.CurrentPage != null && !Book.CurrentPage.Loaded)
                BookPageRequested?.Invoke(Book.BookId, next);
        }

        public void JumpToBookPage(int pageIndex)
        {
            if (!Book.IsOpen || pageIndex < 0)
                return;

            var deletedCurrent = CommitBookPageIfDirty();
            if (pageIndex >= Book.Pages.Count)
            {
                if (Book.CanAddPage)
                    BookPageAddRequested?.Invoke(Book.BookId);
                return;
            }
            if (deletedCurrent && pageIndex >= Book.Pages.Count)
                pageIndex = Math.Max(0, Book.Pages.Count - 1);

            Book.CurrentPageIndex = pageIndex;
            Book.EditText = Book.CurrentPage?.Text ?? string.Empty;
            Book.Dirty = false;
            Book.IsCurrentPageNewlyAddedBlank = false;
            bookTextScroll = 0;
            if (Book.CurrentPage != null && !Book.CurrentPage.Loaded)
                BookPageRequested?.Invoke(Book.BookId, pageIndex);
        }

        public void SetTalkFocus(HudChatTalkFocus focus)
        {
            if (focus == HudChatTalkFocus.TellSelected && (string.IsNullOrEmpty(TargetName) || !Social.IsWorldTargetPlayer))
                focus = HudChatTalkFocus.Say;

            ActiveTalkFocus = focus;
            if (chatTargetMenuBtn != null)
            {
                var label = focus switch
                {
                    HudChatTalkFocus.TellSelected => "Tell",
                    HudChatTalkFocus.Fellowship => "Fellow",
                    HudChatTalkFocus.Patron => "Patron",
                    HudChatTalkFocus.Monarch => "Monarch",
                    HudChatTalkFocus.Vassals => "Vassals",
                    HudChatTalkFocus.Allegiance => "Alleg",
                    HudChatTalkFocus.General => "General",
                    HudChatTalkFocus.Trade => "Trade",
                    HudChatTalkFocus.Lfg => "LFG",
                    HudChatTalkFocus.Roleplay => "RP",
                    HudChatTalkFocus.Society => "Society",
                    HudChatTalkFocus.Olthoi => "Olthoi",
                    _ => "Chat"
                };
                chatTargetMenuBtn.Text = label;
                foreach (var child in chatTargetMenuBtn.Children)
                    if (!string.IsNullOrEmpty(child.Text))
                    {
                        child.Text = label;
                        break;
                    }
            }
        }

        public void ToggleTalkFocusDropdown()
        {
            if (chatTargetMenuBtn == null)
                return;

            if (activeDropdown != null && ReferenceEquals(activeDropdown.Anchor, chatTargetMenuBtn))
            {
                CloseDropdown();
                return;
            }

            var hasPlayerTarget = !string.IsNullOrEmpty(TargetName) && Social.IsWorldTargetPlayer;
            var entries = new List<DropdownEntry>(14)
            {
                new("Chat (Say)", string.Empty, (int)HudChatTalkFocus.Say, ActiveTalkFocus == HudChatTalkFocus.Say)
            };
            if (hasPlayerTarget)
                entries.Add(new DropdownEntry($"Tell {TargetName}", string.Empty, (int)HudChatTalkFocus.TellSelected, ActiveTalkFocus == HudChatTalkFocus.TellSelected));
            if (Social.InFellowship)
                entries.Add(new DropdownEntry("Fellowship", string.Empty, (int)HudChatTalkFocus.Fellowship, ActiveTalkFocus == HudChatTalkFocus.Fellowship));
            if (Social.Patron.HasValue)
                entries.Add(new DropdownEntry("Patron", string.Empty, (int)HudChatTalkFocus.Patron, ActiveTalkFocus == HudChatTalkFocus.Patron));
            if (Social.Monarch.HasValue)
                entries.Add(new DropdownEntry("Monarch", string.Empty, (int)HudChatTalkFocus.Monarch, ActiveTalkFocus == HudChatTalkFocus.Monarch));
            if (Social.Vassals.Count > 0)
                entries.Add(new DropdownEntry("Vassals", string.Empty, (int)HudChatTalkFocus.Vassals, ActiveTalkFocus == HudChatTalkFocus.Vassals));
            if (Social.HasAllegiance)
                entries.Add(new DropdownEntry("Allegiance", string.Empty, (int)HudChatTalkFocus.Allegiance, ActiveTalkFocus == HudChatTalkFocus.Allegiance));

            entries.Add(new DropdownEntry("General", string.Empty, (int)HudChatTalkFocus.General, ActiveTalkFocus == HudChatTalkFocus.General));
            entries.Add(new DropdownEntry("Trade", string.Empty, (int)HudChatTalkFocus.Trade, ActiveTalkFocus == HudChatTalkFocus.Trade));
            entries.Add(new DropdownEntry("LFG", string.Empty, (int)HudChatTalkFocus.Lfg, ActiveTalkFocus == HudChatTalkFocus.Lfg));
            entries.Add(new DropdownEntry("Roleplay", string.Empty, (int)HudChatTalkFocus.Roleplay, ActiveTalkFocus == HudChatTalkFocus.Roleplay));
            entries.Add(new DropdownEntry("Society", string.Empty, (int)HudChatTalkFocus.Society, ActiveTalkFocus == HudChatTalkFocus.Society));
            if (IsPlayerOlthoi)
                entries.Add(new DropdownEntry("Olthoi", string.Empty, (int)HudChatTalkFocus.Olthoi, ActiveTalkFocus == HudChatTalkFocus.Olthoi));
            if (hasPlayerTarget)
                entries.Add(new DropdownEntry($"Squelch {TargetName}", string.Empty, 100, false));

            OpenDropdown(new ActiveDropdownState
            {
                Anchor = chatTargetMenuBtn,
                Entries = entries,
                OnSelected = tag =>
                {
                    if (tag == 100 && !string.IsNullOrEmpty(TargetName))
                        TalkFocusSquelchToggled?.Invoke(TargetName);
                    else if (tag >= 1 && tag <= 13)
                        SetTalkFocus((HudChatTalkFocus)tag);
                },
                RowHeight = 18,
                MaxVisibleRows = 10,
                BgColor = new UiColor(26, 22, 18, 245),
                HoverBgColor = new UiColor(72, 58, 36, 245),
                BorderColor = new UiColor(132, 106, 62, 255),
                TextColor = UiColor.White,
                OutlineColor = UiColor.Black,
                FontId = DefaultFontId
            });
        }

        public void SyncChatOptionsToManager()
        {
            for (var i = 0; i < ChatManager.TabCount && i < Options.SavedChatFilters.Length; i++)
                Chat.Tabs[i].ChannelMask = HudOptionsState.ExpandChatOptionMaskToLogTextType(Options.SavedChatFilters[i]);
        }

        public void ToggleBookPageDropdown()
        {
            if (bookPageMenuEl == null || !Book.IsOpen)
                return;

            if (activeDropdown != null && ReferenceEquals(activeDropdown.Anchor, bookPageMenuEl))
            {
                CloseDropdown();
                return;
            }

            var maxEntries = Math.Max(Book.Pages.Count, Book.MaxPages);
            var entries = new List<DropdownEntry>(Math.Max(1, maxEntries));
            for (var i = 0; i < maxEntries; i++)
            {
                if (i < Book.Pages.Count)
                {
                    var p = Book.Pages[i];
                    var secondary = !p.IgnoreAuthor && !string.IsNullOrWhiteSpace(p.AuthorName)
                        ? $"- {p.AuthorName}"
                        : p.Loaded && string.IsNullOrWhiteSpace(p.Text) ? "(blank)" : string.Empty;
                    entries.Add(new DropdownEntry($"Page {i + 1}", secondary, i, i == Book.CurrentPageIndex));
                }
                else
                    entries.Add(new DropdownEntry($"Page {i + 1}", "(blank)", i, false));
            }
            if (entries.Count == 0)
                entries.Add(new DropdownEntry("Page 1", "(blank)", 0, true));

            OpenDropdown(new ActiveDropdownState
            {
                Anchor = bookPageMenuEl,
                Entries = entries,
                OnSelected = JumpToBookPage,
                RowHeight = 18,
                MaxVisibleRows = 8,
                RowBgTextureId = 0x06001276u,
                BgColor = new UiColor(204, 184, 140, 250),
                HoverBgColor = new UiColor(172, 146, 98, 250),
                BorderColor = new UiColor(84, 64, 38, 255),
                TextColor = new UiColor(30, 22, 14, 255),
                OutlineColor = null,
                FontId = bookPageNumEl?.FontId is > 0 ? bookPageNumEl.FontId : DefaultFontId
            });
        }

        public void ToggleVendorCategoryDropdown()
        {
            if (vendorCategoryMenuEl == null || !Vendor.IsOpen)
                return;

            if (activeDropdown != null && ReferenceEquals(activeDropdown.Anchor, vendorCategoryMenuEl))
            {
                CloseDropdown();
                return;
            }

            var filters = Vendor.GetAvailableCategoryFilters();
            var entries = new List<DropdownEntry>(filters.Count);
            for (var i = 0; i < filters.Count; i++)
                entries.Add(new DropdownEntry(filters[i].Name, string.Empty, i, filters[i].Mask == Vendor.ActiveCategoryMask));

            OpenDropdown(new ActiveDropdownState
            {
                Anchor = vendorCategoryMenuEl,
                Entries = entries,
                OnSelected = idx =>
                {
                    if (idx < 0 || idx >= filters.Count)
                        return;
                    Vendor.SetCategoryFilter(filters[idx].Mask, filters[idx].Name);
                    vendorStockScroll = 0;
                    var remaining = Vendor.GetFilteredStockItems();
                    if (Vendor.SelectedStockIndex >= 0 && !remaining.Exists(r => r.StockIndex == Vendor.SelectedStockIndex))
                        Vendor.SelectedStockIndex = remaining.Count > 0 ? remaining[0].StockIndex : -1;
                },
                RowHeight = 18,
                MaxVisibleRows = 6,
                RowBgTextureId = 0x060012B3u,
                RowSelectedBgTextureId = 0x060012B4u,
                BgColor = new UiColor(20, 42, 22, 245),
                HoverBgColor = new UiColor(44, 88, 48, 245),
                BorderColor = new UiColor(156, 138, 86, 255),
                TextColor = UiColor.White,
                OutlineColor = UiColor.Black,
                FontId = vendorCategoryLabelEl?.FontId is > 0 ? vendorCategoryLabelEl.FontId : DefaultFontId
            });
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
            var anchor = dropdown.Anchor.Bounds;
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

        private static bool TryHitTradeListItem(UiElement listEl, IReadOnlyList<HudItemEntry> items, int x, int y, out HudItemEntry hit)
        {
            hit = null;
            if (listEl == null || !listEl.Visible || !listEl.Bounds.Contains(x, y) || items == null || items.Count == 0)
                return false;

            if (listEl.Children.Count > 0)
            {
                for (var i = 0; i < listEl.Children.Count && i < items.Count; i++)
                    if (listEl.Children[i].Visible && listEl.Children[i].Bounds.Contains(x, y))
                    {
                        hit = items[i];
                        return true;
                    }
                return false;
            }

            var idx = (x - listEl.Bounds.X) / 34;
            if (idx >= 0 && idx < items.Count)
            {
                hit = items[idx];
                return true;
            }
            return false;
        }

        private static bool HitSlotOrRect(UiElement slot, UiRect fallbackRect, int x, int y, out UiRect rect)
        {
            if (slot != null)
            {
                rect = slot.Bounds;
                return slot.Visible && rect.Contains(x, y);
            }
            rect = fallbackRect;
            return !rect.IsEmpty && rect.Contains(x, y);
        }

        public bool CommitBookPageIfDirty()
        {
            if (!Book.IsOpen || !Book.CanEditCurrentPage)
                return false;

            var page = Book.CurrentPage;
            var text = Book.EditText ?? string.Empty;
            if (!Book.Dirty)
            {
                // Retail gmBookUI::CloseCurPage deletes untouched newly-added blank pages authored by the player.
                if (Book.IsCurrentPageNewlyAddedBlank && string.IsNullOrWhiteSpace(text) && page.AuthorId == Book.PlayerId)
                {
                    Book.IsCurrentPageNewlyAddedBlank = false;
                    BookPageDeleteRequested?.Invoke(Book.BookId, Book.CurrentPageIndex);
                    return true;
                }
                return false;
            }

            Book.Dirty = false;
            Book.IsCurrentPageNewlyAddedBlank = false;
            page.Text = text;
            if (string.IsNullOrWhiteSpace(text) && page.AuthorId == Book.PlayerId)
            {
                BookPageDeleteRequested?.Invoke(Book.BookId, Book.CurrentPageIndex);
                return true;
            }

            BookPageModifyRequested?.Invoke(Book.BookId, Book.CurrentPageIndex, text);
            return false;
        }

        public void SelectVendorTab(int tabIndex)
        {
            CloseDropdown();
            Vendor.ActiveTab = Math.Clamp(tabIndex, 0, 2);
        }

        public void CloseVendor(bool confirmIfBasketsNonEmpty = true)
        {
            if (!Vendor.IsOpen)
                return;

            CloseDropdown();
            if (confirmIfBasketsNonEmpty && (Vendor.BuyBasket.Count > 0 || Vendor.SellBasket.Count > 0))
            {
                ShowLocalConfirmation("You still have items in your buy/sell lists. Leave this vendor?", accepted =>
                {
                    if (accepted)
                        CloseVendor(confirmIfBasketsNonEmpty: false);
                });
                return;
            }

            Vendor.Close();
            lastVendorId = 0;
            VendorClosed?.Invoke();
        }

        private void CommitInscriptionIfChanged()
        {
            if (CurrentExamine == null || !CurrentExamine.CanEditInscription || CurrentExamine.ObjectId == 0)
                return;

            var original = CurrentExamine.Inscription ?? string.Empty;
            var edited = inscriptionEditText ?? string.Empty;
            if (string.Equals(original, edited, StringComparison.Ordinal))
                return;
            if (string.IsNullOrEmpty(edited) && string.IsNullOrEmpty(CurrentExamine.ScribeName))
                return;

            CurrentExamine.Inscription = edited;
            CurrentExamine.ScribeName = string.IsNullOrEmpty(edited) ? null : CharacterName;
            InscriptionSubmitted?.Invoke(CurrentExamine.ObjectId, edited);
        }

        public void FocusStackSplitEntry()
        {
            if (SelectedItemStackCount < 2)
                return;

            BlurTextInputs(keepStackSplit: true);
            stackSplitEditText = Math.Clamp(SelectedStackSplitAmount, 1, SelectedItemStackCount).ToString();
            stackSplitReplaceOnType = true;
            StackSplitFocused = true;
        }

        private void CommitStackSplitIfEditing()
        {
            if (!StackSplitFocused)
                return;

            StackSplitFocused = false;
            stackSplitReplaceOnType = false;
            if (SelectedItemStackCount < 2)
                return;

            if (int.TryParse(stackSplitEditText, out var parsed) && parsed >= 1)
                SelectedStackSplitAmount = Math.Clamp(parsed, 1, SelectedItemStackCount);
        }

        private void BlurTextInputs(bool keepChat = false, bool keepInscription = false, bool keepBook = false, bool keepStackSplit = false, bool keepSocial = false, bool keepJournal = false)
        {
            if (!keepChat)
                ChatFocused = false;
            if (!keepInscription && InscriptionFocused)
            {
                CommitInscriptionIfChanged();
                InscriptionFocused = false;
            }
            if (!keepBook && BookEditFocused)
            {
                CommitBookPageIfDirty();
                BookEditFocused = false;
            }
            if (!keepStackSplit && StackSplitFocused)
                CommitStackSplitIfEditing();
            if (!keepSocial)
                socialFocusedInput = 0;
            if (!keepJournal && journalFocusedInput != 0)
            {
                journalFocusedInput = 0;
                if (Journal.Dirty)
                    JournalChanged?.Invoke();
            }
        }

        private void BindVendorElements(UiElement page)
        {
            vendorTabItemsBtn = page.FindById(VendorTabItemsId);
            vendorTabBuyingBtn = page.FindById(VendorTabBuyingId);
            vendorTabSellingBtn = page.FindById(VendorTabSellingId);
            vendorPageItems = page.FindById(VendorPageItemsId);
            vendorPageBuying = page.FindById(VendorPageBuyingId);
            vendorPageSelling = page.FindById(VendorPageSellingId);

            if (vendorTabItemsBtn != null)
                vendorTabItemsBtn.Clicked = _ => SelectVendorTab(0);
            if (vendorTabBuyingBtn != null)
                vendorTabBuyingBtn.Clicked = _ => SelectVendorTab(1);
            if (vendorTabSellingBtn != null)
                vendorTabSellingBtn.Clicked = _ => SelectVendorTab(2);

            vendorStockListEl = page.FindById(VendorStockListId);
            if (vendorStockListEl != null)
            {
                vendorStockListEl.ClipChildren = true;
                if (vendorStockListEl.Children.Count == 0)
                    vendorStockListEl.CustomDraw = DrawVendorStockListFallback;
                vendorStockListEl.Scrolled = (_, delta) => ScrollVendorStock(delta);
            }
            vendorStockScrollEl = page.FindById(VendorStockScrollId);
            BindHorizScrollbarArrows(vendorStockScrollEl, () => ScrollVendorStock(1), () => ScrollVendorStock(-1));

            vendorCategoryMenuEl = page.FindById(VendorCategoryMenuId);
            vendorCategoryLabelEl = vendorCategoryMenuEl?.FindById(VendorCategoryDisplayId);
            if (vendorCategoryMenuEl != null)
                vendorCategoryMenuEl.Clicked = _ => ToggleVendorCategoryDropdown();

            vendorSelectedNameEl = page.FindById(VendorSelectedNameId);
            vendorSelectedCostEl = page.FindById(VendorSelectedCostId);
            vendorBuyNowBtn = page.FindById(VendorBuyNowBtnId);
            if (vendorBuyNowBtn != null)
                vendorBuyNowBtn.Clicked = _ => ExecuteVendorBuySelectedStock();
            vendorAddToBuyBtn = page.FindById(VendorAddToBuyBtnId);
            if (vendorAddToBuyBtn != null)
                vendorAddToBuyBtn.Clicked = _ => AddSelectedStockToBuyBasket();

            vendorBuyListEl = page.FindById(VendorBuyListId);
            if (vendorBuyListEl != null)
            {
                vendorBuyListEl.ClipChildren = true;
                if (vendorBuyListEl.Children.Count == 0)
                    vendorBuyListEl.CustomDraw = DrawVendorBuyListFallback;
                vendorBuyListEl.Scrolled = (_, delta) => ScrollVendorBuy(delta);
            }
            vendorBuyScrollEl = page.FindById(VendorBuyScrollId);
            BindHorizScrollbarArrows(vendorBuyScrollEl, () => ScrollVendorBuy(1), () => ScrollVendorBuy(-1));
            vendorBuyTotalEl = page.FindById(VendorBuyTotalId);
            vendorBuyPurseEl = page.FindById(VendorBuyPurseId);

            vendorBuyItemBtn = BindClick(page, VendorBuyItemBtnId, ExecuteVendorBuySelectedBasketItem);
            vendorBuyAllBtn = BindClick(page, VendorBuyAllBtnId, ExecuteVendorBuyAll);
            vendorBuyClearItemBtn = BindClick(page, VendorBuyClearItemBtnId, ClearSelectedBuyBasketItem);
            vendorBuyClearListBtn = BindClick(page, VendorBuyClearListBtnId, () =>
            {
                Vendor.BuyBasket.Clear();
                Vendor.SelectedBuyIndex = -1;
            });

            vendorSellListEl = page.FindById(VendorSellListId);
            if (vendorSellListEl != null)
            {
                vendorSellListEl.ClipChildren = true;
                if (vendorSellListEl.Children.Count == 0)
                    vendorSellListEl.CustomDraw = DrawVendorSellListFallback;
                vendorSellListEl.Scrolled = (_, delta) => ScrollVendorSell(delta);
            }
            vendorSellScrollEl = page.FindById(VendorSellScrollId);
            BindHorizScrollbarArrows(vendorSellScrollEl, () => ScrollVendorSell(1), () => ScrollVendorSell(-1));
            vendorSellTotalEl = page.FindById(VendorSellTotalId);
            vendorSellPurseEl = page.FindById(VendorSellPurseId);

            vendorSellItemBtn = BindClick(page, VendorSellItemBtnId, ExecuteVendorSellSelectedBasketItem);
            vendorSellAllBtn = BindClick(page, VendorSellAllBtnId, ExecuteVendorSellAll);
            vendorSellClearItemBtn = BindClick(page, VendorSellClearItemBtnId, ClearSelectedSellBasketItem);
            vendorSellClearListBtn = BindClick(page, VendorSellClearListBtnId, () =>
            {
                Vendor.SellBasket.Clear();
                Vendor.SelectedSellIndex = -1;
            });
            BindClick(page, VendorCloseBtnId, () => CloseVendor(confirmIfBasketsNonEmpty: true));
        }

        private static void BindHorizScrollbarArrows(UiElement scrollEl, Action scrollLeft, Action scrollRight)
        {
            if (scrollEl == null)
                return;

            var decId = scrollEl.ScrollbarDecButtonId != 0 ? scrollEl.ScrollbarDecButtonId : HorizScrollLeftBtnId;
            var incId = scrollEl.ScrollbarIncButtonId != 0 ? scrollEl.ScrollbarIncButtonId : HorizScrollRightBtnId;
            var leftBtn = scrollEl.FindById(decId);
            if (leftBtn != null)
                leftBtn.Clicked = _ => scrollLeft();
            var rightBtn = scrollEl.FindById(incId);
            if (rightBtn != null)
                rightBtn.Clicked = _ => scrollRight();
        }

        private void ScrollVendorStock(int delta)
        {
            var count = Vendor.GetFilteredStockItems().Count;
            var visible = vendorStockListEl != null && vendorStockListEl.Children.Count > 0 ? vendorStockListEl.Children.Count : 1;
            vendorStockScroll = Math.Clamp(vendorStockScroll - delta, 0, Math.Max(0, count - visible));
        }

        private void ScrollVendorBuy(int delta)
        {
            var visible = vendorBuyListEl != null && vendorBuyListEl.Children.Count > 0 ? vendorBuyListEl.Children.Count : 1;
            vendorBuyScroll = Math.Clamp(vendorBuyScroll - delta, 0, Math.Max(0, Vendor.BuyBasket.Count - visible));
        }

        private void ScrollVendorSell(int delta)
        {
            var visible = vendorSellListEl != null && vendorSellListEl.Children.Count > 0 ? vendorSellListEl.Children.Count : 1;
            vendorSellScroll = Math.Clamp(vendorSellScroll - delta, 0, Math.Max(0, Vendor.SellBasket.Count - visible));
        }

        private void BindTradeElements(UiElement trade)
        {
            tradePartnerListEl = trade.FindById(TradePartnerListId);
            if (tradePartnerListEl != null && tradePartnerListEl.Children.Count == 0)
                tradePartnerListEl.CustomDraw = (el, list, clip) => DrawItemStrip(Trade.PartnerItems, el, list, clip);
            tradeSelfListEl = trade.FindById(TradeSelfListId);
            if (tradeSelfListEl != null && tradeSelfListEl.Children.Count == 0)
                tradeSelfListEl.CustomDraw = (el, list, clip) => DrawItemStrip(Trade.SelfItems, el, list, clip);

            var acceptBtn = trade.FindById(TradeAcceptButtonId);
            if (acceptBtn != null)
                acceptBtn.Clicked = _ =>
                {
                    if (Trade.TradeButtonState == UiElement.StateDisabled)
                        return;
                    if (TradeAcceptToggled != null)
                        TradeAcceptToggled(!Trade.SelfAccepted);
                    else
                        Trade.SelfAccepted = !Trade.SelfAccepted;
                };
            var clearBtn = trade.FindById(TradeClearAllId);
            if (clearBtn != null)
                clearBtn.Clicked = _ =>
                {
                    if (TradeResetRequested != null)
                        TradeResetRequested();
                    else
                        Trade.Reset();
                };
            var closeBtn = trade.FindById(TradeCloseId);
            if (closeBtn != null)
                closeBtn.Clicked = _ =>
                {
                    if (TradeCloseRequested != null)
                        TradeCloseRequested();
                    else
                        Trade.Visible = false;
                };
        }

        private static UiElement BindClick(UiElement parent, uint elementId, Action action)
        {
            var el = parent.FindById(elementId);
            if (el != null)
                el.Clicked = _ => action();
            return el;
        }

        private void ExecuteVendorBuySelectedStock()
        {
            if (!Vendor.IsOpen || Vendor.SelectedStockIndex < 0 || Vendor.SelectedStockIndex >= Vendor.StockItems.Count)
                return;
            var stock = Vendor.StockItems[Vendor.SelectedStockIndex];
            var qty = stock.ObjectId == selectedItemObjectId && SelectedStackSplitAmount > 0
                ? SelectedStackSplitAmount
                : Math.Max(1, stock.StackSize);
            qty = Math.Clamp(qty, 1, 5000);
            if (stock.StockAmount > 0)
                qty = Math.Min(qty, stock.StockAmount);

            var cost = VendorState.ComputeVendorBuyPrice(Vendor.BuyRate, stock.UnitValue, qty, stock.IsTradeNote);
            if (Vendor.CurrencyClassId == 0 && cost > Vendor.PlayerPyreals)
            {
                AddChatMessage("You don't have enough money.", ChatManager.GetChannelColor(ChatMessageType.Combat), ChatMessageType.System);
                return;
            }

            VendorBuyRequested?.Invoke(Vendor.VendorId, new[] { (stock.ObjectId, qty) });
        }

        private void AddSelectedStockToBuyBasket()
        {
            if (!Vendor.IsOpen || Vendor.SelectedStockIndex < 0 || Vendor.SelectedStockIndex >= Vendor.StockItems.Count)
                return;
            var stock = Vendor.StockItems[Vendor.SelectedStockIndex];
            var addQty = stock.ObjectId == selectedItemObjectId && SelectedStackSplitAmount > 0
                ? SelectedStackSplitAmount
                : Math.Max(1, stock.StackSize);
            var cap = stock.StockAmount > 0 ? Math.Min(5000, stock.StockAmount) : 5000;
            var existing = Vendor.BuyBasket.Find(b => b.ObjectId == stock.ObjectId);
            if (existing != null)
                existing.Count = Math.Min(cap, existing.Count + addQty);
            else
                Vendor.BuyBasket.Add(new VendorBasketEntry
                {
                    ObjectId = stock.ObjectId,
                    Name = stock.Name,
                    Icon = stock.Icon,
                    UnitValue = stock.UnitValue,
                    Count = Math.Clamp(addQty, 1, cap),
                    MaxCount = cap,
                    IsTradeNote = stock.IsTradeNote
                });
        }

        private void ExecuteVendorBuySelectedBasketItem()
        {
            if (!Vendor.IsOpen || Vendor.SelectedBuyIndex < 0 || Vendor.SelectedBuyIndex >= Vendor.BuyBasket.Count)
                return;
            var item = Vendor.BuyBasket[Vendor.SelectedBuyIndex];
            var cost = VendorState.ComputeVendorBuyPrice(Vendor.BuyRate, item.UnitValue, item.Count, item.IsTradeNote);
            if (Vendor.CurrencyClassId == 0 && cost > Vendor.PlayerPyreals)
            {
                AddChatMessage("You don't have enough money.", ChatManager.GetChannelColor(ChatMessageType.Combat), ChatMessageType.System);
                return;
            }
            Vendor.BuyBasket.RemoveAt(Vendor.SelectedBuyIndex);
            Vendor.SelectedBuyIndex = Math.Min(Vendor.SelectedBuyIndex, Vendor.BuyBasket.Count - 1);
            VendorBuyRequested?.Invoke(Vendor.VendorId, new[] { (item.ObjectId, item.Count) });
        }

        private void ExecuteVendorBuyAll()
        {
            if (!Vendor.IsOpen || Vendor.BuyBasket.Count == 0)
                return;
            if (Vendor.CurrencyClassId == 0 && Vendor.GetBuyBasketTotal() > Vendor.PlayerPyreals)
            {
                AddChatMessage("You don't have enough money.", ChatManager.GetChannelColor(ChatMessageType.Combat), ChatMessageType.System);
                return;
            }
            var batch = new List<(uint, int)>(Vendor.BuyBasket.Count);
            foreach (var item in Vendor.BuyBasket)
                batch.Add((item.ObjectId, item.Count));
            Vendor.BuyBasket.Clear();
            Vendor.SelectedBuyIndex = -1;
            VendorBuyRequested?.Invoke(Vendor.VendorId, batch);
        }

        private void ClearSelectedBuyBasketItem()
        {
            if (Vendor.SelectedBuyIndex >= 0 && Vendor.SelectedBuyIndex < Vendor.BuyBasket.Count)
            {
                Vendor.BuyBasket.RemoveAt(Vendor.SelectedBuyIndex);
                Vendor.SelectedBuyIndex = Math.Min(Vendor.SelectedBuyIndex, Vendor.BuyBasket.Count - 1);
            }
        }

        private void ExecuteVendorSellSelectedBasketItem()
        {
            if (!Vendor.IsOpen || Vendor.SelectedSellIndex < 0 || Vendor.SelectedSellIndex >= Vendor.SellBasket.Count)
                return;
            var item = Vendor.SellBasket[Vendor.SelectedSellIndex];
            Vendor.SellBasket.RemoveAt(Vendor.SelectedSellIndex);
            Vendor.SelectedSellIndex = Math.Min(Vendor.SelectedSellIndex, Vendor.SellBasket.Count - 1);
            VendorSellRequested?.Invoke(Vendor.VendorId, new[] { (item.ObjectId, item.Count) });
        }

        private void ExecuteVendorSellAll()
        {
            if (!Vendor.IsOpen || Vendor.SellBasket.Count == 0)
                return;
            var batch = new List<(uint, int)>(Vendor.SellBasket.Count);
            foreach (var item in Vendor.SellBasket)
                batch.Add((item.ObjectId, item.Count));
            Vendor.SellBasket.Clear();
            Vendor.SelectedSellIndex = -1;
            VendorSellRequested?.Invoke(Vendor.VendorId, batch);
        }

        private void ClearSelectedSellBasketItem()
        {
            if (Vendor.SelectedSellIndex >= 0 && Vendor.SelectedSellIndex < Vendor.SellBasket.Count)
            {
                Vendor.SellBasket.RemoveAt(Vendor.SelectedSellIndex);
                Vendor.SelectedSellIndex = Math.Min(Vendor.SelectedSellIndex, Vendor.SellBasket.Count - 1);
            }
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
            }

            var initialIdx = pairs.FindIndex(p => p.DefaultOpen);
            ShowSubTab(initialIdx >= 0 ? initialIdx : 0);
            for (var i = 0; i < pairs.Count; i++)
            {
                var tabIdx = i;
                pairs[i].Tab.Clicked = _ => ShowSubTab(tabIdx);
            }
        }

        public void AddChatMessage(string text, UiColor? color = null, ChatMessageType type = ChatMessageType.Broadcast, string senderName = null)
        {
            if (string.IsNullOrEmpty(text))
                return;

            if ((int)type == ChatManager.TransientNoticeChannel)
            {
                var (clean, _) = ChatManager.ParseMarkup(text);
                // Retail EoR 11.6096 gmSpewBoxUI::Update forces spew-box text to opaque yellow (255, 255, 0, 255).
                AddScreenNotice(clean, new UiColor(255, 255, 0, 255));
                return;
            }

            Chat.AddMessage(text, type, color, senderName);
            chatLinesCompat.Clear();
            foreach (var entry in Chat.Tabs[0].Lines)
                chatLinesCompat.Add((entry.Text, entry.Color));
        }

        public void ToggleChatMaximize()
        {
            if (chatPanel == null)
                return;

            const int ExpandedHeight = 260;
            if (!chatMaximized)
            {
                chatSavedY = chatPanel.AuthoredY;
                chatSavedHeight = chatPanel.AuthoredHeight;
                chatMaximized = true;
                var newH = Math.Max(ExpandedHeight, chatSavedHeight);
                var deltaH = newH - chatSavedHeight;
                chatPanel.ResizeAuthored(chatPanel.AuthoredWidth, newH);

                // Retail gmMainChatUI::OnMaximizeButton grows down only when in upper half with room; otherwise shifts up clamped to viewport.
                var growDown = chatPanel.Bounds.Y + newH < viewportHeight && chatPanel.Bounds.Y < viewportHeight / 2;
                if (!growDown)
                    chatPanel.AuthoredY = Math.Max(0, chatSavedY - deltaH);
            }
            else
            {
                chatMaximized = false;
                var restoreH = chatSavedHeight > 0 ? chatSavedHeight : 100;
                chatPanel.ResizeAuthored(chatPanel.AuthoredWidth, restoreH);
                chatPanel.AuthoredY = chatSavedY;
            }

            if (chatMaximizeBtn != null)
            {
                var state = chatMaximized ? ChatMaximizeStateExpanded : ChatMaximizeStateRestored;
                if (chatMaximizeBtn.HasState(state))
                    chatMaximizeBtn.SetState(state);
            }
            Layout(viewportWidth, viewportHeight);
        }

        public bool HandleChatKey(ChatEditKey key)
        {
            if (HasActiveConfirmation)
            {
                if (key == ChatEditKey.Enter)
                    RespondToConfirmation(true);
                else if (key == ChatEditKey.Escape)
                    RespondToConfirmation(false);
                return true;
            }

            if (HasOpenDropdown)
            {
                if (key == ChatEditKey.Escape)
                {
                    CloseDropdown();
                    return true;
                }
                if (key == ChatEditKey.Up || key == ChatEditKey.Down)
                {
                    var count = activeDropdown.Entries.Count;
                    if (count > 0)
                    {
                        var cur = activeDropdown.HoveredIndex >= 0
                            ? activeDropdown.HoveredIndex
                            : activeDropdown.Entries.FindIndex(e => e.Selected);
                        var delta = key == ChatEditKey.Up ? -1 : 1;
                        var next = cur < 0 ? (delta > 0 ? 0 : count - 1) : ((cur + delta) % count + count) % count;
                        activeDropdown.HoveredIndex = next;
                        if (next < activeDropdown.ScrollOffset)
                            activeDropdown.ScrollOffset = next;
                        else if (next >= activeDropdown.ScrollOffset + activeDropdown.MaxVisibleRows)
                            activeDropdown.ScrollOffset = next - activeDropdown.MaxVisibleRows + 1;
                    }
                    return true;
                }
                if (key == ChatEditKey.Enter)
                {
                    var idx = activeDropdown.HoveredIndex >= 0
                        ? activeDropdown.HoveredIndex
                        : activeDropdown.Entries.FindIndex(e => e.Selected);
                    if (idx >= 0 && idx < activeDropdown.Entries.Count)
                    {
                        var value = activeDropdown.Entries[idx].Tag;
                        var cb = activeDropdown.OnSelected;
                        CloseDropdown();
                        cb?.Invoke(value);
                    }
                    else
                        CloseDropdown();
                    return true;
                }
            }

            if (Barber.IsOpen && key == ChatEditKey.Escape)
            {
                CloseBarberModal(notifyCancelled: true);
                return true;
            }

            if (socialFocusedInput != 0)
            {
                if (key == ChatEditKey.Enter)
                    HandleSocialInputChar('\r');
                else if (key == ChatEditKey.Escape)
                    HandleSocialInputChar('\x1B');
                else if (key == ChatEditKey.Backspace)
                    HandleSocialInputChar('\b');
                return true;
            }

            if (journalFocusedInput != 0)
            {
                if (key == ChatEditKey.Enter)
                    HandleJournalInputChar('\r');
                else if (key == ChatEditKey.Escape)
                    HandleJournalInputChar('\x1B');
                else if (key == ChatEditKey.Backspace)
                    HandleJournalInputChar('\b');
                return true;
            }

            if (StackSplitFocused)
            {
                if (key == ChatEditKey.Enter)
                    CommitStackSplitIfEditing();
                else if (key == ChatEditKey.Escape)
                {
                    StackSplitFocused = false;
                    stackSplitReplaceOnType = false;
                }
                else if (key == ChatEditKey.Backspace)
                {
                    if (stackSplitReplaceOnType)
                    {
                        stackSplitEditText = string.Empty;
                        stackSplitReplaceOnType = false;
                    }
                    else if (stackSplitEditText.Length > 0)
                        stackSplitEditText = stackSplitEditText.Substring(0, stackSplitEditText.Length - 1);
                }
                return true;
            }

            if (InscriptionFocused)
            {
                if (key == ChatEditKey.Enter)
                {
                    CommitInscriptionIfChanged();
                    InscriptionFocused = false;
                }
                else if (key == ChatEditKey.Escape)
                {
                    inscriptionEditText = CurrentExamine?.Inscription ?? string.Empty;
                    InscriptionFocused = false;
                }
                else if (key == ChatEditKey.Backspace && inscriptionEditText.Length > 0)
                    inscriptionEditText = inscriptionEditText.Substring(0, inscriptionEditText.Length - 1);
                return true;
            }

            if (BookEditFocused && Book.IsOpen && Book.CanEditCurrentPage)
            {
                if (key == ChatEditKey.Escape)
                {
                    CommitBookPageIfDirty();
                    BookEditFocused = false;
                }
                else if (key == ChatEditKey.Enter && Book.EditText.Length < Book.MaxCharactersPerPage)
                {
                    Book.EditText += '\n';
                    Book.Dirty = true;
                }
                else if (key == ChatEditKey.Backspace && Book.EditText.Length > 0)
                {
                    Book.EditText = Book.EditText.Substring(0, Book.EditText.Length - 1);
                    Book.Dirty = true;
                }
                return true;
            }

            if (!ChatFocused)
                return false;

            switch (key)
            {
                case ChatEditKey.Enter:
                    SubmitCurrentChatInput();
                    return true;
                case ChatEditKey.Escape:
                    ChatFocused = false;
                    return true;
                case ChatEditKey.Backspace:
                    Chat.Backspace();
                    return true;
                case ChatEditKey.Delete:
                    Chat.Delete();
                    return true;
                case ChatEditKey.Left:
                    Chat.MoveLeft();
                    return true;
                case ChatEditKey.Right:
                    Chat.MoveRight();
                    return true;
                case ChatEditKey.Home:
                    Chat.MoveHome();
                    return true;
                case ChatEditKey.End:
                    Chat.MoveEnd();
                    return true;
                case ChatEditKey.Up:
                    Chat.HistoryUp();
                    return true;
                case ChatEditKey.Down:
                    Chat.HistoryDown();
                    return true;
                default:
                    return false;
            }
        }

        private void SubmitCurrentChatInput()
        {
            var submitted = Chat.Submit();
            ChatFocused = StayInChatMode;
            if (!string.IsNullOrWhiteSpace(submitted))
            {
                if (LocalEchoSubmittedChat)
                    AddChatMessage("> " + submitted, ChatManager.GetChannelColor(ChatMessageType.OutgoingTell), ChatMessageType.OutgoingTell);
                ChatSubmitted?.Invoke(submitted);
            }
        }

        public void SetRadarBlips(IEnumerable<RadarBlip> blips)
        {
            radarBlips.Clear();
            radarBlips.AddRange(blips);
        }

        public void SetPanelRows(IEnumerable<string> rows)
        {
            panelRows.Clear();
            panelRows.AddRange(rows);
        }

        public void SetInventoryItems(IEnumerable<HudItemEntry> items)
        {
            inventoryItems.Clear();
            inventoryItems.AddRange(items);
            invScrollRow = ClampGridScrollRow(invScrollRow, GetActiveInventoryItems().Count, invItemGridEl);
        }

        public void SetInventoryContents(
            uint mainPackId,
            IEnumerable<HudItemEntry> mainItems,
            IEnumerable<HudItemEntry> packs,
            IReadOnlyDictionary<uint, IReadOnlyList<HudItemEntry>> packContents)
        {
            MainPackId = mainPackId;
            inventoryItems.Clear();
            if (mainItems != null)
                inventoryItems.AddRange(mainItems);

            sidePacks.Clear();
            if (packs != null)
                sidePacks.AddRange(packs);

            sidePackContents.Clear();
            if (packContents != null)
                foreach (var (packId, list) in packContents)
                    sidePackContents[packId] = new List<HudItemEntry>(list);

            if (ActiveInventoryContainerId != 0 && ActiveInventoryContainerId != MainPackId && !sidePackContents.ContainsKey(ActiveInventoryContainerId))
                ActiveInventoryContainerId = MainPackId;

            invScrollRow = ClampGridScrollRow(invScrollRow, GetActiveInventoryItems().Count, invItemGridEl);
        }

        public void SelectInventoryContainer(uint containerId)
        {
            if (containerId == 0 || containerId == MainPackId)
                ActiveInventoryContainerId = MainPackId;
            else if (sidePackContents.ContainsKey(containerId) || sidePacks.Exists(p => p.ObjectId == containerId))
                ActiveInventoryContainerId = containerId;
            else
                return;

            invScrollRow = 0;
        }

        public void SetEquippedItems(IEnumerable<HudItemEntry> items)
        {
            equippedItems.Clear();
            equippedItemList.Clear();
            foreach (var item in items)
                if (item != null && item.EquipSlot != EquipMask.None)
                {
                    equippedItemList.Add(item);
                    equippedItems[item.EquipSlot] = item;
                }
        }

        public void SetGroundContainer(
            uint rootContainerId,
            HudItemEntry rootItem,
            uint activeContainerId,
            IEnumerable<HudItemEntry> subContainers,
            IEnumerable<HudItemEntry> items)
        {
            var changedContainer = GroundContainer.RootContainerId != rootContainerId || GroundContainer.ActiveContainerId != activeContainerId;
            GroundContainer.RootContainerId = rootContainerId;
            GroundContainer.RootContainer = rootItem;
            GroundContainer.ActiveContainerId = activeContainerId != 0 ? activeContainerId : rootContainerId;
            GroundContainer.SubContainers.Clear();
            if (subContainers != null)
                GroundContainer.SubContainers.AddRange(subContainers);
            GroundContainer.Items.Clear();
            if (items != null)
                GroundContainer.Items.AddRange(items);
            if (changedContainer)
                groundScrollRow = 0;
            else
                groundScrollRow = ClampGridScrollRow(groundScrollRow, GroundContainer.Items.Count, groundItemsEl);
        }

        public void CloseGroundContainer(bool notify = false)
        {
            var closedId = GroundContainer.RootContainerId;
            GroundContainer.Clear();
            groundScrollRow = 0;
            if (envPanel != null)
                envPanel.Visible = false;
            if (notify && closedId != 0)
                GroundContainerClosed?.Invoke(closedId);
        }

        public void SetToolbarShortcuts(IEnumerable<HudShortcutEntry> shortcuts)
        {
            Array.Clear(toolbarShortcuts);
            if (shortcuts == null)
                return;

            foreach (var entry in shortcuts)
                if (entry != null && entry.SlotIndex >= 0 && entry.SlotIndex < toolbarShortcuts.Length)
                    toolbarShortcuts[entry.SlotIndex] = entry;
        }

        public void ActivateShortcut(int slotIndex)
        {
            if (slotIndex < 0 || slotIndex >= toolbarShortcuts.Length)
                return;
            if (toolbarShortcuts[slotIndex] != null)
                ShortcutActivated?.Invoke(slotIndex);
        }

        public void SetSelectedItemDetails(uint objectId, int stackCount, float? manaFraction = null, bool updateManaFraction = true)
        {
            var changedItem = selectedItemObjectId != objectId;
            var clampedCount = Math.Max(0, stackCount);
            var changedStack = SelectedItemStackCount != clampedCount;
            selectedItemObjectId = objectId;
            SelectedItemStackCount = clampedCount;
            if (updateManaFraction || changedItem)
                TargetItemManaFraction = manaFraction;
            if (SelectedItemStackCount < 2)
            {
                SelectedStackSplitAmount = 1;
                StackSplitFocused = false;
            }
            else if (changedItem || changedStack || SelectedStackSplitAmount < 1 || SelectedStackSplitAmount > SelectedItemStackCount)
            {
                SelectedStackSplitAmount = SelectedItemStackCount;
                if (changedItem)
                    StackSplitFocused = false;
            }
        }

        public void BeginWorldItemDrag(HudItemEntry item, int splitAmount = 0)
        {
            if (item == null || HasActiveConfirmation)
                return;

            useTargetState = null;
            pendingSpellDrag = null;
            activeSpellDrag = null;
            pendingItemDrag = null;
            activeItemDrag = new HudItemDragPayload(
                item,
                HudItemDragSource.World,
                item.ContainerId,
                -1,
                EquipMask.None,
                splitAmount > 0 ? splitAmount : item.StackCount);
        }

        public void BeginUseTargetMode(uint sourceObjectId, string sourceName, ItemIconSpec sourceIcon)
        {
            pendingItemDrag = null;
            activeItemDrag = null;
            useTargetState = new HudUseTargetState(sourceObjectId, sourceName ?? "Item", sourceIcon);
        }

        public void CancelUseTargetMode()
        {
            useTargetState = null;
        }

        public void CancelItemDrag()
        {
            pendingItemDrag = null;
            activeItemDrag = null;
            pendingSpellDrag = null;
            activeSpellDrag = null;
            draggingStackSlider = false;
        }

        public void SetShowPaperdollBodySlots(bool show)
        {
            ShowPaperdollBodySlots = show;
            ApplyPaperdollSlotVisibility();
        }

        private void ApplyPaperdollSlotVisibility()
        {
            if (paperdollPanelEl == null)
                return;

            if (paperdollViewportEl != null)
                paperdollViewportEl.Visible = !ShowPaperdollBodySlots;
            if (paperdollDragMaskEl != null)
                paperdollDragMaskEl.Visible = !ShowPaperdollBodySlots;

            foreach (var bodySlotId in PaperdollBodySlotIds)
            {
                var slotEl = paperdollPanelEl.FindById(bodySlotId);
                if (slotEl != null)
                    slotEl.Visible = ShowPaperdollBodySlots;
            }

            for (var i = 0; i < PaperdollAetheriaSlotIds.Length; i++)
            {
                var slotEl = paperdollPanelEl.FindById(PaperdollAetheriaSlotIds[i]);
                if (slotEl != null)
                    slotEl.Visible = (AetheriaSlotsMask & (1 << i)) != 0;
            }

            if (paperdollSlotsCheckboxEl != null)
            {
                var state = ShowPaperdollBodySlots ? UiElement.StateSelected : UiElement.StateNormal;
                if (paperdollSlotsCheckboxEl.HasState(state))
                    paperdollSlotsCheckboxEl.SetState(state);
            }
        }

        public IReadOnlyList<HudItemEntry> GetActiveInventoryItems()
        {
            if (ActiveInventoryContainerId != 0 && ActiveInventoryContainerId != MainPackId && sidePackContents.TryGetValue(ActiveInventoryContainerId, out var packItems))
                return packItems;
            return inventoryItems;
        }

        private void ScrollInventoryGrid(int delta)
        {
            var items = GetActiveInventoryItems();
            invScrollRow = ClampGridScrollRow(invScrollRow - delta, items.Count, invItemGridEl);
        }

        private void ScrollGroundGrid(int delta)
        {
            groundScrollRow = ClampGridScrollRow(groundScrollRow - delta, GroundContainer.Items.Count, groundItemsEl);
        }

        private static int GetGridColumns(UiElement grid)
        {
            if (grid == null)
                return 6;
            if (grid.ItemListColumns > 0)
                return grid.ItemListColumns;
            if (grid.Children.Count > 0 && grid.Children[0].AuthoredWidth > 0)
                return Math.Max(1, grid.AuthoredWidth / grid.Children[0].AuthoredWidth);
            return 6;
        }

        private static int ClampGridScrollRow(int row, int itemCount, UiElement grid)
        {
            if (grid == null || grid.Children.Count == 0)
                return 0;

            var cols = GetGridColumns(grid);
            var visibleRows = Math.Max(1, grid.Children.Count / cols);
            var totalRows = Math.Max(1, (itemCount + cols - 1) / cols);
            var maxScroll = Math.Max(0, totalRows - visibleRows);
            return Math.Clamp(row, 0, maxScroll);
        }

        public void SetSpellbookEntries(IEnumerable<SpellbookEntry> spells)
        {
            spellbookEntries.Clear();
            spellbookById.Clear();
            if (spells != null)
                foreach (var entry in spells)
                    if (entry != null)
                    {
                        spellbookEntries.Add(entry);
                        spellbookById[entry.SpellId & 0xFFFFu] = entry;
                    }

            if (SelectedSpellbookSpellId != 0 && !spellbookById.ContainsKey(SelectedSpellbookSpellId & 0xFFFFu))
                SelectedSpellbookSpellId = 0;
            spellbookScrollOffset = Math.Clamp(spellbookScrollOffset, 0, Math.Max(0, GetFilteredSpellbookEntries().Count - 1));
            ReconcileSpellbarSelection();
        }

        public void SetSpellBars(uint[][] bars)
        {
            for (var i = 0; i < spellBars.Length; i++)
            {
                spellBars[i].Clear();
                if (bars != null && i < bars.Length && bars[i] != null)
                    spellBars[i].AddRange(bars[i]);
            }

            spellbarScrollOffset = Math.Clamp(spellbarScrollOffset, 0, Math.Max(0, GetDrawableSpellBar(ActiveSpellBarIndex).Count - 1));
            ReconcileSpellbarSelection();
        }

        public IReadOnlyList<uint> GetSpellBar(int tabIndex) =>
            tabIndex >= 0 && tabIndex < spellBars.Length ? spellBars[tabIndex] : Array.Empty<uint>();

        public void SetSpellComponents(IEnumerable<SpellComponentEntry> components)
        {
            spellComponents.Clear();
            if (components != null)
                spellComponents.AddRange(components);
            componentScrollOffset = Math.Clamp(componentScrollOffset, 0, Math.Max(0, spellComponents.Count));
        }

        public void SetActiveEnchantments(IEnumerable<HudEnchantmentEntry> enchantments)
        {
            beneficialEnchantments.Clear();
            harmfulEnchantments.Clear();
            if (enchantments != null)
                foreach (var entry in enchantments)
                {
                    if (entry == null)
                        continue;
                    if (entry.IsBeneficial)
                        beneficialEnchantments.Add(entry);
                    else
                        harmfulEnchantments.Add(entry);
                }

            beneficialEnchantments.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
            harmfulEnchantments.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));

            if (selectedBuffSpellId != 0 && !beneficialEnchantments.Exists(e => e.SpellId == selectedBuffSpellId))
                selectedBuffSpellId = 0;
            if (selectedDebuffSpellId != 0 && !harmfulEnchantments.Exists(e => e.SpellId == selectedDebuffSpellId))
                selectedDebuffSpellId = 0;
        }

        public void SelectSpellBarTab(int tabIndex)
        {
            if (tabIndex < 0 || tabIndex >= spellBars.Length)
                return;

            ActiveSpellBarIndex = tabIndex;
            spellbarScrollOffset = 0;
            ReconcileSpellbarSelection();
        }

        public void SelectFirstSpellBarTab() => SelectSpellBarTab(0);

        public void SelectLastSpellBarTab() => SelectSpellBarTab(spellBars.Length - 1);

        public void SelectFirstSpellBarSelection()
        {
            var drawable = GetDrawableSpellBar(ActiveSpellBarIndex);
            if (CurrentEndowment.HasValue)
            {
                EndowmentSelected = true;
                return;
            }
            EndowmentSelected = false;
            SelectedSpellBarSpellId = drawable.Count > 0 ? drawable[0] : 0u;
            spellbarScrollOffset = 0;
        }

        public void SelectLastSpellBarSelection()
        {
            var drawable = GetDrawableSpellBar(ActiveSpellBarIndex);
            if (drawable.Count > 0)
            {
                EndowmentSelected = false;
                SelectedSpellBarSpellId = drawable[drawable.Count - 1];
            }
            else if (CurrentEndowment.HasValue)
                EndowmentSelected = true;
            else
                SelectedSpellBarSpellId = 0u;
        }

        public void StepSpellBarTab(int delta)
        {
            var next = (ActiveSpellBarIndex + delta) % spellBars.Length;
            if (next < 0)
                next += spellBars.Length;
            SelectSpellBarTab(next);
        }

        public void StepSpellBarSelection(int delta)
        {
            var drawable = GetDrawableSpellBar(ActiveSpellBarIndex);
            var hasEndow = CurrentEndowment.HasValue;
            if (drawable.Count == 0)
            {
                EndowmentSelected = hasEndow;
                SelectedSpellBarSpellId = 0;
                return;
            }

            // Include Endowment as slot -1 before the spellbar rows when a caster endowment is present.
            var total = drawable.Count + (hasEndow ? 1 : 0);
            var cur = EndowmentSelected && hasEndow
                ? 0
                : drawable.FindIndex(id => (id & 0xFFFFu) == (SelectedSpellBarSpellId & 0xFFFFu)) is int found && found >= 0
                    ? found + (hasEndow ? 1 : 0)
                    : -1;
            var next = cur < 0
                ? (delta >= 0 ? 0 : total - 1)
                : (cur + delta + total) % total;

            if (hasEndow && next == 0)
            {
                EndowmentSelected = true;
                return;
            }

            EndowmentSelected = false;
            var spellIdx = next - (hasEndow ? 1 : 0);
            SelectedSpellBarSpellId = drawable[spellIdx];
            if (spellIdx < spellbarScrollOffset)
                spellbarScrollOffset = spellIdx;
        }

        public void CastSelectedSpell()
        {
            if (EndowmentSelected && CurrentEndowment.HasValue)
            {
                EndowmentUseRequested?.Invoke();
                return;
            }

            var spellId = SelectedSpellBarSpellId;
            if (spellId == 0)
            {
                var drawable = GetDrawableSpellBar(ActiveSpellBarIndex);
                if (drawable.Count > 0)
                    spellId = SelectedSpellBarSpellId = drawable[0];
            }

            if (spellId != 0)
                SpellCastRequested?.Invoke(spellId);
        }

        public void CastSpellBarQuickSlot(int slotIndex)
        {
            var drawable = GetDrawableSpellBar(ActiveSpellBarIndex);
            if (slotIndex < 0 || slotIndex >= drawable.Count)
                return;

            EndowmentSelected = false;
            SelectedSpellBarSpellId = drawable[slotIndex];
            SpellCastRequested?.Invoke(SelectedSpellBarSpellId);
        }

        private void ToggleIndicatorPanel(HudPanelTab tab)
        {
            if (ShowPanelsDock && ActiveTab == tab)
                CloseDockOrRestorePrevious();
            else
            {
                if (ShowPanelsDock && !IsTransientDockTab(ActiveTab))
                    previouslyShownPanelTab = ActiveTab;
                ShowPanelsDock = true;
                SelectTab(tab);
            }
        }

        private void BindSpellbookFilterButton(UiElement panel, uint elementId, SpellBookFilterOptions bit, string tooltip)
        {
            var btn = panel.FindById(elementId);
            if (btn == null)
                return;

            if (string.IsNullOrEmpty(btn.TooltipText))
                btn.TooltipText = tooltip;
            btn.Clicked = _ =>
            {
                SpellbookFilterMask ^= bit;
                spellbookScrollOffset = 0;
                SpellbookFilterChanged?.Invoke(SpellbookFilterMask);
            };
            spellbookFilterButtons.Add((btn, bit));
        }

        private void RequestDeleteSelectedSpell()
        {
            if (SelectedSpellbookSpellId == 0 || !spellbookById.TryGetValue(SelectedSpellbookSpellId & 0xFFFFu, out var entry))
                return;

            var spellId = entry.SpellId;
            ShowLocalConfirmation($"Are you sure you want to delete {entry.Name} from your spellbook?", accepted =>
            {
                if (accepted)
                    SpellRemoveRequested?.Invoke(spellId);
            });
        }

        private void HandleEndowmentClick()
        {
            if (!CurrentEndowment.HasValue)
                return;

            var isDouble = hudElapsedSeconds - lastEndowmentClickTime <= 0.35;
            lastEndowmentClickTime = isDouble ? -10.0 : hudElapsedSeconds;
            EndowmentSelected = true;
            if (isDouble)
                EndowmentUseRequested?.Invoke();
        }

        private List<SpellbookEntry> GetFilteredSpellbookEntries()
        {
            var filtered = new List<SpellbookEntry>(spellbookEntries.Count);
            foreach (var spell in spellbookEntries)
            {
                if (SpellbookFilter != MagicSchool.None && spell.School != SpellbookFilter)
                    continue;
                if (!SpellFormulaResolver.AcceptsFilter(SpellbookFilterMask, spell.School, spell.Level))
                    continue;
                filtered.Add(spell);
            }
            return filtered;
        }

        private List<uint> GetDrawableSpellBar(int tabIndex)
        {
            var result = new List<uint>();
            if (tabIndex < 0 || tabIndex >= spellBars.Length)
                return result;

            foreach (var rawId in spellBars[tabIndex])
                if (spellbookById.ContainsKey(rawId & 0xFFFFu))
                    result.Add(rawId);
            return result;
        }

        private void ReconcileSpellbarSelection()
        {
            var drawable = GetDrawableSpellBar(ActiveSpellBarIndex);
            if (EndowmentSelected && !CurrentEndowment.HasValue)
                EndowmentSelected = false;

            if (drawable.Count == 0)
            {
                SelectedSpellBarSpellId = 0;
                if (CurrentEndowment.HasValue)
                    EndowmentSelected = true;
                return;
            }

            if (SelectedSpellBarSpellId != 0 && drawable.Exists(id => (id & 0xFFFFu) == (SelectedSpellBarSpellId & 0xFFFFu)))
                return;

            SelectedSpellBarSpellId = drawable[0];
        }

        private void ScrollSpellbook(int delta)
        {
            var count = GetFilteredSpellbookEntries().Count;
            spellbookScrollOffset = Math.Clamp(spellbookScrollOffset - delta, 0, Math.Max(0, count - 1));
        }

        private void ScrollSpellComponents(int delta)
        {
            componentScrollOffset = Math.Clamp(componentScrollOffset - delta, 0, Math.Max(0, spellComponents.Count + ComponentCategoryNames.Length - 1));
        }

        private void ScrollSpellbar(int delta)
        {
            var count = GetDrawableSpellBar(ActiveSpellBarIndex).Count;
            var activeList = ActiveSpellBarIndex >= 0 && ActiveSpellBarIndex < spellbarTabLists.Length ? spellbarTabLists[ActiveSpellBarIndex] : null;
            var visible = activeList != null && activeList.Children.Count > 0 ? activeList.Children.Count : 1;
            spellbarScrollOffset = Math.Clamp(spellbarScrollOffset - delta, 0, Math.Max(0, count - visible));
        }

        private static List<uint>[] CreateEmptySpellBars()
        {
            var bars = new List<uint>[8];
            for (var i = 0; i < bars.Length; i++)
                bars[i] = new List<uint>();
            return bars;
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

        public void SetLockUi(bool locked)
        {
            RestoreHoverState();
            LockUi = locked;
            if (radarLockBtn != null)
                radarLockBtn.SetState(LockUi ? RadarLockStateLocked : RadarLockStateUnlocked);
            root.ApplyFloatyLockState(LockUi);
            var drag = radarPanel?.FindById(RadarDragId);
            if (drag != null)
                drag.Visible = !LockUi;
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

        public void ShowPopupNotice(string text)
        {
            if (!string.IsNullOrWhiteSpace(text))
                ShowLocalConfirmation(text.Trim(), null);
        }

        public void ShowConfirmation(ConfirmationType type, uint contextId, string text) =>
            confirmationQueue.Add(new HudConfirmationRequest(type, contextId, string.IsNullOrWhiteSpace(text) ? "Confirm action?" : text.Trim()));

        public void ShowLocalConfirmation(string text, Action<bool> callback) =>
            confirmationQueue.Add(new HudConfirmationRequest(ConfirmationType.Undefined, 0, string.IsNullOrWhiteSpace(text) ? "Confirm action?" : text.Trim(), IsLocal: true, LocalCallback: callback));

        public void CancelConfirmation(ConfirmationType type, uint contextId)
        {
            for (var i = confirmationQueue.Count - 1; i >= 0; i--)
                if (!confirmationQueue[i].IsLocal && confirmationQueue[i].Type == type && (contextId == 0 || confirmationQueue[i].ContextId == contextId))
                    confirmationQueue.RemoveAt(i);
        }

        public void RespondToConfirmation(bool accepted)
        {
            if (confirmationQueue.Count == 0)
                return;

            var req = confirmationQueue[0];
            confirmationQueue.RemoveAt(0);
            if (req.IsLocal)
            {
                req.LocalCallback?.Invoke(accepted);
                return;
            }

            ConfirmationResponded?.Invoke(req.Type, req.ContextId, accepted);
        }

        /// <summary>
        /// Advances tooltip hover delay/expiry (delay..delay+10s) and screen-notice fade timers.
        /// </summary>
        public void Update(double dt)
        {
            if (dt <= 0.0)
                return;

            hudElapsedSeconds += dt;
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
            Chat.ShowTimestamps = prefs.ShowChatTimestamps;
            Options.LoadPreferences(prefs);
            SyncChatOptionsToManager();
            SetLockUi(prefs.LockUi);
            ApplyPanelPos(vitalsPanel, prefs.GetPanelPosition("Vitals"));
            ApplyPanelPos(radarPanel, prefs.GetPanelPosition("Radar"));
            ApplyPanelPos(chatPanel, prefs.GetPanelPosition("Chat"));
            ApplyPanelPos(envPanel, prefs.GetPanelPosition("Env"));
            ApplyPanelPos(combPanel, prefs.GetPanelPosition("Comb"));
            ApplyPanelPos(powerBarPanel, prefs.GetPanelPosition("PBar"));
            ApplyPanelPos(indicatorsPanel, prefs.GetPanelPosition("Indi"));
        }

        public void SavePreferences(ClientPreferencesStore prefs)
        {
            if (prefs == null)
                return;

            prefs.LockUi = LockUi;
            prefs.ShowTooltips = ShowTooltips;
            prefs.TooltipDelay = DefaultTooltipDelay;
            prefs.ShowChatTimestamps = Chat.ShowTimestamps;
            SavePanelPos(prefs, "Vitals", vitalsPanel);
            SavePanelPos(prefs, "Radar", radarPanel);
            SavePanelPos(prefs, "Chat", chatPanel);
            SavePanelPos(prefs, "Env", envPanel);
            SavePanelPos(prefs, "Comb", combPanel);
            SavePanelPos(prefs, "PBar", powerBarPanel);
            SavePanelPos(prefs, "Indi", indicatorsPanel);
        }

        private void ApplyPanelPos(UiElement panel, (int X, int Y)? pos)
        {
            if (panel == null || pos == null)
                return;

            var maxX = Math.Max(0, viewportWidth - Math.Max(panel.Bounds.Width, panel.AuthoredWidth));
            var maxY = Math.Max(0, viewportHeight - Math.Max(panel.Bounds.Height, panel.AuthoredHeight));
            panel.LeftEdge = 1;
            panel.TopEdge = 1;
            panel.RightEdge = 0;
            panel.BottomEdge = 0;
            panel.AuthoredX = Math.Clamp(pos.Value.X, 0, maxX);
            panel.AuthoredY = Math.Clamp(pos.Value.Y, 0, maxY);
            userMovedPanels.Add(panel);
        }

        private void SavePanelPos(ClientPreferencesStore prefs, string key, UiElement panel)
        {
            if (panel != null && userMovedPanels.Contains(panel) && panel.Bounds.Width > 0)
            {
                var saveY = ReferenceEquals(panel, chatPanel) && chatMaximized ? chatSavedY : panel.Bounds.Y;
                prefs.SetPanelPosition(key, panel.Bounds.X, saveY);
            }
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

        public bool ContainsPoint(int x, int y)
        {
            if (HasActiveConfirmation || Keyboard.IsOpen)
                return true;
            if (activeDropdown != null && ComputeDropdownRect(activeDropdown).Contains(x, y))
                return true;

            var hit = root.HitTest(x, y);
            return hit != null && hit != root;
        }

        public bool HandleMouseDown(int x, int y)
        {
            lastMouseX = x;
            lastMouseY = y;
            hoverIdleSeconds = 0.0;
            ActiveTooltipText = null;

            if (HasActiveConfirmation)
            {
                ComputeConfirmationRects(out _, out var yesRect, out var noRect);
                if (yesRect.Contains(x, y))
                    RespondToConfirmation(true);
                else if (noRect.Contains(x, y))
                    RespondToConfirmation(false);
                return true;
            }

            if (Keyboard.IsOpen)
            {
                foreach (var (rect, entry, slot) in visibleKeybindCells)
                    if (rect.Contains(x, y))
                    {
                        Keyboard.AwaitingEntry = entry;
                        Keyboard.AwaitingSlot = slot;
                        return true;
                    }

                var kbHit = keyboardModalPanel?.HitTest(x, y);
                for (var cur = kbHit; cur != null; cur = cur.Parent)
                    if (cur.Clicked != null)
                    {
                        if (cur.Enabled && cur.StateId != UiElement.StateDisabled)
                            cur.Clicked(cur);
                        return true;
                    }
                return true;
            }

            if (Barber.IsOpen)
            {
                if (barberShadeScrollEl != null && barberShadeScrollEl.Visible && barberShadeScrollEl.Bounds.Contains(x, y))
                {
                    draggingBarberShade = true;
                    UpdateBarberShadeFromY(y);
                    return true;
                }
                if (barberRotateCwBtn != null && barberRotateCwBtn.Visible && barberRotateCwBtn.Bounds.Contains(x, y))
                {
                    barberRotateDir = 1;
                    Barber.HeadingDegrees = (Barber.HeadingDegrees + 15f) % 360f;
                    return true;
                }
                if (barberRotateCcwBtn != null && barberRotateCcwBtn.Visible && barberRotateCcwBtn.Bounds.Contains(x, y))
                {
                    barberRotateDir = -1;
                    Barber.HeadingDegrees = (Barber.HeadingDegrees - 15f + 360f) % 360f;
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

            if (activeDropdown != null)
            {
                var popupRect = ComputeDropdownRect(activeDropdown);
                if (popupRect.Contains(x, y))
                {
                    if (TryGetDropdownRowAt(activeDropdown, popupRect, y, out var rowIdx))
                    {
                        var tag = activeDropdown.Entries[rowIdx].Tag;
                        var cb = activeDropdown.OnSelected;
                        CloseDropdown();
                        cb?.Invoke(tag);
                    }
                    return true;
                }

                var clickedSameAnchor = activeDropdown.Anchor != null && activeDropdown.Anchor.Bounds.Contains(x, y);
                CloseDropdown();
                if (clickedSameAnchor)
                    return true;
            }

            // Stack splitter slider interaction when a stack >= 2 is selected.
            if (targetStackSliderEl != null && targetStackSliderEl.Visible && SelectedItemStackCount >= 2 && targetStackSliderEl.Bounds.Contains(x, y))
            {
                BlurTextInputs();
                draggingStackSlider = true;
                UpdateStackSplitFromSliderX(x);
                return true;
            }

            // Combat panel desired-power slider & hold-to-charge High/Mid/Low buttons (<COMB> -> 0x1000005C).
            if (combPanel != null && combPanel.Visible && combatWindowPage != null && combatWindowPage.Visible && combPanel.Bounds.Contains(x, y))
            {
                if (combatDesiredPowerEl != null && combatDesiredPowerEl.Visible && combatDesiredPowerEl.Bounds.Contains(x, y))
                {
                    draggingPowerSlider = true;
                    UpdateDesiredPowerFromSliderX(x);
                    return true;
                }
                if (combatHighBtn != null && combatHighBtn.Visible && combatHighBtn.Bounds.Contains(x, y))
                {
                    mouseChargingAttack = true;
                    BeginAttackCharge(AttackHeight.High);
                    return true;
                }
                if (combatMedBtn != null && combatMedBtn.Visible && combatMedBtn.Bounds.Contains(x, y))
                {
                    mouseChargingAttack = true;
                    BeginAttackCharge(AttackHeight.Medium);
                    return true;
                }
                if (combatLowBtn != null && combatLowBtn.Visible && combatLowBtn.Bounds.Contains(x, y))
                {
                    mouseChargingAttack = true;
                    BeginAttackCharge(AttackHeight.Low);
                    return true;
                }
            }

            // Vendor stock / buy / sell list clicks & retail double-click buy/remove inside <ENVP> -> 0x10000062.
            if (envPanel != null && envPanel.Visible && vendorPage != null && vendorPage.Visible && envPanel.Bounds.Contains(x, y))
            {
                if (Vendor.ActiveTab == 0)
                    foreach (var (slot, fallbackRect, idx) in visibleVendorStockSlots)
                        if (HitSlotOrRect(slot, fallbackRect, x, y, out _))
                        {
                            BlurTextInputs();
                            Vendor.SelectedStockIndex = idx;
                            if (idx >= 0 && idx < Vendor.StockItems.Count)
                            {
                                var stockId = Vendor.StockItems[idx].ObjectId;
                                var isDouble = hudElapsedSeconds - lastVendorStockClickTime <= 0.45 && lastVendorStockClickId == stockId;
                                lastVendorStockClickTime = isDouble ? -10.0 : hudElapsedSeconds;
                                lastVendorStockClickId = stockId;
                                if (isDouble)
                                    ExecuteVendorBuySelectedStock();
                            }
                            return true;
                        }
                if (Vendor.ActiveTab == 1)
                    foreach (var (slot, fallbackRect, idx) in visibleVendorBuySlots)
                        if (HitSlotOrRect(slot, fallbackRect, x, y, out _))
                        {
                            BlurTextInputs();
                            Vendor.SelectedBuyIndex = idx;
                            if (idx >= 0 && idx < Vendor.BuyBasket.Count)
                            {
                                var entry = Vendor.BuyBasket[idx];
                                var isDouble = hudElapsedSeconds - lastVendorBuyClickTime <= 0.45 && lastVendorBuyClickId == entry.ObjectId;
                                lastVendorBuyClickTime = isDouble ? -10.0 : hudElapsedSeconds;
                                lastVendorBuyClickId = entry.ObjectId;
                                if (isDouble)
                                {
                                    if (entry.Count > 1)
                                        entry.Count--;
                                    else
                                        ClearSelectedBuyBasketItem();
                                    AddChatMessage($"Removing {entry.Name} from shopping list", ChatManager.GetChannelColor(ChatMessageType.System), ChatMessageType.System);
                                }
                            }
                            return true;
                        }
                if (Vendor.ActiveTab == 2)
                    foreach (var (slot, fallbackRect, idx) in visibleVendorSellSlots)
                        if (HitSlotOrRect(slot, fallbackRect, x, y, out _))
                        {
                            BlurTextInputs();
                            Vendor.SelectedSellIndex = idx;
                            if (idx >= 0 && idx < Vendor.SellBasket.Count)
                            {
                                var entry = Vendor.SellBasket[idx];
                                var isDouble = hudElapsedSeconds - lastVendorSellClickTime <= 0.45 && lastVendorSellClickId == entry.ObjectId;
                                lastVendorSellClickTime = isDouble ? -10.0 : hudElapsedSeconds;
                                lastVendorSellClickId = entry.ObjectId;
                                if (isDouble)
                                {
                                    ClearSelectedSellBasketItem();
                                    AddChatMessage($"Removing {entry.Name} from shopping list", ChatManager.GetChannelColor(ChatMessageType.System), ChatMessageType.System);
                                }
                            }
                            return true;
                        }
            }

            // Spellbar slot clicks / drags (<COMB> -> 0x10000061 -> 0x100000B6).
            if (combPanel != null && combPanel.Visible && spellcastingPage != null && spellcastingPage.Visible)
            {
                foreach (var (slot, fallbackRect, spellId, slotIdx) in visibleSpellbarSlots)
                {
                    if (!HitSlotOrRect(slot, fallbackRect, x, y, out _))
                        continue;

                    ChatFocused = false;
                    var entry = spellbookById.GetValueOrDefault(spellId & 0xFFFFu);
                    var payload = new HudSpellDragPayload(spellId, entry?.Name ?? $"Spell {spellId}", entry?.IconId ?? 0u, FromSpellbar: true, ActiveSpellBarIndex, slotIdx);
                    pendingSpellDrag = new PendingSpellDrag(payload, x, y);
                    return true;
                }
            }

            // Spellbook rows, Component desired-level buttons, and Effects panel rows inside dock panel.
            if (dockPanel != null && dockPanel.Visible && dockPanel.Bounds.Contains(x, y))
            {
                if (ActiveTab == HudPanelTab.Spellbook)
                {
                    foreach (var (rect, spellId) in visibleSpellbookRows)
                    {
                        if (!rect.Contains(x, y))
                            continue;

                        ChatFocused = false;
                        var entry = spellbookById.GetValueOrDefault(spellId & 0xFFFFu);
                        var payload = new HudSpellDragPayload(spellId, entry?.Name ?? $"Spell {spellId}", entry?.IconId ?? 0u, FromSpellbar: false, -1, -1);
                        pendingSpellDrag = new PendingSpellDrag(payload, x, y);
                        return true;
                    }

                    foreach (var (rowRect, minusRect, plusRect, wcid, desired, sampleObjectId) in visibleComponentRows)
                    {
                        if (!rowRect.Contains(x, y))
                            continue;

                        ChatFocused = false;
                        var step = ShiftHeld ? 1 : 10;
                        if (minusRect.Contains(x, y))
                        {
                            var next = Math.Max(0, desired - step);
                            UpdateLocalComponentDesired(wcid, next);
                            DesiredComponentLevelChanged?.Invoke(wcid, (uint)next);
                            return true;
                        }
                        if (plusRect.Contains(x, y))
                        {
                            var next = Math.Min(5000, desired + step);
                            UpdateLocalComponentDesired(wcid, next);
                            DesiredComponentLevelChanged?.Invoke(wcid, (uint)next);
                            return true;
                        }
                        if (sampleObjectId != 0)
                            ComponentRowClicked?.Invoke(sampleObjectId);
                        return true;
                    }
                }
                else if (ActiveTab == HudPanelTab.Buffs || ActiveTab == HudPanelTab.Debuffs)
                {
                    foreach (var (rect, spellId, isBeneficial) in visibleEffectRows)
                    {
                        if (!rect.Contains(x, y))
                            continue;

                        ChatFocused = false;
                        if (isBeneficial)
                            selectedBuffSpellId = selectedBuffSpellId == spellId ? 0u : spellId;
                        else
                            selectedDebuffSpellId = selectedDebuffSpellId == spellId ? 0u : spellId;
                        return true;
                    }
                }
                else if (ActiveTab == HudPanelTab.Paperdoll)
                {
                    if (charAttrPageEl != null && charAttrPageEl.Visible)
                        foreach (var (rect, attrIdx) in visibleCharAttrRows)
                            if (rect.Contains(x, y))
                            {
                                ChatFocused = false;
                                CharacterSheet.SelectedAttributeIndex = attrIdx;
                                return true;
                            }
                    if (charSkillPageEl != null && charSkillPageEl.Visible)
                        foreach (var (rect, skillId) in visibleCharSkillRows)
                            if (rect.Contains(x, y))
                            {
                                ChatFocused = false;
                                CharacterSheet.SelectedSkillId = skillId;
                                return true;
                            }
                    if (charTitlePageEl != null && charTitlePageEl.Visible)
                        foreach (var (rect, titleId) in visibleCharTitleRows)
                            if (rect.Contains(x, y))
                            {
                                ChatFocused = false;
                                CharacterSheet.SelectedTitleId = titleId;
                                return true;
                            }
                }
                else if (ActiveTab == HudPanelTab.Social)
                {
                    if (socialAllegiancePageEl != null && socialAllegiancePageEl.Visible)
                        foreach (var (rect, vassalId) in visibleSocialVassalRows)
                            if (rect.Contains(x, y))
                            {
                                BlurTextInputs();
                                Social.SelectedVassalId = vassalId;
                                return true;
                            }
                    if (socialFellowshipPageEl != null && socialFellowshipPageEl.Visible)
                        foreach (var (rect, fellowId) in visibleSocialFellowRows)
                            if (rect.Contains(x, y))
                            {
                                BlurTextInputs();
                                // Retail gmFellowshipUI.c:1735-1748: clicking a fellow while in UseTargetMode executes target-use on that fellow.
                                if (IsUseTargetMode)
                                {
                                    CancelUseTargetMode();
                                    UseTargetSelected?.Invoke(fellowId);
                                    return true;
                                }
                                Social.SelectedFellowId = fellowId;
                                SelectWorldObjectRequested?.Invoke(fellowId);
                                return true;
                            }
                    if (socialFriendsPageEl != null && socialFriendsPageEl.Visible)
                        foreach (var (rect, friendId) in visibleSocialFriendRows)
                            if (rect.Contains(x, y))
                            {
                                BlurTextInputs();
                                Social.SelectedFriendId = friendId;
                                return true;
                            }
                    if (socialSquelchPageEl != null && socialSquelchPageEl.Visible)
                        foreach (var (rect, sqIdx) in visibleSocialSquelchRows)
                            if (rect.Contains(x, y))
                            {
                                BlurTextInputs();
                                Social.SelectedSquelchIndex = sqIdx;
                                return true;
                            }
                }
                else if (ActiveTab == HudPanelTab.Journal)
                {
                    if (questContractsPageEl != null && questContractsPageEl.Visible)
                        foreach (var (rect, contractId) in visibleContractRows)
                            if (rect.Contains(x, y))
                            {
                                BlurTextInputs();
                                Contracts.SelectedContractId = contractId;
                                return true;
                            }
                    if (questPageListPageEl != null && questPageListPageEl.Visible)
                        foreach (var (rect, pageNum) in visibleJournalListRows)
                            if (rect.Contains(x, y))
                            {
                                BlurTextInputs();
                                Journal.SelectedListPageNumber = pageNum;
                                var isDouble = hudElapsedSeconds - lastPageListClickTime <= 1.0 && lastPageListClickNum == pageNum;
                                lastPageListClickTime = isDouble ? -10.0 : hudElapsedSeconds;
                                lastPageListClickNum = pageNum;
                                if (isDouble)
                                    OpenJournalPageInEditor(pageNum);
                                return true;
                            }
                }
                else if (ActiveTab == HudPanelTab.Options && HandleOptionsListClick(x, y))
                    return true;
            }

            if (TryFindRadarBlipAt(x, y, out var radarHitId, out _))
            {
                BlurTextInputs();
                SelectWorldObjectRequested?.Invoke(radarHitId);
                return true;
            }

            // Item slots (inventory grid, main/side packs, 24 paperdoll slots, ground container, toolbar shortcuts).
            if (TryFindItemSlotAt(x, y, out var slotHit) && !slotHit.IsDropOnlyMask)
            {
                BlurTextInputs();
                if (IsUseTargetMode && slotHit.Item != null)
                {
                    var targetId = slotHit.Item.ObjectId;
                    CancelUseTargetMode();
                    UseTargetSelected?.Invoke(targetId);
                    return true;
                }

                if (slotHit.Source == HudItemDragSource.SidePack && slotHit.SlotIndex == -1 && slotHit.Item == null)
                {
                    // Main pack icon clicked when MainPackId is unset: switch view back to main pack.
                    SelectInventoryContainer(MainPackId);
                    return true;
                }

                if (slotHit.Source == HudItemDragSource.GroundSubPack && slotHit.SlotIndex == -1 && GroundContainer.RootContainerId != 0)
                {
                    // Ground container root icon clicked: switch view back to root container.
                    GroundContainerSubPackSelected?.Invoke(GroundContainer.RootContainerId);
                    return true;
                }

                if (slotHit.Item != null)
                {
                    var split = 0;
                    if (slotHit.Item.StackCount >= 2)
                    {
                        if (slotHit.Item.ObjectId == selectedItemObjectId && SelectedItemStackCount >= 2 && SelectedStackSplitAmount >= 1 && SelectedStackSplitAmount < slotHit.Item.StackCount)
                            split = SelectedStackSplitAmount;
                        else if (ShiftHeld)
                            split = Math.Max(1, slotHit.Item.StackCount / 2);
                    }
                    var payload = new HudItemDragPayload(
                        slotHit.Item,
                        slotHit.Source,
                        slotHit.ContainerId,
                        slotHit.SlotIndex,
                        slotHit.EquipMask,
                        split);
                    pendingItemDrag = new PendingItemDrag(payload, x, y);
                    return true;
                }
            }

            var hit = root.HitTest(x, y);
            if (hit == null || hit == root)
            {
                BlurTextInputs();
                return false;
            }

            if (ReferenceEquals(hit, chatLogEl) || ReferenceEquals(hit, chatPanel))
            {
                foreach (var (linkRect, tellTarget) in visibleTellLinks)
                    if (linkRect.Contains(x, y))
                    {
                        Chat.BeginTell(tellTarget);
                        ChatFocused = true;
                        return true;
                    }
            }

            if (hit != chatInputBox)
                ChatFocused = false;
            if (hit != examineInscriptionEl && InscriptionFocused)
                BlurTextInputs(keepChat: true, keepBook: true, keepStackSplit: true, keepSocial: true, keepJournal: true);
            if (hit != bookTextEl && BookEditFocused)
                BlurTextInputs(keepChat: true, keepInscription: true, keepStackSplit: true, keepSocial: true, keepJournal: true);
            if (hit != targetStackEntryEl && StackSplitFocused)
                BlurTextInputs(keepChat: true, keepInscription: true, keepBook: true, keepSocial: true, keepJournal: true);
            if (socialFocusedInput != 0 && hit != fellowNameEntryEl && hit != friendsNameEntryEl && hit != squelchNameEntryEl)
                socialFocusedInput = 0;
            if (journalFocusedInput != 0 && !IsJournalInputElement(hit))
                BlurTextInputs(keepChat: true, keepInscription: true, keepBook: true, keepStackSplit: true, keepSocial: true);

            foreach (var (tableOrWaveId, soundType) in hit.GetPressSounds())
                UiSoundTriggered?.Invoke(tableOrWaveId, soundType);

            // Retail UIElement_Scrollbar thumb drag (relative delta + >100px snap-back) and track page-click + hold-repeat across all HUD scrollbars.
            if (TryBeginHudScrollbarInteraction(hit, x, y))
                return true;

            // Retail UIElement_ResizeBar (Type 9): unlocked border/corner handles resize parent panel clamped to 0x3C..0x3F.
            if (!LockUi && TryBeginHudResize(hit, x, y))
                return true;

            for (var cur = hit; cur != null; cur = cur.Parent)
                if (cur.Clicked != null)
                {
                    if (!cur.Enabled || (cur.StateId == UiElement.StateDisabled && cur != buffsLampEl && cur != debuffsLampEl && cur != vitaeLampEl))
                        return true;
                    if (cur.ButtonHotClick)
                    {
                        cur.Clicked(cur);
                        StartHudRepeat(cur, () => cur.Clicked?.Invoke(cur), cur.ButtonHotClickDelay, cur.ButtonHotClickRepeat);
                    }
                    else if (cur.HasPressedState && !IsTextInputElement(cur) && cur.Type != UiElement.MenuElementType)
                    {
                        RestoreHoverState();
                        pressedElement = cur;
                        pressedSavedState = cur.StateId;
                        var pressedState = cur.StateId >= UiElement.StateSelected && cur.StateId <= UiElement.StateSelectedPressed
                            ? UiElement.StateSelectedPressed
                            : UiElement.StatePressed;
                        if (cur.HasState(pressedState))
                            cur.SetState(pressedState);
                    }
                    else
                        cur.Clicked(cur);
                    break;
                }

            if (!LockUi && pressedElement == null && hudRepeatAction == null)
                for (var cur = hit; cur != null; cur = cur.Parent)
                    if (cur.Draggable)
                    {
                        draggingElement = cur;
                        draggedThisGesture = false;
                        dragOffsetX = x - cur.Bounds.X;
                        dragOffsetY = y - cur.Bounds.Y;
                        draggingDragbar = FindAncestorByType(hit, UiElement.DragbarElementType);
                        if (draggingDragbar != null && draggingDragbar.HasState(UiElement.StatePressed))
                            draggingDragbar.SetState(UiElement.StatePressed);
                        break;
                    }
            return true;
        }

        public bool HandleRightClick(int x, int y)
        {
            lastMouseX = x;
            lastMouseY = y;
            if (activeDropdown != null)
            {
                CloseDropdown();
                return true;
            }
            if (IsUseTargetMode)
            {
                CancelUseTargetMode();
                return true;
            }
            if (activeItemDrag.HasValue || pendingItemDrag.HasValue || activeSpellDrag.HasValue || pendingSpellDrag.HasValue)
            {
                activeItemDrag = null;
                pendingItemDrag = null;
                activeSpellDrag = null;
                pendingSpellDrag = null;
                return true;
            }

            if (combPanel != null && combPanel.Visible && spellcastingPage != null && spellcastingPage.Visible)
            {
                if (spellcastingEndowmentEl != null && spellcastingEndowmentEl.Visible && spellcastingEndowmentEl.Bounds.Contains(x, y) && CurrentEndowment.HasValue)
                {
                    if (EndowmentRightClicked != null)
                        EndowmentRightClicked(CurrentEndowment.Value.ItemObjectId);
                    else
                        SpellRightClicked?.Invoke(CurrentEndowment.Value.SpellId);
                    return true;
                }
                foreach (var (slot, fallbackRect, spellId, _) in visibleSpellbarSlots)
                    if (HitSlotOrRect(slot, fallbackRect, x, y, out _))
                    {
                        SpellRightClicked?.Invoke(spellId);
                        return true;
                    }
            }

            if (dockPanel != null && dockPanel.Visible && ActiveTab == HudPanelTab.Spellbook)
            {
                foreach (var (rect, spellId) in visibleSpellbookRows)
                    if (rect.Contains(x, y))
                    {
                        SelectedSpellbookSpellId = spellId;
                        SpellRightClicked?.Invoke(spellId);
                        return true;
                    }
            }

            if (Salvage.IsOpen && salvageItemsListEl != null && salvageItemsListEl.Visible && salvageItemsListEl.Bounds.Contains(x, y))
            {
                for (var i = 0; i < salvageItemsListEl.Children.Count; i++)
                {
                    var slot = salvageItemsListEl.Children[i];
                    if (!slot.Bounds.Contains(x, y))
                        continue;
                    var itemIdx = Salvage.ScrollOffset + i;
                    if (itemIdx >= 0 && itemIdx < Salvage.Items.Count)
                        Salvage.RemoveItem(Salvage.Items[itemIdx].ObjectId);
                    return true;
                }
            }

            if (Slumlord.IsOpen && slumlordPage != null && slumlordPage.Visible && slumlordPage.Bounds.Contains(x, y))
            {
                var listEl = Slumlord.ActiveTab == 0 ? slumlordBuyListEl : slumlordMaintListEl;
                var scroll = Slumlord.ActiveTab == 0 ? Slumlord.BuyScrollOffset : Slumlord.RentScrollOffset;
                var staged = Slumlord.ActiveStagedItems;
                if (listEl != null && listEl.Visible && listEl.Bounds.Contains(x, y))
                    for (var i = 0; i < listEl.Children.Count; i++)
                    {
                        var slot = listEl.Children[i];
                        if (!slot.Bounds.Contains(x, y))
                            continue;
                        var itemIdx = scroll + i;
                        if (itemIdx >= 0 && itemIdx < staged.Count)
                            Slumlord.RemoveStagedItem(staged[itemIdx].ObjectId);
                        return true;
                    }
            }

            if (Vendor.IsOpen && vendorPage != null && vendorPage.Visible && vendorPage.Bounds.Contains(x, y))
            {
                if (Vendor.ActiveTab == 0)
                    foreach (var (slot, fallbackRect, idx) in visibleVendorStockSlots)
                        if (HitSlotOrRect(slot, fallbackRect, x, y, out _) && idx >= 0 && idx < Vendor.StockItems.Count)
                        {
                            var st = Vendor.StockItems[idx];
                            ItemRightClicked?.Invoke(new HudItemEntry { ObjectId = st.ObjectId, Name = st.Name, Icon = st.Icon, StackCount = st.StackSize });
                            return true;
                        }
                if (Vendor.ActiveTab == 1)
                    foreach (var (slot, fallbackRect, idx) in visibleVendorBuySlots)
                        if (HitSlotOrRect(slot, fallbackRect, x, y, out _) && idx >= 0 && idx < Vendor.BuyBasket.Count)
                        {
                            var b = Vendor.BuyBasket[idx];
                            ItemRightClicked?.Invoke(new HudItemEntry { ObjectId = b.ObjectId, Name = b.Name, Icon = b.Icon, StackCount = b.Count });
                            return true;
                        }
                if (Vendor.ActiveTab == 2)
                    foreach (var (slot, fallbackRect, idx) in visibleVendorSellSlots)
                        if (HitSlotOrRect(slot, fallbackRect, x, y, out _) && idx >= 0 && idx < Vendor.SellBasket.Count)
                        {
                            var s = Vendor.SellBasket[idx];
                            ItemRightClicked?.Invoke(new HudItemEntry { ObjectId = s.ObjectId, Name = s.Name, Icon = s.Icon, StackCount = s.Count });
                            return true;
                        }
            }

            if (Trade.Visible && tradePanel != null && tradePanel.Visible && tradePanel.Bounds.Contains(x, y))
            {
                if (TryHitTradeListItem(tradePartnerListEl, Trade.PartnerItems, x, y, out var partnerItem))
                {
                    ItemRightClicked?.Invoke(partnerItem);
                    return true;
                }
                if (TryHitTradeListItem(tradeSelfListEl, Trade.SelfItems, x, y, out var selfItem))
                {
                    ItemRightClicked?.Invoke(selfItem);
                    return true;
                }
            }

            if (TryFindItemSlotAt(x, y, out var slotHit) && slotHit.Item != null)
            {
                SelectHudItem(slotHit.Item);
                if (ItemRightClicked != null)
                    ItemRightClicked(slotHit.Item);
                else
                    InventoryItemClicked?.Invoke(slotHit.Item);
                return true;
            }

            return ContainsPoint(x, y);
        }

        public void HandleMouseUp()
        {
            draggingStackSlider = false;
            draggingPowerSlider = false;
            draggingBarberShade = false;
            draggingHudScrollbar = null;
            hudRepeatAction = null;
            hudRepeatElement = null;
            barberRotateDir = 0;

            if (resizingHandle != null)
            {
                if (resizingHandle.HasState(UiElement.StateNormal))
                    resizingHandle.SetState(UiElement.StateNormal);
                var finishedResize = resizedThisGesture;
                resizingHandle = null;
                resizingPanel = null;
                resizedThisGesture = false;
                if (finishedResize)
                    LayoutChanged?.Invoke();
                return;
            }

            if (mouseChargingAttack)
            {
                ReleaseAttackCharge();
                return;
            }

            if (activeSpellDrag.HasValue)
            {
                var spellPayload = activeSpellDrag.Value;
                activeSpellDrag = null;
                pendingSpellDrag = null;
                ResolveSpellDrop(spellPayload, lastMouseX, lastMouseY);
                return;
            }

            if (pendingSpellDrag.HasValue)
            {
                var clickedSpell = pendingSpellDrag.Value.Payload;
                pendingSpellDrag = null;
                HandleSpellClick(clickedSpell);
                return;
            }

            if (activeItemDrag.HasValue)
            {
                var payload = activeItemDrag.Value;
                activeItemDrag = null;
                pendingItemDrag = null;
                ResolveItemDrop(payload, lastMouseX, lastMouseY);
                return;
            }

            if (pendingItemDrag.HasValue)
            {
                var clicked = pendingItemDrag.Value.Payload;
                pendingItemDrag = null;
                HandleItemSlotClick(clicked);
                return;
            }

            var finishedDrag = draggingElement != null && draggedThisGesture;
            if (draggingDragbar != null && draggingDragbar.HasState(UiElement.StateNormal))
                draggingDragbar.SetState(UiElement.StateNormal);
            draggingDragbar = null;
            draggingElement = null;
            draggedThisGesture = false;
            if (finishedDrag)
                LayoutChanged?.Invoke();

            if (pressedElement == null)
                return;

            var target = pressedElement;
            var savedState = pressedSavedState;
            pressedElement = null;
            target.SetState(savedState);
            if (target.Visible && target.Enabled && target.Bounds.Contains(lastMouseX, lastMouseY))
                target.Clicked?.Invoke(target);
        }

        public void HandleMouseMove(int x, int y)
        {
            // Retail UIElementManager keeps UI-element tooltips alive while moving inside the same hovered element; 3D world hover resets on >=2px movement.
            if (hoveredElement == null && (Math.Abs(x - lastMouseX) >= 2 || Math.Abs(y - lastMouseY) >= 2))
            {
                hoverIdleSeconds = 0.0;
                ActiveTooltipText = null;
            }
            lastMouseX = x;
            lastMouseY = y;

            if (draggingHudScrollbar != null)
            {
                DragHudScrollbar(x, y);
                return;
            }

            if (resizingPanel != null && resizingHandle != null)
            {
                ApplyHudResize(x, y);
                return;
            }

            if (draggingStackSlider)
            {
                UpdateStackSplitFromSliderX(x);
                return;
            }
            if (draggingPowerSlider)
            {
                UpdateDesiredPowerFromSliderX(x);
                return;
            }
            if (draggingBarberShade)
            {
                UpdateBarberShadeFromY(y);
                return;
            }

            // Retail UIElementManager::StartDragandDrop uses 4px drag threshold (dx^2 + dy^2 >= 0x10).
            if (pendingSpellDrag.HasValue && !activeSpellDrag.HasValue)
            {
                var dx = x - pendingSpellDrag.Value.StartX;
                var dy = y - pendingSpellDrag.Value.StartY;
                if (dx * dx + dy * dy >= 16)
                    activeSpellDrag = pendingSpellDrag.Value.Payload;
            }

            if (activeSpellDrag.HasValue)
                return;

            if (pendingItemDrag.HasValue && !activeItemDrag.HasValue)
            {
                var dx = x - pendingItemDrag.Value.StartX;
                var dy = y - pendingItemDrag.Value.StartY;
                if (dx * dx + dy * dy >= 16)
                    activeItemDrag = pendingItemDrag.Value.Payload;
            }

            if (activeItemDrag.HasValue)
                return;

            if (draggingElement != null)
            {
                var targetX = x - dragOffsetX;
                var targetY = y - dragOffsetY;
                var maxX = Math.Max(0, viewportWidth - draggingElement.Bounds.Width);
                var maxY = Math.Max(0, viewportHeight - draggingElement.Bounds.Height);
                targetX = Math.Clamp(targetX, 0, maxX);
                targetY = Math.Clamp(targetY, 0, maxY);
                // Retail UIElement::MouseMoveElement truncates Shift-snap to 10px multiples and skips Y snap at the bottom edge.
                if (ShiftHeld)
                {
                    targetX -= targetX % 10;
                    if (targetY < maxY)
                        targetY -= targetY % 10;
                }

                draggingElement.LeftEdge = 1;
                draggingElement.RightEdge = 0;
                draggingElement.TopEdge = 1;
                draggingElement.BottomEdge = 0;
                draggingElement.AuthoredX = targetX;
                draggingElement.AuthoredY = targetY;
                userMovedPanels.Add(draggingElement);
                draggedThisGesture = true;
                Layout(viewportWidth, viewportHeight);
                return;
            }

            if (pressedElement != null)
            {
                var inside = pressedElement.Bounds.Contains(x, y);
                var isSelected = pressedSavedState >= UiElement.StateSelected && pressedSavedState <= UiElement.StateSelectedPressed;
                var targetState = inside
                    ? (isSelected ? UiElement.StateSelectedPressed : UiElement.StatePressed)
                    : (isSelected ? UiElement.StateSelectedHover : UiElement.StateHover);
                if (pressedElement.HasState(targetState))
                    pressedElement.SetState(targetState);
                else if (!inside)
                    pressedElement.SetState(pressedSavedState);
                return;
            }

            if (HasActiveConfirmation)
                return;

            if (activeDropdown != null)
            {
                var popupRect = ComputeDropdownRect(activeDropdown);
                if (popupRect.Contains(x, y))
                {
                    activeDropdown.HoveredIndex = TryGetDropdownRowAt(activeDropdown, popupRect, y, out var rowIdx) ? rowIdx : -1;
                    return;
                }
                activeDropdown.HoveredIndex = -1;
            }

            var hit = root.HitTest(x, y);
            if (hit == root)
                hit = null;
            var hoverTarget = FindHoverTarget(hit);
            if (!ReferenceEquals(hoverTarget, hoveredElement))
            {
                RestoreHoverState();
                hoveredElement = hoverTarget;
                hoverIdleSeconds = 0.0;
                ActiveTooltipText = null;
                if (hoveredElement != null && hoveredElement.Enabled && hoveredElement.StateId != UiElement.StateDisabled && !IsTextInputElement(hoveredElement))
                {
                    var hoverState = hoveredElement.StateId >= UiElement.StateSelected && hoveredElement.StateId <= UiElement.StateSelectedPressed
                        ? UiElement.StateSelectedHover
                        : UiElement.StateHover;
                    if (hoveredElement.HasState(hoverState))
                    {
                        hoveredSavedState = hoveredElement.StateId;
                        hasHoveredSavedState = true;
                        hoveredElement.SetState(hoverState);
                    }
                    else
                        hasHoveredSavedState = false;
                }
                else
                    hasHoveredSavedState = false;
            }
        }

        private bool IsTextInputElement(UiElement el) =>
            el != null && (el == examineInscriptionEl || el == bookTextEl || el == chatInputBox || el == targetStackEntryEl
                || el == fellowNameEntryEl || el == friendsNameEntryEl || el == squelchNameEntryEl || IsJournalInputElement(el));

        private bool IsJournalInputElement(UiElement el) =>
            el != null && (el == journalLabelEntryEl || el == journalTitleEntryEl || el == journalNotesEntryEl
                || el == journalDaysEntryEl || el == journalHoursEntryEl || el == journalMinutesEntryEl
                || el == pageListSearchEntryEl);

        private static UiElement FindHoverTarget(UiElement leaf)
        {
            for (var cur = leaf; cur != null; cur = cur.Parent)
                if (cur.HasState(UiElement.StateHover) || cur.HasState(UiElement.StateSelectedHover) || cur.Clicked != null)
                    return cur;
            return leaf;
        }

        private void RestoreHoverState()
        {
            if (hoveredElement != null && hasHoveredSavedState)
                hoveredElement.SetState(hoveredSavedState);
            hoveredElement = null;
            hoveredSavedState = 0;
            hasHoveredSavedState = false;
        }

        public bool HandleScroll(int x, int y, int delta)
        {
            if (activeDropdown != null)
            {
                var popupRect = ComputeDropdownRect(activeDropdown);
                if (popupRect.Contains(x, y))
                {
                    var maxScroll = Math.Max(0, activeDropdown.Entries.Count - activeDropdown.MaxVisibleRows);
                    activeDropdown.ScrollOffset = Math.Clamp(activeDropdown.ScrollOffset - delta, 0, maxScroll);
                    return true;
                }
            }

            var hit = root.HitTest(x, y);
            while (hit != null)
            {
                if (hit.Scrolled != null)
                {
                    hit.Scrolled(hit, delta);
                    return true;
                }
                hit = hit.Parent;
            }
            return false;
        }

        public bool HandleChar(char c)
        {
            if (HasActiveConfirmation)
            {
                if (c == '\r' || c == '\n')
                    RespondToConfirmation(true);
                else if (c == '\x1B')
                    RespondToConfirmation(false);
                return true;
            }

            if (HasOpenDropdown && c == '\x1B')
            {
                CloseDropdown();
                return true;
            }

            if (socialFocusedInput != 0)
            {
                HandleSocialInputChar(c);
                return true;
            }

            if (journalFocusedInput != 0)
            {
                HandleJournalInputChar(c);
                return true;
            }

            if (StackSplitFocused)
            {
                if (c == '\r' || c == '\n')
                    CommitStackSplitIfEditing();
                else if (c == '\x1B')
                {
                    StackSplitFocused = false;
                    stackSplitReplaceOnType = false;
                }
                else if (c == '\b')
                {
                    if (stackSplitReplaceOnType)
                    {
                        stackSplitEditText = string.Empty;
                        stackSplitReplaceOnType = false;
                    }
                    else if (stackSplitEditText.Length > 0)
                        stackSplitEditText = stackSplitEditText.Substring(0, stackSplitEditText.Length - 1);
                }
                else if (char.IsAsciiDigit(c))
                {
                    if (stackSplitReplaceOnType)
                    {
                        stackSplitEditText = c.ToString();
                        stackSplitReplaceOnType = false;
                    }
                    else if (stackSplitEditText.Length < 7)
                        stackSplitEditText += c;
                }
                return true;
            }

            if (InscriptionFocused)
            {
                if (c == '\r' || c == '\n')
                {
                    CommitInscriptionIfChanged();
                    InscriptionFocused = false;
                }
                else if (c == '\x1B')
                {
                    inscriptionEditText = CurrentExamine?.Inscription ?? string.Empty;
                    InscriptionFocused = false;
                }
                else if (c == '\b')
                {
                    if (inscriptionEditText.Length > 0)
                        inscriptionEditText = inscriptionEditText.Substring(0, inscriptionEditText.Length - 1);
                }
                else if (!char.IsControl(c) && inscriptionEditText.Length < 1000)
                    inscriptionEditText += c;
                return true;
            }

            if (BookEditFocused && Book.IsOpen && Book.CanEditCurrentPage)
            {
                if (c == '\x1B')
                {
                    CommitBookPageIfDirty();
                    BookEditFocused = false;
                }
                else if (c == '\r' || c == '\n')
                {
                    if (Book.EditText.Length < Book.MaxCharactersPerPage)
                    {
                        Book.EditText += '\n';
                        Book.Dirty = true;
                    }
                }
                else if (c == '\b')
                {
                    if (Book.EditText.Length > 0)
                    {
                        Book.EditText = Book.EditText.Substring(0, Book.EditText.Length - 1);
                        Book.Dirty = true;
                    }
                }
                else if (!char.IsControl(c) && Book.EditText.Length < Book.MaxCharactersPerPage)
                {
                    Book.EditText += c;
                    Book.Dirty = true;
                }
                return true;
            }

            if (!ChatFocused)
                return false;

            if (c == '\r' || c == '\n')
                return HandleChatKey(ChatEditKey.Enter);
            if (c == '\b')
                return HandleChatKey(ChatEditKey.Backspace);
            if (c == '\x1B')
                return HandleChatKey(ChatEditKey.Escape);

            if (!char.IsControl(c))
                Chat.InsertChar(c);
            return true;
        }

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
            visibleVendorStockSlots.Clear();
            visibleVendorBuySlots.Clear();
            visibleVendorSellSlots.Clear();
            currentIconResolver = iconResolver;
            activeGetTextureSize = getTextureSize;
            activeFontResolver = fontResolver;
            SyncLiveElements();
            Layout(viewportWidth, viewportHeight);

            currentFontResolver = cachedResolveFontDelegate;
            var fullClip = new UiRect(0, 0, viewportWidth, viewportHeight);
            UI.TargetIndicator.Emit(list, TargetIndicator, viewportWidth, viewportHeight);
            root.EmitDraws(list, getTextureSize, cachedResolveFontDelegate, fullClip);

            var overlayFont = ResolveFontCached(DefaultFontId);
            DrawScreenNotices(list, overlayFont, fullClip);
            if (activeSpellDrag.HasValue)
                DrawDraggedSpellOverlay(list, fullClip);
            else if (activeItemDrag.HasValue)
                DrawDraggedItemOverlay(list, overlayFont, fullClip);
            else if (useTargetState.HasValue)
                DrawUseTargetCursorOverlay(list, overlayFont, fullClip);

            if (HasActiveConfirmation)
                DrawConfirmationModal(list, overlayFont, fullClip);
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
                        list.AddNativeTiled(bgTex, tw, th, rowRect, UiColor.White, innerClip);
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
            if (drag.IconId != 0)
                list.AddImage(drag.IconId, dest, new System.Numerics.Vector4(0f, 0f, 1f, 1f), UiColor.White.WithAlpha(0.92f), fullClip);
            else
                list.AddSolid(dest, new UiColor(58, 48, 96, 225), fullClip);
        }

        private void DrawDraggedItemOverlay(UiDrawList list, UiFont font, UiRect fullClip)
        {
            if (!activeItemDrag.HasValue)
                return;

            var drag = activeItemDrag.Value;
            var iconId = ResolveIcon(drag.Item.Icon);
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

            var y = 74;
            for (var i = 0; i < screenNotices.Count; i++)
            {
                var n = screenNotices[i];
                var alpha = n.RemainingSeconds < 1.0 ? (float)Math.Clamp(n.RemainingSeconds, 0.0, 1.0) : 1f;
                var (measuredW, measuredH) = font.Measure(n.Text, Math.Max(120, viewportWidth - 60), oneLine: true);
                var textW = Math.Min(viewportWidth - 40, Math.Max(120, measuredW + 20));
                var x = (viewportWidth - textW) / 2;
                var rect = new UiRect(x, y, textW, Math.Max(font.LineHeight, measuredH) + 8);
                list.AddSolid(rect, new UiColor(12, 14, 20, (byte)(185 * alpha)), fullClip);
                font.EmitText(list, n.Text, rect.X + 8, rect.Y + 4, rect.Width - 16, n.Color.WithAlpha(alpha), UiColor.Black.WithAlpha(alpha), rect, horizontalJustification: 1, oneLine: true);
                y += rect.Height + 4;
            }
        }

        private void DrawTooltip(UiDrawList list, UiFont font, UiRect fullClip)
        {
            if (font == null || string.IsNullOrEmpty(ActiveTooltipText))
                return;

            const int Pad = 6;
            const int MaxWrapWidth = 256;
            var (measuredW, measuredH) = font.Measure(ActiveTooltipText, MaxWrapWidth, oneLine: false);
            var tipW = Math.Min(MaxWrapWidth + Pad * 2, Math.Max(60, measuredW + Pad * 2));
            var tipH = Math.Max(font.LineHeight, measuredH) + Pad * 2;
            // Retail UIElementManager::StartTooltip offsets by (+32, +32) clamped to [0, display - size].
            var tx = Math.Clamp(lastMouseX + 32, 0, Math.Max(0, viewportWidth - tipW));
            var ty = Math.Clamp(lastMouseY + 32, 0, Math.Max(0, viewportHeight - tipH));
            var box = new UiRect(tx, ty, tipW, tipH);

            list.AddSolid(box, new UiColor(18, 18, 26, 238), fullClip);
            list.AddSolid(new UiRect(box.X, box.Y, box.Width, 1), new UiColor(175, 152, 96, 255), fullClip);
            list.AddSolid(new UiRect(box.X, box.Bottom - 1, box.Width, 1), new UiColor(175, 152, 96, 255), fullClip);
            list.AddSolid(new UiRect(box.X, box.Y, 1, box.Height), new UiColor(175, 152, 96, 255), fullClip);
            list.AddSolid(new UiRect(box.Right - 1, box.Y, 1, box.Height), new UiColor(175, 152, 96, 255), fullClip);
            font.EmitText(list, ActiveTooltipText, box.X + Pad, box.Y + Pad, box.Width - Pad * 2, new UiColor(248, 236, 192, 255), null, box, oneLine: false);
        }

        private void ComputeConfirmationRects(out UiRect box, out UiRect yesRect, out UiRect noRect)
        {
            var boxW = Math.Min(420, Math.Max(260, viewportWidth - 40));
            var boxH = 148;
            var bx = (viewportWidth - boxW) / 2;
            var by = (viewportHeight - boxH) / 2;
            box = new UiRect(bx, by, boxW, boxH);
            yesRect = new UiRect(bx + boxW - 186, by + boxH - 38, 80, 26);
            noRect = new UiRect(bx + boxW - 96, by + boxH - 38, 80, 26);
        }

        private void DrawConfirmationModal(UiDrawList list, UiFont font, UiRect fullClip)
        {
            if (confirmationQueue.Count == 0)
                return;

            var req = confirmationQueue[0];
            list.AddSolid(fullClip, new UiColor(0, 0, 0, 145), fullClip);
            ComputeConfirmationRects(out var box, out var yesRect, out var noRect);

            list.AddSolid(box, new UiColor(24, 22, 30, 248), fullClip);
            list.AddSolid(new UiRect(box.X, box.Y, box.Width, 2), new UiColor(168, 145, 92, 255), fullClip);
            list.AddSolid(new UiRect(box.X, box.Bottom - 2, box.Width, 2), new UiColor(168, 145, 92, 255), fullClip);
            list.AddSolid(new UiRect(box.X, box.Y, 2, box.Height), new UiColor(168, 145, 92, 255), fullClip);
            list.AddSolid(new UiRect(box.Right - 2, box.Y, 2, box.Height), new UiColor(168, 145, 92, 255), fullClip);

            font?.EmitText(list, "Confirmation", box.X + 14, box.Y + 12, box.Width - 28, new UiColor(245, 220, 150, 255), null, box, oneLine: true);
            font?.EmitText(list, req.Text, box.X + 14, box.Y + 40, box.Width - 28, UiColor.White, null, new UiRect(box.X + 14, box.Y + 40, box.Width - 28, box.Height - 86), oneLine: false);

            list.AddSolid(yesRect, new UiColor(52, 98, 62, 255), box);
            list.AddSolid(noRect, new UiColor(92, 48, 52, 255), box);
            font?.EmitText(list, "Yes", yesRect.X + 26, yesRect.Y + 6, yesRect.Width - 8, UiColor.White, null, yesRect, oneLine: true);
            font?.EmitText(list, "No", noRect.X + 30, noRect.Y + 6, noRect.Width - 8, UiColor.White, null, noRect, oneLine: true);
        }

        public UiElement RootElement => root;

        public UiElement FindElement(uint elementId) => root.FindById(elementId);

        private void SyncLiveElements()
        {
            if (hpFill != null)
                hpFill.SetMeterTarget(Vitals.MaxHealth > 0 ? Math.Clamp(Vitals.Health / (float)Vitals.MaxHealth, 0f, 1f) : 0f);
            if (stamFill != null)
                stamFill.SetMeterTarget(Vitals.MaxStamina > 0 ? Math.Clamp(Vitals.Stamina / (float)Vitals.MaxStamina, 0f, 1f) : 0f);
            if (manaFill != null)
                manaFill.SetMeterTarget(Vitals.MaxMana > 0 ? Math.Clamp(Vitals.Mana / (float)Vitals.MaxMana, 0f, 1f) : 0f);

            SyncHungerTickElement(hpMeter, Vitals.HealthFoodPool);
            SyncHungerTickElement(stamMeter, Vitals.StaminaFoodPool);
            SyncHungerTickElement(manaMeter, Vitals.ManaFoodPool);

            if (hpText != null)
            {
                if (Vitals.Health != lastHp || Vitals.MaxHealth != lastMaxHp)
                {
                    lastHp = Vitals.Health;
                    lastMaxHp = Vitals.MaxHealth;
                    cachedHpText = string.Create(CultureInfo.InvariantCulture, $"{Vitals.Health:N0}/{Vitals.MaxHealth:N0}");
                }
                hpText.Text = cachedHpText;
            }
            if (stamText != null)
            {
                if (Vitals.Stamina != lastStam || Vitals.MaxStamina != lastMaxStam)
                {
                    lastStam = Vitals.Stamina;
                    lastMaxStam = Vitals.MaxStamina;
                    cachedStamText = string.Create(CultureInfo.InvariantCulture, $"{Vitals.Stamina:N0}/{Vitals.MaxStamina:N0}");
                }
                stamText.Text = cachedStamText;
            }
            if (manaText != null)
            {
                if (Vitals.Mana != lastMana || Vitals.MaxMana != lastMaxMana)
                {
                    lastMana = Vitals.Mana;
                    lastMaxMana = Vitals.MaxMana;
                    cachedManaText = string.Create(CultureInfo.InvariantCulture, $"{Vitals.Mana:N0}/{Vitals.MaxMana:N0}");
                }
                manaText.Text = cachedManaText;
            }

            if (radarCoords != null)
                radarCoords.Text = CoordinatesText;

            if (chatInputBox != null)
                chatInputBox.Text = Chat.FormatInputWithCaret(ChatFocused);
            if (chatUnreadArrow != null)
                chatUnreadArrow.Visible = Chat.ActiveTab.ScrollOffset > 0 && Chat.ActiveTab.HasUnread;
            for (var i = 0; i < chatLampButtons.Length; i++)
            {
                var lamp = chatLampButtons[i];
                if (lamp == null || i + 1 >= Chat.Tabs.Count)
                    continue;
                var lit = Chat.ActiveTabIndex == i + 1 || Chat.Tabs[i + 1].HasUnread;
                const uint LampLitState = 0x10000006u;
                var desiredState = lit && lamp.HasState(LampLitState) ? LampLitState : UiElement.StateNormal;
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
                var fill = targetHealthEl.FindById(MeterFillId) ?? targetHealthEl;
                fill.SetMeterTarget(Math.Clamp(TargetHealthFraction, 0f, 1f));
            }
            if (targetItemManaEl != null)
            {
                targetItemManaEl.Visible = showItemMana;
                if (showItemMana)
                {
                    var fill = targetItemManaEl.FindById(MeterFillId) ?? targetItemManaEl;
                    fill.SetMeterTarget(Math.Clamp(TargetItemManaFraction.Value, 0f, 1f));
                }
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
            if (mapPanel != null)
            {
                if (panelsBody == null)
                    mapPanel.Visible = ShowPanelsDock && ActiveTab == HudPanelTab.Map;
                if (ShowPanelsDock && ActiveTab == HudPanelTab.Map)
                    SyncTreasureMapElements();
            }

            SyncExamineElements();
            SyncTradeElements();
        }

        private void SyncExamineElements()
        {
            if (examinePanel == null)
                return;

            examinePanel.Visible = ShowExaminePanel && CurrentExamine != null;
            if (CurrentExamine == null)
                return;

            if (!ReferenceEquals(CurrentExamine, lastExamineData))
            {
                if (lastExamineData == null || CurrentExamine.ObjectId != lastExamineData.ObjectId)
                    examineScrollOffset = 0;
                lastExamineData = CurrentExamine;
                inscriptionEditText = CurrentExamine.Inscription ?? string.Empty;
                InscriptionFocused = false;
            }

            if (examineTitleEl != null)
                examineTitleEl.Text = CurrentExamine.DisplayTitle;
            if (examineIconEl != null)
                examineIconEl.ImageTextureId = ResolveIcon(CurrentExamineIcon);

            var kind = CurrentExamine.EffectiveKind;
            if (examineItemPage != null)
                examineItemPage.Visible = kind == AppraisalKind.Item;
            if (examineCreaturePage != null)
                examineCreaturePage.Visible = kind == AppraisalKind.Creature;
            if (examineSpellPage != null)
                examineSpellPage.Visible = kind == AppraisalKind.Spell;

            if (kind == AppraisalKind.Item)
            {
                if (examineInscriptionEl != null)
                {
                    var showBox = CurrentExamine.CanEditInscription || !string.IsNullOrEmpty(CurrentExamine.Inscription);
                    examineInscriptionEl.Visible = showBox;
                    if (showBox)
                    {
                        var text = InscriptionFocused ? inscriptionEditText + "|" : inscriptionEditText;
                        var isEmptyPlaceholder = !InscriptionFocused && string.IsNullOrEmpty(inscriptionEditText) && CurrentExamine.CanEditInscription;
                        examineInscriptionEl.Text = isEmptyPlaceholder ? "<Inscribe here>" : text;
                        var state = isEmptyPlaceholder && examineInscriptionEl.HasState(ExamineInscriptionPlaceholderState)
                            ? ExamineInscriptionPlaceholderState
                            : UiElement.StateNormal;
                        examineInscriptionEl.SetState(state);
                    }
                }
                if (examineSignatureEl != null)
                {
                    var hasScribe = !string.IsNullOrEmpty(CurrentExamine.ScribeName);
                    examineSignatureEl.Visible = hasScribe;
                    examineSignatureEl.Text = hasScribe ? $"--{CurrentExamine.ScribeName}" : string.Empty;
                }
            }
            else if (kind == AppraisalKind.Creature)
            {
                if (examineCreatureLevelEl != null)
                    examineCreatureLevelEl.Text = CurrentExamine.Level.HasValue ? CurrentExamine.Level.Value.ToString() : "???";
                if (examineCreatureSubpanelEl != null)
                    examineCreatureSubpanelEl.Visible = !CurrentExamine.IsPlayer;
                if (examineCreatureSpeciesEl != null)
                    examineCreatureSpeciesEl.Text = CurrentExamine.Species ?? string.Empty;
                if (examineCharSubpanelEl != null)
                    examineCharSubpanelEl.Visible = CurrentExamine.IsPlayer;
                if (examineCharHeritageEl != null)
                    examineCharHeritageEl.Text = CurrentExamine.Heritage ?? string.Empty;
                if (examineCharProfessionEl != null)
                    examineCharProfessionEl.Text = CurrentExamine.Profession ?? string.Empty;
                if (examineCharPkEl != null)
                    examineCharPkEl.Text = CurrentExamine.PkStatusText ?? string.Empty;
                if (examineCharAllegianceEl != null)
                    examineCharAllegianceEl.Text = CurrentExamine.AllegianceName ?? string.Empty;
            }
            else if (kind == AppraisalKind.Spell)
            {
                if (examineSpellSchoolEl != null)
                    examineSpellSchoolEl.Text = !string.IsNullOrEmpty(CurrentExamine.SpellSchoolName) ? $"School: {CurrentExamine.SpellSchoolName}" : string.Empty;
                if (examineSpellIconEl != null)
                    examineSpellIconEl.ImageTextureId = ResolveIcon(CurrentExamineIcon);
                if (examineSpellManaEl != null)
                    examineSpellManaEl.Text = $"Mana: {CurrentExamine.SpellManaCost}";
                if (examineSpellDurationEl != null)
                    examineSpellDurationEl.Text = !string.IsNullOrEmpty(CurrentExamine.SpellDurationText) ? $"Duration: {CurrentExamine.SpellDurationText}" : string.Empty;
                if (examineSpellRangeEl != null)
                    examineSpellRangeEl.Text = !string.IsNullOrEmpty(CurrentExamine.SpellRangeText) ? $"Range: {CurrentExamine.SpellRangeText}" : string.Empty;
            }
        }

        private void SyncBookElements()
        {
            if (bookTitleEl != null)
                bookTitleEl.Text = Book.Title;
            if (bookPageNumEl != null)
                bookPageNumEl.Text = Book.Pages.Count > 0 ? $"Page {Book.CurrentPageIndex + 1}" : "Page 1";
            if (bookAuthorEl != null)
            {
                var page = Book.CurrentPage;
                bookAuthorEl.Text = page != null && !page.IgnoreAuthor && !string.IsNullOrWhiteSpace(page.AuthorName)
                    ? $"- {page.AuthorName}"
                    : string.Empty;
            }
            if (bookPrevBtn != null && !ReferenceEquals(pressedElement, bookPrevBtn))
            {
                var state = Book.IsOpen && Book.CurrentPageIndex > 0 ? UiElement.StateNormal : UiElement.StateDisabled;
                if (bookPrevBtn.HasState(state))
                    bookPrevBtn.SetState(state);
            }
            if (bookNextBtn != null && !ReferenceEquals(pressedElement, bookNextBtn))
            {
                var canAdvance = Book.IsOpen && (Book.CurrentPageIndex + 1 < Book.Pages.Count || Book.CanAddPage);
                var state = canAdvance ? UiElement.StateNormal : UiElement.StateDisabled;
                if (bookNextBtn.HasState(state))
                    bookNextBtn.SetState(state);
            }
            if (activeDropdown != null && ReferenceEquals(activeDropdown.Anchor, bookPageMenuEl) && (!Book.IsOpen || !ShowPanelsDock || ActiveTab != HudPanelTab.Book))
                CloseDropdown();
        }

        private void SyncTradeElements()
        {
            if (tradePanel == null)
                return;

            tradePanel.Visible = Trade.Visible;
            if (!Trade.Visible)
                return;

            var partnerName = tradePanel.FindById(TradePartnerNameId);
            if (partnerName != null)
                partnerName.Text = Trade.PartnerName;
            var partnerTotal = tradePanel.FindById(TradePartnerTotalId);
            if (partnerTotal != null)
                partnerTotal.Text = $"Total Items: {Trade.PartnerItems.Count}";
            var selfTotal = tradePanel.FindById(TradeSelfTotalId);
            if (selfTotal != null)
                selfTotal.Text = $"Total Items: {Trade.SelfItems.Count}";
            var acceptBtn = tradePanel.FindById(TradeAcceptButtonId);
            if (acceptBtn != null && !ReferenceEquals(pressedElement, acceptBtn))
                acceptBtn.SetState(Trade.TradeButtonState);
            tradePanel.FindById(TradePartnerIndicatorId)?.SetState(Trade.PartnerIndicatorState);

            PopulateTradeSlots(tradePartnerListEl, Trade.PartnerItems);
            PopulateTradeSlots(tradeSelfListEl, Trade.SelfItems);
        }

        private void PopulateTradeSlots(UiElement listEl, List<HudItemEntry> items)
        {
            if (listEl == null || listEl.Children.Count == 0)
                return;

            for (var s = 0; s < listEl.Children.Count; s++)
            {
                var slot = listEl.Children[s];
                if (s < items.Count)
                {
                    var item = items[s];
                    UiElement.SetItemSlotContent(
                        slot,
                        ResolveIcon(item.Icon),
                        stackCount: item.StackCount,
                        tooltip: FormatItemTooltip(item));
                }
                else
                    UiElement.ResetItemSlotEmpty(slot);
            }
        }

        // CustomDM hunger-ticks patch (0x80AC80): moves element 0x10000700 along each vital meter to clamp(pool/1000) * (meterW - tickW).
        private void SyncHungerTickElement(UiElement meter, float foodPool)
        {
            if (meter == null)
                return;

            var tick = meter.FindById(HungerTickElementId);
            if (tick == null)
                return;

            if (!Flags.ShowHungerTicks || foodPool <= 0f)
            {
                tick.Visible = false;
                return;
            }

            var frac = Math.Clamp(foodPool / 1000f, 0f, 1f);
            var span = Math.Max(0, meter.AuthoredWidth - tick.AuthoredWidth);
            tick.AuthoredX = (int)MathF.Floor(span * frac);
            tick.AuthoredY = 0;
            tick.Visible = true;
        }

        private void DrawFallbackHungerTick(UiElement meter, float foodPool, UiDrawList list, UiRect clip)
        {
            if (!Flags.ShowHungerTicks || foodPool <= 0f || meter.FindById(HungerTickElementId) != null)
                return;

            var frac = Math.Clamp(foodPool / 1000f, 0f, 1f);
            var x = meter.Bounds.X + (int)MathF.Floor(Math.Max(0, meter.Bounds.Width - 2) * frac);
            list.AddSolid(new UiRect(x, meter.Bounds.Y, 2, meter.Bounds.Height), new UiColor(255, 225, 110, 235), clip);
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

        private uint ResolveIcon(ItemIconSpec spec) =>
            currentIconResolver != null ? currentIconResolver(spec) : spec.IconId;

        private void SyncInventoryElements()
        {
            ApplyPaperdollSlotVisibility();

            if (invTitleEl != null)
                invTitleEl.Text = $"Inventory of {CharacterName}";

            var viewingSidePack = ActiveInventoryContainerId != 0 && ActiveInventoryContainerId != MainPackId;
            var activePack = viewingSidePack ? sidePacks.Find(p => p.ObjectId == ActiveInventoryContainerId) : null;
            if (invContentsEl != null)
                invContentsEl.Text = activePack != null ? $"Contents of {activePack.Name}" : "Contents of Backpack";
            if (invBurdenTextEl != null)
                invBurdenTextEl.Text = $"{Math.Clamp(BurdenPercent, 0, 300)}%";
            if (invBurdenMeterEl != null)
                invBurdenMeterEl.FillFraction = Math.Clamp(BurdenPercent / 300f, 0f, 1f);

            var draggedId = activeItemDrag?.Item.ObjectId ?? 0u;
            var dragHoverEl = activeItemDrag.HasValue && TryFindItemSlotAt(lastMouseX, lastMouseY, out var hoverHit) ? hoverHit.SlotElement : null;

            if (invTopContainerEl != null && invTopContainerEl.Children.Count > 0)
            {
                var mainSlot = invTopContainerEl.Children[0];
                var mainPackIcon = ResolveIcon(new ItemIconSpec(0, IsPlayer: true));
                var dragAccept = ReferenceEquals(mainSlot, dragHoverEl) ? UiElement.DragAcceptStateIntoContainer : 0u;
                UiElement.SetItemSlotContent(
                    mainSlot,
                    mainPackIcon,
                    selected: !viewingSidePack,
                    openContainer: !viewingSidePack,
                    capacityFraction: inventoryItems.Count > 0 ? Math.Clamp(inventoryItems.Count / 102f, 0f, 1f) : null,
                    dragAcceptState: dragAccept,
                    tooltip: "Main Backpack");
            }

            if (invSidePacksEl != null && invSidePacksEl.Children.Count > 0)
            {
                for (var i = 0; i < invSidePacksEl.Children.Count; i++)
                {
                    var slot = invSidePacksEl.Children[i];
                    if (i < sidePacks.Count)
                    {
                        var pack = sidePacks[i];
                        var isOpen = pack.ObjectId == ActiveInventoryContainerId;
                        var dragAccept = ReferenceEquals(slot, dragHoverEl) && pack.ObjectId != draggedId ? UiElement.DragAcceptStateIntoContainer : 0u;
                        UiElement.SetItemSlotContent(
                            slot,
                            ResolveIcon(pack.Icon),
                            selected: pack.Selected || isOpen,
                            openContainer: isOpen,
                            capacityFraction: pack.CapacityFraction,
                            ghosted: pack.ObjectId == draggedId,
                            dragAcceptState: dragAccept,
                            tooltip: pack.Name);
                    }
                    else
                    {
                        UiElement.ResetItemSlotEmpty(slot);
                        if (ReferenceEquals(slot, dragHoverEl) && activeItemDrag.HasValue && activeItemDrag.Value.Item.IsContainer)
                            ShowEmptySlotDragAccept(slot, UiElement.DragAcceptStateAccept);
                    }
                }
            }

            var activeItems = GetActiveInventoryItems();
            if (invItemGridEl != null && invItemGridEl.Children.Count > 0)
            {
                var cols = GetGridColumns(invItemGridEl);
                var startIndex = invScrollRow * cols;
                for (var i = 0; i < invItemGridEl.Children.Count; i++)
                {
                    var slot = invItemGridEl.Children[i];
                    var itemIdx = startIndex + i;
                    if (itemIdx < activeItems.Count)
                    {
                        var item = activeItems[itemIdx];
                        var dragAccept = ReferenceEquals(slot, dragHoverEl) && item.ObjectId != draggedId
                            ? (item.IsContainer ? UiElement.DragAcceptStateIntoContainer : UiElement.DragAcceptStateAccept)
                            : 0u;
                        UiElement.SetItemSlotContent(
                            slot,
                            ResolveIcon(item.Icon),
                            selected: item.Selected,
                            openContainer: false,
                            stackCount: item.StackCount,
                            capacityFraction: item.CapacityFraction,
                            structureFraction: item.StructureFraction,
                            ghosted: item.ObjectId == draggedId,
                            dragAcceptState: dragAccept,
                            tooltip: FormatItemTooltip(item));
                    }
                    else
                    {
                        UiElement.ResetItemSlotEmpty(slot);
                        if (ReferenceEquals(slot, dragHoverEl))
                            ShowEmptySlotDragAccept(slot, UiElement.DragAcceptStateAccept);
                    }
                }
            }

            foreach (var (slotList, mask, label) in paperdollSlots)
            {
                if (!slotList.Visible || slotList.Children.Count == 0)
                    continue;

                var slot = slotList.Children[0];
                var worn = FindEquippedForSlot(mask);
                if (worn != null)
                {
                    var dragAccept = ReferenceEquals(slot, dragHoverEl) && worn.ObjectId != draggedId ? UiElement.DragAcceptStateAccept : 0u;
                    UiElement.SetItemSlotContent(
                        slot,
                        ResolveIcon(worn.Icon),
                        selected: worn.Selected,
                        stackCount: worn.StackCount,
                        structureFraction: worn.StructureFraction,
                        ghosted: worn.ObjectId == draggedId,
                        dragAcceptState: dragAccept,
                        tooltip: FormatItemTooltip(worn));
                }
                else
                {
                    UiElement.ResetItemSlotEmpty(slot);
                    slot.TooltipText = label;
                    if (ReferenceEquals(slot, dragHoverEl))
                        ShowEmptySlotDragAccept(slot, UiElement.DragAcceptStateAccept);
                }
            }
        }

        private void SyncGroundContainerElements()
        {
            if (!salvageHostedInEnvPanel && salvagePage != null)
            {
                salvagePage.Visible = Salvage.IsOpen;
                if (Salvage.IsOpen)
                    SyncSalvageElements();
            }
            if (!slumlordHostedInEnvPanel && slumlordPage != null)
            {
                slumlordPage.Visible = Slumlord.IsOpen;
                if (Slumlord.IsOpen)
                    SyncSlumlordElements();
            }

            if (envPanel == null)
                return;

            // Retail gmEnvPanelUI enforces mutual exclusion by closing previously open env panels instead of masking them underneath.
            var activeEnv = 0;
            if (tradeHostedInEnvPanel && Trade.Visible)
                activeEnv = 1;
            else if (slumlordHostedInEnvPanel && Slumlord.IsOpen && slumlordPage != null)
                activeEnv = 2;
            else if (salvageHostedInEnvPanel && Salvage.IsOpen && salvagePage != null)
                activeEnv = 3;
            else if (Vendor.IsOpen && vendorPage != null)
                activeEnv = 4;
            else if (GroundContainer.IsOpen && groundContainerPage != null)
                activeEnv = 5;

            if (activeEnv != 0 && activeEnv != lastActiveEnvPanel)
            {
                if (activeEnv != 2 && Slumlord.IsOpen)
                    CloseSlumlordPanel(notify: true);
                if (activeEnv != 3 && Salvage.IsOpen)
                    CloseSalvagePanel(notify: true);
                if (activeEnv != 4 && Vendor.IsOpen)
                    CloseVendor(confirmIfBasketsNonEmpty: false);
                if (activeEnv != 5 && GroundContainer.IsOpen)
                    CloseGroundContainer(notify: true);
            }
            lastActiveEnvPanel = activeEnv;

            var showTrade = activeEnv == 1;
            var showSlumlord = activeEnv == 2;
            var showSalvage = activeEnv == 3;
            var showVendor = activeEnv == 4;
            var showGround = activeEnv == 5;
            envPanel.Visible = activeEnv != 0;

            if (groundContainerPage != null)
                groundContainerPage.Visible = showGround;
            if (vendorPage != null)
                vendorPage.Visible = showVendor;
            if (tradeHostedInEnvPanel && tradePanel != null)
                tradePanel.Visible = showTrade;
            if (salvageHostedInEnvPanel && salvagePage != null)
                salvagePage.Visible = showSalvage;
            if (slumlordHostedInEnvPanel && slumlordPage != null)
                slumlordPage.Visible = showSlumlord;

            if (showSlumlord)
            {
                SyncSlumlordElements();
                return;
            }
            if (showSalvage)
            {
                SyncSalvageElements();
                return;
            }
            if (showVendor)
            {
                SyncVendorElements();
                return;
            }
            if (activeDropdown != null && ReferenceEquals(activeDropdown.Anchor, vendorCategoryMenuEl))
                CloseDropdown();
            if (!showGround)
                return;
            var draggedId = activeItemDrag?.Item.ObjectId ?? 0u;
            var dragHoverEl = activeItemDrag.HasValue && TryFindItemSlotAt(lastMouseX, lastMouseY, out var hoverHit) ? hoverHit.SlotElement : null;

            if (groundTopEl != null && groundTopEl.Children.Count > 0)
            {
                var topSlot = groundTopEl.Children[0];
                var rootItem = GroundContainer.RootContainer;
                var isRootOpen = GroundContainer.ActiveContainerId == GroundContainer.RootContainerId;
                var dragAccept = ReferenceEquals(topSlot, dragHoverEl) ? UiElement.DragAcceptStateIntoContainer : 0u;
                if (rootItem != null)
                    UiElement.SetItemSlotContent(
                        topSlot,
                        ResolveIcon(rootItem.Icon),
                        selected: isRootOpen,
                        openContainer: isRootOpen,
                        capacityFraction: rootItem.CapacityFraction,
                        dragAcceptState: dragAccept,
                        tooltip: rootItem.Name);
                else
                    UiElement.SetItemSlotContent(topSlot, 0, selected: isRootOpen, openContainer: isRootOpen, dragAcceptState: dragAccept, tooltip: "Container");
            }

            if (groundSubPacksEl != null && groundSubPacksEl.Children.Count > 0)
            {
                for (var i = 0; i < groundSubPacksEl.Children.Count; i++)
                {
                    var slot = groundSubPacksEl.Children[i];
                    if (i < GroundContainer.SubContainers.Count)
                    {
                        var sub = GroundContainer.SubContainers[i];
                        var isOpen = sub.ObjectId == GroundContainer.ActiveContainerId;
                        var dragAccept = ReferenceEquals(slot, dragHoverEl) && sub.ObjectId != draggedId ? UiElement.DragAcceptStateIntoContainer : 0u;
                        UiElement.SetItemSlotContent(
                            slot,
                            ResolveIcon(sub.Icon),
                            selected: sub.Selected || isOpen,
                            openContainer: isOpen,
                            capacityFraction: sub.CapacityFraction,
                            ghosted: sub.ObjectId == draggedId,
                            dragAcceptState: dragAccept,
                            tooltip: sub.Name);
                    }
                    else
                        UiElement.ResetItemSlotEmpty(slot);
                }
            }

            if (groundItemsEl != null && groundItemsEl.Children.Count > 0)
            {
                var cols = GetGridColumns(groundItemsEl);
                var startIndex = groundScrollRow * cols;
                for (var i = 0; i < groundItemsEl.Children.Count; i++)
                {
                    var slot = groundItemsEl.Children[i];
                    var itemIdx = startIndex + i;
                    if (itemIdx < GroundContainer.Items.Count)
                    {
                        var item = GroundContainer.Items[itemIdx];
                        var dragAccept = ReferenceEquals(slot, dragHoverEl) && item.ObjectId != draggedId ? UiElement.DragAcceptStateAccept : 0u;
                        UiElement.SetItemSlotContent(
                            slot,
                            ResolveIcon(item.Icon),
                            selected: item.Selected,
                            stackCount: item.StackCount,
                            capacityFraction: item.CapacityFraction,
                            structureFraction: item.StructureFraction,
                            ghosted: item.ObjectId == draggedId,
                            dragAcceptState: dragAccept,
                            tooltip: FormatItemTooltip(item));
                    }
                    else
                    {
                        UiElement.ResetItemSlotEmpty(slot);
                        if (ReferenceEquals(slot, dragHoverEl))
                            ShowEmptySlotDragAccept(slot, UiElement.DragAcceptStateAccept);
                    }
                }
            }
        }

        private void SyncToolbarShortcuts()
        {
            var draggedId = activeItemDrag?.Item.ObjectId ?? 0u;
            var dragHoverEl = activeItemDrag.HasValue && TryFindItemSlotAt(lastMouseX, lastMouseY, out var hoverHit) ? hoverHit.SlotElement : null;

            for (var i = 0; i < toolbarShortcutEls.Length; i++)
            {
                var host = toolbarShortcutEls[i];
                if (host == null || host.Children.Count == 0)
                    continue;

                var slot = host.Children[0];
                var entry = toolbarShortcuts[i];
                if (entry != null)
                {
                    var dragAccept = ReferenceEquals(slot, dragHoverEl) ? UiElement.DragAcceptStateAccept : 0u;
                    UiElement.SetItemSlotContent(
                        slot,
                        ResolveIcon(entry.Icon),
                        stackCount: entry.StackCount,
                        ghosted: activeItemDrag.HasValue && activeItemDrag.Value.Source == HudItemDragSource.ToolbarShortcut && activeItemDrag.Value.SourceSlotIndex == i && entry.ObjectId == draggedId,
                        shortcutNumeral: i + 1,
                        dragAcceptState: dragAccept,
                        tooltip: $"{i + 1}: {entry.Name}");
                }
                else
                {
                    UiElement.ResetItemSlotEmpty(slot);
                    if (ReferenceEquals(slot, dragHoverEl))
                        ShowEmptySlotDragAccept(slot, UiElement.DragAcceptStateAccept);
                }
            }
        }

        private static void ShowEmptySlotDragAccept(UiElement slot, uint state)
        {
            var dragEl = slot.FindById(UiElement.ItemSlotDragAcceptId);
            if (dragEl == null)
                return;

            UiElement.MarkItemSlotDirty(slot);
            dragEl.Visible = true;
            if (dragEl.HasState(state))
                dragEl.SetState(state);
        }

        private static string FormatItemTooltip(HudItemEntry item)
        {
            if (item == null)
                return null;
            return item.StackCount > 1 ? $"{item.Name} ({item.StackCount})" : item.Name;
        }

        private HudItemEntry FindEquippedForSlot(EquipMask slotMask)
        {
            foreach (var item in equippedItemList)
                if ((item.EquipSlot & slotMask) != 0)
                    return item;
            return null;
        }

        private void UpdateDesiredPowerFromSliderX(int x)
        {
            if (combatDesiredPowerEl == null || combatDesiredPowerEl.Bounds.Width <= 0)
                return;

            var frac = Math.Clamp((x - combatDesiredPowerEl.Bounds.X) / (float)combatDesiredPowerEl.Bounds.Width, 0f, 1f);
            if (MathF.Abs(frac - DesiredAttackPower) > 0.001f)
            {
                DesiredAttackPower = frac;
                DesiredAttackPowerChanged?.Invoke(frac);
            }
        }

        private void SyncCombatAndIndicatorElements()
        {
            if (stancePeaceEl != null)
                stancePeaceEl.Visible = CurrentCombatMode == CombatMode.NonCombat;
            if (stanceMeleeEl != null)
                stanceMeleeEl.Visible = CurrentCombatMode == CombatMode.Melee;
            if (stanceMissileEl != null)
            {
                stanceMissileEl.Visible = CurrentCombatMode == CombatMode.Missile;
                stanceMissileEl.Text = MissileAmmoCount is int ammo && ammo > 0 ? ammo.ToString() : string.Empty;
            }
            if (stanceMagicEl != null)
                stanceMagicEl.Visible = CurrentCombatMode == CombatMode.Magic;

            // Classic Combat Panel (<COMB> 0x100006B5 -> 0x1000005C) visible in Melee/Missile unless AdvancedCombatUi is on.
            var showClassicCombat = !AdvancedCombatUi && (CurrentCombatMode == CombatMode.Melee || CurrentCombatMode == CombatMode.Missile);
            if (combatWindowPage != null)
            {
                if (showClassicCombat)
                {
                    var state = CurrentCombatMode == CombatMode.Melee ? CombatStateMelee : CombatStateMissile;
                    if (combatWindowPage.HasState(state))
                        combatWindowPage.SetState(state);
                }
                combatWindowPage.Visible = showClassicCombat;
                if (combatRecklessnessEl != null)
                    combatRecklessnessEl.Visible = showClassicCombat && CurrentCombatMode == CombatMode.Melee && RecklessnessTrained;

                if (combatActualPowerEl != null)
                {
                    var level = activePowerBarMode == HudPowerBarMode.Combat ? powerBarLevel : 0f;
                    combatActualPowerEl.SetMeterTarget(Math.Clamp(level, 0f, 1f));
                }

                if (combatDesiredPowerEl != null)
                {
                    combatDesiredPowerEl.FillFraction = Math.Clamp(DesiredAttackPower, 0f, 1f);
                    var thumb = combatDesiredPowerEl.FindById(1u);
                    if (thumb != null)
                    {
                        var span = Math.Max(0, combatDesiredPowerEl.AuthoredWidth - thumb.AuthoredWidth);
                        thumb.AuthoredX = (int)MathF.Round(span * Math.Clamp(DesiredAttackPower, 0f, 1f));
                    }
                }

                SyncButtonSelected(combatHighBtn, SelectedAttackHeight == AttackHeight.High);
                SyncButtonSelected(combatMedBtn, SelectedAttackHeight == AttackHeight.Medium);
                SyncButtonSelected(combatLowBtn, SelectedAttackHeight == AttackHeight.Low);
                SyncButtonSelected(combatOptAutoRepeatEl, AutoRepeatAttackOption);
                SyncButtonSelected(combatOptAutoTargetEl, AutoTargetOption);
                SyncButtonSelected(combatOptKeepInViewEl, KeepTargetInViewOption);
            }

            if (combPanel != null)
            {
                SyncSpellcastingElements();
                combPanel.Visible = (combatWindowPage != null && combatWindowPage.Visible)
                    || (spellcastingPage != null && spellcastingPage.Visible);
            }

            // Floaty Power Bar (<PBAR> 0x10000613) handles AdvancedCombat & Jump (ignores plain Combat mode per retail).
            var showPbar = activePowerBarMode == HudPowerBarMode.AdvancedCombat || activePowerBarMode == HudPowerBarMode.Jump;
            if (powerBarPanel != null)
            {
                powerBarPanel.Visible = showPbar;
                if (showPbar)
                {
                    var state = activePowerBarMode == HudPowerBarMode.Jump
                        ? PowerBarStateJump
                        : CurrentCombatMode == CombatMode.Melee ? PowerBarStateAdvMelee : PowerBarStateAdvOther;
                    if (powerBarPanel.HasState(state))
                        powerBarPanel.SetState(state);
                    if (powerBarRecklessnessEl != null)
                        powerBarRecklessnessEl.Visible = activePowerBarMode == HudPowerBarMode.AdvancedCombat && CurrentCombatMode == CombatMode.Melee && RecklessnessTrained;
                    if (powerBarMeterEl != null)
                        powerBarMeterEl.SetMeterTarget(Math.Clamp(powerBarLevel, 0f, 1f));
                    if (powerBarTextEl != null)
                        powerBarTextEl.Text = activePowerBarMode == HudPowerBarMode.Jump ? "Jump" : CurrentCombatMode == CombatMode.Missile ? "Accuracy" : "Power";
                }
            }

            SyncIndicatorAndSpellbookElements();
        }

        private void SyncSpellcastingElements()
        {
            if (spellcastingPage == null)
                return;

            var showMagic = CurrentCombatMode == CombatMode.Magic;
            spellcastingPage.Visible = showMagic;
            if (!showMagic)
                return;

            for (var i = 0; i < spellbarTabButtons.Length; i++)
            {
                var active = i == ActiveSpellBarIndex;
                SyncButtonSelected(spellbarTabButtons[i], active);
                if (spellbarTabPages[i] != null)
                    spellbarTabPages[i].Visible = active;
                if (spellbarTabScrolls[i] != null)
                    spellbarTabScrolls[i].Visible = active;
            }

            // Populate active spellbar's real UIElement_ItemList child slots (0x10000341) so background grid, spell icons, selection ring, and 1..9 numerals render cleanly.
            var activeList = ActiveSpellBarIndex >= 0 && ActiveSpellBarIndex < spellbarTabLists.Length ? spellbarTabLists[ActiveSpellBarIndex] : null;
            if (activeList != null && activeList.Children.Count > 0)
            {
                var drawable = GetDrawableSpellBar(ActiveSpellBarIndex);
                var slotCount = activeList.Children.Count;
                spellbarScrollOffset = Math.Clamp(spellbarScrollOffset, 0, Math.Max(0, drawable.Count - slotCount));
                for (var s = 0; s < slotCount; s++)
                {
                    var slot = activeList.Children[s];
                    var idx = spellbarScrollOffset + s;
                    if (idx < drawable.Count)
                    {
                        var spellId = drawable[idx];
                        var entry = spellbookById.GetValueOrDefault(spellId & 0xFFFFu);
                        var isDragged = activeSpellDrag.HasValue && activeSpellDrag.Value.FromSpellbar && activeSpellDrag.Value.SourceBarIndex == ActiveSpellBarIndex && activeSpellDrag.Value.SourceSlotIndex == idx;
                        var isSelected = !EndowmentSelected && (SelectedSpellBarSpellId & 0xFFFFu) == (spellId & 0xFFFFu);
                        var tip = entry == null ? null : entry.ManaCost > 0 ? $"{entry.Name} ({entry.ManaCost} Mana)" : entry.Name;
                        UiElement.SetItemSlotContent(
                            slot,
                            entry?.IconId ?? 0u,
                            selected: isSelected,
                            ghosted: isDragged,
                            shortcutNumeral: idx < 9 ? idx + 1 : 0,
                            tooltip: tip);
                        visibleSpellbarSlots.Add((slot, default, spellId, idx));
                    }
                    else
                        UiElement.ResetItemSlotEmpty(slot);
                }
            }

            if (spellcastingEndowmentEl != null)
            {
                var hasEndow = CurrentEndowment.HasValue;
                spellcastingEndowmentEl.Visible = hasEndow;
                if (hasEndow)
                {
                    var endow = CurrentEndowment.Value;
                    if (spellcastingEndowmentUnderlayEl != null)
                        spellcastingEndowmentUnderlayEl.ImageTextureId = endow.SpellIconId;
                    if (spellcastingEndowmentOverlayEl != null)
                        spellcastingEndowmentOverlayEl.ImageTextureId = ResolveIcon(endow.ItemIcon);
                    if (spellcastingEndowmentSelectedEl != null)
                        spellcastingEndowmentSelectedEl.Visible = EndowmentSelected;
                    spellcastingEndowmentEl.TooltipText = $"{endow.ItemName} ({endow.SpellName})\nDouble-click to cast this spell";
                }
            }

            var hasAnySpell = CurrentEndowment.HasValue;
            if (!hasAnySpell)
                for (var i = 0; i < spellBars.Length; i++)
                    if (GetDrawableSpellBar(i).Count > 0)
                    {
                        hasAnySpell = true;
                        break;
                    }

            string caption = string.Empty;
            string castTip;
            var castEnabled = false;
            var hasTarget = !string.IsNullOrEmpty(TargetName);
            if (EndowmentSelected && CurrentEndowment.HasValue)
            {
                var endow = CurrentEndowment.Value;
                caption = $"{endow.ItemName} ({endow.SpellName})";
                var needsTarget = endow.TargetType != ItemType.None && !endow.IsSelfTargeted;
                if (!needsTarget)
                {
                    castTip = $"USE the {endow.ItemName}";
                    castEnabled = true;
                }
                else if (!hasTarget)
                    castTip = $"You must select a target for {endow.ItemName}";
                else if (!IsSelectedSpellTargetCompatible)
                    castTip = $"You must select an appropriate target for {endow.ItemName}";
                else
                {
                    castTip = $"USE the {endow.ItemName} on {TargetName}";
                    castEnabled = true;
                }
            }
            else if (SelectedSpellBarSpellId != 0 && spellbookById.TryGetValue(SelectedSpellBarSpellId & 0xFFFFu, out var selSpell))
            {
                caption = selSpell.Name;
                if (!SelectedSpellRequiresTarget)
                {
                    castTip = $"CAST {selSpell.Name}";
                    castEnabled = true;
                }
                else if (!hasTarget)
                    castTip = $"You must select a target for {selSpell.Name}";
                else if (!IsSelectedSpellTargetCompatible)
                    castTip = $"You must select an appropriate target for {selSpell.Name}";
                else
                {
                    castTip = $"CAST {selSpell.Name} on {TargetName}";
                    castEnabled = true;
                }
            }
            else
                castTip = hasAnySpell ? "Select a spell to cast" : "You have no spells ready to cast";

            if (spellcastingCaptionEl != null)
                spellcastingCaptionEl.Text = caption;
            if (spellcastingCastBtn != null)
            {
                if (!ReferenceEquals(pressedElement, spellcastingCastBtn))
                {
                    var state = castEnabled ? UiElement.StateNormal : UiElement.StateDisabled;
                    if (spellcastingCastBtn.HasState(state))
                        spellcastingCastBtn.SetState(state);
                }
                spellcastingCastBtn.TooltipText = castTip;
            }
        }

        private void SyncIndicatorAndSpellbookElements()
        {
            if (linkLampEl != null)
            {
                var silence = SecondsSinceLastServerPacket;
                uint linkState;
                if (silence <= 5.0)
                    linkState = LinkStateGood;
                else if (silence <= 20.0)
                    linkState = LinkStateYellow;
                else if (silence <= 40.0)
                    linkState = ((int)(hudElapsedSeconds / 0.75) & 1) == 0 ? LinkStateYellow : LinkStateWarn;
                else
                    linkState = LinkStateDead;

                if (linkLampEl.HasState(linkState))
                    linkLampEl.SetState(linkState);
                linkLampEl.TooltipText = silence <= 5.0 ? "Connection: Good" : $"Connection silence: {silence:F0}s";
            }

            if (buffsLampEl != null)
            {
                var state = beneficialEnchantments.Count > 0 ? UiElement.StateNormal : UiElement.StateDisabled;
                if (buffsLampEl.HasState(state))
                    buffsLampEl.SetState(state);
                buffsLampEl.TooltipText = beneficialEnchantments.Count > 0
                    ? $"Beneficial Enchantments ({beneficialEnchantments.Count})"
                    : "No Beneficial Enchantments";
            }

            if (debuffsLampEl != null)
            {
                var state = harmfulEnchantments.Count > 0 ? UiElement.StateNormal : UiElement.StateDisabled;
                if (debuffsLampEl.HasState(state))
                    debuffsLampEl.SetState(state);
                debuffsLampEl.TooltipText = harmfulEnchantments.Count > 0
                    ? $"Harmful Enchantments ({harmfulEnchantments.Count})"
                    : "No Harmful Enchantments";
            }

            if (vitaeLampEl != null)
            {
                var hasPenalty = VitaeMultiplier < 1f;
                var state = hasPenalty ? UiElement.StateNormal : UiElement.StateDisabled;
                if (vitaeLampEl.HasState(state))
                    vitaeLampEl.SetState(state);
                vitaeLampEl.TooltipText = hasPenalty ? $"Vitae Penalty: {VitaePenaltyPercent}%" : "Vitae: Full Strength";
            }

            if (burdenLampEl != null)
            {
                var state = BurdenPercent >= 200 ? BurdenStateWayOver : BurdenPercent >= 100 ? BurdenStateOver : BurdenStateUnder;
                if (burdenLampEl.HasState(state))
                    burdenLampEl.SetState(state);
                burdenLampEl.TooltipText = $"Burden: {BurdenPercent}%";
            }

            if (miniGameLampEl != null)
            {
                var state = MiniGameActive ? UiElement.StateNormal : UiElement.StateDisabled;
                if (miniGameLampEl.HasState(state))
                    miniGameLampEl.SetState(state);
            }

            if (vitaeTextEl != null)
                vitaeTextEl.Text = VitaePanelText;

            SyncEffectsInfoText(buffsInfoEl, beneficialEnchantments, selectedBuffSpellId);
            SyncEffectsInfoText(debuffsInfoEl, harmfulEnchantments, selectedDebuffSpellId);

            foreach (var (tabKey, tabBtn) in toolbarTabButtons)
                SyncButtonSelected(tabBtn, ShowPanelsDock && ActiveTab == tabKey);

            foreach (var (btn, bit) in spellbookFilterButtons)
                SyncButtonSelected(btn, (SpellbookFilterMask & bit) != 0);

            if (spellbookDeleteBtn != null)
            {
                var state = SelectedSpellbookSpellId != 0 ? UiElement.StateNormal : UiElement.StateDisabled;
                if (spellbookDeleteBtn.HasState(state))
                    spellbookDeleteBtn.SetState(state);
            }

            SyncCharacterPanels();
            SyncSocialPanels();
            SyncRadarOverlay();
            SyncMapPanel();
            SyncQuestPanels();
            SyncOptionsPanels();
            SyncKeyboardModal();
            SyncBarberModal();
        }

        private static void SyncEffectsInfoText(UiElement infoEl, List<HudEnchantmentEntry> list, uint selectedId)
        {
            if (infoEl == null)
                return;

            if (list.Count == 0)
            {
                infoEl.Text = "NO SPELLS";
                return;
            }

            var selected = selectedId != 0 ? list.Find(e => e.SpellId == selectedId) : null;
            if (selected == null)
            {
                infoEl.Text = "SELECT A SPELL";
                return;
            }

            infoEl.Text = string.IsNullOrEmpty(selected.Description)
                ? selected.Name
                : $"{selected.Name}\n\n{selected.Description}";
        }

        private string ResolveDynamicTooltip(int x, int y)
        {
            foreach (var (slot, fallbackRect, spellId, _) in visibleSpellbarSlots)
                if (HitSlotOrRect(slot, fallbackRect, x, y, out _) && spellbookById.TryGetValue(spellId & 0xFFFFu, out var sb))
                    return sb.ManaCost > 0 ? $"{sb.Name} ({sb.ManaCost} Mana)" : sb.Name;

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

        private void HandleSpellClick(HudSpellDragPayload clicked)
        {
            if (clicked.FromSpellbar)
            {
                var isDouble = hudElapsedSeconds - lastSpellbarClickTime <= 0.45 && lastSpellbarClickSpellId == clicked.SpellId;
                lastSpellbarClickTime = isDouble ? -10.0 : hudElapsedSeconds;
                lastSpellbarClickSpellId = clicked.SpellId;
                EndowmentSelected = false;
                SelectedSpellBarSpellId = clicked.SpellId;
                if (isDouble)
                    SpellCastRequested?.Invoke(clicked.SpellId);
                return;
            }

            var isBookDouble = hudElapsedSeconds - lastSpellbookClickTime <= 0.45 && lastSpellbookClickSpellId == clicked.SpellId;
            lastSpellbookClickTime = isBookDouble ? -10.0 : hudElapsedSeconds;
            lastSpellbookClickSpellId = clicked.SpellId;
            SelectedSpellbookSpellId = clicked.SpellId;
            // Retail SpellbookPanel double-click adds the spell to the active spellbar tab if not already present there.
            if (isBookDouble && !spellBars[ActiveSpellBarIndex].Exists(id => (id & 0xFFFFu) == (clicked.SpellId & 0xFFFFu)))
                SpellAddedToBar?.Invoke(clicked.SpellId, ActiveSpellBarIndex, -1);
        }

        private void ResolveSpellDrop(HudSpellDragPayload payload, int x, int y)
        {
            // 1. Dropped onto a toolbar shortcut slot 1..9.
            if (TryFindItemSlotAt(x, y, out var shortcutHit) && shortcutHit.Source == HudItemDragSource.ToolbarShortcut)
            {
                SpellDroppedOnShortcut?.Invoke(payload.SpellId, shortcutHit.SlotIndex);
                return;
            }

            // 2. Dropped onto the SpellcastingPanel (<COMB> -> 0x10000061): tab button, spell slot, or background.
            if (combPanel != null && combPanel.Visible && spellcastingPage != null && spellcastingPage.Visible && combPanel.Bounds.Contains(x, y))
            {
                var baseId = payload.SpellId & 0xFFFFu;
                for (var i = 0; i < spellbarTabButtons.Length; i++)
                    if (spellbarTabButtons[i] != null && spellbarTabButtons[i].Visible && spellbarTabButtons[i].Bounds.Contains(x, y))
                    {
                        if (payload.FromSpellbar && payload.SourceBarIndex == i)
                            return;
                        if (payload.FromSpellbar)
                            SpellRemovedFromBar?.Invoke(payload.SpellId, payload.SourceBarIndex);
                        if (!spellBars[i].Exists(id => (id & 0xFFFFu) == baseId))
                            SpellAddedToBar?.Invoke(payload.SpellId, i, -1);
                        return;
                    }

                foreach (var (slot, fallbackRect, _, slotIdx) in visibleSpellbarSlots)
                    if (HitSlotOrRect(slot, fallbackRect, x, y, out var rect))
                    {
                        if (!payload.FromSpellbar && spellBars[ActiveSpellBarIndex].Exists(id => (id & 0xFFFFu) == baseId))
                            return;
                        var insertIdx = x >= rect.X + rect.Width / 2 ? slotIdx + 1 : slotIdx;
                        if (payload.FromSpellbar && payload.SourceBarIndex == ActiveSpellBarIndex && payload.SourceSlotIndex < insertIdx)
                            insertIdx--;
                        SpellAddedToBar?.Invoke(payload.SpellId, ActiveSpellBarIndex, Math.Max(0, insertIdx));
                        return;
                    }

                var activeList = spellbarTabLists[ActiveSpellBarIndex];
                if ((activeList != null && activeList.Visible && activeList.Bounds.Contains(x, y))
                    || (spellcastingBackgroundEl != null && spellcastingBackgroundEl.Visible && spellcastingBackgroundEl.Bounds.Contains(x, y)))
                {
                    if (!spellBars[ActiveSpellBarIndex].Exists(id => (id & 0xFFFFu) == baseId))
                        SpellAddedToBar?.Invoke(payload.SpellId, ActiveSpellBarIndex, -1);
                    return;
                }
            }

            // 3. Dragging a spell off the spellbar removes it from that bar (retail 0x01E4).
            if (payload.FromSpellbar && payload.SourceBarIndex >= 0 && payload.SourceBarIndex < spellBars.Length)
                SpellRemovedFromBar?.Invoke(payload.SpellId, payload.SourceBarIndex);
        }

        private void UpdateLocalComponentDesired(uint wcid, int desired)
        {
            foreach (var comp in spellComponents)
                if (comp.WeenieClassId == wcid)
                {
                    comp.DesiredCount = desired;
                    break;
                }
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

        private void UpdateStackSplitFromSliderX(int x)
        {
            if (targetStackSliderEl == null || SelectedItemStackCount < 2 || targetStackSliderEl.Bounds.Width <= 0)
                return;

            var frac = Math.Clamp((x - targetStackSliderEl.Bounds.X) / (float)targetStackSliderEl.Bounds.Width, 0f, 1f);
            SelectedStackSplitAmount = Math.Clamp(1 + (int)MathF.Round(frac * (SelectedItemStackCount - 1)), 1, SelectedItemStackCount);
        }

        private void SelectHudItem(HudItemEntry selected)
        {
            var targetId = selected?.ObjectId ?? 0u;
            foreach (var item in inventoryItems)
                item.Selected = item.ObjectId == targetId;
            foreach (var pack in sidePacks)
                pack.Selected = pack.ObjectId == targetId;
            foreach (var list in sidePackContents.Values)
                foreach (var item in list)
                    item.Selected = item.ObjectId == targetId;
            foreach (var item in equippedItemList)
                item.Selected = item.ObjectId == targetId;
            foreach (var item in GroundContainer.Items)
                item.Selected = item.ObjectId == targetId;
            foreach (var sub in GroundContainer.SubContainers)
                sub.Selected = sub.ObjectId == targetId;

            if (selected != null)
                SetSelectedItemDetails(selected.ObjectId, selected.StackCount, selected.ManaFraction);
        }

        private void HandleItemSlotClick(HudItemDragPayload clicked)
        {
            var item = clicked.Item;
            if (item == null)
                return;

            if (clicked.Source == HudItemDragSource.ToolbarShortcut)
            {
                // Retail toolbar shortcuts select on single-click and activate on double-click (spells still cast on double-click or hotkey).
                var isDoubleShortcut = item.ObjectId == lastItemClickObjectId
                    && (hudElapsedSeconds - lastItemClickTime) <= 0.35;
                lastItemClickObjectId = item.ObjectId;
                lastItemClickTime = isDoubleShortcut ? -10.0 : hudElapsedSeconds;
                if (item.SpellId != 0 || isDoubleShortcut)
                    ShortcutActivated?.Invoke(clicked.SourceSlotIndex);
                else
                {
                    SelectHudItem(item);
                    InventoryItemClicked?.Invoke(item);
                }
                return;
            }

            if (clicked.Source == HudItemDragSource.SidePack)
            {
                SelectInventoryContainer(item.ObjectId);
                if (clicked.SourceSlotIndex >= 0)
                {
                    SelectHudItem(item);
                    InventoryItemClicked?.Invoke(item);
                }
                return;
            }

            if (clicked.Source == HudItemDragSource.GroundSubPack)
            {
                GroundContainerSubPackSelected?.Invoke(item.ObjectId);
                SelectHudItem(item);
                InventoryItemClicked?.Invoke(item);
                return;
            }

            var isDouble = hudElapsedSeconds - lastItemClickTime <= 0.35 && lastItemClickObjectId == item.ObjectId;
            lastItemClickTime = isDouble ? -10.0 : hudElapsedSeconds;
            lastItemClickObjectId = item.ObjectId;

            SelectHudItem(item);
            if (isDouble)
                ItemActivated?.Invoke(item);
            else
                InventoryItemClicked?.Invoke(item);
        }

        private void ResolveItemDrop(HudItemDragPayload payload, int x, int y)
        {
            var isMainPackDrag = payload.Item != null && MainPackId != 0 && payload.Item.ObjectId == MainPackId;
            if (TryFindItemSlotAt(x, y, out var target))
            {
                if (target.Source == HudItemDragSource.ToolbarShortcut)
                {
                    ItemDroppedOnShortcut?.Invoke(payload, target.SlotIndex);
                    return;
                }
                if (isMainPackDrag && payload.Source != HudItemDragSource.ToolbarShortcut)
                    return;

                switch (target.Source)
                {
                    case HudItemDragSource.Paperdoll:
                        ItemDroppedOnPaperdoll?.Invoke(payload, target.EquipMask);
                        return;

                    case HudItemDragSource.SidePack:
                        if (target.SlotIndex == -1)
                            ItemDroppedOnContainer?.Invoke(payload, MainPackId, 0);
                        else if (payload.Item.IsContainer)
                            ItemDroppedOnContainer?.Invoke(payload, MainPackId, Math.Max(0, target.SlotIndex));
                        else if (target.Item != null && target.Item.ObjectId != payload.Item.ObjectId)
                            ItemDroppedOnContainer?.Invoke(payload, target.Item.ObjectId, 0);
                        return;

                    case HudItemDragSource.GroundSubPack:
                        var groundDest = target.SlotIndex == -1
                            ? GroundContainer.RootContainerId
                            : target.Item != null ? target.Item.ObjectId : GroundContainer.RootContainerId;
                        if (groundDest != 0)
                            ItemDroppedOnContainer?.Invoke(payload, groundDest, 0);
                        return;

                    case HudItemDragSource.InventoryGrid:
                    case HudItemDragSource.GroundContainer:
                        if (target.Source == HudItemDragSource.InventoryGrid && payload.Item.IsContainer)
                            return;
                        if (target.Item != null && target.Item.ObjectId != payload.Item.ObjectId)
                        {
                            if (target.Item.IsContainer)
                                ItemDroppedOnContainer?.Invoke(payload, target.Item.ObjectId, 0);
                            else
                                ItemDroppedOnItem?.Invoke(payload, target.Item);
                        }
                        else if (target.ContainerId != 0)
                            ItemDroppedOnContainer?.Invoke(payload, target.ContainerId, Math.Max(0, target.SlotIndex));
                        return;
                }
            }

            if (isMainPackDrag && payload.Source != HudItemDragSource.ToolbarShortcut)
                return;

            // Retail gmToolbarUI::HandleDropRelease: dropping any item onto the toolbar Inventory tab button stows it in the backpack.
            if (toolbarTabButtons.TryGetValue(HudPanelTab.Inventory, out var invBtn)
                && invBtn != null && invBtn.Visible && invBtn.Bounds.Contains(x, y) && MainPackId != 0)
            {
                ItemDroppedOnContainer?.Invoke(payload, MainPackId, 0);
                return;
            }

            if (!ContainsPoint(x, y))
            {
                if (payload.Source == HudItemDragSource.ToolbarShortcut)
                    ShortcutRemoved?.Invoke(payload.SourceSlotIndex);
                else
                    ItemDroppedOnWorld?.Invoke(payload, x, y);
                return;
            }

            if (Trade.Visible && tradeSelfListEl != null && tradeSelfListEl.Bounds.Contains(x, y))
            {
                ItemDroppedOnTrade?.Invoke(payload, Trade.SelfItems.Count);
                return;
            }

            if (Vendor.IsOpen && vendorPage != null && vendorPage.Visible && vendorPage.Bounds.Contains(x, y))
            {
                ItemDroppedOnVendor?.Invoke(payload);
                return;
            }

            if (Salvage.IsOpen && salvagePage != null && salvagePage.Visible && salvagePage.Bounds.Contains(x, y))
            {
                ItemDroppedOnSalvage?.Invoke(payload);
                return;
            }

            if (Slumlord.IsOpen && slumlordPage != null && slumlordPage.Visible && slumlordPage.Bounds.Contains(x, y))
            {
                ItemDroppedOnSlumlord?.Invoke(payload);
                return;
            }

            if (payload.Source == HudItemDragSource.ToolbarShortcut)
                ShortcutRemoved?.Invoke(payload.SourceSlotIndex);
        }

        private bool TryFindItemSlotAt(int x, int y, out ItemSlotHit hit)
        {
            hit = default;

            // 1. Toolbar shortcut slots (always visible on top).
            if (toolbarPanel != null && toolbarPanel.Visible && toolbarPanel.Bounds.Contains(x, y))
            {
                for (var i = 0; i < toolbarShortcutEls.Length; i++)
                {
                    var host = toolbarShortcutEls[i];
                    if (host == null || !host.Visible || host.Children.Count == 0)
                        continue;
                    var slot = host.Children[0];
                    if (!slot.Bounds.Contains(x, y))
                        continue;

                    var sc = toolbarShortcuts[i];
                    var item = sc != null
                        ? new HudItemEntry { ObjectId = sc.ObjectId, SpellId = sc.SpellId, Name = sc.Name, Icon = sc.Icon, StackCount = sc.StackCount }
                        : null;
                    hit = new ItemSlotHit(HudItemDragSource.ToolbarShortcut, slot, item, 0, i, EquipMask.None);
                    return true;
                }
            }

            // 2. Ground container (<ENVP> -> 0x1000005D).
            if (envPanel != null && envPanel.Visible && GroundContainer.IsOpen && envPanel.Bounds.Contains(x, y))
            {
                if (groundTopEl != null && groundTopEl.Visible && groundTopEl.Children.Count > 0 && groundTopEl.Children[0].Bounds.Contains(x, y))
                {
                    hit = new ItemSlotHit(HudItemDragSource.GroundSubPack, groundTopEl.Children[0], GroundContainer.RootContainer, GroundContainer.RootContainerId, -1, EquipMask.None);
                    return true;
                }
                if (groundSubPacksEl != null && groundSubPacksEl.Visible)
                {
                    for (var i = 0; i < groundSubPacksEl.Children.Count; i++)
                    {
                        var slot = groundSubPacksEl.Children[i];
                        if (!slot.Bounds.Contains(x, y))
                            continue;
                        var sub = i < GroundContainer.SubContainers.Count ? GroundContainer.SubContainers[i] : null;
                        hit = new ItemSlotHit(HudItemDragSource.GroundSubPack, slot, sub, GroundContainer.RootContainerId, i, EquipMask.None);
                        return true;
                    }
                }
                if (groundItemsEl != null && groundItemsEl.Visible)
                {
                    var cols = GetGridColumns(groundItemsEl);
                    var startIndex = groundScrollRow * cols;
                    for (var i = 0; i < groundItemsEl.Children.Count; i++)
                    {
                        var slot = groundItemsEl.Children[i];
                        if (!slot.Bounds.Contains(x, y))
                            continue;
                        var itemIdx = startIndex + i;
                        var item = itemIdx < GroundContainer.Items.Count ? GroundContainer.Items[itemIdx] : null;
                        hit = new ItemSlotHit(HudItemDragSource.GroundContainer, slot, item, GroundContainer.ActiveContainerId, itemIdx, EquipMask.None);
                        return true;
                    }
                }
            }

            // 3. Dock inventory + side packs + 24 paperdoll slots (only when Inventory page is open).
            if (dockPanel != null && dockPanel.Visible && dockContent != null && dockContent.Visible && dockPanel.Bounds.Contains(x, y))
            {
                if (invTopContainerEl != null && invTopContainerEl.Visible && invTopContainerEl.Children.Count > 0 && invTopContainerEl.Children[0].Bounds.Contains(x, y))
                {
                    var mainPackEntry = MainPackId != 0
                        ? new HudItemEntry
                        {
                            ObjectId = MainPackId,
                            Name = string.IsNullOrEmpty(CharacterName) ? "Backpack" : CharacterName,
                            Icon = new ItemIconSpec(0, IsPlayer: true),
                            IsContainer = true
                        }
                        : null;
                    hit = new ItemSlotHit(HudItemDragSource.SidePack, invTopContainerEl.Children[0], mainPackEntry, MainPackId, -1, EquipMask.None);
                    return true;
                }

                if (invSidePacksEl != null && invSidePacksEl.Visible)
                {
                    for (var i = 0; i < invSidePacksEl.Children.Count; i++)
                    {
                        var slot = invSidePacksEl.Children[i];
                        if (!slot.Bounds.Contains(x, y))
                            continue;
                        var pack = i < sidePacks.Count ? sidePacks[i] : null;
                        hit = new ItemSlotHit(HudItemDragSource.SidePack, slot, pack, MainPackId, i, EquipMask.None);
                        return true;
                    }
                }

                if (invItemGridEl != null && invItemGridEl.Visible)
                {
                    var activeItems = GetActiveInventoryItems();
                    var activeContainer = ActiveInventoryContainerId != 0 ? ActiveInventoryContainerId : MainPackId;
                    var cols = GetGridColumns(invItemGridEl);
                    var startIndex = invScrollRow * cols;
                    for (var i = 0; i < invItemGridEl.Children.Count; i++)
                    {
                        var slot = invItemGridEl.Children[i];
                        if (!slot.Bounds.Contains(x, y))
                            continue;
                        var itemIdx = startIndex + i;
                        var item = itemIdx < activeItems.Count ? activeItems[itemIdx] : null;
                        hit = new ItemSlotHit(HudItemDragSource.InventoryGrid, slot, item, activeContainer, itemIdx, EquipMask.None);
                        return true;
                    }
                }

                foreach (var (slotList, mask, _) in paperdollSlots)
                {
                    if (!slotList.Visible || slotList.Children.Count == 0)
                        continue;
                    var slot = slotList.Children[0];
                    if (!slot.Bounds.Contains(x, y))
                        continue;
                    hit = new ItemSlotHit(HudItemDragSource.Paperdoll, slot, FindEquippedForSlot(mask), 0, 0, mask);
                    return true;
                }

                if (paperdollDragMaskEl != null && paperdollDragMaskEl.Visible && paperdollDragMaskEl.Bounds.Contains(x, y))
                {
                    hit = new ItemSlotHit(HudItemDragSource.Paperdoll, paperdollDragMaskEl, null, 0, 0, EquipMask.None, IsDropOnlyMask: true);
                    return true;
                }
            }

            return false;
        }

        private void DrawActiveDockPanel(UiElement el, UiDrawList list, UiRect clip)
        {
            switch (ActiveTab)
            {
                case HudPanelTab.Inventory:
                case HudPanelTab.Paperdoll:
                    if (invItemGridEl == null || invItemGridEl.Children.Count == 0)
                        DrawItemGrid(ActiveTab == HudPanelTab.Paperdoll ? equippedItems.Values : inventoryItems, el, list, clip);
                    break;
                case HudPanelTab.Spellbook:
                    DrawSpellbookList(el, list, clip);
                    break;
                case HudPanelTab.Vendor:
                    DrawItemGrid(Vendor.BuyItems, el, list, clip);
                    break;
                case HudPanelTab.Trade:
                    DrawItemStrip(Trade.SelfItems, el, list, clip);
                    break;
            }
        }

        private void DrawItemGrid(IEnumerable<HudItemEntry> items, UiElement el, UiDrawList list, UiRect clip)
        {
            const int cell = 36;
            var cols = Math.Max(1, (el.Bounds.Width - 8) / cell);
            var font = currentFontResolver?.Invoke(DefaultFontId);
            var idx = 0;
            foreach (var item in items)
            {
                var col = idx % cols;
                var row = idx / cols;
                var x = el.Bounds.X + 4 + col * cell;
                var y = el.Bounds.Y + 4 + row * cell;
                if (y >= el.Bounds.Bottom)
                    break;

                DrawItemCell(item, x, y, font, list, clip);
                idx++;
            }
        }

        private void DrawItemStrip(IEnumerable<HudItemEntry> items, UiElement el, UiDrawList list, UiRect clip)
        {
            const int cell = 34;
            var font = currentFontResolver?.Invoke(DefaultFontId);
            var x = el.Bounds.X + 2;
            var y = el.Bounds.Y + 2;
            foreach (var item in items)
            {
                if (x + 32 > el.Bounds.Right)
                    break;

                DrawItemCell(item, x, y, font, list, clip);
                x += cell;
            }
        }

        private void DrawItemCell(HudItemEntry item, int x, int y, UiFont font, UiDrawList list, UiRect clip)
        {
            var dest = new UiRect(x, y, ItemIconComposite.IconSize, ItemIconComposite.IconSize);
            var texId = ResolveIcon(item.Icon);
            if (texId != 0)
                list.AddImage(texId, dest, new System.Numerics.Vector4(0f, 0f, 1f, 1f), UiColor.White, clip);
            else
                list.AddSolid(dest, new UiColor(42, 46, 56, 220), clip);

            if (item.Selected)
                list.AddImage(SelectionBorderTextureId, dest, new System.Numerics.Vector4(0f, 0f, 1f, 1f), UiColor.White, clip);
        }

        private void DrawSpellbookList(UiElement el, UiDrawList list, UiRect clip)
        {
            var font = currentFontResolver?.Invoke(DefaultFontId);
            if (font == null)
                return;

            var filtered = GetFilteredSpellbookEntries();
            const int RowH = 22;
            var visibleRows = Math.Max(1, el.Bounds.Height / RowH);
            var maxScroll = Math.Max(0, filtered.Count - visibleRows);
            spellbookScrollOffset = Math.Clamp(spellbookScrollOffset, 0, maxScroll);
            if (spellbookScrollEl != null)
            {
                spellbookScrollEl.Visible = true;
                UiElement.SyncVerticalScrollbarThumb(spellbookScrollEl, spellbookScrollOffset, maxScroll, visibleRows);
            }
            var start = spellbookScrollOffset;
            var y = el.Bounds.Y + 2;
            for (var i = start; i < filtered.Count; i++)
            {
                if (y + RowH > el.Bounds.Bottom)
                    break;

                var spell = filtered[i];
                var rowRect = new UiRect(el.Bounds.X + 2, y, Math.Max(0, el.Bounds.Width - 4), RowH);
                var selected = (SelectedSpellbookSpellId & 0xFFFFu) == (spell.SpellId & 0xFFFFu);
                if (selected)
                    list.AddSolid(rowRect, new UiColor(76, 66, 36, 210), clip);

                if (spell.IconId != 0)
                    list.AddImage(spell.IconId, new UiRect(rowRect.X + 2, y + 1, 20, 20), new System.Numerics.Vector4(0f, 0f, 1f, 1f), UiColor.White, clip);
                var textColor = selected ? new UiColor(255, 240, 175, 255) : UiColor.White;
                font.EmitText(list, spell.Name, rowRect.X + 26, y + 3, Math.Max(0, rowRect.Width - 30), textColor, UiColor.Black, clip, oneLine: true);

                var clipped = rowRect.Intersect(clip);
                if (!clipped.IsEmpty)
                    visibleSpellbookRows.Add((clipped, spell.SpellId));
                y += RowH;
            }
        }

        private void DrawSpellComponentsList(UiElement el, UiDrawList list, UiRect clip)
        {
            var font = currentFontResolver?.Invoke(DefaultFontId);
            if (font == null)
                return;

            // Flatten into retail's 7 component categories (header + sorted component rows).
            var flat = new List<(bool IsHeader, string Title, SpellComponentEntry Comp)>();
            for (var cat = 0; cat < ComponentCategoryNames.Length; cat++)
            {
                var catItems = spellComponents.FindAll(c => c.Category == (uint)cat);
                if (catItems.Count == 0)
                    continue;

                catItems.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
                flat.Add((true, ComponentCategoryNames[cat], null));
                foreach (var c in catItems)
                    flat.Add((false, null, c));
            }

            if (flat.Count == 0)
            {
                font.EmitText(list, "No spell components carried.", el.Bounds.X + 6, el.Bounds.Y + 6, Math.Max(0, el.Bounds.Width - 12), new UiColor(195, 195, 195, 230), UiColor.Black, clip, oneLine: true);
                return;
            }

            var start = Math.Clamp(componentScrollOffset, 0, Math.Max(0, flat.Count - 1));
            const int RowH = 22;
            var y = el.Bounds.Y + 2;
            for (var i = start; i < flat.Count; i++)
            {
                if (y + RowH > el.Bounds.Bottom)
                    break;

                var item = flat[i];
                var rowRect = new UiRect(el.Bounds.X + 2, y, Math.Max(0, el.Bounds.Width - 4), RowH);
                if (item.IsHeader)
                {
                    list.AddSolid(rowRect, new UiColor(42, 38, 28, 215), clip);
                    font.EmitText(list, item.Title, rowRect.X + 4, y + 3, Math.Max(0, rowRect.Width - 8), new UiColor(245, 222, 145, 255), UiColor.Black, clip, oneLine: true);
                }
                else
                {
                    var comp = item.Comp;
                    if (comp.SampleObjectId != 0 && comp.SampleObjectId == selectedItemObjectId)
                        list.AddSolid(rowRect, new UiColor(72, 62, 34, 210), clip);
                    var iconId = ResolveIcon(comp.Icon);
                    if (iconId != 0)
                        list.AddImage(iconId, new UiRect(rowRect.X + 2, y + 1, 20, 20), new System.Numerics.Vector4(0f, 0f, 1f, 1f), UiColor.White, clip);

                    var plusRect = new UiRect(rowRect.Right - 16, y + 2, 14, RowH - 4);
                    var desiredX = plusRect.X - 36;
                    var minusRect = new UiRect(desiredX - 16, y + 2, 14, RowH - 4);
                    var ownedX = minusRect.X - 36;
                    var nameW = Math.Max(20, ownedX - (rowRect.X + 26) - 4);

                    font.EmitText(list, comp.Name, rowRect.X + 26, y + 3, nameW, UiColor.White, UiColor.Black, clip, oneLine: true);
                    var lowStock = comp.DesiredCount > 0 && comp.OwnedCount < comp.DesiredCount;
                    var ownedColor = lowStock ? new UiColor(255, 130, 120, 255) : new UiColor(180, 235, 180, 255);
                    font.EmitText(list, comp.OwnedCount.ToString(), ownedX, y + 3, 34, ownedColor, UiColor.Black, clip, oneLine: true);

                    list.AddSolid(minusRect, new UiColor(48, 44, 38, 220), clip);
                    font.EmitText(list, "-", minusRect.X + 4, minusRect.Y, minusRect.Width, UiColor.White, null, clip, oneLine: true);
                    font.EmitText(list, comp.DesiredCount.ToString(), desiredX, y + 3, 34, new UiColor(240, 225, 165, 255), UiColor.Black, clip, oneLine: true);
                    list.AddSolid(plusRect, new UiColor(48, 44, 38, 220), clip);
                    font.EmitText(list, "+", plusRect.X + 3, plusRect.Y, plusRect.Width, UiColor.White, null, clip, oneLine: true);

                    var clippedRow = rowRect.Intersect(clip);
                    if (!clippedRow.IsEmpty)
                        visibleComponentRows.Add((clippedRow, minusRect.Intersect(clip), plusRect.Intersect(clip), comp.WeenieClassId, comp.DesiredCount, comp.SampleObjectId));
                }
                y += RowH;
            }
        }

        private void DrawSpellbarStrip(int tabIndex, UiElement el, UiDrawList list, UiRect clip)
        {
            if (tabIndex != ActiveSpellBarIndex)
                return;

            var drawable = GetDrawableSpellBar(tabIndex);
            if (drawable.Count == 0)
                return;

            const int SlotSize = 32;
            const int Step = 34;
            var start = Math.Clamp(spellbarScrollOffset, 0, Math.Max(0, drawable.Count - 1));
            var x = el.Bounds.X + 2;
            var y = el.Bounds.Y + Math.Max(0, (el.Bounds.Height - SlotSize) / 2);
            for (var i = start; i < drawable.Count; i++)
            {
                if (x + SlotSize > el.Bounds.Right)
                    break;

                var spellId = drawable[i];
                var entry = spellbookById.GetValueOrDefault(spellId & 0xFFFFu);
                var dest = new UiRect(x, y, SlotSize, SlotSize);
                var iconId = entry?.IconId ?? 0u;
                var isDragged = activeSpellDrag.HasValue && activeSpellDrag.Value.FromSpellbar && activeSpellDrag.Value.SourceBarIndex == tabIndex && activeSpellDrag.Value.SourceSlotIndex == i;
                var tint = isDragged ? UiColor.White.WithAlpha(0.45f) : UiColor.White;
                if (iconId != 0)
                    list.AddImage(iconId, dest, new System.Numerics.Vector4(0f, 0f, 1f, 1f), tint, clip);
                else
                    list.AddSolid(dest, new UiColor(48, 42, 74, 220), clip);

                if (!EndowmentSelected && (SelectedSpellBarSpellId & 0xFFFFu) == (spellId & 0xFFFFu))
                    list.AddImage(SelectionBorderTextureId, dest, new System.Numerics.Vector4(0f, 0f, 1f, 1f), UiColor.White, clip);

                var clipped = dest.Intersect(clip);
                if (!clipped.IsEmpty)
                    visibleSpellbarSlots.Add((null, clipped, spellId, i));
                x += Step;
            }
        }

        private void DrawEffectsList(List<HudEnchantmentEntry> entries, bool isBeneficial, UiElement el, UiDrawList list, UiRect clip)
        {
            var font = currentFontResolver?.Invoke(DefaultFontId);
            if (font == null || entries.Count == 0)
                return;

            var scroll = isBeneficial ? buffsScrollOffset : debuffsScrollOffset;
            var selectedId = isBeneficial ? selectedBuffSpellId : selectedDebuffSpellId;
            var start = Math.Clamp(scroll, 0, Math.Max(0, entries.Count - 1));
            const int RowH = 22;
            var y = el.Bounds.Y + 2;
            for (var i = start; i < entries.Count; i++)
            {
                if (y + RowH > el.Bounds.Bottom)
                    break;

                var eff = entries[i];
                var rowRect = new UiRect(el.Bounds.X + 2, y, Math.Max(0, el.Bounds.Width - 4), RowH);
                var selected = selectedId == eff.SpellId;
                if (selected)
                    list.AddSolid(rowRect, new UiColor(72, 62, 34, 215), clip);

                if (eff.IconId != 0)
                    list.AddImage(eff.IconId, new UiRect(rowRect.X + 2, y + 1, 20, 20), new System.Numerics.Vector4(0f, 0f, 1f, 1f), UiColor.White, clip);

                var durText = SpellFormulaResolver.FormatEnchantmentDuration(eff.RemainingSeconds, ShowSpellDurations);
                var durW = string.IsNullOrEmpty(durText) ? 0 : Math.Max(42, font.Measure(durText, 72, oneLine: true).Width + 4);
                var nameW = Math.Max(20, rowRect.Width - 28 - durW);
                var nameColor = selected
                    ? new UiColor(255, 240, 175, 255)
                    : isBeneficial ? new UiColor(210, 245, 215, 255) : new UiColor(255, 185, 185, 255);
                font.EmitText(list, eff.Name, rowRect.X + 26, y + 3, nameW, nameColor, UiColor.Black, clip, oneLine: true);
                if (!string.IsNullOrEmpty(durText))
                    font.EmitText(list, durText, rowRect.Right - durW, y + 3, durW - 2, new UiColor(235, 220, 165, 255), UiColor.Black, clip, oneLine: true);

                var clipped = rowRect.Intersect(clip);
                if (!clipped.IsEmpty)
                    visibleEffectRows.Add((clipped, eff.SpellId, isBeneficial));
                y += RowH;
            }
        }

        private void BindCharacterPanelElements(UiElement charPage)
        {
            charAttrPageEl = charPage.FindById(CharAttrPageId);
            if (charAttrPageEl != null)
            {
                charAttrListEl = charAttrPageEl.FindById(CharStatListId);
                charAttrScrollEl = charAttrPageEl.FindById(CharStatScrollId);
                if (charAttrListEl != null)
                {
                    charAttrListEl.ClipChildren = true;
                    charAttrListEl.CustomDraw = DrawCharacterAttributesList;
                    charAttrListEl.Scrolled = (_, delta) => charAttrScrollOffset = Math.Max(0, charAttrScrollOffset - delta);
                }
                BindScrollbarArrows(charAttrScrollEl, () => charAttrScrollOffset = Math.Max(0, charAttrScrollOffset - 1), () => charAttrScrollOffset++);
                BindStatFooterButtons(charAttrPageEl, () => TriggerRaiseSelectedAttribute(raiseTen: false), () => TriggerRaiseSelectedAttribute(raiseTen: true));
            }

            charSkillPageEl = charPage.FindById(CharSkillPageId);
            if (charSkillPageEl != null)
            {
                charSkillListEl = charSkillPageEl.FindById(CharStatListId);
                charSkillScrollEl = charSkillPageEl.FindById(CharStatScrollId);
                if (charSkillListEl != null)
                {
                    charSkillListEl.ClipChildren = true;
                    charSkillListEl.CustomDraw = DrawCharacterSkillsList;
                    charSkillListEl.Scrolled = (_, delta) => charSkillScrollOffset = Math.Max(0, charSkillScrollOffset - delta * 2);
                }
                BindScrollbarArrows(charSkillScrollEl, () => charSkillScrollOffset = Math.Max(0, charSkillScrollOffset - 1), () => charSkillScrollOffset++);
                BindStatFooterButtons(charSkillPageEl, () => TriggerRaiseOrTrainSelectedSkill(raiseTen: false), () => TriggerRaiseOrTrainSelectedSkill(raiseTen: true));
            }

            charTitlePageEl = charPage.FindById(CharTitlePageId);
            if (charTitlePageEl != null)
            {
                charCurrentTitleEl = charTitlePageEl.FindById(CharCurrentTitleId);
                charTitleListEl = charTitlePageEl.FindById(CharTitleListId);
                charTitleScrollEl = charTitlePageEl.FindById(CharTitleScrollId);
                charSetTitleBtn = charTitlePageEl.FindById(CharSetTitleBtnId);
                if (charTitleListEl != null)
                {
                    charTitleListEl.ClipChildren = true;
                    charTitleListEl.CustomDraw = DrawCharacterTitlesList;
                    charTitleListEl.Scrolled = (_, delta) => charTitleScrollOffset = Math.Max(0, charTitleScrollOffset - delta * 2);
                }
                BindScrollbarArrows(charTitleScrollEl, () => charTitleScrollOffset = Math.Max(0, charTitleScrollOffset - 1), () => charTitleScrollOffset++);
                if (charSetTitleBtn != null)
                    charSetTitleBtn.Clicked = _ => TriggerSetSelectedDisplayTitle();
            }
        }

        private static void BindStatFooterButtons(UiElement pageEl, Action onRaise1, Action onRaise10)
        {
            var containerIds = new[] { CharFooterDefaultContainerId, CharFooterBasicContainerId, CharFooterSkillContainerId };
            foreach (var cid in containerIds)
            {
                var container = pageEl.FindById(cid);
                if (container == null)
                    continue;
                var btn1 = FindDescendantById(container, CharFooterRaiseBtnId);
                var btn10 = FindDescendantById(container, CharFooterRaise10BtnId);
                if (btn1 != null)
                    btn1.Clicked = _ => onRaise1();
                if (btn10 != null)
                    btn10.Clicked = _ => onRaise10();
                var meter = FindDescendantById(container, CharFooterProgressId);
                if (meter != null && container.Children.Remove(meter))
                    container.Children.Insert(0, meter);
            }
        }

        private static UiElement GetActiveStatFooter(UiElement pageEl)
        {
            var containerId = pageEl.StateId switch
            {
                CharFooterStateBasic => CharFooterBasicContainerId,
                CharFooterStateSkill => CharFooterSkillContainerId,
                _ => CharFooterDefaultContainerId
            };
            return pageEl.FindById(containerId) ?? pageEl;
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

        private void StartHudRepeat(UiElement target, Action action, double delay = 0.5, double interval = 0.125)
        {
            hudRepeatElement = target;
            hudRepeatAction = action;
            hudRepeatElapsed = 0.0;
            hudRepeatNextFire = Math.Max(0.05, delay);
            hudRepeatInterval = Math.Max(0.03, interval);
        }

        private static bool IsElementHierarchyVisible(UiElement el)
        {
            for (var cur = el; cur != null; cur = cur.Parent)
                if (!cur.Visible)
                    return false;
            return el != null;
        }

        private static UiElement FindAncestorByType(UiElement el, uint type)
        {
            for (var cur = el; cur != null; cur = cur.Parent)
                if (cur.Type == type)
                    return cur;
            return null;
        }

        private bool TryBeginHudScrollbarInteraction(UiElement hit, int x, int y)
        {
            UiElement scrollEl = null;
            for (var cur = hit; cur != null; cur = cur.Parent)
                if (cur.ScrollbarStepUp != null && cur.ScrollbarStepDown != null)
                {
                    scrollEl = cur;
                    break;
                }
            if (scrollEl == null || scrollEl.ScrollbarIsHorizontal)
                return false;

            var decId = scrollEl.ScrollbarDecButtonId != 0 ? scrollEl.ScrollbarDecButtonId : 0x10000072u;
            var incId = scrollEl.ScrollbarIncButtonId != 0 ? scrollEl.ScrollbarIncButtonId : 0x10000071u;
            var btnA = scrollEl.FindById(decId) ?? scrollEl.FindById(0x10000072u);
            var btnB = scrollEl.FindById(incId) ?? scrollEl.FindById(0x10000071u);
            if ((btnA != null && btnA.Bounds.Contains(x, y)) || (btnB != null && btnB.Bounds.Contains(x, y)))
                return false;

            var thumb = scrollEl.FindById(0x00000001u);
            if (thumb != null && thumb.Visible && thumb.Bounds.Contains(x, y))
            {
                draggingHudScrollbar = scrollEl;
                hudScrollGrabY = y;
                hudScrollResetOffset = scrollEl.ScrollbarLastOffset;
                hudScrollAppliedOffset = scrollEl.ScrollbarLastOffset;
                hudScrollCenterX = scrollEl.Bounds.X + scrollEl.Bounds.Width / 2;
                return true;
            }

            // Retail UIElement_Scrollbar::HandlePageClick pages up/down on track clicks with 0.5s/0.125s HotClick repeat.
            var pageDir = thumb != null && y < thumb.Bounds.Y ? -1 : 1;
            var pageSteps = Math.Max(1, scrollEl.ScrollbarLastVisibleSpan > 1 ? Math.Min(scrollEl.ScrollbarLastVisibleSpan - 1, 12) : 5);
            Action pageAction = () =>
            {
                var step = pageDir < 0 ? scrollEl.ScrollbarStepUp : scrollEl.ScrollbarStepDown;
                for (var i = 0; i < pageSteps; i++)
                    step?.Invoke();
            };
            pageAction();
            StartHudRepeat(scrollEl, pageAction);
            return true;
        }

        private void DragHudScrollbar(int x, int y)
        {
            var sb = draggingHudScrollbar;
            if (sb == null || sb.ScrollbarLastMaxOffset <= 0)
                return;

            // Retail UIElement_Scrollbar::ScrollNPixelsFromReset snaps back if cursor pulls >100px off-axis.
            int targetOffset;
            if (Math.Abs(x - hudScrollCenterX) > 100)
                targetOffset = hudScrollResetOffset;
            else
            {
                var decId = sb.ScrollbarDecButtonId != 0 ? sb.ScrollbarDecButtonId : 0x10000072u;
                var incId = sb.ScrollbarIncButtonId != 0 ? sb.ScrollbarIncButtonId : 0x10000071u;
                var btnA = sb.FindById(decId) ?? sb.FindById(0x10000072u);
                var btnB = sb.FindById(incId) ?? sb.FindById(0x10000071u);
                if (btnA == btnB)
                    btnB = null;
                var topBtn = btnA != null && btnB != null ? (btnA.Bounds.Y <= btnB.Bounds.Y ? btnA : btnB) : btnA ?? btnB;
                var botBtn = btnA != null && btnB != null ? (btnA.Bounds.Y <= btnB.Bounds.Y ? btnB : btnA) : null;
                var thumb = sb.FindById(0x00000001u);
                var trackTop = topBtn != null ? topBtn.Bounds.Bottom : sb.Bounds.Y;
                var trackBottom = botBtn != null ? botBtn.Bounds.Y : sb.Bounds.Bottom;
                var activeH = Math.Max(1, trackBottom - trackTop - (thumb?.Bounds.Height ?? 0));
                var deltaFrac = (y - hudScrollGrabY) / (float)activeH;
                targetOffset = Math.Clamp(hudScrollResetOffset + (int)MathF.Round(deltaFrac * sb.ScrollbarLastMaxOffset), 0, sb.ScrollbarLastMaxOffset);
            }

            var diff = targetOffset - hudScrollAppliedOffset;
            if (diff == 0)
                return;
            var step = diff > 0 ? sb.ScrollbarStepDown : sb.ScrollbarStepUp;
            var count = Math.Min(Math.Abs(diff), 64);
            for (var i = 0; i < count; i++)
                step?.Invoke();
            hudScrollAppliedOffset += diff > 0 ? count : -count;
        }

        private bool TryBeginHudResize(UiElement hit, int x, int y)
        {
            var handle = FindAncestorByType(hit, UiElement.ResizeBarElementType);
            if (handle == null || handle.ResizeEdges == 0 || handle.Parent == null || handle.Parent == root)
                return false;

            resizingHandle = handle;
            resizingPanel = handle.Parent;
            resizeStartMouseX = x;
            resizeStartMouseY = y;
            resizeStartX = resizingPanel.Bounds.X;
            resizeStartY = resizingPanel.Bounds.Y;
            resizeStartW = resizingPanel.Bounds.Width;
            resizeStartH = resizingPanel.Bounds.Height;
            resizedThisGesture = false;
            if (handle.HasState(UiElement.StatePressed))
                handle.SetState(UiElement.StatePressed);
            return true;
        }

        private void ApplyHudResize(int x, int y)
        {
            var panel = resizingPanel;
            var edges = resizingHandle.ResizeEdges;
            var dx = x - resizeStartMouseX;
            var dy = y - resizeStartMouseY;

            var minW = panel.MinWidth > 0 ? panel.MinWidth : 64;
            var minH = panel.MinHeight > 0 ? panel.MinHeight : 48;
            var maxW = panel.MaxWidth > 0 ? Math.Min(panel.MaxWidth, viewportWidth) : viewportWidth;
            var maxH = panel.MaxHeight > 0 ? Math.Min(panel.MaxHeight, viewportHeight) : viewportHeight;

            var newX = resizeStartX;
            var newY = resizeStartY;
            var newW = resizeStartW;
            var newH = resizeStartH;

            if ((edges & UiElement.ResizeEdgeRight) != 0)
                newW = Math.Clamp(resizeStartW + dx, minW, Math.Min(maxW, viewportWidth - newX));
            else if ((edges & UiElement.ResizeEdgeLeft) != 0)
            {
                var rightEdge = resizeStartX + resizeStartW;
                newW = Math.Clamp(resizeStartW - dx, minW, Math.Min(maxW, rightEdge));
                newX = rightEdge - newW;
            }

            if ((edges & UiElement.ResizeEdgeBottom) != 0)
                newH = Math.Clamp(resizeStartH + dy, minH, Math.Min(maxH, viewportHeight - newY));
            else if ((edges & UiElement.ResizeEdgeTop) != 0)
            {
                var bottomEdge = resizeStartY + resizeStartH;
                newH = Math.Clamp(resizeStartH - dy, minH, Math.Min(maxH, bottomEdge));
                newY = bottomEdge - newH;
            }

            if (ShiftHeld)
            {
                newW = Math.Clamp(newW - newW % 10, minW, maxW);
                newH = Math.Clamp(newH - newH % 10, minH, maxH);
            }

            panel.LeftEdge = 1;
            panel.RightEdge = 0;
            panel.TopEdge = 1;
            panel.BottomEdge = 0;
            panel.AuthoredX = Math.Clamp(newX, 0, Math.Max(0, viewportWidth - newW));
            panel.AuthoredY = Math.Clamp(newY, 0, Math.Max(0, viewportHeight - newH));
            panel.ResizeAuthored(newW, newH);
            userMovedPanels.Add(panel);
            resizedThisGesture = true;
            Layout(viewportWidth, viewportHeight);
        }

        private void SyncCharacterPanels()
        {
            if (charInfoTextEl != null)
            {
                charInfoTextEl.Text = string.IsNullOrWhiteSpace(CharacterSheet.InfoSummaryText)
                    ? $"Name: {CharacterName}\nLevel: {CharacterSheet.Level}\nBurden: {BurdenPercent}%"
                    : CharacterSheet.InfoSummaryText;
                if (charInfoScrollEl != null)
                {
                    var scrollable = charInfoTextEl.MaxTextScrollPx > 0;
                    charInfoScrollEl.Visible = scrollable;
                    if (scrollable)
                        UiElement.SyncVerticalScrollbarThumb(charInfoScrollEl, charInfoTextEl.TextScrollOffsetPx, charInfoTextEl.MaxTextScrollPx);
                }
            }

            if (charAttrPageEl != null && charAttrPageEl.Visible)
                SyncCharacterAttributesPage();
            if (charSkillPageEl != null && charSkillPageEl.Visible)
                SyncCharacterSkillsPage();
            if (charTitlePageEl != null && charTitlePageEl.Visible)
                SyncCharacterTitlesPage();
        }

        private void SyncStatManagementHeader(UiElement pageEl)
        {
            var sheet = CharacterSheet;
            var nameEl = pageEl.FindById(CharHeaderNameId);
            if (nameEl != null)
                nameEl.Text = string.IsNullOrEmpty(sheet.Name) ? CharacterName : sheet.Name;

            var titleEl = pageEl.FindById(CharHeaderTitleId);
            if (titleEl != null)
            {
                var line = sheet.HeritageGenderText;
                if (!string.IsNullOrWhiteSpace(sheet.DisplayTitleName))
                    line = string.IsNullOrWhiteSpace(line) ? sheet.DisplayTitleName : $"{line} {sheet.DisplayTitleName}";
                titleEl.Text = line;
            }

            var pkEl = pageEl.FindById(CharHeaderPkId);
            if (pkEl != null)
                pkEl.Text = sheet.PkStatusText;

            var showLum = sheet.Level >= 200 && sheet.MaxLuminance > 0;
            var lumLabel = pageEl.FindById(CharHeaderLumLabelId);
            var lumVal = pageEl.FindById(CharHeaderLumValueId);
            if (lumLabel != null)
                lumLabel.Visible = showLum;
            if (lumVal != null)
            {
                lumVal.Visible = showLum;
                if (showLum)
                    lumVal.Text = string.Create(CultureInfo.InvariantCulture, $"{sheet.Luminance:N0} / {sheet.MaxLuminance:N0}");
            }

            var totalXpEl = pageEl.FindById(CharHeaderTotalXpId);
            if (totalXpEl != null)
                totalXpEl.Text = sheet.TotalExperience.ToString("N0", CultureInfo.InvariantCulture);

            var xpMeter = pageEl.FindById(CharHeaderXpMeterId);
            if (xpMeter != null)
            {
                var frac = sheet.IsMaxLevel ? 1f : Math.Clamp(sheet.LevelProgressFraction, 0f, 1f);
                xpMeter.FillFraction = frac;
                var fill = xpMeter.FindById(MeterFillId);
                if (fill != null)
                    fill.FillFraction = frac;
            }

            var xpRemain = pageEl.FindById(CharHeaderXpRemainId);
            if (xpRemain != null)
                xpRemain.Text = sheet.IsMaxLevel ? "Infinity!" : sheet.XpToNextLevel.ToString("N0", CultureInfo.InvariantCulture);

            var levelEl = pageEl.FindById(CharHeaderLevelId);
            if (levelEl != null)
                levelEl.Text = sheet.Level.ToString(CultureInfo.InvariantCulture);
        }

        private void SyncCharacterAttributesPage()
        {
            SyncStatManagementHeader(charAttrPageEl);

            var sheet = CharacterSheet;
            var hasSel = sheet.SelectedAttributeIndex >= 0 && sheet.SelectedAttributeIndex < sheet.Attributes.Count;

            var targetState = hasSel ? CharFooterStateBasic : CharFooterStateDefault;
            if (charAttrPageEl.HasState(targetState) && charAttrPageEl.StateId != targetState)
                charAttrPageEl.SetState(targetState);

            var footer = GetActiveStatFooter(charAttrPageEl);
            var titleEl = FindDescendantById(footer, CharFooterTitleId);
            var l1 = FindDescendantById(footer, CharFooterLine1LabelId);
            var v1 = FindDescendantById(footer, CharFooterLine1ValId);
            var l2 = FindDescendantById(footer, CharFooterLine2LabelId);
            var v2 = FindDescendantById(footer, CharFooterLine2ValId);
            var raiseBtn = FindDescendantById(footer, CharFooterRaiseBtnId);
            var raise10Btn = FindDescendantById(footer, CharFooterRaise10BtnId);
            if (v1 != null)
                v1.HorizontalJustification = 3u;
            if (v2 != null)
                v2.HorizontalJustification = 3u;
            if (hasSel)
            {
                var entry = sheet.Attributes[sheet.SelectedAttributeIndex];
                if (titleEl != null)
                {
                    var delta = entry.EffectiveValue - entry.BaseValue;
                    var deltaTag = delta != 0 ? $", {(delta > 0 ? "+" : "")}{delta}{(entry.Tone == HudStatTone.Vitae ? " Vitae" : string.Empty)}" : string.Empty;
                    titleEl.Text = delta != 0
                        ? $"{entry.Name} ({entry.EffectiveValue}, Base {entry.BaseValue}{deltaTag})"
                        : $"{entry.Name} (Base {entry.BaseValue})";
                }
                if (l1 != null)
                    l1.Text = "XP to Raise:";
                if (v1 != null)
                    v1.Text = entry.CostPlus1 > 0 ? entry.CostPlus1.ToString("N0", CultureInfo.InvariantCulture) : "MAX";
                if (l2 != null)
                    l2.Text = "Unassigned Experience:";
                if (v2 != null)
                    v2.Text = sheet.UnassignedExperience.ToString("N0", CultureInfo.InvariantCulture);

                var can1 = !awaitingStatRaise && entry.CostPlus1 > 0 && sheet.UnassignedExperience >= entry.CostPlus1;
                var can10 = !awaitingStatRaise && entry.CostPlus10 > 0 && sheet.UnassignedExperience >= entry.CostPlus10;
                if (raiseBtn != null)
                {
                    raiseBtn.Visible = true;
                    raiseBtn.SyncButtonState(can1, ReferenceEquals(hoveredElement, raiseBtn), ReferenceEquals(pressedElement, raiseBtn));
                    raiseBtn.TooltipText = entry.CostPlus1 > 0 ? string.Create(CultureInfo.InvariantCulture, $"Raise {entry.Name} +1 ({entry.CostPlus1:N0} XP)") : $"{entry.Name} is at maximum ranks";
                }
                if (raise10Btn != null)
                {
                    raise10Btn.Visible = true;
                    raise10Btn.SyncButtonState(can10, ReferenceEquals(hoveredElement, raise10Btn), ReferenceEquals(pressedElement, raise10Btn));
                    raise10Btn.TooltipText = entry.CostPlus10 > 0 ? string.Create(CultureInfo.InvariantCulture, $"Raise {entry.Name} +10 ({entry.CostPlus10:N0} XP)") : $"{entry.Name} is at maximum ranks";
                }
            }
            else
            {
                if (titleEl != null)
                    titleEl.Text = "Select an Attribute to Improve";
                if (l1 != null)
                    l1.Text = "Skill Credits Available:";
                if (v1 != null)
                    v1.Text = sheet.AvailableSkillCredits.ToString("N0", CultureInfo.InvariantCulture);
                if (l2 != null)
                    l2.Text = "Unassigned Experience:";
                if (v2 != null)
                    v2.Text = sheet.UnassignedExperience.ToString("N0", CultureInfo.InvariantCulture);
                if (raiseBtn != null)
                    raiseBtn.SyncButtonState(false, false, false);
                if (raise10Btn != null)
                    raise10Btn.SyncButtonState(false, false, false);
            }
        }

        private void SyncCharacterSkillsPage()
        {
            SyncStatManagementHeader(charSkillPageEl);

            var sheet = CharacterSheet;
            var selIdx = sheet.Skills.FindIndex(s => s.SkillId == sheet.SelectedSkillId);

            var hasSel = selIdx >= 0;
            var isTrained = hasSel && (sheet.Skills[selIdx].Advancement == SkillAdvancementClass.Trained || sheet.Skills[selIdx].Advancement == SkillAdvancementClass.Specialized);
            var targetState = !hasSel ? CharFooterStateDefault : isTrained ? CharFooterStateSkill : CharFooterStateBasic;
            if (charSkillPageEl.HasState(targetState) && charSkillPageEl.StateId != targetState)
                charSkillPageEl.SetState(targetState);

            var footer = GetActiveStatFooter(charSkillPageEl);
            var titleEl = FindDescendantById(footer, CharFooterTitleId);
            var l1 = FindDescendantById(footer, CharFooterLine1LabelId);
            var v1 = FindDescendantById(footer, CharFooterLine1ValId);
            var l2 = FindDescendantById(footer, CharFooterLine2LabelId);
            var v2 = FindDescendantById(footer, CharFooterLine2ValId);
            var progEl = FindDescendantById(footer, CharFooterProgressId);
            var raiseBtn = FindDescendantById(footer, CharFooterRaiseBtnId);
            var raise10Btn = FindDescendantById(footer, CharFooterRaise10BtnId);
            if (v1 != null)
                v1.HorizontalJustification = 3u;
            if (v2 != null)
                v2.HorizontalJustification = 3u;

            if (hasSel)
            {
                var sk = sheet.Skills[selIdx];
                if (titleEl != null)
                {
                    var delta = sk.EffectiveValue - sk.BaseValue;
                    var deltaTag = isTrained && delta != 0 ? $" [{sk.EffectiveValue}, {(delta > 0 ? "+" : "")}{delta}{(sk.Tone == HudStatTone.Vitae ? " Vitae" : string.Empty)}]" : string.Empty;
                    titleEl.Text = string.IsNullOrEmpty(sk.FormulaText)
                        ? $"{sk.Name}{deltaTag}"
                        : $"{sk.Name} ({sk.FormulaText}){deltaTag}";
                }

                if (isTrained)
                {
                    if (l1 != null)
                        l1.Text = "XP to Raise:";
                    if (v1 != null)
                        v1.Text = sk.CostPlus1 > 0 ? sk.CostPlus1.ToString("N0", CultureInfo.InvariantCulture) : "MAX";
                    if (l2 != null)
                        l2.Text = "Unassigned Experience:";
                    if (v2 != null)
                        v2.Text = sheet.UnassignedExperience.ToString("N0", CultureInfo.InvariantCulture);
                    if (progEl != null)
                    {
                        progEl.Visible = true;
                        progEl.FillFraction = Math.Clamp(sk.NextRankProgress, 0f, 1f);
                        var fill = progEl.FindById(MeterFillId);
                        if (fill != null)
                            fill.FillFraction = progEl.FillFraction;
                    }

                    var can1 = !awaitingStatRaise && sk.CostPlus1 > 0 && sheet.UnassignedExperience >= sk.CostPlus1;
                    var can10 = !awaitingStatRaise && sk.CostPlus10 > 0 && sheet.UnassignedExperience >= sk.CostPlus10;
                    if (raiseBtn != null)
                    {
                        raiseBtn.Visible = true;
                        raiseBtn.SyncButtonState(can1, ReferenceEquals(hoveredElement, raiseBtn), ReferenceEquals(pressedElement, raiseBtn));
                        raiseBtn.TooltipText = sk.CostPlus1 > 0 ? string.Create(CultureInfo.InvariantCulture, $"Raise {sk.Name} +1 ({sk.CostPlus1:N0} XP)") : $"{sk.Name} is at maximum ranks";
                    }
                    if (raise10Btn != null)
                    {
                        raise10Btn.Visible = true;
                        raise10Btn.SyncButtonState(can10, ReferenceEquals(hoveredElement, raise10Btn), ReferenceEquals(pressedElement, raise10Btn));
                        raise10Btn.TooltipText = sk.CostPlus10 > 0 ? string.Create(CultureInfo.InvariantCulture, $"Raise {sk.Name} +10 ({sk.CostPlus10:N0} XP)") : $"{sk.Name} is at maximum ranks";
                    }
                }
                else
                {
                    if (l1 != null)
                        l1.Text = "Credits to Train:";
                    if (v1 != null)
                        v1.Text = sk.TrainCreditCost > 0 ? sk.TrainCreditCost.ToString(CultureInfo.InvariantCulture) : "-";
                    if (l2 != null)
                        l2.Text = "Skill Credits Available:";
                    if (v2 != null)
                        v2.Text = sheet.AvailableSkillCredits.ToString(CultureInfo.InvariantCulture);
                    if (progEl != null)
                        progEl.Visible = false;

                    var canTrain = sk.TrainCreditCost > 0 && sheet.AvailableSkillCredits >= sk.TrainCreditCost;
                    if (raiseBtn != null)
                    {
                        raiseBtn.Visible = true;
                        raiseBtn.SyncButtonState(canTrain, ReferenceEquals(hoveredElement, raiseBtn), ReferenceEquals(pressedElement, raiseBtn));
                        raiseBtn.TooltipText = sk.TrainCreditCost > 0 ? $"Train {sk.Name} ({sk.TrainCreditCost} credits)" : $"{sk.Name} cannot be trained";
                    }
                    if (raise10Btn != null)
                        raise10Btn.Visible = false;
                }
            }
            else
            {
                if (titleEl != null)
                    titleEl.Text = "Select a Skill to Improve";
                if (l1 != null)
                    l1.Text = "Skill Credits Available:";
                if (v1 != null)
                    v1.Text = sheet.AvailableSkillCredits.ToString("N0", CultureInfo.InvariantCulture);
                if (l2 != null)
                    l2.Text = "Unassigned Experience:";
                if (v2 != null)
                    v2.Text = sheet.UnassignedExperience.ToString("N0", CultureInfo.InvariantCulture);
                if (progEl != null)
                    progEl.Visible = false;
                if (raiseBtn != null)
                    raiseBtn.SyncButtonState(false, false, false);
                if (raise10Btn != null)
                    raise10Btn.Visible = false;
            }
        }

        private void SyncCharacterTitlesPage()
        {
            var sheet = CharacterSheet;
            if (charCurrentTitleEl != null)
                charCurrentTitleEl.Text = string.IsNullOrWhiteSpace(sheet.DisplayTitleName) ? "(None)" : sheet.DisplayTitleName;

            if (charSetTitleBtn != null)
            {
                var canSet = sheet.SelectedTitleId != 0 && sheet.SelectedTitleId != sheet.DisplayTitleId;
                charSetTitleBtn.SyncButtonState(canSet, ReferenceEquals(hoveredElement, charSetTitleBtn), ReferenceEquals(pressedElement, charSetTitleBtn));
            }
        }

        private void TriggerRaiseSelectedAttribute(bool raiseTen)
        {
            if (awaitingStatRaise)
                return;
            var sheet = CharacterSheet;
            if (sheet.SelectedAttributeIndex < 0 || sheet.SelectedAttributeIndex >= sheet.Attributes.Count)
                return;

            var entry = sheet.Attributes[sheet.SelectedAttributeIndex];
            var cost = raiseTen ? entry.CostPlus10 : entry.CostPlus1;
            if (cost == 0 || sheet.UnassignedExperience < cost)
                return;

            awaitingStatRaise = true;
            awaitingStatRaiseElapsed = 0.0;
            if (entry.IsVital)
                RaiseVitalRequested?.Invoke((PropertyAttribute2nd)entry.Id, cost);
            else
                RaiseAttributeRequested?.Invoke((PropertyAttribute)entry.Id, cost);
        }

        private void TriggerRaiseOrTrainSelectedSkill(bool raiseTen)
        {
            var sheet = CharacterSheet;
            var idx = sheet.Skills.FindIndex(s => s.SkillId == sheet.SelectedSkillId);
            if (idx < 0)
                return;

            var sk = sheet.Skills[idx];
            var isTrained = sk.Advancement == SkillAdvancementClass.Trained || sk.Advancement == SkillAdvancementClass.Specialized;
            if (isTrained)
            {
                if (awaitingStatRaise)
                    return;
                var cost = raiseTen ? sk.CostPlus10 : sk.CostPlus1;
                if (cost == 0 || sheet.UnassignedExperience < cost)
                    return;

                awaitingStatRaise = true;
                awaitingStatRaiseElapsed = 0.0;
                RaiseSkillRequested?.Invoke((Skill)sk.SkillId, cost);
                return;
            }

            if (raiseTen || sk.TrainCreditCost <= 0 || sheet.AvailableSkillCredits < sk.TrainCreditCost)
                return;

            var skillEnum = (Skill)sk.SkillId;
            var credits = sk.TrainCreditCost;
            ShowLocalConfirmation($"Are you sure you want to spend {credits} credits to train {sk.Name}?", accepted =>
            {
                if (accepted)
                    TrainSkillRequested?.Invoke(skillEnum, credits);
            });
        }

        private void TriggerSetSelectedDisplayTitle()
        {
            var titleId = CharacterSheet.SelectedTitleId;
            if (titleId == 0 || titleId == CharacterSheet.DisplayTitleId)
                return;

            SetDisplayTitleRequested?.Invoke(titleId);
        }

        private static UiColor StatToneColor(HudStatTone tone) => tone switch
        {
            HudStatTone.Buffed => new UiColor(135, 206, 255, 255),
            HudStatTone.Debuffed => new UiColor(255, 110, 110, 255),
            HudStatTone.Vitae => new UiColor(215, 140, 255, 255),
            _ => UiColor.White
        };

        private void DrawCharacterAttributesList(UiElement el, UiDrawList list, UiRect clip)
        {
            var font = currentFontResolver?.Invoke(DefaultFontId);
            var attrs = CharacterSheet.Attributes;
            if (font == null || attrs.Count == 0)
                return;

            const int RowH = 20;
            var visibleRows = Math.Max(1, el.Bounds.Height / RowH);
            var maxScroll = Math.Max(0, attrs.Count - visibleRows);
            charAttrScrollOffset = Math.Clamp(charAttrScrollOffset, 0, maxScroll);
            if (charAttrScrollEl != null)
            {
                charAttrScrollEl.Visible = maxScroll > 0;
                if (maxScroll > 0)
                    UiElement.SyncVerticalScrollbarThumb(charAttrScrollEl, charAttrScrollOffset, maxScroll, visibleRows);
            }

            var rightInset = charAttrScrollEl != null && maxScroll > 0 ? charAttrScrollEl.Bounds.Width + 4 : 4;
            var y = el.Bounds.Y;
            for (var i = charAttrScrollOffset; i < attrs.Count && y + RowH <= el.Bounds.Bottom; i++)
            {
                var entry = attrs[i];
                var rowRect = new UiRect(el.Bounds.X, y, Math.Max(0, el.Bounds.Width - rightInset), RowH);
                var selected = CharacterSheet.SelectedAttributeIndex == i;
                if (selected)
                    list.AddSolid(rowRect, new UiColor(72, 62, 34, 215), clip);

                var textX = rowRect.X + 4;
                if (entry.IconId != 0)
                {
                    list.AddImage(entry.IconId, new UiRect(rowRect.X, y, 20, 20), new System.Numerics.Vector4(0f, 0f, 1f, 1f), UiColor.White, clip);
                    textX = rowRect.X + 25;
                }

                var valText = entry.IsVital ? $"{entry.CurrentValue}/{entry.EffectiveValue}" : entry.EffectiveValue.ToString();
                var valW = Math.Max(48, font.Measure(valText, 100, oneLine: true).Width + 4);
                var nameW = Math.Max(20, rowRect.Right - textX - valW - 4);
                font.EmitText(list, entry.Name, textX, y + 2, nameW, selected ? new UiColor(255, 240, 175, 255) : UiColor.White, UiColor.Black, clip, oneLine: true);
                font.EmitText(list, valText, rowRect.Right - valW - 2, y + 2, valW, StatToneColor(entry.Tone), UiColor.Black, clip, horizontalJustification: 3u, oneLine: true);

                var clipped = rowRect.Intersect(clip);
                if (!clipped.IsEmpty)
                    visibleCharAttrRows.Add((clipped, i));
                y += RowH;
            }
        }

        private List<(bool IsHeader, string Title, HudSkillEntry Entry)> BuildCharacterSkillRows()
        {
            var rows = new List<(bool, string, HudSkillEntry)>();
            var skills = CharacterSheet.Skills;
            void AddGroup(string title, SkillAdvancementClass cls)
            {
                var addedHeader = false;
                for (var i = 0; i < skills.Count; i++)
                {
                    if (skills[i].Advancement != cls)
                        continue;
                    if (!addedHeader)
                    {
                        rows.Add((true, title, default));
                        addedHeader = true;
                    }
                    rows.Add((false, null, skills[i]));
                }
            }

            AddGroup("Specialized Skills", SkillAdvancementClass.Specialized);
            AddGroup("Trained Skills", SkillAdvancementClass.Trained);
            AddGroup("Untrained Skills", SkillAdvancementClass.Untrained);
            AddGroup("Unusable Skills", SkillAdvancementClass.Inactive);
            return rows;
        }

        private void DrawCharacterSkillsList(UiElement el, UiDrawList list, UiRect clip)
        {
            var font = currentFontResolver?.Invoke(DefaultFontId);
            var rows = BuildCharacterSkillRows();
            if (font == null || rows.Count == 0)
                return;

            const int RowH = 20;
            var visibleRows = Math.Max(1, el.Bounds.Height / RowH);
            var maxScroll = Math.Max(0, rows.Count - visibleRows);
            charSkillScrollOffset = Math.Clamp(charSkillScrollOffset, 0, maxScroll);
            if (charSkillScrollEl != null)
            {
                charSkillScrollEl.Visible = maxScroll > 0;
                if (maxScroll > 0)
                    UiElement.SyncVerticalScrollbarThumb(charSkillScrollEl, charSkillScrollOffset, maxScroll, visibleRows);
            }

            var rightInset = charSkillScrollEl != null && maxScroll > 0 ? charSkillScrollEl.Bounds.Width + 4 : 4;
            var y = el.Bounds.Y + 2;
            for (var i = charSkillScrollOffset; i < rows.Count && y + RowH <= el.Bounds.Bottom; i++)
            {
                var (isHeader, headerTitle, sk) = rows[i];
                var rowRect = new UiRect(el.Bounds.X + 2, y, Math.Max(0, el.Bounds.Width - 2 - rightInset), RowH);
                if (isHeader)
                {
                    list.AddImage(SkillGroupHeaderTexId, rowRect, new System.Numerics.Vector4(0f, 0f, 1f, 1f), UiColor.White, clip);
                    font.EmitText(list, headerTitle, rowRect.X + 4, y + 2, rowRect.Width - 8, UiColor.White, UiColor.Black, clip, oneLine: true);
                    y += RowH;
                    continue;
                }

                var selected = CharacterSheet.SelectedSkillId == sk.SkillId;
                if (selected)
                    list.AddSolid(rowRect, new UiColor(72, 62, 34, 215), clip);

                var textX = rowRect.X + 4;
                if (sk.IconId != 0)
                {
                    list.AddImage(sk.IconId, new UiRect(rowRect.X + 2, y + 1, 18, 18), new System.Numerics.Vector4(0f, 0f, 1f, 1f), UiColor.White, clip);
                    textX = rowRect.X + 24;
                }

                var valText = sk.Advancement == SkillAdvancementClass.Inactive ? "-" : sk.EffectiveValue.ToString();
                var valW = 42;
                var nameW = Math.Max(20, rowRect.Right - textX - valW - 4);
                var nameColor = selected
                    ? new UiColor(255, 240, 175, 255)
                    : sk.Advancement == SkillAdvancementClass.Inactive ? new UiColor(150, 150, 155, 255) : UiColor.White;
                font.EmitText(list, sk.Name, textX, y + 2, nameW, nameColor, UiColor.Black, clip, oneLine: true);
                font.EmitText(list, valText, rowRect.Right - valW - 2, y + 2, valW, StatToneColor(sk.Tone), UiColor.Black, clip, horizontalJustification: 3u, oneLine: true);

                var clipped = rowRect.Intersect(clip);
                if (!clipped.IsEmpty)
                    visibleCharSkillRows.Add((clipped, sk.SkillId));
                y += RowH;
            }
        }

        private void DrawCharacterTitlesList(UiElement el, UiDrawList list, UiRect clip)
        {
            var font = currentFontResolver?.Invoke(DefaultFontId);
            var titles = CharacterSheet.Titles;
            if (font == null || titles.Count == 0)
                return;

            const int RowH = 20;
            var visibleRows = Math.Max(1, el.Bounds.Height / RowH);
            var maxScroll = Math.Max(0, titles.Count - visibleRows);
            charTitleScrollOffset = Math.Clamp(charTitleScrollOffset, 0, maxScroll);
            if (charTitleScrollEl != null)
            {
                charTitleScrollEl.Visible = maxScroll > 0;
                if (maxScroll > 0)
                    UiElement.SyncVerticalScrollbarThumb(charTitleScrollEl, charTitleScrollOffset, maxScroll);
            }

            var rightInset = charTitleScrollEl != null && maxScroll > 0 ? charTitleScrollEl.Bounds.Width + 4 : 4;
            var y = el.Bounds.Y + 2;
            for (var i = charTitleScrollOffset; i < titles.Count && y + RowH <= el.Bounds.Bottom; i++)
            {
                var entry = titles[i];
                var rowRect = new UiRect(el.Bounds.X + 2, y, Math.Max(0, el.Bounds.Width - 2 - rightInset), RowH);
                var selected = CharacterSheet.SelectedTitleId == entry.TitleId;
                if (selected)
                    list.AddSolid(rowRect, new UiColor(72, 62, 34, 215), clip);

                var color = selected ? new UiColor(255, 240, 175, 255) : UiColor.White;
                font.EmitText(list, entry.Name, rowRect.X + 4, y + 2, rowRect.Width - 8, color, UiColor.Black, clip, oneLine: true);

                var clipped = rowRect.Intersect(clip);
                if (!clipped.IsEmpty)
                    visibleCharTitleRows.Add((clipped, entry.TitleId));
                y += RowH;
            }
        }

        private void BindSocialPanelElements(UiElement socialPage)
        {
            var closeBtn = socialPage.FindById(SocialCloseBtnId);
            if (closeBtn != null)
                closeBtn.Clicked = _ => ShowPanelsDock = false;

            socialAllegiancePageEl = socialPage.FindById(SocialAllegiancePageId);
            if (socialAllegiancePageEl != null)
            {
                allegVassalsListEl = socialAllegiancePageEl.FindById(AllegVassalsListId);
                allegVassalsScrollEl = socialAllegiancePageEl.FindById(AllegVassalsScrollId);
                allegIgnoreOptEl = socialAllegiancePageEl.FindById(AllegIgnoreOptId);
                allegSwearBtn = socialAllegiancePageEl.FindById(AllegSwearBtnId);
                allegBreakBtn = socialAllegiancePageEl.FindById(AllegBreakBtnId);
                allegKickBtn = socialAllegiancePageEl.FindById(AllegKickBtnId);
                if (allegVassalsListEl != null)
                {
                    allegVassalsListEl.ClipChildren = true;
                    allegVassalsListEl.CustomDraw = DrawSocialVassalsList;
                    allegVassalsListEl.Scrolled = (_, delta) => socialVassalScrollOffset = Math.Max(0, socialVassalScrollOffset - delta);
                }
                BindScrollbarArrows(allegVassalsScrollEl, () => socialVassalScrollOffset = Math.Max(0, socialVassalScrollOffset - 1), () => socialVassalScrollOffset++);
                if (allegIgnoreOptEl != null)
                {
                    if (string.IsNullOrWhiteSpace(allegIgnoreOptEl.Text))
                        allegIgnoreOptEl.Text = "Ignore Allegiance Requests";
                    allegIgnoreOptEl.Clicked = _ =>
                    {
                        Social.IgnoreAllegianceRequests = !Social.IgnoreAllegianceRequests;
                        CombatOptionToggled?.Invoke(CharacterOption.IgnoreAllegianceRequests, Social.IgnoreAllegianceRequests);
                    };
                }
                if (allegSwearBtn != null)
                    allegSwearBtn.Clicked = _ => TriggerSwearAllegiance();
                if (allegBreakBtn != null)
                    allegBreakBtn.Clicked = _ => TriggerBreakAllegiance();
                if (allegKickBtn != null)
                    allegKickBtn.Clicked = _ => TriggerKickVassal();
            }

            socialFellowshipPageEl = socialPage.FindById(SocialFellowshipPageId);
            if (socialFellowshipPageEl != null)
            {
                fellowNotInFrameEl = socialFellowshipPageEl.FindById(FellowNotInFrameId);
                fellowInFrameEl = socialFellowshipPageEl.FindById(FellowInFrameId);
                fellowNameEntryEl = socialFellowshipPageEl.FindById(FellowNameEntryId);
                fellowOptIgnoreEl = socialFellowshipPageEl.FindById(FellowOptIgnoreId);
                fellowOptAutoAcceptEl = socialFellowshipPageEl.FindById(FellowOptAutoAcceptId);
                fellowOptShareXpEl = socialFellowshipPageEl.FindById(FellowOptShareXpId);
                fellowOptShareLootEl = socialFellowshipPageEl.FindById(FellowOptShareLootId);
                fellowCreateBtn = socialFellowshipPageEl.FindById(FellowCreateBtnId);
                fellowListEl = socialFellowshipPageEl.FindById(FellowListId);
                fellowScrollEl = socialFellowshipPageEl.FindById(FellowScrollId);
                fellowLeaderBtn = socialFellowshipPageEl.FindById(FellowLeaderBtnId);
                fellowQuitBtn = socialFellowshipPageEl.FindById(FellowQuitBtnId);
                fellowOpenBtn = socialFellowshipPageEl.FindById(FellowOpenBtnId);
                fellowRecruitBtn = socialFellowshipPageEl.FindById(FellowRecruitBtnId);
                fellowDismissBtn = socialFellowshipPageEl.FindById(FellowDismissBtnId);
                fellowDisbandBtn = socialFellowshipPageEl.FindById(FellowDisbandBtnId);
                if (fellowNameEntryEl != null)
                    fellowNameEntryEl.Clicked = _ =>
                    {
                        BlurTextInputs(keepSocial: true);
                        socialFocusedInput = 1;
                    };
                if (fellowOptIgnoreEl != null)
                {
                    if (string.IsNullOrWhiteSpace(fellowOptIgnoreEl.Text))
                        fellowOptIgnoreEl.Text = "Ignore Fellowship Requests";
                    fellowOptIgnoreEl.Clicked = _ =>
                    {
                        Social.IgnoreFellowshipRequests = !Social.IgnoreFellowshipRequests;
                        CombatOptionToggled?.Invoke(CharacterOption.IgnoreFellowshipRequests, Social.IgnoreFellowshipRequests);
                    };
                }
                if (fellowOptAutoAcceptEl != null)
                {
                    if (string.IsNullOrWhiteSpace(fellowOptAutoAcceptEl.Text))
                        fellowOptAutoAcceptEl.Text = "Automatically Accept Fellowship Requests";
                    fellowOptAutoAcceptEl.Clicked = _ =>
                    {
                        Social.AutoAcceptFellowship = !Social.AutoAcceptFellowship;
                        CombatOptionToggled?.Invoke(CharacterOption.AutomaticallyAcceptFellowshipRequests, Social.AutoAcceptFellowship);
                    };
                }
                if (fellowOptShareXpEl != null)
                {
                    if (string.IsNullOrWhiteSpace(fellowOptShareXpEl.Text))
                        fellowOptShareXpEl.Text = "Share Fellowship Experience and Luminance";
                    fellowOptShareXpEl.Clicked = _ =>
                    {
                        Social.ShareFellowshipXpOption = !Social.ShareFellowshipXpOption;
                        CombatOptionToggled?.Invoke(CharacterOption.ShareFellowshipExpAndLuminance, Social.ShareFellowshipXpOption);
                    };
                }
                if (fellowOptShareLootEl != null)
                {
                    if (string.IsNullOrWhiteSpace(fellowOptShareLootEl.Text))
                        fellowOptShareLootEl.Text = "Share Fellowship Loot";
                    fellowOptShareLootEl.Clicked = _ =>
                    {
                        Social.ShareFellowshipLootOption = !Social.ShareFellowshipLootOption;
                        CombatOptionToggled?.Invoke(CharacterOption.ShareFellowshipLoot, Social.ShareFellowshipLootOption);
                    };
                }
                if (fellowCreateBtn != null)
                    fellowCreateBtn.Clicked = _ => TriggerCreateFellowship();
                if (fellowListEl != null)
                {
                    fellowListEl.ClipChildren = true;
                    fellowListEl.CustomDraw = DrawSocialFellowsList;
                    fellowListEl.Scrolled = (_, delta) => socialFellowScrollOffset = Math.Max(0, socialFellowScrollOffset - delta);
                }
                BindScrollbarArrows(fellowScrollEl, () => socialFellowScrollOffset = Math.Max(0, socialFellowScrollOffset - 1), () => socialFellowScrollOffset++);
                if (fellowLeaderBtn != null)
                    fellowLeaderBtn.Clicked = _ => TriggerAssignFellowLeader();
                if (fellowQuitBtn != null)
                    fellowQuitBtn.Clicked = _ => TriggerQuitFellowship();
                if (fellowOpenBtn != null)
                    fellowOpenBtn.Clicked = _ =>
                    {
                        if (Social.InFellowship && Social.FellowshipLeaderId == Social.SelfId)
                            SetFellowshipOpenRequested?.Invoke(!Social.FellowshipIsOpen);
                    };
                if (fellowRecruitBtn != null)
                    fellowRecruitBtn.Clicked = _ => TriggerRecruitFellow();
                if (fellowDismissBtn != null)
                    fellowDismissBtn.Clicked = _ => TriggerDismissFellow();
                if (fellowDisbandBtn != null)
                    fellowDisbandBtn.Clicked = _ =>
                    {
                        if (Social.InFellowship && Social.FellowshipLeaderId == Social.SelfId)
                            QuitFellowshipRequested?.Invoke(true);
                    };
            }

            socialFriendsPageEl = socialPage.FindById(SocialFriendsPageId);
            if (socialFriendsPageEl != null)
            {
                friendsListEl = socialFriendsPageEl.FindById(FriendsListId);
                friendsScrollEl = socialFriendsPageEl.FindById(FriendsScrollId);
                friendsAppearOfflineEl = socialFriendsPageEl.FindById(FriendsAppearOfflineId);
                friendsTellBtn = socialFriendsPageEl.FindById(FriendsTellBtnId);
                friendsRemoveBtn = socialFriendsPageEl.FindById(FriendsRemoveBtnId);
                friendsNameEntryEl = socialFriendsPageEl.FindById(FriendsNameEntryId);
                friendsAddBtn = socialFriendsPageEl.FindById(FriendsAddBtnId);
                if (friendsListEl != null)
                {
                    friendsListEl.ClipChildren = true;
                    friendsListEl.CustomDraw = DrawSocialFriendsList;
                    friendsListEl.Scrolled = (_, delta) => socialFriendScrollOffset = Math.Max(0, socialFriendScrollOffset - delta);
                }
                BindScrollbarArrows(friendsScrollEl, () => socialFriendScrollOffset = Math.Max(0, socialFriendScrollOffset - 1), () => socialFriendScrollOffset++);
                if (friendsAppearOfflineEl != null)
                    friendsAppearOfflineEl.Clicked = _ =>
                    {
                        Social.AppearOffline = !Social.AppearOffline;
                        CombatOptionToggled?.Invoke(CharacterOption.AppearOffline, Social.AppearOffline);
                    };
                if (friendsTellBtn != null)
                    friendsTellBtn.Clicked = _ => TriggerTellFriend();
                if (friendsRemoveBtn != null)
                    friendsRemoveBtn.Clicked = _ =>
                    {
                        if (Social.SelectedFriendId != 0)
                            RemoveFriendRequested?.Invoke(Social.SelectedFriendId);
                    };
                if (friendsNameEntryEl != null)
                    friendsNameEntryEl.Clicked = _ =>
                    {
                        BlurTextInputs(keepSocial: true);
                        socialFocusedInput = 2;
                    };
                if (friendsAddBtn != null)
                    friendsAddBtn.Clicked = _ => TriggerAddFriend();
            }

            socialSquelchPageEl = socialPage.FindById(SocialSquelchPageId);
            if (socialSquelchPageEl != null)
            {
                squelchListEl = socialSquelchPageEl.FindById(SquelchListId);
                squelchScrollEl = socialSquelchPageEl.FindById(SquelchScrollId);
                squelchRemoveBtn = socialSquelchPageEl.FindById(SquelchRemoveBtnId);
                squelchNameEntryEl = socialSquelchPageEl.FindById(SquelchNameEntryId);
                squelchCharBtn = socialSquelchPageEl.FindById(SquelchCharBtnId);
                squelchAccountBtn = socialSquelchPageEl.FindById(SquelchAccountBtnId);
                if (squelchListEl != null)
                {
                    squelchListEl.ClipChildren = true;
                    squelchListEl.CustomDraw = DrawSocialSquelchList;
                    squelchListEl.Scrolled = (_, delta) => socialSquelchScrollOffset = Math.Max(0, socialSquelchScrollOffset - delta);
                }
                BindScrollbarArrows(squelchScrollEl, () => socialSquelchScrollOffset = Math.Max(0, socialSquelchScrollOffset - 1), () => socialSquelchScrollOffset++);
                if (squelchRemoveBtn != null)
                    squelchRemoveBtn.Clicked = _ => TriggerRemoveSquelch();
                if (squelchNameEntryEl != null)
                    squelchNameEntryEl.Clicked = _ =>
                    {
                        BlurTextInputs(keepSocial: true);
                        socialFocusedInput = 3;
                    };
                if (squelchCharBtn != null)
                    squelchCharBtn.Clicked = _ => TriggerAddSquelch(account: false);
                if (squelchAccountBtn != null)
                    squelchAccountBtn.Clicked = _ => TriggerAddSquelch(account: true);
            }
        }

        private void HandleSocialInputChar(char c)
        {
            if (c == '\x1B')
            {
                socialFocusedInput = 0;
                return;
            }
            if (c == '\r' || c == '\n')
            {
                if (socialFocusedInput == 1)
                    TriggerCreateFellowship();
                else if (socialFocusedInput == 2)
                    TriggerAddFriend();
                else if (socialFocusedInput == 3)
                    TriggerAddSquelch(account: false);
                socialFocusedInput = 0;
                return;
            }

            var current = socialFocusedInput switch
            {
                1 => Social.FellowshipNameInput,
                2 => Social.FriendNameInput,
                3 => Social.SquelchNameInput,
                _ => string.Empty
            };
            if (c == '\b')
            {
                if (current.Length > 0)
                    current = current.Substring(0, current.Length - 1);
            }
            else if (!char.IsControl(c) && current.Length < 40)
                current += c;
            else
                return;

            if (socialFocusedInput == 1)
                Social.FellowshipNameInput = current;
            else if (socialFocusedInput == 2)
                Social.FriendNameInput = current;
            else if (socialFocusedInput == 3)
                Social.SquelchNameInput = current;
        }

        private void SyncSocialPanels()
        {
            var socialOpen = ShowPanelsDock && ActiveTab == HudPanelTab.Social;
            var allegVisible = socialOpen && socialAllegiancePageEl != null && socialAllegiancePageEl.Visible;
            var fellowVisible = socialOpen && socialFellowshipPageEl != null && socialFellowshipPageEl.Visible;

            if (allegVisible != lastAllegiancePanelVisible)
            {
                lastAllegiancePanelVisible = allegVisible;
                AllegiancePanelVisibilityChanged?.Invoke(allegVisible);
            }
            if (fellowVisible != lastFellowshipPanelVisible)
            {
                lastFellowshipPanelVisible = fellowVisible;
                FellowshipPanelVisibilityChanged?.Invoke(fellowVisible);
            }

            if (!socialOpen)
                return;

            if (allegVisible)
                SyncAllegiancePage();
            if (fellowVisible)
                SyncFellowshipPage();
            if (socialFriendsPageEl != null && socialFriendsPageEl.Visible)
                SyncFriendsPage();
            if (socialSquelchPageEl != null && socialSquelchPageEl.Visible)
                SyncSquelchPage();
        }

        private void SyncAllegiancePage()
        {
            var s = Social;
            var nameEl = socialAllegiancePageEl.FindById(AllegPlayerNameId);
            if (nameEl != null)
                nameEl.Text = s.HasAllegiance ? s.AllegianceName : string.Empty;

            var followersEl = socialAllegiancePageEl.FindById(AllegPlayerFollowersId);
            if (followersEl != null)
                followersEl.Text = $"Followers: {(s.HasAllegiance ? s.TotalVassals : 0u)}";

            var rankEl = socialAllegiancePageEl.FindById(AllegPlayerRankId);
            if (rankEl != null)
            {
                if (!s.HasAllegiance)
                {
                    rankEl.Text = "Rank: [0]";
                    if (rankEl.HasState(UiElement.StateNormal))
                        rankEl.SetState(UiElement.StateNormal);
                }
                else if (s.PlayerBuffedRank > s.PlayerRank)
                {
                    var diff = s.PlayerBuffedRank - s.PlayerRank;
                    rankEl.Text = $"Rank: {s.PlayerRankTitle} [{s.PlayerBuffedRank} (+{diff})]";
                    if (rankEl.HasState(AllegRankStateBuffed))
                        rankEl.SetState(AllegRankStateBuffed);
                }
                else
                {
                    rankEl.Text = $"Rank: {s.PlayerRankTitle} [{s.PlayerRank}]";
                    if (rankEl.HasState(UiElement.StateNormal))
                        rankEl.SetState(UiElement.StateNormal);
                }
            }

            var monarchField = socialAllegiancePageEl.FindById(AllegMonarchFieldId);
            var patronField = socialAllegiancePageEl.FindById(AllegPatronFieldId);
            var showMonarch = s.Monarch.HasValue && s.Monarch.Value.CharacterId != s.SelfId;
            var patronIsMonarch = showMonarch && s.Patron.HasValue && s.Patron.Value.CharacterId == s.Monarch.Value.CharacterId;
            if (monarchField != null)
            {
                monarchField.Visible = showMonarch;
                if (showMonarch)
                {
                    var m = s.Monarch.Value;
                    var state = m.IsOnline ? UiElement.StateNormal : UiElement.StateDisabled;
                    if (monarchField.HasState(state))
                        monarchField.SetState(state);
                    var lbl = monarchField.FindById(AllegMonarchLabelId);
                    if (lbl != null)
                        lbl.Text = patronIsMonarch ? "PATRON/MONARCH" : "MONARCH";
                    var mName = monarchField.FindById(AllegMonarchNameId);
                    if (mName != null)
                        mName.Text = string.IsNullOrEmpty(m.RankTitle) ? m.Name : $"{m.RankTitle} {m.Name}";
                    var mFol = monarchField.FindById(AllegMonarchFollowersId);
                    if (mFol != null)
                        mFol.Text = $"Followers: {(s.TotalMembers > 0 ? s.TotalMembers - 1 : 0)}";
                    var xpFrame = monarchField.FindById(AllegXpFrameId);
                    if (xpFrame != null)
                    {
                        xpFrame.Visible = patronIsMonarch;
                        var xpVal = xpFrame.FindById(AllegXpValId);
                        if (xpVal != null)
                            xpVal.Text = s.PlayerCpTithed.ToString("N0", CultureInfo.InvariantCulture);
                    }
                }
            }

            var showPatron = s.Patron.HasValue && !patronIsMonarch;
            if (patronField != null)
            {
                patronField.Visible = showPatron;
                if (showPatron)
                {
                    var p = s.Patron.Value;
                    var state = p.IsOnline ? UiElement.StateNormal : UiElement.StateDisabled;
                    if (patronField.HasState(state))
                        patronField.SetState(state);
                    var pLabel = patronField.FindById(AllegPatronLabelId);
                    if (pLabel != null)
                        pLabel.Text = "PATRON";
                    var pName = patronField.FindById(AllegPatronNameId);
                    if (pName != null)
                        pName.Text = string.IsNullOrEmpty(p.RankTitle) ? p.Name : $"{p.RankTitle} {p.Name}";
                    var xpFrame = patronField.FindById(AllegXpFrameId);
                    if (xpFrame != null)
                    {
                        xpFrame.Visible = true;
                        var xpVal = xpFrame.FindById(AllegXpValId);
                        if (xpVal != null)
                            xpVal.Text = s.PlayerCpTithed.ToString("N0", CultureInfo.InvariantCulture);
                    }
                }
            }

            if (s.SelectedVassalId != 0 && !s.Vassals.Exists(v => v.CharacterId == s.SelectedVassalId))
                s.SelectedVassalId = 0;

            SyncButtonSelected(allegIgnoreOptEl, s.IgnoreAllegianceRequests);

            var canSwear = !s.Patron.HasValue && s.IsWorldTargetPlayer && s.WorldTargetId != 0 && s.WorldTargetId != s.SelfId && !s.WorldTargetInAllegiance;
            var canBreak = s.Patron.HasValue;
            var canKick = s.SelectedVassalId != 0;
            allegSwearBtn?.SyncButtonState(canSwear, ReferenceEquals(hoveredElement, allegSwearBtn), ReferenceEquals(pressedElement, allegSwearBtn));
            allegBreakBtn?.SyncButtonState(canBreak, ReferenceEquals(hoveredElement, allegBreakBtn), ReferenceEquals(pressedElement, allegBreakBtn));
            allegKickBtn?.SyncButtonState(canKick, ReferenceEquals(hoveredElement, allegKickBtn), ReferenceEquals(pressedElement, allegKickBtn));
        }

        private void SyncFellowshipPage()
        {
            var s = Social;
            if (fellowNotInFrameEl != null)
                fellowNotInFrameEl.Visible = !s.InFellowship;
            if (fellowInFrameEl != null)
                fellowInFrameEl.Visible = s.InFellowship;

            if (!s.InFellowship)
            {
                if (fellowNameEntryEl != null)
                    fellowNameEntryEl.Text = socialFocusedInput == 1 ? s.FellowshipNameInput + "_" : s.FellowshipNameInput;
                SyncButtonSelected(fellowOptIgnoreEl, s.IgnoreFellowshipRequests);
                SyncButtonSelected(fellowOptAutoAcceptEl, s.AutoAcceptFellowship);
                SyncButtonSelected(fellowOptShareXpEl, s.ShareFellowshipXpOption);
                SyncButtonSelected(fellowOptShareLootEl, s.ShareFellowshipLootOption);
                var canCreate = !string.IsNullOrWhiteSpace(s.FellowshipNameInput);
                fellowCreateBtn?.SyncButtonState(canCreate, ReferenceEquals(hoveredElement, fellowCreateBtn), ReferenceEquals(pressedElement, fellowCreateBtn));
                return;
            }

            var titleEl = socialFellowshipPageEl.FindById(FellowTitleNameId);
            if (titleEl != null)
                titleEl.Text = s.FellowshipName;

            // Retail gmFellowshipUI.c:796-848: world selection syncs SelectedFellowId when selecting a fellow.
            if (s.WorldTargetId != 0 && s.Fellows.Exists(f => f.CharacterId == s.WorldTargetId))
                s.SelectedFellowId = s.WorldTargetId;
            else if (s.SelectedFellowId != 0 && !s.Fellows.Exists(f => f.CharacterId == s.SelectedFellowId))
                s.SelectedFellowId = 0;

            var isLeader = s.FellowshipLeaderId != 0 && s.FellowshipLeaderId == s.SelfId;
            var hasOtherSelected = s.SelectedFellowId != 0 && s.SelectedFellowId != s.SelfId;
            var targetAlreadyIn = s.WorldTargetId != 0 && s.Fellows.Exists(f => f.CharacterId == s.WorldTargetId);
            var canRecruit = (isLeader || s.FellowshipIsOpen) && s.IsWorldTargetPlayer && s.WorldTargetId != 0 && s.WorldTargetId != s.SelfId && !targetAlreadyIn && s.Fellows.Count < HudSocialState.MaxFellows;

            fellowLeaderBtn?.SyncButtonState(isLeader && hasOtherSelected, ReferenceEquals(hoveredElement, fellowLeaderBtn), ReferenceEquals(pressedElement, fellowLeaderBtn));
            fellowQuitBtn?.SyncButtonState(true, ReferenceEquals(hoveredElement, fellowQuitBtn), ReferenceEquals(pressedElement, fellowQuitBtn));
            if (fellowOpenBtn != null)
            {
                fellowOpenBtn.Text = s.FellowshipIsOpen ? "Close" : "Open";
                fellowOpenBtn.SyncButtonState(isLeader, ReferenceEquals(hoveredElement, fellowOpenBtn), ReferenceEquals(pressedElement, fellowOpenBtn));
            }
            fellowRecruitBtn?.SyncButtonState(canRecruit, ReferenceEquals(hoveredElement, fellowRecruitBtn), ReferenceEquals(pressedElement, fellowRecruitBtn));
            fellowDismissBtn?.SyncButtonState(isLeader && hasOtherSelected, ReferenceEquals(hoveredElement, fellowDismissBtn), ReferenceEquals(pressedElement, fellowDismissBtn));
            fellowDisbandBtn?.SyncButtonState(isLeader, ReferenceEquals(hoveredElement, fellowDisbandBtn), ReferenceEquals(pressedElement, fellowDisbandBtn));
        }

        private void SyncFriendsPage()
        {
            var s = Social;
            if (s.SelectedFriendId != 0 && !s.Friends.Exists(f => f.CharacterId == s.SelectedFriendId))
                s.SelectedFriendId = 0;

            if (friendsNameEntryEl != null)
                friendsNameEntryEl.Text = socialFocusedInput == 2 ? s.FriendNameInput + "_" : s.FriendNameInput;
            SyncButtonSelected(friendsAppearOfflineEl, s.AppearOffline);

            var selIdx = s.Friends.FindIndex(f => f.CharacterId == s.SelectedFriendId);
            var canTell = selIdx >= 0 && s.Friends[selIdx].IsOnline;
            var canRemove = selIdx >= 0;
            var canAdd = !string.IsNullOrWhiteSpace(s.FriendNameInput) && s.Friends.Count < HudSocialState.MaxFriends;
            friendsTellBtn?.SyncButtonState(canTell, ReferenceEquals(hoveredElement, friendsTellBtn), ReferenceEquals(pressedElement, friendsTellBtn));
            friendsRemoveBtn?.SyncButtonState(canRemove, ReferenceEquals(hoveredElement, friendsRemoveBtn), ReferenceEquals(pressedElement, friendsRemoveBtn));
            friendsAddBtn?.SyncButtonState(canAdd, ReferenceEquals(hoveredElement, friendsAddBtn), ReferenceEquals(pressedElement, friendsAddBtn));
        }

        private void SyncSquelchPage()
        {
            var s = Social;
            if (s.SelectedSquelchIndex < 0 || s.SelectedSquelchIndex >= s.Squelches.Count)
                s.SelectedSquelchIndex = -1;

            if (squelchNameEntryEl != null)
                squelchNameEntryEl.Text = socialFocusedInput == 3 ? s.SquelchNameInput + "_" : s.SquelchNameInput;

            var canRemove = s.SelectedSquelchIndex >= 0;
            var canAdd = !string.IsNullOrWhiteSpace(s.SquelchNameInput) && s.Squelches.Count < HudSocialState.MaxSquelches;
            squelchRemoveBtn?.SyncButtonState(canRemove, ReferenceEquals(hoveredElement, squelchRemoveBtn), ReferenceEquals(pressedElement, squelchRemoveBtn));
            squelchCharBtn?.SyncButtonState(canAdd, ReferenceEquals(hoveredElement, squelchCharBtn), ReferenceEquals(pressedElement, squelchCharBtn));
            squelchAccountBtn?.SyncButtonState(canAdd, ReferenceEquals(hoveredElement, squelchAccountBtn), ReferenceEquals(pressedElement, squelchAccountBtn));
        }

        private void TriggerSwearAllegiance()
        {
            var s = Social;
            if (s.Patron.HasValue || !s.IsWorldTargetPlayer || s.WorldTargetId == 0 || s.WorldTargetId == s.SelfId || s.WorldTargetInAllegiance)
                return;

            var targetId = s.WorldTargetId;
            var targetName = string.IsNullOrEmpty(s.WorldTargetName) ? "this player" : s.WorldTargetName;
            ShowLocalConfirmation($"Are you sure you want to swear allegiance to {targetName}?", accepted =>
            {
                if (accepted)
                    SwearAllegianceRequested?.Invoke(targetId);
            });
        }

        private void TriggerBreakAllegiance()
        {
            if (!Social.Patron.HasValue)
                return;

            var patron = Social.Patron.Value;
            ShowLocalConfirmation($"Are you sure you want to break allegiance from {patron.Name}?", accepted =>
            {
                if (accepted)
                    BreakAllegianceRequested?.Invoke(patron.CharacterId);
            });
        }

        private void TriggerKickVassal()
        {
            var idx = Social.Vassals.FindIndex(v => v.CharacterId == Social.SelectedVassalId);
            if (idx < 0)
                return;

            var vassal = Social.Vassals[idx];
            ShowLocalConfirmation($"Are you sure you wish to kick {vassal.Name} from your allegiance?", accepted =>
            {
                if (accepted)
                    BreakAllegianceRequested?.Invoke(vassal.CharacterId);
            });
        }

        private void TriggerCreateFellowship()
        {
            var name = Social.FellowshipNameInput.Trim();
            if (string.IsNullOrEmpty(name))
                return;

            CreateFellowshipRequested?.Invoke(name, Social.ShareFellowshipXpOption);
            Social.FellowshipNameInput = string.Empty;
        }

        private void TriggerAssignFellowLeader()
        {
            var s = Social;
            if (!s.InFellowship || s.FellowshipLeaderId != s.SelfId || s.SelectedFellowId == 0 || s.SelectedFellowId == s.SelfId)
                return;

            AssignFellowshipLeaderRequested?.Invoke(s.SelectedFellowId);
        }

        private void TriggerQuitFellowship()
        {
            var s = Social;
            if (!s.InFellowship)
                return;

            // Retail passes leadership to the first non-leader fellow before quitting so the fellowship survives.
            if (s.FellowshipLeaderId == s.SelfId)
                for (var i = 0; i < s.Fellows.Count; i++)
                    if (s.Fellows[i].CharacterId != s.SelfId)
                    {
                        AssignFellowshipLeaderRequested?.Invoke(s.Fellows[i].CharacterId);
                        break;
                    }

            QuitFellowshipRequested?.Invoke(false);
        }

        private void TriggerRecruitFellow()
        {
            var s = Social;
            if (!s.InFellowship || !s.IsWorldTargetPlayer || s.WorldTargetId == 0 || s.WorldTargetId == s.SelfId)
                return;
            if (s.FellowshipLeaderId != s.SelfId && !s.FellowshipIsOpen)
                return;
            if (s.Fellows.Count >= HudSocialState.MaxFellows || s.Fellows.Exists(f => f.CharacterId == s.WorldTargetId))
                return;

            RecruitFellowRequested?.Invoke(s.WorldTargetId);
        }

        private void TriggerDismissFellow()
        {
            var s = Social;
            if (!s.InFellowship || s.FellowshipLeaderId != s.SelfId || s.SelectedFellowId == 0 || s.SelectedFellowId == s.SelfId)
                return;

            DismissFellowRequested?.Invoke(s.SelectedFellowId);
        }

        private void TriggerTellFriend()
        {
            var idx = Social.Friends.FindIndex(f => f.CharacterId == Social.SelectedFriendId);
            if (idx < 0 || !Social.Friends[idx].IsOnline)
                return;

            BlurTextInputs(keepChat: true);
            Chat.BeginTell(Social.Friends[idx].Name);
            ChatFocused = true;
        }

        private void TriggerAddFriend()
        {
            var name = Social.FriendNameInput.Trim();
            if (string.IsNullOrEmpty(name))
                return;
            if (Social.Friends.Count >= HudSocialState.MaxFriends)
            {
                // Retail gmFriendsUI::Request_AddFriend emits WeenieError 0x561 when the 100-friend cap is reached.
                AddChatMessage("Your friends list is full.", ChatManager.GetChannelColor(ChatMessageType.System), ChatMessageType.System);
                return;
            }

            AddFriendRequested?.Invoke(name);
            Social.FriendNameInput = string.Empty;
        }

        private void TriggerAddSquelch(bool account)
        {
            var name = Social.SquelchNameInput.Trim();
            if (string.IsNullOrEmpty(name) || Social.Squelches.Count >= HudSocialState.MaxSquelches)
                return;

            if (account)
                SetAccountSquelchRequested?.Invoke(true, name);
            else
                SetCharacterSquelchRequested?.Invoke(true, 0u, name);
            Social.SquelchNameInput = string.Empty;
        }

        private void TriggerRemoveSquelch()
        {
            if (Social.SelectedSquelchIndex < 0 || Social.SelectedSquelchIndex >= Social.Squelches.Count)
                return;

            var entry = Social.Squelches[Social.SelectedSquelchIndex];
            if (entry.IsAccount)
                SetAccountSquelchRequested?.Invoke(false, entry.Name);
            else
                SetCharacterSquelchRequested?.Invoke(false, entry.CharacterId, entry.Name);
        }

        private void DrawSocialVassalsList(UiElement el, UiDrawList list, UiRect clip)
        {
            var font = currentFontResolver?.Invoke(DefaultFontId);
            var vassals = Social.Vassals;
            if (font == null || vassals.Count == 0)
            {
                if (allegVassalsScrollEl != null)
                    allegVassalsScrollEl.Visible = false;
                return;
            }

            const int RowH = 26;
            var visibleRows = Math.Max(1, el.Bounds.Height / RowH);
            var maxScroll = Math.Max(0, vassals.Count - visibleRows);
            socialVassalScrollOffset = Math.Clamp(socialVassalScrollOffset, 0, maxScroll);
            if (allegVassalsScrollEl != null)
            {
                allegVassalsScrollEl.Visible = maxScroll > 0;
                if (maxScroll > 0)
                    UiElement.SyncVerticalScrollbarThumb(allegVassalsScrollEl, socialVassalScrollOffset, maxScroll);
            }

            var y = el.Bounds.Y + 2;
            for (var i = socialVassalScrollOffset; i < vassals.Count && y + RowH <= el.Bounds.Bottom; i++)
            {
                var v = vassals[i];
                var rowRect = new UiRect(el.Bounds.X + 2, y, Math.Max(0, el.Bounds.Width - 4), RowH);
                var selected = Social.SelectedVassalId == v.CharacterId;
                if (selected)
                    list.AddSolid(rowRect, new UiColor(72, 62, 34, 215), clip);

                var label = string.IsNullOrEmpty(v.RankTitle) ? v.Name : $"{v.RankTitle} {v.Name}";
                if (!v.IsOnline)
                    label += " (Offline)";
                var xpText = v.CpTithed.ToString("N0", CultureInfo.InvariantCulture);
                var xpW = Math.Max(52, font.Measure(xpText, 96, oneLine: true).Width + 4);
                var nameW = Math.Max(20, rowRect.Width - xpW - 8);
                var color = selected ? new UiColor(255, 240, 175, 255) : v.IsOnline ? UiColor.White : new UiColor(160, 160, 165, 255);
                font.EmitText(list, label, rowRect.X + 4, y + 5, nameW, color, UiColor.Black, clip, oneLine: true);
                font.EmitText(list, xpText, rowRect.Right - xpW - 2, y + 5, xpW, new UiColor(225, 210, 160, 255), UiColor.Black, clip, horizontalJustification: 3u, oneLine: true);

                var clipped = rowRect.Intersect(clip);
                if (!clipped.IsEmpty)
                    visibleSocialVassalRows.Add((clipped, v.CharacterId));
                y += RowH;
            }
        }

        private void DrawSocialFellowsList(UiElement el, UiDrawList list, UiRect clip)
        {
            var font = currentFontResolver?.Invoke(DefaultFontId);
            var fellows = Social.Fellows;
            if (font == null || fellows.Count == 0)
            {
                if (fellowScrollEl != null)
                    fellowScrollEl.Visible = false;
                return;
            }

            const int RowH = 34;
            var visibleRows = Math.Max(1, el.Bounds.Height / RowH);
            var maxScroll = Math.Max(0, fellows.Count - visibleRows);
            socialFellowScrollOffset = Math.Clamp(socialFellowScrollOffset, 0, maxScroll);
            if (fellowScrollEl != null)
            {
                fellowScrollEl.Visible = maxScroll > 0;
                if (maxScroll > 0)
                    UiElement.SyncVerticalScrollbarThumb(fellowScrollEl, socialFellowScrollOffset, maxScroll);
            }

            var y = el.Bounds.Y + 2;
            for (var i = socialFellowScrollOffset; i < fellows.Count && y + RowH <= el.Bounds.Bottom; i++)
            {
                var f = fellows[i];
                var rowRect = new UiRect(el.Bounds.X + 2, y, Math.Max(0, el.Bounds.Width - 4), RowH);
                var selected = Social.SelectedFellowId == f.CharacterId;
                if (selected)
                    list.AddSolid(rowRect, new UiColor(72, 62, 34, 215), clip);

                var isLeader = f.CharacterId == Social.FellowshipLeaderId;
                var nameText = isLeader ? $"* {f.Name}" : f.Name;
                var statsText = $"{f.Level}/{f.XpPercent}%";
                var statsW = Math.Max(54, font.Measure(statsText, 84, oneLine: true).Width + 4);
                var nameW = Math.Max(20, rowRect.Width - statsW - 8);
                var nameColor = selected ? new UiColor(255, 240, 175, 255) : isLeader ? new UiColor(255, 225, 130, 255) : UiColor.White;
                font.EmitText(list, nameText, rowRect.X + 4, y + 2, nameW, nameColor, UiColor.Black, clip, oneLine: true);
                font.EmitText(list, statsText, rowRect.Right - statsW - 2, y + 2, statsW, new UiColor(215, 225, 240, 255), UiColor.Black, clip, horizontalJustification: 3u, oneLine: true);

                var barY = y + 19;
                var barGap = 4;
                var barW = Math.Max(24, (rowRect.Width - 8 - barGap * 2) / 3);
                DrawFellowVitalBar(list, font, new UiRect(rowRect.X + 4, barY, barW, 12), f.Health, f.MaxHealth, new UiColor(180, 32, 32, 235), clip);
                DrawFellowVitalBar(list, font, new UiRect(rowRect.X + 4 + barW + barGap, barY, barW, 12), f.Stamina, f.MaxStamina, new UiColor(185, 145, 28, 235), clip);
                DrawFellowVitalBar(list, font, new UiRect(rowRect.X + 4 + (barW + barGap) * 2, barY, barW, 12), f.Mana, f.MaxMana, new UiColor(36, 95, 195, 235), clip);

                var clipped = rowRect.Intersect(clip);
                if (!clipped.IsEmpty)
                    visibleSocialFellowRows.Add((clipped, f.CharacterId));
                y += RowH;
            }
        }

        private static void DrawFellowVitalBar(UiDrawList list, UiFont font, UiRect rect, uint current, uint max, UiColor fill, UiRect clip)
        {
            list.AddSolid(rect, new UiColor(24, 24, 28, 220), clip);
            if (max > 0 && current > 0)
            {
                var frac = Math.Clamp(current / (float)max, 0f, 1f);
                var w = (int)MathF.Round(rect.Width * frac);
                if (w > 0)
                    list.AddSolid(new UiRect(rect.X, rect.Y, w, rect.Height), fill, clip);
            }
            // Retail gmFellowshipUI.c:617-794: vital bars display cur/max text overlay.
            if (font != null && max > 0)
                font.EmitText(list, $"{current}/{max}", rect.X + 2, rect.Y - 1, Math.Max(0, rect.Width - 4), UiColor.White, UiColor.Black, clip, horizontalJustification: 2u, oneLine: true);
        }

        private void DrawSocialFriendsList(UiElement el, UiDrawList list, UiRect clip)
        {
            var font = currentFontResolver?.Invoke(DefaultFontId);
            var friends = Social.Friends;
            if (font == null || friends.Count == 0)
            {
                if (friendsScrollEl != null)
                    friendsScrollEl.Visible = false;
                return;
            }

            const int RowH = 22;
            var visibleRows = Math.Max(1, el.Bounds.Height / RowH);
            var maxScroll = Math.Max(0, friends.Count - visibleRows);
            socialFriendScrollOffset = Math.Clamp(socialFriendScrollOffset, 0, maxScroll);
            if (friendsScrollEl != null)
            {
                friendsScrollEl.Visible = maxScroll > 0;
                if (maxScroll > 0)
                    UiElement.SyncVerticalScrollbarThumb(friendsScrollEl, socialFriendScrollOffset, maxScroll);
            }

            var y = el.Bounds.Y + 2;
            for (var i = socialFriendScrollOffset; i < friends.Count && y + RowH <= el.Bounds.Bottom; i++)
            {
                var f = friends[i];
                var rowRect = new UiRect(el.Bounds.X + 2, y, Math.Max(0, el.Bounds.Width - 4), RowH);
                var selected = Social.SelectedFriendId == f.CharacterId;
                if (selected)
                    list.AddSolid(rowRect, new UiColor(72, 62, 34, 215), clip);

                var statusText = f.IsOnline ? "Online" : "Offline";
                var statusColor = f.IsOnline ? new UiColor(125, 235, 130, 255) : new UiColor(150, 150, 155, 255);
                var statusW = 56;
                var nameW = Math.Max(20, rowRect.Width - statusW - 8);
                var nameColor = selected ? new UiColor(255, 240, 175, 255) : f.IsOnline ? UiColor.White : new UiColor(165, 165, 170, 255);
                font.EmitText(list, f.Name, rowRect.X + 4, y + 3, nameW, nameColor, UiColor.Black, clip, oneLine: true);
                font.EmitText(list, statusText, rowRect.Right - statusW - 2, y + 3, statusW, statusColor, UiColor.Black, clip, horizontalJustification: 3u, oneLine: true);

                var clipped = rowRect.Intersect(clip);
                if (!clipped.IsEmpty)
                    visibleSocialFriendRows.Add((clipped, f.CharacterId));
                y += RowH;
            }
        }

        private void DrawSocialSquelchList(UiElement el, UiDrawList list, UiRect clip)
        {
            var font = currentFontResolver?.Invoke(DefaultFontId);
            var squelches = Social.Squelches;
            if (font == null || squelches.Count == 0)
            {
                if (squelchScrollEl != null)
                    squelchScrollEl.Visible = false;
                return;
            }

            const int RowH = 22;
            var visibleRows = Math.Max(1, el.Bounds.Height / RowH);
            var maxScroll = Math.Max(0, squelches.Count - visibleRows);
            socialSquelchScrollOffset = Math.Clamp(socialSquelchScrollOffset, 0, maxScroll);
            if (squelchScrollEl != null)
            {
                squelchScrollEl.Visible = maxScroll > 0;
                if (maxScroll > 0)
                    UiElement.SyncVerticalScrollbarThumb(squelchScrollEl, socialSquelchScrollOffset, maxScroll);
            }

            var y = el.Bounds.Y + 2;
            for (var i = socialSquelchScrollOffset; i < squelches.Count && y + RowH <= el.Bounds.Bottom; i++)
            {
                var sq = squelches[i];
                var rowRect = new UiRect(el.Bounds.X + 2, y, Math.Max(0, el.Bounds.Width - 4), RowH);
                var selected = Social.SelectedSquelchIndex == i;
                if (selected)
                    list.AddSolid(rowRect, new UiColor(72, 62, 34, 215), clip);

                var tag = sq.IsAccount ? "Account" : "Character";
                var tagColor = sq.IsAccount ? new UiColor(255, 180, 120, 255) : new UiColor(195, 205, 220, 255);
                var tagW = 68;
                var nameW = Math.Max(20, rowRect.Width - tagW - 8);
                var nameColor = selected ? new UiColor(255, 240, 175, 255) : UiColor.White;
                font.EmitText(list, sq.Name, rowRect.X + 4, y + 3, nameW, nameColor, UiColor.Black, clip, oneLine: true);
                font.EmitText(list, tag, rowRect.Right - tagW - 2, y + 3, tagW, tagColor, UiColor.Black, clip, horizontalJustification: 3u, oneLine: true);

                var clipped = rowRect.Intersect(clip);
                if (!clipped.IsEmpty)
                    visibleSocialSquelchRows.Add((clipped, i));
                y += RowH;
            }
        }

        private void SyncVendorElements()
        {
            if (!Vendor.IsOpen)
            {
                if (activeDropdown != null && ReferenceEquals(activeDropdown.Anchor, vendorCategoryMenuEl))
                    CloseDropdown();
                return;
            }

            if (lastVendorId != Vendor.VendorId)
            {
                if (activeDropdown != null && ReferenceEquals(activeDropdown.Anchor, vendorCategoryMenuEl))
                    CloseDropdown();
                lastVendorId = Vendor.VendorId;
                Vendor.SetCategoryFilter(0u, "All Items");
                vendorStockScroll = 0;
                vendorBuyScroll = 0;
                vendorSellScroll = 0;
            }

            if (vendorPageItems != null)
                vendorPageItems.Visible = Vendor.ActiveTab == 0;
            if (vendorPageBuying != null)
                vendorPageBuying.Visible = Vendor.ActiveTab == 1;
            if (vendorPageSelling != null)
                vendorPageSelling.Visible = Vendor.ActiveTab == 2;

            SyncButtonSelected(vendorTabItemsBtn, Vendor.ActiveTab == 0);
            SyncButtonSelected(vendorTabBuyingBtn, Vendor.ActiveTab == 1);
            SyncButtonSelected(vendorTabSellingBtn, Vendor.ActiveTab == 2);

            if (vendorCategoryLabelEl != null)
                vendorCategoryLabelEl.Text = Vendor.ActiveCategoryName;

            var currencyLabel = Vendor.UsesAlternateCurrency && !string.IsNullOrEmpty(Vendor.CurrencyName) ? Vendor.CurrencyName : "pyreals";
            var filteredStock = Vendor.GetFilteredStockItems();
            if (vendorStockListEl != null && vendorStockListEl.Children.Count > 0)
            {
                var slotCount = vendorStockListEl.Children.Count;
                vendorStockScroll = Math.Clamp(vendorStockScroll, 0, Math.Max(0, filteredStock.Count - slotCount));
                for (var s = 0; s < slotCount; s++)
                {
                    var slot = vendorStockListEl.Children[s];
                    var idx = vendorStockScroll + s;
                    if (idx < filteredStock.Count)
                    {
                        var (item, stockIdx) = filteredStock[idx];
                        var price = Vendor.GetStockUnitPrice(item);
                        UiElement.SetItemSlotContent(
                            slot,
                            ResolveIcon(item.Icon),
                            selected: stockIdx == Vendor.SelectedStockIndex,
                            stackCount: item.StockAmount > 1 ? item.StockAmount : 0,
                            tooltip: $"{item.Name} ({price:N0} {currencyLabel})");
                        if (Vendor.ActiveTab == 0)
                            visibleVendorStockSlots.Add((slot, default, stockIdx));
                    }
                    else
                        UiElement.ResetItemSlotEmpty(slot);
                }
                SyncHorizScrollbar(vendorStockScrollEl, vendorStockScroll, slotCount, filteredStock.Count);
            }

            if (vendorBuyListEl != null && vendorBuyListEl.Children.Count > 0)
            {
                var slotCount = vendorBuyListEl.Children.Count;
                vendorBuyScroll = Math.Clamp(vendorBuyScroll, 0, Math.Max(0, Vendor.BuyBasket.Count - slotCount));
                for (var s = 0; s < slotCount; s++)
                {
                    var slot = vendorBuyListEl.Children[s];
                    var idx = vendorBuyScroll + s;
                    if (idx < Vendor.BuyBasket.Count)
                    {
                        var entry = Vendor.BuyBasket[idx];
                        UiElement.SetItemSlotContent(
                            slot,
                            ResolveIcon(entry.Icon),
                            selected: idx == Vendor.SelectedBuyIndex,
                            stackCount: entry.Count,
                            tooltip: entry.Count > 1 ? $"{entry.Name} ({entry.Count})" : entry.Name);
                        if (Vendor.ActiveTab == 1)
                            visibleVendorBuySlots.Add((slot, default, idx));
                    }
                    else
                        UiElement.ResetItemSlotEmpty(slot);
                }
                SyncHorizScrollbar(vendorBuyScrollEl, vendorBuyScroll, slotCount, Vendor.BuyBasket.Count);
            }

            if (vendorSellListEl != null && vendorSellListEl.Children.Count > 0)
            {
                var slotCount = vendorSellListEl.Children.Count;
                vendorSellScroll = Math.Clamp(vendorSellScroll, 0, Math.Max(0, Vendor.SellBasket.Count - slotCount));
                for (var s = 0; s < slotCount; s++)
                {
                    var slot = vendorSellListEl.Children[s];
                    var idx = vendorSellScroll + s;
                    if (idx < Vendor.SellBasket.Count)
                    {
                        var entry = Vendor.SellBasket[idx];
                        UiElement.SetItemSlotContent(
                            slot,
                            ResolveIcon(entry.Icon),
                            selected: idx == Vendor.SelectedSellIndex,
                            stackCount: entry.Count,
                            tooltip: entry.Count > 1 ? $"{entry.Name} ({entry.Count})" : entry.Name);
                        if (Vendor.ActiveTab == 2)
                            visibleVendorSellSlots.Add((slot, default, idx));
                    }
                    else
                        UiElement.ResetItemSlotEmpty(slot);
                }
                SyncHorizScrollbar(vendorSellScrollEl, vendorSellScroll, slotCount, Vendor.SellBasket.Count);
            }

            var selStock = Vendor.SelectedStockIndex >= 0 && Vendor.SelectedStockIndex < Vendor.StockItems.Count
                ? Vendor.StockItems[Vendor.SelectedStockIndex]
                : null;
            if (vendorSelectedNameEl != null)
                vendorSelectedNameEl.Text = selStock?.Name ?? string.Empty;
            if (vendorSelectedCostEl != null)
                vendorSelectedCostEl.Text = selStock != null ? $"{Vendor.GetStockUnitPrice(selStock):N0} {currencyLabel}" : string.Empty;
            SyncButtonEnabled(vendorBuyNowBtn, selStock != null);
            SyncButtonEnabled(vendorAddToBuyBtn, selStock != null);

            var hasSelBuy = Vendor.SelectedBuyIndex >= 0 && Vendor.SelectedBuyIndex < Vendor.BuyBasket.Count;
            SyncButtonEnabled(vendorBuyItemBtn, hasSelBuy);
            SyncButtonEnabled(vendorBuyAllBtn, Vendor.BuyBasket.Count > 0);
            SyncButtonEnabled(vendorBuyClearItemBtn, hasSelBuy);
            SyncButtonEnabled(vendorBuyClearListBtn, Vendor.BuyBasket.Count > 0);

            var hasSelSell = Vendor.SelectedSellIndex >= 0 && Vendor.SelectedSellIndex < Vendor.SellBasket.Count;
            SyncButtonEnabled(vendorSellItemBtn, hasSelSell);
            SyncButtonEnabled(vendorSellAllBtn, Vendor.SellBasket.Count > 0);
            SyncButtonEnabled(vendorSellClearItemBtn, hasSelSell);
            SyncButtonEnabled(vendorSellClearListBtn, Vendor.SellBasket.Count > 0);

            var buyCount = 0;
            foreach (var b in Vendor.BuyBasket)
                buyCount += b.Count;
            var buyTotal = Vendor.GetBuyBasketTotal();
            if (vendorBuyTotalEl != null)
                vendorBuyTotalEl.Text = Vendor.UsesAlternateCurrency
                    ? $"Buying {buyCount} {(buyCount == 1 ? "item" : "items")} worth {buyTotal:N0} {currencyLabel}."
                    : $"Buying {buyCount} {(buyCount == 1 ? "item" : "items")} for {buyTotal:N0} pyreals.";
            if (vendorBuyPurseEl != null)
                vendorBuyPurseEl.Text = Vendor.UsesAlternateCurrency
                    ? $"You have {Vendor.CurrencyAmount:N0} {currencyLabel}."
                    : $"You have {Vendor.PlayerPyreals:N0} pyreals.";

            var sellCount = 0;
            foreach (var s in Vendor.SellBasket)
                sellCount += s.Count;
            var sellTotal = Vendor.GetSellBasketTotal();
            if (vendorSellTotalEl != null)
                vendorSellTotalEl.Text = $"Selling {sellCount} {(sellCount == 1 ? "item" : "items")} for {sellTotal:N0} pyreals.";
            if (vendorSellPurseEl != null)
                vendorSellPurseEl.Text = $"You have {Vendor.PlayerPyreals:N0} pyreals.";
        }

        private void SyncButtonEnabled(UiElement btn, bool enabled)
        {
            if (btn == null || ReferenceEquals(pressedElement, btn))
                return;

            var state = enabled ? UiElement.StateNormal : UiElement.StateDisabled;
            if (btn.HasState(state))
                btn.SetState(state);
        }

        private static void SyncHorizScrollbar(UiElement scrollEl, int scrollOffset, int visibleCount, int totalCount)
        {
            if (scrollEl == null)
                return;

            var overflow = totalCount > visibleCount && visibleCount > 0;
            scrollEl.Visible = overflow;
            if (!overflow)
                return;

            var thumb = scrollEl.FindById(ScrollThumbId);
            if (thumb == null)
                return;

            var decId = scrollEl.ScrollbarDecButtonId != 0 ? scrollEl.ScrollbarDecButtonId : HorizScrollLeftBtnId;
            var incId = scrollEl.ScrollbarIncButtonId != 0 ? scrollEl.ScrollbarIncButtonId : HorizScrollRightBtnId;
            var leftBtn = scrollEl.FindById(decId);
            var rightBtn = scrollEl.FindById(incId);
            var leftW = leftBtn?.AuthoredWidth ?? 16;
            var rightW = rightBtn?.AuthoredWidth ?? 16;
            var trackW = Math.Max(0, scrollEl.AuthoredWidth - leftW - rightW);
            if (trackW <= 0)
            {
                thumb.Visible = false;
                return;
            }
            thumb.Visible = true;
            var minThumb = Math.Min(16, trackW);
            var thumbW = Math.Clamp((int)MathF.Round(trackW * (visibleCount / (float)totalCount)), minThumb, trackW);
            var maxScroll = Math.Max(1, totalCount - visibleCount);
            var frac = Math.Clamp(scrollOffset / (float)maxScroll, 0f, 1f);
            thumb.ResizeAuthored(thumbW, thumb.AuthoredHeight);
            thumb.AuthoredX = leftW + (int)MathF.Round((trackW - thumbW) * frac);
        }

        private void DrawVendorStockListFallback(UiElement el, UiDrawList list, UiRect clip)
        {
            const int Slot = 32;
            const int Step = 34;
            var filtered = Vendor.GetFilteredStockItems();
            var start = Math.Clamp(vendorStockScroll, 0, Math.Max(0, filtered.Count - 1));
            var x = el.Bounds.X + 2;
            var y = el.Bounds.Y + Math.Max(0, (el.Bounds.Height - Slot) / 2);
            var font = currentFontResolver?.Invoke(DefaultFontId);
            for (var i = start; i < filtered.Count; i++)
            {
                if (x + Slot > el.Bounds.Right)
                    break;
                var (item, stockIdx) = filtered[i];
                var dest = new UiRect(x, y, Slot, Slot);
                var texId = ResolveIcon(item.Icon);
                if (texId != 0)
                    list.AddImage(texId, dest, new System.Numerics.Vector4(0f, 0f, 1f, 1f), UiColor.White, clip);
                else
                    list.AddSolid(dest, new UiColor(42, 46, 56, 220), clip);
                if (item.StockAmount > 1 && font != null)
                    font.EmitText(list, item.StockAmount.ToString(), dest.X + 2, dest.Bottom - font.LineHeight, Slot, UiColor.White, UiColor.Black, clip, oneLine: true);
                if (stockIdx == Vendor.SelectedStockIndex)
                    list.AddImage(SelectionBorderTextureId, dest, new System.Numerics.Vector4(0f, 0f, 1f, 1f), UiColor.White, clip);
                var clipped = dest.Intersect(clip);
                if (!clipped.IsEmpty)
                    visibleVendorStockSlots.Add((null, clipped, stockIdx));
                x += Step;
            }
        }

        private void DrawVendorBuyListFallback(UiElement el, UiDrawList list, UiRect clip) =>
            DrawVendorBasketListFallback(Vendor.BuyBasket, Vendor.SelectedBuyIndex, vendorBuyScroll, visibleVendorBuySlots, el, list, clip);

        private void DrawVendorSellListFallback(UiElement el, UiDrawList list, UiRect clip) =>
            DrawVendorBasketListFallback(Vendor.SellBasket, Vendor.SelectedSellIndex, vendorSellScroll, visibleVendorSellSlots, el, list, clip);

        private void DrawVendorBasketListFallback(
            List<VendorBasketEntry> basket,
            int selectedIndex,
            int scroll,
            List<(UiElement Slot, UiRect FallbackRect, int Index)> hits,
            UiElement el,
            UiDrawList list,
            UiRect clip)
        {
            const int Slot = 32;
            const int Step = 34;
            var start = Math.Clamp(scroll, 0, Math.Max(0, basket.Count - 1));
            var x = el.Bounds.X + 2;
            var y = el.Bounds.Y + Math.Max(0, (el.Bounds.Height - Slot) / 2);
            var font = currentFontResolver?.Invoke(DefaultFontId);
            for (var i = start; i < basket.Count; i++)
            {
                if (x + Slot > el.Bounds.Right)
                    break;
                var item = basket[i];
                var dest = new UiRect(x, y, Slot, Slot);
                var texId = ResolveIcon(item.Icon);
                if (texId != 0)
                    list.AddImage(texId, dest, new System.Numerics.Vector4(0f, 0f, 1f, 1f), UiColor.White, clip);
                else
                    list.AddSolid(dest, new UiColor(42, 46, 56, 220), clip);
                if (item.Count > 1 && font != null)
                    font.EmitText(list, item.Count.ToString(), dest.X + 2, dest.Bottom - font.LineHeight, Slot, UiColor.White, UiColor.Black, clip, oneLine: true);
                if (i == selectedIndex)
                    list.AddImage(SelectionBorderTextureId, dest, new System.Numerics.Vector4(0f, 0f, 1f, 1f), UiColor.White, clip);
                var clipped = dest.Intersect(clip);
                if (!clipped.IsEmpty)
                    hits.Add((null, clipped, i));
                x += Step;
            }
        }

        private void DrawBookBody(UiElement el, UiDrawList list, UiRect clip)
        {
            var font = currentFontResolver?.Invoke(el.FontId != 0 ? el.FontId : DefaultFontId);
            if (font == null || !Book.IsOpen)
                return;

            var page = Book.CurrentPage;
            var text = page == null
                ? string.Empty
                : !page.Loaded
                    ? "Loading page..."
                    : BookEditFocused ? Book.EditText + "|" : (Book.EditText ?? string.Empty);

            var lineH = Math.Max(12, font.LineHeight);
            var maxW = Math.Max(0, el.Bounds.Width - 10);
            var y = el.Bounds.Y + 4 - bookTextScroll * lineH;
            var lines = text.Split('\n');
            for (var i = 0; i < lines.Length; i++)
            {
                var h = Math.Max(lineH, font.Measure(lines[i], maxW).Height);
                if (y + h >= el.Bounds.Y && y < el.Bounds.Bottom)
                    font.EmitText(list, lines[i], el.Bounds.X + 5, y, maxW, new UiColor(30, 22, 14, 255), null, clip);
                y += h;
            }
        }

        private void DrawExamineBody(UiElement el, UiDrawList list, UiRect clip)
        {
            if (CurrentExamine == null)
                return;

            var font = currentFontResolver?.Invoke(el.FontId != 0 ? el.FontId : DefaultFontId);
            if (font == null)
                return;

            var lineH = Math.Max(12, font.LineHeight);
            var y = el.Bounds.Y + 4 - examineScrollOffset * lineH;
            var maxW = Math.Max(0, el.Bounds.Width - 8);
            if (examineTitleEl == null && !string.IsNullOrEmpty(CurrentExamine.DisplayTitle))
            {
                var h = Math.Max(lineH, font.Measure(CurrentExamine.DisplayTitle, maxW).Height);
                if (y + h >= el.Bounds.Y && y < el.Bounds.Bottom)
                    font.EmitText(list, CurrentExamine.DisplayTitle, el.Bounds.X + 4, y, maxW, new UiColor(245, 225, 130, 255), null, clip);
                y += h + 2;
            }

            foreach (var line in ItemAppraisalFormatter.Format(CurrentExamine, Flags))
            {
                var h = Math.Max(lineH, font.Measure(line.Text, maxW).Height);
                if (y >= el.Bounds.Bottom)
                    break;
                if (y + h >= el.Bounds.Y)
                    font.EmitText(list, line.Text, el.Bounds.X + 4, y, maxW, ItemAppraisalFormatter.ToneColor(line.Tone), null, clip);
                y += h;
            }
        }

        private void DrawExamineCreatureStats(UiElement el, UiDrawList list, UiRect clip)
        {
            if (CurrentExamine == null)
                return;

            var font = currentFontResolver?.Invoke(DefaultFontId);
            if (font == null)
                return;

            var rowH = Math.Max(15, font.LineHeight + 2);
            var y = el.Bounds.Y + 2;
            var maxW = Math.Max(0, el.Bounds.Width - 8);
            foreach (var stat in CurrentExamine.CreatureStats)
            {
                if (y + rowH > el.Bounds.Bottom)
                    break;
                var valW = Math.Max(42, font.Measure(stat.Value, 120, oneLine: true).Width + 4);
                font.EmitText(list, stat.Label, el.Bounds.X + 4, y, Math.Max(16, maxW - valW), UiColor.White, UiColor.Black, clip, oneLine: true);
                font.EmitText(list, stat.Value, el.Bounds.Right - valW - 2, y, valW, ItemAppraisalFormatter.ToneColor(stat.Tone), UiColor.Black, clip, oneLine: true);
                y += rowH;
            }
        }

        private void DrawExamineCreatureExtra(UiElement el, UiDrawList list, UiRect clip)
        {
            if (CurrentExamine == null)
                return;

            var font = currentFontResolver?.Invoke(DefaultFontId);
            if (font == null)
                return;

            var lineH = Math.Max(13, font.LineHeight);
            var y = el.Bounds.Y + 2 - examineScrollOffset * lineH;
            var maxW = Math.Max(0, el.Bounds.Width - 8);
            foreach (var line in CurrentExamine.CreatureExtraLines)
            {
                var h = Math.Max(lineH, font.Measure(line.Text, maxW).Height);
                if (y >= el.Bounds.Bottom)
                    break;
                if (y + h >= el.Bounds.Y)
                    font.EmitText(list, line.Text, el.Bounds.X + 4, y, maxW, ItemAppraisalFormatter.ToneColor(line.Tone), UiColor.Black, clip);
                y += h;
            }
        }

        private void DrawExamineSpellText(UiElement el, UiDrawList list, UiRect clip)
        {
            if (CurrentExamine == null)
                return;

            var font = currentFontResolver?.Invoke(el.FontId != 0 ? el.FontId : DefaultFontId);
            if (font == null)
                return;

            var lineH = Math.Max(12, font.LineHeight);
            var maxW = Math.Max(0, el.Bounds.Width - 8);
            var y = el.Bounds.Y + 4 - examineScrollOffset * lineH;
            var text = string.IsNullOrEmpty(CurrentExamine.SpellWords)
                ? (CurrentExamine.Description ?? string.Empty)
                : $"{CurrentExamine.Description}\n\nWords: {CurrentExamine.SpellWords}";
            if (CurrentExamine.SpellComponents.Count > 0)
                text += "\n\nCOMPONENTS:";

            foreach (var part in text.Split('\n'))
            {
                var h = Math.Max(lineH, font.Measure(part, maxW).Height);
                if (y >= el.Bounds.Bottom)
                    break;
                if (y + h >= el.Bounds.Y)
                    font.EmitText(list, part, el.Bounds.X + 4, y, maxW, UiColor.White, UiColor.Black, clip);
                y += h;
            }
        }

        private void DrawExamineSpellFormula(UiElement el, UiDrawList list, UiRect clip)
        {
            if (CurrentExamine == null || CurrentExamine.SpellComponents.Count == 0)
                return;

            var font = currentFontResolver?.Invoke(DefaultFontId);
            const int RowH = 22;
            var y = el.Bounds.Y + 2;
            foreach (var comp in CurrentExamine.SpellComponents)
            {
                if (y + RowH > el.Bounds.Bottom)
                    break;
                if (comp.IconId != 0)
                    list.AddImage(comp.IconId, new UiRect(el.Bounds.X + 2, y + 1, 20, 20), new System.Numerics.Vector4(0f, 0f, 1f, 1f), comp.Missing ? new UiColor(255, 130, 130, 255) : UiColor.White, clip);
                font?.EmitText(list, comp.Name, el.Bounds.X + 26, y + 3, Math.Max(0, el.Bounds.Width - 30), comp.Missing ? new UiColor(255, 110, 110, 255) : UiColor.White, UiColor.Black, clip, oneLine: true);
                y += RowH;
            }
        }

        private double JournalClockSeconds => ServerClockSeconds > 0.0 ? ServerClockSeconds : hudElapsedSeconds;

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

        public void SetKeyboardModalOpen(bool open)
        {
            Keyboard.IsOpen = open;
            Keyboard.AwaitingEntry = null;
            Keyboard.AwaitingSlot = -1;
            if (open)
                Keyboard.LoadFromPreferences(Options.SavedPreferences);
            if (keyboardModalPanel != null)
                keyboardModalPanel.Visible = open;
        }

        public bool HandleKeyboardBindInput(string keyName)
        {
            if (!IsAwaitingKeybind || string.IsNullOrWhiteSpace(keyName))
                return false;

            if (string.Equals(keyName, "Escape", StringComparison.OrdinalIgnoreCase))
            {
                Keyboard.AwaitingEntry = null;
                Keyboard.AwaitingSlot = -1;
                return true;
            }

            if (string.Equals(keyName, "Delete", StringComparison.OrdinalIgnoreCase)
                || string.Equals(keyName, "Backspace", StringComparison.OrdinalIgnoreCase))
                Keyboard.AwaitingEntry.Binds[Keyboard.AwaitingSlot] = string.Empty;
            else
                Keyboard.AwaitingEntry.Binds[Keyboard.AwaitingSlot] = keyName;

            Keyboard.AwaitingEntry = null;
            Keyboard.AwaitingSlot = -1;
            return true;
        }

        private void BindOptionsPanelElements(UiElement optionsPage)
        {
            var gameplayPage = optionsPage.FindById(OptionsGameplayPageId);
            if (gameplayPage != null)
            {
                var leaveBtn = gameplayPage.FindById(OptionsLeaveWorldBtnId);
                if (leaveBtn != null)
                    leaveBtn.Clicked = _ => ShowLocalConfirmation("Exit to character selection?", accepted =>
                    {
                        if (accepted)
                            LeaveWorldRequested?.Invoke();
                    });

                var quitBtn = gameplayPage.FindById(OptionsQuitBtnId);
                if (quitBtn != null)
                    quitBtn.Clicked = _ => ShowLocalConfirmation("Exit Asheron's Call?", accepted =>
                    {
                        if (accepted)
                            QuitGameRequested?.Invoke();
                    });

                var kbBtn = gameplayPage.FindById(OptionsKeyboardBtnId);
                if (kbBtn != null)
                    kbBtn.Clicked = _ => SetKeyboardModalOpen(true);

                var mouseTurnBtn = gameplayPage.FindById(OptionsMouseTurningBtnId);
                if (mouseTurnBtn != null)
                    mouseTurnBtn.Clicked = _ =>
                    {
                        Options.PendingPreferences.ApplyMouseTurningDefaults();
                        Options.ApplyConfigToPreferences();
                        ConfigOptionsApplied?.Invoke();
                        AddChatMessage("Mouse turning settings applied.", type: ChatMessageType.Broadcast);
                    };

                var helpBtn = gameplayPage.FindById(OptionsHelpBtnId);
                if (helpBtn != null)
                    helpBtn.Clicked = _ => AddChatMessage("Type /help in chat for available commands.", type: ChatMessageType.Help);

                var urgentBtn = gameplayPage.FindById(OptionsUrgentBtnId);
                if (urgentBtn != null)
                    urgentBtn.Clicked = _ => AddChatMessage("Urgent assistance is not available on this server.", type: ChatMessageType.Broadcast);

                var abuseBtn = gameplayPage.FindById(OptionsAbuseBtnId);
                if (abuseBtn != null)
                    abuseBtn.Clicked = _ => AddChatMessage("Report abuse is not available on this server.", type: ChatMessageType.Broadcast);
            }

            optionsCharPageEl = optionsPage.FindById(OptionsCharPageId);
            if (optionsCharPageEl != null)
            {
                optionsCharListEl = optionsCharPageEl.FindById(OptionsCharListId);
                optionsCharScrollEl = optionsCharPageEl.FindById(OptionsCharScrollId);
                optionsCharApplyBtn = optionsCharPageEl.FindById(OptionsApplyBtnId);
                optionsCharResetBtn = optionsCharPageEl.FindById(OptionsResetBtnId);
                var defBtn = optionsCharPageEl.FindById(OptionsDefaultBtnId);
                if (optionsCharListEl != null)
                {
                    optionsCharListEl.ClipChildren = true;
                    optionsCharListEl.CustomDraw = DrawCharOptionsList;
                    optionsCharListEl.Scrolled = (_, delta) => optionsCharScrollOffset = Math.Max(0, optionsCharScrollOffset - delta);
                }
                BindScrollbarArrows(optionsCharScrollEl, () => optionsCharScrollOffset = Math.Max(0, optionsCharScrollOffset - 1), () => optionsCharScrollOffset++);
                if (optionsCharApplyBtn != null)
                    optionsCharApplyBtn.Clicked = _ =>
                    {
                        if (!Options.CharacterDirty)
                            return;
                        Options.SavedOptions1 = Options.PendingOptions1;
                        Options.SavedOptions2 = Options.PendingOptions2;
                        CharacterOptionsApplied?.Invoke(Options.PendingOptions1, Options.PendingOptions2);
                    };
                if (optionsCharResetBtn != null)
                    optionsCharResetBtn.Clicked = _ => Options.ResetCharacterOptions();
                if (defBtn != null)
                    defBtn.Clicked = _ => Options.RestoreCharacterDefaults();
            }

            optionsChatPageEl = optionsPage.FindById(OptionsChatPageId);
            if (optionsChatPageEl != null)
            {
                optionsChatListEl = optionsChatPageEl.FindById(OptionsChatListId);
                optionsChatScrollEl = optionsChatPageEl.FindById(OptionsConfigScrollId);
                optionsChatApplyBtn = optionsChatPageEl.FindById(OptionsApplyBtnId);
                optionsChatResetBtn = optionsChatPageEl.FindById(OptionsResetBtnId);
                var defBtn = optionsChatPageEl.FindById(OptionsDefaultBtnId);
                if (optionsChatListEl != null)
                {
                    optionsChatListEl.ClipChildren = true;
                    optionsChatListEl.CustomDraw = DrawChatOptionsList;
                    optionsChatListEl.Scrolled = (_, delta) => optionsChatScrollOffset = Math.Max(0, optionsChatScrollOffset - delta);
                }
                BindScrollbarArrows(optionsChatScrollEl, () => optionsChatScrollOffset = Math.Max(0, optionsChatScrollOffset - 1), () => optionsChatScrollOffset++);
                if (optionsChatApplyBtn != null)
                    optionsChatApplyBtn.Clicked = _ =>
                    {
                        if (!Options.ChatDirty)
                            return;
                        Options.ApplyChatToPreferences();
                        SyncChatOptionsToManager();
                        ChatOptionsApplied?.Invoke();
                    };
                if (optionsChatResetBtn != null)
                    optionsChatResetBtn.Clicked = _ => Options.ResetChatOptions();
                if (defBtn != null)
                    defBtn.Clicked = _ => Options.RestoreChatDefaults();
            }

            optionsConfigPageEl = optionsPage.FindById(OptionsConfigPageId);
            if (optionsConfigPageEl != null)
            {
                optionsConfigListEl = optionsConfigPageEl.FindById(OptionsConfigListId);
                optionsConfigScrollEl = optionsConfigPageEl.FindById(OptionsConfigScrollId);
                optionsConfigApplyBtn = optionsConfigPageEl.FindById(OptionsApplyBtnId);
                optionsConfigResetBtn = optionsConfigPageEl.FindById(OptionsResetBtnId);
                var defBtn = optionsConfigPageEl.FindById(OptionsDefaultBtnId);
                if (optionsConfigListEl != null)
                {
                    optionsConfigListEl.ClipChildren = true;
                    optionsConfigListEl.CustomDraw = DrawConfigOptionsList;
                    optionsConfigListEl.Scrolled = (_, delta) => optionsConfigScrollOffset = Math.Max(0, optionsConfigScrollOffset - delta);
                }
                BindScrollbarArrows(optionsConfigScrollEl, () => optionsConfigScrollOffset = Math.Max(0, optionsConfigScrollOffset - 1), () => optionsConfigScrollOffset++);
                if (optionsConfigApplyBtn != null)
                    optionsConfigApplyBtn.Clicked = _ =>
                    {
                        if (!Options.ConfigDirty)
                            return;
                        Options.ApplyConfigToPreferences();
                        ConfigOptionsApplied?.Invoke();
                    };
                if (optionsConfigResetBtn != null)
                    optionsConfigResetBtn.Clicked = _ => Options.ResetConfigOptions();
                if (defBtn != null)
                    defBtn.Clicked = _ => Options.RestoreConfigDefaults();
            }
        }

        private void BindKeyboardModalElements(UiElement kb)
        {
            keyboardFileLabelEl = kb.FindById(KeyboardFileLabelId);
            var pagesHost = kb.FindById(KeyboardPagesContainerId) ?? kb;
            for (var i = 0; i < KeyboardCategoryTabs.Length; i++)
            {
                var catIdx = i;
                var (tabId, pageId) = KeyboardCategoryTabs[i];
                var tabEl = pagesHost.FindById(tabId);
                var pageEl = pagesHost.FindById(pageId);
                keyboardTabBtns[i] = tabEl;
                keyboardTabPages[i] = pageEl;
                if (tabEl != null)
                    tabEl.Clicked = _ => SelectKeyboardCategory(catIdx);
                if (pageEl != null)
                {
                    var listEl = pageEl.FindById(KeyboardListId);
                    var scrollEl = pageEl.FindById(KeyboardScrollId);
                    keyboardListScrolls[i] = scrollEl;
                    if (listEl != null)
                    {
                        listEl.ClipChildren = true;
                        listEl.CustomDraw = (el, list, clip) => DrawKeyboardCategoryList(catIdx, el, list, clip);
                        listEl.Scrolled = (_, delta) => keyboardScrollOffsets[catIdx] = Math.Max(0, keyboardScrollOffsets[catIdx] - delta);
                    }
                    BindScrollbarArrows(scrollEl, () => keyboardScrollOffsets[catIdx] = Math.Max(0, keyboardScrollOffsets[catIdx] - 1), () => keyboardScrollOffsets[catIdx]++);
                }
            }
            SelectKeyboardCategory(0);

            var loadBtn = kb.FindById(KeyboardLoadBtnId);
            if (loadBtn != null)
                loadBtn.Clicked = _ => Keyboard.LoadFromPreferences(Options.SavedPreferences);

            var saveBtn = kb.FindById(KeyboardSaveAsBtnId);
            if (saveBtn != null)
                saveBtn.Clicked = _ =>
                {
                    Keyboard.SaveToPreferences(Options.SavedPreferences);
                    KeyboardBindingsSaved?.Invoke();
                };

            var defBtn = kb.FindById(KeyboardDefaultsBtnId);
            if (defBtn != null)
                defBtn.Clicked = _ => Keyboard.RestoreDefaults();

            keyboardRevertBtn = kb.FindById(KeyboardRevertBtnId);
            if (keyboardRevertBtn != null)
                keyboardRevertBtn.Clicked = _ => Keyboard.Revert();

            var okBtn = kb.FindById(KeyboardOkBtnId);
            if (okBtn != null)
                okBtn.Clicked = _ =>
                {
                    Keyboard.SaveToPreferences(Options.SavedPreferences);
                    KeyboardBindingsSaved?.Invoke();
                    SetKeyboardModalOpen(false);
                };

            var cancelBtn = kb.FindById(KeyboardCancelBtnId);
            if (cancelBtn != null)
                cancelBtn.Clicked = _ =>
                {
                    Keyboard.Revert();
                    SetKeyboardModalOpen(false);
                };
        }

        private void SelectKeyboardCategory(int catIndex)
        {
            Keyboard.ActiveCategory = Math.Clamp(catIndex, 0, KeyboardCategoryTabs.Length - 1);
            Keyboard.AwaitingEntry = null;
            Keyboard.AwaitingSlot = -1;
            for (var i = 0; i < KeyboardCategoryTabs.Length; i++)
            {
                if (keyboardTabPages[i] != null)
                    keyboardTabPages[i].Visible = i == Keyboard.ActiveCategory;
                if (keyboardTabBtns[i] != null)
                    SyncButtonSelected(keyboardTabBtns[i], i == Keyboard.ActiveCategory);
            }
        }

        private bool HandleOptionsListClick(int x, int y)
        {
            if (optionsCharPageEl != null && optionsCharPageEl.Visible)
                foreach (var (rect, opt) in visibleCharOptionRows)
                    if (rect.Contains(x, y))
                    {
                        BlurTextInputs();
                        Options.SetPendingCharacterOption(opt, !Options.GetPendingCharacterOption(opt));
                        return true;
                    }

            if (optionsChatPageEl != null && optionsChatPageEl.Visible)
                foreach (var (rect, sliderRect, rowIdx) in visibleChatOptionRows)
                    if (rect.Contains(x, y))
                    {
                        BlurTextInputs();
                        var row = HudOptionsState.ChatOptionRows[rowIdx];
                        if (row.IsSlider && sliderRect.Width > 0)
                        {
                            var frac = Math.Clamp((x - sliderRect.X) / (float)sliderRect.Width, 0f, 1f);
                            if (row.ChannelBit == 0)
                                Options.SetPendingChatInactiveOpacity(frac);
                            else
                                Options.SetPendingChatActiveOpacity(frac);
                        }
                        else if (!row.IsHeader && row.WindowIndex >= 0 && row.WindowIndex < 5)
                        {
                            var bit = 1ul << row.ChannelBit;
                            Options.PendingChatFilters[row.WindowIndex] ^= bit;
                            Options.ChatDirty = true;
                        }
                        return true;
                    }

            if (optionsConfigPageEl != null && optionsConfigPageEl.Visible)
                foreach (var (rect, toggleRect, sliderRect, rowIdx) in visibleConfigOptionRows)
                    if (rect.Contains(x, y))
                    {
                        BlurTextInputs();
                        ApplyConfigRowClick(HudOptionsState.ConfigOptionRows[rowIdx], toggleRect, sliderRect, x, y);
                        return true;
                    }

            return false;
        }

        private void ApplyConfigRowClick(HudConfigOptionRow row, UiRect toggleRect, UiRect sliderRect, int x, int y)
        {
            var p = Options.PendingPreferences;
            switch (row.Kind)
            {
                case HudConfigOptionKind.Bool:
                    SetConfigBool(p, row.Key, !GetConfigBool(p, row.Key));
                    Options.ConfigDirty = true;
                    break;
                case HudConfigOptionKind.FloatSlider:
                    if (sliderRect.Width > 0)
                    {
                        var frac = Math.Clamp((x - sliderRect.X) / (float)sliderRect.Width, 0f, 1f);
                        SetConfigFloat(p, row.Key, row.Min + frac * (row.Max - row.Min));
                        Options.ConfigDirty = true;
                    }
                    break;
                case HudConfigOptionKind.BoolSlider:
                    if (sliderRect.Width > 0 && sliderRect.Contains(x, y))
                    {
                        var frac = Math.Clamp((x - sliderRect.X) / (float)sliderRect.Width, 0f, 1f);
                        SetConfigFloat(p, row.Key, row.Min + frac * (row.Max - row.Min));
                        Options.ConfigDirty = true;
                    }
                    else if (toggleRect.Contains(x, y) || !sliderRect.Contains(x, y))
                    {
                        SetConfigBool(p, row.Key, !GetConfigBool(p, row.Key));
                        Options.ConfigDirty = true;
                    }
                    break;
                case HudConfigOptionKind.Choice:
                    if (row.Choices != null && row.Choices.Length > 0)
                    {
                        var cur = GetConfigChoice(p, row.Key);
                        var idx = Array.FindIndex(row.Choices, c => string.Equals(c, cur, StringComparison.OrdinalIgnoreCase));
                        var next = row.Choices[(idx + 1) % row.Choices.Length];
                        SetConfigChoice(p, row.Key, next);
                        Options.ConfigDirty = true;
                    }
                    break;
            }
        }

        private static bool GetConfigBool(ClientPreferencesStore p, string key) => key switch
        {
            "StereoSound" => p.StereoSound,
            "EffectSound" => p.EffectSoundEnabled,
            "AmbientSound" => p.AmbientSoundEnabled,
            "InterfaceSound" => p.InterfaceSoundEnabled,
            "PlaySoundOnlyWhenActive" => p.PlaySoundOnlyWhenActive,
            "AlignCameraToSlope" => p.AlignCameraToSlope,
            "LandscapeDetailTextures" => p.LandscapeDetailTextures,
            "BuildingDetailTextures" => p.BuildingDetailTextures,
            "BorderlessWindow" => p.BorderlessWindow,
            "TurnWithTheMouse" => p.TurnWithTheMouse,
            "InvertMouseY" => p.InvertMouseY,
            "ShowTooltips" => p.ShowTooltips,
            _ => false
        };

        private static void SetConfigBool(ClientPreferencesStore p, string key, bool val)
        {
            switch (key)
            {
                case "StereoSound": p.StereoSound = val; break;
                case "EffectSound": p.EffectSoundEnabled = val; break;
                case "AmbientSound": p.AmbientSoundEnabled = val; break;
                case "InterfaceSound": p.InterfaceSoundEnabled = val; break;
                case "PlaySoundOnlyWhenActive": p.PlaySoundOnlyWhenActive = val; break;
                case "AlignCameraToSlope": p.AlignCameraToSlope = val; break;
                case "LandscapeDetailTextures": p.LandscapeDetailTextures = val; break;
                case "BuildingDetailTextures": p.BuildingDetailTextures = val; break;
                case "BorderlessWindow": p.BorderlessWindow = val; break;
                case "TurnWithTheMouse": p.TurnWithTheMouse = val; break;
                case "InvertMouseY": p.InvertMouseY = val; break;
                case "ShowTooltips": p.ShowTooltips = val; break;
            }
        }

        private static float GetConfigFloat(ClientPreferencesStore p, string key) => key switch
        {
            "EffectSound" => p.EffectSoundVolume,
            "AmbientSound" => p.AmbientSoundVolume,
            "InterfaceSound" => p.InterfaceSoundVolume,
            "CameraStiffness" => p.CameraStiffness,
            "CameraAdjustmentSpeed" => p.CameraAdjustmentSpeed,
            "FieldOfView" => p.FieldOfView,
            "MouseLookSensitivity" => p.MouseLookSensitivity,
            "TooltipDelay" => p.TooltipDelay,
            _ => 0f
        };

        private static void SetConfigFloat(ClientPreferencesStore p, string key, float val)
        {
            switch (key)
            {
                case "EffectSound": p.EffectSoundVolume = val; break;
                case "AmbientSound": p.AmbientSoundVolume = val; break;
                case "InterfaceSound": p.InterfaceSoundVolume = val; break;
                case "CameraStiffness": p.CameraStiffness = val; break;
                case "CameraAdjustmentSpeed": p.CameraAdjustmentSpeed = val; break;
                case "FieldOfView": p.FieldOfView = val; break;
                case "MouseLookSensitivity": p.MouseLookSensitivity = val; break;
                case "TooltipDelay": p.TooltipDelay = val; break;
            }
        }

        private static string GetConfigChoice(ClientPreferencesStore p, string key) => key switch
        {
            "LandscapeDrawDistance" => p.LandscapeDrawDistance.ToString(CultureInfo.InvariantCulture),
            "TextureFiltering" => p.TextureFiltering,
            _ => string.Empty
        };

        private static void SetConfigChoice(ClientPreferencesStore p, string key, string val)
        {
            switch (key)
            {
                case "LandscapeDrawDistance":
                    if (int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out var d))
                        p.LandscapeDrawDistance = d;
                    break;
                case "TextureFiltering":
                    p.TextureFiltering = val;
                    break;
            }
        }

        private void SyncOptionsPanels()
        {
            if (!ShowPanelsDock || ActiveTab != HudPanelTab.Options)
                return;

            SetButtonEnabledState(optionsCharApplyBtn, Options.CharacterDirty);
            SetButtonEnabledState(optionsCharResetBtn, Options.CharacterDirty);
            SetButtonEnabledState(optionsChatApplyBtn, Options.ChatDirty);
            SetButtonEnabledState(optionsChatResetBtn, Options.ChatDirty);
            SetButtonEnabledState(optionsConfigApplyBtn, Options.ConfigDirty);
            SetButtonEnabledState(optionsConfigResetBtn, Options.ConfigDirty);
        }

        private static void SetButtonEnabledState(UiElement btn, bool enabled)
        {
            if (btn == null)
                return;
            btn.Enabled = enabled;
            var state = enabled ? UiElement.StateNormal : UiElement.StateDisabled;
            if (btn.HasState(state))
                btn.SetState(state);
        }

        private void SyncKeyboardModal()
        {
            if (keyboardModalPanel == null)
                return;
            keyboardModalPanel.Visible = Keyboard.IsOpen;
            if (!Keyboard.IsOpen)
                return;
            if (keyboardFileLabelEl != null)
                keyboardFileLabelEl.Text = Keyboard.KeymapFile;
            SetButtonEnabledState(keyboardRevertBtn, Keyboard.Dirty);
        }

        private static void DrawCheckboxGlyph(UiDrawList list, UiRect box, bool checkedVal, UiRect clip)
        {
            var texId = checkedVal ? OptionsCheckboxOnTexId : OptionsCheckboxOffTexId;
            list.AddImage(texId, new UiRect(box.X, box.Y, 13, 13), new System.Numerics.Vector4(0f, 0f, 1f, 1f), UiColor.White, clip);
        }

        private static void DrawSliderBar(UiDrawList list, UiRect track, float frac, bool enabled, UiRect clip)
        {
            var clamped = Math.Clamp(frac, 0f, 1f);
            var tint = enabled ? UiColor.White : new UiColor(150, 150, 150, 210);
            var trackRect = new UiRect(track.X, track.Y, track.Width, 12);
            list.AddImage(OptionsSliderTrackTexId, trackRect, new System.Numerics.Vector4(0f, 0f, 1f, 1f), tint, clip);
            const int ThumbW = 7;
            var knobX = trackRect.X + (int)MathF.Round(Math.Max(0, trackRect.Width - ThumbW) * clamped);
            list.AddImage(OptionsSliderThumbTexId, new UiRect(knobX, trackRect.Y, ThumbW, 12), new System.Numerics.Vector4(0f, 0f, 1f, 1f), tint, clip);
        }

        private static void DrawOptionsHeader(UiDrawList list, UiFont font, UiRect rowRect, string label, bool drawDividerAbove, UiRect clip)
        {
            if (drawDividerAbove)
                list.AddImage(OptionsDividerTexId, new UiRect(rowRect.X, rowRect.Y - 1, rowRect.Width, 6), new System.Numerics.Vector4(0f, 0f, 1f, 1f), UiColor.White, clip);
            font.EmitText(list, label, rowRect.X + 2, rowRect.Y + (drawDividerAbove ? 4 : 2), rowRect.Width - 4, new UiColor(255, 239, 0, 255), UiColor.Black, clip, oneLine: true);
        }

        private void DrawCharOptionsList(UiElement el, UiDrawList list, UiRect clip)
        {
            var font = currentFontResolver?.Invoke(0x40000008u) ?? currentFontResolver?.Invoke(DefaultFontId);
            if (font == null)
                return;

            var rows = HudOptionsState.CharacterOptionRows;
            const int RowH = 20;
            var visibleRows = Math.Max(1, el.Bounds.Height / RowH);
            var maxScroll = Math.Max(0, rows.Length - visibleRows);
            optionsCharScrollOffset = Math.Clamp(optionsCharScrollOffset, 0, maxScroll);
            if (optionsCharScrollEl != null)
            {
                optionsCharScrollEl.Visible = maxScroll > 0;
                if (maxScroll > 0)
                    UiElement.SyncVerticalScrollbarThumb(optionsCharScrollEl, optionsCharScrollOffset, maxScroll, visibleRows);
            }

            var y = el.Bounds.Y + 2;
            var rowW = Math.Max(0, el.Bounds.Width - 6);
            for (var i = optionsCharScrollOffset; i < rows.Length && y + RowH <= el.Bounds.Bottom; i++)
            {
                var row = rows[i];
                var rowRect = new UiRect(el.Bounds.X + 2, y, rowW, RowH);
                if (row.IsHeader)
                    DrawOptionsHeader(list, font, rowRect, row.Label, i > optionsCharScrollOffset, clip);
                else
                {
                    var checkedVal = Options.GetPendingCharacterOption(row.Option);
                    DrawCheckboxGlyph(list, new UiRect(rowRect.X + 3, y + 3, 13, 13), checkedVal, clip);
                    font.EmitText(list, row.Label, rowRect.X + 20, y + 2, Math.Max(0, rowRect.Width - 24), UiColor.White, UiColor.Black, clip, oneLine: true);
                    var clipped = rowRect.Intersect(clip);
                    if (!clipped.IsEmpty)
                        visibleCharOptionRows.Add((clipped, row.Option));
                }
                y += RowH;
            }
        }

        private void DrawChatOptionsList(UiElement el, UiDrawList list, UiRect clip)
        {
            var font = currentFontResolver?.Invoke(0x40000008u) ?? currentFontResolver?.Invoke(DefaultFontId);
            if (font == null)
                return;

            var rows = HudOptionsState.ChatOptionRows;
            const int RowH = 20;
            var visibleRows = Math.Max(1, el.Bounds.Height / RowH);
            var maxScroll = Math.Max(0, rows.Length - visibleRows);
            optionsChatScrollOffset = Math.Clamp(optionsChatScrollOffset, 0, maxScroll);
            if (optionsChatScrollEl != null)
            {
                optionsChatScrollEl.Visible = maxScroll > 0;
                if (maxScroll > 0)
                    UiElement.SyncVerticalScrollbarThumb(optionsChatScrollEl, optionsChatScrollOffset, maxScroll, visibleRows);
            }

            var y = el.Bounds.Y + 2;
            var rowW = Math.Max(0, el.Bounds.Width - 6);
            for (var i = optionsChatScrollOffset; i < rows.Length && y + RowH <= el.Bounds.Bottom; i++)
            {
                var row = rows[i];
                var rowRect = new UiRect(el.Bounds.X + 2, y, rowW, RowH);
                if (row.IsHeader)
                    DrawOptionsHeader(list, font, rowRect, row.Label, i > optionsChatScrollOffset, clip);
                else if (row.IsSlider)
                {
                    var val = row.ChannelBit == 0 ? Options.PendingChatInactiveOpacity : Options.PendingChatActiveOpacity;
                    var sliderW = Math.Clamp(rowW - 140, 60, 120);
                    var sliderRect = new UiRect(rowRect.Right - sliderW - 4, y + 4, sliderW, 12);
                    font.EmitText(list, row.Label, rowRect.X + 4, y + 2, Math.Max(20, sliderRect.X - rowRect.X - 10), UiColor.White, UiColor.Black, clip, horizontalJustification: 3u, oneLine: true);
                    DrawSliderBar(list, sliderRect, val, enabled: true, clip);
                    var clipped = rowRect.Intersect(clip);
                    if (!clipped.IsEmpty)
                        visibleChatOptionRows.Add((clipped, sliderRect, i));
                }
                else
                {
                    var checkedVal = (Options.PendingChatFilters[row.WindowIndex] & (1ul << row.ChannelBit)) != 0;
                    DrawCheckboxGlyph(list, new UiRect(rowRect.X + 3, y + 3, 13, 13), checkedVal, clip);
                    font.EmitText(list, row.Label, rowRect.X + 20, y + 2, Math.Max(0, rowRect.Width - 24), UiColor.White, UiColor.Black, clip, oneLine: true);
                    var clipped = rowRect.Intersect(clip);
                    if (!clipped.IsEmpty)
                        visibleChatOptionRows.Add((clipped, default, i));
                }
                y += RowH;
            }
        }

        private void DrawConfigOptionsList(UiElement el, UiDrawList list, UiRect clip)
        {
            var font = currentFontResolver?.Invoke(0x40000008u) ?? currentFontResolver?.Invoke(DefaultFontId);
            if (font == null)
                return;

            var rows = HudOptionsState.ConfigOptionRows;
            const int RowH = 22;
            var visibleRows = Math.Max(1, el.Bounds.Height / RowH);
            var maxScroll = Math.Max(0, rows.Length - visibleRows);
            optionsConfigScrollOffset = Math.Clamp(optionsConfigScrollOffset, 0, maxScroll);
            if (optionsConfigScrollEl != null)
            {
                optionsConfigScrollEl.Visible = maxScroll > 0;
                if (maxScroll > 0)
                    UiElement.SyncVerticalScrollbarThumb(optionsConfigScrollEl, optionsConfigScrollOffset, maxScroll, visibleRows);
            }

            var p = Options.PendingPreferences;
            var y = el.Bounds.Y + 2;
            var rowW = Math.Max(0, el.Bounds.Width - 6);
            for (var i = optionsConfigScrollOffset; i < rows.Length && y + RowH <= el.Bounds.Bottom; i++)
            {
                var row = rows[i];
                var rowRect = new UiRect(el.Bounds.X + 2, y, rowW, RowH);
                if (row.Kind == HudConfigOptionKind.Header)
                    DrawOptionsHeader(list, font, rowRect, row.Label, i > optionsConfigScrollOffset, clip);
                else if (row.Kind == HudConfigOptionKind.Bool)
                {
                    var box = new UiRect(rowRect.X + 3, y + 4, 13, 13);
                    DrawCheckboxGlyph(list, box, GetConfigBool(p, row.Key), clip);
                    font.EmitText(list, row.Label, rowRect.X + 20, y + 3, Math.Max(0, rowRect.Width - 24), UiColor.White, UiColor.Black, clip, oneLine: true);
                    var clipped = rowRect.Intersect(clip);
                    if (!clipped.IsEmpty)
                        visibleConfigOptionRows.Add((clipped, box, default, i));
                }
                else if (row.Kind == HudConfigOptionKind.FloatSlider)
                {
                    var val = GetConfigFloat(p, row.Key);
                    var frac = row.Max > row.Min ? (val - row.Min) / (row.Max - row.Min) : 0f;
                    var sliderW = Math.Clamp(rowW / 3, 72, 110);
                    var sliderRect = new UiRect(rowRect.Right - sliderW - 4, y + 5, sliderW, 12);
                    var display = row.Max > 2f
                        ? string.Create(CultureInfo.InvariantCulture, $"{row.Label}: {val:0.#}")
                        : string.Create(CultureInfo.InvariantCulture, $"{row.Label}: {(int)MathF.Round(frac * 100f)}%");
                    font.EmitText(list, display, rowRect.X + 4, y + 3, Math.Max(20, sliderRect.X - rowRect.X - 8), UiColor.White, UiColor.Black, clip, oneLine: true);
                    DrawSliderBar(list, sliderRect, frac, enabled: true, clip);
                    var clipped = rowRect.Intersect(clip);
                    if (!clipped.IsEmpty)
                        visibleConfigOptionRows.Add((clipped, default, sliderRect, i));
                }
                else if (row.Kind == HudConfigOptionKind.BoolSlider)
                {
                    var enabled = GetConfigBool(p, row.Key);
                    var val = GetConfigFloat(p, row.Key);
                    var frac = row.Max > row.Min ? (val - row.Min) / (row.Max - row.Min) : 0f;
                    var box = new UiRect(rowRect.X + 3, y + 4, 13, 13);
                    var sliderW = Math.Clamp(rowW / 3, 72, 110);
                    var sliderRect = new UiRect(rowRect.Right - sliderW - 4, y + 5, sliderW, 12);
                    DrawCheckboxGlyph(list, box, enabled, clip);
                    font.EmitText(list, row.Label, rowRect.X + 20, y + 3, Math.Max(20, sliderRect.X - rowRect.X - 24), enabled ? UiColor.White : new UiColor(150, 150, 155, 255), UiColor.Black, clip, oneLine: true);
                    DrawSliderBar(list, sliderRect, frac, enabled, clip);
                    var clipped = rowRect.Intersect(clip);
                    if (!clipped.IsEmpty)
                        visibleConfigOptionRows.Add((clipped, box, sliderRect, i));
                }
                else if (row.Kind == HudConfigOptionKind.Choice)
                {
                    var cur = GetConfigChoice(p, row.Key);
                    var pillW = 86;
                    var pillRect = new UiRect(rowRect.Right - pillW - 4, y + 2, pillW, RowH - 4);
                    list.AddSolid(pillRect, new UiColor(36, 44, 34, 230), clip);
                    font.EmitText(list, row.Label, rowRect.X + 4, y + 3, Math.Max(20, pillRect.X - rowRect.X - 8), UiColor.White, UiColor.Black, clip, oneLine: true);
                    font.EmitText(list, cur, pillRect.X + 4, y + 3, pillRect.Width - 8, new UiColor(245, 228, 165, 255), UiColor.Black, clip, horizontalJustification: 1u, oneLine: true);
                    var clipped = rowRect.Intersect(clip);
                    if (!clipped.IsEmpty)
                        visibleConfigOptionRows.Add((clipped, pillRect, default, i));
                }
                y += RowH;
            }
        }

        private static readonly string[] KeyboardCategoryTitles = { "Movement", "Camera", "Combat", "UI", "CharacterSettings", "Emotes" };

        private void DrawKeyboardCategoryList(int catIndex, UiElement el, UiDrawList list, UiRect clip)
        {
            var font = currentFontResolver?.Invoke(DefaultFontId);
            if (font == null)
                return;

            var titleFont = currentFontResolver?.Invoke(0x4000000Cu) ?? font;
            var entries = Keyboard.GetCategoryEntries(catIndex);
            // Retail Keyboard Config uses 40px rows: one gold category header row followed by command rows with three 100x32 3-slice red keycap buttons.
            const int RowH = 40;
            var totalRows = entries.Count + 1;
            var visibleRows = Math.Max(1, el.Bounds.Height / RowH);
            var maxScroll = Math.Max(0, totalRows - visibleRows);
            keyboardScrollOffsets[catIndex] = Math.Clamp(keyboardScrollOffsets[catIndex], 0, maxScroll);
            var scrollEl = keyboardListScrolls[catIndex];
            if (scrollEl != null)
            {
                scrollEl.Visible = maxScroll > 0;
                if (maxScroll > 0)
                    UiElement.SyncVerticalScrollbarThumb(scrollEl, keyboardScrollOffsets[catIndex], maxScroll, visibleRows);
            }

            var y = el.Bounds.Y;
            var bindColW = 100;
            var labelW = Math.Max(80, Math.Min(266, el.Bounds.Width - bindColW * 3 - 4));
            var startX = el.Bounds.X + el.Bounds.Width - bindColW * 3;
            var fullUv = new System.Numerics.Vector4(0f, 0f, 1f, 1f);
            for (var r = keyboardScrollOffsets[catIndex]; r < totalRows && y < el.Bounds.Bottom; r++)
            {
                if (r == 0)
                {
                    var catTitle = catIndex >= 0 && catIndex < KeyboardCategoryTitles.Length ? KeyboardCategoryTitles[catIndex] : string.Empty;
                    var titleY = y + Math.Max(0, (RowH - titleFont.LineHeight) / 2);
                    titleFont.EmitText(list, catTitle, el.Bounds.X + 4, titleY, Math.Max(60, el.Bounds.Width - 8), new UiColor(218, 167, 85, 255), UiColor.Black, clip, oneLine: true);
                    y += RowH;
                    continue;
                }

                var entry = entries[r - 1];
                var labelY = y + Math.Max(0, (RowH - font.LineHeight) / 2);
                font.EmitText(list, entry.Label, el.Bounds.X + 4, labelY, labelW, UiColor.White, UiColor.Black, clip, oneLine: true);
                for (var s = 0; s < 3; s++)
                {
                    var cellRect = new UiRect(startX + s * bindColW, y + 4, bindColW, 32);
                    var awaiting = ReferenceEquals(Keyboard.AwaitingEntry, entry) && Keyboard.AwaitingSlot == s;
                    var hasBind = !string.IsNullOrEmpty(entry.Binds[s]);
                    if (awaiting || hasBind)
                    {
                        var capW = Math.Min(32, cellRect.Width / 2);
                        var midW = Math.Max(0, cellRect.Width - capW * 2);
                        var tint = awaiting ? new UiColor(255, 225, 130, 255) : UiColor.White;
                        list.AddImage(0x06004C96u, new UiRect(cellRect.X, cellRect.Y, capW, 32), fullUv, tint, clip);
                        if (midW > 0)
                            list.AddImage(0x06004C99u, new UiRect(cellRect.X + capW, cellRect.Y, midW, 32), fullUv, tint, clip);
                        list.AddImage(0x06004C9Cu, new UiRect(cellRect.Right - capW, cellRect.Y, capW, 32), fullUv, tint, clip);
                        var text = awaiting ? "[Press Key]" : entry.Binds[s];
                        var textY = cellRect.Y + Math.Max(0, (32 - font.LineHeight) / 2);
                        font.EmitText(list, text, cellRect.X + 4, textY, cellRect.Width - 8, UiColor.White, UiColor.Black, clip, horizontalJustification: 1u, oneLine: true);
                    }
                    var clipped = cellRect.Intersect(clip);
                    if (!clipped.IsEmpty)
                        visibleKeybindCells.Add((clipped, entry, s));
                }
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

        private void DrawChatLog(UiElement el, UiDrawList list, UiRect clip)
        {
            visibleTellLinks.Clear();

            var font = currentFontResolver?.Invoke(el.FontId != 0 ? el.FontId : DefaultFontId);
            if (font == null)
                return;

            var activeTab = Chat.ActiveTab;
            var lineH = Math.Max(12, font.LineHeight);
            var logTop = el.Bounds.Y + 2;
            var availableH = Math.Max(0, el.Bounds.Bottom - logTop - 2);
            if (chatScrollEl != null)
            {
                var visibleLines = Math.Max(1, availableH / lineH);
                var maxScroll = Math.Max(0, activeTab.Lines.Count - visibleLines);
                var thumbPos = Math.Clamp(maxScroll - activeTab.ScrollOffset, 0, maxScroll);
                UiElement.SyncVerticalScrollbarThumb(chatScrollEl, thumbPos, maxScroll, visibleLines);
            }
            if (activeTab.Lines.Count == 0)
                return;

            var maxW = Math.Max(0, el.Bounds.Width - 8);
            var end = Math.Max(0, activeTab.Lines.Count - activeTab.ScrollOffset);

            // Walk backward from the bottom-most visible message so wrapped multi-line messages never overlap or push off-screen.
            visibleChatScratch.Clear();
            var usedH = 0;
            for (var i = end - 1; i >= 0; i--)
            {
                var entry = activeTab.Lines[i];
                var h = Math.Max(lineH, font.Measure(entry.Text, maxW).Height);
                if (visibleChatScratch.Count > 0 && usedH + h > availableH)
                    break;
                visibleChatScratch.Add((entry, h));
                usedH += h;
            }

            var y = logTop;
            var logClip = clip.Intersect(new UiRect(el.Bounds.X, logTop, el.Bounds.Width, Math.Max(0, el.Bounds.Bottom - logTop)));
            for (var i = visibleChatScratch.Count - 1; i >= 0; i--)
            {
                var (entry, h) = visibleChatScratch[i];
                font.EmitText(list, entry.Text, el.Bounds.X + 4, y, maxW, entry.Color, null, logClip);
                if (!string.IsNullOrEmpty(entry.TellTarget))
                {
                    var clippedLink = new UiRect(el.Bounds.X + 4, y, maxW, h).Intersect(logClip);
                    if (!clippedLink.IsEmpty)
                        visibleTellLinks.Add((clippedLink, entry.TellTarget));
                }
                y += h;
            }
        }

        private void DrawFallbackVitals(UiElement el, UiDrawList list, UiRect clip)
        {
            var font = currentFontResolver?.Invoke(DefaultFontId);
            DrawBar(list, font, el.Bounds.X + 8, el.Bounds.Y + 8, el.Bounds.Width - 16, 14, Vitals.Health, Vitals.MaxHealth, new UiColor(190, 42, 42, 240), "HP", clip);
            DrawBar(list, font, el.Bounds.X + 8, el.Bounds.Y + 27, el.Bounds.Width - 16, 14, Vitals.Stamina, Vitals.MaxStamina, new UiColor(195, 170, 40, 240), "ST", clip);
            DrawBar(list, font, el.Bounds.X + 8, el.Bounds.Y + 46, el.Bounds.Width - 16, 14, Vitals.Mana, Vitals.MaxMana, new UiColor(45, 95, 200, 240), "MN", clip);
        }

        private static void DrawBar(UiDrawList list, UiFont font, int x, int y, int w, int h, int value, int max, UiColor fill, string label, UiRect clip)
        {
            list.AddSolid(new UiRect(x, y, w, h), new UiColor(24, 24, 30, 230), clip);
            var frac = max > 0 ? Math.Clamp(value / (float)max, 0f, 1f) : 0f;
            var fillW = (int)MathF.Round(w * frac);
            if (fillW > 0)
                list.AddSolid(new UiRect(x, y, fillW, h), fill, clip);
            font?.EmitText(list, $"{label} {value}/{max}", x + 4, y, w - 8, UiColor.White, UiColor.Black, clip);
        }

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
            salvageWarningTextEl = page.FindById(SalvageWarningTextId);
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
            if (salvageWarningTextEl != null)
                salvageWarningTextEl.Text = Salvage.FormatHeaderText();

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
                            stackCount: item.StackCount,
                            tooltip: item.Name);
                    }
                    else
                        UiElement.SetItemSlotContent(slot, 0);
                }
            }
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
                        if (!accepted || !Slumlord.IsOpen || Slumlord.SlumlordId != slumlordId)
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
                        if (!accepted || !Slumlord.IsOpen || Slumlord.SlumlordId != slumlordId)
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
                    UiElement.SetItemSlotContent(slot, ResolveIcon(item.Icon), stackCount: item.StackCount, tooltip: item.Name);
                }
                else
                    UiElement.SetItemSlotContent(slot, 0);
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
                    if (left != null)
                        left.Visible = false;
                    if (right != null)
                        right.Visible = false;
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
                for (var i = 0; i < BarberColorSpotIds.Length; i++)
                {
                    var spotIdx = i;
                    var spot = barberColorWheelEl.FindById(BarberColorSpotIds[i]);
                    barberColorSpots[i] = spot;
                    if (spot != null)
                    {
                        spot.Clicked = _ => Barber.SelectColorSpot(spotIdx);
                        spot.CustomDraw = (el, list, clip) =>
                        {
                            if (el.Bounds.Width < 10 || el.Bounds.Height < 10)
                                return;
                            var color = Barber.GetSwatchColor(spotIdx);
                            if (color.A == 0)
                                return;
                            var size = Math.Max(6, Math.Min(el.Bounds.Width, el.Bounds.Height) - 16);
                            var sx = el.Bounds.X + (el.Bounds.Width - size) / 2;
                            var sy = el.Bounds.Y + (el.Bounds.Height - size) / 2;
                            list.AddSolid(new UiRect(sx, sy, size, size), color, clip);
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

            var applyBtn = modal.FindById(BarberApplyBtnId);
            if (applyBtn != null)
                applyBtn.Clicked = _ =>
                {
                    if (!Barber.IsOpen)
                        return;
                    var finish = Barber.BuildFinishData();
                    CloseBarberModal(notifyCancelled: false);
                    BarberApplied?.Invoke(finish);
                };

            var cancelBtn = modal.FindById(BarberCancelBtnId);
            if (cancelBtn != null)
                cancelBtn.Clicked = _ => CloseBarberModal(notifyCancelled: true);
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
                    barberColorSpots[i].Visible = i < activeColorCount;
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
        }
    }
}
