using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Numerics;

using ACE.Common;
using ACE.DatLoader;
using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameActions;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Assets;
using Mag_ACClient.Core;
using Mag_ACClient.Core.Networking;
using Mag_ACClient.Mods;
using Mag_ACClient.Physics;
using Mag_ACClient.Render;
using Mag_ACClient.UI;

namespace Mag_ACClient
{
    public sealed partial class LiveSessionController
    {
        private HudController CreateHudController(string characterName)
        {
            var controller = new HudController(loadRetailLayouts: true)
            {
                CharacterName = characterName,
                LocalEchoSubmittedChat = false,
                ConfirmationResponded = (type, contextId, accepted) =>
                {
                    if (client != null && client.Session.State == ClientSessionState.InWorld)
                        client.Session.SendAction(new GameActionConfirmationResponse(type, contextId, accepted));
                },
                ExamineTargetRequested = () =>
                {
                    if (selectedTargetId != 0)
                        RequestExamine(selectedTargetId);
                    else
                        hud?.BeginActionTargetMode(HudTargetCursorMode.ExamineObject);
                },
                UseSelectedRequested = () =>
                {
                    if (selectedTargetId != 0)
                        RequestUse(selectedTargetId);
                    else
                        hud?.BeginActionTargetMode(HudTargetCursorMode.UseObject);
                },
                ActionTargetUseSelected = targetId => RequestUse(targetId),
                ActionTargetExamineSelected = targetId => RequestExamine(targetId),
                PingRequested = () =>
                {
                    if (client != null && client.Session.State == ClientSessionState.InWorld)
                    {
                        lastPingRequestTime = inWorldSeconds;
                        client.Session.SendAction(new GameActionPingRequest());
                    }
                },
                InventoryItemClicked = item =>
                {
                    if (client != null && client.Objects.TryGet(item.ObjectId, out var known))
                        SelectTarget(item.ObjectId, known);
                    else
                    {
                        if (selectedTargetId != item.ObjectId)
                            previousSelectedTargetId = selectedTargetId;
                        selectedTargetId = item.ObjectId;
                        if (hud != null)
                        {
                            hud.TargetName = item.Name;
                            hud.TargetHasHealthBar = false;
                            hud.TargetHealthFraction = 0f;
                            hud.SetSelectedItemDetails(item.ObjectId, item.StackCount, item.ManaFraction);
                        }
                    }
                    if (hud != null && hud.ShowExaminePanel)
                        RequestExamine(item.ObjectId);
                },
                ItemRightClicked = item =>
                {
                    if (item == null)
                        return;
                    if (client != null && client.Objects.TryGet(item.ObjectId, out var known))
                        SelectTarget(item.ObjectId, known);
                    RequestExamine(item.ObjectId);
                },
                ItemActivated = item =>
                {
                    if (item != null)
                        RequestUse(item.ObjectId);
                },
                GroundContainerClosed = containerId =>
                {
                    var prevActive = activeGroundContainerId;
                    openGroundContainerId = 0;
                    activeGroundContainerId = 0;
                    if (client != null && client.Session.State == ClientSessionState.InWorld)
                    {
                        client.Inventory.CloseGroundContainer(containerId);
                        if (selectedTargetId != 0
                            && client.Objects.TryGet(selectedTargetId, out var sel)
                            && (sel.ContainerId == containerId || (prevActive != 0 && sel.ContainerId == prevActive)))
                            ClearSelection(willinglyLost: true);
                    }
                },
                GroundContainerSubPackSelected = subPackId =>
                {
                    if (openGroundContainerId == 0 || subPackId == 0)
                        return;
                    activeGroundContainerId = subPackId;
                    if (subPackId != openGroundContainerId
                        && client != null
                        && client.Session.State == ClientSessionState.InWorld
                        && client.Objects.GetContainerItems(subPackId).Count == 0)
                        _ = client.ItemUse.UseAsync(subPackId, shutdownCts.Token);
                    inventorySyncDirty = true;
                },
                ShortcutActivated = OnShortcutActivated,
                ShortcutRemoved = slotIndex =>
                {
                    if (client != null && client.Session.State == ClientSessionState.InWorld)
                    {
                        client.RemoveShortcut((uint)slotIndex);
                        inventorySyncDirty = true;
                    }
                },
                ItemDroppedOnShortcut = (payload, slotIndex) =>
                {
                    if (client == null || client.Session.State != ClientSessionState.InWorld || payload.Item == null)
                        return;
                    if (payload.Source == HudItemDragSource.ToolbarShortcut && payload.SourceSlotIndex == slotIndex)
                        return;

                    // Retail gmToolbarUI::IsShortcutEligible rejects creatures and corpses.
                    if (payload.Item.ObjectId != 0
                        && client.Objects.TryGet(payload.Item.ObjectId, out var scObj)
                        && ((scObj.Weenie.Type & ItemType.Creature) != 0 || scObj.Weenie.ObjectFlags.HasFlag(ObjectDescriptionFlag.Corpse)))
                        return;

                    var existing = client.Character.GetShortcuts();
                    var displaced = Array.Find(existing, s => s.Index == (uint)slotIndex);
                    var hasDisplaced = displaced.ObjectId != 0 || displaced.SpellId != 0;

                    if (payload.Source == HudItemDragSource.ToolbarShortcut && payload.SourceSlotIndex >= 0)
                    {
                        var srcSlot = (uint)payload.SourceSlotIndex;
                        if (hasDisplaced)
                            client.AddShortcut(srcSlot, displaced.ObjectId, displaced.SpellId);
                        else
                            client.RemoveShortcut(srcSlot);
                    }
                    else
                    {
                        // Deduplicate if the same item already occupies another shortcut slot.
                        if (payload.Item.ObjectId != 0)
                        {
                            var dup = Array.Find(existing, s => s.ObjectId == payload.Item.ObjectId && s.Index != (uint)slotIndex);
                            if (dup.ObjectId != 0)
                                client.RemoveShortcut(dup.Index);
                        }

                        // Shift displaced shortcut to first empty slot to the right, wrapping around 0..8.
                        if (hasDisplaced)
                        {
                            for (uint offset = 1; offset < 9; offset++)
                            {
                                var cand = ((uint)slotIndex + offset) % 9u;
                                if (!Array.Exists(existing, s => s.Index == cand))
                                {
                                    client.AddShortcut(cand, displaced.ObjectId, displaced.SpellId);
                                    break;
                                }
                            }
                        }
                    }

                    client.AddShortcut((uint)slotIndex, payload.Item.ObjectId, payload.Item.SpellId);
                    inventorySyncDirty = true;
                },
                ItemDroppedOnContainer = OnItemDroppedOnContainer,
                ItemDroppedOnItem = OnItemDroppedOnItem,
                ItemDroppedOnPaperdoll = OnItemDroppedOnPaperdoll,
                ItemDroppedOnWorld = OnItemDroppedOnWorld,
                UseTargetSelected = targetId =>
                {
                    if (hud?.UseTarget is HudUseTargetState ut)
                        RequestUseWithTarget(ut.SourceObjectId, targetId);
                },
                CombatToggleRequested = ToggleCombatMode,
                CanBeginAttackCharge = ValidateAndPrepareAttackStart,
                IsCombatAttackActiveOrRepeating = () => client != null && (client.Combat.IsAttackInProgress || client.Combat.IsRepeating),
                AttackRequested = ExecuteCombatAttack,
                RepeatPowerFollowUpRequested = OnOverchargeRepeatFollowUp,
                DesiredAttackPowerChanged = OnDesiredAttackPowerChanged,
                CombatOptionToggled = (opt, val) =>
                {
                    if (client != null && client.Session.State == ClientSessionState.InWorld)
                        client.SetCharacterOption(opt, val);
                },
                RaiseAttributeRequested = (attr, xp) =>
                {
                    if (client != null && client.Session.State == ClientSessionState.InWorld)
                        client.RaiseAttribute(attr, xp);
                },
                RaiseVitalRequested = (vital, xp) =>
                {
                    if (client != null && client.Session.State == ClientSessionState.InWorld)
                        client.RaiseVital(vital, xp);
                },
                RaiseSkillRequested = (skill, xp) =>
                {
                    if (client != null && client.Session.State == ClientSessionState.InWorld)
                        client.RaiseSkill(skill, xp);
                },
                TrainSkillRequested = (skill, credits) =>
                {
                    if (client != null && client.Session.State == ClientSessionState.InWorld)
                        client.TrainSkill(skill, credits);
                },
                SetDisplayTitleRequested = titleId =>
                {
                    if (client != null && client.Session.State == ClientSessionState.InWorld)
                        client.SetDisplayTitle(titleId);
                },
                CreateFellowshipRequested = (name, shareXp) =>
                {
                    if (client != null && client.Session.State == ClientSessionState.InWorld)
                        client.CreateFellowship(name, shareXp);
                },
                QuitFellowshipRequested = disband =>
                {
                    if (client != null && client.Session.State == ClientSessionState.InWorld)
                        client.QuitFellowship(disband);
                },
                DismissFellowRequested = id =>
                {
                    if (client != null && client.Session.State == ClientSessionState.InWorld)
                        client.DismissFellow(id);
                },
                RecruitFellowRequested = id =>
                {
                    if (client != null && client.Session.State == ClientSessionState.InWorld)
                        client.RecruitFellow(id);
                },
                AssignFellowshipLeaderRequested = id =>
                {
                    if (client != null && client.Session.State == ClientSessionState.InWorld)
                        client.AssignFellowshipLeader(id);
                },
                SetFellowshipOpenRequested = open =>
                {
                    if (client != null && client.Session.State == ClientSessionState.InWorld)
                        client.SetFellowshipOpen(open);
                },
                FellowshipPanelVisibilityChanged = open =>
                {
                    if (client != null && client.Session.State == ClientSessionState.InWorld)
                        client.SetFellowshipPanelOpen(open);
                },
                SwearAllegianceRequested = id =>
                {
                    if (client != null && client.Session.State == ClientSessionState.InWorld)
                        client.SwearAllegiance(id);
                },
                BreakAllegianceRequested = id =>
                {
                    if (client != null && client.Session.State == ClientSessionState.InWorld)
                        client.BreakAllegiance(id);
                },
                AllegiancePanelVisibilityChanged = open =>
                {
                    if (client != null && client.Session.State == ClientSessionState.InWorld)
                        client.SetAllegiancePanelOpen(open);
                },
                AddFriendRequested = name =>
                {
                    if (client != null && client.Session.State == ClientSessionState.InWorld)
                        client.AddFriend(name);
                },
                RemoveFriendRequested = id =>
                {
                    if (client != null && client.Session.State == ClientSessionState.InWorld)
                        client.RemoveFriend(id);
                },
                SetCharacterSquelchRequested = (squelch, id, name) =>
                {
                    if (client != null && client.Session.State == ClientSessionState.InWorld)
                        client.SetCharacterSquelch(squelch, id, name);
                },
                SetAccountSquelchRequested = (squelch, name) =>
                {
                    if (client != null && client.Session.State == ClientSessionState.InWorld)
                        client.SetAccountSquelch(squelch, name);
                },
                SelectWorldObjectRequested = id =>
                {
                    if (client != null && client.Objects.TryGet(id, out var known))
                        SelectTarget(id, known);
                },
                AbandonContractRequested = contractId =>
                {
                    if (client != null && client.Session.State == ClientSessionState.InWorld)
                        client.AbandonContract(contractId);
                },
                JournalChanged = () => hud?.Journal.SaveToFile(),
                LeaveWorldRequested = () => BeginLogoff(currentContext),
                QuitGameRequested = () => currentContext?.Close(),
                CharacterOptionsApplied = (opt1, opt2) =>
                {
                    localDayOverride = null;
                    if (client != null && client.Session.State == ClientSessionState.InWorld)
                        client.SaveCharacterOptions(opt1, opt2);
                },
                ChatOptionsApplied = () => preferences?.Save(options.PreferencesPath),
                ConfigOptionsApplied = () =>
                {
                    currentContext?.ApplyPreferences(preferences);
                    if (preferences != null)
                        client?.Motion.SetUseMouseTurning(preferences.TurnWithTheMouse);
                    preferences?.Save(options.PreferencesPath);
                },
                KeyboardBindingsSaved = () => preferences?.Save(options.PreferencesPath),
                SpellbookFilterChanged = mask =>
                {
                    if (client != null && client.Session.State == ClientSessionState.InWorld)
                        client.SetSpellbookFilter(mask);
                },
                SpellAddedToBar = (spellId, barIndex, insertIndex) =>
                {
                    if (client == null || client.Session.State != ClientSessionState.InWorld || barIndex < 0 || barIndex >= CharacterState.SpellBarCount)
                        return;
                    var pos = insertIndex >= 0 ? (uint)insertIndex : (uint)client.Character.GetSpellBar(barIndex).Length;
                    client.AddSpellFavorite(spellId, pos, (uint)barIndex);
                    inventorySyncDirty = true;
                },
                SpellRemovedFromBar = (spellId, barIndex) =>
                {
                    if (client == null || client.Session.State != ClientSessionState.InWorld || barIndex < 0 || barIndex >= CharacterState.SpellBarCount)
                        return;
                    client.RemoveSpellFavorite(spellId, (uint)barIndex);
                    inventorySyncDirty = true;
                },
                SpellRemoveRequested = spellId =>
                {
                    if (client == null || client.Session.State != ClientSessionState.InWorld)
                        return;
                    client.RemoveSpell(spellId);
                    inventorySyncDirty = true;
                },
                SpellCastRequested = RequestCastSpell,
                SpellRightClicked = ExamineSpell,
                EndowmentRightClicked = id => RequestExamine(id),
                SpellDroppedOnShortcut = (spellId, slotIndex) =>
                {
                    if (client == null || client.Session.State != ClientSessionState.InWorld || slotIndex < 0 || slotIndex >= 9)
                        return;
                    var existing = client.Character.GetShortcuts();
                    var displaced = Array.Find(existing, s => s.Index == (uint)slotIndex);
                    if (displaced.ObjectId != 0 || displaced.SpellId != 0)
                    {
                        for (uint offset = 1; offset < 9; offset++)
                        {
                            var cand = ((uint)slotIndex + offset) % 9u;
                            if (!Array.Exists(existing, s => s.Index == cand))
                            {
                                client.AddShortcut(cand, displaced.ObjectId, displaced.SpellId);
                                break;
                            }
                        }
                    }
                    client.AddShortcut((uint)slotIndex, 0, spellId);
                    inventorySyncDirty = true;
                },
                EndowmentUseRequested = RequestUseEndowment,
                ComponentRowClicked = objectId =>
                {
                    if (objectId != 0 && client != null && client.Objects.TryGet(objectId, out var known))
                        SelectTarget(objectId, known);
                },
                DesiredComponentLevelChanged = (wcid, amount) =>
                {
                    if (client != null && client.Session.State == ClientSessionState.InWorld)
                        client.SetDesiredComponentLevel(wcid, amount);
                },
                InscriptionSubmitted = (objId, text) =>
                {
                    if (client != null && client.Session.State == ClientSessionState.InWorld)
                        client.SetInscription(objId, text);
                },
                BookDataRequested = bookId =>
                {
                    if (client != null && client.Session.State == ClientSessionState.InWorld)
                        client.RequestBookData(bookId);
                },
                BookPageRequested = (bookId, pageIndex) =>
                {
                    if (client != null && client.Session.State == ClientSessionState.InWorld)
                        client.RequestBookPage(bookId, pageIndex);
                },
                BookPageAddRequested = bookId =>
                {
                    if (client != null && client.Session.State == ClientSessionState.InWorld)
                        client.AddBookPage(bookId);
                },
                BookPageDeleteRequested = (bookId, pageIndex) =>
                {
                    if (client != null && client.Session.State == ClientSessionState.InWorld)
                        client.DeleteBookPage(bookId, pageIndex);
                },
                BookPageModifyRequested = (bookId, pageIndex, text) =>
                {
                    if (client != null && client.Session.State == ClientSessionState.InWorld)
                        client.ModifyBookPage(bookId, pageIndex, text);
                },
                VendorBuyRequested = (vendorId, items) =>
                {
                    if (client == null || client.Session.State != ClientSessionState.InWorld || items == null || items.Count == 0)
                        return;
                    var profiles = new List<ItemProfile>(items.Count);
                    foreach (var (objId, count) in items)
                        profiles.Add(new ItemProfile(count, objId));
                    client.BuyFromVendor(vendorId, profiles, hud?.Vendor.CurrencyClassId ?? 0u);
                    inventorySyncDirty = true;
                },
                VendorSellRequested = (vendorId, items) =>
                {
                    if (client == null || client.Session.State != ClientSessionState.InWorld || items == null || items.Count == 0)
                        return;
                    var profiles = new List<ItemProfile>(items.Count);
                    foreach (var (objId, count) in items)
                        profiles.Add(new ItemProfile(count, objId));
                    client.SellToVendor(vendorId, profiles);
                    inventorySyncDirty = true;
                },
                ItemDroppedOnVendor = OnItemDroppedOnVendor,
                TradeAcceptToggled = wantAccept =>
                {
                    if (client == null || client.Session.State != ClientSessionState.InWorld)
                        return;
                    if (wantAccept)
                        client.Trade.Accept();
                    else
                        client.Trade.Decline();
                },
                TradeResetRequested = () =>
                {
                    if (client != null && client.Session.State == ClientSessionState.InWorld)
                        client.Trade.ResetTrade();
                },
                TradeCloseRequested = () =>
                {
                    if (client != null && client.Session.State == ClientSessionState.InWorld)
                        client.Trade.Close();
                },
                ItemDroppedOnTrade = (payload, slot) =>
                {
                    if (client == null || client.Session.State != ClientSessionState.InWorld || payload.Item == null || !client.Trade.IsOpen)
                        return;
                    if (!IsObjectOwnedByPlayer(payload.Item.ObjectId) || !client.Objects.TryGet(payload.Item.ObjectId, out var known))
                    {
                        EnqueueFeedback("You can only trade items you are carrying.");
                        return;
                    }
                    var stack = Math.Max(1, (int)known.StackSize);
                    if (payload.SplitAmount > 0 && payload.SplitAmount < stack)
                    {
                        RequestSplitAndStage(known, payload.SplitAmount, PendingSplitTarget.SecureTrade, (uint)Math.Max(0, slot));
                        return;
                    }
                    if (ObjectTable.IsContainerObject(known))
                    {
                        var children = client.Objects.GetContainerItems(known.Id);
                        if (children.Count > 0)
                        {
                            EnqueueFeedback($"Trading contents of {known.Name}", isError: false);
                            var nextSlot = (uint)Math.Max(0, slot);
                            foreach (var child in children)
                                if (!ObjectTable.IsContainerObject(child))
                                    client.Trade.AddItem(child.Id, nextSlot++);
                            return;
                        }
                    }
                    client.Trade.AddItem(payload.Item.ObjectId, (uint)Math.Max(0, slot));
                }
            };
            controller.ItemDroppedOnSalvage = OnItemDroppedOnSalvage;
            controller.SalvageRequested = (toolId, items) =>
            {
                if (client != null && client.Session.State == ClientSessionState.InWorld && toolId != 0 && items.Count > 0)
                    client.CreateTinkeringTool(toolId, items);
            };
            controller.HouseTabOpened = () =>
            {
                if (client != null && client.Session.State == ClientSessionState.InWorld)
                    client.QueryHouse();
            };
            controller.ItemDroppedOnSlumlord = OnItemDroppedOnSlumlord;
            controller.SlumlordBuyRequested = (slumlordId, items) =>
            {
                if (client != null && client.Session.State == ClientSessionState.InWorld)
                    client.BuyHouse(slumlordId, items);
            };
            controller.SlumlordRentRequested = (slumlordId, items) =>
            {
                if (client != null && client.Session.State == ClientSessionState.InWorld && items.Count > 0)
                    client.RentHouse(slumlordId, items);
            };
            controller.BarberApplied = finish =>
            {
                if (client != null && client.Session.State == ClientSessionState.InWorld)
                {
                    if (bridge.TryGetVisual(client.Objects.PlayerId, out var playerVisual))
                    {
                        var appliedMotion = controller.Barber.ResolveAppliedMotionTableId();
                        if (appliedMotion != 0)
                            playerVisual.SetMotionTable(appliedMotion);
                        var (destroyParticles, pesScriptId) = controller.Barber.ResolveAppliedParticleScript(finish.SetupId);
                        if (destroyParticles)
                            playerVisual.DestroyParticles();
                        if (pesScriptId != 0)
                            playerVisual.QueueScript(pesScriptId);
                    }
                    client.FinishBarber(new GameActionFinishBarber(
                        finish.BasePaletteId,
                        finish.HeadObjectId,
                        finish.HairTextureId,
                        finish.DefaultHairTextureId,
                        finish.EyesTextureId,
                        finish.DefaultEyesTextureId,
                        finish.NoseTextureId,
                        finish.DefaultNoseTextureId,
                        finish.MouthTextureId,
                        finish.DefaultMouthTextureId,
                        finish.SkinPaletteId,
                        finish.HairPaletteId,
                        finish.EyesPaletteId,
                        finish.SetupId,
                        finish.Option1,
                        finish.Option2));
                }
            };
            controller.ChessMoveRequested = (fx, fy, tx, ty) =>
            {
                if (client != null && client.Session.State == ClientSessionState.InWorld)
                    client.Session.SendAction(new GameActionChessMove(fx, fy, tx, ty));
            };
            controller.ChessPassRequested = () =>
            {
                if (client != null && client.Session.State == ClientSessionState.InWorld)
                    client.Session.SendAction(new GameActionChessMovePass());
            };
            controller.ChessStalemateRequested = offered =>
            {
                if (client != null && client.Session.State == ClientSessionState.InWorld)
                    client.Session.SendAction(new GameActionChessStalemate(offered));
            };
            controller.ChessQuitRequested = () =>
            {
                if (client != null && client.Session.State == ClientSessionState.InWorld)
                    client.Session.SendAction(new GameActionChessQuit());
            };
            controller.Chat.ExpandReplyLocally = false;
            controller.TalkFocusSquelchToggled = targetName =>
            {
                if (client == null || client.Session.State != ClientSessionState.InWorld || string.IsNullOrWhiteSpace(targetName))
                    return;
                var existing = Array.Find(client.Social.GetSquelchedCharacters(), s => string.Equals(s.Info.Name, targetName, StringComparison.OrdinalIgnoreCase));
                if (existing.CharacterId != 0)
                    client.SetCharacterSquelch(false, existing.CharacterId, existing.Info.Name);
                else
                    client.SetCharacterSquelch(true, selectedTargetId, targetName);
            };
            controller.ChatSubmitted = line =>
            {
                if (ModRuntimeBridge.InterceptCommandSending(line))
                    return;
                var trimmed = line?.Trim();
                if (TryHandleLocalSlashCommand(controller, trimmed))
                    return;
                if (client != null && client.Session.State == ClientSessionState.InWorld)
                {
                    if (!string.IsNullOrEmpty(trimmed) && trimmed[0] != '@' && trimmed[0] != '/' && trimmed[0] != ':' && trimmed[0] != ';')
                    {
                        if (TrySendViaTalkFocus(controller, trimmed))
                            return;

                        if (TryProcessSpeechPoses(controller, trimmed, out var remainingSpeech))
                        {
                            if (string.IsNullOrEmpty(remainingSpeech))
                                return;
                            line = remainingSpeech;
                        }
                    }

                    var result = client.Chat.Submit(line);
                    if (!string.IsNullOrEmpty(result.Message))
                        controller.AddChatMessage(result.Message, ChatManager.GetChannelColor(ChatMessageType.System), ChatMessageType.System);
                }
            };
            controller.LockUiChanged = () => SaveCharacterOption2(CharacterOptions2.LockUI, controller.LockUi);
            if (preferences != null)
                controller.LayoutChanged = SaveCharacterScreenLayout;
            controller.Chat.MessageInterceptor = ModRuntimeBridge.InterceptChatMessage;
            controller.ChatLinkClicked = ModRuntimeBridge.DispatchChatLinkClick;
            controller.CustomSync = ModManager.DispatchHudSync;
            controller.CustomOverlayDraw = ModManager.DispatchHudOverlay;
            return controller;
        }

