using System;
using System.IO;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.DatLoader;
using ACE.Entity.Enum;
using Mag_ACClient.UI;

namespace Mag_ACClient.UI.Tests
{
    [TestClass]
    public class SocialPanelTests
    {
        private static bool TryLoadRetailDats()
        {
            if (DatManager.LanguageDat != null && DatManager.PortalDat != null)
                return true;

            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            var dir = AppContext.BaseDirectory;
            for (var i = 0; i < 8 && dir != null; i++, dir = Directory.GetParent(dir)?.FullName)
            {
                var candidate = Path.Combine(dir, "Dats");
                if (File.Exists(Path.Combine(candidate, "client_local_English.dat")))
                {
                    DatManager.Initialize(candidate, true);
                    return DatManager.LanguageDat != null && DatManager.PortalDat != null;
                }
            }
            return false;
        }

        [TestMethod]
        public void SocialHelpers_MatchRetailRankTitlesAndEvenSplitXp()
        {
            Assert.AreEqual("Yeoman", HudSocialState.ResolveAllegianceRankTitle(HeritageGroup.Aluvian, Gender.Male, 1));
            Assert.AreEqual("High Queen", HudSocialState.ResolveAllegianceRankTitle(HeritageGroup.Aluvian, Gender.Female, 10));
            Assert.AreEqual("Sultana", HudSocialState.ResolveAllegianceRankTitle(HeritageGroup.Gharundim, Gender.Female, 10));
            Assert.AreEqual("Jo-ou", HudSocialState.ResolveAllegianceRankTitle(HeritageGroup.Sho, Gender.Female, 9));
            Assert.AreEqual("Primus", HudSocialState.ResolveAllegianceRankTitle(HeritageGroup.Gearknight, Gender.Female, 10));
            Assert.AreEqual("Annointed", HudSocialState.ResolveAllegianceRankTitle(HeritageGroup.Undead, Gender.Male, 10));
            Assert.AreEqual(string.Empty, HudSocialState.ResolveAllegianceRankTitle(HeritageGroup.Aluvian, Gender.Male, 0));

            Assert.AreEqual(100, HudSocialState.ComputeEvenSplitXpPercent(1));
            Assert.AreEqual(75, HudSocialState.ComputeEvenSplitXpPercent(2));
            Assert.AreEqual(31, HudSocialState.ComputeEvenSplitXpPercent(9));
        }

        [TestMethod]
        public void RetailSocialPanel_ExercisesAllFourTabsAndCallbacks()
        {
            if (!TryLoadRetailDats())
                Assert.Inconclusive("Retail DATs not found.");

            var hud = new HudController(loadRetailLayouts: true)
            {
                CharacterName = "Aldric",
                ShowPanelsDock = true
            };
            hud.SelectTab(HudPanelTab.Social);

            var s = hud.Social;
            s.SelfId = 0x50000001u;
            s.WorldTargetId = 0x50000099u;
            s.WorldTargetName = "Kael";
            s.IsWorldTargetPlayer = true;
            s.HasAllegiance = true;
            s.AllegianceName = "Order of Holtburg";
            s.TotalMembers = 12;
            s.TotalVassals = 1;
            s.PlayerRank = 3;
            s.PlayerBuffedRank = 4;
            s.PlayerRankTitle = "Reeve";
            s.PlayerCpTithed = 12500;
            s.Monarch = new HudAllegianceMember(0x50000010u, "Arthur", "King", 9, 0, true);
            s.Patron = s.Monarch;
            s.Vassals.Add(new HudAllegianceMember(0x50000020u, "Sora", "Jinin", 1, 1500, true));
            s.SelectedVassalId = 0x50000020u;

            var drawList = new UiDrawList();
            void Sync()
            {
                hud.Layout(1280, 720);
                hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            }
            void Click(uint id)
            {
                Sync();
                var el = hud.FindElement(id);
                Assert.IsNotNull(el, $"Missing element 0x{id:X8}.");
                var cx = el.Bounds.X + el.Bounds.Width / 2;
                var cy = el.Bounds.Y + el.Bounds.Height / 2;
                hud.HandleMouseMove(cx, cy);
                hud.HandleMouseDown(cx, cy);
                hud.HandleMouseUp();
                Sync();
            }

            // Allegiance: Kick selected vassal opens confirmation -> Enter sends BreakAllegianceRequested.
            uint kickedId = 0;
            hud.BreakAllegianceRequested = id => kickedId = id;
            Click(0x10000265u);
            Assert.IsTrue(hud.HasActiveConfirmation);
            hud.HandleChar('\r');
            Assert.AreEqual(0x50000020u, kickedId);

            // Fellowship tab (0x1000028E): Not-in-fellowship create flow.
            string createdName = null;
            bool createdShareXp = false;
            hud.CreateFellowshipRequested = (n, xp) =>
            {
                createdName = n;
                createdShareXp = xp;
            };
            Click(0x1000028Eu);
            s.FellowshipNameInput = "Holtburg Squad";
            Click(0x10000274u);
            Assert.AreEqual("Holtburg Squad", createdName);
            Assert.IsTrue(createdShareXp);

            // Fellowship in-fellowship flow: Open toggle and Quit leadership handoff.
            s.InFellowship = true;
            s.FellowshipName = "Holtburg Squad";
            s.FellowshipLeaderId = s.SelfId;
            s.Fellows.Add(new HudFellowEntry(s.SelfId, "Aldric", 50, 75, 200, 200, 300, 300, 150, 150));
            s.Fellows.Add(new HudFellowEntry(0x50000002u, "Bryn", 52, 75, 210, 210, 310, 310, 160, 160));
            bool? openSent = null;
            hud.SetFellowshipOpenRequested = o => openSent = o;
            Click(0x1000027Du);
            Assert.AreEqual(true, openSent);

            uint handedLeaderId = 0;
            bool? quitDisband = null;
            hud.AssignFellowshipLeaderRequested = id => handedLeaderId = id;
            hud.QuitFellowshipRequested = d => quitDisband = d;
            Click(0x1000027Cu);
            Assert.AreEqual(0x50000002u, handedLeaderId);
            Assert.AreEqual(false, quitDisband);

            // Friends tab (0x10000512): Tell online friend prefills chat, Add friend submits name.
            s.Friends.Add(new HudFriendEntry(0x50000030u, "Lyra", true));
            s.SelectedFriendId = 0x50000030u;
            Click(0x10000512u);
            Click(0x10000516u);
            Assert.IsTrue(hud.ChatFocused);
            StringAssert.StartsWith(hud.Chat.InputText, "@t Lyra, ");

            string addedFriend = null;
            hud.AddFriendRequested = n => addedFriend = n;
            s.FriendNameInput = "Kael";
            Click(0x10000514u);
            Assert.AreEqual("Kael", addedFriend);

            // Squelch tab (0x1000053B): Add account squelch & remove selected character squelch.
            string sqAcct = null;
            hud.SetAccountSquelchRequested = (add, n) =>
            {
                if (add)
                    sqAcct = n;
            };
            Click(0x1000053Bu);
            s.SquelchNameInput = "Spammer";
            Click(0x1000054Cu);
            Assert.AreEqual("Spammer", sqAcct);
        }
    }
}
