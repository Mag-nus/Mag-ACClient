using System;
using System.Globalization;

using ACE.DatLoader.FileTypes;
using ACE.Entity.Enum;

namespace Mag_ACClient.UI
{
    public sealed partial class HudController
    {
        private UiElement BindStanceIcon(UiElement toolbar, uint elementId)
        {
            var el = toolbar.FindById(elementId);
            if (el != null)
                el.Clicked = _ => CombatToggleRequested?.Invoke();
            return el;
        }

        private UiElement BindCombatOptionBox(UiElement page, uint elementId, CharacterOption option, string token, string defaultLabel)
        {
            var el = page.FindById(elementId);
            if (el != null)
            {
                el.Text = OptionText("ID_CombatPanelOption_" + token, defaultLabel);
                el.TooltipText = OptionText("ID_PlayerOption_" + token + "_Help", null);
                el.Clicked = _ =>
                {
                    bool next;
                    if (option == CharacterOption.AutoRepeatAttacks)
                        next = AutoRepeatAttackOption = !AutoRepeatAttackOption;
                    else if (option == CharacterOption.AutoTarget)
                        next = AutoTargetOption = !AutoTargetOption;
                    else
                        next = KeepTargetInViewOption = !KeepTargetInViewOption;
                    ChangeCharacterOption(option, next);
                };
            }
            return el;
        }

        private void PressAttackButton(UiElement button, AttackHeight height)
        {
            foreach (var (tableOrWaveId, soundType) in button.GetPressSounds())
                UiSoundTriggered?.Invoke(tableOrWaveId, soundType);
            pressedAttackButton = button;
            pressedAttackSavedState = button.StateId;
            ShowPressed(button);
            pressedAttackHeight = height;
            AttackButtonChanged?.Invoke(height, true);
        }

