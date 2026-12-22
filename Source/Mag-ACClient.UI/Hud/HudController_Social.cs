using System;
using System.Globalization;

using ACE.Entity.Enum;

namespace Mag_ACClient.UI
{
    public sealed partial class HudController
    {
        private void BindSocialPanelElements(UiElement socialPage)
        {
            var closeBtn = socialPage.FindById(SocialCloseBtnId);
            if (closeBtn != null)
                closeBtn.Clicked = _ => ShowPanelsDock = false;

            socialAllegiancePageEl = socialPage.FindById(SocialAllegiancePageId);
            if (socialAllegiancePageEl != null)
            {
                allegVassalsListEl = socialAllegiancePageEl.FindById(AllegVassalsListId);
                allegVassalsScrollEl = socialAllegiancePageEl.FindById(AllegVassalsScrollId);
                allegIgnoreOptEl = socialAllegiancePageEl.FindById(AllegIgnoreOptId);
                allegSwearBtn = socialAllegiancePageEl.FindById(AllegSwearBtnId);
                allegBreakBtn = socialAllegiancePageEl.FindById(AllegBreakBtnId);
                allegKickBtn = socialAllegiancePageEl.FindById(AllegKickBtnId);
                if (allegVassalsListEl != null)
                {
                    allegVassalsListEl.ClipChildren = true;
                    allegVassalsListEl.CustomDraw = DrawSocialVassalsList;
                    allegVassalsListEl.Scrolled = (_, delta) => socialVassalScrollOffset = Math.Max(0, socialVassalScrollOffset - delta);
                }
                BindScrollbarArrows(allegVassalsScrollEl, () => socialVassalScrollOffset = Math.Max(0, socialVassalScrollOffset - 1), () => socialVassalScrollOffset++);
                if (allegIgnoreOptEl != null)
                {
                    if (string.IsNullOrWhiteSpace(allegIgnoreOptEl.Text))
                        allegIgnoreOptEl.Text = "Ignore Allegiance Requests";
                    allegIgnoreOptEl.Clicked = _ =>
                    {
                        Social.IgnoreAllegianceRequests = !Social.IgnoreAllegianceRequests;
                        CombatOptionToggled?.Invoke(CharacterOption.IgnoreAllegianceRequests, Social.IgnoreAllegianceRequests);
                    };
                }
                if (allegSwearBtn != null)
                    allegSwearBtn.Clicked = _ => TriggerSwearAllegiance();
                if (allegBreakBtn != null)
                    allegBreakBtn.Clicked = _ => TriggerBreakAllegiance();
                if (allegKickBtn != null)
                    allegKickBtn.Clicked = _ => TriggerKickVassal();
            }

            socialFellowshipPageEl = socialPage.FindById(SocialFellowshipPageId);
            if (socialFellowshipPageEl != null)
            {
                fellowNotInFrameEl = socialFellowshipPageEl.FindById(FellowNotInFrameId);
                fellowInFrameEl = socialFellowshipPageEl.FindById(FellowInFrameId);
                fellowNameEntryEl = socialFellowshipPageEl.FindById(FellowNameEntryId);
                fellowOptIgnoreEl = socialFellowshipPageEl.FindById(FellowOptIgnoreId);
                fellowOptAutoAcceptEl = socialFellowshipPageEl.FindById(FellowOptAutoAcceptId);
                fellowOptShareXpEl = socialFellowshipPageEl.FindById(FellowOptShareXpId);
                fellowOptShareLootEl = socialFellowshipPageEl.FindById(FellowOptShareLootId);
                fellowCreateBtn = socialFellowshipPageEl.FindById(FellowCreateBtnId);
                fellowListEl = socialFellowshipPageEl.FindById(FellowListId);
                fellowScrollEl = socialFellowshipPageEl.FindById(FellowScrollId);
                fellowLeaderBtn = socialFellowshipPageEl.FindById(FellowLeaderBtnId);
                fellowQuitBtn = socialFellowshipPageEl.FindById(FellowQuitBtnId);
                fellowOpenBtn = socialFellowshipPageEl.FindById(FellowOpenBtnId);
                fellowRecruitBtn = socialFellowshipPageEl.FindById(FellowRecruitBtnId);
                fellowDismissBtn = socialFellowshipPageEl.FindById(FellowDismissBtnId);
                fellowDisbandBtn = socialFellowshipPageEl.FindById(FellowDisbandBtnId);
                if (fellowNameEntryEl != null)
                {
                    if (fellowNameEntryEl.ImageTextureId == 0 && fellowNameEntryEl.BorderColor.A == 0)
                        fellowNameEntryEl.BorderColor = new UiColor(115, 96, 58, 220);
                    fellowNameEntryEl.Clicked = _ =>
                    {
                        BlurTextInputs(keepSocial: true);
                        socialFocusedInput = 1;
                    };
                }
                if (fellowOptIgnoreEl != null)
                {
                    if (string.IsNullOrWhiteSpace(fellowOptIgnoreEl.Text))
                        fellowOptIgnoreEl.Text = "Ignore Fellowship Requests";
                    fellowOptIgnoreEl.Clicked = _ =>
                    {
                        Social.IgnoreFellowshipRequests = !Social.IgnoreFellowshipRequests;
                        CombatOptionToggled?.Invoke(CharacterOption.IgnoreFellowshipRequests, Social.IgnoreFellowshipRequests);
                    };
                }
                if (fellowOptAutoAcceptEl != null)
                {
                    if (string.IsNullOrWhiteSpace(fellowOptAutoAcceptEl.Text))
                        fellowOptAutoAcceptEl.Text = "Automatically Accept Fellowship Requests";
                    fellowOptAutoAcceptEl.Clicked = _ =>
                    {
                        Social.AutoAcceptFellowship = !Social.AutoAcceptFellowship;
                        CombatOptionToggled?.Invoke(CharacterOption.AutomaticallyAcceptFellowshipRequests, Social.AutoAcceptFellowship);
                    };
                }
                if (fellowOptShareXpEl != null)
                {
                    if (string.IsNullOrWhiteSpace(fellowOptShareXpEl.Text))
                        fellowOptShareXpEl.Text = "Share Fellowship Experience and Luminance";
                    fellowOptShareXpEl.Clicked = _ =>
                    {
                        Social.ShareFellowshipXpOption = !Social.ShareFellowshipXpOption;
                        CombatOptionToggled?.Invoke(CharacterOption.ShareFellowshipExpAndLuminance, Social.ShareFellowshipXpOption);
                    };
                }
                if (fellowOptShareLootEl != null)
                {
                    if (string.IsNullOrWhiteSpace(fellowOptShareLootEl.Text))
                        fellowOptShareLootEl.Text = "Share Fellowship Loot";
                    fellowOptShareLootEl.Clicked = _ =>
                    {
                        Social.ShareFellowshipLootOption = !Social.ShareFellowshipLootOption;
                        CombatOptionToggled?.Invoke(CharacterOption.ShareFellowshipLoot, Social.ShareFellowshipLootOption);
                    };
                }
                if (fellowCreateBtn != null)
                    fellowCreateBtn.Clicked = _ => TriggerCreateFellowship();
                if (fellowListEl != null)
                {
                    fellowListEl.ClipChildren = true;
                    fellowListEl.CustomDraw = DrawSocialFellowsList;
                    fellowListEl.Scrolled = (_, delta) => socialFellowScrollOffset = Math.Max(0, socialFellowScrollOffset - delta);
                }
                BindScrollbarArrows(fellowScrollEl, () => socialFellowScrollOffset = Math.Max(0, socialFellowScrollOffset - 1), () => socialFellowScrollOffset++);
                if (fellowLeaderBtn != null)
                    fellowLeaderBtn.Clicked = _ => TriggerAssignFellowLeader();
                if (fellowQuitBtn != null)
                    fellowQuitBtn.Clicked = _ => TriggerQuitFellowship();
                if (fellowOpenBtn != null)
                    fellowOpenBtn.Clicked = _ =>
                    {
                        if (Social.InFellowship && Social.FellowshipLeaderId == Social.SelfId)
                            SetFellowshipOpenRequested?.Invoke(!Social.FellowshipIsOpen);
                    };
                if (fellowRecruitBtn != null)
                    fellowRecruitBtn.Clicked = _ => TriggerRecruitFellow();
                if (fellowDismissBtn != null)
                    fellowDismissBtn.Clicked = _ => TriggerDismissFellow();
                if (fellowDisbandBtn != null)
                    fellowDisbandBtn.Clicked = _ =>
                    {
                        if (Social.InFellowship && Social.FellowshipLeaderId == Social.SelfId)
                            QuitFellowshipRequested?.Invoke(true);
                    };
            }

            socialFriendsPageEl = socialPage.FindById(SocialFriendsPageId);
            if (socialFriendsPageEl != null)
            {
                friendsListEl = socialFriendsPageEl.FindById(FriendsListId);
                friendsScrollEl = socialFriendsPageEl.FindById(FriendsScrollId);
                friendsAppearOfflineEl = socialFriendsPageEl.FindById(FriendsAppearOfflineId);
                friendsTellBtn = socialFriendsPageEl.FindById(FriendsTellBtnId);
                friendsRemoveBtn = socialFriendsPageEl.FindById(FriendsRemoveBtnId);
                friendsNameEntryEl = socialFriendsPageEl.FindById(FriendsNameEntryId);
                friendsAddBtn = socialFriendsPageEl.FindById(FriendsAddBtnId);
                if (friendsListEl != null)
                {
                    friendsListEl.ClipChildren = true;
                    friendsListEl.CustomDraw = DrawSocialFriendsList;
                    friendsListEl.Scrolled = (_, delta) => socialFriendScrollOffset = Math.Max(0, socialFriendScrollOffset - delta);
                }
                BindScrollbarArrows(friendsScrollEl, () => socialFriendScrollOffset = Math.Max(0, socialFriendScrollOffset - 1), () => socialFriendScrollOffset++);
                if (friendsAppearOfflineEl != null)
                    friendsAppearOfflineEl.Clicked = _ =>
                    {
                        Social.AppearOffline = !Social.AppearOffline;
                        CombatOptionToggled?.Invoke(CharacterOption.AppearOffline, Social.AppearOffline);
                    };
                if (friendsTellBtn != null)
                    friendsTellBtn.Clicked = _ => TriggerTellFriend();
                if (friendsRemoveBtn != null)
                    friendsRemoveBtn.Clicked = _ =>
                    {
                        if (Social.SelectedFriendId != 0)
                            RemoveFriendRequested?.Invoke(Social.SelectedFriendId);
                    };
                if (friendsNameEntryEl != null)
                {
                    if (friendsNameEntryEl.ImageTextureId == 0 && friendsNameEntryEl.BorderColor.A == 0)
                        friendsNameEntryEl.BorderColor = new UiColor(115, 96, 58, 220);
                    friendsNameEntryEl.Clicked = _ =>
                    {
                        BlurTextInputs(keepSocial: true);
                        socialFocusedInput = 2;
                    };
                }
                if (friendsAddBtn != null)
                    friendsAddBtn.Clicked = _ => TriggerAddFriend();
            }

            socialSquelchPageEl = socialPage.FindById(SocialSquelchPageId);
            if (socialSquelchPageEl != null)
            {
                squelchListEl = socialSquelchPageEl.FindById(SquelchListId);
                squelchScrollEl = socialSquelchPageEl.FindById(SquelchScrollId);
                squelchRemoveBtn = socialSquelchPageEl.FindById(SquelchRemoveBtnId);
                squelchNameEntryEl = socialSquelchPageEl.FindById(SquelchNameEntryId);
                squelchCharBtn = socialSquelchPageEl.FindById(SquelchCharBtnId);
                squelchAccountBtn = socialSquelchPageEl.FindById(SquelchAccountBtnId);
                if (squelchListEl != null)
                {
                    squelchListEl.ClipChildren = true;
                    squelchListEl.CustomDraw = DrawSocialSquelchList;
                    squelchListEl.Scrolled = (_, delta) => socialSquelchScrollOffset = Math.Max(0, socialSquelchScrollOffset - delta);
                }
                BindScrollbarArrows(squelchScrollEl, () => socialSquelchScrollOffset = Math.Max(0, socialSquelchScrollOffset - 1), () => socialSquelchScrollOffset++);
                if (squelchRemoveBtn != null)
                    squelchRemoveBtn.Clicked = _ => TriggerRemoveSquelch();
                if (squelchNameEntryEl != null)
                {
                    if (squelchNameEntryEl.ImageTextureId == 0 && squelchNameEntryEl.BorderColor.A == 0)
                        squelchNameEntryEl.BorderColor = new UiColor(115, 96, 58, 220);
                    squelchNameEntryEl.Clicked = _ =>
                    {
                        BlurTextInputs(keepSocial: true);
                        socialFocusedInput = 3;
                    };
                }
                if (squelchCharBtn != null)
                    squelchCharBtn.Clicked = _ => TriggerAddSquelch(account: false);
                if (squelchAccountBtn != null)
                    squelchAccountBtn.Clicked = _ => TriggerAddSquelch(account: true);
            }
        }