        private void SaveCharacterOption2(CharacterOptions2 flag, bool enabled)
        {
            if (client == null || client.Session.State != ClientSessionState.InWorld)
                return;

            var opt1 = client.Character.Options1;
            var opt2 = enabled ? (client.Character.Options2 | flag) : (client.Character.Options2 & ~flag);
            client.SaveCharacterOptions(opt1, opt2);
            hud?.Options.SyncSavedCharacterOptions(opt1, opt2);
        }

        private void SaveCurrentPreferences()
        {
            if (preferences == null || string.IsNullOrWhiteSpace(options.PreferencesPath))
                return;

            hud?.SavePreferences(preferences);
            try
            {
                preferences.Save(options.PreferencesPath);
            }
            catch (IOException)
            {
            }
        }

        private string GetAutoScreenLayoutPath(GameWindowContext ctx, string characterName)
        {
            var worldName = client?.Session.Server?.Name;
            if (string.IsNullOrWhiteSpace(worldName))
                worldName = "Dereth";
            var charName = !string.IsNullOrWhiteSpace(characterName) ? characterName : "Character";
            var (vw, vh) = ctx?.ViewportSize ?? (1280, 720);
            return HudController.ResolveScreenLayoutPath(options.PreferencesPath, "#auto", worldName, charName, vw, vh);
        }