        /// <summary>
        /// Shows the power bar of an attack. The bar of a jump comes before it.
        /// </summary>
        public void SetAttackPowerBar(HudPowerBarMode mode, float level)
        {
            if (activePowerBarMode == HudPowerBarMode.Jump || mode == HudPowerBarMode.Jump)
                return;

            activePowerBarMode = mode;
            powerBarLevel = Math.Clamp(level, 0f, 1f);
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

        /// <summary>
        /// Shows the power bar of the records coming from the server, or takes it down when there is no total.
        /// retail: gmPowerbarUI::RecvNotice_RuntimeDDDStatus.
        /// </summary>
        public void SetDownloadPowerBar(int current, int total)
        {
            if (current == downloadCurrent && total == downloadTotal)
                return;

            downloadCurrent = current;
            downloadTotal = total;

            if (powerBarTextEl != null)
                powerBarTextEl.Text = total > 0
                    ? UiElement.FormatStringTableText(0x23000001u, SpellTable.ComputeHash("ID_Powerbar_DDDModeText"),
                        new[] { current.ToString(CultureInfo.InvariantCulture), total.ToString(CultureInfo.InvariantCulture) }, string.Empty)
                    : string.Empty;
        }

        private void UpdateDesiredPowerFromSlider()
        {
            if (combatDesiredPowerEl == null || combatDesiredPowerEl.Bounds.Width <= 0)
                return;

            var frac = sliderDrag.Fraction(combatDesiredPowerEl, lastMouseX, lastMouseY);
            if (MathF.Abs(frac - DesiredAttackPower) > 0.001f)
            {
                DesiredAttackPower = frac;
                DesiredAttackPowerChanged?.Invoke(frac);
            }
        }

        private const uint PortalStormIndicatorType = 0x10000005u;
        private const double PortalStormWarningSeconds = 120.0;
        private double? portalStormWarnedAt;

        /// <summary>
        /// Lights a layout's portal storm indicator while a storm is coming, and puts it out at 0.
        /// retail: gmUIElement_PortalStormIndicator::Update
        /// </summary>
        public void SetPortalStormLevel(float extent)
        {
            portalStormWarnedAt = extent > 0f ? hudElapsedSeconds : null;
            root.FindByType(PortalStormIndicatorType)?.SetState(extent > 0f ? UiElement.StateNormal : UiElement.StateDisabled);
        }

        private void SyncCombatAndIndicatorElements()
        {
            // retail: a warning lasts two minutes without another
            if (hudElapsedSeconds - portalStormWarnedAt >= PortalStormWarningSeconds)
                SetPortalStormLevel(0f);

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
            var downloading = downloadTotal > 0;
            var showPbar = downloading || activePowerBarMode == HudPowerBarMode.AdvancedCombat || activePowerBarMode == HudPowerBarMode.Jump;
            if (powerBarPanel != null)
            {
                if (powerBarPanel.Visible != showPbar)
                {
                    powerBarPanel.Visible = showPbar;
                    ReportVisibility(powerBarPanel);
                }
                if (showPbar)
                {
                    var state = downloading ? PowerBarStateDownload
                        : activePowerBarMode == HudPowerBarMode.Jump ? PowerBarStateJump
                        : CurrentCombatMode == CombatMode.Melee ? PowerBarStateAdvMelee : PowerBarStateAdvOther;
                    if (powerBarPanel.HasState(state))
                        powerBarPanel.SetState(state);
                    if (powerBarRecklessnessEl != null)
                        powerBarRecklessnessEl.Visible = !downloading && activePowerBarMode == HudPowerBarMode.AdvancedCombat && CurrentCombatMode == CombatMode.Melee && RecklessnessTrained;
                    if (powerBarMeterEl != null)
                        powerBarMeterEl.SetMeterTarget(downloading ? (float)downloadCurrent / downloadTotal : Math.Clamp(powerBarLevel, 0f, 1f));
                }
            }

            SyncIndicatorAndSpellbookElements();
        }

        // Retail Combat Bar (<COMB> 0x100006B5 -> CombatWindow 0x1000005C & SpellcastingPanel 0x10000061).
        private const uint CombPanelRootId = 0x100006B5u;

        private const uint CombatWindowPageId = 0x1000005Cu;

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
        private const uint PowerBarStateDownload = 0x10000045u;

        private UiElement stancePeaceEl;
        private UiElement stanceMeleeEl;
        private UiElement stanceMissileEl;
        private UiElement stanceMagicEl;

        private UiElement combPanel;
        private UiElement combatWindowPage;

        private UiElement combatDesiredPowerEl;
        private UiElement combatActualPowerEl;
        private UiElement combatRecklessnessEl;
        private UiElement combatOptAutoRepeatEl;
        private UiElement combatOptAutoTargetEl;
        private UiElement combatOptKeepInViewEl;
        private UiElement combatHighBtn;
        private UiElement combatMedBtn;
        private UiElement combatLowBtn;

        private UiElement pressedAttackButton;
        private uint pressedAttackSavedState;
        private AttackHeight pressedAttackHeight;

        private UiElement powerBarPanel;
        private UiElement powerBarMeterEl;
        private UiElement powerBarRecklessnessEl;

        private HudPowerBarMode activePowerBarMode;
        private float powerBarLevel;

        private UiElement powerBarTextEl;
        private int downloadCurrent;
        private int downloadTotal;

        public int? MissileAmmoCount { get; set; }

        public Action CombatToggleRequested { get; set; }

        public Action<AttackHeight, bool> AttackButtonChanged { get; set; }
        public Action<float> DesiredAttackPowerChanged { get; set; }

        public CombatMode CurrentCombatMode
        {
            get => Keyboard.CombatMode;
            set => Keyboard.CombatMode = value;
        }

        public bool AdvancedCombatUi { get; set; }
        public bool RecklessnessTrained { get; set; }
        public bool AutoRepeatAttackOption { get; set; } = true;
        public bool AutoTargetOption { get; set; } = true;
        public bool KeepTargetInViewOption { get; set; }
        public AttackHeight SelectedAttackHeight { get; set; } = AttackHeight.Medium;
        public float DesiredAttackPower { get; set; } = 0.5f;
        public HudPowerBarMode ActivePowerBarMode => activePowerBarMode;

        private void MountCombatBar()
        {
            // Combat Bar (<COMB> 0x100006B5 -> CombatWindow 0x1000005C + SpellcastingPanel 0x10000061).
            var comb = UiElement.FromLayoutChild(LayoutMainHud, CombPanelRootId);
            if (comb != null)
            {
                combPanel = comb;
                comb.Draggable = true;
                comb.Visible = false;
                comb.PopulateItemListSlots();
                comb.ApplyFloatyLockState(LockUi);

                combatWindowPage = comb.FindById(CombatWindowPageId);
                spellcastingPage = comb.FindById(SpellcastingPageId);
                if (spellcastingPage != null)
                {
                    BindSpellcastingElements(comb);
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

                    // retail: gmCombatUI::PostInit sets each box's label and tooltip.
                    combatOptAutoRepeatEl = BindCombatOptionBox(combatWindowPage, CombatOptAutoRepeatId, CharacterOption.AutoRepeatAttacks, "AutoRepeatAttack", "Repeat Attacks");
                    combatOptAutoTargetEl = BindCombatOptionBox(combatWindowPage, CombatOptAutoTargetId, CharacterOption.AutoTarget, "AutoTarget", "Auto Target");
                    combatOptKeepInViewEl = BindCombatOptionBox(combatWindowPage, CombatOptKeepInViewId, CharacterOption.KeepCombatTargetsInView, "ViewCombatTarget", "Keep in View");
                }
                root.AddChild(comb);
            }
        }

        private void MountPowerBar()
        {
            // Power / Accuracy / Jump Bar (<PBAR> 0x10000613).
            var pbar = UiElement.FromLayoutChild(LayoutMainHud, PowerBarRootId);
            if (pbar != null)
            {
                powerBarPanel = pbar;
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
        }

        private bool HandleCombatPanelMouseDown(int x, int y)
        {
            // Combat panel desired-power slider & hold-to-charge High/Mid/Low buttons (<COMB> -> 0x1000005C).
            if (combPanel != null && combPanel.Visible && combatWindowPage != null && combatWindowPage.Visible && combPanel.Bounds.Contains(x, y))
            {
                if (combatDesiredPowerEl != null && combatDesiredPowerEl.Visible && combatDesiredPowerEl.Bounds.Contains(x, y))
                {
                    draggingPowerSlider = true;
                    if (!sliderDrag.Press(combatDesiredPowerEl, x, y))
                        UpdateDesiredPowerFromSlider();
                    return true;
                }
                if (combatHighBtn != null && combatHighBtn.Visible && combatHighBtn.Bounds.Contains(x, y))
                {
                    PressAttackButton(combatHighBtn, AttackHeight.High);
                    return true;
                }
                if (combatMedBtn != null && combatMedBtn.Visible && combatMedBtn.Bounds.Contains(x, y))
                {
                    PressAttackButton(combatMedBtn, AttackHeight.Medium);
                    return true;
                }
                if (combatLowBtn != null && combatLowBtn.Visible && combatLowBtn.Bounds.Contains(x, y))
                {
                    PressAttackButton(combatLowBtn, AttackHeight.Low);
                    return true;
                }
            }
            return false;
        }
    }
}