        private void HandleSocialInputChar(char c)
        {
            if (c == '\x1B')
            {
                socialFocusedInput = 0;
                return;
            }
            if (c == '\r' || c == '\n')
            {
                if (socialFocusedInput == 1)
                    TriggerCreateFellowship();
                else if (socialFocusedInput == 2)
                    TriggerAddFriend();
                else if (socialFocusedInput == 3)
                    TriggerAddSquelch(account: false);
                socialFocusedInput = 0;
                return;
            }

            var current = socialFocusedInput switch
            {
                1 => Social.FellowshipNameInput,
                2 => Social.FriendNameInput,
                3 => Social.SquelchNameInput,
                _ => string.Empty
            };
            if (c == '\b')
            {
                if (current.Length > 0)
                    current = current.Substring(0, current.Length - 1);
            }
            else if (!char.IsControl(c) && current.Length < 40)
                current += c;
            else
                return;

            if (socialFocusedInput == 1)
                Social.FellowshipNameInput = current;
            else if (socialFocusedInput == 2)
                Social.FriendNameInput = current;
            else if (socialFocusedInput == 3)
                Social.SquelchNameInput = current;
        }

        private void SyncSocialPanels()
        {
            var socialOpen = ShowPanelsDock && ActiveTab == HudPanelTab.Social;
            var allegVisible = socialOpen && socialAllegiancePageEl != null && socialAllegiancePageEl.Visible;
            var fellowVisible = socialOpen && socialFellowshipPageEl != null && socialFellowshipPageEl.Visible;

            if (allegVisible != lastAllegiancePanelVisible)
            {
                lastAllegiancePanelVisible = allegVisible;
                AllegiancePanelVisibilityChanged?.Invoke(allegVisible);
            }
            if (fellowVisible != lastFellowshipPanelVisible)
            {
                lastFellowshipPanelVisible = fellowVisible;
                FellowshipPanelVisibilityChanged?.Invoke(fellowVisible);
            }

            if (!socialOpen)
                return;

            if (allegVisible)
                SyncAllegiancePage();
            if (fellowVisible)
                SyncFellowshipPage();
            if (socialFriendsPageEl != null && socialFriendsPageEl.Visible)
                SyncFriendsPage();
            if (socialSquelchPageEl != null && socialSquelchPageEl.Visible)
                SyncSquelchPage();
        }

