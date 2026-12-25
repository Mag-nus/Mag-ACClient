using System;
using System.Collections.Generic;
using System.Globalization;

using ACE.Entity.Enum;

namespace Mag_ACClient.UI
{
    public sealed partial class HudController
    {
        private uint fellowSelectionTarget;
        private readonly Dictionary<string, Action<bool>> openQuestions = new Dictionary<string, Action<bool>>();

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
                    allegVassalsListEl.ClipChildren = true;
                BindScroll(allegVassalsListEl, allegVassalsScrollEl, socialVassalScroll);
                if (allegIgnoreOptEl != null)
                {
                    SetSocialOptionText(allegIgnoreOptEl, "ID_PlayerOption_IgnoreAllegianceRequests", "Ignore Allegiance Requests");
                    allegIgnoreOptEl.Clicked = _ =>
                    {
                        Social.IgnoreAllegianceRequests = !Social.IgnoreAllegianceRequests;
                        ChangeCharacterOption(CharacterOption.IgnoreAllegianceRequests, Social.IgnoreAllegianceRequests);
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
                }
                if (fellowOptIgnoreEl != null)
                {
                    SetSocialOptionText(fellowOptIgnoreEl, "ID_PlayerOption_IgnoreFellowshipRequests", "Ignore Fellowship Requests");
                    fellowOptIgnoreEl.Clicked = _ =>
                    {
                        Social.IgnoreFellowshipRequests = !Social.IgnoreFellowshipRequests;
                        ChangeCharacterOption(CharacterOption.IgnoreFellowshipRequests, Social.IgnoreFellowshipRequests);
                    };
                }
                if (fellowOptAutoAcceptEl != null)
                {
                    SetSocialOptionText(fellowOptAutoAcceptEl, "ID_PlayerOption_FellowshipAutoAcceptRequests", "Automatically Accept Fellowship Requests");
                    fellowOptAutoAcceptEl.Clicked = _ =>
                    {
                        Social.AutoAcceptFellowship = !Social.AutoAcceptFellowship;
                        ChangeCharacterOption(CharacterOption.AutomaticallyAcceptFellowshipRequests, Social.AutoAcceptFellowship);
                    };
                }
                if (fellowOptShareXpEl != null)
                {
                    SetSocialOptionText(fellowOptShareXpEl, "ID_PlayerOption_FellowshipShareXP", "Share Fellowship Experience and Luminance");
                    fellowOptShareXpEl.Clicked = _ =>
                    {
                        Social.ShareFellowshipXpOption = !Social.ShareFellowshipXpOption;
                        ChangeCharacterOption(CharacterOption.ShareFellowshipExpAndLuminance, Social.ShareFellowshipXpOption);
                    };
                }
                if (fellowOptShareLootEl != null)
                {
                    SetSocialOptionText(fellowOptShareLootEl, "ID_PlayerOption_FellowshipShareLoot", "Share Fellowship Loot");
                    fellowOptShareLootEl.Clicked = _ =>
                    {
                        Social.ShareFellowshipLootOption = !Social.ShareFellowshipLootOption;
                        ChangeCharacterOption(CharacterOption.ShareFellowshipLoot, Social.ShareFellowshipLootOption);
                    };
                }
                if (fellowCreateBtn != null)
                    fellowCreateBtn.Clicked = _ => TriggerCreateFellowship();
                if (fellowListEl != null)
                    fellowListEl.ClipChildren = true;
                BindScroll(fellowListEl, fellowScrollEl, socialFellowScroll);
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
                    friendsListEl.ClipChildren = true;
                BindScroll(friendsListEl, friendsScrollEl, socialFriendScroll);
                if (friendsAppearOfflineEl != null)
                    friendsAppearOfflineEl.Clicked = _ =>
                    {
                        Social.AppearOffline = !Social.AppearOffline;
                        ChangeCharacterOption(CharacterOption.AppearOffline, Social.AppearOffline);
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
                    squelchListEl.ClipChildren = true;
                BindScroll(squelchListEl, squelchScrollEl, socialSquelchScroll);
                if (squelchRemoveBtn != null)
                    squelchRemoveBtn.Clicked = _ => TriggerRemoveSquelch();
                if (squelchNameEntryEl != null)
                {
                    if (squelchNameEntryEl.ImageTextureId == 0 && squelchNameEntryEl.BorderColor.A == 0)
                        squelchNameEntryEl.BorderColor = new UiColor(115, 96, 58, 220);
                }
                if (squelchCharBtn != null)
                    squelchCharBtn.Clicked = _ => TriggerAddSquelch(account: false);
                if (squelchAccountBtn != null)
                    squelchAccountBtn.Clicked = _ => TriggerAddSquelch(account: true);
            }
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
                followersEl.Text = FollowersText(s.HasAllegiance ? s.TotalVassals : 0u);

            var rankEl = socialAllegiancePageEl.FindById(AllegPlayerRankId);
            if (rankEl != null)
            {
                if (!s.HasAllegiance)
                {
                    rankEl.Text = SocialString("ID_Allegiance_Rank", "Rank:  [0]", string.Empty, "0");
                    if (rankEl.HasState(UiElement.StateNormal))
                        rankEl.SetState(UiElement.StateNormal);
                }
                else if (s.PlayerBuffedRank != s.PlayerRank)
                {
                    var diff = s.PlayerBuffedRank - s.PlayerRank;
                    rankEl.Text = SocialString("ID_Allegiance_RankBuffed", $"Rank: {s.PlayerRankTitle} [{s.PlayerBuffedRank} (+{diff})]", s.PlayerRankTitle, $"{s.PlayerBuffedRank}", $"{diff}");
                    if (rankEl.HasState(AllegRankStateBuffed))
                        rankEl.SetState(AllegRankStateBuffed);
                }
                else
                {
                    rankEl.Text = SocialString("ID_Allegiance_Rank", $"Rank: {s.PlayerRankTitle} [{s.PlayerRank}]", s.PlayerRankTitle, $"{s.PlayerRank}");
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
                        lbl.Text = patronIsMonarch
                            ? ChatString("ID_Allegiance_PatronSlashMonarchLabel", "PATRON/MONARCH")
                            : ChatString("ID_Allegiance_MonarchLabel", "MONARCH");
                    var mName = monarchField.FindById(AllegMonarchNameId);
                    if (mName != null)
                        mName.Text = string.IsNullOrEmpty(m.RankTitle) ? m.Name : $"{m.RankTitle} {m.Name}";
                    var mFol = monarchField.FindById(AllegMonarchFollowersId);
                    if (mFol != null)
                        mFol.Text = FollowersText(s.TotalMembers > 0 ? s.TotalMembers - 1 : 0);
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

            // retail: gmAllegianceUI::UpdateSwearButton, UpdateBreakButton and the kick button's selection
            allegSwearBtn?.SyncButtonState(CanSwear(), ReferenceEquals(hoveredElement, allegSwearBtn), ReferenceEquals(pressedElement, allegSwearBtn));
            allegBreakBtn?.SyncButtonState(s.Patron.HasValue, ReferenceEquals(hoveredElement, allegBreakBtn), ReferenceEquals(pressedElement, allegBreakBtn));
            SyncListRows(allegVassalsListEl, allegVassalsScrollEl, socialVassalScroll, s.Vassals, 
                v => v.CharacterId == s.SelectedVassalId, (row, v) =>
                {
                    SetChildText(row, VassalRowNameId, string.IsNullOrEmpty(v.RankTitle) ? v.Name : $"{v.RankTitle} {v.Name}");
                    SetChildText(row, VassalRowXpId, v.CpTithed.ToString("N0", CultureInfo.InvariantCulture));
                    if (row.FindById(VassalRowOfflineId) is { } offline)
                        offline.Visible = !v.IsOnline;
                });

            var canKick = s.Vassals.Exists(v => v.CharacterId == s.SelectedVassalId);
            allegKickBtn?.SyncButtonState(canKick, ReferenceEquals(hoveredElement, allegKickBtn), ReferenceEquals(pressedElement, allegKickBtn));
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
                SyncTextField(HudTextField.FellowshipName, s.FellowshipNameInput);
                SyncButtonSelected(fellowOptIgnoreEl, s.IgnoreFellowshipRequests);
                SyncButtonSelected(fellowOptAutoAcceptEl, s.AutoAcceptFellowship);
                SyncButtonSelected(fellowOptShareXpEl, s.ShareFellowshipXpOption);
                SyncButtonSelected(fellowOptShareLootEl, s.ShareFellowshipLootOption);
                var canCreate = s.FellowshipNameInput.Length > 0;
                fellowCreateBtn?.SyncButtonState(canCreate, ReferenceEquals(hoveredElement, fellowCreateBtn), ReferenceEquals(pressedElement, fellowCreateBtn));
                return;
            }

            var titleEl = socialFellowshipPageEl.FindById(FellowTitleNameId);
            if (titleEl != null)
                titleEl.Text = s.FellowshipName;

            // retail: gmFellowshipUI::RecvNotice_SelectionChanged, a newly selected fellow is the panel's one too
            if (s.WorldTargetId != fellowSelectionTarget && s.Fellows.Exists(f => f.CharacterId == s.WorldTargetId))
                s.SelectedFellowId = s.WorldTargetId;
            else if (s.SelectedFellowId != 0 && !s.Fellows.Exists(f => f.CharacterId == s.SelectedFellowId))
                s.SelectedFellowId = 0;
            fellowSelectionTarget = s.WorldTargetId;

            SyncListRows(fellowListEl, fellowScrollEl, socialFellowScroll, s.Fellows, 
                f => f.CharacterId == s.SelectedFellowId, (row, f) =>
                {
                    SetChildText(row, FellowRowNameId, f.Name);
                    SetChildText(row, FellowRowStatsId, SocialString("ID_Fellowship_FellowStats", $"{f.Level}/{f.XpPercent}%", $"{f.Level}", $"{f.XpPercent}"));
                    SetFellowVital(row, FellowRowHealthId, FellowRowHealthTextId, "ID_Fellowship_FellowHealthStatus", f.Health, f.MaxHealth);
                    SetFellowVital(row, FellowRowStaminaId, FellowRowStaminaTextId, "ID_Fellowship_FellowStaminaStatus", f.Stamina, f.MaxStamina);
                    SetFellowVital(row, FellowRowManaId, FellowRowManaTextId, "ID_Fellowship_FellowManaStatus", f.Mana, f.MaxMana);
                });

            var isLeader = s.FellowshipLeaderId != 0 && s.FellowshipLeaderId == s.SelfId;
            var hasOtherSelected = s.SelectedFellowId != 0 && s.SelectedFellowId != s.SelfId;
            var targetAlreadyIn = s.WorldTargetId != 0 && s.Fellows.Exists(f => f.CharacterId == s.WorldTargetId);
            var canRecruit = (isLeader || s.FellowshipIsOpen) && s.IsWorldTargetPlayer && s.WorldTargetId != 0 && s.WorldTargetId != s.SelfId && !targetAlreadyIn && s.Fellows.Count < HudSocialState.MaxFellows;

            fellowLeaderBtn?.SyncButtonState(isLeader && hasOtherSelected, ReferenceEquals(hoveredElement, fellowLeaderBtn), ReferenceEquals(pressedElement, fellowLeaderBtn));
            fellowQuitBtn?.SyncButtonState(true, ReferenceEquals(hoveredElement, fellowQuitBtn), ReferenceEquals(pressedElement, fellowQuitBtn));
            if (fellowOpenBtn != null)
            {
                fellowOpenBtn.Text = s.FellowshipIsOpen
                    ? ChatString("ID_Fellowship_CloseFellowshipButtonText", "Close")
                    : ChatString("ID_Fellowship_OpenFellowshipButtonText", "Open");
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

            SyncListRows(friendsListEl, friendsScrollEl, socialFriendScroll, s.Friends, 
                f => f.CharacterId == s.SelectedFriendId, (row, f) =>
                {
                    if (row.FindById(FriendRowNameId) is not { } name)
                        return;
                    name.Text = f.Name;
                    name.SetState(f.IsOnline ? FriendOnlineState : FriendOfflineState);
                });

            SyncTextField(HudTextField.FriendName, s.FriendNameInput);
            SyncButtonSelected(friendsAppearOfflineEl, s.AppearOffline);

            var selIdx = s.Friends.FindIndex(f => f.CharacterId == s.SelectedFriendId);
            var canTell = selIdx >= 0 && s.Friends[selIdx].IsOnline;
            var canRemove = selIdx >= 0;
            friendsTellBtn?.SyncButtonState(canTell, ReferenceEquals(hoveredElement, friendsTellBtn), ReferenceEquals(pressedElement, friendsTellBtn));
            friendsRemoveBtn?.SyncButtonState(canRemove, ReferenceEquals(hoveredElement, friendsRemoveBtn), ReferenceEquals(pressedElement, friendsRemoveBtn));
            friendsAddBtn?.SyncButtonState(CanAddFriend(), ReferenceEquals(hoveredElement, friendsAddBtn), ReferenceEquals(pressedElement, friendsAddBtn));
        }

        private void SyncSquelchPage()
        {
            var s = Social;
            if (s.SelectedSquelchIndex < 0 || s.SelectedSquelchIndex >= s.Squelches.Count)
                s.SelectedSquelchIndex = -1;
            SyncListRows(squelchListEl, squelchScrollEl, socialSquelchScroll, s.Squelches, 
                sq => s.SelectedSquelchIndex >= 0 && s.Squelches[s.SelectedSquelchIndex].Equals(sq), (row, sq) =>
                {
                    if (row.FindById(SquelchRowNameId) is not { } name)
                        return;
                    name.Text = sq.Name;
                    name.SetState(sq.IsAccount ? SquelchAccountState : SquelchCharacterState);
                });

            SyncTextField(HudTextField.SquelchName, s.SquelchNameInput);

            var canRemove = s.SelectedSquelchIndex >= 0;
            squelchRemoveBtn?.SyncButtonState(canRemove, ReferenceEquals(hoveredElement, squelchRemoveBtn), ReferenceEquals(pressedElement, squelchRemoveBtn));
            var canSquelch = s.SquelchNameInput.Trim().Length > 0;
            squelchCharBtn?.SyncButtonState(canSquelch, ReferenceEquals(hoveredElement, squelchCharBtn), ReferenceEquals(pressedElement, squelchCharBtn));
            squelchAccountBtn?.SyncButtonState(canSquelch, ReferenceEquals(hoveredElement, squelchAccountBtn), ReferenceEquals(pressedElement, squelchAccountBtn));
        }

        private void TriggerSwearAllegiance()
        {
            var s = Social;
            if (!CanSwear())
                return;

            var targetId = s.WorldTargetId;
            AskOnce("swear", SocialString("ID_Allegiance_SwearConfirmation", $"Do you wish to swear to {s.WorldTargetName}?", s.WorldTargetName), accepted =>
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
            AskOnce("break", SocialString("ID_Allegiance_BreakConfirmation", $"Are you sure you wish to break from {patron.Name}?", patron.Name), accepted =>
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
            AskOnce("kick", SocialString("ID_Allegiance_KickConfirmation", $"Are you sure you wish to kick {vassal.Name} from your allegiance?", vassal.Name), accepted =>
            {
                if (accepted)
                    BreakAllegianceRequested?.Invoke(vassal.CharacterId);
            });
        }

        // retail: gmFellowshipUI::CreateFellowship, which leaves the formatted name in the box
        private void TriggerCreateFellowship()
        {
            var name = CharGenModel.FormatName(Social.FellowshipNameInput);
            Social.FellowshipNameInput = name;
            if (name.Length > 0)
                CreateFellowshipRequested?.Invoke(name, Social.ShareFellowshipXpOption);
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

            BlurTextInputs();
            Chat.BeginTell(Social.Friends[idx].Name);
            ChatFocused = true;
        }

        private bool CanSwear() =>
            !Social.Patron.HasValue && Social.IsWorldTargetPlayer && Social.WorldTargetId != 0 && Social.WorldTargetId != Social.SelfId && !Social.WorldTargetInAllegiance;

        // retail: gmAllegianceUI keeps one dialog of each kind, and ignores the button while it is open
        private void AskOnce(string kind, string text, Action<bool> answer, uint queue = DialogQueueDefault)
        {
            if (openQuestions.TryGetValue(kind, out var open) && dialogs.IsAsking(open))
                return;
            openQuestions[kind] = answer;
            ShowLocalConfirmation(text, answer, queue: queue);
        }

        // retail: gmFriendsUI::UpdateAddButton
        private bool CanAddFriend() => Social.FriendNameInput.Trim().Length > 0 && Social.Friends.Count < HudSocialState.MaxFriends;

        private void TriggerAddFriend()
        {
            var name = Social.FriendNameInput.Trim();
            if (!CanAddFriend())
                return;

            AddFriendRequested?.Invoke(name);
            Social.FriendNameInput = string.Empty;
        }

        private void TriggerAddSquelch(bool account)
        {
            var name = Social.SquelchNameInput.Trim();
            if (string.IsNullOrEmpty(name))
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
            // retail: gmSquelchUI::ListenToElementMessage removes a character by name alone
            if (entry.IsAccount)
                SetAccountSquelchRequested?.Invoke(false, entry.Name);
            else
                SetCharacterSquelchRequested?.Invoke(false, 0u, entry.Name);
        }

        // retail: PostInit of gmAllegianceUI and gmFellowshipUI
        private static void SetSocialOptionText(UiElement box, string token, string label)
        {
            if (string.IsNullOrWhiteSpace(box.Text))
                box.Text = OptionText(token, label);
            box.TooltipText = OptionText(token + "_Help", null);
        }

        // A social panel string with its variables filled in; the dat escapes its square brackets.
        private static string SocialString(string key, string fallback, params string[] values) =>
            UiElement.FormatStringTableText(ChatStringTableId, CharGenController.ComputeRetailStringHash(key), values, fallback)
                .Replace("\\[", "[").Replace("\\]", "]");

        private static string FollowersText(uint followers)
        {
            var count = followers.ToString("N0", CultureInfo.InvariantCulture);
            return SocialString("ID_Allegiance_Followers", $"Followers: {count}", count);
        }

        private static void SetFellowVital(UiElement row, uint meterId, uint textId, string textKey, uint current, uint max)
        {
            if (row.FindById(meterId) is { } meter)
                meter.FillFraction = max > 0 ? Math.Clamp(current / (float)max, 0f, 1f) : 0f;
            SetChildText(row, textId, SocialString(textKey, $"{current:N0}/{max:N0}", $"{current:N0}", $"{max:N0}"));
        }

        private const uint SocialCloseBtnId = 0x10000290u;
        public const uint SocialAllegiancePageId = 0x10000291u;
        public const uint SocialFellowshipPageId = 0x10000292u;
        private const uint SocialFriendsPageId = 0x10000513u;
        private const uint SocialSquelchPageId = 0x1000054Au;
        private const uint AllegPlayerNameId = 0x10000251u;
        private const uint AllegPlayerFollowersId = 0x10000252u;
        private const uint AllegPlayerRankId = 0x10000253u;
        private const uint AllegRankStateBuffed = 0x10000014u;
        private const uint AllegMonarchFieldId = 0x10000255u;
        private const uint AllegMonarchLabelId = 0x10000256u;
        private const uint AllegMonarchNameId = 0x10000257u;
        private const uint AllegMonarchFollowersId = 0x10000258u;
        private const uint AllegPatronFieldId = 0x1000025Au;
        private const uint AllegPatronLabelId = 0x1000025Bu;
        private const uint AllegPatronNameId = 0x1000025Cu;
        private const uint AllegXpFrameId = 0x10000490u;
        private const uint AllegXpValId = 0x10000492u;
        private const uint AllegVassalsListId = 0x10000260u;
        private const uint AllegVassalsScrollId = 0x10000261u;
        private const uint AllegIgnoreOptId = 0x10000262u;
        private const uint AllegSwearBtnId = 0x10000263u;
        private const uint AllegBreakBtnId = 0x10000264u;
        private const uint AllegKickBtnId = 0x10000265u;
        private const uint FellowNotInFrameId = 0x1000026Bu;
        private const uint FellowNameEntryId = 0x1000026Fu;
        private const uint FellowOptIgnoreId = 0x10000270u;
        private const uint FellowOptAutoAcceptId = 0x10000271u;
        private const uint FellowOptShareXpId = 0x10000272u;
        private const uint FellowOptShareLootId = 0x10000273u;
        private const uint FellowCreateBtnId = 0x10000274u;
        private const uint FellowInFrameId = 0x10000275u;
        private const uint FellowTitleNameId = 0x10000276u;
        private const uint FellowListId = 0x10000279u;
        private const uint FellowScrollId = 0x1000027Au;
        private const uint FellowLeaderBtnId = 0x1000027Bu;
        private const uint FellowQuitBtnId = 0x1000027Cu;
        private const uint FellowOpenBtnId = 0x1000027Du;
        private const uint FellowRecruitBtnId = 0x1000027Eu;
        private const uint FellowDismissBtnId = 0x1000027Fu;
        private const uint FellowDisbandBtnId = 0x10000280u;
        private const uint FriendsListId = 0x10000517u;
        private const uint FriendsScrollId = 0x10000518u;
        private const uint FriendsAppearOfflineId = 0x1000052Cu;
        private const uint FriendsTellBtnId = 0x10000516u;
        private const uint FriendsRemoveBtnId = 0x10000515u;
        private const uint FriendsNameEntryId = 0x1000051Bu;
        private const uint FriendsAddBtnId = 0x10000514u;
        private const uint SquelchListId = 0x1000053Eu;
        private const uint SquelchScrollId = 0x10000543u;
        private const uint SquelchRemoveBtnId = 0x10000547u;
        private const uint SquelchNameEntryId = 0x10000540u;
        private const uint SquelchCharBtnId = 0x1000054Bu;
        private const uint SquelchAccountBtnId = 0x1000054Cu;

        private const uint FellowRowNameId = 0x10000283u;
        private const uint FellowRowStatsId = 0x10000284u;
        private const uint FellowRowHealthId = 0x10000285u;
        private const uint FellowRowHealthTextId = 0x10000286u;
        private const uint FellowRowStaminaId = 0x10000287u;
        private const uint FellowRowStaminaTextId = 0x10000288u;
        private const uint FellowRowManaId = 0x10000289u;
        private const uint FellowRowManaTextId = 0x1000028Au;

        private const uint VassalRowNameId = 0x10000268u;
        private const uint VassalRowXpId = 0x10000269u;
        private const uint VassalRowOfflineId = 0x100004AAu;

        private const uint FriendRowNameId = 0x1000051Au;
        private const uint FriendOnlineState = 0x10000054u;
        private const uint FriendOfflineState = 0x10000055u;

        private const uint SquelchRowNameId = 0x10000542u;
        private const uint SquelchCharacterState = 0x10000056u;
        private const uint SquelchAccountState = 0x10000057u;

        private UiElement socialAllegiancePageEl;
        private UiElement socialFellowshipPageEl;
        private UiElement socialFriendsPageEl;
        private UiElement socialSquelchPageEl;
        private UiElement allegVassalsListEl;
        private UiElement allegVassalsScrollEl;
        private UiElement allegIgnoreOptEl;
        private UiElement allegSwearBtn;
        private UiElement allegBreakBtn;
        private UiElement allegKickBtn;
        private UiElement fellowNotInFrameEl;
        private UiElement fellowInFrameEl;
        private UiElement fellowNameEntryEl;
        private UiElement fellowOptIgnoreEl;
        private UiElement fellowOptAutoAcceptEl;
        private UiElement fellowOptShareXpEl;
        private UiElement fellowOptShareLootEl;
        private UiElement fellowCreateBtn;
        private UiElement fellowListEl;
        private UiElement fellowScrollEl;
        private UiElement fellowLeaderBtn;
        private UiElement fellowQuitBtn;
        private UiElement fellowOpenBtn;
        private UiElement fellowRecruitBtn;
        private UiElement fellowDismissBtn;
        private UiElement fellowDisbandBtn;
        private UiElement friendsListEl;
        private UiElement friendsScrollEl;
        private UiElement friendsAppearOfflineEl;
        private UiElement friendsTellBtn;
        private UiElement friendsRemoveBtn;
        private UiElement friendsNameEntryEl;
        private UiElement friendsAddBtn;
        private UiElement squelchListEl;
        private UiElement squelchScrollEl;
        private UiElement squelchRemoveBtn;
        private UiElement squelchNameEntryEl;
        private UiElement squelchCharBtn;
        private UiElement squelchAccountBtn;
        private readonly ScrollState socialVassalScroll = new ScrollState();
        private readonly ScrollState socialFellowScroll = new ScrollState();
        private readonly ScrollState socialFriendScroll = new ScrollState();
        private readonly ScrollState socialSquelchScroll = new ScrollState();
        private bool lastAllegiancePanelVisible;
        private bool lastFellowshipPanelVisible;

        public HudSocialState Social { get; } = new HudSocialState();

        public Action<string, bool> CreateFellowshipRequested { get; set; }
        public Action<bool> QuitFellowshipRequested { get; set; }
        public Action<uint> DismissFellowRequested { get; set; }
        public Action<uint> RecruitFellowRequested { get; set; }
        public Action<uint> AssignFellowshipLeaderRequested { get; set; }
        public Action<bool> SetFellowshipOpenRequested { get; set; }
        public Action<bool> FellowshipPanelVisibilityChanged { get; set; }
        public Action<uint> SwearAllegianceRequested { get; set; }
        public Action<uint> BreakAllegianceRequested { get; set; }
        public Action<bool> AllegiancePanelVisibilityChanged { get; set; }
        public Action<string> AddFriendRequested { get; set; }
        public Action<uint> RemoveFriendRequested { get; set; }
        public Action<bool, uint, string> SetCharacterSquelchRequested { get; set; }
        public Action<bool, string> SetAccountSquelchRequested { get; set; }

        private bool HandleSocialListMouseDown(int x, int y)
        {
            if (socialAllegiancePageEl != null && socialAllegiancePageEl.Visible
                && ListRowAt(allegVassalsListEl, x, y) is var vassalRow && vassalRow >= 0 && vassalRow < Social.Vassals.Count)
            {
                BlurTextInputs();
                Social.SelectedVassalId = Social.Vassals[vassalRow].CharacterId;
                return true;
            }
            if (socialFellowshipPageEl != null && socialFellowshipPageEl.Visible
                && ListRowAt(fellowListEl, x, y) is var fellowRow && fellowRow >= 0 && fellowRow < Social.Fellows.Count)
            {
                BlurTextInputs();
                // Retail gmFellowshipUI.c:1735-1748: clicking a fellow while in UseTargetMode executes target-use on that fellow.
                var fellowId = Social.Fellows[fellowRow].CharacterId;
                Social.SelectedFellowId = fellowId;
                var useTarget = IsUseTargetMode;
                SelectWorldObjectRequested?.Invoke(fellowId);
                if (useTarget)
                    DispatchUseTargetSelection(fellowId);
                return true;
            }
            if (socialFriendsPageEl != null && socialFriendsPageEl.Visible
                && ListRowAt(friendsListEl, x, y) is var friendRow && friendRow >= 0 && friendRow < Social.Friends.Count)
            {
                BlurTextInputs();
                Social.SelectedFriendId = Social.Friends[friendRow].CharacterId;
                return true;
            }
            if (socialSquelchPageEl != null && socialSquelchPageEl.Visible
                && ListRowAt(squelchListEl, x, y) is var squelchRow && squelchRow >= 0 && squelchRow < Social.Squelches.Count)
            {
                BlurTextInputs();
                Social.SelectedSquelchIndex = squelchRow;
                return true;
            }
            return false;
        }
    }
}
