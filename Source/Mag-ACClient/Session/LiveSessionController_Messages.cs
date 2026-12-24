using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using ACE.Entity.Enum;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameActions;
using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.GameMessages;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Assets;
using Mag_ACClient.Core;
using Mag_ACClient.Core.Networking;
using Mag_ACClient.Mods;
using Mag_ACClient.Render;
using Mag_ACClient.UI;
using Microsoft.Extensions.Logging;

namespace Mag_ACClient
{
    public sealed partial class LiveSessionController
    {
        private void ReadInboundMessages(GameWindowContext ctx)
        {
            while (client.Messages.TryRead(out var msg))
            {
                drainedOpcode = msg.Opcode;
                ArrivedMessage arrived = msg;
                if (ChatMessage.TryRead(arrived, out var chat))
                {
                    HandleChatMessage(arrived, chat);
                    continue;
                }

                var data = msg.Data.Span;
                var msgOpcode = (GameMessageOpcode)msg.Opcode;
                var evId = msgOpcode == GameMessageOpcode.GameEvent && data.Length >= 16
                    ? BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(12))
                    : 0u;
                ModRuntimeBridge.NotifyInboundMessage(msg.Opcode, evId, data);

                if (msgOpcode == GameMessageOpcode.GameEvent && TradeUpdate.TryRead(arrived, out var tradeUpd))
                {
                    switch (tradeUpd.Kind)
                    {
                        case TradeUpdateKind.Registered:
                            ModRuntimeBridge.NotifyTradeOpened(tradeUpd.PartnerId);
                            break;
                        case TradeUpdateKind.Closed:
                            ModRuntimeBridge.NotifyTradeClosed(tradeUpd.PartnerId);
                            EnqueueFeedback("The trade has been cancelled.", isError: false);
                            break;
                        case TradeUpdateKind.ItemAdded:
                            ModRuntimeBridge.NotifyTradeItemAdded(tradeUpd.ItemId, tradeUpd.Side == TradeSide.Self);
                            break;
                        case TradeUpdateKind.Accepted:
                            if (tradeUpd.SourceId != 0)
                                ModRuntimeBridge.NotifyTradeAccepted(tradeUpd.SourceId);
                            break;
                    }
                }

                switch (msgOpcode)
                {
                    case GameMessageOpcode.ObjectCreate:
                        if (data.Length >= 8)
                        {
                            var createdId = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(4));
                            if (client.Objects.TryGet(createdId, out var createdObj))
                                ModRuntimeBridge.NotifyObjectCreated(createdObj);
                        }
                        break;
                    case GameMessageOpcode.CharacterError:
                        if (data.Length >= 8)
                        {
                            var err = (CharacterError)BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(4));
                            var errText = FormatCharacterError(err);
                            if (errText == null)
                                break;

                            if (IsFatalCharacterError(err))
                            {
                                ShowDisconnected(ctx, errText);
                                return;
                            }

                            // retail: gmUIFlow::RecvNotice_CharacterError closes the game screen for character selection
                            if (phase == Phase.InWorld && client.Session.Characters is GameMessageCharacterList kept)
                            {
                                TeardownWorldState(ctx);
                                ReturnToCharacterSelect(ctx, kept, errText);
                                return;
                            }
                        }
                        break;