        private void SyncAllegiancePage()
        {
            var s = Social;
            var nameEl = socialAllegiancePageEl.FindById(AllegPlayerNameId);
            if (nameEl != null)
                nameEl.Text = s.HasAllegiance ? s.AllegianceName : string.Empty;

            var followersEl = socialAllegiancePageEl.FindById(AllegPlayerFollowersId);
            if (followersEl != null)
                followersEl.Text = $"Followers: {(s.HasAllegiance ? s.TotalVassals : 0u)}";

            var rankEl = socialAllegiancePageEl.FindById(AllegPlayerRankId);
            if (rankEl != null)
            {
                if (!s.HasAllegiance)
                {
                    rankEl.Text = "Rank: [0]";
                    if (rankEl.HasState(UiElement.StateNormal))
                        rankEl.SetState(UiElement.StateNormal);
                }
                else if (s.PlayerBuffedRank > s.PlayerRank)
                {
                    var diff = s.PlayerBuffedRank - s.PlayerRank;
                    rankEl.Text = $"Rank: {s.PlayerRankTitle} [{s.PlayerBuffedRank} (+{diff})]";
                    if (rankEl.HasState(AllegRankStateBuffed))
                        rankEl.SetState(AllegRankStateBuffed);
                }
                else
                {
                    rankEl.Text = $"Rank: {s.PlayerRankTitle} [{s.PlayerRank}]";
                    if (rankEl.HasState(UiElement.StateNormal))
                        rankEl.SetState(UiElement.StateNormal);
                }
            }

            var monarchField = socialAllegiancePageEl.FindById(AllegMonarchFieldId);
            var patronField = socialAllegiancePageEl.FindById(AllegPatronFieldId);
            var showMonarch = s.Monarch.HasValue && s.Monarch.Value.CharacterId != s.SelfId;
            var patronIsMonarch = showMonarch && s.Patron.HasValue && s.Patron.Value.CharacterId == s.Monarch.Value.CharacterId;
            if (monarchField != null)
            {
                monarchField.Visible = showMonarch;
                if (showMonarch)
                {
                    var m = s.Monarch.Value;
                    var state = m.IsOnline ? UiElement.StateNormal : UiElement.StateDisabled;
                    if (monarchField.HasState(state))
                        monarchField.SetState(state);
                    var lbl = monarchField.FindById(AllegMonarchLabelId);
                    if (lbl != null)
                        lbl.Text = patronIsMonarch ? "PATRON/MONARCH" : "MONARCH";
                    var mName = monarchField.FindById(AllegMonarchNameId);
                    if (mName != null)
                        mName.Text = string.IsNullOrEmpty(m.RankTitle) ? m.Name : $"{m.RankTitle} {m.Name}";
                    var mFol = monarchField.FindById(AllegMonarchFollowersId);
                    if (mFol != null)
                        mFol.Text = $"Followers: {(s.TotalMembers > 0 ? s.TotalMembers - 1 : 0)}";
                    var xpFrame = monarchField.FindById(AllegXpFrameId);
                    if (xpFrame != null)
                    {
                        xpFrame.Visible = patronIsMonarch;
                        var xpVal = xpFrame.FindById(AllegXpValId);
                        if (xpVal != null)
                            xpVal.Text = s.PlayerCpTithed.ToString("N0", CultureInfo.InvariantCulture);
                    }
                }
            }

            var showPatron = s.Patron.HasValue && !patronIsMonarch;
            if (patronField != null)
            {
                patronField.Visible = showPatron;
                if (showPatron)
                {
                    var p = s.Patron.Value;
                    var state = p.IsOnline ? UiElement.StateNormal : UiElement.StateDisabled;
                    if (patronField.HasState(state))
                        patronField.SetState(state);
                    var pLabel = patronField.FindById(AllegPatronLabelId);
                    if (pLabel != null)
                        pLabel.Text = "PATRON";
                    var pName = patronField.FindById(AllegPatronNameId);
                    if (pName != null)
                        pName.Text = string.IsNullOrEmpty(p.RankTitle) ? p.Name : $"{p.RankTitle} {p.Name}";
                    var xpFrame = patronField.FindById(AllegXpFrameId);
                    if (xpFrame != null)
                    {
                        xpFrame.Visible = true;
                        var xpVal = xpFrame.FindById(AllegXpValId);
                        if (xpVal != null)
                            xpVal.Text = s.PlayerCpTithed.ToString("N0", CultureInfo.InvariantCulture);
                    }
                }
            }

            if (s.SelectedVassalId != 0 && !s.Vassals.Exists(v => v.CharacterId == s.SelectedVassalId))
                s.SelectedVassalId = 0;

            SyncButtonSelected(allegIgnoreOptEl, s.IgnoreAllegianceRequests);

            // Retail keeps Allegiance Swear/Break/Kick buttons in normal crimson state even without a target or patron.
            allegSwearBtn?.SyncButtonState(true, ReferenceEquals(hoveredElement, allegSwearBtn), ReferenceEquals(pressedElement, allegSwearBtn));
            allegBreakBtn?.SyncButtonState(true, ReferenceEquals(hoveredElement, allegBreakBtn), ReferenceEquals(pressedElement, allegBreakBtn));
            allegKickBtn?.SyncButtonState(true, ReferenceEquals(hoveredElement, allegKickBtn), ReferenceEquals(pressedElement, allegKickBtn));
        }