        private void TryLoadCharacterScreenLayout(GameWindowContext ctx)
        {
            if (hud == null || string.IsNullOrWhiteSpace(options.PreferencesPath))
                return;

            var path = GetAutoScreenLayoutPath(ctx, hud.CharacterName);
            if (!File.Exists(path))
                return;

            try
            {
                var (vw, vh) = ctx?.ViewportSize ?? (1280, 720);
                hud.Layout(vw, vh);
                hud.ApplyScreenLayout(File.ReadAllText(path));
                hud.Layout(vw, vh);
            }
            catch (IOException)
            {
            }
        }

        private void SaveCharacterScreenLayout()
        {
            if (hud == null || string.IsNullOrWhiteSpace(options.PreferencesPath))
                return;

            try
            {
                var path = GetAutoScreenLayoutPath(currentContext, hud.CharacterName);
                ClientPaths.WriteAllTextAtomic(path, hud.FormatScreenLayout());
            }
            catch (IOException)
            {
            }
        }

        private void SyncLiveSky(GameWindowContext ctx, bool force)
        {
            var region = DatManager.PortalDat?.RegionDesc;
            if (region == null || client == null || !playerBodyInitialized)
                return;

            var firstSync = lastSkyDayGroup < 0;
            var persistentAtDay = localDayOverride ?? client.Character.HasOption(CharacterOptions2.PersistentAtDay);
            var weatherEnabled = !client.Character.HasOption(CharacterOptions1.DisableMostWeatherEffects);
            if (force || firstSync || weatherEnabled != lastWeatherEnabled)
            {
                lastWeatherEnabled = weatherEnabled;
                ctx.SetWeatherEnabled(weatherEnabled);
            }

            var distanceFogDisabled = client.Character.HasOption(CharacterOptions2.DisableDistanceFog);
            if (force || firstSync || distanceFogDisabled != lastDistanceFogDisabled)
            {
                lastDistanceFogDisabled = distanceFogDisabled;
                ctx.SetDistanceFogDisabled(distanceFogDisabled);
            }

            var serverTime = client.Session.Connection.ServerTime;
            if (serverTime is double t)
            {
                var (dayGroup, phase) = SkyState.ComputeDayGroupAndPhase(region, t);
                if (!force && !firstSync && dayGroup == lastSkyDayGroup && persistentAtDay == lastPersistentAtDay && MathF.Abs(phase - lastSkyPhase) < 1e-7f)
                    return;

                lastSkyDayGroup = dayGroup;
                lastSkyPhase = phase;
                lastPersistentAtDay = persistentAtDay;
                ctx.UpdateSky(dayGroup, phase, persistentAtDay ? 0.5f : null);
            }
            else if (force || firstSync)
            {
                lastPersistentAtDay = persistentAtDay;
                ctx.UpdateSky(0, 0.5f, persistentAtDay ? 0.5f : null);
            }
        }