                    case GameMessageOpcode.Sound:
                        if (data.Length >= 16)
                        {
                            var objId = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(4));
                            var soundType = (Sound)BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(8));
                            var volume = BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(data.Slice(12)));
                            HandleSoundMessage(ctx, objId, soundType, volume);
                        }
                        break;

                    case GameMessageOpcode.AdminEnvirons:
                        if (msg.TryRead(out GameMessageAdminEnvirons env))
                        {
                            var environOv = SkyOverrideState.FromEnvironChange((int)env.Change);
                            if (environOv.HasValue)
                            {
                                ctx.SetSkyOverride(environOv.Value);
                                if (hud != null)
                                    hud.RadarBlank = environOv.Value.RadarBlank;
                            }
                            ctx.PlayEnvironSound((int)env.Change);
                        }
                        break;

                    case GameMessageOpcode.PlayEffect:
                        if (data.Length >= 16)
                        {
                            var objId = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(4));
                            var playScript = (PlayScript)BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(8));
                            var mod = BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(data.Slice(12)));
                            PlayEffect(objId, visual => visual.QueueScriptFromTable(playScript, mod));
                        }
                        break;

                    case GameMessageOpcode.PlayScriptId:
                        if (data.Length >= 12)
                        {
                            var objId = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(4));
                            var scriptId = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(8));
                            PlayEffect(objId, visual => visual.QueueScript(scriptId));
                        }
                        break;

                    case GameMessageOpcode.PlayerTeleport:
                        StepPortalTransition(ctx, 0.0, worldLoadingOrTeleporting: true);
                        break;

                    case GameMessageOpcode.AccountBoot:
                        msg.TryRead(out GameMessageAccountBoot boot);
                        ShowDisconnected(ctx, FormatAccountBoot(boot));
                        return;

                    case GameMessageOpcode.AccountBanned:
                        msg.TryRead(out GameMessageAccountBanned banned);
                        ShowDisconnected(ctx, FormatAccountBanned(banned));
                        return;

                    case GameMessageOpcode.CharacterList:
                        // While logging off, the log-off task takes the list: taking it here would leave the task behind and block the next log off.
                        if (phase != Phase.LoggingOff && msg.TryRead(out GameMessageCharacterList forceList))
                        {
                            TeardownWorldState(ctx);
                            EnterCharacterSelect(ctx, forceList, allowAutoEnter: false);
                            return;
                        }
                        break;

                    case GameMessageOpcode.ObjectDelete:
                        if (msg.TryRead(out GameMessageObjectDelete deletedObj))
                        {
                            ModRuntimeBridge.NotifyObjectDeleted(deletedObj.ObjectId);
                            openedCorpses.Remove(deletedObj.ObjectId);
                            pendingEffects.RemoveAll(effect => effect.ObjectId == deletedObj.ObjectId);
                        }
                        break;

                    case GameMessageOpcode.InventoryRemoveObject:
                        inventorySyncDirty = true;
                        if (data.Length >= 8)
                        {
                            var removedId = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(4));
                            RemoveShortcutsNoLongerCarried(removedId);
                            if (client.Objects.TryGet(removedId, out var removedInvObj))
                                ModRuntimeBridge.NotifyObjectChanged(removedInvObj);
                        }
                        break;

                    case GameMessageOpcode.SetStackSize:
                        inventorySyncDirty = true;
                        if (data.Length >= 9 && client.Objects.TryGet(BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(5)), out var stackChangedObj))
                            ModRuntimeBridge.NotifyObjectChanged(stackChangedObj);
                        break;

                    case GameMessageOpcode.UpdatePosition:
                        if (data.Length >= 8 && client.Objects.TryGet(BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(4)), out var movedPosObj))
                            ModRuntimeBridge.NotifyObjectChanged(movedPosObj);
                        break;

                    case GameMessageOpcode.PublicUpdatePosition:
                    case GameMessageOpcode.PublicUpdatePropertyInt:
                    case GameMessageOpcode.PublicUpdatePropertyInt64:
                    case GameMessageOpcode.PublicUpdatePropertyString:
                    case GameMessageOpcode.PublicUpdatePropertyBool:
                    case GameMessageOpcode.PublicUpdatePropertyFloat:
                    case GameMessageOpcode.PublicUpdatePropertyDataID:
                        // Sequence byte sits at offset 4; ObjectId is at offset 5.
                        if (data.Length >= 9 && client.Objects.TryGet(BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(5)), out var updObj))
                            ModRuntimeBridge.NotifyObjectChanged(updObj);
                        break;

                    case GameMessageOpcode.PlayerKilled:
                        if (msg.TryRead(out GameMessagePlayerKilled pk))
                        {
                            if (pk.VictimId == client.Objects.PlayerId)
                                ModRuntimeBridge.NotifyPlayerDeath(pk.Text);
                            else if (pk.KillerId != client.Objects.PlayerId && !string.IsNullOrWhiteSpace(pk.Text))
                                hud?.AddChatMessage(pk.Text, ChatManager.GetChannelColor(ChatMessageType.Broadcast), ChatMessageType.Broadcast);
                        }
                        break;

                    case GameMessageOpcode.GameEvent:
                        switch (msg.EventType())
                        {
                            case GameEventType.IdentifyObjectResponse:
                                if (msg.TryReadEvent(out GameEventIdentifyObjectResponse identified))
                                    ModRuntimeBridge.NotifyObjectIdentified(identified);
                                break;
                            case GameEventType.UpdateHealth:
                                if (msg.TryReadEvent(out GameEventUpdateHealth hp) && hud != null)
                                {
                                    if (hp.ObjectId == selectedTargetId)
                                    {
                                        hud.TargetHasHealthBar = true;
                                        hud.TargetHealthFraction = hp.Health;
                                    }
                                }
                                break;
                            case GameEventType.QueryItemManaResponse:
                                if (msg.TryReadEvent(out GameEventQueryItemManaResponse itemMana) && itemMana.ObjectId == selectedTargetId && hud != null)
                                {
                                    if (itemMana.Success)
                                        hud.TargetItemManaFraction = Math.Clamp(itemMana.Mana, 0f, 1f);
                                    else
                                    {
                                        hud.TargetItemManaFraction = null;
                                        if (lastQueriedManaTargetId != 0)
                                        {
                                            lastQueriedManaTargetId = 0;
                                            client.Session.SendAction(new GameActionQueryItemMana(0));
                                        }
                                    }
                                }
                                break;
                            case GameEventType.AttackerNotification:
                                if (msg.TryReadEvent(out GameEventAttackerNotification atk))
                                {
                                    ModRuntimeBridge.NotifyCombatHit(new ModCombatHitEvent(true, atk.DefenderName ?? string.Empty, (uint)atk.DamageType, atk.Damage, (float)atk.Percent, atk.CriticalHit, false));
                                    if (!IsMessageTypeGloballySquelched((ChatMessageType)22) && !IsMessageTypeGloballySquelched(ChatMessageType.Combat))
                                    {
                                        var line = CombatMessageFormatter.FormatAttackerNotification(atk.DefenderName, atk.DamageType, atk.Percent, atk.Damage, atk.CriticalHit, atk.AttackConditions);
                                        hud?.AddChatMessage(line, ChatManager.GetChannelColor((ChatMessageType)22), (ChatMessageType)22);
                                    }
                                }
                                break;
                            case GameEventType.DefenderNotification:
                                if (msg.TryReadEvent(out GameEventDefenderNotification def))
                                {
                                    ModRuntimeBridge.NotifyCombatHit(new ModCombatHitEvent(false, def.AttackerName ?? string.Empty, (uint)def.DamageType, def.Damage, (float)def.Percent, def.CriticalHit, false));
                                    if (!IsMessageTypeGloballySquelched((ChatMessageType)21) && !IsMessageTypeGloballySquelched(ChatMessageType.Combat))
                                    {
                                        var line = CombatMessageFormatter.FormatDefenderNotification(def.AttackerName, def.DamageType, def.Percent, def.Damage, (uint)def.Location, def.CriticalHit, def.AttackConditions);
                                        hud?.AddChatMessage(line, ChatManager.GetChannelColor((ChatMessageType)21), (ChatMessageType)21);
                                    }
                                    RecordAttackerAndAutoTarget(def.AttackerName);
                                }
                                break;
                            case GameEventType.EvasionAttackerNotification:
                                if (msg.TryReadEvent(out GameEventEvasionAttackerNotification evAtk))
                                {
                                    ModRuntimeBridge.NotifyCombatHit(new ModCombatHitEvent(true, evAtk.DefenderName ?? string.Empty, 0, 0, 0f, false, true));
                                    if (!IsMessageTypeGloballySquelched((ChatMessageType)22) && !IsMessageTypeGloballySquelched(ChatMessageType.Combat))
                                        hud?.AddChatMessage(CombatMessageFormatter.FormatEvasionAttacker(evAtk.DefenderName), ChatManager.GetChannelColor((ChatMessageType)22), (ChatMessageType)22);
                                }
                                break;
                            case GameEventType.EvasionDefenderNotification:
                                if (msg.TryReadEvent(out GameEventEvasionDefenderNotification evDef))
                                {
                                    ModRuntimeBridge.NotifyCombatHit(new ModCombatHitEvent(false, evDef.AttackerName ?? string.Empty, 0, 0, 0f, false, true));
                                    if (!IsMessageTypeGloballySquelched((ChatMessageType)21) && !IsMessageTypeGloballySquelched(ChatMessageType.Combat))
                                        hud?.AddChatMessage(CombatMessageFormatter.FormatEvasionDefender(evDef.AttackerName), ChatManager.GetChannelColor((ChatMessageType)21), (ChatMessageType)21);
                                    RecordAttackerAndAutoTarget(evDef.AttackerName);
                                }
                                break;
                            case GameEventType.KillerNotification:
                                if (msg.TryReadEvent(out GameEventKillerNotification killer) && !string.IsNullOrWhiteSpace(killer.Text))
                                    hud?.AddChatMessage(killer.Text, ChatManager.GetChannelColor(ChatMessageType.Broadcast), ChatMessageType.Broadcast);
                                break;
                            case GameEventType.VictimNotification:
                                if (msg.TryReadEvent(out GameEventVictimNotification victim))
                                {
                                    if (!string.IsNullOrWhiteSpace(victim.Text))
                                        hud?.AddChatMessage(victim.Text, ChatManager.GetChannelColor(ChatMessageType.Broadcast), ChatMessageType.Broadcast);
                                    client.Combat.AbandonAttack();
                                    hud?.CancelUseTargetMode();
                                    hud?.CancelItemDrag();
                                    if (openGroundContainerId != 0)
                                    {
                                        ForgetGroundContainer();
                                        hud?.CloseGroundContainer(notify: false);
                                    }
                                    if (hud != null)
                                    {
                                        if (hud.Vendor.IsOpen)
                                            hud.Vendor.Close();
                                        if (hud.Salvage.IsOpen)
                                            hud.Salvage.Close();
                                        if (hud.Slumlord.IsOpen)
                                            hud.Slumlord.Close();
                                        if (hud.Barber.IsOpen)
                                            hud.Barber.Close();
                                    }
                                    if (client.Trade.IsOpen)
                                        client.Trade.Close();
                                }
                                break;
                            case GameEventType.AttackDone:
                                ModRuntimeBridge.NotifyAttackDone();
                                break;
                            case GameEventType.MagicRemoveEnchantment:
                                if (msg.TryReadEvent(out GameEventMagicRemoveEnchantment expiredEnch))
                                    NotifyEnchantmentExpired(expiredEnch.SpellId);
                                break;
                            case GameEventType.MagicRemoveMultipleEnchantments:
                                if (msg.TryReadEvent(out GameEventMagicRemoveMultipleEnchantments expiredMany))
                                    foreach (var one in expiredMany.Enchantments)
                                        NotifyEnchantmentExpired(one.SpellId);
                                break;
                            case GameEventType.UpdateHAR:
                                if (msg.TryReadEvent(out GameEventUpdateHAR harEv))
                                    DisplayHouseAccessRestrictions(harEv.Access);
                                break;
                            case GameEventType.AvailableHouses:
                                if (msg.TryReadEvent(out GameEventAvailableHouses availEv))
                                    DisplayAvailableHouses(availEv);
                                break;
                            case GameEventType.HouseTransaction:
                                houseTransactionPending = true;
                                break;
                            case GameEventType.ViewContents:
                                // A pack new to the character can be listed before it is created, so an unknown container is not one to open.
                                // retail: ClientUISystem::OnViewContents opens only the container it asked for.
                                if (msg.TryReadEvent(out GameEventViewContents viewed) && !IsObjectOwnedByPlayer(viewed.ContainerId)
                                    && (groundContainerPacks.Contains(viewed.ContainerId) || client.Objects.TryGet(viewed.ContainerId, out _)))
                                {
                                    // The packs' lists follow the container's, before the packs themselves are created.
                                    if (openGroundContainerId == 0 || !groundContainerPacks.Contains(viewed.ContainerId))
                                    {
                                        if (openGroundContainerId != 0 && openGroundContainerId != viewed.ContainerId)
                                            client.Inventory.CloseGroundContainer(openGroundContainerId);
                                        openGroundContainerId = viewed.ContainerId;
                                        activeGroundContainerId = viewed.ContainerId;
                                        groundContainerPacks.Clear();
                                        foreach (var entry in viewed.Contents)
                                            if (entry.Type != ContainerType.NonContainer)
                                                groundContainerPacks.Add(entry.ObjectId);
                                        ModRuntimeBridge.SetOpenGroundContainer(openGroundContainerId);
                                        ModRuntimeBridge.NotifyContainerOpened(viewed.ContainerId);
                                        openedCorpses.Add(viewed.ContainerId);
                                    }
                                    inventorySyncDirty = true;
                                }
                                break;
                            case GameEventType.CloseGroundContainer:
                                if (msg.TryReadEvent(out GameEventCloseGroundContainer closed)
                                    && (closed.ContainerId == openGroundContainerId || closed.ContainerId == 0))
                                {
                                    var closedId = closed.ContainerId != 0 ? closed.ContainerId : openGroundContainerId;
                                    ForgetGroundContainer();
                                    ModRuntimeBridge.NotifyContainerClosed(closedId);
                                    hud?.CloseGroundContainer(notify: false);
                                }
                                break;
                            case GameEventType.InventoryPutObjInContainer:
                            case GameEventType.WieldObject:
                            case GameEventType.InventoryPutObjectIn3D:
                                inventorySyncDirty = true;
                                if (data.Length >= 20)
                                {
                                    var movedId = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(16));
                                    RemoveShortcutsNoLongerCarried(movedId);
                                    if (client.Objects.TryGet(movedId, out var movedItem))
                                        ModRuntimeBridge.NotifyItemMoved(movedItem);
                                }
                                break;
                            case GameEventType.InventoryServerSaveFailed:
                                inventorySyncDirty = true;
                                break;
                            case GameEventType.PlayerDescription:
                                client.SetAllegiancePanelOpen(true);
                                break;
                            case GameEventType.AllegianceLoginNotification:
                                if (msg.TryReadEvent(out GameEventAllegianceLoginNotification allegLogin)
                                    && client.Social.TryGetAllegianceMemberName(allegLogin.PlayerId, out var memberName))
                                {
                                    var statusLine = allegLogin.IsLoggedIn ? $"{memberName} is logged in." : $"{memberName} has logged out.";
                                    hud?.AddChatMessage(statusLine, ChatManager.GetChannelColor(ChatMessageType.Broadcast), ChatMessageType.Broadcast);
                                }
                                break;
                            case GameEventType.QueryAgeResponse:
                                if (msg.TryReadEvent(out GameEventQueryAgeResponse queriedAge))
                                    ShowInfo(queriedAge.TargetName.Length == 0 ? $"You have played for {queriedAge.Age}." : $"{queriedAge.TargetName} has played for {queriedAge.Age}.");
                                break;
                            case GameEventType.ChannelIndex:
                                if (msg.TryReadEvent(out GameEventChannelIndex channelIndex))
                                    ShowChannelNames("The following channels are available to you:", channelIndex.Channels);
                                break;
                            case GameEventType.ChannelList:
                                if (msg.TryReadEvent(out GameEventChannelList channelList))
                                    ShowChannelNames("The following characters are currently listening on the channel:", channelList.Names);
                                break;
                            case GameEventType.AllegianceInfoResponse:
                                if (msg.TryReadEvent(out GameEventAllegianceInfoResponse allegInfo))
                                    DisplayAllegianceInfoResponse(allegInfo);
                                break;
                            case GameEventType.FellowshipFullUpdate:
                                if (msg.TryReadEvent(out GameEventFellowshipFullUpdate fellowFull))
                                    HandleFellowshipFullUpdateChat(fellowFull);
                                break;
                            case GameEventType.FellowshipUpdateFellow:
                                if (msg.TryReadEvent(out GameEventFellowshipUpdateFellow fellowUpd))
                                    HandleFellowshipMemberUpdateChat(fellowUpd);
                                break;
                            case GameEventType.FellowshipQuit:
                                if (msg.TryReadEvent(out GameEventFellowshipQuit fellowQuit))
                                    HandleFellowshipLeaveChat(fellowQuit.PlayerId, dismissed: false);
                                break;
                            case GameEventType.FellowshipDismiss:
                                if (msg.TryReadEvent(out GameEventFellowshipDismiss fellowDismiss))
                                    HandleFellowshipLeaveChat(fellowDismiss.PlayerId, dismissed: true);
                                break;
                            case GameEventType.FellowshipDisband:
                                HandleFellowshipDisbandChat();
                                break;
                            // retail: ClientCommunicationSystem's portal storm handlers
                            case GameEventType.MiscPortalStormBrewing:
                            case GameEventType.MiscPortalStormImminent:
                                var imminent = msg.EventType() == GameEventType.MiscPortalStormImminent;
                                ShowNotice(imminent
                                    ? "A Portal Storm is imminent - leave this crowded area!"
                                    : "This area is getting too crowded - a Portal Storm is brewing.");
                                if (client.Objects.Player is { } stormed)
                                    PlayEffect(stormed.Id, visual => visual.QueueScriptFromTable(PlayScript.PortalStorm, imminent ? 1f : 0f));
                                break;
                            case GameEventType.MiscPortalStorm:
                                hud?.AddChatMessage("The Portal Storm has teleported you away from the crowded area!",
                                    ChatManager.GetChannelColor(ChatMessageType.Broadcast), ChatMessageType.Broadcast);
                                break;
                            case GameEventType.MiscPortalstormSubsided:
                                ShowNotice("The Portal Storm has subsided");
                                break;
                            case GameEventType.PingResponse:
                                if (lastPingRequestTime >= 0.0)
                                {
                                    measuredPingRttMs = (float)Math.Max(0.0, (inWorldSeconds - lastPingRequestTime) * 1000.0);
                                    lastPingRequestTime = -1.0;
                                    hud?.OnPingAnswered();
                                }
                                break;
                            case GameEventType.CharacterConfirmationRequest:
                                if (msg.TryReadEvent(out GameEventCharacterConfirmationRequest confirmReq))
                                {
                                    var prompt = FormatConfirmationPrompt(confirmReq.Type, confirmReq.Text);
                                    hud?.ShowConfirmation(confirmReq.Type, confirmReq.ContextId, prompt);
                                }
                                break;
                            case GameEventType.CharacterConfirmationDone:
                                if (msg.TryReadEvent(out GameEventCharacterConfirmationDone confirmDone))
                                    hud?.CancelConfirmation(confirmDone.Type, confirmDone.ContextId);
                                break;
                            case GameEventType.ApproachVendor:
                                if (msg.TryReadEvent(out GameEventApproachVendor vendorEv))
                                    HandleApproachVendor(vendorEv);
                                break;
                            case GameEventType.BookDataResponse:
                                if (msg.TryReadEvent(out GameEventBookDataResponse bookData))
                                    HandleBookDataResponse(bookData);
                                break;
                            case GameEventType.BookPageDataResponse:
                                if (msg.TryReadEvent(out GameEventBookPageDataResponse pageData))
                                    hud?.ApplyBookPageData(pageData.BookId, pageData.Page, new BookPageEntry
                                    {
                                        AuthorId = pageData.Data.AuthorId,
                                        AuthorName = pageData.Data.AuthorName ?? string.Empty,
                                        IgnoreAuthor = pageData.Data.IgnoreAuthor,
                                        Text = pageData.Data.Text ?? string.Empty,
                                        Loaded = true
                                    });
                                break;
                            case GameEventType.BookAddPageResponse:
                                if (msg.TryReadEvent(out GameEventBookAddPageResponse addPage))
                                    hud?.ApplyBookPageAdded(addPage.BookId, addPage.Page, addPage.Success);
                                break;
                            case GameEventType.BookDeletePageResponse:
                                if (msg.TryReadEvent(out GameEventBookDeletePageResponse delPage))
                                    hud?.ApplyBookPageDeleted(delPage.BookId, delPage.Success);
                                break;
                            case GameEventType.JoinGameResponse:
                                if (msg.TryReadEvent(out GameEventJoinGameResponse joinChess) && hud != null)
                                {
                                    var status = hud.Chess.HandleJoinResponse(joinChess.BoardId, joinChess.Color);
                                    hud.MiniGameActive = hud.Chess.IsActive;
                                    if (!string.IsNullOrEmpty(status))
                                        hud.AddChatMessage(status, ChatManager.GetChannelColor(ChatMessageType.Broadcast), ChatMessageType.Broadcast);
                                }
                                break;
                            case GameEventType.StartGame:
                                if (msg.TryReadEvent(out GameEventStartGame startChess) && hud != null)
                                {
                                    var status = hud.Chess.HandleStartGame(startChess.BoardId, startChess.Color);
                                    if (!string.IsNullOrEmpty(status))
                                        hud.AddChatMessage(status, ChatManager.GetChannelColor(ChatMessageType.Broadcast), ChatMessageType.Broadcast);
                                }
                                break;
                            case GameEventType.MoveResponse:
                                if (msg.TryReadEvent(out GameEventMoveResponse chessMoveResp) && hud != null)
                                {
                                    var status = hud.Chess.HandleMoveResponse(chessMoveResp.BoardId, chessMoveResp.Result);
                                    if (!string.IsNullOrEmpty(status))
                                        hud.AddChatMessage(status, ChatManager.GetChannelColor(ChatMessageType.Broadcast), ChatMessageType.Broadcast);
                                }
                                break;
                            case GameEventType.OpponentTurn:
                                if (msg.TryReadEvent(out GameEventOpponentTurn chessOppTurn) && hud != null)
                                {
                                    var status = hud.Chess.HandleOpponentTurn(chessOppTurn.BoardId, chessOppTurn.Team, chessOppTurn.Move);
                                    if (!string.IsNullOrEmpty(status))
                                        hud.AddChatMessage(status, ChatManager.GetChannelColor(ChatMessageType.Broadcast), ChatMessageType.Broadcast);
                                }
                                break;
                            case GameEventType.OpponentStalemate:
                                if (msg.TryReadEvent(out GameEventOpponentStalemate chessStale) && hud != null)
                                {
                                    var status = hud.Chess.HandleOpponentStalemate(chessStale.BoardId, chessStale.Offered);
                                    if (!string.IsNullOrEmpty(status))
                                        hud.AddChatMessage(status, ChatManager.GetChannelColor(ChatMessageType.Broadcast), ChatMessageType.Broadcast);
                                }
                                break;
                            case GameEventType.GameOver:
                                if (msg.TryReadEvent(out GameEventGameOver chessOver) && hud != null)
                                    hud.ApplyChessGameOver(chessOver.BoardId, chessOver.Winner);
                                break;
                            default:
                                if (data.Length >= 16)
                                {
                                    var customEventId = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(12));
                                    ModManager.DispatchCustomGameEvent(customEventId, data.Slice(16), hud, client);
                                }
                                break;
                        }
                        break;
                }
            }
        }

        // retail: CObjectMaint::QueueBlobForObject, dropped after the same time as the other messages that wait for an object
        private static readonly TimeSpan EffectWait = TimeSpan.FromSeconds(25);
        private readonly List<(uint ObjectId, Action<AnimatedObject> Play, DateTime Since)> pendingEffects = new List<(uint, Action<AnimatedObject>, DateTime)>();

        private void HandleSoundMessage(GameWindowContext ctx, uint objectId, Sound soundType, float volume)
        {
            // retail: SmartBox::HandleSoundEvent holds the sound back until the object exists
            if (!client.Objects.TryGet(objectId, out var obj))
            {
                PlayEffect(objectId, visual => ctx.PlaySoundEvent(visual.SoundTableId, soundType, visual.WorldOrigin, volume));
                return;
            }

            var tableId = obj.Physics.SoundTableId ?? 0u;
            if (tableId == 0)
                return;

            Vector3? pos = null;
            if (bridge.TryGetVisual(objectId, out var shown))
                pos = shown.WorldOrigin;
            else if (obj.Position.IsInWorld)
                pos = ResolveObjectOrigin(obj);

            // Retail SoundManager::PlaySoundA(SoundType, CPhysicsObj*, float) routes all 0xF750 events to Effect using packet volume.
            ctx.PlaySoundEvent(tableId, soundType, pos, volume);
        }

        /// <summary>
        /// Effects wait for the next <see cref="SyncBridge"/>, and then for their object when the client doesn't have it yet.
        /// Retail: SmartBox::HandlePlayScriptType, HandlePlayScriptID.
        /// </summary>
        private void PlayEffect(uint objectId, Action<AnimatedObject> play) =>
            pendingEffects.Add((objectId, play, DateTime.UtcNow));

        private void SyncBridge(IReadOnlyList<KnownObject> objects, float interpolationAlpha)
        {
            bridge.Sync(objects, client.Motion.IsAvailable ? physicsSnapshots : null, interpolationAlpha);

            while (pendingBarrierHits.TryDequeue(out var hit))
                PlayEffect(hit.ObjectId, visual => visual.QueueScriptFromTable(hit.Script, hit.Intensity));

            pendingEffects.RemoveAll(effect =>
            {
                if (bridge.TryGetVisual(effect.ObjectId, out var visual))
                {
                    effect.Play(visual);
                    return true;
                }

                // An object without a place in the world plays nothing. The synced list decides, because the client's own can have grown since.
                return objects.Any(obj => obj.Id == effect.ObjectId) || DateTime.UtcNow - effect.Since > EffectWait;
            });
        }

        private void HandleApproachVendor(GameEventApproachVendor ev)
        {
            if (hud == null)
                return;

            if (openGroundContainerId != 0)
            {
                // retail: ClientUISystem::SetGroundObject, which a vendor replaces, sends no Use
                client.Inventory.CloseGroundContainer(openGroundContainerId);
                ClearSelectionInContainer(openGroundContainerId, activeGroundContainerId);
                ForgetGroundContainer();
                hud.CloseGroundContainer(notify: false);
            }

            var v = hud.Vendor;
            var changedVendor = v.VendorId != ev.VendorId;
            if (changedVendor)
            {
                v.BuyBasket.Clear();
                v.SellBasket.Clear();
                v.SelectedStockIndex = -1;
                v.SelectedBuyIndex = -1;
                v.SelectedSellIndex = -1;
                v.ActiveTab = 0;
            }

            v.VendorId = ev.VendorId;
            v.VendorName = client.Objects.TryGet(ev.VendorId, out var vObj) ? vObj.Name : "Vendor";
            v.Categories = ev.Profile.Categories;
            v.MinValue = unchecked((int)ev.Profile.MinValue);
            v.MaxValue = unchecked((int)ev.Profile.MaxValue);
            v.DealsMagic = ev.Profile.DealsMagic;
            v.BuyRate = ev.Profile.BuyPrice;
            v.SellRate = ev.Profile.SellPrice;
            v.CurrencyClassId = ev.Profile.CurrencyClassId;
            v.CurrencyAmount = ev.Profile.CurrencyAmount;
            v.CurrencyName = ev.Profile.CurrencyName ?? string.Empty;
            v.LastSale = 0;

            v.StockItems.Clear();
            var stockById = new Dictionary<uint, VendorStockItem>();
            foreach (var item in ev.Items ?? [])
            {
                if (item.Description is not WeenieDescription wd)
                    continue;
                var stackSize = Math.Max(1, (int)(wd.StackSize ?? 1));
                var totalVal = (int)(wd.Value ?? 0);
                var unitVal = stackSize > 1 ? totalVal / stackSize : totalVal;
                var stockItem = new VendorStockItem
                {
                    ObjectId = item.ObjectId,
                    Name = KnownObject.NameOf(wd, 1),
                    PluralName = KnownObject.NameOf(wd, 2),
                    IsContainer = (wd.ItemsCapacity ?? 0) != 0 || (wd.ContainersCapacity ?? 0) != 0,
                    Icon = new ItemIconSpec(wd.IconId, OverlayId: wd.IconOverlayId ?? 0, UnderlayId: wd.IconUnderlayId ?? 0, wd.Type, wd.UiEffects ?? UiEffects.Undef),
                    UnitValue = unitVal,
                    StockAmount = item.Amount,
                    StackSize = stackSize,
                    MaxStackSize = wd.MaxStackSize ?? 1,
                    ItemType = wd.Type,
                    WeenieClassId = wd.ClassId
                };
                v.StockItems.Add(stockItem);
                stockById[stockItem.ObjectId] = stockItem;
            }

            if (!changedVendor)
            {
                for (var i = v.BuyBasket.Count - 1; i >= 0; i--)
                {
                    if (!stockById.TryGetValue(v.BuyBasket[i].ObjectId, out var stock))
                        v.BuyBasket.RemoveAt(i);
                    else if (stock.StockAmount > 0 && v.BuyBasket[i].Count > stock.StockAmount)
                        v.BuyBasket[i].Count = stock.StockAmount;
                }
                for (var i = v.SellBasket.Count - 1; i >= 0; i--)
                {
                    if (!IsObjectOwnedByPlayer(v.SellBasket[i].ObjectId))
                        v.SellBasket.RemoveAt(i);
                }
            }

            // Retail ClientUISystem::Handle_VendorInfo auto-stages an item dragged onto a closed 3D vendor.
            if (pendingVendorSellVendorId == ev.VendorId && pendingVendorSellItemId != 0)
            {
                var queuedItemId = pendingVendorSellItemId;
                pendingVendorSellVendorId = 0;
                pendingVendorSellItemId = 0;
                v.ActiveTab = 1;
                if (client.Objects.TryGet(queuedItemId, out var sellObj) && IsObjectOwnedByPlayer(queuedItemId))
                    OnItemDroppedOnVendor(new HudItemDragPayload(ToHudItemEntry(sellObj, selected: false), HudItemDragSource.InventoryGrid, sellObj.ContainerId, -1, EquipMask.None, Math.Max(1, (int)sellObj.StackSize)));
            }
            else
            {
                pendingVendorSellVendorId = 0;
                pendingVendorSellItemId = 0;
            }
        }

        private void HandleBookDataResponse(GameEventBookDataResponse ev)
        {
            if (hud == null)
                return;

            // retail: the title is the inscription only when someone signed it
            var name = client.Objects.TryGet(ev.BookId, out var obj) ? obj.Name : "Book";
            var title = ev.ScribeId != 0 ? ev.Inscription : name;
            var pages = new List<BookPageEntry>(ev.Pages?.Count ?? 0);
            foreach (var p in ev.Pages ?? [])
            {
                pages.Add(new BookPageEntry
                {
                    AuthorId = p.AuthorId,
                    AuthorName = p.AuthorName ?? string.Empty,
                    IgnoreAuthor = p.IgnoreAuthor,
                    Text = p.Text ?? string.Empty,
                    Loaded = p.Text != null
                });
            }
            hud.OpenBook(ev.BookId, title, ev.MaxPages, ev.MaxCharactersPerPage, client.Objects.PlayerId, pages, name);
        }

        private void DisplayAllegianceInfoResponse(GameEventAllegianceInfoResponse info)
        {
            if (hud == null)
                return;

            // retail: ClientAllegianceSystem::Handle_Allegiance__AllegianceInfoResponseEvent
            var hierarchy = info.Profile.Hierarchy;
            var members = new List<(AllegianceData Data, uint Patron)>();
            if (hierarchy.Monarch is AllegianceData monarch)
                members.Add((monarch, 0u));
            if (hierarchy.Records != null)
                foreach (var record in hierarchy.Records)
                    members.Add((record.Data, record.TreeParentId));

            var found = members.FindIndex(m => m.Data.CharacterId == info.CharacterId);
            if (found < 0)
                return;

            static string Describe(AllegianceData data)
            {
                var title = HudSocialState.ResolveAllegianceRankTitle(data.Heritage, data.Gender, data.Rank);
                return (title.Length > 0 ? title + " " : string.Empty) + data.Name + (data.Flags.HasFlag(AllegianceIndex.LoggedIn) ? " *" : string.Empty);
            }

            void Add(string text) => hud.AddChatMessage(text, ChatManager.GetChannelColor(ChatMessageType.Broadcast), ChatMessageType.Broadcast);

            Add("Note: An asterisk (*) indicates that the character is currently online.");
            Add($"Allegiance information for {Describe(members[found].Data)}:");
            var patron = members.FindIndex(m => m.Data.CharacterId == members[found].Patron);
            if (patron >= 0)
                Add($"   Patron: {Describe(members[patron].Data)}");

            var vassals = members.FindAll(m => m.Patron == info.CharacterId);
            if (vassals.Count == 0)
                return;
            Add("   Vassals: ");
            for (var i = vassals.Count - 1; i >= 0; i--)
                Add($"      {Describe(vassals[i].Data)}");
        }

        // retail: gmFellowshipUI::RecvNotice_FellowshipUpdate
        private void HandleFellowshipFullUpdateChat(GameEventFellowshipFullUpdate full)
        {
            var wasIn = wasInFellowship;
            wasInFellowship = true;
            fellowshipName = full.Name ?? string.Empty;
            fellowshipLeaderId = full.LeaderId;
            knownFellowNames.Clear();
            if (full.Fellows != null)
                for (var i = 0; i < full.Fellows.Count; i++)
                    knownFellowNames[full.Fellows[i].CharacterId] = full.Fellows[i].Name;

            if (!wasIn)
                AddFellowshipChat(full.LeaderId == client?.Objects.PlayerId
                    ? $"You have created the Fellowship of {fellowshipName}."
                    : $"You have been recruited into the {fellowshipName} fellowship, {(full.IsOpen ? "an open" : "a closed")} fellowship led by {FellowName(full.LeaderId)}.");
        }

        // retail: gmFellowshipUI::FellowAdded, for any update of someone not yet in the table
        private void HandleFellowshipMemberUpdateChat(GameEventFellowshipUpdateFellow upd)
        {
            var id = upd.Fellow.CharacterId;
            if (!wasInFellowship || id == 0)
                return;

            var isNew = !knownFellowNames.ContainsKey(id);
            knownFellowNames[id] = upd.Fellow.Name;
            if (isNew && id != client?.Objects.PlayerId)
                AddFellowshipChat($"{upd.Fellow.Name} is now a member of your Fellowship.");
        }

        // retail: gmFellowshipUI::FellowQuit, FellowDismissed
        private void HandleFellowshipLeaveChat(uint playerId, bool dismissed)
        {
            if (!wasInFellowship)
                return;

            var selfId = client?.Objects.PlayerId ?? 0u;
            if (playerId == selfId)
            {
                AddFellowshipChat(dismissed
                    ? $"{FellowName(fellowshipLeaderId)} has dismissed you from the Fellowship."
                    : $"You are no longer a member of the {fellowshipName} Fellowship.");
                wasInFellowship = false;
                knownFellowNames.Clear();
                return;
            }

            if (!knownFellowNames.Remove(playerId, out var name))
                return;

            AddFellowshipChat(!dismissed ? $"{name} has left your Fellowship."
                : fellowshipLeaderId == selfId ? $"You dismiss {name} from your Fellowship."
                : $"{name} has been dismissed from the Fellowship.");
        }

        // retail: gmFellowshipUI::FellowshipDisbanded
        private void HandleFellowshipDisbandChat()
        {
            if (!wasInFellowship)
                return;

            AddFellowshipChat(fellowshipLeaderId == client?.Objects.PlayerId
                ? "You have disbanded your Fellowship."
                : $"{FellowName(fellowshipLeaderId)} has disbanded your Fellowship.");
            wasInFellowship = false;
            knownFellowNames.Clear();
        }

        private string FellowName(uint id) => knownFellowNames.TryGetValue(id, out var name) ? name : string.Empty;

        private void AddFellowshipChat(string text) =>
            hud?.AddChatMessage(text, ChatManager.GetChannelColor(ChatMessageType.Broadcast), ChatMessageType.Broadcast);

        private uint drainedOpcode;

        private void DrainPregameMessages(GameWindowContext ctx) => Drain(ctx, ReadPregameMessages);

        private void DrainInboundMessages(GameWindowContext ctx) => Drain(ctx, ReadInboundMessages);

        // A message that fails is logged and passed over, so that one bad message from the server cannot end the client.
        private void Drain(GameWindowContext ctx, Action<GameWindowContext> read)
        {
            var startPhase = phase;
            while (true)
            {
                try
                {
                    read(ctx);
                    return;
                }
                catch (Exception ex)
                {
                    log.LogError(ex, "Message 0x{Opcode:X4} from the server was not handled", drainedOpcode);
                    if (client == null || phase != startPhase)
                        return;
                }
            }
        }
    }
}