        private void SyncFellowshipPage()
        {
            var s = Social;
            if (fellowNotInFrameEl != null)
                fellowNotInFrameEl.Visible = !s.InFellowship;
            if (fellowInFrameEl != null)
                fellowInFrameEl.Visible = s.InFellowship;

            if (!s.InFellowship)
            {
                if (fellowNameEntryEl != null)
                {
                    fellowNameEntryEl.Text = s.FellowshipNameInput;
                    fellowNameEntryEl.CaretVisible = socialFocusedInput == 1;
                    fellowNameEntryEl.CaretIndex = s.FellowshipNameInput.Length;
                }
                SyncButtonSelected(fellowOptIgnoreEl, s.IgnoreFellowshipRequests);
                SyncButtonSelected(fellowOptAutoAcceptEl, s.AutoAcceptFellowship);
                SyncButtonSelected(fellowOptShareXpEl, s.ShareFellowshipXpOption);
                SyncButtonSelected(fellowOptShareLootEl, s.ShareFellowshipLootOption);
                fellowCreateBtn?.SyncButtonState(true, ReferenceEquals(hoveredElement, fellowCreateBtn), ReferenceEquals(pressedElement, fellowCreateBtn));
                return;
            }

            var titleEl = socialFellowshipPageEl.FindById(FellowTitleNameId);
            if (titleEl != null)
                titleEl.Text = s.FellowshipName;

            // Retail gmFellowshipUI.c:796-848: world selection syncs SelectedFellowId when selecting a fellow.
            if (s.WorldTargetId != 0 && s.Fellows.Exists(f => f.CharacterId == s.WorldTargetId))
                s.SelectedFellowId = s.WorldTargetId;
            else if (s.SelectedFellowId != 0 && !s.Fellows.Exists(f => f.CharacterId == s.SelectedFellowId))
                s.SelectedFellowId = 0;

            var isLeader = s.FellowshipLeaderId != 0 && s.FellowshipLeaderId == s.SelfId;
            var hasOtherSelected = s.SelectedFellowId != 0 && s.SelectedFellowId != s.SelfId;
            var targetAlreadyIn = s.WorldTargetId != 0 && s.Fellows.Exists(f => f.CharacterId == s.WorldTargetId);
            var canRecruit = (isLeader || s.FellowshipIsOpen) && s.IsWorldTargetPlayer && s.WorldTargetId != 0 && s.WorldTargetId != s.SelfId && !targetAlreadyIn && s.Fellows.Count < HudSocialState.MaxFellows;

            fellowLeaderBtn?.SyncButtonState(isLeader && hasOtherSelected, ReferenceEquals(hoveredElement, fellowLeaderBtn), ReferenceEquals(pressedElement, fellowLeaderBtn));
            fellowQuitBtn?.SyncButtonState(true, ReferenceEquals(hoveredElement, fellowQuitBtn), ReferenceEquals(pressedElement, fellowQuitBtn));
            if (fellowOpenBtn != null)
            {
                fellowOpenBtn.Text = s.FellowshipIsOpen ? "Close" : "Open";
                fellowOpenBtn.SyncButtonState(isLeader, ReferenceEquals(hoveredElement, fellowOpenBtn), ReferenceEquals(pressedElement, fellowOpenBtn));
            }
            fellowRecruitBtn?.SyncButtonState(canRecruit, ReferenceEquals(hoveredElement, fellowRecruitBtn), ReferenceEquals(pressedElement, fellowRecruitBtn));
            fellowDismissBtn?.SyncButtonState(isLeader && hasOtherSelected, ReferenceEquals(hoveredElement, fellowDismissBtn), ReferenceEquals(pressedElement, fellowDismissBtn));
            fellowDisbandBtn?.SyncButtonState(isLeader, ReferenceEquals(hoveredElement, fellowDisbandBtn), ReferenceEquals(pressedElement, fellowDisbandBtn));
        }