        private string FormatCoordinatesCached(Vector3 worldOrigin)
        {
            var ew = worldOrigin.X / 240f - 101.95f;
            var ns = worldOrigin.Y / 240f - 101.95f;
            var nsTenths = (int)MathF.Round(ns * 10f);
            var ewTenths = (int)MathF.Round(ew * 10f);
            if (nsTenths != lastCoordNsTenths || ewTenths != lastCoordEwTenths)
            {
                lastCoordNsTenths = nsTenths;
                lastCoordEwTenths = ewTenths;
                cachedCoordText = FormatCoordinates(worldOrigin);
            }
            return cachedCoordText;
        }

        private void SyncHudState(GameWindowContext ctx, KnownObject[] allObjects, KnownObject player, double now)
        {
            var charVer = client.Character.Version;
            if (charVer != lastVitalsCharVersion)
            {
                lastVitalsCharVersion = charVer;
                cachedVitals = ComputeVitals(client.Character);
            }
            var vitals = cachedVitals;
            hud.Vitals = vitals;
            var playerOrigin = playerBodyInitialized ? playerBody.WorldOrigin : (player != null && player.Position.IsInWorld ? KnownObjectBridge.ToWorldOrigin(player.Position) : Vector3.Zero);
            hud.CoordinatesText = FormatCoordinatesCached(playerOrigin);
            var playerCellId = playerBodyInitialized ? playerBody.CellId : (player?.Position.Cell ?? 0u);
            var playerOrient = playerBodyInitialized ? playerBody.Orientation : (player?.Position.Frame.Orientation ?? Quaternion.Identity);
            var playerIndoor = playerCellId != 0 && DatWorldCollision.IsIndoor(playerCellId);
            hud.RadarIndoor = playerIndoor;
            hud.RadarRangeMeters = playerIndoor ? 25f : 75f;
            hud.ShowRadarCoords = client.Character.HasOption(CharacterOptions1.CoordinatesOnRadar);
            var fwd = Vector3.Transform(Vector3.UnitY, playerOrient);
            var fwdLen = MathF.Sqrt(fwd.X * fwd.X + fwd.Y * fwd.Y);
            var fx = fwdLen > 1e-4f ? fwd.X / fwdLen : 0f;
            var fy = fwdLen > 1e-4f ? fwd.Y / fwdLen : 1f;
            hud.PlayerHeadingDegrees = MathF.Atan2(fx, fy) * (180f / MathF.PI);
            hud.ServerClockSeconds = client.Session.Connection.ServerTime ?? inWorldSeconds;

            var selfFlags = player?.Weenie.ObjectFlags ?? ObjectDescriptionFlag.None;
            var selfIsPk = (selfFlags & ObjectDescriptionFlag.PlayerKiller) != 0;
            var selfIsPkLite = (selfFlags & ObjectDescriptionFlag.PkLiteStatus) != 0;
            var rangeSq = hud.RadarRangeMeters * hud.RadarRangeMeters;
            radarBlipsScratch.Clear();
            foreach (var obj in allObjects)
            {
                if (obj.Id == client.Objects.PlayerId || !obj.Position.IsInWorld)
                    continue;
                if ((obj.Weenie.ObjectFlags & ObjectDescriptionFlag.UiHidden) != 0)
                    continue;
                if (obj.Weenie.RadarBehavior is not RadarBehavior rb || rb == RadarBehavior.Undefined || rb == RadarBehavior.ShowNever)
                    continue;

                Vector3 objOrigin;
                if (client.Motion.IsAvailable)
                {
                    if (!physicsSnapshots.TryGetValue(obj.Id, out var objSnap))
                        continue;
                    objOrigin = KnownObjectBridge.ToWorldOrigin(objSnap.Position);
                }
                else
                    objOrigin = KnownObjectBridge.ToWorldOrigin(obj.Position);

                var wx = objOrigin.X - playerOrigin.X;
                var wy = objOrigin.Y - playerOrigin.Y;
                if (wx * wx + wy * wy > rangeSq)
                    continue;

                var localRight = wx * fy - wy * fx;
                var localForward = wx * fx + wy * fy;
                var wz = objOrigin.Z - playerOrigin.Z;
                var (blipColor, blipShape) = ResolveRadarBlipVisual(obj, hud.Social, selfIsPk, selfIsPkLite, player?.Weenie.MonarchId ?? 0u);
                radarBlipsScratch.Add(new RadarBlip(
                    localRight,
                    localForward,
                    blipColor,
                    obj.Id,
                    obj.Weenie.Name,
                    wz,
                    blipShape,
                    obj.Id == selectedTargetId));
            }
            hud.SetRadarBlips(radarBlipsScratch);

            var stance = player?.Motion?.State.CurrentStyle is MotionStance ms && ms != MotionStance.Invalid
                ? ms
                : player?.Motion?.CurrentStyle is MotionStance outerMs && outerMs != MotionStance.Invalid
                    ? outerMs
                    : MotionStance.NonCombat;
            if (charVer != lastCharacterVersion || stance != lastPushedStance || vitals.Stamina != lastPushedStamina)
            {
                var prevStamina = lastPushedStamina;
                lastPushedStance = stance;
                lastPushedStamina = vitals.Stamina;
                PushMovementStats(ctx, vitals.Stamina, stance);
                // Retail CommandInterpreter::HandleExhaustion drops run mode when stamina hits 0 and restores ToggleRun on recovery.
                if (prevStamina > 0 && vitals.Stamina <= 0)
                    client.Motion.Run(false);
                else if (prevStamina == 0 && vitals.Stamina > 0)
                    client.Motion.Run(client.Character.HasOption(CharacterOptions1.ToggleRun));
            }

            var currentMode = client.Combat.Mode;
            if (currentMode != lastSyncedCombatMode)
            {
                lastSyncedCombatMode = currentMode;
                OnCombatModeChanged(currentMode);
            }
            hud.CurrentCombatMode = currentMode;
            hud.AdvancedCombatUi = client.Character.HasOption(CharacterOptions1.AdvancedCombatUI);
            hud.AutoRepeatAttackOption = client.Character.HasOption(CharacterOptions1.AutoRepeatAttack);
            hud.AutoTargetOption = client.Character.HasOption(CharacterOptions1.AutoTarget);
            hud.KeepTargetInViewOption = client.Character.HasOption(CharacterOptions1.ViewCombatTarget);
            hud.ShowSpellDurations = client.Character.HasOption(CharacterOptions1.SpellDuration);
            hud.StayInChatMode = client.Character.HasOption(CharacterOptions1.StayInChatMode);
            hud.SideBySideVitals = client.Character.HasOption(CharacterOptions1.SideBySideVitals);
            hud.Chat.ShowTimestamps = client.Character.HasOption(CharacterOptions2.TimeStamp);
            var serverLocked = client.Character.HasOption(CharacterOptions2.LockUI);
            if (hud.LockUi != serverLocked)
                hud.SetLockUi(serverLocked, notify: false);
            var allegRefreshVer = client.Character.AllegianceRefreshVersion;
            if (allegRefreshVer != lastAllegianceRefreshVersion)
            {
                lastAllegianceRefreshVersion = allegRefreshVer;
                client.SetAllegiancePanelOpen(true);
            }
            var netStats = client.Session.Connection.GetStatistics();
            if (netStats.DatagramsReceived != lastTransportDatagramsReceived)
            {
                lastTransportDatagramsReceived = netStats.DatagramsReceived;
                lastServerPacketTime = inWorldSeconds;
            }
            var totalNetPkts = netStats.DatagramsSent + netStats.DatagramsReceived;
            var lostNetPkts = netStats.PacketsResent + netStats.DatagramsDropped;
            hud.SecondsSinceLastServerPacket = Math.Max(0.0, inWorldSeconds - lastServerPacketTime);
            hud.LinkRoundTripMs = measuredPingRttMs ?? (netStats.RoundTripTime.HasValue ? netStats.RoundTripTime.Value * 1000f : null);
            var selUseable = true;
            if (selectedTargetId != 0 && client.Objects.TryGet(selectedTargetId, out var selObj))
            {
                var u = selObj.Weenie.Usable ?? Usable.Undef;
                selUseable = (u != Usable.Undef && u != Usable.No)
                    || selObj.Weenie.ObjectFlags.HasFlag(ObjectDescriptionFlag.Player)
                    || ObjectTable.IsContainerObject(selObj)
                    || (selObj.Weenie.ValidLocations ?? EquipMask.None) != EquipMask.None;
            }
            hud.SelectedTargetUseable = selUseable;
            hud.LinkPacketLossPercent = totalNetPkts > 0 ? (float)Math.Clamp(lostNetPkts * 100.0 / totalNetPkts, 0.0, 100.0) : 0f;
            hud.LinkDatagramsSent = netStats.DatagramsSent;
            hud.LinkDatagramsReceived = netStats.DatagramsReceived;
            hud.LinkPacketsResent = netStats.PacketsResent;
            hud.IsDualWieldStance = stance == MotionStance.DualWieldCombat;
            hud.RecklessnessTrained = (client.Character.GetSkill((Skill)0x32)?.Advancement ?? 0) >= SkillAdvancementClass.Trained;

            if (hud.KeepTargetInViewOption
                && (currentMode == CombatMode.Melee || currentMode == CombatMode.Missile)
                && selectedTargetId != 0
                && playerBodyInitialized
                && IsValidCombatTarget(selectedTargetId)
                && client.Objects.TryGet(selectedTargetId, out var combatTarget)
                && combatTarget.Position.IsInWorld)
            {
                ctx.TrackWorldTarget(playerBody.WorldOrigin, playerBody.Orientation, ResolveObjectOrigin(combatTarget), (float)lastFrameDt);
            }

            SyncSelectedSpellTargetCompatibility();

            while (pendingFeedback.TryDequeue(out var fb))
            {
                if (fb.Chat)
                    hud.AddChatMessage(fb.Text, fb.Color, ChatMessageType.System);
                if (fb.Notice)
                    hud.AddScreenNotice(fb.Text);
            }

            if (openGroundContainerId != 0)
            {
                if (!client.Objects.TryGet(openGroundContainerId, out var gc)
                    || (gc.Position.IsInWorld && Vector3.DistanceSquared(playerOrigin, ResolveObjectOrigin(gc)) > ComputeContainerCloseRadiusSq(gc)))
                {
                    openGroundContainerId = 0;
                    activeGroundContainerId = 0;
                    hud.CloseGroundContainer(notify: true);
                }
            }

            if (hud.Vendor.IsOpen)
            {
                if (!client.Objects.TryGet(hud.Vendor.VendorId, out var vObj)
                    || (vObj.Position.IsInWorld && Vector3.DistanceSquared(playerOrigin, ResolveObjectOrigin(vObj)) > 8.5f * 8.5f))
                    hud.CloseVendor(confirmIfBasketsNonEmpty: false);
            }

            if (client.Trade.IsOpen)
            {
                if (pendingTradeAddItemId != 0)
                {
                    var addId = pendingTradeAddItemId;
                    var expectedPartner = pendingTradePartnerId;
                    pendingTradeAddItemId = 0;
                    pendingTradePartnerId = 0;
                    if (expectedPartner == 0 || client.Trade.PartnerId == expectedPartner)
                        client.Trade.AddItem(addId, 0);
                }

                if (!client.Objects.TryGet(client.Trade.PartnerId, out var partnerObj)
                    || (partnerObj.Position.IsInWorld && Vector3.DistanceSquared(playerOrigin, ResolveObjectOrigin(partnerObj)) > 5.0f * 5.0f))
                    client.Trade.Close();
            }

            var tradeVer = client.Trade.Version;
            if (tradeVer != lastTradeVersion || inventorySyncDirty)
            {
                lastTradeVersion = tradeVer;
                SyncTradeState();
            }

            var characterChanged = charVer != lastCharacterVersion;
            var objectCountChanged = allObjects.Length != lastSyncedObjectCount;
            if (inventorySyncDirty || characterChanged || objectCountChanged)
            {
                inventorySyncDirty = false;
                lastCharacterVersion = charVer;
                lastSyncedObjectCount = allObjects.Length;

                var name = client.Character.GetString(PropertyString.Name) ?? player?.Name;
                if (!string.IsNullOrEmpty(name))
                    hud.CharacterName = name;

                if (characterChanged)
                {
                    var strength = GetEffectiveAttribute(client.Character, PropertyAttribute.Strength, 100);
                    var encumbrance = client.Character.GetInt(PropertyInt.EncumbranceVal) ?? 0;
                    var encumberAugs = (uint)Math.Max(0, client.Character.GetInt(PropertyInt.AugmentationIncreasedCarryingCapacity) ?? 0);
                    var capacity = MovementRules.GetBurdenCapacity((uint)Math.Max(0, strength), encumberAugs);
                    var burdenPct = capacity > 0f ? Math.Clamp((int)MathF.Floor(encumbrance * 100f / capacity), 0, 300) : 0;
                    hud.BurdenPercent = burdenPct;
                    // Retail CPlayerSystem::OnLoadChanged (PlayerSystem.c:2186,2196) emits encumbrance warnings on channel 0x1A.
                    var encTier = burdenPct >= 200 ? 2 : burdenPct >= 100 ? 1 : 0;
                    if (lastEncumbranceTier >= 0 && encTier > lastEncumbranceTier)
                    {
                        var encMsg = encTier >= 2 ? "You are severely encumbered!" : "You are encumbered!";
                        hud.AddChatMessage(encMsg, null, (ChatMessageType)ChatManager.TransientNoticeChannel);
                    }
                    lastEncumbranceTier = encTier;
                    hud.AetheriaSlotsMask = client.Character.GetInt((PropertyInt)0x142) ?? 0;
                    hud.ClearAwaitingStatRaise();

                    var vitaeMult = client.Character.Vitae is Enchantment ve && ve.StatModValue > 0f ? ve.StatModValue : 1f;
                    var deathLvl = client.Character.GetInt(PropertyInt.DeathLevel) ?? 0;
                    var charLvl = client.Character.GetInt(PropertyInt.Level) ?? 1;
                    var vitaePool = client.Character.GetInt(PropertyInt.VitaeCpPool) ?? 0;
                    hud.UpdateVitae(vitaeMult, deathLvl, charLvl, vitaePool, isInitialSync: !vitaeInitialized);
                    vitaeInitialized = true;

                    SyncCharacterSheet();
                    SyncEnchantments();
                    lastEnchantSyncTime = now;
                }

                SyncInventoryAndSpells();
            }
            else if ((hud.BeneficialEnchantments.Count > 0 || hud.HarmfulEnchantments.Count > 0) && now - lastEnchantSyncTime >= 0.25)
            {
                SyncEnchantments();
                lastEnchantSyncTime = now;
            }

            var socialVer = client.Social.Version;
            if (socialVer != lastSocialVersion || charVer != lastSocialCharacterVersion || selectedTargetId != lastSocialTargetId)
            {
                lastSocialVersion = socialVer;
                lastSocialCharacterVersion = charVer;
                lastSocialTargetId = selectedTargetId;
                SyncSocialState();
            }

            if (now - lastMapSyncTime >= 0.25 || (hud.ShowPanelsDock && hud.ActiveTab == HudPanelTab.Map))
            {
                lastMapSyncTime = now;
                SyncMapState(playerOrigin, playerIndoor);
            }

            hud.Contracts.CurrentClockSeconds = client.ElapsedSeconds;
            hud.Options.SyncSavedCharacterOptions(client.Character.Options1, client.Character.Options2);
            if (inPortalSpace)
                ctx.StopAmbientAudio();
            else
                ctx.UpdateAmbientAudio(playerCellId, playerOrigin, lastFrameDt);
            if (charVer != lastContractCharacterVersion || (hud.Contracts.Contracts.Count > 0 && hud.ShowPanelsDock && hud.ActiveTab == HudPanelTab.Journal && now - lastContractSyncTime >= 0.5))
            {
                lastContractCharacterVersion = charVer;
                lastContractSyncTime = now;
                SyncContractsState();
            }

            if (hud.Book.IsOpen && hud.Book.BookId != 0 && !IsObjectOwnedByPlayer(hud.Book.BookId))
            {
                var outOfRange = !client.Objects.TryGet(hud.Book.BookId, out var bookObj)
                    || !bookObj.Position.IsInWorld
                    || Vector3.Distance(playerOrigin, ResolveObjectOrigin(bookObj)) > 8.5f;
                if (outOfRange)
                    hud.CloseDockOrRestorePrevious();
            }

            SyncSalvageHousingAndBarber(playerOrigin);
            SyncPaperdollPreview(ctx, player);
        }

