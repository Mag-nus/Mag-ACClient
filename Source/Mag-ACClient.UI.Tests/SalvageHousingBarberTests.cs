using System;
using System.Collections.Generic;
using System.Linq;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.DatLoader;

namespace Mag_ACClient.UI.Tests
{
    [TestClass]
    public class SalvageHousingBarberTests
    {
        [TestMethod]
        public void SalvageState_StageRemoveAndFormatRetailChatResult()
        {
            var salvage = new HudSalvageState();
            Assert.IsFalse(salvage.CanSalvage);

            salvage.Open(0x50000010u, "Ust");
            Assert.IsTrue(salvage.IsOpen);
            Assert.IsFalse(salvage.CanSalvage);

            var item1 = new HudItemEntry { ObjectId = 0x50000011u, Name = "Covenant Breastplate" };
            var item2 = new HudItemEntry { ObjectId = 0x50000012u, Name = "Steel Sword" };
            Assert.IsTrue(salvage.AddItem(item1));
            Assert.IsFalse(salvage.AddItem(item1)); // duplicate rejected
            Assert.IsTrue(salvage.AddItem(item2));
            Assert.IsTrue(salvage.CanSalvage);
            Assert.AreEqual(2, salvage.Items.Count);

            Assert.IsTrue(salvage.RemoveItem(item1.ObjectId));
            Assert.AreEqual(1, salvage.Items.Count);

            var lines = HudSalvageState.FormatResultMessages(
                "Salvaging",
                new[] { new HudSalvageResultEntry("Steel", 7.5, 100u) },
                new[] { "Retained Ring" },
                15);
            Assert.AreEqual(2, lines.Count);
            StringAssert.Contains(lines[0], "100 Steel (ws 7.50)");
            StringAssert.Contains(lines[0], "knowledge of Salvaging");
            StringAssert.Contains(lines[0], "15%!");
            Assert.AreEqual(" The following were not suitable for salvaging: Retained Ring.", lines[1]);

            var failLines = HudSalvageState.FormatResultMessages("Salvaging", Array.Empty<HudSalvageResultEntry>(), Array.Empty<string>(), 0);
            Assert.AreEqual(1, failLines.Count);
            Assert.AreEqual("Salvaging Failed!", failLines[0]);
        }