        private void SyncFriendsPage()
        {
            var s = Social;
            if (s.SelectedFriendId != 0 && !s.Friends.Exists(f => f.CharacterId == s.SelectedFriendId))
                s.SelectedFriendId = 0;

            if (friendsNameEntryEl != null)
            {
                friendsNameEntryEl.Text = s.FriendNameInput;
                friendsNameEntryEl.CaretVisible = socialFocusedInput == 2;
                friendsNameEntryEl.CaretIndex = s.FriendNameInput.Length;
            }
            SyncButtonSelected(friendsAppearOfflineEl, s.AppearOffline);

            var selIdx = s.Friends.FindIndex(f => f.CharacterId == s.SelectedFriendId);
            var canTell = selIdx >= 0 && s.Friends[selIdx].IsOnline;
            var canRemove = selIdx >= 0;
            friendsTellBtn?.SyncButtonState(canTell, ReferenceEquals(hoveredElement, friendsTellBtn), ReferenceEquals(pressedElement, friendsTellBtn));
            friendsRemoveBtn?.SyncButtonState(canRemove, ReferenceEquals(hoveredElement, friendsRemoveBtn), ReferenceEquals(pressedElement, friendsRemoveBtn));
            friendsAddBtn?.SyncButtonState(true, ReferenceEquals(hoveredElement, friendsAddBtn), ReferenceEquals(pressedElement, friendsAddBtn));
        }

        private void SyncSquelchPage()
        {
            var s = Social;
            if (s.SelectedSquelchIndex < 0 || s.SelectedSquelchIndex >= s.Squelches.Count)
                s.SelectedSquelchIndex = -1;

            if (squelchNameEntryEl != null)
            {
                squelchNameEntryEl.Text = s.SquelchNameInput;
                squelchNameEntryEl.CaretVisible = socialFocusedInput == 3;
                squelchNameEntryEl.CaretIndex = s.SquelchNameInput.Length;
            }

            var canRemove = s.SelectedSquelchIndex >= 0;
            squelchRemoveBtn?.SyncButtonState(canRemove, ReferenceEquals(hoveredElement, squelchRemoveBtn), ReferenceEquals(pressedElement, squelchRemoveBtn));
            squelchCharBtn?.SyncButtonState(true, ReferenceEquals(hoveredElement, squelchCharBtn), ReferenceEquals(pressedElement, squelchCharBtn));
            squelchAccountBtn?.SyncButtonState(true, ReferenceEquals(hoveredElement, squelchAccountBtn), ReferenceEquals(pressedElement, squelchAccountBtn));
        }

        private void TriggerSwearAllegiance()
        {
            var s = Social;
            if (s.Patron.HasValue || !s.IsWorldTargetPlayer || s.WorldTargetId == 0 || s.WorldTargetId == s.SelfId || s.WorldTargetInAllegiance)
                return;

            var targetId = s.WorldTargetId;
            var targetName = string.IsNullOrEmpty(s.WorldTargetName) ? "this player" : s.WorldTargetName;
            ShowLocalConfirmation($"Are you sure you want to swear allegiance to {targetName}?", accepted =>
            {
                if (accepted)
                    SwearAllegianceRequested?.Invoke(targetId);
            });
        }