        private void SyncPaperdollPreview(GameWindowContext ctx, KnownObject player)
        {
            if (player == null)
            {
                ctx.SetCharacterPreview(default);
                ctx.SetInlineCharacterPreview(HudController.BarberViewportElementId, default);
                ctx.SetInlineCharacterPreview(HudController.ExamineCreatureViewportElementId, default);
                ctx.SetInlineCharacterPreview(HudController.PaperdollViewportElementId, default);
                return;
            }

            if (!inPortalSpace && hud.IsBarberViewportActive)
            {
                var (barberSetupId, barberAppearance) = hud.Barber.BuildPreviewSpec();
                if (barberSetupId != 0)
                {
                    var barberHeritage = hud.Barber.HeritageGroup;
                    ctx.SetCharacterPreview(new CharacterPreviewState(
                        Visible: true,
                        Viewport: hud.BarberViewportRect,
                        SetupId: barberSetupId,
                        BackgroundSetupId: 0,
                        AppearanceVersion: hud.Barber.AppearanceVersion,
                        Appearance: barberAppearance,
                        HeadingDegrees: hud.Barber.HeadingDegrees,
                        CameraPosition: CharGenController.GetPreviewCameraPosition(barberHeritage, faceZoom: true),
                        IsOlthoi: hud.Barber.IsOlthoi,
                        InlineElementId: HudController.BarberViewportElementId,
                        MotionTableId: player.Physics.MotionTableId ?? 0));
                }
                else
                    ctx.SetInlineCharacterPreview(HudController.BarberViewportElementId, default);
            }
            else
                ctx.SetInlineCharacterPreview(HudController.BarberViewportElementId, default);

            if (!inPortalSpace
                && hud.IsExamineCreatureViewportActive
                && hud.CurrentExamine != null
                && bridge.TryGetVisual(hud.CurrentExamine.ObjectId, out var examineVisual)
                && examineVisual.SetupId != 0)
            {
                // Retail BasicCreatureExamineUI::Init (gmExaminationUI.c:431): auto-frame camera from bounding box and viewport aspect.
                var rect = hud.ExamineCreatureViewportRect;
                var aspect = rect.Width > 0 ? (float)rect.Height / rect.Width : 1f;
                var (_, radius) = examineVisual.GetWorldSelectionSphere();
                var h = Math.Max(0.8f, radius * 1.8f);
                var w = Math.Max(0.6f, radius * 1.2f);
                var fit = (h / w >= aspect) ? h : w * aspect;
                var dist = Math.Clamp(fit * 1.2071068f + w * 0.5f, 1.4f, 12.0f);
                var camPos = new Vector3(0f, -dist, h * 0.5f);
                uint examineMtable = 0;
                if (client.Objects.TryGet(hud.CurrentExamine.ObjectId, out var examineObj))
                    examineMtable = examineObj.Physics.MotionTableId ?? 0;

                ctx.SetInlineCharacterPreview(HudController.ExamineCreatureViewportElementId, new CharacterPreviewState(
                    Visible: true,
                    Viewport: rect,
                    SetupId: examineVisual.SetupId,
                    BackgroundSetupId: 0,
                    AppearanceVersion: examineVisual.AppearanceVersion,
                    Appearance: examineVisual.Appearance,
                    HeadingDegrees: hud.ExamineCurrentHeading,
                    CameraPosition: camPos,
                    IsOlthoi: false,
                    InlineElementId: HudController.ExamineCreatureViewportElementId,
                    MotionTableId: examineMtable));
            }
            else
                ctx.SetInlineCharacterPreview(HudController.ExamineCreatureViewportElementId, default);

            if (hud.IsPaperdollViewportActive
                && bridge.TryGetVisual(client.Objects.PlayerId, out var playerVisual)
                && playerVisual.SetupId != 0)
            {
                var heritage = (HeritageGroup)(client.Character.GetInt(PropertyInt.HeritageGroup) ?? 0);
                // Retail gmPaperDollUI::gmPaperDollUI / UpdateForRace: static frame 1, 0.0 FPS pose from DidMapper 0x25000000 category 7.
                var poseEnum = (uint)heritage switch
                {
                    12u => 0x10000011u, // Gear Knight
                    13u => 0x10000013u, // Undead
                    _ => 0x10000005u
                };
                var paperdollAnimId = ItemIconComposite.ResolveUiAssetId(poseEnum);
                ctx.SetInlineCharacterPreview(HudController.PaperdollViewportElementId, new CharacterPreviewState(
                    Visible: true,
                    Viewport: hud.PaperdollViewportRect,
                    SetupId: playerVisual.SetupId,
                    BackgroundSetupId: 0,
                    AppearanceVersion: playerVisual.AppearanceVersion,
                    Appearance: playerVisual.Appearance,
                    HeadingDegrees: hud.PaperdollCurrentHeading,
                    CameraPosition: HudController.GetPaperdollCameraPosition(heritage, hud.PaperdollZoomOffset),
                    IsOlthoi: heritage == HeritageGroup.Olthoi || heritage == HeritageGroup.OlthoiAcid,
                    InlineElementId: HudController.PaperdollViewportElementId,
                    MotionTableId: paperdollAnimId != 0 ? 0u : (player.Physics.MotionTableId ?? 0),
                    AnimationId: paperdollAnimId,
                    AnimationFps: 0f));
            }
            else
                ctx.SetInlineCharacterPreview(HudController.PaperdollViewportElementId, default);
        }

