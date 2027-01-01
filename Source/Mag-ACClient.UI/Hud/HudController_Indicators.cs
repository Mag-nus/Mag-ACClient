using System;
using System.Collections.Generic;

using Mag_ACClient.Assets;

namespace Mag_ACClient.UI
{
    public sealed partial class HudController
    {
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
        private const uint EffectRowIconId = 0x10000129u;
        private const uint EffectRowNameId = 0x1000012Au;
        private const uint EffectRowDurationId = 0x1000012Bu;
        private static uint EffectsStringTableId => DatIds.UiStrings;
        private const uint PanelsVitaeSlotId = 0x1000018Au;
        private const uint VitaeMainTextId = 0x100001C3u;
        private const uint PanelsLinkStatusSlotId = 0x10000187u;
        private const uint LinkStatusMainTextId = 0x10000169u;

        private readonly List<HudEnchantmentEntry> beneficialEnchantments = new List<HudEnchantmentEntry>();
        private readonly List<HudEnchantmentEntry> harmfulEnchantments = new List<HudEnchantmentEntry>();

        private UiElement indicatorsPanel;

        /// <summary>
        /// Where the indicator lamps panel is on screen, once laid out.
        /// </summary>
        public UiRect? IndicatorsBounds => indicatorsPanel is { Visible: true } panel && !panel.Bounds.IsEmpty ? panel.Bounds : null;
        private UiElement linkLampEl;
        private UiElement buffsLampEl;
        private UiElement debuffsLampEl;
        private UiElement vitaeLampEl;
        private UiElement burdenLampEl;
        private UiElement miniGameLampEl;
        private UiElement vitaeTextEl;
        private UiElement linkStatusTextEl;
        private (float PacketLoss, float? RoundTripMs)? linkStatusShown;
        private string linkStatusText;
        private UiElement buffsListEl;
        private UiElement buffsScrollEl;
        private UiElement buffsInfoEl;
        private UiElement debuffsListEl;
        private UiElement debuffsScrollEl;
        private UiElement debuffsInfoEl;
        private UiElement buffsInfoScrollEl;
        private UiElement debuffsInfoScrollEl;

        private bool linkPingAnswered;

        private readonly ScrollState buffsScroll = new ScrollState();
        private readonly ScrollState debuffsScroll = new ScrollState();
        private uint selectedBuffSpellId;
        private uint selectedDebuffSpellId;

        public float? LinkRoundTripMs { get; set; }
        public float LinkPacketLoss { get; set; }
        public long LinkDatagramsSent { get; set; }
        public long LinkDatagramsReceived { get; set; }
        public long LinkPacketsResent { get; set; }

        public bool ShowSpellDurations { get; set; } = true;

        public double SecondsSinceLastServerPacket { get; set; }
        private double lastLinkStateSeconds = double.NegativeInfinity;
        private uint checkedLinkState;

        public Action PingRequested { get; set; }

        public float VitaeMultiplier { get; set; } = 1f;
        public int VitaePenaltyPercent { get; private set; }
        public string VitaePanelText { get; private set; } = CombatMessageFormatter.FormatVitaePanel(1f, 0, 0, 0).Text;

        public IReadOnlyList<HudEnchantmentEntry> BeneficialEnchantments => beneficialEnchantments;
        public IReadOnlyList<HudEnchantmentEntry> HarmfulEnchantments => harmfulEnchantments;

        public void UpdateVitae(float multiplier, int deathLevel, int characterLevel, long vitaeCpPool, bool isInitialSync = false)
        {
            var prevMult = VitaeMultiplier;
            VitaeMultiplier = Math.Clamp(multiplier, 0f, 1f);
            var (penalty, _, text) = CombatMessageFormatter.FormatVitaePanel(VitaeMultiplier, deathLevel, characterLevel, vitaeCpPool);
            VitaePenaltyPercent = penalty;
            VitaePanelText = text;

            // Retail gmVitaeUI::RecvNotice_VitaeChanged auto-opens the Vitae panel only on mid-session worsening, never on initial login sync.
            if (!isInitialSync && VitaeMultiplier < prevMult - 0.0001f && (!ShowPanelsDock || ActiveTab != HudPanelTab.Vitae))
            {
                SelectTab(HudPanelTab.Vitae);
                ShowPanelsDock = true;
            }
        }