        [TestMethod]
        public void HouseAndSlumlordState_SummaryPaymentValidationAndConfirmations()
        {
            var house = new HudHouseState();
            var unownedLines = house.BuildSummaryLines(1_700_000_000L);
            Assert.AreEqual("You do not currently own a house.", unownedLines[0].Text);
            Assert.AreEqual("You may buy another house immediately.", unownedLines[1].Text);

            house.HasHouse = true;
            house.HouseTypeId = 1; // Cottage
            house.BuyTime = 1_690_000_000u;
            house.RentTime = 1_701_000_000u;
            house.HasCoordinates = true;
            house.CoordX = 33.8;
            house.CoordY = 42.1;
            house.PurchaseCooldownTimestamp = 1_699_000_000u;
            house.BuyCosts.Add(new HudHousePaymentEntry(300_000, 0, 273u, "Pyreal", "Pyreals"));
            house.RentCosts.Add(new HudHousePaymentEntry(100_000, 50_000, 273u, "Pyreal", "Pyreals"));

            var ownedLines = house.BuildSummaryLines(1_700_000_000L);
            Assert.AreEqual("The purchase price for this dwelling is:\n300,000 Pyreals", ownedLines[0].Text);
            Assert.AreEqual("Rent:\n50,000/100,000 Pyreals", ownedLines[1].Text);
            Assert.IsTrue(ownedLines.Exists(l => l.Text == "Location: 42.1N, 33.8E"));
            Assert.IsTrue(ownedLines.Exists(l => l.ColorIndex == HudHouseLine.UnpaidColor && l.Text.Contains("for the last 30 day maintenance period.")));
            Assert.IsTrue(ownedLines.Exists(l => l.Text.StartsWith("You may buy another landscape house at ", StringComparison.Ordinal)));

            // Slumlord Buy + Maintenance staging rules.
            var slumlord = new HudSlumlordState();
            slumlord.Open(
                0x70001000u,
                101u,
                0u,
                string.Empty,
                1,
                false,
                new[] { new HudHousePaymentEntry(300_000, 0, 273u, "Pyreal", "Pyreals") },
                new[] { new HudHousePaymentEntry(100_000, 0, 273u, "Pyreal", "Pyreals") });

            Assert.AreEqual(0, slumlord.ActiveTab);
            Assert.IsFalse(slumlord.IsBuyEnabled());
            Assert.IsFalse(slumlord.TryStageItem(new HudItemEntry { ObjectId = 1u, WeenieClassId = 999u, StackCount = 1 }));
            Assert.IsTrue(slumlord.TryStageItem(new HudItemEntry { ObjectId = 2u, WeenieClassId = 273u, StackCount = 200_000 }));
            Assert.IsFalse(slumlord.IsBuyEnabled());
            Assert.IsTrue(slumlord.TryStageItem(new HudItemEntry { ObjectId = 3u, WeenieClassId = 273u, StackCount = 100_000 }));
            Assert.IsTrue(slumlord.IsBuyEnabled());

            // The maintenance tab of an owned house takes a partial payment.
            slumlord.Open(
                0x70001000u,
                101u,
                0x50000001u,
                "OtherPlayer",
                1,
                false,
                Array.Empty<HudHousePaymentEntry>(),
                new[] { new HudHousePaymentEntry(100_000, 0, 273u, "Pyreal", "Pyreals") });

            slumlord.ActiveTab = 1;
            Assert.AreEqual("Owner: OtherPlayer", slumlord.FormatOwnerText());
            Assert.AreEqual("0/100,000 Pyreals", slumlord.FormatRequirementsText(buyTab: false));
            Assert.IsFalse(slumlord.IsBuyEnabled());
            Assert.IsFalse(slumlord.IsRentEnabled());
            Assert.IsTrue(slumlord.TryStageItem(new HudItemEntry { ObjectId = 4u, WeenieClassId = 273u, StackCount = 25_000 }));
            Assert.IsTrue(slumlord.IsRentEnabled());
        }

        [TestMethod]
        public void SlumlordTradeNotes_AreTheDatsAndPayWholeNotesOnly()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("EoR DAT files not available.");

            Assert.IsTrue(HudSlumlordState.TryGetTradeNoteValue(20628u, out var value));
            Assert.AreEqual(150_000, value);
            Assert.IsTrue(HudSlumlordState.TryGetTradeNoteValue(7377u, out value));
            Assert.AreEqual(75_000, value);
            Assert.IsFalse(HudSlumlordState.TryGetTradeNoteValue(2628u, out _), "2628 is no trade note.");

            var slumlord = new HudSlumlordState();
            slumlord.Open(0x70001000u, 101u, 0u, string.Empty, 1, false,
                new[] { new HudHousePaymentEntry(300_000, 0, HudSlumlordState.CoinstackWcid, "Pyreal", "Pyreals") },
                Array.Empty<HudHousePaymentEntry>());

            // Only one of the two 250,000 notes fits; the rest is still wanted.
            Assert.IsTrue(slumlord.TryStageItem(new HudItemEntry { ObjectId = 1u, WeenieClassId = 20630u, StackCount = 2 }));
            Assert.IsFalse(slumlord.IsBuyEnabled());
            Assert.IsFalse(slumlord.NeedsMore(20630u));
            Assert.IsTrue(slumlord.TryStageItem(new HudItemEntry { ObjectId = 2u, WeenieClassId = 273u, StackCount = 80_000 }));
            Assert.IsTrue(slumlord.IsBuyEnabled());

            // Taking the notes off takes their whole stack's worth, so only the coins are left counted.
            Assert.IsTrue(slumlord.RemoveStagedItem(1u));
            Assert.IsFalse(slumlord.IsBuyEnabled());
            Assert.IsTrue(slumlord.NeedsMore(20630u));
        }