        private void TriggerBreakAllegiance()
        {
            if (!Social.Patron.HasValue)
                return;

            var patron = Social.Patron.Value;
            ShowLocalConfirmation($"Are you sure you want to break allegiance from {patron.Name}?", accepted =>
            {
                if (accepted)
                    BreakAllegianceRequested?.Invoke(patron.CharacterId);
            });
        }

        private void TriggerKickVassal()
        {
            var idx = Social.Vassals.FindIndex(v => v.CharacterId == Social.SelectedVassalId);
            if (idx < 0)
                return;

            var vassal = Social.Vassals[idx];
            ShowLocalConfirmation($"Are you sure you wish to kick {vassal.Name} from your allegiance?", accepted =>
            {
                if (accepted)
                    BreakAllegianceRequested?.Invoke(vassal.CharacterId);
            });
        }

        private void TriggerCreateFellowship()
        {
            var name = Social.FellowshipNameInput.Trim();
            if (string.IsNullOrEmpty(name))
                return;

            CreateFellowshipRequested?.Invoke(name, Social.ShareFellowshipXpOption);
            Social.FellowshipNameInput = string.Empty;
        }

        private void TriggerAssignFellowLeader()
        {
            var s = Social;
            if (!s.InFellowship || s.FellowshipLeaderId != s.SelfId || s.SelectedFellowId == 0 || s.SelectedFellowId == s.SelfId)
                return;

            AssignFellowshipLeaderRequested?.Invoke(s.SelectedFellowId);
        }

        private void TriggerQuitFellowship()
        {
            var s = Social;
            if (!s.InFellowship)
                return;

            // Retail passes leadership to the first non-leader fellow before quitting so the fellowship survives.
            if (s.FellowshipLeaderId == s.SelfId)
                for (var i = 0; i < s.Fellows.Count; i++)
                    if (s.Fellows[i].CharacterId != s.SelfId)
                    {
                        AssignFellowshipLeaderRequested?.Invoke(s.Fellows[i].CharacterId);
                        break;
                    }

            QuitFellowshipRequested?.Invoke(false);
        }

        private void TriggerRecruitFellow()
        {
            var s = Social;
            if (!s.InFellowship || !s.IsWorldTargetPlayer || s.WorldTargetId == 0 || s.WorldTargetId == s.SelfId)
                return;
            if (s.FellowshipLeaderId != s.SelfId && !s.FellowshipIsOpen)
                return;
            if (s.Fellows.Count >= HudSocialState.MaxFellows || s.Fellows.Exists(f => f.CharacterId == s.WorldTargetId))
                return;

            RecruitFellowRequested?.Invoke(s.WorldTargetId);
        }

        private void TriggerDismissFellow()
        {
            var s = Social;
            if (!s.InFellowship || s.FellowshipLeaderId != s.SelfId || s.SelectedFellowId == 0 || s.SelectedFellowId == s.SelfId)
                return;

            DismissFellowRequested?.Invoke(s.SelectedFellowId);
        }

        private void TriggerTellFriend()
        {
            var idx = Social.Friends.FindIndex(f => f.CharacterId == Social.SelectedFriendId);
            if (idx < 0 || !Social.Friends[idx].IsOnline)
                return;

            BlurTextInputs(keepChat: true);
            Chat.BeginTell(Social.Friends[idx].Name);
            ChatFocused = true;
        }

        private void TriggerAddFriend()
        {
            var name = Social.FriendNameInput.Trim();
            if (string.IsNullOrEmpty(name))
                return;
            if (Social.Friends.Count >= HudSocialState.MaxFriends)
            {
                // Retail gmFriendsUI::Request_AddFriend emits WeenieError 0x561 when the 100-friend cap is reached.
                AddChatMessage("Your friends list is full.", ChatManager.GetChannelColor(ChatMessageType.System), ChatMessageType.System);
                return;
            }

            AddFriendRequested?.Invoke(name);
            Social.FriendNameInput = string.Empty;
        }

        private void TriggerAddSquelch(bool account)
        {
            var name = Social.SquelchNameInput.Trim();
            if (string.IsNullOrEmpty(name) || Social.Squelches.Count >= HudSocialState.MaxSquelches)
                return;

            if (account)
                SetAccountSquelchRequested?.Invoke(true, name);
            else
                SetCharacterSquelchRequested?.Invoke(true, 0u, name);
            Social.SquelchNameInput = string.Empty;
        }

        private void TriggerRemoveSquelch()
        {
            if (Social.SelectedSquelchIndex < 0 || Social.SelectedSquelchIndex >= Social.Squelches.Count)
                return;

            var entry = Social.Squelches[Social.SelectedSquelchIndex];
            if (entry.IsAccount)
                SetAccountSquelchRequested?.Invoke(false, entry.Name);
            else
                SetCharacterSquelchRequested?.Invoke(false, entry.CharacterId, entry.Name);
        }

