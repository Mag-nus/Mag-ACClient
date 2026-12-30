using System;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Mag_ACClient.UI.Tests
{
    [TestClass]
    public class PregameTests
    {
        [TestMethod]
        public void CharacterSelect_RowsFollowTheTemplateAndOnlyTheSelectedOneIsHighlighted()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DATs not found.");

            var cs = new PregameController(PregameScreenMode.CharacterSelect, loadRetailLayouts: true);
            cs.SetCharacters(new[] { new CharacterSlotInfo(1u, "Aldric", 0), new CharacterSlotInfo(2u, "Bryn", 1) }, allowedSlots: 11);
            var drawList = new UiDrawList();
            cs.Layout(800, 600);
            cs.BuildDrawList(drawList, _ => (32, 32), _ => null);

            var rows = cs.FindElement(0x1000039Du).Children;
            Assert.AreEqual(2, rows.Count);
            Assert.AreEqual(29, rows[1].Bounds.Y - rows[0].Bounds.Y);
            Assert.AreEqual(23, rows[0].Children[1].Bounds.Height);
            Assert.IsTrue(rows[0].Children.All(c => c.ImageTextureId != 0));
            Assert.IsTrue(rows[1].Children.All(c => c.ImageTextureId == 0));

            var sounds = 0;
            cs.UiSoundTriggered = (_, _) => sounds++;
            // a state's media start with the element's first frame
            cs.Update(0.02);
            cs.HandleMouseDown(rows[1].Bounds.X + 20, rows[1].Bounds.Y + 5);
            Assert.IsTrue(sounds > 0, "a click on a row is silent");
            cs.HandleMouseUp();
            cs.HandleMouseMove(0, 0);
            cs.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.AreEqual(1, cs.SelectedRowIndex);
            Assert.IsTrue(rows[0].Children.All(c => c.ImageTextureId == 0), "the deselected row keeps its highlight");
            Assert.IsTrue(rows[1].Children.All(c => c.ImageTextureId != 0));
        }

        [TestMethod]
        public void Update_SortsPendingDeleteToBottomAndDecrementsCountdownWithoutClearingPendingDelete()
        {
            var pregame = new PregameController(PregameScreenMode.CharacterSelect, loadRetailLayouts: true);
            pregame.SetCharacters(new[]
            {
                new CharacterSlotInfo(1u, "Aldric", 0, SecondsGreyedOut: 5),
                new CharacterSlotInfo(2u, "Bryn", 1, SecondsGreyedOut: 1),
                new CharacterSlotInfo(3u, "Cora", 2, SecondsGreyedOut: 0)
            });

            // Retail sorts active characters first, then pending-delete characters at the bottom, selecting the first active character.
            Assert.AreEqual("Cora", pregame.SortedCharacters[0].Name);
            Assert.IsFalse(pregame.SortedCharacters[0].PendingDelete);
            Assert.AreEqual("Aldric", pregame.SortedCharacters[1].Name);
            Assert.IsTrue(pregame.SortedCharacters[1].PendingDelete);
            Assert.AreEqual("Bryn", pregame.SortedCharacters[2].Name);
            Assert.IsTrue(pregame.SortedCharacters[2].PendingDelete);
            Assert.AreEqual(0, pregame.SelectedRowIndex);

            pregame.Update(0.5);
            Assert.AreEqual(5u, pregame.SortedCharacters[1].SecondsGreyedOut);

            pregame.Update(2.6); // total 3.1s -> decrements by 3
            Assert.AreEqual(2u, pregame.SortedCharacters[1].SecondsGreyedOut);

            // Even after countdown elapses, pending-delete remains active until MarkCharacterRestored or a fresh CharacterList.
            pregame.Update(5.0);
            Assert.AreEqual(0u, pregame.SortedCharacters[1].SecondsGreyedOut);
            Assert.IsTrue(pregame.SortedCharacters[1].PendingDelete);
            Assert.IsTrue(pregame.SortedCharacters[2].PendingDelete);

            // Restoring Aldric clears PendingDelete and re-sorts it alphabetically ahead of Cora.
            pregame.MarkCharacterRestored(1u);
            Assert.AreEqual("Aldric", pregame.SortedCharacters[0].Name);
            Assert.IsFalse(pregame.SortedCharacters[0].PendingDelete);
            Assert.AreEqual(0u, pregame.SortedCharacters[0].SecondsGreyedOut);
            Assert.AreEqual(0, pregame.SelectedRowIndex);
        }

        [TestMethod]
        public void SetCharacters_SelectsTheFirstCharacterInServerOrderThatCanEnter()
        {
            var pregame = new PregameController(PregameScreenMode.CharacterSelect, loadRetailLayouts: true);
            pregame.SetCharacters(new[]
            {
                new CharacterSlotInfo(1u, "Zed", 0),
                new CharacterSlotInfo(2u, "Abe", 1)
            });
            Assert.AreEqual("Zed", pregame.SelectedCharacter?.Name);

            var gone = new PregameController(PregameScreenMode.CharacterSelect, loadRetailLayouts: true);
            gone.SetCharacters(new[]
            {
                new CharacterSlotInfo(1u, "Zed", 0, SecondsGreyedOut: 5),
                new CharacterSlotInfo(2u, "Abe", 1, SecondsGreyedOut: 5)
            });
            Assert.AreEqual("Zed", gone.SelectedCharacter?.Name);
        }

        [TestMethod]
        public void DeleteConfirmationModal_RequiresTypedDeleteAndAllowsCancelOrBackspace()
        {
            var pregame = new PregameController(PregameScreenMode.CharacterSelect, loadRetailLayouts: true);
            var target = new CharacterSlotInfo(7u, "Cassia", 0);
            pregame.SetCharacters(new[] { target });

            CharacterSlotInfo? deleted = null;
            pregame.DeleteCharacterRequested = s => deleted = s;

            pregame.BeginDeleteConfirmation(target);
            Assert.IsTrue(pregame.HasActiveModal);

            void Click(uint buttonId)
            {
                pregame.Layout(800, 600);
                pregame.BuildDrawList(new UiDrawList(), _ => (32, 32), _ => null);
                var button = pregame.DialogRootElement.FindById(buttonId);
                pregame.HandleMouseDown(button.Bounds.X + button.Bounds.Width / 2, button.Bounds.Y + button.Bounds.Height / 2);
                pregame.HandleMouseUp();
            }

            // A wrong word closes the dialog and deletes nothing.
            foreach (var c in "DEL")
                pregame.HandleChar(c);
            Click(RetailDialogHost.TextInputDoneBtnId);
            Assert.IsNull(deleted);
            Assert.IsFalse(pregame.HasActiveModal);

            // Enter and Escape answer nothing; the Cancel button does.
            pregame.BeginDeleteConfirmation(target);
            pregame.HandleChar('\r');
            pregame.HandleChar('\x1B');
            Assert.IsTrue(pregame.HasActiveModal);
            Click(RetailDialogHost.TextInputCancelBtnId);
            Assert.IsFalse(pregame.HasActiveModal);
            Assert.IsNull(deleted);

            // Re-open, type with a typo + backspace -> "DELETE" + Done confirms deletion.
            pregame.BeginDeleteConfirmation(target);
            foreach (var c in "DELETX")
                pregame.HandleChar(c);
            pregame.HandleChar('\b');
            pregame.HandleChar('E');
            Assert.AreEqual("DELETE", pregame.DeleteConfirmInput);
            Click(RetailDialogHost.TextInputDoneBtnId);
            Assert.IsFalse(pregame.HasActiveModal);
            Assert.IsNotNull(deleted);
            Assert.AreEqual(7u, deleted.Value.CharacterId);
        }

        [TestMethod]
        public void CharacterSelect_CreditsExitConfirmAndErrorDialogLifecycle()
        {
            var pregame = new PregameController(PregameScreenMode.CharacterSelect, loadRetailLayouts: true);
            pregame.SetCharacters(new[]
            {
                new CharacterSlotInfo(1u, "Alpha", 0),
                new CharacterSlotInfo(2u, "Beta", 1),
                new CharacterSlotInfo(3u, "Gamma", 2)
            });

            // Credits overlay opens and dismisses on Escape.
            pregame.ShowCredits();
            Assert.IsTrue(pregame.IsShowingCredits);
            pregame.HandleChar('\x1B');
            Assert.IsFalse(pregame.IsShowingCredits);

            // Escape on Character Select opens Exit Confirmation instead of exiting immediately.
            var exited = false;
            pregame.ExitRequested = () => exited = true;
            pregame.HandleChar('\x1B');
            Assert.IsTrue(pregame.HasActiveModal);
            Assert.IsFalse(exited);
            DialogAnswers.Answer(pregame, accept: false);
            Assert.IsFalse(pregame.HasActiveModal);
            Assert.IsFalse(exited);

            pregame.HandleChar('\x1B');
            DialogAnswers.Answer(pregame, accept: true);
            Assert.IsFalse(pregame.HasActiveModal);
            Assert.IsTrue(exited);

            var dismissed = false;
            pregame.ShowDialog("Server could not delete your character.", () => dismissed = true);
            Assert.IsTrue(pregame.HasActiveModal);
            DialogAnswers.Answer(pregame, accept: true);
            Assert.IsFalse(pregame.HasActiveModal);
            Assert.IsTrue(dismissed);

            // WaitDialog cannot be dismissed by Escape or Enter.
            pregame.ShowWait("Entering World");
            Assert.IsTrue(pregame.HasActiveModal);
            pregame.HandleChar('\x1B');
            pregame.HandleChar('\r');
            Assert.IsTrue(pregame.HasActiveModal);
            pregame.DismissModal();
            Assert.IsFalse(pregame.HasActiveModal);
        }

        [TestMethod]
        public void DisconnectedScreen_QuitOnlyMatchesRetail()
        {
            var exited = false;
            var disc = new PregameController(PregameScreenMode.Disconnected, loadRetailLayouts: true)
            {
                ExitRequested = () => exited = true
            };

            // retail: gmDisconnectedUI only answers its button
            foreach (var key in new[] { 'r', '\r', '\x1B' })
                Assert.IsFalse(disc.HandleChar(key));
            Assert.IsFalse(exited);
        }

        [TestMethod]
        public void RetailDataPatch_Animates15FrameMetersAndDrivesRetailStringStates()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DATs not found.");

            var login = new PregameController(PregameScreenMode.Login, loadRetailLayouts: true);
            Assert.IsTrue(login.RetailLayoutsLoaded);

            var connectMeter = login.FindElement(0x1000041Eu);
            var connectFill = connectMeter?.FindById(0x00000002u);
            var connectText = login.FindElement(0x10000420u);
            var patchText = login.FindElement(0x10000421u);
            Assert.IsNotNull(connectMeter);
            Assert.IsNotNull(connectFill);
            Assert.IsNotNull(connectText);
            Assert.IsNotNull(patchText);

            // Retail 0x10000422 base and child 2 both have 15-frame looping MediaType.Animation.
            var frame0 = connectFill.ImageTextureId;
            login.Update(0.5);
            Assert.AreNotEqual(frame0, connectFill.ImageTextureId, "15-frame meter animation must advance across Update(dt).");
            login.Update(0.5);
            Assert.AreEqual(frame0, connectFill.ImageTextureId, "Looping MediaType.Jump animation must wrap back to frame 0 after 1.0s.");

            // Connect progress drives retail states 0x1 -> 0x1000003B -> 0x1000003C on 0x10000420.
            login.SetConnectProgress(0f);
            Assert.AreEqual(PregameController.StateConnectDefault, connectText.StateId);
            Assert.AreEqual("Connect progress", connectText.Text);
            login.SetConnectProgress(0.5f);
            Assert.AreEqual(PregameController.StateConnecting, connectText.StateId);
            Assert.AreEqual("Connecting...", connectText.Text);
            login.SetConnectProgress(1f);
            Assert.AreEqual(PregameController.StateConnected, connectText.StateId);
            Assert.AreEqual("Connected!", connectText.Text);

            // Patch phases resolve retail StringTable 0x23000002 entries.
            var drawList = new UiDrawList();
            login.SetPatchState(DataPatchPhase.LookingForData);
            login.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.AreEqual("Looking for data to patch...", patchText.Text);

            login.SetPatchState(DataPatchPhase.Queued, queuePosition: 7);
            login.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.IsTrue(patchText.Text.Contains("7", StringComparison.Ordinal), $"Expected queue position 7 in '{patchText.Text}'.");

            login.SetPatchState(DataPatchPhase.Progress, completedBytes: 512 * 1024, totalBytes: 1024 * 1024);
            login.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.AreEqual("50% of 1,024K complete...", patchText.Text);

            login.SetPatchState(DataPatchPhase.Done);
            login.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.AreEqual("Patching Done!", patchText.Text);

            // Retail gmIntroUI splash mode advances through states and completes on Escape.
            var intro = new PregameController(PregameScreenMode.Intro, loadRetailLayouts: true);
            var introFinished = false;
            intro.IntroCompleted = () => introFinished = true;
            if (!intro.IntroDone)
            {
                intro.HandleChar('\x1B');
                Assert.IsTrue(intro.IntroDone);
                Assert.IsTrue(introFinished);
            }
        }

        [TestMethod]
        public void RetailCharSelect_LoadsRetailDialogsAndButtonHoverPressDisabledStates()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DATs not found.");

            var cs = new PregameController(PregameScreenMode.CharacterSelect, loadRetailLayouts: true);
            Assert.IsTrue(cs.RetailLayoutsLoaded);
            cs.SetCharacters(new[]
            {
                new CharacterSlotInfo(1u, "Aldric", 0, SecondsGreyedOut: 120),
                new CharacterSlotInfo(2u, "Bryn", 1)
            }, allowedSlots: 11);

            var drawList = new UiDrawList();
            cs.Layout(800, 600);
            cs.BuildDrawList(drawList, _ => (32, 32), _ => null);

            var enterBtn = cs.FindElement(0x100003A2u);
            var deleteBtn = cs.FindElement(0x1000039Fu);
            var restoreBtn = cs.FindElement(0x1000039Eu);
            var creditsBtn = cs.FindElement(0x100003A3u);
            Assert.IsNotNull(enterBtn);
            Assert.IsNotNull(deleteBtn);
            Assert.IsNotNull(restoreBtn);
            Assert.IsNotNull(creditsBtn);

            // Active character "Bryn" selected by default -> Enter & Delete enabled, Restore hidden.
            Assert.IsTrue(enterBtn.Enabled);
            Assert.IsTrue(deleteBtn.Visible && deleteBtn.Enabled);
            Assert.IsFalse(restoreBtn.Visible);

            // The round Enter button's mask lets the mouse through at its corner.
            cs.HandleMouseMove(enterBtn.Bounds.X + 5, enterBtn.Bounds.Y + 5);
            cs.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.AreEqual(UiElement.StateNormal, enterBtn.StateId);

            // Hover & press Enter button transitions its retail visual state.
            var enterX = enterBtn.Bounds.X + enterBtn.Bounds.Width / 2;
            var enterY = enterBtn.Bounds.Y + enterBtn.Bounds.Height / 2;
            cs.HandleMouseMove(enterX, enterY);
            cs.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.AreEqual(UiElement.StateHover, enterBtn.StateId);

            cs.HandleMouseDown(enterX, enterY);
            cs.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.AreEqual(UiElement.StatePressed, enterBtn.StateId);

            // Moving off before mouse-up cancels click without firing EnterWorldRequested.
            var entered = false;
            cs.EnterWorldRequested = _ => entered = true;
            cs.HandleMouseMove(0, 0);
            cs.HandleMouseUp();
            Assert.IsFalse(entered);

            // Selecting pending-delete character disables Enter and swaps Delete -> Restore.
            cs.SelectedRowIndex = 1;
            cs.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.IsFalse(enterBtn.Enabled);
            Assert.AreEqual(UiElement.StateDisabled, enterBtn.StateId);
            Assert.IsFalse(deleteBtn.Visible);
            Assert.IsTrue(restoreBtn.Visible && restoreBtn.Enabled);

            // Retail keeps a pending-delete name red with the row hovered and selected.
            var row = cs.FindElement(0x1000039Du).Children[1];
            cs.HandleMouseMove(row.Bounds.X + 20, row.Bounds.Y + 5);
            cs.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.AreEqual(UiElement.StateSelectedHover, row.StateId);
            Assert.AreEqual(new UiColor(255, 0, 0, 255), row.TextColor);

            // Clicking Credits opens Credits overlay with Mag-ACClient -> Turbine -> original DAT credits; retail 0x2100003C dialogs render cleanly.
            cs.HandleMouseDown(creditsBtn.Bounds.X + creditsBtn.Bounds.Width / 2, creditsBtn.Bounds.Y + creditsBtn.Bounds.Height / 2);
            cs.HandleMouseUp();
            Assert.IsTrue(cs.IsShowingCredits);
            var credits = cs.CreditsLines;
            var magIdx = -1;
            var turbineIdx = -1;
            for (var i = 0; i < credits.Count; i++)
            {
                if (magIdx < 0 && credits[i].Contains("Mag-ACClient", StringComparison.Ordinal))
                    magIdx = i;
                if (turbineIdx < 0 && credits[i].Contains("Turbine Entertainment Software", StringComparison.Ordinal))
                    turbineIdx = i;
            }
            Assert.IsTrue(magIdx >= 0 && turbineIdx > magIdx, "Credits must open with Mag-ACClient followed by Turbine text.");
            Assert.IsTrue(credits.Count > 25, $"Expected original retail DAT credits appended after custom header, got {credits.Count} lines.");
            cs.HideCredits();

            cs.RequestExitConfirmation();
            cs.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.IsTrue(cs.HasActiveModal);
            Assert.IsTrue(drawList.Quads.Count > 10);
        }

        [TestMethod]
        public void RetailCharGen_BottomButtonsAndTopTabsAreClickableThroughPagesHost()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DATs not found.");

            var model = CharGenModel.FromDats();
            Assert.IsNotNull(model);
            var cg = new CharGenController(model, targetSlot: 0, rng: new Random(42), loadRetailLayouts: true);
            Assert.IsTrue(cg.RetailLayoutsLoaded);

            var drawList = new UiDrawList();
            void Sync()
            {
                cg.Layout(800, 600);
                cg.BuildDrawList(drawList, _ => (32, 32), _ => null);
            }
            void ClickElement(uint id)
            {
                Sync();
                var el = cg.FindElement(id);
                Assert.IsNotNull(el, $"Missing element 0x{id:X8}.");
                Assert.IsTrue(el.Visible, $"Element 0x{id:X8} should be visible.");
                var cx = el.Bounds.X + el.Bounds.Width / 2;
                var cy = el.Bounds.Y + el.Bounds.Height / 2;
                cg.HandleMouseMove(cx, cy);
                cg.HandleMouseDown(cx, cy);
                cg.HandleMouseUp();
            }

            // Next (>) advances Heritage -> Profession, Back (<) returns Profession -> Heritage.
            Assert.AreEqual(CharGenPage.Heritage, cg.CurrentPage);
            ClickElement(0x100003C7u);
            Assert.AreEqual(CharGenPage.Profession, cg.CurrentPage);
            ClickElement(0x100003C6u);
            Assert.AreEqual(CharGenPage.Heritage, cg.CurrentPage);

            // Top nav tabs jump directly to Town and Summary.
            ClickElement(0x100003F3u);
            Assert.AreEqual(CharGenPage.Town, cg.CurrentPage);
            ClickElement(0x100003F4u);
            Assert.AreEqual(CharGenPage.Summary, cg.CurrentPage);

            // Random on Summary opens confirmation modal.
            ClickElement(0x100003CBu);
            Assert.IsTrue(cg.HasActiveModal);
            DialogAnswers.Answer(cg, accept: false);
            Assert.IsFalse(cg.HasActiveModal);

            // FINISH with empty name opens Name Required dialog.
            ClickElement(0x100003C8u);
            Assert.IsTrue(cg.HasActiveModal);
            DialogAnswers.Answer(cg, accept: true);
            Assert.IsFalse(cg.HasActiveModal);

            // Exit opens exit confirmation dialog.
            ClickElement(0x100003CAu);
            Assert.IsTrue(cg.HasActiveModal);
            DialogAnswers.Answer(cg, accept: false);
            Assert.IsFalse(cg.HasActiveModal);

            // Help opens the help window, or says that the helpcontent folder is missing.
            ClickElement(0x100003C9u);
            Assert.AreNotEqual(cg.Help.IsOpen, cg.HasActiveModal);
        }

        [TestMethod]
        public void RetailCharGen_AllHeritagesProfessionsAndTownsMatchRetailArtAndUnescapedDescriptions()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DATs not found.");

            var model = CharGenModel.FromDats();
            Assert.IsNotNull(model);
            var cg = new CharGenController(model, targetSlot: 0, rng: new Random(7), loadRetailLayouts: true);
            Assert.IsTrue(cg.RetailLayoutsLoaded);

            var drawList = new UiDrawList();
            void Sync()
            {
                cg.Layout(800, 600);
                cg.BuildDrawList(drawList, _ => (32, 32), _ => null);
            }
            void ClickElement(uint id)
            {
                Sync();
                var el = cg.FindElement(id);
                Assert.IsNotNull(el, $"Missing element 0x{id:X8}.");
                var cx = el.Bounds.X + el.Bounds.Width / 2;
                var cy = el.Bounds.Y + el.Bounds.Height / 2;
                cg.HandleMouseMove(cx, cy);
                cg.HandleMouseDown(cx, cy);
                cg.HandleMouseUp();
                Sync();
            }

            // Every heritage button maps to the exact retail HeritageId, portrait texture, and unescaped bonus + lore text.
            var expectedHeritages = new (uint BtnId, uint HeritageId, uint PortraitTexId, string LoreSnippet)[]
            {
                (0x100003BFu, 1u, 0x06004D27u, "ALUVIANS"),
                (0x100003C1u, 2u, 0x06004D28u, "GHARU'NDIM"),
                (0x100003C2u, 3u, 0x06004D29u, "The SHO"),
                (0x100003C3u, 4u, 0x06004D2Au, "VIAMONTIANS"),
                (0x10000590u, 5u, 0x06006C19u, "UMBRAEN"),
                (0x10000591u, 10u, 0x06006E36u, "PENUMBRAEN"),
                (0x100005A9u, 6u, 0x06006D62u, "GEAR KNIGHTS"),
                (0x100005BFu, 11u, 0x06006E0Cu, "UNDEAD"),
                (0x100005C4u, 9u, 0x06006E37u, "EMPYREANS"),
                (0x100005E8u, 7u, 0x060070C1u, "TUMEROK"),
                (0x100005F1u, 8u, 0x06007275u, "LUGIANS"),
                (0x100005C7u, 12u, 0x06006E8Au, "Olthoi"),
                (0x100005C8u, 13u, 0x06006E8Bu, "Olthoi")
            };
            var artEl = cg.FindElement(0x100003BEu);
            var descEl = cg.FindElement(0x100003C4u);
            Assert.IsNotNull(artEl);
            Assert.IsNotNull(descEl);

            foreach (var (btnId, heritageId, portraitTexId, snippet) in expectedHeritages)
            {
                ClickElement(btnId);
                Assert.AreEqual(heritageId, model.HeritageGroup, $"Button 0x{btnId:X8} selected wrong heritage.");
                Assert.AreEqual(portraitTexId, artEl.ImageTextureId, $"Heritage {heritageId} displayed wrong portrait texture.");
                Assert.IsFalse(string.IsNullOrWhiteSpace(descEl.Text));
                Assert.IsTrue(descEl.Text.Contains(snippet, StringComparison.Ordinal), $"Heritage {heritageId} missing lore snippet '{snippet}'.");
                Assert.IsFalse(descEl.Text.Contains("\\n", StringComparison.Ordinal), $"Heritage {heritageId} contains unescaped literal \\n.");
                Assert.IsTrue(descEl.Text.Contains('\n'), $"Heritage {heritageId} should contain real line breaks.");
            }

            // Switch back to Aluvian and check all 7 Profession buttons & descriptions.
            ClickElement(0x100003BFu);
            cg.GoToPage(CharGenPage.Profession);
            var expectedProfs = new (uint BtnId, int TemplateIdx, string Snippet)[]
            {
                (0x100003D9u, 0, "CUSTOM"),
                (0x100003DAu, 1, "BOW HUNTERS"),
                (0x100003DBu, 3, "LIFE CASTERS"),
                (0x100003DCu, 4, "WAR MAGES"),
                (0x100003DDu, 5, "WAYFARERS"),
                (0x100003DEu, 6, "SOLDIERS"),
                (0x100003DFu, 2, "SWASHBUCKLERS")
            };
            var profDesc = cg.FindElement(0x100003E0u);
            Assert.IsNotNull(profDesc);
            foreach (var (btnId, tIdx, snippet) in expectedProfs)
            {
                ClickElement(btnId);
                Assert.AreEqual(tIdx, model.TemplateIndex, $"Profession button 0x{btnId:X8} selected wrong template.");
                Assert.IsTrue(profDesc.Text.Contains(snippet, StringComparison.Ordinal), $"Profession {tIdx} missing '{snippet}'.");
                Assert.IsFalse(profDesc.Text.Contains("\\n", StringComparison.Ordinal));
            }

            // Check all 4 Town pins & retail header + descriptions.
            cg.GoToPage(CharGenPage.Town);
            var townHdr = cg.FindElement(0x10000408u);
            var townDesc = cg.FindElement(0x10000409u);
            Assert.IsNotNull(townHdr);
            Assert.IsNotNull(townDesc);
            var expectedTowns = new (uint PinId, uint AreaIdx, string Header, string Snippet)[]
            {
                (0x1000040Du, 0u, "Holtburg", "Holtburg"),
                (0x1000040Fu, 1u, "Shoushi", "Shoushi"),
                (0x1000040Eu, 2u, "Yaraq", "Yaraq"),
                (0x1000040Bu, 3u, "Sanamar", "Sanamar")
            };
            foreach (var (pinId, areaIdx, hdrText, snippet) in expectedTowns)
            {
                ClickElement(pinId);
                Assert.AreEqual(areaIdx, model.StartArea);
                Assert.AreEqual(hdrText, townHdr.Text);
                Assert.IsTrue(townDesc.Text.Contains(snippet, StringComparison.Ordinal));
                Assert.IsFalse(townDesc.Text.Contains("\\n", StringComparison.Ordinal));
            }
        }
    }
}