        [TestMethod]
        public void RetailLayouts_SalvageSlumlordHouseAndBarberBindAndInteract()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("EoR DAT files not available.");

            var hud = new HudController(loadRetailLayouts: true);
            hud.Layout(1280, 720);

            // 1. Salvage panel mounts in <ENVP>, triggers SalvageRequested on click.
            uint sentTool = 0;
            IReadOnlyList<uint> sentSalvageItems = null;
            hud.SalvageRequested = (t, items) => { sentTool = t; sentSalvageItems = items; };
            hud.OpenSalvagePanel(0x50000010u, "Ust");
            hud.Salvage.AddItem(new HudItemEntry { ObjectId = 0x50000020u, Name = "Steel Buckler" });
            hud.BuildDrawList(new UiDrawList(), _ => (16, 16), null);
            var salvageBtn = hud.FindElement(0x10000076u);
            Assert.IsNotNull(salvageBtn, "Retail Salvage_Button (0x10000076) should be bound.");
            Assert.IsTrue(salvageBtn.Enabled);
            salvageBtn.Clicked?.Invoke(salvageBtn);
            Assert.AreEqual(0x50000010u, sentTool);
            Assert.IsNotNull(sentSalvageItems);
            Assert.AreEqual(1, sentSalvageItems.Count);
            Assert.AreEqual(0, hud.Salvage.Items.Count);
            hud.CloseSalvagePanel();

            // 2. House tab under Map panel fires HouseTabOpened and renders summary.
            var houseOpenedCount = 0;
            hud.HouseTabOpened = () => houseOpenedCount++;
            hud.ShowPanelsDock = true;
            hud.SelectTab(HudPanelTab.Map);
            hud.BuildDrawList(new UiDrawList(), _ => (16, 16), null);
            var houseTab = hud.FindElement(0x100001F4u);
            Assert.IsNotNull(houseTab, "Retail HouseTab (0x100001F4) should be present.");
            houseTab.Clicked?.Invoke(houseTab);
            hud.BuildDrawList(new UiDrawList(), _ => (16, 16), null);
            Assert.AreEqual(1, houseOpenedCount);

            // Each paragraph is a row of the dat's template, as high as its text, with its warning in the template's third colour.
            hud.House.HasHouse = true;
            hud.House.HouseTypeId = 1;
            hud.House.RentCosts.Add(new HudHousePaymentEntry(100_000, 0, 273u, "Pyreal", "Pyreals"));
            UiFont font = null;
            hud.BuildDrawList(new UiDrawList(), _ => (16, 16), id => font ??= UiFont.LoadFromDat(id, _ => (256, 256)));
            var rows = hud.FindElement(0x100001E6u).Children;
            Assert.IsTrue(rows.Count > 2);
            for (var i = 1; i < rows.Count; i++)
                Assert.AreEqual(rows[i - 1].AuthoredY + rows[i - 1].AuthoredHeight, rows[i].AuthoredY);
            var warning = rows.Single(r => r.Text.StartsWith("Warning!", StringComparison.Ordinal));
            Assert.AreEqual(1u, warning.HorizontalJustification);
            Assert.AreEqual(new UiColor(255, 255, 0, 255), warning.TextColor);
            Assert.IsTrue(warning.AuthoredHeight > rows[0].AuthoredHeight, "the long warning wraps");
            hud.House.Clear();

            // 3. Slumlord non-apartment Buy shows confirmation dialog before firing SlumlordBuyRequested.
            uint boughtLord = 0;
            hud.SlumlordBuyRequested = (lord, _) => boughtLord = lord;
            hud.Slumlord.Open(
                0x70001234u, 101u, 0u, string.Empty, 1, false,
                new[] { new HudHousePaymentEntry(1000, 0, 273u, "Pyreal", "Pyreals") },
                Array.Empty<HudHousePaymentEntry>());
            hud.Slumlord.TryStageItem(new HudItemEntry { ObjectId = 0x50000030u, WeenieClassId = 273u, StackCount = 1000 });
            hud.BuildDrawList(new UiDrawList(), _ => (16, 16), null);
            var buyBtn = hud.FindElement(0x10000094u);
            Assert.IsNotNull(buyBtn, "Retail HouseBuy_Button (0x10000094) should be bound.");

