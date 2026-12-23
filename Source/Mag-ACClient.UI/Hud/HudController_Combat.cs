using System;

using ACE.Entity.Enum;

namespace Mag_ACClient.UI
{
    public sealed partial class HudController
    {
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

        private void PressAttackButton(UiElement button, AttackHeight height)
        {
            pressedAttackButton = button;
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
                ShowPanelsDock = true;
                SelectTab(HudPanelTab.Vitae);
            }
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
    }
}
