using System;
using System.Globalization;
using Mag_ACClient.Assets;

namespace Mag_ACClient.UI
{
    public sealed partial class HudController
    {
        // Retail child ElementIds inside the EoR floaty layouts.
        private const uint VitalsRootId = 0x100005FAu;
        private const uint SideBySideVitalsRootId = 0x100006D5u;
        private const uint HpMeterId = 0x100000E6u;
        private const uint StamMeterId = 0x100000ECu;
        private const uint VitalsStateNumbers = 0x10000006u;
        private const uint VitalsStateIcons = 0x10000007u;
        private const uint ManaMeterId = 0x100000EEu;
        private const uint MeterFillId = 0x2u;
        private const uint HpTextId = 0x100000EBu;
        private const uint StamTextId = 0x100000EDu;
        private const uint ManaTextId = 0x100000EFu;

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
        private int lastHp = int.MinValue;
        private int lastMaxHp = int.MinValue;
        private int lastStam = int.MinValue;
        private int lastMaxStam = int.MinValue;
        private int lastMana = int.MinValue;
        private int lastMaxMana = int.MinValue;
        private string cachedHpText = string.Empty;
        private string cachedStamText = string.Empty;
        private string cachedManaText = string.Empty;

        public HudVitals Vitals { get; set; } = new HudVitals(100, 100, 100, 100, 100, 100);
        public bool SideBySideVitals { get; set; }

        /// <summary>
        /// A left press on a vitals window switches that window between numbers and icons. The first gives numbers, which is what it shows anyway.
        /// retail: gmVitalsUI::ListenToElementMessage
        /// </summary>
        private void ToggleVitalsDisplayState(UiElement hit)
        {
            var window = hit == null ? null
                : vitalsPanel != null && UiAutomation.IsDescendantOrSelf(hit, vitalsPanel) ? vitalsPanel
                : sideVitalsPanel != null && UiAutomation.IsDescendantOrSelf(hit, sideVitalsPanel) ? sideVitalsPanel
                : null;
            if (window == null)
                return;

            var next = window.StateId == VitalsStateNumbers ? VitalsStateIcons : VitalsStateNumbers;
            if (window.HasState(next))
                window.SetState(next);
        }

        private void MountVitals(UiElement vitals)
        {
            if (vitals != null)
            {
                vitalsPanel = vitals;
                vitals.Draggable = true;
                vitals.ApplyFloatyLockState(LockUi);

                hpFill = BindMeter(vitals, HpMeterId);
                stamFill = BindMeter(vitals, StamMeterId);
                manaFill = BindMeter(vitals, ManaMeterId);
                hpText = vitals.FindById(HpTextId);
                stamText = vitals.FindById(StamTextId);
                manaText = vitals.FindById(ManaTextId);
                root.AddChild(vitals);
            }

            var sideVitals = UiElement.FromLayoutChild(LayoutMainHud, SideBySideVitalsRootId);
            if (sideVitals != null)
            {
                sideVitalsPanel = sideVitals;
                sideVitals.Draggable = true;
                sideVitals.Visible = SideBySideVitals;
                sideVitals.ApplyFloatyLockState(LockUi);

                sideHpFill = BindMeter(sideVitals, HpMeterId);
                sideStamFill = BindMeter(sideVitals, StamMeterId);
                sideManaFill = BindMeter(sideVitals, ManaMeterId);
                sideHpText = sideVitals.FindById(HpTextId);
                sideStamText = sideVitals.FindById(StamTextId);
                sideManaText = sideVitals.FindById(ManaTextId);
                root.AddChild(sideVitals);
            }
        }

        private void SyncVitalsElements()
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
                    cachedHpText = VitalBarLabel(Vitals.Health, Vitals.MaxHealth);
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
                    cachedStamText = VitalBarLabel(Vitals.Stamina, Vitals.MaxStamina);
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
                    cachedManaText = VitalBarLabel(Vitals.Mana, Vitals.MaxMana);
                }
                if (manaText != null)
                    manaText.Text = cachedManaText;
                if (sideManaText != null)
                    sideManaText.Text = cachedManaText;
            }
        }

        // retail: gmVitalsUI::Update
        private static string VitalBarLabel(int current, int maximum)
        {
            var cur = current.ToString("N0", CultureInfo.InvariantCulture);
            var max = maximum.ToString("N0", CultureInfo.InvariantCulture);
            return UiElement.FormatStringTableText(DatIds.UiStrings, CharGenController.ComputeRetailStringHash("ID_Vitals_VitalBarLabel"), new[] { cur, max }, $"{cur}/{max}");
        }
    }
}