        private void PushMovementStats(GameWindowContext ctx, int currentStamina, MotionStance stance)
        {
            var runSkill = ComputeEffectiveSkill(client.Character, Skill.Run, fallback: 20);
            var jumpSkill = ComputeEffectiveSkill(client.Character, Skill.Jump, fallback: 20);
            var strength = GetEffectiveAttribute(client.Character, PropertyAttribute.Strength, 100);
            var encumbrance = client.Character.GetInt(PropertyInt.EncumbranceVal) ?? 0;
            var encumberAugs = (uint)Math.Max(0, client.Character.GetInt(PropertyInt.AugmentationIncreasedCarryingCapacity) ?? 0);
            var capacity = MovementRules.GetBurdenCapacity((uint)Math.Max(0, strength), encumberAugs);
            var burdenLoad = capacity > 0f ? encumbrance / capacity : 0f;
            var runByDefault = client.Character.HasOption(CharacterOptions1.ToggleRun);
            ctx.UpdateMovementStats(runSkill, jumpSkill, currentStamina, burdenLoad, stance, runByDefault);
        }

        private void EnqueueFeedback(string text, bool isError = true, bool notice = true, bool chat = false)
        {
            if (string.IsNullOrWhiteSpace(text))
                return;

            var color = isError
                ? ChatManager.GetChannelColor(ChatMessageType.Combat)
                : ChatManager.GetChannelColor(ChatMessageType.System);
            pendingFeedback.Enqueue((text, color, notice, chat));
        }

