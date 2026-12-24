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
                    if (string.IsNullOrWhiteSpace(allegIgnoreOptEl.Text))
                        allegIgnoreOptEl.Text = "Ignore Allegiance Requests";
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
                    if (string.IsNullOrWhiteSpace(fellowOptIgnoreEl.Text))
                        fellowOptIgnoreEl.Text = "Ignore Fellowship Requests";
                    fellowOptIgnoreEl.Clicked = _ =>
                    {
                        Social.IgnoreFellowshipRequests = !Social.IgnoreFellowshipRequests;
                        ChangeCharacterOption(CharacterOption.IgnoreFellowshipRequests, Social.IgnoreFellowshipRequests);
                    };
                }
                if (fellowOptAutoAcceptEl != null)
                {
                    if (string.IsNullOrWhiteSpace(fellowOptAutoAcceptEl.Text))
                        fellowOptAutoAcceptEl.Text = "Automatically Accept Fellowship Requests";
                    fellowOptAutoAcceptEl.Clicked = _ =>
                    {
                        Social.AutoAcceptFellowship = !Social.AutoAcceptFellowship;
                        ChangeCharacterOption(CharacterOption.AutomaticallyAcceptFellowshipRequests, Social.AutoAcceptFellowship);
                    };
                }
                if (fellowOptShareXpEl != null)
                {
                    if (string.IsNullOrWhiteSpace(fellowOptShareXpEl.Text))
                        fellowOptShareXpEl.Text = "Share Fellowship Experience and Luminance";
                    fellowOptShareXpEl.Clicked = _ =>
                    {
                        Social.ShareFellowshipXpOption = !Social.ShareFellowshipXpOption;
                        ChangeCharacterOption(CharacterOption.ShareFellowshipExpAndLuminance, Social.ShareFellowshipXpOption);
                    };
                }
                if (fellowOptShareLootEl != null)
                {
                    if (string.IsNullOrWhiteSpace(fellowOptShareLootEl.Text))
                        fellowOptShareLootEl.Text = "Share Fellowship Loot";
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
                followersEl.Text = string.Create(CultureInfo.InvariantCulture, $"Followers: {(s.HasAllegiance ? s.TotalVassals : 0u):N0}");

            var rankEl = socialAllegiancePageEl.FindById(AllegPlayerRankId);
            if (rankEl != null)
            {
                if (!s.HasAllegiance)
                {
                    rankEl.Text = "Rank:  [0]";
                    if (rankEl.HasState(UiElement.StateNormal))
                        rankEl.SetState(UiElement.StateNormal);
                }
                else if (s.PlayerBuffedRank != s.PlayerRank)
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
                        mFol.Text = string.Create(CultureInfo.InvariantCulture, $"Followers: {(s.TotalMembers > 0 ? s.TotalMembers - 1 : 0):N0}");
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

            // retail: gmAllegianceUI::UpdateSwearButton, UpdateBreakButton and the kick button's selection
            allegSwearBtn?.SyncButtonState(CanSwear(), ReferenceEquals(hoveredElement, allegSwearBtn), ReferenceEquals(pressedElement, allegSwearBtn));
            allegBreakBtn?.SyncButtonState(s.Patron.HasValue, ReferenceEquals(hoveredElement, allegBreakBtn), ReferenceEquals(pressedElement, allegBreakBtn));
            SyncListRows(allegVassalsListEl, allegVassalsScrollEl, socialVassalScroll, s.Vassals, LayoutVassalRows, VassalRowId,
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

            SyncListRows(fellowListEl, fellowScrollEl, socialFellowScroll, s.Fellows, LayoutFellowRows, FellowRowId,
                f => f.CharacterId == s.SelectedFellowId, (row, f) =>
                {
                    SetChildText(row, FellowRowNameId, f.Name);
                    SetChildText(row, FellowRowStatsId, $"{f.Level}/{f.XpPercent}%");
                    SetFellowVital(row, FellowRowHealthId, FellowRowHealthTextId, f.Health, f.MaxHealth);
                    SetFellowVital(row, FellowRowStaminaId, FellowRowStaminaTextId, f.Stamina, f.MaxStamina);
                    SetFellowVital(row, FellowRowManaId, FellowRowManaTextId, f.Mana, f.MaxMana);
                });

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

            SyncListRows(friendsListEl, friendsScrollEl, socialFriendScroll, s.Friends, LayoutFriendRows, FriendRowId,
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
            SyncListRows(squelchListEl, squelchScrollEl, socialSquelchScroll, s.Squelches, LayoutSquelchRows, SquelchRowId,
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
            AskOnce("swear", $"Do you wish to swear to {s.WorldTargetName}?", accepted =>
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
            AskOnce("break", $"Are you sure you wish to break from {patron.Name}?", accepted =>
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
            AskOnce("kick", $"Are you sure you wish to kick {vassal.Name} from your allegiance?", accepted =>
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
            if (openQuestions.TryGetValue(kind, out var open)
                && (openDialogs.Exists(d => d.Request.LocalCallback == open) || waitingDialogs.Exists(r => r.LocalCallback == open)))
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

        private static void SetFellowVital(UiElement row, uint meterId, uint textId, uint current, uint max)
        {
            if (row.FindById(meterId) is { } meter)
                meter.FillFraction = max > 0 ? Math.Clamp(current / (float)max, 0f, 1f) : 0f;
            SetChildText(row, textId, string.Create(CultureInfo.InvariantCulture, $"{current:N0}/{max:N0}"));
        }
    }
}
