using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using Mag_ACClient.UI;

namespace Mag_ACClient.UI.Tests
{
    [TestClass]
    public class PregameTests
    {
        [TestMethod]
        public void FormatDeleteCountdown_FormatsHoursMinutesAndSeconds()
        {
            Assert.AreEqual(string.Empty, PregameController.FormatDeleteCountdown(0));
            Assert.AreEqual("0:45", PregameController.FormatDeleteCountdown(45));
            Assert.AreEqual("59:05", PregameController.FormatDeleteCountdown(59 * 60 + 5));
            Assert.AreEqual("1:02:03", PregameController.FormatDeleteCountdown(3600 + 120 + 3));
        }

        [TestMethod]
        public void Update_DecrementsPendingDeleteCountdownWithoutClearingPendingDelete()
        {
            var pregame = new PregameController(PregameScreenMode.CharacterSelect, loadRetailLayouts: false);
            pregame.SetCharacters(new[]
            {
                new CharacterSlotInfo(1u, "Aldric", 0, SecondsGreyedOut: 5),
                new CharacterSlotInfo(2u, "Bryn", 1, SecondsGreyedOut: 1),
                new CharacterSlotInfo(3u, "Cora", 2, SecondsGreyedOut: 0)
            });

            Assert.IsTrue(pregame.SortedCharacters[0].PendingDelete);
            Assert.IsTrue(pregame.SortedCharacters[1].PendingDelete);
            Assert.IsFalse(pregame.SortedCharacters[2].PendingDelete);

            pregame.Update(0.5);
            Assert.AreEqual(5u, pregame.SortedCharacters[0].SecondsGreyedOut);

            pregame.Update(2.6); // total 3.1s -> decrements by 3
            Assert.AreEqual(2u, pregame.SortedCharacters[0].SecondsGreyedOut);

            // Even after countdown elapses, pending-delete remains active until MarkCharacterRestored or a fresh CharacterList.
            pregame.Update(5.0);
            Assert.AreEqual(0u, pregame.SortedCharacters[0].SecondsGreyedOut);
            Assert.IsTrue(pregame.SortedCharacters[0].PendingDelete);
            Assert.IsTrue(pregame.SortedCharacters[1].PendingDelete);

            pregame.MarkCharacterRestored(1u);
            Assert.IsFalse(pregame.SortedCharacters[0].PendingDelete);
            Assert.AreEqual(0u, pregame.SortedCharacters[0].SecondsGreyedOut);
        }

        [TestMethod]
        public void DeleteConfirmationModal_RequiresTypedDeleteAndAllowsCancelOrBackspace()
        {
            var pregame = new PregameController(PregameScreenMode.CharacterSelect, loadRetailLayouts: false);
            var target = new CharacterSlotInfo(7u, "Cassia", 0);
            pregame.SetCharacters(new[] { target });

            CharacterSlotInfo? deleted = null;
            pregame.DeleteCharacterRequested = s => deleted = s;

            pregame.BeginDeleteConfirmation(target);
            Assert.IsTrue(pregame.HasActiveModal);

            // Wrong word + Enter must NOT trigger deletion.
            foreach (var c in "DEL")
                pregame.HandleChar(c);
            pregame.HandleChar('\r');
            Assert.IsNull(deleted);
            Assert.IsTrue(pregame.HasActiveModal);

            // Escape cancels the modal.
            pregame.HandleChar('\x1B');
            Assert.IsFalse(pregame.HasActiveModal);
            Assert.IsNull(deleted);

            // Re-open, type with a typo + backspace -> "DELETE" + Enter confirms deletion.
            pregame.BeginDeleteConfirmation(target);
            foreach (var c in "DELETX")
                pregame.HandleChar(c);
            pregame.HandleChar('\b');
            pregame.HandleChar('E');
            Assert.AreEqual("DELETE", pregame.DeleteConfirmInput);
            pregame.HandleChar('\r');
            Assert.IsFalse(pregame.HasActiveModal);
            Assert.IsNotNull(deleted);
            Assert.AreEqual(7u, deleted.Value.CharacterId);
        }

        [TestMethod]
        public void CharacterSelect_KeyboardNavigationAndErrorDialogLifecycle()
        {
            var pregame = new PregameController(PregameScreenMode.CharacterSelect, loadRetailLayouts: false);
            pregame.SetCharacters(new[]
            {
                new CharacterSlotInfo(1u, "Alpha", 0),
                new CharacterSlotInfo(2u, "Beta", 1),
                new CharacterSlotInfo(3u, "Gamma", 2)
            });

            Assert.AreEqual(0, pregame.SelectedRowIndex);
            pregame.HandleChar('\x1F'); // Down
            Assert.AreEqual(1, pregame.SelectedRowIndex);
            pregame.HandleChar('\x1E'); // Up
            Assert.AreEqual(0, pregame.SelectedRowIndex);
            pregame.HandleChar('\x1E'); // Wrap to last
            Assert.AreEqual(2, pregame.SelectedRowIndex);

            var dismissed = false;
            pregame.ShowDialog("Character Error", "Server could not delete your character.", () => dismissed = true);
            Assert.IsTrue(pregame.HasActiveModal);
            pregame.HandleChar('\r');
            Assert.IsFalse(pregame.HasActiveModal);
            Assert.IsTrue(dismissed);
        }
    }
}