        private static string FormatConfirmationPrompt(ConfirmationType type, string rawText)
        {
            if (string.IsNullOrWhiteSpace(rawText))
                return "Do you accept?";

            if (type == ConfirmationType.CraftInteraction
                || type == ConfirmationType.AlterSkill
                || type == ConfirmationType.AlterAttribute
                || type == ConfirmationType.Augmentation)
            {
                var trimmed = rawText.Trim();
                return trimmed.EndsWith("?", StringComparison.Ordinal) ? trimmed : trimmed + " Continue?";
            }

            if (rawText.Contains(' '))
                return rawText;

            return type switch
            {
                ConfirmationType.SwearAllegiance => $"{rawText} would like to swear allegiance to you. Do you accept?",
                ConfirmationType.Fellowship => $"{rawText} has invited you to join their fellowship. Do you accept?",
                _ => rawText
            };
        }

        public static string FormatCoordinates(Vector3 worldOrigin)
        {
            var ew = worldOrigin.X / 240f - 101.95f;
            var ns = worldOrigin.Y / 240f - 101.95f;
            return string.Create(CultureInfo.InvariantCulture, $"{MathF.Abs(ns):F1}{(ns >= 0f ? 'N' : 'S')},{MathF.Abs(ew):F1}{(ew >= 0f ? 'E' : 'W')}");
        }