        private void BindIndicatorPanelCloseButton(UiElement page)
        {
            var closeBtn = page?.FindById(0x100000FCu);
            if (closeBtn == null)
                return;
            closeBtn.Clicked = _ => CloseDockOrRestorePrevious();
        }

        private void ToggleIndicatorPanel(HudPanelTab tab)
        {
            if (ShowPanelsDock && ActiveTab == tab)
                CloseDockOrRestorePrevious();
            else
            {
                SelectTab(tab);
                ShowPanelsDock = true;
                if (tab == HudPanelTab.LinkStatus)
                    RequestLinkPingNow();
            }
        }

        /// <summary>
        /// The link status panel pings again five seconds after an answer.
        /// </summary>
        public void OnPingAnswered() => linkPingAnswered = true;

        private void RequestLinkPingNow()
        {
            lastLinkPingRequestSeconds = hudElapsedSeconds;
            linkPingAnswered = false;
            PingRequested?.Invoke();
        }

        private static void SyncEffectsInfoText(UiElement infoEl, UiElement scrollEl, List<HudEnchantmentEntry> list, uint selectedId)
        {
            if (infoEl == null)
                return;

            scrollEl?.SyncScrollbar(infoEl.TextScroll);
            // retail: gmEffectsUI::UpdateSelection asks the spell table, so one that another overrides still shows
            ACE.DatLoader.Entity.SpellBase spell = null;
            if (selectedId != 0)
                ACE.DatLoader.DatManager.PortalDat?.SpellTable?.Spells.TryGetValue(selectedId, out spell);
            var selected = selectedId != 0 ? list.Find(e => e.SpellId == selectedId) : null;
            var name = selected?.Name ?? spell?.Name;
            var description = selected?.Description ?? spell?.Desc;
            var text = list.Count == 0 ? EffectsText("ID_Effects_Info_NoSpells")
                : name == null ? EffectsText("ID_Effects_Info_SelectASpell")
                : string.IsNullOrEmpty(description) ? name
                : $"{name}\n\n{description}";
            if (infoEl.Text == text)
                return;

            infoEl.Text = text;
            infoEl.TextScroll.Offset = 0;
        }

        private static string EffectsText(string id)
        {
            return UiElement.ResolveStringTableText(EffectsStringTableId, ACE.DatLoader.FileTypes.SpellTable.ComputeHash(id), string.Empty);
        }

        // The effects list on screen, or null.
        private UiElement ShownEffectsList()
        {
            if (!ShowPanelsDock)
                return null;
            return ActiveTab == HudPanelTab.Buffs ? buffsListEl : ActiveTab == HudPanelTab.Debuffs ? debuffsListEl : null;
        }

        // retail: gmEffectsUI::RebuildList, a row per spell from the first template the list names
        private void SyncEffectsPanel()
        {
            var listEl = ShownEffectsList();
            if (listEl == null)
                return;

            var buffs = listEl == buffsListEl;
            var entries = buffs ? beneficialEnchantments : harmfulEnchantments;
            var selectedId = buffs ? selectedBuffSpellId : selectedDebuffSpellId;
            SyncEffectsInfoText(buffs ? buffsInfoEl : debuffsInfoEl, buffs ? buffsInfoScrollEl : debuffsInfoScrollEl, entries, selectedId);
            SyncListRows(listEl, buffs ? buffsScrollEl : debuffsScrollEl, buffs ? buffsScroll : debuffsScroll, entries,
                e => e.SpellId == selectedId, FillEffectRow);
        }

        private void FillEffectRow(UiElement row, HudEnchantmentEntry effect)
        {
            if (row.FindById(EffectRowIconId) is { } iconEl)
                iconEl.ImageTextureId = ResolveSpellIcon(effect.SpellId, effect.IconId);
            SetChildText(row, EffectRowNameId, effect.Name);
            SetChildText(row, EffectRowDurationId, SpellFormulaResolver.FormatEnchantmentDuration(effect.RemainingSeconds, ShowSpellDurations));
        }

