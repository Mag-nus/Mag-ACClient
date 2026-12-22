using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.DatLoader;
using ACE.DatLoader.FileTypes;
using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using Mag_ACClient.Assets;

namespace Mag_ACClient.UI.Tests
{
    /// <summary>
    /// Structural UI invariant fuzzer and retail DAT-vs-code parity checks across HUD, Pregame, and CharGen.
    /// Exercises every populated panel, modal, editable input, and interactive state transition against real EoR
    /// DAT layouts and bitmap fonts to surface overlapping text, clipped inputs, broken slots, and keymap drift.
    /// </summary>
    [TestClass]
    public class UiInvariantFuzzerTests
    {
        private static readonly Dictionary<uint, (int Width, int Height)> TexSizeCache = new Dictionary<uint, (int, int)>();
        private static readonly Dictionary<uint, UiFont> FontCache = new Dictionary<uint, UiFont>();
        private static readonly HashSet<uint> FontForegroundTextures = new HashSet<uint>();

        private static bool TryLoadRetailDats()
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            var dir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "..", "Dats"));
            if (!File.Exists(Path.Combine(dir, "client_local_English.dat")))
                return false;
            if (DatManager.LanguageDat == null)
                DatManager.Initialize(dir, true);
            return DatManager.LanguageDat != null && DatManager.PortalDat != null;
        }

        private static (int Width, int Height) RealTexSize(uint id)
        {
            if (id == 0)
                return (0, 0);
            if (TexSizeCache.TryGetValue(id, out var cached))
                return cached;

            var dat = DatManager.HighResDat != null && DatManager.HighResDat.AllFiles.ContainsKey(id)
                ? (DatDatabase)DatManager.HighResDat
                : DatManager.PortalDat;
            if (dat != null && dat.AllFiles.ContainsKey(id))
            {
                var tex = dat.ReadFromDatUncached<Texture>(id);
                if (tex != null && tex.Id != 0 && tex.Width > 0 && tex.Height > 0)
                {
                    var sz = (tex.Width, tex.Height);
                    TexSizeCache[id] = sz;
                    return sz;
                }
            }

            TexSizeCache[id] = (32, 32);
            return (32, 32);
        }

        private static UiFont RealFont(uint fontId)
        {
            if (FontCache.TryGetValue(fontId, out var cached))
                return cached;

            var font = UiFont.LoadFromDat(fontId, RealTexSize)
                ?? UiFont.LoadFromDat(0x40000000u, RealTexSize);
            if (font != null)
            {
                FontCache[fontId] = font;
                if (font.ForegroundTextureId != 0)
                    FontForegroundTextures.Add(font.ForegroundTextureId);
            }
            return font;
        }

        private static HudController CreatePopulatedHud()
        {
            var hud = new HudController(loadRetailLayouts: true)
            {
                CharacterName = "+Axeeor",
                ShowPanelsDock = true,
                TargetName = "Drudge Slinker",
                TargetHealthFraction = 0.65f,
                Vitals = new HudVitals(180, 240, 210, 260, 140, 200),
                SecondsSinceLastServerPacket = 0.4,
                LinkRoundTripMs = 31f,
                LinkPacketLossPercent = 0.1f,
                LinkDatagramsSent = 500,
                LinkDatagramsReceived = 499
            };

            hud.AddChatMessage("Welcome to Dereth!", UiColor.White, ChatMessageType.Broadcast);
            hud.AddChatMessage("<Tell:IIDString:12345:Asheron>Asheron tells you, \"Stay vigilant.\"</Tell>", new UiColor(255, 255, 0, 255), ChatMessageType.Tell);

            var sheet = hud.CharacterSheet;
            sheet.Name = "+Axeeor";
            sheet.HeritageGenderText = "Male Aluvian";
            sheet.DisplayTitleId = 1u;
            sheet.DisplayTitleName = "Explorer of Dereth";
            sheet.Level = 42;
            sheet.TotalExperience = 1_234_567;
            sheet.UnassignedExperience = 54_321;
            sheet.AvailableSkillCredits = 10;
            sheet.Attributes.Add(new HudAttributeEntry((uint)PropertyAttribute.Strength, false, "Strength", 0, 100, 115, 115, 50, 1000, 2000, 12000, 190, HudStatTone.Buffed, string.Empty));
            sheet.Attributes.Add(new HudAttributeEntry((uint)PropertyAttribute.Endurance, false, "Endurance", 0, 80, 80, 80, 30, 800, 1600, 8000, 190, HudStatTone.Base, string.Empty));
            sheet.Attributes.Add(new HudAttributeEntry((uint)PropertyAttribute2nd.MaxHealth, true, "Health", 0, 240, 240, 180, 40, 1000, 2000, 25000, 196, HudStatTone.Base, string.Empty));
            sheet.Skills.Add(new HudSkillEntry((uint)Skill.HeavyWeapons, "Heavy Weapons", 0, SkillAdvancementClass.Specialized, 100, 195, 60, 15000, 1500, 18000, 226, 6, 0.4f, HudStatTone.Buffed, "(Str + Coord) / 3", string.Empty));
            sheet.Skills.Add(new HudSkillEntry((uint)Skill.MeleeDefense, "Melee Defense", 0, SkillAdvancementClass.Trained, 80, 140, 40, 9000, 1000, 12000, 208, 4, 0.25f, HudStatTone.Base, "(Quick + Coord) / 3", string.Empty));
            sheet.Titles.Add(new HudTitleEntry(1u, "Explorer of Dereth"));
            sheet.Titles.Add(new HudTitleEntry(2u, "Vanguard"));

            var mainItems = new List<HudItemEntry>
            {
                new HudItemEntry { ObjectId = 0x70000001u, Name = "Pyreal", Icon = new ItemIconSpec(0x06001100u), ContainerId = 0x50000001u, SlotIndex = 0, StackCount = 2500 },
                new HudItemEntry { ObjectId = 0x70000002u, Name = "Steel Shield", Icon = new ItemIconSpec(0x06001101u), ContainerId = 0x50000001u, SlotIndex = 1 },
                new HudItemEntry { ObjectId = 0x70000003u, Name = "Health Kit", Icon = new ItemIconSpec(0x06001102u), ContainerId = 0x50000001u, SlotIndex = 2, StackCount = 12 }
            };
            var sidePack = new HudItemEntry { ObjectId = 0x50000002u, Name = "Green Pack", Icon = new ItemIconSpec(0x06001103u), ContainerId = 0x50000001u, SlotIndex = 0, IsContainer = true };
            var sideItems = new Dictionary<uint, IReadOnlyList<HudItemEntry>>
            {
                [sidePack.ObjectId] = new[]
                {
                    new HudItemEntry { ObjectId = 0x70000010u, Name = "Mana Stone", Icon = new ItemIconSpec(0x06001104u), ContainerId = sidePack.ObjectId, SlotIndex = 0 }
                }
            };
            hud.SetInventoryContents(0x50000001u, mainItems, new[] { sidePack }, sideItems);
            hud.SetToolbarShortcuts(new[]
            {
                new HudShortcutEntry { SlotIndex = 0, ObjectId = 0x70000002u, Name = "Steel Shield", Icon = new ItemIconSpec(0x06001101u) }
            });

            hud.SetSpellbookEntries(new[]
            {
                new SpellbookEntry { SpellId = 1u, Name = "Strength Other I", School = MagicSchool.CreatureEnchantment, Level = 1u, ManaCost = 10u, IconId = 0x0600138Fu },
                new SpellbookEntry { SpellId = 2u, Name = "Flame Bolt I", School = MagicSchool.WarMagic, Level = 1u, ManaCost = 15u, IconId = 0x06001390u }
            });
            hud.SetSpellBars(new[] { new uint[] { 1u, 2u } });
            hud.SetSpellComponents(new[]
            {
                new SpellComponentEntry { WeenieClassId = 1u, Category = 1u, Name = "Lead Scarab", Icon = new ItemIconSpec(0x06001100u), OwnedCount = 25, DesiredCount = 10 }
            });
            hud.SetActiveEnchantments(new[]
            {
                new HudEnchantmentEntry { SpellId = 1u, Name = "Strength Self I", IconId = 0x0600138Fu, RemainingSeconds = 420.0, IsBeneficial = true },
                new HudEnchantmentEntry { SpellId = 2u, Name = "Imperil I", IconId = 0x06001390u, RemainingSeconds = 45.0, IsBeneficial = false }
            });
            hud.UpdateVitae(0.95f, 1, 42, 5000L, isInitialSync: true);

            var page = hud.Journal.AddNewPage();
            page.Label = "Quest";
            page.Title = "Olthoi Queen";
            page.Notes = "Return in 12d 23h 59m.";
            page.Days = 12;
            page.Hours = 23;
            page.Minutes = 59;

            hud.Social.SelfId = 0x50000001u;
            hud.Social.HasAllegiance = true;
            hud.Social.Monarch = new HudAllegianceMember(0x50000010u, "Asheron", "High King", 10, 50000, true);
            hud.Social.Patron = new HudAllegianceMember(0x50000011u, "Elysa", "Queen", 9, 25000, true);
            hud.Social.Vassals.Add(new HudAllegianceMember(0x50000020u, "Sora", "Jinin", 1, 1500, true));
            hud.Social.InFellowship = true;
            hud.Social.FellowshipName = "Vanguard";
            hud.Social.Fellows.Add(new HudFellowEntry(0x50000001u, "+Axeeor", 42, 100, 180, 240, 210, 260, 140, 200));
            hud.Social.Fellows.Add(new HudFellowEntry(0x50000002u, "Bryn", 45, 100, 210, 210, 300, 300, 150, 150));
            hud.Social.Friends.Add(new HudFriendEntry(0x50000003u, "Elysa", true));
            hud.Social.Squelches.Add(new HudSquelchEntry(0x50000004u, "Spammer", IsAccount: false));

            // Close mutually exclusive environment panels in CreatePopulatedHud — test each one isolated so none masks another!
            hud.Vendor.VendorId = 0;
            hud.Trade.Visible = false;
            hud.Salvage.Close();
            hud.Slumlord.Close();

            return hud;
        }

        private static UiRect ComputeRenderedTextRect(UiElement el)
        {
            if (el == null || string.IsNullOrEmpty(el.Text) || el.Bounds.IsEmpty)
                return default;
            var font = RealFont(el.FontId);
            if (font == null)
                return el.Bounds;

            var innerX = el.Bounds.X + el.MarginLeft;
            var innerY = el.Bounds.Y + el.MarginTop;
            var innerW = Math.Max(1, el.Bounds.Width - el.MarginLeft - el.MarginRight);
            var innerH = Math.Max(1, el.Bounds.Height - el.MarginTop - el.MarginBottom);
            var (textW, textH) = font.Measure(el.Text, el.TextOneLine ? 0 : innerW, el.TextOneLine);
            if (textW <= 0 || textH <= 0)
                return default;

            var drawW = Math.Min(innerW, textW);
            var drawH = Math.Min(innerH, textH);
            var drawX = el.HorizontalJustification switch
            {
                1u => innerX + Math.Max(0, (innerW - drawW) / 2),
                3u or 5u => innerX + Math.Max(0, innerW - drawW),
                _ => innerX
            };
            var drawY = el.VerticalJustification switch
            {
                1u or 4u => innerY + Math.Max(0, (innerH - drawH) / 2),
                2u or 6u => innerY + Math.Max(0, innerH - drawH),
                _ => innerY
            };
            return new UiRect(drawX, drawY, drawW, drawH).Intersect(el.Bounds);
        }

        private static void CollectTreeInvariants(string context, UiElement root, List<string> findings)
        {
            var textElements = new List<(UiElement El, string Path, UiRect TextRect)>();
            Walk(root, "root", ancestorVisible: true);

            void Walk(UiElement el, string path, bool ancestorVisible)
            {
                if (el == null)
                    return;
                var vis = ancestorVisible && el.Visible;
                if (!vis)
                    return;

                var myPath = $"{path}/0x{el.ElementId:X8}";

                // Check 1: synthetic literal "_" or "|" fake carets anywhere on visible text elements.
                if (!string.IsNullOrEmpty(el.Text) && el.Type == 12u)
                {
                    if ((el.Text.EndsWith("_", StringComparison.Ordinal) && el.Text.Length <= 40 && !el.Text.Contains("__", StringComparison.Ordinal))
                        || el.Text.EndsWith("|", StringComparison.Ordinal))
                        findings.Add($"[{context}] Suspicious fake caret suffix on {myPath}: '{el.Text}'");
                }

                // Check 2: UIElement_UIItem (0x1000033A) icon child (0x1000033B) in occupied state with zero icon texture.
                if (el.ElementId == 0x1000033Au)
                {
                    var icon = el.FindById(UiElement.ItemSlotIconChildId);
                    if (icon != null && icon.Visible && icon.StateId == UiElement.ItemSlotOccupiedState && icon.ImageTextureId == 0)
                        findings.Add($"[{context}] Occupied UIItem slot {myPath} has empty icon texture 0 (should call ResetItemSlotEmpty)");
                }

                if (!string.IsNullOrEmpty(el.Text) && !el.Bounds.IsEmpty)
                {
                    var textRect = ComputeRenderedTextRect(el);
                    if (!textRect.IsEmpty)
                        textElements.Add((el, myPath, textRect));
                }

                for (var i = 0; i < el.Children.Count; i++)
                    Walk(el.Children[i], myPath, vis);
            }

            // Check 3: Visible ancestor+descendant OR same-parent siblings rendering text whose actual glyph rects intersect.
            for (var i = 0; i < textElements.Count; i++)
            {
                var (a, pathA, rectA) = textElements[i];
                for (var j = i + 1; j < textElements.Count; j++)
                {
                    var (b, pathB, rectB) = textElements[j];
                    var isAncDesc = pathB.StartsWith(pathA + "/", StringComparison.Ordinal);
                    var isSibling = ReferenceEquals(a.Parent, b.Parent) && a.Parent != null;
                    if (!isAncDesc && !isSibling)
                        continue;

                    var inter = rectA.Intersect(rectB);
                    // Ignore minor 4px descender/ascender line-height overlap on vertically stacked DAT labels (e.g. Burden / 0%).
                    var minH = isAncDesc ? 4 : 6;
                    if (!inter.IsEmpty && inter.Width >= 4 && inter.Height >= minH)
                        findings.Add($"[{context}] Overlapping rendered text ({(isAncDesc ? "anc+desc" : "siblings")}): {pathA} ('{a.Text}', {rectA}) overlaps {pathB} ('{b.Text}', {rectB})");
                }
            }
        }

        private static UiDrawList RenderSnapshot(HudController hud, int w = 1280, int h = 720)
        {
            hud.Layout(w, h);
            var list = new UiDrawList();
            hud.BuildDrawList(list, RealTexSize, RealFont, spec => spec.IconId != 0 ? spec.IconId : 0x06001100u);
            return list;
        }

        [TestMethod]
        public void AllHudPanelsAndModals_StructuralTreeInvariants()
        {
            if (!TryLoadRetailDats())
                Assert.Inconclusive("Retail DAT files not present.");

            var hud = CreatePopulatedHud();
            var findings = new List<string>();

            // Cycle every dock panel tab.
            foreach (HudPanelTab tab in Enum.GetValues(typeof(HudPanelTab)))
            {
                hud.ShowPanelsDock = true;
                hud.SelectTab(tab);
                RenderSnapshot(hud);
                CollectTreeInvariants($"DockTab:{tab}", hud.RootElement, findings);
            }

            // Cycle Options sub-pages + Keyboard modal (all 6 categories).
            hud.ShowPanelsDock = true;
            hud.SelectTab(HudPanelTab.Options);
            uint[] optSubPages = { 0x10000212u, 0x10000211u, 0x1000050Cu, 0x10000213u };
            foreach (var sub in optSubPages)
            {
                hud.SelectOptionsSubPage(sub);
                RenderSnapshot(hud);
                CollectTreeInvariants($"OptionsSub:0x{sub:X8}", hud.RootElement, findings);
            }
            hud.SetKeyboardModalOpen(true);
            for (var cat = 0; cat < 6; cat++)
            {
                hud.Keyboard.ActiveCategory = cat;
                RenderSnapshot(hud);
                CollectTreeInvariants($"KeyboardModal:Cat{cat}", hud.RootElement, findings);
            }
            hud.SetKeyboardModalOpen(false);

            // Cycle every Talk Focus channel (catches LFLFG-style button/child double text).
            foreach (HudChatTalkFocus focus in Enum.GetValues(typeof(HudChatTalkFocus)))
            {
                hud.SetTalkFocus(focus);
                RenderSnapshot(hud);
                CollectTreeInvariants($"TalkFocus:{focus}", hud.RootElement, findings);
            }

            // Cycle Combat modes + Side-by-Side Vitals + Floating Chats 1..4.
            foreach (CombatMode mode in new[] { CombatMode.NonCombat, CombatMode.Melee, CombatMode.Missile, CombatMode.Magic })
            {
                hud.CurrentCombatMode = mode;
                RenderSnapshot(hud);
                CollectTreeInvariants($"CombatMode:{mode}", hud.RootElement, findings);
            }
            hud.CurrentCombatMode = CombatMode.NonCombat;
            hud.SideBySideVitals = true;
            for (var f = 1; f <= 4; f++)
                hud.ToggleFloatingChatWindow(f);
            RenderSnapshot(hud);
            CollectTreeInvariants("SideBySideVitals+FloatyChats", hud.RootElement, findings);

            // Cycle Examine (Item with inscription, Creature, Spell), Book, Barber, Chess, Slumlord Buy+Maint.
            hud.ShowExaminePanel = true;
            hud.CurrentExamine = new AppraisalData
            {
                Kind = AppraisalKind.Item,
                ObjectId = 0x70000002u,
                Name = "Steel Shield",
                Value = 1200,
                Burden = 450,
                IsInscribable = true,
                CanEditInscription = true,
                Inscription = string.Empty
            };
            RenderSnapshot(hud);
            CollectTreeInvariants("Examine:Item", hud.RootElement, findings);

            var creature = new AppraisalData
            {
                Kind = AppraisalKind.Creature,
                IsCreature = true,
                ObjectId = 0x70000099u,
                Name = "Drudge Slinker",
                Level = 12,
                Species = "Drudge"
            };
            creature.CreatureStats.Add(new AppraisalStatRow("Strength", "80", AppraisalTone.Normal));
            creature.CreatureStats.Add(new AppraisalStatRow("Health", "120 / 150", AppraisalTone.Normal));
            hud.CurrentExamine = creature;
            RenderSnapshot(hud);
            CollectTreeInvariants("Examine:Creature", hud.RootElement, findings);

            hud.CurrentExamine = new AppraisalData
            {
                Kind = AppraisalKind.Spell,
                Name = "Flame Bolt I",
                SpellSchoolName = "War Magic",
                SpellLevel = 1u,
                SpellManaCost = 15u,
                ShortDescription = "Shoots a bolt of flame at the target."
            };
            RenderSnapshot(hud);
            CollectTreeInvariants("Examine:Spell", hud.RootElement, findings);
            hud.ShowExaminePanel = false;

            hud.OpenBook(0x80003001u, "Chronicle of Dereth", maxPages: 4, maxCharsPerPage: 1000, playerId: 0x50000001u, new[]
            {
                new BookPageEntry { AuthorId = 0x50000001u, AuthorName = "+Axeeor", Text = "Page one text.", Loaded = true }
            });
            RenderSnapshot(hud);
            CollectTreeInvariants("Book:Open", hud.RootElement, findings);

            // Isolated environment panels: Vendor, Trade, Salvage, Slumlord (Buy + Maint), Barber, Chess.
            hud.Vendor.VendorId = 0x80000001u;
            hud.Vendor.VendorName = "Archmage";
            hud.Vendor.SellRate = 1.15f;
            hud.Vendor.BuyRate = 0.75f;
            hud.Vendor.StockItems.Add(new VendorStockItem { ObjectId = 0x8000A001u, Name = "Health Kit", UnitValue = 100, StackSize = 1, StockAmount = 5, Icon = new ItemIconSpec(0x06001102u) });
            hud.Vendor.BuyBasket.Add(new VendorBasketEntry { ObjectId = 0x8000A002u, Name = "Mana Potion", UnitValue = 50, Count = 2, MaxCount = 10, Icon = new ItemIconSpec(0x06001104u) });
            RenderSnapshot(hud);
            CollectTreeInvariants("Vendor:Open", hud.RootElement, findings);
            hud.Vendor.VendorId = 0;

            hud.Trade.Visible = true;
            hud.Trade.PartnerName = "Merchant";
            hud.Trade.AddSelfItem(new HudItemEntry { ObjectId = 0x80007001u, Name = "Pyreal", Icon = new ItemIconSpec(0x06001100u), StackCount = 500 });
            RenderSnapshot(hud);
            CollectTreeInvariants("Trade:Open", hud.RootElement, findings);
            hud.Trade.Visible = false;

            hud.OpenSalvagePanel(0x50000010u, "Ust");
            hud.Salvage.AddItem(new HudItemEntry { ObjectId = 0x70000002u, Name = "Steel Shield", Icon = new ItemIconSpec(0x06001101u) });
            RenderSnapshot(hud);
            var salvagePage = hud.FindElement(0x1000005Eu);
            Assert.IsNotNull(salvagePage);
            Assert.IsTrue(salvagePage.Visible, "Salvage panel must be visible when opened in isolation.");
            CollectTreeInvariants("Salvage:Open", hud.RootElement, findings);
            var salvageWarning = hud.FindElement(0x10000077u);
            if (salvageWarning != null && !string.Equals(salvageWarning.Text, "WARNING: Items in this panel will be destroyed!", StringComparison.Ordinal))
                findings.Add($"[Salvage:Open] SalvageWarningTextId 0x10000077 overwritten: expected retail DAT warning, got '{salvageWarning.Text}'");
            hud.Salvage.Close();

            hud.Slumlord.Open(
                slumlordId: 0x80000050u,
                dwellingId: 0x80000051u,
                ownerId: 0u,
                ownerName: string.Empty,
                houseTypeId: 1,
                minLevel: 10,
                maxLevel: -1,
                minAllegianceRank: -1,
                maxAllegianceRank: -1,
                maintenanceFree: false,
                buyPayments: new[] { new HudHousePaymentEntry(300_000, 0, 273u, "Pyreal", "Pyreals") },
                rentPayments: new[] { new HudHousePaymentEntry(100_000, 0, 273u, "Pyreal", "Pyreals") });
            hud.Slumlord.ActiveTab = 0;
            RenderSnapshot(hud);
            CollectTreeInvariants("Slumlord:Buy", hud.RootElement, findings);
            hud.Slumlord.ActiveTab = 1;
            RenderSnapshot(hud);
            CollectTreeInvariants("Slumlord:Maint", hud.RootElement, findings);
            hud.Slumlord.Close();

            var cg = DatManager.PortalDat.ReadFromDat<CharGen>(0x0E000002u);
            var aluvianMale = cg.HeritageGroups[1u].Genders[1];
            hud.Barber.Open(
                new HudBarberFinishData(aluvianMale.BasePalette, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, aluvianMale.SetupID, 0u, 0u),
                heritageGroup: 1u,
                gender: 1u);
            var barberDraw = RenderSnapshot(hud);
            CollectTreeInvariants("Barber:Open", hud.RootElement, findings);
            // Retail gmBarberUI::DoColorSpots renders textured orbs 0x06004D46 / 0x06005DA5, never raw solid squares.
            var barberSpot0 = hud.FindElement(0x1000030Fu);
            if (barberSpot0 != null && barberSpot0.Visible)
            {
                var hasOrbTex = barberDraw.Quads.Any(q => (q.TextureId == 0x06004D46u || q.TextureId == 0x06005DA5u) && !q.Dest.Intersect(barberSpot0.Bounds).IsEmpty);
                var hasRawSolid = barberDraw.Quads.Any(q => q.TextureId == 0 && !q.Dest.Intersect(barberSpot0.Bounds).IsEmpty);
                if (!hasOrbTex || hasRawSolid)
                    findings.Add($"[Barber:Open] Color wheel spot 0x1000030F uses raw solid square instead of retail orb texture (hasOrbTex={hasOrbTex}, hasRawSolid={hasRawSolid})");
            }
            hud.Barber.Close();

            hud.BeginChessGame(0x80009001u);
            RenderSnapshot(hud);
            CollectTreeInvariants("Chess:Open", hud.RootElement, findings);

            var deduped = findings.Distinct().ToList();
            Assert.AreEqual(0, deduped.Count, "UI tree invariant violations:\n" + string.Join("\n", deduped));
        }

        [TestMethod]
        public void AllEditableTextInputs_FitRealisticValuesAndUseRealCaret()
        {
            if (!TryLoadRetailDats())
                Assert.Inconclusive("Retail DAT files not present.");

            var hud = CreatePopulatedHud();
            var findings = new List<string>();

            // 1. Main chat entry (0x10000016)
            hud.ChatFocused = true;
            foreach (var c in "Hello Dereth 123")
                hud.HandleChar(c);
            RenderSnapshot(hud);
            var chatInput = hud.FindElement(0x10000016u);
            if (chatInput == null || !chatInput.CaretVisible || chatInput.Text != "Hello Dereth 123")
                findings.Add($"ChatInput 0x10000016 caret/text broken: CaretVisible={chatInput?.CaretVisible}, Text='{chatInput?.Text}'");
            hud.ChatFocused = false;

            // 2. Journal sub-tab & timer inputs (must fit 2-digit numbers cleanly inside inner width!)
            hud.ShowPanelsDock = true;
            hud.SelectTab(HudPanelTab.Journal);
            RenderSnapshot(hud);
            var journalTabBtn = hud.FindElement(0x10000560u);
            if (journalTabBtn != null)
                journalTabBtn.Clicked?.Invoke(journalTabBtn);
            RenderSnapshot(hud);
            (uint Id, string Sample, string Name)[] journalTimers =
            {
                (0x10000576u, "99", "JournalDays"),
                (0x10000578u, "23", "JournalHours"),
                (0x1000057Au, "59", "JournalMinutes")
            };
            foreach (var (id, sample, name) in journalTimers)
            {
                var el = hud.FindElement(id);
                Assert.IsNotNull(el, $"Missing {name} element 0x{id:X8}");
                var font = RealFont(el.FontId);
                Assert.IsNotNull(font);
                var availW = Math.Max(1, el.Bounds.Width - el.MarginLeft - el.MarginRight);
                var measuredW = font.Measure(sample, 0, oneLine: true).Width;
                if (measuredW > availW)
                    findings.Add($"{name} (0x{id:X8}) too narrow for '{sample}': measuredW={measuredW} > availW={availW} (boundsW={el.Bounds.Width}, margins={el.MarginLeft}+{el.MarginRight})");
                if (el.Text != null && (el.Text.EndsWith("_", StringComparison.Ordinal) || el.Text.EndsWith("|", StringComparison.Ordinal)))
                    findings.Add($"{name} (0x{id:X8}) has literal caret suffix: '{el.Text}'");
            }

            // 3. Click every editable Journal input and verify real caret + no literal suffix
            uint[] editableJournalIds = { 0x10000576u, 0x10000578u, 0x1000057Au };
            foreach (var id in editableJournalIds)
            {
                var el = hud.FindElement(id);
                if (el == null || !el.Visible || el.Bounds.IsEmpty)
                    continue;
                hud.HandleMouseDown(el.Bounds.X + el.Bounds.Width / 2, el.Bounds.Y + el.Bounds.Height / 2);
                hud.HandleMouseUp();
                RenderSnapshot(hud);
                if (!el.CaretVisible)
                    findings.Add($"Journal input 0x{id:X8} did not show CaretVisible after click");
                if (!string.IsNullOrEmpty(el.Text) && (el.Text.EndsWith("_", StringComparison.Ordinal) || el.Text.EndsWith("|", StringComparison.Ordinal)))
                    findings.Add($"Journal input 0x{id:X8} shows fake caret suffix: '{el.Text}'");
            }

            // 4. Social editable inputs (Fellowship name, Friend name, Squelch name)
            hud.SelectTab(HudPanelTab.Social);
            RenderSnapshot(hud);
            uint[] socialTabs = { 0x10000253u, 0x10000254u, 0x10000255u, 0x10000256u };
            foreach (var tabId in socialTabs)
            {
                var tabEl = hud.FindElement(tabId);
                tabEl?.Clicked?.Invoke(tabEl);
                RenderSnapshot(hud);
                CollectTreeInvariants($"SocialSub:0x{tabId:X8}", hud.RootElement, findings);
            }

            Assert.AreEqual(0, findings.Count, "Editable input invariant violations:\n" + string.Join("\n", findings));
        }

        [TestMethod]
        public void PregameAndCharGen_AllScreens_StructuralTreeInvariants()
        {
            if (!TryLoadRetailDats())
                Assert.Inconclusive("Retail DAT files not present.");

            var findings = new List<string>();

            var pregame = new PregameController(PregameScreenMode.CharacterSelect, loadRetailLayouts: true);
            pregame.SetCharacters(new[]
            {
                new CharacterSlotInfo(0x50000001u, "+Axeeor", 0),
                new CharacterSlotInfo(0x50000002u, "Elysa", 0)
            }, allowedSlots: 11);
            pregame.Layout(800, 600);
            pregame.BuildDrawList(new UiDrawList(), RealTexSize, RealFont);
            CollectTreeInvariants("Pregame:CharSelect", pregame.RootElement, findings);

            pregame.ShowCredits();
            pregame.Layout(800, 600);
            pregame.BuildDrawList(new UiDrawList(), RealTexSize, RealFont);
            CollectTreeInvariants("Pregame:Credits", pregame.RootElement, findings);

            var cgDat = DatManager.PortalDat.ReadFromDat<CharGen>(0x0E000002u);
            var skillTable = DatManager.PortalDat.ReadFromDat<SkillTable>(0x0E000004u);
            var model = new CharGenModel(cgDat, skillTable, _ => null, _ => null);
            var cg = new CharGenController(model, targetSlot: 0, rng: new Random(42), loadRetailLayouts: true);
            foreach (CharGenPage page in Enum.GetValues(typeof(CharGenPage)))
            {
                cg.GoToPage(page);
                cg.Layout(800, 600);
                cg.BuildDrawList(new UiDrawList(), RealTexSize, RealFont);
                CollectTreeInvariants($"CharGen:{page}", cg.RootElement, findings);
            }

            var deduped = findings.Distinct().ToList();
            Assert.AreEqual(0, deduped.Count, "Pregame/CharGen invariant violations:\n" + string.Join("\n", deduped));
        }

        [TestMethod]
        public void RetailKeyMapParity_MatchesEoRDefaultBindings()
        {
            if (!TryLoadRetailDats())
                Assert.Inconclusive("Retail DAT files not present.");

            var kb = new HudKeyboardState();
            var findings = new List<string>();

            void ExpectBind(string key, bool shift, bool ctrl, bool alt, string expectedAction, string retailNote)
            {
                if (!kb.TryResolveAction(key, shift, ctrl, alt, out var actual) || !string.Equals(actual, expectedAction, StringComparison.Ordinal))
                    findings.Add($"Key '{(ctrl ? "Ctrl+" : "")}{(alt ? "Alt+" : "")}{(shift ? "Shift+" : "")}{key}' -> expected '{expectedAction}' ({retailNote}), got '{actual ?? "<unbound>"}'");
            }

            // Movement (intended deviation: S = MoveBackward, X = MovementStop; see docs/INTENDED-DEVIATIONS.md)
            ExpectBind("S", false, false, false, "MoveBackward", "intended WASD deviation: S = MoveBackward");
            ExpectBind("Down", false, false, false, "MoveBackward", "retail DOWNARROW = MovementBackup");
            ExpectBind("X", false, false, false, "MovementStop", "intended WASD deviation: X = MovementStop");

            // Camera (DefaultMap 0x14000002 Map 0x00000005)
            ExpectBind("NumSubtract", false, false, false, "CameraZoomIn", "retail NUMPADMINUS = CameraMoveToward");
            ExpectBind("NumAdd", false, false, false, "CameraZoomOut", "retail NUMPADPLUS = CameraMoveAway");
            ExpectBind("NumEnter", false, false, false, "CameraMapMode", "retail NUMPADENTER = CameraViewMapMode");
            ExpectBind("Num5", false, false, false, "CameraLookDown", "retail NUMPAD5 = CameraViewLookDown");
            ExpectBind("Num0", false, false, false, "CameraCenter", "retail NUMPAD0 = CameraViewDefault");

            // UI panels & Screenshot (gmDefaultMap 0x14000000 Map 0x10000009)
            ExpectBind("NumMultiply", false, false, false, "Screenshot", "retail NUMPADSTAR = CaptureScreenshot");
            ExpectBind("F3", false, false, false, "ToggleAllegiance", "retail F3 = ToggleAllegiancePanel");
            ExpectBind("F4", false, false, false, "ToggleFellowship", "retail F4 = ToggleFellowshipPanel");
            ExpectBind("F5", false, false, false, "ToggleSpellbook", "retail F5 = ToggleSpellbookPanel");
            ExpectBind("F6", false, false, false, "ToggleComponents", "retail F6 = ToggleSpellComponentsPanel");
            ExpectBind("F8", false, false, false, "ToggleAttributes", "retail F8 = ToggleAttributesPanel");
            ExpectBind("F9", false, false, false, "ToggleSkills", "retail F9 = ToggleSkillsPanel");
            ExpectBind("F10", false, false, false, "ToggleMap", "retail F10 = ToggleWorldPanel");
            ExpectBind("F11", false, false, false, "ToggleOptions", "retail F11 = ToggleOptionsPanel");
            ExpectBind("F12", false, false, false, "ToggleInventory", "retail F12 = ToggleInventoryPanel");

            // Selection & Emotes (gmDefaultMap Map 0x10000007 / 0x00000004 / 0x10000006)
            ExpectBind("N", false, false, false, "SelectPrevFellow", "retail N = SelectionPreviousFellow");
            ExpectBind("M", false, false, false, "SelectNextFellow", "retail M = SelectionNextFellow");
            ExpectBind("R", false, false, false, "UseSelection", "retail R = USE");
            ExpectBind("F", false, false, false, "PickupSelection", "retail F = SelectionPickUp");
            ExpectBind("G", false, false, false, "EmoteSit", "retail G = Sitting");
            ExpectBind("H", false, false, false, "EmoteCrouch", "retail H = Crouch");
            ExpectBind("B", false, false, false, "EmoteSleep", "retail B = Sleeping");
            ExpectBind("Y", false, false, false, "EmoteReady", "retail Y = Ready");
            ExpectBind("K", false, false, false, "EmotePoint", "retail K = PointState");
            ExpectBind("I", false, false, false, "EmoteLaugh", "retail I = Laugh");
            ExpectBind("J", false, false, false, "EmoteWave", "retail J = Wave");
            ExpectBind("O", false, false, false, "EmoteCheer", "retail O = Cheer");
            ExpectBind("U", false, false, false, "EmoteCry", "retail U = Cry (must not collide with UseSelection)");

            Assert.AreEqual(0, findings.Count, "Retail KeyMap parity mismatches:\n" + string.Join("\n", findings));
        }

        [TestMethod]
        public void InteractiveStateCycles_SubPagesBarberAndConfirmStrings_MatchRetail()
        {
            if (!TryLoadRetailDats())
                Assert.Inconclusive("Retail DAT files not present.");

            var hud = CreatePopulatedHud();
            hud.ShowPanelsDock = false;
            RenderSnapshot(hud);

            // 1. TogglePanelSubPage switches cleanly between sub-tabs and closes when toggled again on same sub-page.
            hud.TogglePanelSubPage(HudPanelTab.Social, HudController.SocialAllegiancePageId);
            Assert.IsTrue(hud.ShowPanelsDock);
            Assert.AreEqual(HudPanelTab.Social, hud.ActiveTab);
            Assert.IsTrue(hud.FindElement(HudController.SocialAllegiancePageId).Visible);

            hud.TogglePanelSubPage(HudPanelTab.Social, HudController.SocialFellowshipPageId);
            Assert.IsTrue(hud.ShowPanelsDock);
            Assert.IsTrue(hud.FindElement(HudController.SocialFellowshipPageId).Visible);
            Assert.IsFalse(hud.FindElement(HudController.SocialAllegiancePageId).Visible);

            hud.TogglePanelSubPage(HudPanelTab.Social, HudController.SocialFellowshipPageId);
            Assert.IsFalse(hud.ShowPanelsDock);

            hud.TogglePanelSubPage(HudPanelTab.Spellbook, HudController.SpellComponentsPageId);
            Assert.IsTrue(hud.ShowPanelsDock);
            Assert.AreEqual(HudPanelTab.Spellbook, hud.ActiveTab);
            Assert.IsTrue(hud.FindElement(HudController.SpellComponentsPageId).Visible);

            hud.TogglePanelSubPage(HudPanelTab.Paperdoll, HudController.CharSkillPageId);
            Assert.IsTrue(hud.ShowPanelsDock);
            Assert.AreEqual(HudPanelTab.Paperdoll, hud.ActiveTab);
            Assert.IsTrue(hud.FindElement(HudController.CharSkillPageId).Visible);

            // 2. Options Leave World & Quit confirmation strings match retail StringTable 0x23000001.
            hud.SelectTab(HudPanelTab.Options);
            hud.SelectOptionsSubPage(0x10000212u);
            RenderSnapshot(hud);

            var leaveBtn = hud.FindElement(0x10000203u);
            Assert.IsNotNull(leaveBtn);
            leaveBtn.Clicked?.Invoke(leaveBtn);
            Assert.IsTrue(hud.HasActiveConfirmation);
            Assert.AreEqual("This will exit your character from the game world.\n\nAre you sure?", hud.ActiveConfirmationText);
            hud.HandleChar('\x1B');

            var quitBtn = hud.FindElement(0x10000617u);
            Assert.IsNotNull(quitBtn);
            quitBtn.Clicked?.Invoke(quitBtn);
            Assert.IsTrue(hud.HasActiveConfirmation);
            Assert.AreEqual("This will exit your character from the game world and close the application.\n\nAre you sure?", hud.ActiveConfirmationText);
            hud.HandleChar('\x1B');

            // 3. Spellbook Delete confirmation matches retail gmSpellbookUI.c:966.
            hud.TogglePanelSubPage(HudPanelTab.Spellbook, HudController.SpellbookPageContentId);
            hud.SelectedSpellbookSpellId = 2u;
            RenderSnapshot(hud);
            var delSpellBtn = hud.FindElement(0x100002A5u);
            Assert.IsNotNull(delSpellBtn);
            delSpellBtn.Clicked?.Invoke(delSpellBtn);
            Assert.IsTrue(hud.HasActiveConfirmation);
            Assert.AreEqual(
                "Are you sure you want to remove Flame Bolt I from your spellbook? You will no longer be able to cast this spell unless you learn it again!",
                hud.ActiveConfirmationText);
            hud.HandleChar('\x1B');

            // 4. Barber Skin spinner arrows stay visible in disabled state and gradient circle draws retail disc texture.
            var cg = DatManager.PortalDat.ReadFromDat<CharGen>(0x0E000002u);
            var aluvianMale = cg.HeritageGroups[1u].Genders[1];
            hud.Barber.Open(
                new HudBarberFinishData(aluvianMale.BasePalette, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, aluvianMale.SetupID, 0u, 0u),
                heritageGroup: 1u,
                gender: 1u);
            var barberDraw = RenderSnapshot(hud);
            var skinSpin = hud.FindElement(0x100005A2u);
            Assert.IsNotNull(skinSpin);
            var skinLeft = skinSpin.FindById(0x1000030Au);
            var skinRight = skinSpin.FindById(0x1000030Bu);
            Assert.IsNotNull(skinLeft);
            Assert.IsNotNull(skinRight);
            Assert.IsTrue(skinLeft.Visible && !skinLeft.Enabled && skinLeft.StateId == UiElement.StateDisabled);
            Assert.IsTrue(skinRight.Visible && !skinRight.Enabled && skinRight.StateId == UiElement.StateDisabled);
            var shadeDisc = hud.FindElement(0x1000030Eu);
            Assert.IsNotNull(shadeDisc);
            Assert.IsTrue(barberDraw.Quads.Any(q => (q.TextureId == 0x06004D45u || q.TextureId == 0x06005DA6u) && !q.Dest.Intersect(shadeDisc.Bounds).IsEmpty));
            hud.Barber.Close();
        }
    }
}
