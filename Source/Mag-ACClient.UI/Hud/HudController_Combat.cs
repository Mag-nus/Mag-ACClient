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
