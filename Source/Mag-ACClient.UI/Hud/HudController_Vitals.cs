using System;
using System.Globalization;

namespace Mag_ACClient.UI
{
    public sealed partial class HudController
    {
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

        /// <summary>
        /// A left press on a vitals window switches that window between numbers and icons. The first gives numbers, which is what it shows anyway.
        /// retail: gmVitalsUI::ListenToElementMessage
        /// </summary>
        private void ToggleVitalsDisplayState(UiElement hit)
        {
            const uint NumbersState = 0x10000006u;
            const uint IconsState = 0x10000007u;

            var window = hit == null ? null
                : vitalsPanel != null && UiAutomation.IsDescendantOrSelf(hit, vitalsPanel) ? vitalsPanel
                : sideVitalsPanel != null && UiAutomation.IsDescendantOrSelf(hit, sideVitalsPanel) ? sideVitalsPanel
                : null;
            if (window == null)
                return;

            var next = window.StateId == NumbersState ? IconsState : NumbersState;
            if (window.HasState(next))
                window.SetState(next);
        }

        private void MountVitals(UiElement vitals)
        {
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
        }
    }
}
