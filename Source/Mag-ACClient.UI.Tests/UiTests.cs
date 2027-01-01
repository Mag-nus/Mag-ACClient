using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.DatLoader.Entity;
using ACE.DatLoader.FileTypes;
using ACE.Entity.Enum;

namespace Mag_ACClient.UI.Tests
{
    [TestClass]
    public class UiTests
    {
        // the HUD and pregame layouts come from the dats
        [ClassInitialize]
        public static void LoadDats(TestContext _) => RetailDats.TryLoad();

        [AssemblyInitialize]
        public static void AssemblyInitialize(TestContext context) =>
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

        [TestMethod]
        public void UiAnchor_ResolvesFixedFollowCenterAndProportionalEdges()
        {
            // Far-right anchored (leftEdge=2, rightEdge=1): shifts by +480 when width grows 800 -> 1280.
            var farRight = UiAnchor.Resolve(700, 10, 80, 40, leftEdge: 2, topEdge: 1, rightEdge: 1, bottomEdge: 0, 800, 600, 1280, 720);
            Assert.AreEqual(1180, farRight.X);
            Assert.AreEqual(80, farRight.Width);
            Assert.AreEqual(10, farRight.Y);
            Assert.AreEqual(40, farRight.Height);

            // Centered (leftEdge=3, rightEdge=3): stays centered in 1280.
            var centered = UiAnchor.Resolve(300, 20, 200, 30, leftEdge: 3, topEdge: 1, rightEdge: 3, bottomEdge: 0, 800, 600, 1280, 720);
            Assert.AreEqual(540, centered.X);
            Assert.AreEqual(200, centered.Width);

            // Stretch across width (leftEdge=1, rightEdge=1): grows by +480.
            var stretch = UiAnchor.Resolve(10, 10, 780, 20, leftEdge: 1, topEdge: 1, rightEdge: 1, bottomEdge: 0, 800, 600, 1280, 720);
            Assert.AreEqual(10, stretch.X);
            Assert.AreEqual(1260, stretch.Width);
        }

        [TestMethod]
        public void UiFont_HandlesSignedKerningOffsetsAndBackgroundOutline()
        {
            var font = MakeTestFont(fgTex: 0x06000010u, bgTex: 0x06000011u, hBefore: -1, width: 8, height: 10, hAfter: 2, vBefore: 1, border: 1);
            var uiFont = new UiFont(font, 64, 64, 64, 64);

            // Advance = -1 + 8 + 2 = 9 per char -> "AA" = 18 px wide.
            var (w, h) = uiFont.Measure("AA");
            Assert.AreEqual(18, w);
            Assert.AreEqual(12, h);

            var list = new UiDrawList();
            uiFont.EmitText(list, "A", 10, 20, 100, UiColor.White, UiColor.Black, new UiRect(0, 0, 200, 200));
            // 1 background outline quad + 1 foreground quad.
            Assert.AreEqual(2, list.Quads.Count);
            Assert.AreEqual(0x06000011u, list.Quads[0].TextureId);
            Assert.AreEqual(new UiRect(8, 20, 10, 12), list.Quads[0].Dest);
            Assert.AreEqual(0x06000010u, list.Quads[1].TextureId);
            Assert.AreEqual(new UiRect(9, 21, 8, 10), list.Quads[1].Dest);
        }

        [TestMethod]
        public void UiElement_LowerZLevelIsFrontmostForHitTestAndDrawnLast()
        {
            var root = new UiElement { AuthoredWidth = 200, AuthoredHeight = 200 };
            var back = new UiElement { ElementId = 1, AuthoredWidth = 100, AuthoredHeight = 100, ZLevel = 5, BackgroundColor = UiColor.Black };
            var front = new UiElement { ElementId = 2, AuthoredWidth = 100, AuthoredHeight = 100, ZLevel = -1, BackgroundColor = UiColor.White };
            root.AddChild(back);
            root.AddChild(front);
            root.Layout(new UiRect(0, 0, 200, 200), 200, 200);

            Assert.AreSame(front, root.HitTest(50, 50));

            var list = new UiDrawList();
            root.EmitDraws(list, _ => (0, 0), _ => null, new UiRect(0, 0, 200, 200));
            Assert.AreEqual(2, list.Quads.Count);
            // Back (ZLevel 5) drawn first, Front (ZLevel -1) drawn last (on top).
            Assert.AreEqual(UiColor.Black, list.Quads[0].Color);
            Assert.AreEqual(UiColor.White, list.Quads[1].Color);

            // Equal ZLevel siblings: later sibling drawn on top and hit-tested first.
            var siblingA = new UiElement { ElementId = 3, AuthoredWidth = 100, AuthoredHeight = 100, ZLevel = -1 };
            var siblingB = new UiElement { ElementId = 4, AuthoredWidth = 100, AuthoredHeight = 100, ZLevel = -1 };
            root.AddChild(siblingA);
            root.AddChild(siblingB);
            root.Layout(new UiRect(0, 0, 200, 200), 200, 200);
            Assert.AreSame(siblingB, root.HitTest(50, 50));
        }

        [TestMethod]
        public void HudController_ScreenNoticesLetTheMouseThrough()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DAT files not present.");

            var hud = new HudController(loadRetailLayouts: true);
            hud.Layout(800, 600);
            // inside the notice box, clear of the vitals
            Assert.IsNull(hud.RootElement.HitTest(220, 40));
        }

        [TestMethod]
        public void HudController_ButtonPiecesLeaveTheMouseToTheButton()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DAT files not present.");