            // A right click on a staged item examines it, and dragging it takes it off the list.
            var slot = hud.FindElement(0x10000095u).Children[0].Bounds;
            HudItemEntry examined = null;
            hud.ItemRightClicked = item => examined = item;
            hud.HandleRightClick(slot.X + 4, slot.Y + 4);
            Assert.AreEqual(0x50000030u, examined?.ObjectId);
            Assert.AreEqual(1, hud.Slumlord.BuyStagedItems.Count);
            hud.HandleMouseDown(slot.X + 4, slot.Y + 4);
            hud.HandleMouseMove(slot.X + 24, slot.Y + 4);
            Assert.AreEqual(0, hud.Slumlord.BuyStagedItems.Count);
            hud.HandleMouseUp();
            hud.Slumlord.TryStageItem(new HudItemEntry { ObjectId = 0x50000030u, WeenieClassId = 273u, StackCount = 1000 });
            hud.BuildDrawList(new UiDrawList(), _ => (16, 16), null);
            buyBtn.Clicked?.Invoke(buyBtn);
            Assert.AreEqual(0u, boughtLord, "Non-apartment buy must ask confirmation first.");
            Assert.IsTrue(hud.HasActiveConfirmation);
            hud.RespondToConfirmation(true);
            Assert.AreEqual(0x70001234u, boughtLord);
            hud.CloseSlumlordPanel();

            // 4. Barber modal opens with real CharGen DAT data, cycles hair, updates 3D preview & emits GameActionFinishBarber fields.
            var aluvianMale = DatManager.PortalDat.CharGen.HeritageGroups[1u].Genders[1];
            var start = new HudBarberFinishData(
                aluvianMale.BasePalette,
                aluvianMale.GetHeadObject(0) ?? 0u,
                aluvianMale.GetHairTexture(0) ?? 0u,
                aluvianMale.GetDefaultHairTexture(0) ?? 0u,
                aluvianMale.GetEyeTexture(0, false),
                aluvianMale.GetDefaultEyeTexture(0, false),
                aluvianMale.GetNoseTexture(0),
                aluvianMale.GetDefaultNoseTexture(0),
                aluvianMale.GetMouthTexture(0),
                aluvianMale.GetDefaultMouthTexture(0),
                0u, 0u,
                aluvianMale.EyeColorList.Count > 0 ? aluvianMale.EyeColorList[0] : 0u,
                aluvianMale.SetupID,
                0u, 0u);

            HudBarberFinishData? applied = null;
            hud.BarberApplied = f => applied = f;
            hud.Barber.Open(start, heritageGroup: 1u, gender: 1u);
            hud.BuildDrawList(new UiDrawList(), _ => (16, 16), null);
            Assert.IsTrue(hud.IsBarberViewportActive);
            Assert.IsTrue(hud.BarberViewportRect.Width > 0);

            hud.Barber.CycleCategory(HudBarberState.CategoryHair, 1);
            Assert.AreEqual(1, hud.Barber.HairIndex);
            var (previewSetup, previewApp) = hud.Barber.BuildPreviewSpec();
            Assert.AreNotEqual(0u, previewSetup);
            Assert.AreEqual(aluvianMale.BasePalette, previewApp.PaletteId);