        private void DrawSocialVassalsList(UiElement el, UiDrawList list, UiRect clip)
        {
            var font = currentFontResolver?.Invoke(DefaultFontId);
            var vassals = Social.Vassals;
            if (font == null || vassals.Count == 0)
            {
                if (allegVassalsScrollEl != null)
                    allegVassalsScrollEl.Visible = false;
                return;
            }

            const int RowH = 26;
            var visibleRows = Math.Max(1, el.Bounds.Height / RowH);
            var maxScroll = Math.Max(0, vassals.Count - visibleRows);
            socialVassalScrollOffset = Math.Clamp(socialVassalScrollOffset, 0, maxScroll);
            if (allegVassalsScrollEl != null)
            {
                allegVassalsScrollEl.Visible = maxScroll > 0;
                if (maxScroll > 0)
                    UiElement.SyncVerticalScrollbarThumb(allegVassalsScrollEl, socialVassalScrollOffset, maxScroll);
            }

            var y = el.Bounds.Y + 2;
            for (var i = socialVassalScrollOffset; i < vassals.Count && y + RowH <= el.Bounds.Bottom; i++)
            {
                var v = vassals[i];
                var rowRect = new UiRect(el.Bounds.X + 2, y, Math.Max(0, el.Bounds.Width - 4), RowH);
                var selected = Social.SelectedVassalId == v.CharacterId;
                if (selected)
                    list.AddSolid(rowRect, new UiColor(72, 62, 34, 215), clip);

                var label = string.IsNullOrEmpty(v.RankTitle) ? v.Name : $"{v.RankTitle} {v.Name}";
                if (!v.IsOnline)
                    label += " (Offline)";
                var xpText = v.CpTithed.ToString("N0", CultureInfo.InvariantCulture);
                var xpW = Math.Max(52, font.Measure(xpText, 96, oneLine: true).Width + 4);
                var nameW = Math.Max(20, rowRect.Width - xpW - 8);
                var color = selected ? new UiColor(255, 240, 175, 255) : v.IsOnline ? UiColor.White : new UiColor(160, 160, 165, 255);
                font.EmitText(list, label, rowRect.X + 4, y + 5, nameW, color, UiColor.Black, clip, oneLine: true);
                font.EmitText(list, xpText, rowRect.Right - xpW - 2, y + 5, xpW, new UiColor(225, 210, 160, 255), UiColor.Black, clip, horizontalJustification: 3u, oneLine: true);

                var clipped = rowRect.Intersect(clip);
                if (!clipped.IsEmpty)
                    visibleSocialVassalRows.Add((clipped, v.CharacterId));
                y += RowH;
            }
        }

        private void DrawSocialFellowsList(UiElement el, UiDrawList list, UiRect clip)
        {
            var font = currentFontResolver?.Invoke(DefaultFontId);
            var fellows = Social.Fellows;
            if (font == null || fellows.Count == 0)
            {
                if (fellowScrollEl != null)
                    fellowScrollEl.Visible = false;
                return;
            }

            const int RowH = 34;
            var visibleRows = Math.Max(1, el.Bounds.Height / RowH);
            var maxScroll = Math.Max(0, fellows.Count - visibleRows);
            socialFellowScrollOffset = Math.Clamp(socialFellowScrollOffset, 0, maxScroll);
            if (fellowScrollEl != null)
            {
                fellowScrollEl.Visible = maxScroll > 0;
                if (maxScroll > 0)
                    UiElement.SyncVerticalScrollbarThumb(fellowScrollEl, socialFellowScrollOffset, maxScroll);
            }

            var y = el.Bounds.Y + 2;
            for (var i = socialFellowScrollOffset; i < fellows.Count && y + RowH <= el.Bounds.Bottom; i++)
            {
                var f = fellows[i];
                var rowRect = new UiRect(el.Bounds.X + 2, y, Math.Max(0, el.Bounds.Width - 4), RowH);
                var selected = Social.SelectedFellowId == f.CharacterId;
                if (selected)
                    list.AddSolid(rowRect, new UiColor(72, 62, 34, 215), clip);

                var isLeader = f.CharacterId == Social.FellowshipLeaderId;
                var nameText = isLeader ? $"* {f.Name}" : f.Name;
                var statsText = $"{f.Level}/{f.XpPercent}%";
                var statsW = Math.Max(54, font.Measure(statsText, 84, oneLine: true).Width + 4);
                var nameW = Math.Max(20, rowRect.Width - statsW - 8);
                var nameColor = selected ? new UiColor(255, 240, 175, 255) : isLeader ? new UiColor(255, 225, 130, 255) : UiColor.White;
                font.EmitText(list, nameText, rowRect.X + 4, y + 2, nameW, nameColor, UiColor.Black, clip, oneLine: true);
                font.EmitText(list, statsText, rowRect.Right - statsW - 2, y + 2, statsW, new UiColor(215, 225, 240, 255), UiColor.Black, clip, horizontalJustification: 3u, oneLine: true);

                var barY = y + 19;
                var barGap = 4;
                var barW = Math.Max(24, (rowRect.Width - 8 - barGap * 2) / 3);
                DrawFellowVitalBar(list, font, new UiRect(rowRect.X + 4, barY, barW, 12), f.Health, f.MaxHealth, new UiColor(180, 32, 32, 235), clip);
                DrawFellowVitalBar(list, font, new UiRect(rowRect.X + 4 + barW + barGap, barY, barW, 12), f.Stamina, f.MaxStamina, new UiColor(185, 145, 28, 235), clip);
                DrawFellowVitalBar(list, font, new UiRect(rowRect.X + 4 + (barW + barGap) * 2, barY, barW, 12), f.Mana, f.MaxMana, new UiColor(36, 95, 195, 235), clip);

                var clipped = rowRect.Intersect(clip);
                if (!clipped.IsEmpty)
                    visibleSocialFellowRows.Add((clipped, f.CharacterId));
                y += RowH;
            }
        }