        private string BuildJournalFilePath(string characterName)
        {
            var worldName = client?.Session.Server?.Name;
            if (string.IsNullOrWhiteSpace(worldName))
                worldName = "Dereth";
            var safeWorld = SanitizeFilenameToken(worldName);
            var safeChar = SanitizeFilenameToken(string.IsNullOrWhiteSpace(characterName) ? "Character" : characterName);
            var dir = Path.GetDirectoryName(options.PreferencesPath);
            if (string.IsNullOrWhiteSpace(dir))
                dir = Environment.CurrentDirectory;
            return Path.Combine(dir, $"Journal-{safeWorld}-{safeChar}.txt");
        }

        private static string SanitizeFilenameToken(string value)
        {
            var invalid = Path.GetInvalidFileNameChars();
            var chars = value.ToCharArray();
            for (var i = 0; i < chars.Length; i++)
                if (Array.IndexOf(invalid, chars[i]) >= 0)
                    chars[i] = '_';
            return new string(chars);
        }

        private void SyncMapState(Vector3 playerOrigin, bool isIndoors)
        {
            if (hud == null || client == null)
                return;

            var map = hud.Map;
            map.IsIndoors = isIndoors;
            if (!isIndoors)
            {
                map.HasPlayerPosition = true;
                map.PlayerCoordX = playerOrigin.X / 240.0 - 101.95;
                map.PlayerCoordY = playerOrigin.Y / 240.0 - 101.95;
            }
            else
                map.HasPlayerPosition = false;

            if (client.Session.Connection.ServerTime is double st)
            {
                var ddt = new DerethDateTime(st);
                map.DateTimeText = $"Date: {ddt.MonthNameToString()} {ddt.Day}, {ddt.Year} P.Y.\nTime: {ddt.TimeToString()}";
            }

            if (client.Character.House is HouseData house && house.Type != HouseType.Apartment && house.Position.Cell != 0 && HudMapState.TryCellIdToCoords(house.Position.Cell, out var hx, out var hy))
            {
                map.HasHousePosition = true;
                map.HouseCoordX = hx;
                map.HouseCoordY = hy;
            }
            else
                map.HasHousePosition = false;

            SyncHousePanelState();
        }

        private void SyncContractsState()
        {
            if (hud == null || client == null)
                return;

            var tracked = client.Character.GetContracts();
            var table = DatManager.PortalDat?.ContractTable?.Contracts;
            var list = hud.Contracts.Contracts;
            list.Clear();
            for (var i = 0; i < tracked.Length; i++)
            {
                var tc = tracked[i];
                var tr = tc.Tracker;
                ACE.DatLoader.Entity.Contract dat = null;
                table?.TryGetValue(tr.ContractId, out dat);

                var inProgressOrCounted = tr.Stage == ContractStage.InProgress || (uint)tr.Stage >= 4u;
                var useEndNpc = (inProgressOrCounted || string.IsNullOrEmpty(dat?.NameNPCStart)) && !string.IsNullOrEmpty(dat?.NameNPCEnd);
                var contactName = useEndNpc ? dat.NameNPCEnd : dat?.NameNPCStart ?? string.Empty;
                var contactPos = (inProgressOrCounted || dat?.LocationNPCStart == null || dat.LocationNPCStart.ObjCellID == 0)
                    && dat?.LocationNPCEnd != null && dat.LocationNPCEnd.ObjCellID != 0
                    ? dat.LocationNPCEnd
                    : dat?.LocationNPCStart;
                var hasTimer = !string.IsNullOrEmpty(dat?.QuestflagTimer) || tr.TimeWhenDone > 0.0;
                var hasRepeat = !string.IsNullOrEmpty(dat?.QuestflagRepeatTime) || tr.TimeWhenRepeats > 0.0;

                list.Add(new HudContractEntry(
                    tr.ContractId,
                    !string.IsNullOrEmpty(dat?.ContractName) ? dat.ContractName : $"Contract #{tr.ContractId}",
                    (uint)tr.Stage,
                    tr.TimeWhenDone,
                    tr.TimeWhenRepeats,
                    tc.ReceivedAtSeconds,
                    dat?.Description ?? string.Empty,
                    dat?.DescriptionProgress ?? string.Empty,
                    contactName,
                    FormatDatPosition(contactPos),
                    FormatDatPosition(dat?.LocationQuestArea),
                    hasTimer,
                    hasRepeat));
            }

            var displayId = client.Character.DisplayContractId;
            if (displayId != 0 && hud.Contracts.SelectedContractId == 0 && list.Exists(c => c.ContractId == displayId))
                hud.Contracts.SelectedContractId = displayId;
            else if (hud.Contracts.SelectedContractId != 0 && !list.Exists(c => c.ContractId == hud.Contracts.SelectedContractId))
                hud.Contracts.SelectedContractId = list.Count > 0 ? list[0].ContractId : 0u;
        }

        private static float ComputeContainerCloseRadiusSq(KnownObject obj)
        {
            var radius = obj?.Weenie.UseRadius is float ur && ur > 0f ? ur : 8.5f;
            return radius * radius;
        }

        private static string FormatDatPosition(ACE.DatLoader.Entity.Position pos)
        {
            if (pos == null || pos.ObjCellID == 0)
                return string.Empty;
            return HudMapState.TryCellIdToCoords(pos.ObjCellID, out var cx, out var cy)
                ? HudMapState.FormatCoordinates(cx, cy)
                : "Indoors";
        }

        public static UiColor RadarColorToUi(RadarColor color) => (int)color switch
        {
            (int)RadarColor.Blue => new UiColor(90, 150, 255, 255),
            (int)RadarColor.Gold => new UiColor(255, 171, 0, 255),
            (int)RadarColor.Purple => new UiColor(191, 99, 255, 255),
            (int)RadarColor.Red => new UiColor(255, 70, 70, 255),
            (int)RadarColor.Pink => new UiColor(255, 140, 210, 255),
            (int)RadarColor.Green => new UiColor(80, 210, 80, 255),
            // Retail gmRadarUI::GetBlipColor uses 0x0A for Fellowship BrightGreen while ACE defines BrightGreen as 0x10.
            10 or (int)RadarColor.BrightGreen => new UiColor(0, 255, 0, 255),
            (int)RadarColor.Yellow => new UiColor(255, 255, 128, 255),
            (int)RadarColor.Cyan => new UiColor(100, 240, 255, 255),
            _ => UiColor.White
        };
    }
}