        private void BindEffectsPanelElements()
        {
            if (panelPages.TryGetValue(HudPanelTab.Buffs, out var buffsPage))
            {
                BindIndicatorPanelCloseButton(buffsPage);
                buffsListEl = buffsPage.FindById(EffectsListBoxId);
                buffsScrollEl = buffsPage.ScrollbarOf(buffsListEl);
                buffsInfoEl = buffsPage.FindById(EffectsInfoTextId);
                if (buffsListEl != null)
                {
                    buffsListEl.ClipChildren = true;
                    BindScroll(buffsListEl, buffsScrollEl, buffsScroll);
                }
                // the text's dat property names its scrollbar, which is beside it and not in it
                if (buffsInfoEl != null)
                {
                    buffsInfoScrollEl = buffsPage.FindById(buffsInfoEl.ScrollbarId);
                    BindScroll(buffsInfoEl, buffsInfoScrollEl, buffsInfoEl.TextScroll);
                }
            }
            if (panelPages.TryGetValue(HudPanelTab.Debuffs, out var debuffsPage))
            {
                BindIndicatorPanelCloseButton(debuffsPage);
                debuffsListEl = debuffsPage.FindById(EffectsListBoxId);
                debuffsScrollEl = debuffsPage.ScrollbarOf(debuffsListEl);
                debuffsInfoEl = debuffsPage.FindById(EffectsInfoTextId);
                if (debuffsListEl != null)
                {
                    debuffsListEl.ClipChildren = true;
                    BindScroll(debuffsListEl, debuffsScrollEl, debuffsScroll);
                }
                // the text's dat property names its scrollbar, which is beside it and not in it
                if (debuffsInfoEl != null)
                {
                    debuffsInfoScrollEl = debuffsPage.FindById(debuffsInfoEl.ScrollbarId);
                    BindScroll(debuffsInfoEl, debuffsInfoScrollEl, debuffsInfoEl.TextScroll);
                }
            }
        }

        private void MountIndicators()
        {
            // Indicators Bar (<INDI> 0x10000611) — Link, Buffs, Debuffs, Vitae, Burden, MiniGame lamps.
            var indi = UiElement.FromLayoutChild(LayoutMainHud, IndicatorsRootId);
            if (indi != null)
            {
                indicatorsPanel = indi;
                indi.Draggable = true;
                indi.ApplyFloatyLockState(LockUi);

                linkLampEl = indi.FindById(LinkLampId);
                buffsLampEl = indi.FindById(BuffsLampId);
                debuffsLampEl = indi.FindById(DebuffsLampId);
                vitaeLampEl = indi.FindById(VitaeLampId);
                burdenLampEl = indi.FindById(BurdenLampId);
                miniGameLampEl = indi.FindById(MiniGameLampId);
                foreach (var lamp in new[] { linkLampEl, buffsLampEl, debuffsLampEl, vitaeLampEl, burdenLampEl, miniGameLampEl })
                    if (lamp != null)
                        lamp.Clicked = el => HandlePanelKey(HudKeyActions.ActionName(el.InputAction));
                var logoutBtn = indi.FindById(IndicatorsLogoutBtnId);
                if (logoutBtn != null)
                    logoutBtn.Clicked = _ => RequestLogoffWithConfirmation();
                root.AddChild(indi);
            }
        }

        private bool HandleEffectRowMouseDown(int x, int y)
        {
            var listEl = ShownEffectsList();
            var buffs = listEl == buffsListEl;
            // the rows run under the scrollbar beside the list
            var scrollEl = buffs ? buffsScrollEl : debuffsScrollEl;
            if (listEl == null || !listEl.Bounds.Contains(x, y) || (scrollEl is { Visible: true } && scrollEl.Bounds.Contains(x, y)))
                return false;

            var entries = buffs ? beneficialEnchantments : harmfulEnchantments;
            var row = ListRowAt(listEl, x, y);
            // retail: a click on the selected row or on the list's empty space deselects.
            var spellId = row >= 0 && row < entries.Count ? entries[row].SpellId : 0u;
            ref var selected = ref buffs ? ref selectedBuffSpellId : ref selectedDebuffSpellId;
            selected = selected == spellId ? 0u : spellId;
            ChatFocused = false;
            return true;
        }
    }
}
