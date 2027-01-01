using System;
using System.Linq;
using System.Numerics;

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Mag_ACClient.UI.Tests
{
    internal static class HudKeyboardStateExtensions
    {
        /// <summary>The action of a key pressed with these modifiers held.</summary>
        public static bool TryResolveAction(this HudKeyboardState kb, string keyName, bool shift, bool ctrl, bool alt, out string actionKey)
        {
            var modifiers = kb.HeldModifiers(keyName, name => (shift && name == "Shift") || (ctrl && name == "Ctrl") || (alt && name == "Alt"));
            return kb.TryResolveAction(keyName, new HudKeyboardState.KeyPress(modifiers, KeymapText.DownActivation, 0, default), out actionKey);
        }
    }

    [TestClass]
    public class KeymapTests
    {
        private static string File(string metaKeys, string bindings) => $$"""
            "Mine" [ 00000000-0000-0000-0000-000000000000 ]
            Devices [ keyboard [ GUID_SysKeyboard ] MOUSE [ guid_sysmouse ] ]
            MetaKeys [ {{metaKeys}}
            ]
            Bindings [ MovementCommands [ {{bindings}}
            ] ]
            """;

        private static HudKeyboardState Load(string metaKeys, string bindings)
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DAT files not present.");

            Assert.IsTrue(KeymapText.TryRead(File(metaKeys, bindings), out var keymap));
            var kb = new HudKeyboardState();
            kb.Apply(keymap);
            return kb;
        }

        private static string[] Binds(HudKeyboardState kb, string actionKey) =>
            kb.Entries.Find(e => e.ActionKey == actionKey).Binds.Where(b => b.Length > 0).ToArray();

        // the action of the press and that of the release
        private static (string Press, string Release) Strike(HudKeyboardState kb, string key, double time, double heldFor, params string[] held)
        {
            kb.PressKey(key, held.Contains, time, Vector2.Zero);
            kb.TryResolvePress(key, out var press);
            var release = kb.ReleaseKey(key, time + heldFor);
            kb.TryResolveAction(key, release.Value, out var released);
            return (press, released);
        }

        [TestMethod]
        public void MetaKeys_AreThoseOfTheKeymap()
        {
            var kb = Load("1 [ 0 DIK_RSHIFT ] 4 [ 0 DIK_LWIN ] 4 [ 0 DIK_RWIN ] 5 [ 1 DIMOFS_BUTTON3 ]", """
                MovementForward [ "" [ 0 DIK_F ] 0x00000008 ]
                MovementBackup [ "" [ 0 DIK_F ] 16 ]
                MovementJump [ "" [ 0 DIK_F ] 01 ]
                """);
            CollectionAssert.AreEqual(new[] { "SuperLeft+F" }, Binds(kb, "MoveForward"));
            CollectionAssert.AreEqual(new[] { "MouseButton4+F" }, Binds(kb, "MoveBackward"));
            CollectionAssert.AreEqual(new[] { "RightShift+F" }, Binds(kb, "Jump"));

            Assert.AreEqual(null, Strike(kb, "F", 0, 1, "Shift").Press, "The left Shift is no metakey here.");
            Assert.AreEqual("Jump", Strike(kb, "F", 10, 1, "RightShift").Press);
            Assert.AreEqual("MoveForward", Strike(kb, "F", 20, 1, "SuperRight").Press);
            Assert.AreEqual("MoveBackward", Strike(kb, "F", 30, 1, "MouseButton4").Press);
            Assert.AreEqual("Windows+F", HudKeyActions.DisplayName("SuperLeft+F"));
        }

        [TestMethod]
        public void Activations_PickTheActionOfAPressTapAndDoubleClick()
        {
            var kb = Load("", """
                MovementForward [ "" [ 0 DIK_F ] ]
                MovementJump [ "" [ 0 DIK_F ] 0 Tap ]
                MovementStop [ "" [ 0 DIK_F ] 0 dblclickdown/NearbyDown ]
                """);
            CollectionAssert.AreEqual(new[] { "F (4)" }, Binds(kb, "Jump"));
            Assert.AreEqual("F", HudKeyActions.DisplayName("F (4)"));

            var tap = InputSettings.DoubleClickSeconds / 4;
            Assert.AreEqual(("MoveForward", null), Strike(kb, "F", 0, InputSettings.DoubleClickSeconds), "Held too long for a tap.");
            Assert.AreEqual(("MoveForward", "Jump"), Strike(kb, "F", 10, tap));
            Assert.AreEqual(("MovementStop", null), Strike(kb, "F", 10 + tap * 2, tap), "The second press is a double click, and its release no tap.");
            Assert.AreEqual(("MoveForward", "Jump"), Strike(kb, "F", 10 + tap * 4, tap), "A third press starts over.");
        }

        [TestMethod]
        public void HeldAction_KeepsTheModifiersOfItsPress()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DAT files not present.");

            var kb = new HudKeyboardState();
            kb.PressKey("A", _ => false, 0, Vector2.Zero);
            Assert.IsTrue(kb.IsActionHeld("TurnLeft", name => name is "A" or "Alt"));
            kb.ForgetKeysDown();
            kb.PressKey("A", name => name == "Alt", 1, Vector2.Zero);
            Assert.IsTrue(kb.IsActionHeld("SidestepLeft", name => name == "A"));
        }

        [TestMethod]
        public void SavedKeymap_KeepsActivationsAndReadsBack()
        {
            var kb = Load("1 [ 0 DIK_LSHIFT ] # the left one", """
                MovementForward [ "" [ 0 DIK_F ] 1 Down/Tap ] # two of them
                MovementJump ( "", { 0 DIK_G } )
                """);
            var path = System.IO.Path.GetTempFileName();
            try
            {
                kb.SaveToKeymapFile(path);
                StringAssert.Contains(System.IO.File.ReadAllText(path), "MovementForward [ \"\" [ 0 DIK_F ] 0x00000001 Down/Tap ]");
                Assert.IsTrue(kb.LoadFromKeymapFile(path));
                CollectionAssert.AreEqual(new[] { "Shift+F (5)" }, Binds(kb, "MoveForward"));
                CollectionAssert.AreEqual(new[] { "G" }, Binds(kb, "Jump"));
            }
            finally
            {
                System.IO.File.Delete(path);
            }
        }

        [TestMethod]
        public void TappedAction_CountsAsHeldOnce()
        {
            var kb = Load("", "MovementJump [ \"\" [ 0 DIK_F ] 0 Tap ]");
            Assert.AreEqual((null, "Jump"), Strike(kb, "F", 0, InputSettings.DoubleClickSeconds / 4));
            Assert.IsFalse(kb.IsActionHeld("Jump", _ => false));
            kb.TapAction("Jump");
            Assert.IsTrue(kb.IsActionHeld("Jump", _ => false));
            kb.EndTaps();
            Assert.IsFalse(kb.IsActionHeld("Jump", _ => false));
        }

        [TestMethod]
        public void ModifierWithoutANameHere_TakesItsNextMetaKey()
        {
            var kb = Load("2 [ 1 DIMOFS_BUTTON5 ] 2 [ 0 DIK_LCONTROL ]", "MovementJump [ \"\" [ 0 DIK_F ] 2 ]");
            CollectionAssert.AreEqual(new[] { "Ctrl+F" }, Binds(kb, "Jump"));
            Assert.AreEqual("Jump", Strike(kb, "F", 0, 1, "Ctrl").Press);
        }

        [TestMethod]
        public void CapturedKey_HasTheModifiersOfTheKeymapBeingEdited()
        {
            var kb = Load("1 [ 0 DIK_RSHIFT ]", "");
            string Capture()
            {
                kb.PressKey("F", name => name == "Shift", 0, Vector2.Zero);
                return kb.BindName("F", kb.ReleaseKey("F", 1).Value);
            }

            kb.RestoreDefaults();
            Assert.AreEqual("F", Capture(), "No cell waits, so the keys still go by the keymap in use.");
            kb.AwaitingEntry = kb.Entries.Find(e => e.ActionKey == "Jump");
            Assert.AreEqual("Shift+F", Capture());
        }

        [TestMethod]
        public void SavedKeymap_KeepsANameWithQuotesAndBackslashes()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DAT files not present.");

            Assert.IsTrue(KeymapText.TryRead(File("", "").Replace("\"Mine\"", "\"My \\\"best\\\" \\\\ keys\""), out var keymap));
            Assert.AreEqual("My \"best\" \\ keys", keymap.Name);
            Assert.IsTrue(KeymapText.TryRead(KeymapText.Write(keymap), out var readBack));
            Assert.AreEqual(keymap.Name, readBack.Name);
        }

        [TestMethod]
        [DataRow("33 [ 0 DIK_LSHIFT ]", "", DisplayName = "metakey number")]
        [DataRow("1 [ 5 DIK_LSHIFT ]", "", DisplayName = "metakey device")]
        [DataRow("", "NoSuchAction [ \"\" [ 0 DIK_F ] ]", DisplayName = "action")]
        [DataRow("", "ToggleInventoryPanel [ \"\" [ 0 DIK_F ] ]", DisplayName = "action of another map")]
        [DataRow("", "MovementForward [ \"\" [ 0 DIK_NONE ] ]", DisplayName = "key")]
        [DataRow("", "MovementForward [ \"\" [ 0 DIK_F ] 0xZ ]", DisplayName = "flags")]
        [DataRow("", "MovementForward [ \"\" [ 0 DIK_F ] 0 Twice ]", DisplayName = "activation")]
        [DataRow("", "MovementForward [ \"\" [ 0 DIK_F ) ]", DisplayName = "bracket")]
        public void KeymapWithABadLine_IsRefused(string metaKeys, string bindings)
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DAT files not present.");

            Assert.IsFalse(KeymapText.TryRead(File(metaKeys, bindings), out _));
            Assert.IsTrue(KeymapText.TryRead(File("", ""), out _));
        }

        [TestMethod]
        public void DefaultKeymap_LeavesOutWhatAnEarlierMapHasBound()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DAT files not present.");

            // the dat gives Alt+1 to 4 to the chat windows and to shortcuts, whose maps conflict; the file retail writes has only the first
            var kb = new HudKeyboardState();
            foreach (var window in Enumerable.Range(1, 4))
                Assert.AreEqual(1, Binds(kb, "ToggleFloatChat" + window).Length);
            foreach (var shortcut in Enumerable.Range(10, 4))
                Assert.AreEqual(0, Binds(kb, "Shortcut" + shortcut).Length);
        }
    }
}