        private static void DrawFellowVitalBar(UiDrawList list, UiFont font, UiRect rect, uint current, uint max, UiColor fill, UiRect clip)
        {
            list.AddSolid(rect, new UiColor(24, 24, 28, 220), clip);
            if (max > 0 && current > 0)
            {
                var frac = Math.Clamp(current / (float)max, 0f, 1f);
                var w = (int)MathF.Round(rect.Width * frac);
                if (w > 0)
                    list.AddSolid(new UiRect(rect.X, rect.Y, w, rect.Height), fill, clip);
            }
            // Retail gmFellowshipUI.c:617-794: vital bars display cur/max text overlay.
            if (font != null && max > 0)
                font.EmitText(list, $"{current}/{max}", rect.X + 2, rect.Y - 1, Math.Max(0, rect.Width - 4), UiColor.White, UiColor.Black, clip, horizontalJustification: 2u, oneLine: true);
        }

        private void DrawSocialFriendsList(UiElement el, UiDrawList list, UiRect clip)
        {
            var font = currentFontResolver?.Invoke(DefaultFontId);
            var friends = Social.Friends;
            if (font == null || friends.Count == 0)
            {
                if (friendsScrollEl != null)
                    friendsScrollEl.Visible = false;
                return;
            }

            const int RowH = 22;
            var visibleRows = Math.Max(1, el.Bounds.Height / RowH);
            var maxScroll = Math.Max(0, friends.Count - visibleRows);
            socialFriendScrollOffset = Math.Clamp(socialFriendScrollOffset, 0, maxScroll);
            if (friendsScrollEl != null)
            {
                friendsScrollEl.Visible = maxScroll > 0;
                if (maxScroll > 0)
                    UiElement.SyncVerticalScrollbarThumb(friendsScrollEl, socialFriendScrollOffset, maxScroll);
            }

            var y = el.Bounds.Y + 2;
            for (var i = socialFriendScrollOffset; i < friends.Count && y + RowH <= el.Bounds.Bottom; i++)
            {
                var f = friends[i];
                var rowRect = new UiRect(el.Bounds.X + 2, y, Math.Max(0, el.Bounds.Width - 4), RowH);
                var selected = Social.SelectedFriendId == f.CharacterId;
                if (selected)
                    list.AddSolid(rowRect, new UiColor(72, 62, 34, 215), clip);

                var statusText = f.IsOnline ? "Online" : "Offline";
                var statusColor = f.IsOnline ? new UiColor(125, 235, 130, 255) : new UiColor(150, 150, 155, 255);
                var statusW = 56;
                var nameW = Math.Max(20, rowRect.Width - statusW - 8);
                var nameColor = selected ? new UiColor(255, 240, 175, 255) : f.IsOnline ? UiColor.White : new UiColor(165, 165, 170, 255);
                font.EmitText(list, f.Name, rowRect.X + 4, y + 3, nameW, nameColor, UiColor.Black, clip, oneLine: true);
                font.EmitText(list, statusText, rowRect.Right - statusW - 2, y + 3, statusW, statusColor, UiColor.Black, clip, horizontalJustification: 3u, oneLine: true);

                var clipped = rowRect.Intersect(clip);
                if (!clipped.IsEmpty)
                    visibleSocialFriendRows.Add((clipped, f.CharacterId));
                y += RowH;
            }
        }

        private void DrawSocialSquelchList(UiElement el, UiDrawList list, UiRect clip)
        {
            var font = currentFontResolver?.Invoke(DefaultFontId);
            var squelches = Social.Squelches;
            if (font == null || squelches.Count == 0)
            {
                if (squelchScrollEl != null)
                    squelchScrollEl.Visible = false;
                return;
            }

            const int RowH = 22;
            var visibleRows = Math.Max(1, el.Bounds.Height / RowH);
            var maxScroll = Math.Max(0, squelches.Count - visibleRows);
            socialSquelchScrollOffset = Math.Clamp(socialSquelchScrollOffset, 0, maxScroll);
            if (squelchScrollEl != null)
            {
                squelchScrollEl.Visible = maxScroll > 0;
                if (maxScroll > 0)
                    UiElement.SyncVerticalScrollbarThumb(squelchScrollEl, socialSquelchScrollOffset, maxScroll);
            }

            var y = el.Bounds.Y + 2;
            for (var i = socialSquelchScrollOffset; i < squelches.Count && y + RowH <= el.Bounds.Bottom; i++)
            {
                var sq = squelches[i];
                var rowRect = new UiRect(el.Bounds.X + 2, y, Math.Max(0, el.Bounds.Width - 4), RowH);
                var selected = Social.SelectedSquelchIndex == i;
                if (selected)
                    list.AddSolid(rowRect, new UiColor(72, 62, 34, 215), clip);

                var tag = sq.IsAccount ? "Account" : "Character";
                var tagColor = sq.IsAccount ? new UiColor(255, 180, 120, 255) : new UiColor(195, 205, 220, 255);
                var tagW = 68;
                var nameW = Math.Max(20, rowRect.Width - tagW - 8);
                var nameColor = selected ? new UiColor(255, 240, 175, 255) : UiColor.White;
                font.EmitText(list, sq.Name, rowRect.X + 4, y + 3, nameW, nameColor, UiColor.Black, clip, oneLine: true);
                font.EmitText(list, tag, rowRect.Right - tagW - 2, y + 3, tagW, tagColor, UiColor.Black, clip, horizontalJustification: 3u, oneLine: true);

                var clipped = rowRect.Intersect(clip);
                if (!clipped.IsEmpty)
                    visibleSocialSquelchRows.Add((clipped, i));
                y += RowH;
            }
        }
    }
}
