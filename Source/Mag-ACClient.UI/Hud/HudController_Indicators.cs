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
        private const uint EffectsListScrollId = 0x10000124u;
        private const uint EffectsInfoTextId = 0x10000126u;
        private const uint PanelsVitaeSlotId = 0x1000018Au;
        private const uint VitaeMainTextId = 0x100001C3u;
        private const uint PanelsLinkStatusSlotId = 0x10000187u;
        private const uint LinkStatusMainTextId = 0x10000169u;

        private readonly List<HudEnchantmentEntry> beneficialEnchantments = new List<HudEnchantmentEntry>();
        private readonly List<HudEnchantmentEntry> harmfulEnchantments = new List<HudEnchantmentEntry>();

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

        public Action PingRequested { get; set; }

        public float VitaeMultiplier { get; set; } = 1f;
        public int VitaePenaltyPercent { get; private set; }
        public string VitaePanelText { get; private set; } = "Your Vitae, or life force, is at full strength.";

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
            if (closeBtn.ImageTextureId == 0)
            {
                closeBtn.ImageTextureId = 0x06001283u;
                closeBtn.StateImages[UiElement.StateNormal] = 0x06001283u;
                closeBtn.StateImages[UiElement.StatePressed] = 0x06001282u;
            }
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

        private void DrawEffectsList(List<HudEnchantmentEntry> entries, bool isBeneficial, UiElement el, UiDrawList list, UiRect clip)
        {
            var scrollEl = isBeneficial ? buffsScrollEl : debuffsScrollEl;
            var scroll = isBeneficial ? buffsScroll : debuffsScroll;
            const int RowH = 22;
            SyncScroll(scroll, scrollEl, entries.Count * RowH, RowH, el.Bounds.Height);

            var font = currentFontResolver?.Invoke(DefaultFontId);
            if (font == null || entries.Count == 0)
                return;

            var selectedId = isBeneficial ? selectedBuffSpellId : selectedDebuffSpellId;
            var y = el.Bounds.Y - scroll.Offset % RowH;
            for (var i = scroll.Offset / RowH; i < entries.Count && y < el.Bounds.Bottom; i++)
            {
                var eff = entries[i];
                var rowRect = new UiRect(el.Bounds.X + 2, y, Math.Max(0, el.Bounds.Width - 4), RowH);
                var selected = selectedId == eff.SpellId;
                if (selected)
                    list.AddSolid(rowRect, new UiColor(72, 62, 34, 215), clip);

                var effIconId = ResolveSpellIcon(eff.SpellId, eff.IconId);
                if (effIconId != 0)
                    list.AddImage(effIconId, new UiRect(rowRect.X + 2, y + 1, 20, 20), new System.Numerics.Vector4(0f, 0f, 1f, 1f), UiColor.White, clip);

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

        private void BindEffectsPanelElements()
        {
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
                    BindScroll(buffsListEl, buffsScrollEl, buffsScroll);
                }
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
                    BindScroll(debuffsListEl, debuffsScrollEl, debuffsScroll);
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
        }

        private bool HandleEffectRowMouseDown(int x, int y)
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

            // retail: a click on the list's empty space deselects.
            var effectsList = ActiveTab == HudPanelTab.Buffs ? buffsListEl : debuffsListEl;
            if (effectsList != null && effectsList.Bounds.Contains(x, y))
            {
                if (ActiveTab == HudPanelTab.Buffs)
                    selectedBuffSpellId = 0;
                else
                    selectedDebuffSpellId = 0;
                return true;
            }
            return false;
        }
    }
}
