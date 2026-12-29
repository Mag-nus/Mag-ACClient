using System;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Mag_ACClient.UI.Tests
{
    [TestClass]
    public class MapRadarJournalTests
    {
        [TestMethod]
        public void MapNotes_OutlineEachPlaceAtItsOwnSize()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DAT files not present.");

            var hud = new HudController(loadRetailLayouts: true) { ShowPanelsDock = true };
            hud.SelectTab(HudPanelTab.Map);
            void Draw() => hud.BuildDrawList(new UiDrawList(), _ => (64, 64), null, _ => 1u);
            Draw();
            foreach (var name in new[] { "Singularity Caul Island", "Ahurenga" })
            {
                var note = hud.FindElement(0x100001ECu).Children.Find(c => c.TooltipText == name);
                hud.HandleMouseMove(note.Bounds.X + 1, note.Bounds.Y + 1);
                Draw();
                Assert.IsTrue(note.Children[0].Visible);
                Assert.AreEqual(note.Bounds, note.Children[0].Bounds);
            }
        }

        [TestMethod]
        public void MapState_CoordsMarkersAndClickedLand_MatchRetail()
        {
            Assert.AreEqual(53, HudMapState.Locations.Length);
            Assert.IsTrue(HudMapState.TryCellIdToCoords(0xA9B40001u, out var cx, out var cy));
            Assert.AreEqual(33.3, cx, 0.05);
            Assert.AreEqual(42.1, cy, 0.05);
            Assert.IsFalse(HudMapState.TryCellIdToCoords(0xA9B40100u, out _, out _));

            Assert.AreEqual("42.2N, 33.7E", HudMapState.FormatCoordinates(33.7, 42.2));
            Assert.AreEqual("42.2N,33.7E", HudMapState.FormatCoordinates(33.7, 42.2, spaceAfterComma: false));

            Assert.IsTrue(HudMapState.TryGetLandCoordAt(HudMapState.MapBoxX0, HudMapState.MapBoxY0, out var landX, out var landY));
            Assert.AreEqual((0, 2047), (landX, landY));
            Assert.IsFalse(HudMapState.TryGetLandCoordAt(HudMapState.MapBoxX1, HudMapState.MapBoxY0, out _, out _));

            var (px, py) = HudMapState.ComputeMarkerPixel(33.7, 42.2, 8, 8);
            Assert.IsTrue(px >= 158 && px <= 172, $"Expected Holtburg marker X near 164, got {px}");
            Assert.IsTrue(py >= 72 && py <= 86, $"Expected Holtburg marker Y near 77, got {py}");
        }

        [TestMethod]
        public void ContractsState_FormatsStatusTimersAndSorts()
        {
            var state = new HudContractsState { CurrentClockSeconds = 100.0 };
            Assert.AreEqual("1d 2h 3m 4s ", HudContractsState.FormatDeltaTime(86400 + 7200 + 180 + 4));
            Assert.AreEqual("1d 5s ", HudContractsState.FormatDeltaTime(86405));
            Assert.AreEqual("45s ", HudContractsState.FormatDeltaTime(45));

            var cAvail = new HudContractEntry(1, "B Quest", 1, 0, 0, 50, "Desc", "", "NPC", "", "", false, false);
            var cProg = new HudContractEntry(2, "A Quest", 2, 120, 0, 50, "Desc", "", "NPC", "", "", true, false);
            var cTimedDone = new HudContractEntry(5, "E Quest", 2, 0, 0, 50, "Desc", "", "NPC", "", "", true, false);
            var cRepeat = new HudContractEntry(3, "C Quest", 3, 0, 120, 50, "Desc", "", "NPC", "", "", false, true);
            var cCount = new HudContractEntry(4, "D Quest", 7, 0, 0, 50, "Desc", "%d of 10 killed", "NPC", "", "", false, false);

            Assert.AreEqual("Available", state.FormatStatus(cAvail));
            Assert.AreEqual("In Progress", state.FormatStatus(cProg));
            Assert.AreEqual("1m 10s ", state.FormatTimer(cProg));
            Assert.AreEqual("Finished", state.FormatTimer(cTimedDone));
            Assert.AreEqual("Done (1m 10s  to Repeat)", state.FormatStatus(cRepeat));
            Assert.AreEqual("3 of 10 killed", state.FormatStatus(cCount));

            state.Contracts.AddRange(new[] { cAvail, cProg, cRepeat, cCount });
            state.SortMode = 0;
            state.SortDescending = false;
            var sorted = state.GetSortedContracts();
            Assert.AreEqual(2u, sorted[0].ContractId);
            Assert.AreEqual(4u, sorted[^1].ContractId);

            state.SortDescending = true;
            var desc = state.GetSortedContracts();
            Assert.AreEqual(4u, desc[0].ContractId);
        }

        [TestMethod]
        public void JournalState_RoundTripsRetailFileFormatSearchAndDelete()
        {
            var tmp = Path.Combine(Path.GetTempPath(), $"mag-acclient-journal-{Guid.NewGuid():N}.txt");
            try
            {
                var journal = new HudJournalState { FilePath = tmp };
                var p1 = journal.CurrentPage;
                p1.Label = "Quest";
                p1.Title = "Olthoi Queen";
                p1.Notes = "Line 1\nLine 2";
                p1.HasLocation = true;
                p1.LocX = 33.7;
                p1.LocY = 42.2;
                p1.Days = 1;
                p1.Hours = 2;
                p1.Minutes = 30;
                p1.TimerRunning = true;
                p1.TimerEndUnixSeconds = 1234567890.0;

                var p2 = journal.AddNewPage();
                p2.Label = "Town";
                p2.Title = "Holtburg";
                p2.Notes = "Safe spot";
                journal.SaveToFile();

                var reloaded = new HudJournalState();
                reloaded.LoadFromFile(tmp + ".none");
                Assert.IsFalse(reloaded.TimerBoxesWritten);
                reloaded.LoadFromFile(tmp);
                Assert.IsTrue(reloaded.TimerBoxesWritten);
                Assert.AreEqual(2, reloaded.Pages.Count);
                Assert.AreEqual("Quest", reloaded.Pages[0].Label);
                Assert.AreEqual("Olthoi Queen", reloaded.Pages[0].Title);
                Assert.AreEqual("Line 1\nLine 2", reloaded.Pages[0].Notes);
                Assert.IsTrue(reloaded.Pages[0].HasLocation);
                Assert.AreEqual(33.7, reloaded.Pages[0].LocX, 0.01);
                Assert.AreEqual(42.2, reloaded.Pages[0].LocY, 0.01);
                Assert.IsTrue(reloaded.Pages[0].TimerRunning);

                reloaded.AppliedSearchFilter = "holtburg";
                var filtered = reloaded.GetFilteredSortedPages(0);
                Assert.AreEqual(1, filtered.Count);
                Assert.AreEqual(2, filtered[0].PageNumber);

                Assert.IsTrue(reloaded.DeletePageByNumber(1));
                Assert.AreEqual(1, reloaded.Pages.Count);
                Assert.AreEqual(1, reloaded.Pages[0].PageNumber);
                Assert.AreEqual("Holtburg", reloaded.Pages[0].Title);
            }
            finally
            {
                if (File.Exists(tmp))
                    File.Delete(tmp);
            }
        }

        [TestMethod]
        public void HudController_RadarBlipsMapAndQuestPanels_InteractWithRetailLayouts()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DATs not found.");

            var hud = new HudController(loadRetailLayouts: true) { ShowPanelsDock = true };
            uint selectedRadarObj = 0;
            uint abandonedContract = 0;
            var journalSaves = 0;
            hud.SelectWorldObjectRequested = id => selectedRadarObj = id;
            hud.AbandonContractRequested = id => abandonedContract = id;
            hud.JournalChanged = () => journalSaves++;

            hud.PlayerHeadingDegrees = 90f;
            hud.RadarRangeMeters = 75f;
            hud.RadarIndoor = false;
            hud.ShowRadarCoords = true;
            hud.SetRadarBlips(new[]
            {
                new RadarBlip(15f, 15f, new UiColor(255, 171, 0, 255), ObjectId: 0x50001234u, Name: "Town Crier", DeltaZ: 0f, Shape: RadarBlipShape.Cross, Selected: true),
                new RadarBlip(0f, -20f, new UiColor(0, 255, 0, 255), ObjectId: 0x50001235u, Name: "Fellow", DeltaZ: 10f, Shape: RadarBlipShape.Point, Selected: false),
                new RadarBlip(80f, 0f, UiColor.White, ObjectId: 0x50001236u, Name: "OutOfRange", DeltaZ: 0f, Shape: RadarBlipShape.Hollow, Selected: false)
            });

            hud.Map.DateTimeText = "Morningthaw 1, 10 P.Y.  Morntide";
            hud.Map.HasPlayerPosition = true;
            hud.Map.PlayerCoordX = 33.7;
            hud.Map.PlayerCoordY = 42.2;
            hud.SelectTab(HudPanelTab.Map);

            var drawList = new UiDrawList();
            void Sync()
            {
                hud.Layout(1024, 768);
                hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            }
            Sync();
            Assert.IsTrue(drawList.Quads.Count > 0);
            var mapBg = hud.FindElement(0x100001E9u);
            var mapImg = hud.FindElement(0x100001ECu);
            var mapPlayer = hud.FindElement(0x100001EDu);
            Assert.IsNotNull(mapBg);
            Assert.IsTrue(mapBg.Visible);
            Assert.IsNotNull(mapImg);
            Assert.IsNotNull(mapPlayer);
            Assert.IsTrue(mapPlayer.Visible);

            // Click the first radar blip (at cx + 15/75*50 = cx+10, cy - 10).
            var disc = hud.FindElement(0x1000003Fu);
            Assert.IsNotNull(disc);
            var blipX = disc.Bounds.X + disc.Bounds.Width / 2 + 10;
            var blipY = disc.Bounds.Y + disc.Bounds.Height / 2 - 10;
            Assert.IsTrue(hud.HandleMouseDown(blipX, blipY));
            Assert.AreEqual(0x50001234u, selectedRadarObj);

            // Switch to Quest panel: verify Contracts -> Abandon confirmation -> Journal -> Page List.
            hud.SelectTab(HudPanelTab.Journal);
            hud.Contracts.Contracts.Add(new HudContractEntry(42u, "Holtburg Redoubt", 2u, 300.0, 0.0, 0.0, "Clear the redoubt.", "", "Guard", "42.2N, 33.7E", "43.0N, 34.0E", true, false));
            hud.Contracts.SelectedContractId = 42u;
            Sync();

            var abandonBtn = hud.FindElement(0x100005DCu);
            Assert.IsNotNull(abandonBtn);
            abandonBtn.Clicked?.Invoke(abandonBtn);
            Assert.IsTrue(hud.HasActiveConfirmation);
            hud.RespondToConfirmation(true);
            Assert.AreEqual(42u, abandonedContract);

            var journalTab = hud.FindElement(0x10000560u);
            Assert.IsNotNull(journalTab);
            journalTab.Clicked?.Invoke(journalTab);
            Sync();

            var newBtn = hud.FindElement(0x10000567u);
            Assert.IsNotNull(newBtn);
            newBtn.Clicked?.Invoke(newBtn);
            Assert.AreEqual(2, hud.Journal.Pages.Count);
            Assert.IsTrue(journalSaves >= 1);
        }
    }
}