            var hud = new HudController(loadRetailLayouts: true);
            hud.SelectTab(HudPanelTab.Options);
            hud.ShowPanelsDock = true;
            // the Apply button of the first options page
            var apply = hud.RootElement.FindById(0x100001FCu);
            for (var shown = apply.Parent; shown != null; shown = shown.Parent)
                shown.Visible = true;
            hud.Layout(800, 600);
            Assert.IsFalse(apply.Bounds.IsEmpty);
            Assert.AreEqual(3, apply.Children.Count);
            foreach (var piece in apply.Children)
                Assert.AreSame(apply, apply.HitTest(piece.Bounds.X + piece.Bounds.Width / 2, piece.Bounds.Y + piece.Bounds.Height / 2));
        }

        [TestMethod]
        public void HudController_RoutesChatInputClicksAndSubmits()
        {
            var hud = new HudController(loadRetailLayouts: true);
            hud.Layout(800, 600);

            // Submit chat line via input box.
            string submitted = null;
            hud.ChatSubmitted = s => submitted = s;
            var entry = hud.RootElement.FindById(0x10000016u).Bounds;
            Assert.IsTrue(hud.HandleMouseDown(entry.X + 5, entry.Y + entry.Height / 2));
            hud.HandleMouseUp();
            Assert.IsTrue(hud.ChatFocused);
            foreach (var c in "hello\r")
                Assert.IsTrue(hud.HandleChar(c));
            Assert.AreEqual("hello", submitted);
            Assert.AreEqual(1, hud.ChatLines.Count);
        }

        [TestMethod]
        public void SecureTradeState_EnforcesRetailButtonAndPartnerIndicatorRules()
        {
            var trade = new SecureTradeState();
            Assert.AreEqual(UiElement.StateDisabled, trade.TradeButtonState);
            Assert.AreEqual(UiElement.StateDisabled, trade.PartnerIndicatorState);

            trade.AddSelfItem(new HudItemEntry { ObjectId = 1, Name = "Sword" });
            Assert.AreEqual(UiElement.StateNormal, trade.TradeButtonState);

            trade.SelfAccepted = true;
            trade.PartnerAccepted = true;
            Assert.AreEqual(UiElement.StateSelected, trade.TradeButtonState);
            Assert.AreEqual(UiElement.StateSelected, trade.PartnerIndicatorState);

            // Adding a partner item resets both accept states as retail gmSecureTradeUI does.
            trade.AddPartnerItem(new HudItemEntry { ObjectId = 2, Name = "Pyreal" });
            Assert.AreEqual(UiElement.StateNormal, trade.TradeButtonState);
            Assert.AreEqual(UiElement.StateDisabled, trade.PartnerIndicatorState);
        }

        [TestMethod]
        public void PregameController_SortsCharactersAndComputesRowHeight()
        {
            var retail = new PregameController(PregameScreenMode.CharacterSelect, loadRetailLayouts: true);
            retail.SetCharacters(new[]
            {
                new CharacterSlotInfo(2, "Zed", 0),
                new CharacterSlotInfo(1, "Alaric", 1)
            }, allowedSlots: 11);

            Assert.AreEqual("Alaric", retail.SortedCharacters[0].Name);
            Assert.AreEqual(1, retail.SortedCharacters[0].WireSlot);
            Assert.AreEqual(29, PregameController.ComputeCharRowHeight(320, 11, 2));
            Assert.AreEqual(16, PregameController.ComputeCharRowHeight(320, 30, 2));
        }

        [TestMethod]
        public void UiElement_APressedStatesSoundPlaysWhenItsMediaReachTheStep()
        {
            var desc = new ACE.DatLoader.Entity.ElementDesc { ElementId = 1u, Type = 1u };
            desc.States[UiElement.StateNormal] = new ACE.DatLoader.Entity.StateDesc();
            var pressed = desc.States[UiElement.StatePressed] = new ACE.DatLoader.Entity.StateDesc();
            pressed.Media.Add(new ACE.DatLoader.Entity.MediaDesc { Type = MediaType.Pause, MinDuration = 0.1f, MaxDuration = 0.1f });
            pressed.Media.Add(new ACE.DatLoader.Entity.MediaDesc { Type = MediaType.Sound, File = 0x0A000001u });

            var root = new UiElement();
            var button = UiElement.FromElementDesc(desc);
            root.AddChild(button);
            var label = new UiElement { ElementId = 2 };
            button.AddChild(label);
            var sounds = new List<uint>();
            root.MediaSound = (file, _) => sounds.Add(file);
            button.SetState(UiElement.StateNormal);
            root.UpdateAnimations(0.01);

            Assert.AreSame(button, label.FindPressable());
            button.ShowPressed();
            Assert.AreEqual(0, sounds.Count, "the step before the sound is a pause");
            root.UpdateAnimations(0.2);
            CollectionAssert.AreEqual(new[] { 0x0A000001u }, sounds);

            button.ReleasePressed();
            Assert.AreEqual(UiElement.StateNormal, button.StateId);

            button.Enabled = false;
            Assert.IsNull(label.FindPressable());
        }

        [TestMethod]
        public void UiElement_IncorporateReanchorsUntouchedBaseChildrenAndMapsMarginsAndOutline()
        {
            var baseFrame = new ACE.DatLoader.Entity.ElementDesc
            {
                ElementId = 0x100002B0u,
                Type = 3u,
                UiIncorporationFlags = IncorporationFlags.X | IncorporationFlags.Y | IncorporationFlags.Width | IncorporationFlags.Height,
                Width = 78u,
                Height = 79u
            };
            baseFrame.Children[1u] = new ACE.DatLoader.Entity.ElementDesc
            {
                ElementId = 1u,
                Type = 3u,
                UiIncorporationFlags = IncorporationFlags.X | IncorporationFlags.Y | IncorporationFlags.Width | IncorporationFlags.Height,
                X = 0u,
                Y = 74u,
                Width = 78u,
                Height = 5u,
                LeftEdge = 1u,
                TopEdge = 2u,
                RightEdge = 1u,
                BottomEdge = 1u
            };

            var layout = new LayoutDesc();
            layout.Elements[baseFrame.ElementId] = baseFrame;

            var derived = new ACE.DatLoader.Entity.ElementDesc
            {
                ElementId = 0x1000039Cu,
                BaseElement = baseFrame.ElementId,
                UiIncorporationFlags = IncorporationFlags.X | IncorporationFlags.Y | IncorporationFlags.Width | IncorporationFlags.Height,
                X = 37u,
                Y = 205u,
                Width = 170u,
                Height = 334u
            };
            derived.Properties[0x23u] = new ACE.DatLoader.Entity.BaseProperty { Id = 0x23u, ValueInt = 2 }; // Left
            derived.Properties[0x24u] = new ACE.DatLoader.Entity.BaseProperty { Id = 0x24u, ValueInt = 4 }; // Right
            derived.Properties[0x25u] = new ACE.DatLoader.Entity.BaseProperty { Id = 0x25u, ValueInt = 6 }; // Top
            derived.Properties[0x26u] = new ACE.DatLoader.Entity.BaseProperty { Id = 0x26u, ValueInt = 8 }; // Bottom
            derived.Properties[0x3Bu] = new ACE.DatLoader.Entity.BaseProperty { Id = 0x3Bu, ValueBool = true };
            derived.States[UiElement.StateNormal] = new ACE.DatLoader.Entity.StateDesc();
            derived.States[UiElement.StateNormal].Properties[0x3Bu] = new ACE.DatLoader.Entity.BaseProperty { Id = 0x3Bu, ValueBool = false };

            var el = UiElement.FromElementDesc(derived, layout);
            var bottomBorder = el.FindById(1u);
            Assert.IsNotNull(bottomBorder);
            Assert.AreEqual(170, bottomBorder.AuthoredWidth);
            Assert.AreEqual(329, bottomBorder.AuthoredY);
            Assert.AreEqual(2, el.MarginLeft);
            Assert.AreEqual(4, el.MarginRight);
            Assert.AreEqual(6, el.MarginTop);
            Assert.AreEqual(8, el.MarginBottom);
            Assert.IsFalse(el.TextOutlineEnabled);
            Assert.IsTrue(el.Visible, "Active state 0x3B=false must unhide an element hidden at base level.");

            derived.DefaultState = UiElement.StateNormal;
            Assert.IsFalse(UiElement.FromElementDesc(derived, layout).Visible, "The base goes ahead of a default state until the state changes.");
        }

        private static StateDesc StateWith(uint stateId, params BaseProperty[] properties)
        {
            var state = new StateDesc { StateId = stateId };
            foreach (var property in properties)
                state.Properties[property.Id] = property;
            return state;
        }

        [TestMethod]
        public void UiElement_SetState_SetsOnlyWhatDiffersBetweenTheStates()
        {
            var hidden = new BaseProperty { Id = 0x3Bu, PropertyType = BasePropertyType.Bool, ValueBool = true };
            var margin = new BaseProperty { Id = 0x23u, PropertyType = BasePropertyType.Integer, ValueInt = 5 };
            var tooltipBox = new BaseProperty { Id = 0x47u, PropertyType = BasePropertyType.Enum, ValueEnum = 0x10000395u };
            var tooltipsOff = new BaseProperty { Id = 0x4Bu, PropertyType = BasePropertyType.Bool };
            var gold = new BaseProperty { Id = 0x1Bu, PropertyType = BasePropertyType.Color, ValueColor = 0xFFDAA755u };
            var text = new BaseProperty { Id = 0x17u, PropertyType = BasePropertyType.StringInfo, ValueString = new StringInfo { m_Override = 1 } };
            var bottomEdge = new BaseProperty { Id = 0x2Au, PropertyType = BasePropertyType.Bool, ValueBool = true };
            var topEdge = new BaseProperty { Id = 0x2Du, PropertyType = BasePropertyType.Bool, ValueBool = true };

            var desc = new ElementDesc { ElementId = 1, Width = 40, Height = 20 };
            desc.Properties[0x2Au] = bottomEdge;
            desc.States[0x10000001u] = StateWith(0x10000001u, hidden, margin, tooltipBox, tooltipsOff, gold, text, topEdge);
            desc.States[0x10000002u] = StateWith(0x10000002u, hidden, margin);
            var element = UiElement.FromElementDesc(desc);

            element.SetState(0x10000001u);
            Assert.IsFalse(element.Visible);
            Assert.AreEqual(5, element.MarginLeft);
            Assert.AreEqual(0x10000395u, element.TooltipRootId);
            Assert.AreEqual(UiElement.ResizeEdgeBottom | UiElement.ResizeEdgeTop, element.ResizeEdges);
            element.Text = "set by the game";
            element.Visible = true;

            element.SetState(0x10000002u);
            Assert.IsTrue(element.Visible, "Both states say the same, so what the game set stays.");
            Assert.AreEqual(5, element.MarginLeft);
            Assert.AreEqual(0u, element.TooltipRootId);
            Assert.AreEqual(UiElement.ResizeEdgeBottom, element.ResizeEdges);
            Assert.IsTrue(string.IsNullOrEmpty(element.Text), "The text went with the state that gave one.");
            Assert.AreEqual(new UiColor(0xDA, 0xA7, 0x55), element.TextColor, "A colour no longer given stays.");
            Assert.IsFalse(element.TooltipEnabled, "Without a default in the dats a switch is off.");

            element.SetState(0u);
            Assert.AreEqual(0, element.MarginLeft);
            element.TooltipText = "the game's own";
            element.FillFraction = 0.25f;
            element.SetState(0x10000001u);
            Assert.AreEqual("the game's own", element.TooltipText);
            Assert.AreEqual(0.25f, element.FillFraction);
        }

        [TestMethod]
        public void UiElement_Media_MasksCursorsAndDrawModesFollowTheirSteps()
        {
            var desc = new ElementDesc { ElementId = 1, Width = 40, Height = 20 };
            var shown = desc.States[0x10000001u] = new StateDesc { StateId = 0x10000001u };
            shown.Media.Add(new MediaDesc { Type = MediaType.Alpha, File = 0x06000002u });
            shown.Media.Add(new MediaDesc { Type = MediaType.Cursor, File = 0x06000003u });
            shown.Media.Add(new MediaDesc { Type = MediaType.Image, File = 0x06000001u, DrawMode = 4 });
            var cleared = desc.States[0x10000002u] = new StateDesc { StateId = 0x10000002u };
            cleared.Media.Add(new MediaDesc { Type = MediaType.Pause, MinDuration = 1f, MaxDuration = 1f });
            cleared.Media.Add(new MediaDesc { Type = MediaType.Alpha });
            cleared.Media.Add(new MediaDesc { Type = MediaType.Cursor });
            var element = UiElement.FromElementDesc(desc);

            element.SetState(0x10000001u);
            Assert.AreEqual(0x06000002u, element.AlphaMaskTextureId);
            Assert.AreEqual(0x06000003u, element.CursorMedia.File);
            Assert.AreEqual(1u, element.ImageDrawMode, "Any mode but 2 and 3 is opaque.");

            element.SetState(0x10000002u);
            element.UpdateAnimations(0.5);
            Assert.AreEqual(0x06000002u, element.AlphaMaskTextureId);
            element.UpdateAnimations(1.0);
            Assert.AreEqual(0u, element.AlphaMaskTextureId);
            Assert.IsNull(element.CursorMedia);
        }

        [TestMethod]
        public void UiElement_MeterPreservesTroughAtZeroFillAndClipsBottomUp()
        {
            var meter = new UiElement
            {
                ElementId = 0x100001D9u,
                AuthoredWidth = 11,
                AuthoredHeight = 60,
                ImageTextureId = 0x0600121Du,
                FillDirection = UiElement.MeterDirectionBottom,
                FillFraction = 0f
            };
            meter.AddChild(new UiElement
            {
                ElementId = 2u,
                AuthoredWidth = 11,
                AuthoredHeight = 60,
                ImageTextureId = 0x0600121Cu
            });

            meter.Layout(new UiRect(0, 0, 100, 100), 100, 100);
            var list = new UiDrawList();
            meter.EmitDraws(list, _ => (11, 60), _ => null, new UiRect(0, 0, 100, 100));
            Assert.AreEqual(1, list.Quads.Count, "Empty meter draws its depleted background trough without the fill child.");
            Assert.AreEqual(0x0600121Du, list.Quads[0].TextureId);

            meter.FillFraction = 0.25f;
            list.Clear();
            meter.EmitDraws(list, _ => (11, 60), _ => null, new UiRect(0, 0, 100, 100));
            Assert.AreEqual(2, list.Quads.Count);
            Assert.AreEqual(45, list.Quads[1].Clip.Y);
            Assert.AreEqual(15, list.Quads[1].Clip.Height);
        }

        [TestMethod]
        public void HudController_SwitchesAllDockTabsCleanly()
        {
            var hud = new HudController(loadRetailLayouts: true);
            foreach (var tab in new[] { HudPanelTab.Inventory, HudPanelTab.Paperdoll, HudPanelTab.Spellbook, HudPanelTab.Journal, HudPanelTab.Map, HudPanelTab.Options, HudPanelTab.Social })
            {
                hud.SelectTab(tab);
                Assert.AreEqual(tab, hud.ActiveTab);
            }
        }

        [TestMethod]
        public void HudController_ClearsChatFocusOnEnterSubmit()
        {
            var hud = new HudController(loadRetailLayouts: true);
            string submitted = null;
            hud.ChatSubmitted = s => submitted = s;
            hud.ChatFocused = true;
            hud.HandleChar('h');
            hud.HandleChar('i');
            hud.HandleChar('\r');
            Assert.AreEqual("hi", submitted);
            Assert.IsFalse(hud.ChatFocused, "Submitting chat with Enter must clear ChatFocused so movement keys resume.");
        }

        [TestMethod]
        public void UiFont_TwoPassOutlinesEmitAllBackgroundsBeforeForegrounds()
        {
            var font = new UiFont(MakeTestFont(fgTex: 0x06000001u, bgTex: 0x06000002u, hBefore: 0, width: 6, height: 10, hAfter: 1, vBefore: 0, border: 2), 64, 64, 64, 64);
            var list = new UiDrawList();
            font.EmitText(list, "AAA", 10, 10, 100, UiColor.White, UiColor.Black, new UiRect(0, 0, 200, 100));

            Assert.AreEqual(6, list.Quads.Count);
            Assert.AreEqual(0x06000002u, list.Quads[0].TextureId);
            Assert.AreEqual(0x06000002u, list.Quads[1].TextureId);
            Assert.AreEqual(0x06000002u, list.Quads[2].TextureId);
            Assert.AreEqual(0x06000001u, list.Quads[3].TextureId);
            Assert.AreEqual(0x06000001u, list.Quads[4].TextureId);
            Assert.AreEqual(0x06000001u, list.Quads[5].TextureId);
        }

        [TestMethod]
        public void UiElement_TextClipsToFullBoundsNotMarginsAndMatchesRetailVerticalJustification()
        {
            var font = new UiFont(MakeTestFont(fgTex: 0x06000001u, bgTex: 0u, hBefore: 0, width: 6, height: 12, hAfter: 0, vBefore: 0, border: 0), 64, 64);
            var el = new UiElement
            {
                Type = 12u,
                AuthoredX = 10,
                AuthoredY = 20,
                AuthoredWidth = 100,
                AuthoredHeight = 54,
                MarginLeft = 60,
                MarginTop = 7,
                VerticalJustification = 1u,
                Text = "A"
            };
            el.Layout(new UiRect(0, 0, 800, 600), 800, 600);

            var list = new UiDrawList();
            el.EmitDraws(list, _ => (0, 0), _ => font, new UiRect(0, 0, 800, 600));

            Assert.AreEqual(1, list.Quads.Count);
            // Clip rect is full Bounds (10,20,100x54), never inset by margins.
            Assert.AreEqual(new UiRect(10, 20, 100, 54), list.Quads[0].Clip);
            // Retail CalcJustification passes scrollableH = lineH + margT + margB (12 + 7 = 19) against availH = 54 - 7 = 47:
            // y = 20 + 7 + ((47 >> 1) - (19 >> 1)) = 27 + (23 - 9) = 41.
            Assert.AreEqual(41, list.Quads[0].Dest.Y);
        }

        [TestMethod]
        public void UiElement_SyncScrollbar_PreservesFixedSingleSpriteHeight()
        {
            var sb = new UiElement { Type = 11u, AuthoredWidth = 37, AuthoredHeight = 420 };
            var up = new UiElement { ElementId = 0x10000071u, AuthoredY = 0, AuthoredWidth = 37, AuthoredHeight = 17 };
            var down = new UiElement { ElementId = 0x10000072u, AuthoredY = 403, AuthoredWidth = 37, AuthoredHeight = 17 };
            var thumb = new UiElement { ElementId = 1u, AuthoredY = 17, AuthoredWidth = 37, AuthoredHeight = 39 };
            sb.AddChild(up);
            sb.AddChild(down);
            sb.AddChild(thumb);
            sb.Layout(new UiRect(0, 0, 800, 600), 800, 600);

            var scroll = new ScrollState();
            scroll.Measure(420, 20, 400);
            sb.SyncScrollbar(scroll);
            Assert.AreEqual(39, thumb.AuthoredHeight);
        }

        [TestMethod]
        public void UiElement_DrawChildren_ClipsToParentBounds()
        {
            var parent = new UiElement { AuthoredX = 10, AuthoredY = 10, AuthoredWidth = 100, AuthoredHeight = 50 };
            var child = new UiElement { AuthoredX = 0, AuthoredY = 46, AuthoredWidth = 100, AuthoredHeight = 7, BackgroundColor = UiColor.White };
            parent.AddChild(child);
            parent.Layout(new UiRect(0, 0, 800, 600), 800, 600);

            var list = new UiDrawList();
            parent.EmitDraws(list, _ => (0, 0), _ => null, new UiRect(0, 0, 800, 600));

            Assert.AreEqual(1, list.Quads.Count);
            Assert.AreEqual(new UiRect(10, 56, 100, 4), list.Quads[0].Clip);
        }

        [TestMethod]
        public void UiElement_BlitMode_MapsDrawMode1Opaque2ThreeAlpha3FourAlpha()
        {
            var el1 = new UiElement { AuthoredWidth = 40, AuthoredHeight = 20, ImageTextureId = 0x06000001u, ImageDrawMode = 1u, Alpha = 0.5f };
            var el2 = new UiElement { AuthoredWidth = 40, AuthoredHeight = 20, ImageTextureId = 0x06000001u, ImageDrawMode = 2u, Alpha = 0.5f };
            var el3 = new UiElement { AuthoredWidth = 40, AuthoredHeight = 20, ImageTextureId = 0x06000001u, ImageDrawMode = 3u, Alpha = 0.5f };
            var el0 = new UiElement { AuthoredWidth = 40, AuthoredHeight = 20, ImageTextureId = 0x06000001u, ImageDrawMode = 0u, Alpha = 0.5f };
            var clip = new UiRect(0, 0, 800, 600);
            foreach (var e in new[] { el1, el2, el3, el0 })
                e.Layout(clip, 800, 600);

            var list = new UiDrawList();
            el1.EmitDraws(list, _ => (40, 20), _ => null, clip);
            el2.EmitDraws(list, _ => (40, 20), _ => null, clip);
            el3.EmitDraws(list, _ => (40, 20), _ => null, clip);
            el0.EmitDraws(list, _ => (40, 20), _ => null, clip);

            Assert.AreEqual(4, list.Quads.Count);
            Assert.AreEqual((byte)0, list.Quads[0].BlitMode);
            Assert.AreEqual((byte)255, list.Quads[0].Color.A);
            Assert.AreEqual((byte)1, list.Quads[1].BlitMode);
            Assert.AreEqual((byte)128, list.Quads[1].Color.A);
            Assert.AreEqual((byte)2, list.Quads[2].BlitMode);
            Assert.AreEqual((byte)2, list.Quads[3].BlitMode);
        }

        [TestMethod]
        public void UiFont_NonA8SurfacesRenderUntintedWhite()
        {
            var font = new UiFont(MakeTestFont(fgTex: 0x06000001u, bgTex: 0x06000002u, hBefore: 0, width: 6, height: 10, hAfter: 1, vBefore: 0, border: 1), 64, 64, 64, 64, fgIsA8: false, bgIsA8: false);
            var list = new UiDrawList();
            font.EmitText(list, "A", 0, 0, 100, new UiColor(200, 100, 50, 255), new UiColor(10, 20, 30, 255), new UiRect(0, 0, 100, 100));

            Assert.AreEqual(2, list.Quads.Count);
            Assert.AreEqual(UiColor.White, list.Quads[0].Color);
            Assert.AreEqual(UiColor.White, list.Quads[1].Color);
        }

        [TestMethod]
        public void UiElement_TextTruncationAndAutoTooltipOnOverflow()
        {
            var font = new UiFont(MakeMultiCharTestFont("AB.", width: 10, height: 12), 64, 64);
            var el = new UiElement
            {
                Type = 12u,
                AuthoredWidth = 55,
                AuthoredHeight = 16,
                TextOneLine = true,
                TruncateString = "...",
                AutoTooltipOnTruncate = true,
                Text = "AABBAAAB"
            };
            var clip = new UiRect(0, 0, 200, 200);
            el.Layout(clip, 200, 200);

            var list = new UiDrawList();
            el.EmitDraws(list, _ => (0, 0), _ => font, clip);

            // Budget = 55 - 30 ("...") = 25 -> fits 2 chars ("AA") + 3 dots = 5 quads.
            Assert.AreEqual(5, list.Quads.Count);
            Assert.AreEqual("AABBAAAB", el.AutoTooltipText);
            Assert.AreEqual("AABBAAAB", el.EffectiveTooltipText);

            // Editable/Selectable disables retail truncation and auto-tooltip.
            el.TextEditable = true;
            list.Clear();
            el.EmitDraws(list, _ => (0, 0), _ => font, clip);
            Assert.AreEqual(8, list.Quads.Count);
            Assert.IsNull(el.AutoTooltipText);
        }

        [TestMethod]
        public void UiElement_SetState_RunsTheStatesMediaAsSteps()
        {
            var desc = new ElementDesc { ElementId = 1, Width = 40, Height = 20 };
            var blink = desc.States[UiElement.StateNormal] = new StateDesc { StateId = UiElement.StateNormal };
            blink.Media.Add(new MediaDesc { Type = MediaType.Image, File = 0x06000001u });
            blink.Media.Add(new MediaDesc { Type = MediaType.Pause, MinDuration = 0.5f, MaxDuration = 0.5f });
            blink.Media.Add(new MediaDesc { Type = MediaType.Image, File = 0x06000002u });
            blink.Media.Add(new MediaDesc { Type = MediaType.Pause, MinDuration = 0.5f, MaxDuration = 0.5f });
            blink.Media.Add(new MediaDesc { Type = MediaType.State, StateId = UiElement.StateSelected, Probability = 1f });
            var loop = desc.States[UiElement.StateSelected] = new StateDesc { StateId = UiElement.StateSelected };
            loop.Media.Add(new MediaDesc { Type = MediaType.Animation, Duration = 1f, Frames = new List<uint> { 0x06000003u, 0x06000004u } });
            loop.Media.Add(new MediaDesc { Type = MediaType.Jump, Probability = 1f });

            var element = UiElement.FromElementDesc(desc);
            Assert.AreEqual(0x06000001u, element.ImageTextureId);
            element.UpdateAnimations(0.4);
            Assert.AreEqual(0x06000001u, element.ImageTextureId);
            element.UpdateAnimations(0.2);
            Assert.AreEqual(0x06000002u, element.ImageTextureId);
            element.UpdateAnimations(0.5);
            Assert.AreEqual(UiElement.StateSelected, element.StateId);
            Assert.AreEqual(0x06000003u, element.ImageTextureId);
            element.UpdateAnimations(0.7);
            Assert.AreEqual(0x06000004u, element.ImageTextureId);
            element.UpdateAnimations(0.4);
            Assert.AreEqual(0x06000003u, element.ImageTextureId);
        }

        [TestMethod]
        public void UiElement_Media_RunsHidden_AndItsMessageWaitsForTheFirstFrame()
        {
            var desc = new ElementDesc { ElementId = 1, Width = 40, Height = 20 };
            var state = desc.States[UiElement.StateNormal] = new StateDesc { StateId = UiElement.StateNormal };
            state.Media.Add(new MediaDesc { Type = MediaType.Message, MessageId = 0x42u, Probability = 1f });
            state.Media.Add(new MediaDesc { Type = MediaType.Pause, MinDuration = 0.2f, MaxDuration = 0.4f });
            state.Media.Add(new MediaDesc { Type = MediaType.Jump, Probability = 0f });
            state.Media.Add(new MediaDesc { Type = MediaType.Image, File = 0x06000001u });

            var element = UiElement.FromElementDesc(desc);
            var messages = new List<uint>();
            element.MediaMessage = (_, message) => messages.Add(message);
            element.Visible = false;
            Assert.AreEqual(0, messages.Count);

            element.UpdateAnimations(0.1);
            CollectionAssert.AreEqual(new[] { 0x42u }, messages);
            element.UpdateAnimations(0.05);
            Assert.AreEqual(0u, element.ImageTextureId, "The pause lasts at least its minimum.");
            element.UpdateAnimations(0.4);
            element.UpdateAnimations(0.4);
            Assert.AreEqual(0x06000001u, element.ImageTextureId, "A jump whose roll fails is passed over.");
        }

        [TestMethod]
        public void UiElement_Media_FadesTheSurfaceAndPlaysSounds()
        {
            var desc = new ElementDesc { ElementId = 3, Width = 40, Height = 20 };
            var state = desc.States[UiElement.StateNormal] = new StateDesc { StateId = UiElement.StateNormal };
            state.Media.Add(new MediaDesc { Type = MediaType.Sound, File = 0x0A000001u });
            state.Media.Add(new MediaDesc { Type = MediaType.Fade, Duration = 1f, StartAlpha = 0f, EndAlpha = 1f });

            var root = new UiElement { ElementId = 1 };
            var window = new UiElement { ElementId = 2, OwnsSurface = true };
            var element = UiElement.FromElementDesc(desc);
            root.AddChild(window);
            window.AddChild(element);
            var sounds = new List<uint>();
            root.MediaSound = (file, _) => sounds.Add(file);
            Assert.IsFalse(element.OwnsSurface);

            root.UpdateAnimations(0.1);
            root.UpdateAnimations(0.5);
            CollectionAssert.AreEqual(new[] { 0x0A000001u }, sounds);
            Assert.AreEqual(0.6f, window.SurfaceOpacity, 0.001f);
            Assert.AreEqual(1f, element.Alpha);
        }

        [TestMethod]
        public void PregameController_Epilogue_EndsOnItsLayoutsMessageOrAKey()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DAT files not present.");

            var done = 0;
            var epilogue = new PregameController(PregameScreenMode.Epilogue, loadRetailLayouts: true) { EpilogueDone = () => done++ };
            Assert.IsTrue(epilogue.RetailLayoutsLoaded);
            Assert.AreEqual(0, done);
            epilogue.Update(0.1);
            Assert.AreEqual(1, done, "The stock layout's only media sends the message that ends it.");
            epilogue.Update(0.1);
            Assert.AreEqual(1, done);
            Assert.IsTrue(epilogue.HandleKeyPress());
            Assert.AreEqual(2, done);
        }

        [TestMethod]
        public void UiElement_ResizeAuthored_RepeatedResizesDontDrift()
        {
            var panel = new UiElement { AuthoredWidth = 101, AuthoredHeight = 101 };
            var child = new UiElement { AuthoredX = 33, AuthoredY = 33, AuthoredWidth = 35, AuthoredHeight = 35, LeftEdge = 4, TopEdge = 3, RightEdge = 4, BottomEdge = 3 };
            panel.AddChild(child);
            for (var size = 102; size < 160; size++)
                panel.ResizeAuthored(size, size);
            panel.ResizeAuthored(101, 101);
            var once = (child.AuthoredX, child.AuthoredY, child.AuthoredWidth, child.AuthoredHeight);

            panel.ResizeAuthored(300, 300);
            for (var size = 299; size >= 101; size -= 3)
                panel.ResizeAuthored(size, size);
            panel.ResizeAuthored(101, 101);
            Assert.AreEqual(once, (child.AuthoredX, child.AuthoredY, child.AuthoredWidth, child.AuthoredHeight));
            Assert.AreEqual(33, child.AuthoredX);
            Assert.AreEqual(35, child.AuthoredWidth);
        }

        [TestMethod]
        public void UiElement_SetState_KeepsTheImageUnlessTheNewStateHasOne()
        {
            var desc = new ElementDesc { ElementId = 1, Width = 40, Height = 20 };
            desc.States[UiElement.StateNormal] = new StateDesc { StateId = UiElement.StateNormal };
            desc.States[UiElement.StatePressed] = new StateDesc { StateId = UiElement.StatePressed };
            desc.States[UiElement.StatePressed].Media.Add(new MediaDesc { Type = MediaType.Image, File = 0x06000001u });
            desc.States[UiElement.StateDisabled] = new StateDesc { StateId = UiElement.StateDisabled };
            desc.States[UiElement.StateDisabled].Media.Add(new MediaDesc { Type = MediaType.Image });

            var element = UiElement.FromElementDesc(desc);
            element.SetState(UiElement.StatePressed);
            element.SetState(UiElement.StateNormal);
            Assert.AreEqual(0x06000001u, element.ImageTextureId);
            element.SetState(UiElement.StateDisabled);
            Assert.AreEqual(0u, element.ImageTextureId);
        }

        [TestMethod]
        public void UiElement_ResizeAuthored_EnforcesMinMaxClampsMaxBeforeMin()
        {
            var el = new UiElement { AuthoredWidth = 100, AuthoredHeight = 100, MinWidth = 50, MaxWidth = 200, MinHeight = 40, MaxHeight = 150 };
            el.ResizeAuthored(300, 20);
            Assert.AreEqual(200, el.AuthoredWidth);
            Assert.AreEqual(40, el.AuthoredHeight);

            el.ResizeAuthored(10, 500);
            Assert.AreEqual(50, el.AuthoredWidth);
            Assert.AreEqual(150, el.AuthoredHeight);
        }

        [TestMethod]
        public void UiElement_Meter_TimeLerpUsesDurationSecondsAndAnimateFlag()
        {
            var el = new UiElement { FillFraction = 0f, MeterAnimate = true, MeterAnimDuration = 2f };
            el.SetMeterTarget(1f);
            el.UpdateAnimations(0.5);
            Assert.AreEqual(0.25f, el.FillFraction, 0.001f);
            el.UpdateAnimations(1.5);
            Assert.AreEqual(1f, el.FillFraction, 0.001f);

            el.MeterAnimate = false;
            el.SetMeterTarget(0.2f);
            Assert.AreEqual(0.2f, el.FillFraction, 0.001f);
        }

        [TestMethod]
        public void UiFont_SelectionHighlightEmitsPostDrawInvertQuad()
        {
            var font = new UiFont(MakeMultiCharTestFont("[A]", width: 8, height: 12), 64, 64);
            var list = new UiDrawList();
            font.EmitText(list, "[A]", 10, 5, 100, UiColor.White, null, new UiRect(0, 0, 200, 100), selectionStart: 0, selectionEnd: 3);

            // 3 normal white glyph quads followed by 1 post-draw BlitMode=3 hardware RGB-invert selection quad spanning 24x12.
            Assert.AreEqual(4, list.Quads.Count);
            Assert.AreEqual(UiColor.White, list.Quads[0].Color);
            Assert.AreEqual(UiColor.White, list.Quads[1].Color);
            Assert.AreEqual(UiColor.White, list.Quads[2].Color);
            Assert.AreEqual(0u, list.Quads[3].TextureId);
            Assert.AreEqual((byte)3, list.Quads[3].BlitMode);
            Assert.AreEqual(new UiRect(10, 5, 24, 12), list.Quads[3].Dest);
        }

        [TestMethod]
        public void UiFont_LineBreakRespectsRetailNoStartAndNoEndRules()
        {
            var font = new UiFont(MakeMultiCharTestFont("AB!(\u3042 ", width: 10, height: 12), 64, 64);
            // "A A !B" in width 40: space before '!' is not breakable because '!' is NoStart, so line wraps at first space (index 2 -> "A !B").
            var linesNoStart = font.ComputeLineMetrics("A A !B", maxWidth: 40, oneLine: false);
            Assert.AreEqual(2, linesNoStart.Count);
            Assert.AreEqual(0, linesNoStart[0].StartIndex);
            Assert.AreEqual(2, linesNoStart[1].StartIndex);

            // "A\u3042(\u3042" in width 30: '(' is NoEnd so break cannot happen after '(', must keep "(\u3042" together on line 2 (index 2).
            var linesNoEnd = font.ComputeLineMetrics("A\u3042(\u3042", maxWidth: 30, oneLine: false);
            Assert.AreEqual(2, linesNoEnd.Count);
            Assert.AreEqual(0, linesNoEnd[0].StartIndex);
            Assert.AreEqual(2, linesNoEnd[1].StartIndex);
        }

        private static Font MakeMultiCharTestFont(string chars, byte width, byte height)
        {
            using var ms = new MemoryStream();
            using (var w = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true))
            {
                w.Write(0x40000002u); // Id
                w.Write((uint)height); // MaxCharHeight
                w.Write((uint)width);  // MaxCharWidth
                w.Write((uint)chars.Length);
                for (var i = 0; i < chars.Length; i++)
                {
                    w.Write((ushort)chars[i]);
                    w.Write((ushort)(i * width));
                    w.Write((ushort)0);
                    w.Write(width);
                    w.Write(height);
                    w.Write((byte)0);
                    w.Write((byte)0);
                    w.Write((byte)0);
                }
                w.Write(0u); // NumHorizontalBorderPixels
                w.Write(0u); // NumVerticalBorderPixels
                w.Write((uint)height);
                w.Write(0x06000001u);
                w.Write(0u);
            }
            ms.Position = 0;
            using var r = new BinaryReader(ms);
            var font = new Font();
            font.Unpack(r);
            return font;
        }

        private static Font MakeTestFont(uint fgTex, uint bgTex, sbyte hBefore, byte width, byte height, sbyte hAfter, sbyte vBefore, uint border)
        {
            using var ms = new MemoryStream();
            using (var w = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true))
            {
                w.Write(0x40000001u); // Id
                w.Write(12u);         // MaxCharHeight
                w.Write(10u);         // MaxCharWidth
                w.Write(1u);          // NumCharacters
                w.Write((ushort)'A'); // Unicode
                w.Write((ushort)4);   // OffsetX
                w.Write((ushort)4);   // OffsetY
                w.Write(width);
                w.Write(height);
                w.Write(unchecked((byte)hBefore));
                w.Write(unchecked((byte)hAfter));
                w.Write(unchecked((byte)vBefore));
                w.Write(border);      // NumHorizontalBorderPixels
                w.Write(border);      // NumVerticalBorderPixels
                w.Write(10u);         // BaselineOffset
                w.Write(fgTex);
                w.Write(bgTex);
            }
            ms.Position = 0;
            using var r = new BinaryReader(ms);
            var font = new Font();
            font.Unpack(r);
            return font;
        }

        [TestMethod]
        public void WhiteBoxUiEngine_AlphaZeroPreservesChildrenBlocksClicksButtonDragOffAndMeterMoveFill()
        {
            // Alpha == 0 hides parent's own image/bg only, NOT its children (UIRegion::DrawHere).
            var parent = new UiElement
            {
                ElementId = 1,
                AuthoredWidth = 100,
                AuthoredHeight = 40,
                Alpha = 0f,
                BackgroundColor = new UiColor(255, 0, 0, 255)
            };
            var child = new UiElement
            {
                ElementId = 2,
                AuthoredWidth = 50,
                AuthoredHeight = 20,
                BackgroundColor = new UiColor(0, 255, 0, 255)
            };
            parent.AddChild(child);
            parent.Layout(new UiRect(0, 0, 100, 40), 100, 40);
            var dl = new UiDrawList();
            parent.EmitDraws(dl, _ => (16, 16), _ => null, new UiRect(0, 0, 100, 40));
            Assert.AreEqual(1, dl.Quads.Count, "Child must still draw when parent Alpha == 0.");
            Assert.AreEqual(255, dl.Quads[0].Color.G);

            // BlocksClicks absorbs HitTest even when MouseVisible == false.
            var blocker = new UiElement
            {
                ElementId = 3,
                AuthoredWidth = 100,
                AuthoredHeight = 40,
                MouseVisible = false,
                BlocksClicks = true
            };
            blocker.Layout(new UiRect(0, 0, 100, 40), 100, 40);
            Assert.AreSame(blocker, blocker.HitTest(20, 20));

            // Button pressed + dragged off transitions to Hover (2), NOT Pressed (3).
            var btn = new UiElement { ElementId = 4 };
            btn.StateImages[UiElement.StateNormal] = 10;
            btn.StateImages[UiElement.StateHover] = 11;
            btn.StateImages[UiElement.StatePressed] = 12;
            // Register state visuals via SetState fallback test using real DAT-like states:
            var desc = new ElementDesc { ElementId = 4, Width = 40, Height = 20 };
            desc.States[UiElement.StateNormal] = new StateDesc { StateId = UiElement.StateNormal };
            desc.States[UiElement.StateHover] = new StateDesc { StateId = UiElement.StateHover };
            desc.States[UiElement.StatePressed] = new StateDesc { StateId = UiElement.StatePressed };
            var builtBtn = UiElement.FromElementDesc(desc);
            builtBtn.SyncButtonState(enabled: true, hovered: false, pressed: true);
            Assert.AreEqual(UiElement.StateHover, builtBtn.StateId, "Pressed + dragged off must show StateHover (2), not StatePressed (3).");
            builtBtn.SyncButtonState(enabled: true, hovered: true, pressed: true);
            Assert.AreEqual(UiElement.StatePressed, builtBtn.StateId);

            // MeterMoveFill shifts child 2 by parent meter Bounds dimensions, not child bounds.
            var meter = new UiElement
            {
                ElementId = 10,
                AuthoredWidth = 200,
                AuthoredHeight = 20,
                MeterMoveFill = true,
                FillDirection = UiElement.MeterDirectionLeft,
                FillFraction = 0.5f
            };
            var fillChild = new UiElement
            {
                ElementId = 2,
                AuthoredX = 10,
                AuthoredWidth = 150,
                AuthoredHeight = 20,
                BackgroundColor = new UiColor(0, 0, 255, 255)
            };
            meter.AddChild(fillChild);
            meter.Layout(new UiRect(0, 0, 200, 20), 200, 20);
            var meterList = new UiDrawList();
            meter.EmitDraws(meterList, _ => (16, 16), _ => null, new UiRect(0, 0, 200, 20));
            Assert.AreEqual(1, meterList.Quads.Count);
            // Offset = -(int)(200 * 0.5) = -100, so X = 10 - 100 = -90 (not 10 - 75 = -65).
            Assert.AreEqual(-90, meterList.Quads[0].Dest.X);

            // UIElement_Text Selectable parses from DAT property 0x27 (not 0x13).
            var textDesc = new ElementDesc { ElementId = 20, Type = 12, Width = 100, Height = 20 };
            textDesc.Properties[0x27u] = new BaseProperty { Id = 0x27u, PropertyType = BasePropertyType.Bool, ValueBool = true };
            var textEl = UiElement.FromElementDesc(textDesc);
            Assert.IsTrue(textEl.TextSelectable);
        }

        [TestMethod]
        public void WhiteBoxHudEngine_UpdateTicksAnimationsResizeBarDragScrollbarAndUiTooltipPersistence()
        {
            var hud = new HudController(loadRetailLayouts: true);
            hud.Layout(800, 600);
            hud.SetLockUi(false);

            // HudController.Update(dt) advances smooth UIElement_Meter animations.
            var animMeter = new UiElement
            {
                ElementId = 500,
                AuthoredWidth = 100,
                AuthoredHeight = 16,
                MeterAnimate = true,
                MeterAnimDuration = 1.0f,
                FillFraction = 1.0f
            };
            hud.RootElement.AddChild(animMeter);
            animMeter.SetMeterTarget(0.0f);
            hud.Update(0.5);
            Assert.AreEqual(0.5f, animMeter.FillFraction, 0.05f);

            // Interactive ResizeBar (Type 9) resizes unlocked parent panel within MinWidth..MaxWidth.
            var panel = new UiElement
            {
                ElementId = 600,
                AuthoredX = 100,
                AuthoredY = 100,
                AuthoredWidth = 200,
                AuthoredHeight = 150,
                MinWidth = 150,
                MaxWidth = 300,
                MinHeight = 100,
                MaxHeight = 250
            };
            var resizeHandle = new UiElement
            {
                ElementId = 601,
                Type = UiElement.ResizeBarElementType,
                ResizeEdges = (byte)(UiElement.ResizeEdgeRight | UiElement.ResizeEdgeBottom),
                AuthoredX = 180,
                AuthoredY = 130,
                AuthoredWidth = 20,
                AuthoredHeight = 20,
                MouseVisible = true
            };
            panel.AddChild(resizeHandle);
            hud.RootElement.AddChild(panel);
            hud.Layout(800, 600);

            hud.HandleMouseDown(290, 240);
            hud.HandleMouseMove(340, 270);
            hud.HandleMouseUp();
            Assert.AreEqual(250, panel.Bounds.Width);
            Assert.AreEqual(180, panel.Bounds.Height);
            Assert.AreEqual(100, panel.Bounds.X);
            Assert.AreEqual(100, panel.Bounds.Y);

            // With Shift, retail cuts the edges that aren't dragged to multiples of 10 too.
            panel.AuthoredX = 105;
            panel.AuthoredY = 107;
            hud.Layout(800, 600);
            hud.HandleMouseDown(295, 247);
            hud.ShiftHeld = true;
            hud.HandleMouseMove(298, 249);
            hud.HandleMouseUp();
            hud.ShiftHeld = false;
            Assert.AreEqual(100, panel.Bounds.X);
            Assert.AreEqual(100, panel.Bounds.Y);
            Assert.AreEqual(250, panel.Bounds.Width);
            Assert.AreEqual(180, panel.Bounds.Height);

            // Retail DAT ResizeBar properties: 0x2A Bottom, 0x2B Left, 0x2C Right, 0x2D Top.
            var layout = new LayoutDesc();
            var leftDesc = new ElementDesc { ElementId = 610, Type = UiElement.ResizeBarElementType, Properties = new Dictionary<uint, BaseProperty> { [0x2Bu] = new BaseProperty { ValueBool = true } } };
            var rightDesc = new ElementDesc { ElementId = 611, Type = UiElement.ResizeBarElementType, Properties = new Dictionary<uint, BaseProperty> { [0x2Cu] = new BaseProperty { ValueBool = true } } };
            var topDesc = new ElementDesc { ElementId = 612, Type = UiElement.ResizeBarElementType, Properties = new Dictionary<uint, BaseProperty> { [0x2Du] = new BaseProperty { ValueBool = true } } };
            var bottomDesc = new ElementDesc { ElementId = 613, Type = UiElement.ResizeBarElementType, Properties = new Dictionary<uint, BaseProperty> { [0x2Au] = new BaseProperty { ValueBool = true } } };
            Assert.AreEqual(UiElement.ResizeEdgeLeft, UiElement.FromElementDesc(leftDesc, layout, 0).ResizeEdges);
            Assert.AreEqual(UiElement.ResizeEdgeRight, UiElement.FromElementDesc(rightDesc, layout, 0).ResizeEdges);
            Assert.AreEqual(UiElement.ResizeEdgeTop, UiElement.FromElementDesc(topDesc, layout, 0).ResizeEdges);
            Assert.AreEqual(UiElement.ResizeEdgeBottom, UiElement.FromElementDesc(bottomDesc, layout, 0).ResizeEdges);

            // UI-element tooltip persists when moving cursor inside the same hovered element.
            var tipBtn = new UiElement
            {
                ElementId = 700,
                AuthoredX = 400,
                AuthoredY = 400,
                AuthoredWidth = 100,
                AuthoredHeight = 40,
                MouseVisible = true,
                TooltipEnabled = true,
                TooltipText = "Persistent Tip",
                Clicked = _ => { }
            };
            hud.RootElement.AddChild(tipBtn);
            hud.Layout(800, 600);
            hud.HandleMouseMove(420, 420);
            hud.Update(0.35);
            Assert.AreEqual("Persistent Tip", hud.ActiveTooltipText);
            hud.HandleMouseMove(450, 420);
            Assert.AreEqual("Persistent Tip", hud.ActiveTooltipText, "Moving inside the same hovered UI element must not kill its active tooltip.");
            hud.HandleMouseMove(10, 10);
            Assert.IsNull(hud.ActiveTooltipText, "Leaving the hovered UI element must clear its tooltip.");
        }
    }
}