            var applyBtn = hud.FindElement(0x100005A6u);
            Assert.IsNotNull(applyBtn, "Retail BarberApplyButton (0x100005A6) should be bound.");
            var barberRoot = hud.FindElement(0x10000598u);
            var kbRoot = hud.FindElement(0x1000001Fu);
            var combRoot = hud.FindElement(0x100006B5u);
            Assert.IsNotNull(barberRoot, "Barber modal root (0x10000598) should be mounted.");
            Assert.IsNotNull(kbRoot, "Keyboard modal root (0x1000001F) should be mounted.");
            Assert.IsNotNull(combRoot, "Combat bar root (0x100006B5) should be mounted.");
            Assert.IsGreaterThan(combRoot.ZLevel, hud.FindElement(0x1000049Au).ZLevel, "Retail draws the 3D view, which holds the barber page, under the floating windows (higher ZLevel = underneath).");
            Assert.IsLessThan(combRoot.ZLevel, kbRoot.ZLevel, "Keyboard modal ZLevel must render above combat bar (lower ZLevel = on top).");
            applyBtn.Clicked?.Invoke(applyBtn);
            Assert.IsTrue(applied.HasValue);
            Assert.AreEqual(0u, applied.Value.Option2);
            Assert.AreEqual(aluvianMale.BasePalette, applied.Value.BasePaletteId);
            Assert.IsFalse(hud.Barber.IsOpen);

            // 5. Gear Knight, Olthoi, and Undead Skeleton Barber edge cases match ACE validation.
            var gk = DatManager.PortalDat.CharGen.HeritageGroups[6u].Genders[1];
            var barber = new HudBarberState();
            barber.Open(new HudBarberFinishData(gk.BasePalette, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, gk.SetupID, 0u, 0u), heritageGroup: 6u, gender: 1u);
            var gkFinish = barber.BuildFinishData();
            Assert.AreEqual(0u, gkFinish.HeadObjectId);
            Assert.AreEqual(0u, gkFinish.HairTextureId);
            Assert.AreEqual(0u, gkFinish.DefaultHairTextureId);
            if (gk.NoseStripList.Count > 0)
                Assert.AreEqual(gk.GetNoseTexture(0), gkFinish.NoseTextureId);

            var undead = DatManager.PortalDat.CharGen.HeritageGroups[11u].Genders[1];
            barber.Open(new HudBarberFinishData(undead.BasePalette, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, undead.SetupID, 0u, 0u), heritageGroup: 11u, gender: 1u);
            Assert.IsTrue(barber.SupportsOption1);
            barber.ToggleOption1();
            var undeadFinish = barber.BuildFinishData();
            Assert.AreEqual(0x02001A9Eu, undeadFinish.SetupId);
            if (undead.NoseStripList.Count > 0 && undead.NoseStripList[0].ObjDesc.TextureChanges.Count > 1)
                Assert.AreEqual(undead.NoseStripList[0].ObjDesc.TextureChanges[1].NewTexture, undeadFinish.NoseTextureId);
            var (undeadDestroyNoFlame, undeadPesNoFlame) = barber.ResolveAppliedParticleScript(undeadFinish.SetupId);
            Assert.IsTrue(undeadDestroyNoFlame);
            Assert.AreEqual(0u, undeadPesNoFlame);
            barber.ToggleOption1();
            var undeadFlame = barber.BuildFinishData();
            var (undeadDestroyFlame, undeadPesFlame) = barber.ResolveAppliedParticleScript(undeadFlame.SetupId);
            Assert.IsTrue(undeadDestroyFlame);
            Assert.AreEqual(0x330012D4u, undeadPesFlame);

            // 6. Empyrean Earthbound toggles motion table DID; Gear Knight/Olthoi relabel Barber buttons.
            var emp = DatManager.PortalDat.CharGen.HeritageGroups[9u].Genders[2];
            barber.Open(new HudBarberFinishData(emp.BasePalette, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, emp.SetupID, 0u, 0u), heritageGroup: 9u, gender: 2u);
            Assert.AreEqual(0x0900020Au, barber.ResolveAppliedMotionTableId());
            barber.ToggleOption1();
            Assert.AreEqual(0x0900020Du, barber.ResolveAppliedMotionTableId());

            barber.Open(new HudBarberFinishData(gk.BasePalette, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, gk.SetupID, 0u, 0u), heritageGroup: 6u, gender: 1u);
            Assert.IsFalse(string.IsNullOrEmpty(barber.HairLabel));
            Assert.AreNotEqual("Hair Style", barber.HairLabel);
            Assert.AreNotEqual("Skin", barber.SkinLabel);
        }
    }
}
