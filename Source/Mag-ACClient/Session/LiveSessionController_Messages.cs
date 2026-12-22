using System;
using System.Buffers.Binary;
using System.Collections.Generic;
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

namespace Mag_ACClient
{
    public sealed partial class LiveSessionController
    {
        private void DrainInboundMessages(GameWindowContext ctx)
        {
            while (client.Messages.TryRead(out var msg))
            {
                lastServerPacketTime = inWorldSeconds;
                ArrivedMessage arrived = msg;
                if (ChatMessage.TryRead(arrived, out var chat))
                {
                    if (chat.Kind == ChatKind.Popup)
                    {
                        hud?.ShowPopupNotice(chat.Text);
                        continue;
                    }

                    var resolvedType = ResolveChatMessageType(chat);
                    // Retail gmCCommunicationSystem::DoSquelchQuery filters speech/tells/emotes/rooms from squelched players by message type.
                    if (IsIncomingChatSquelched(chat, resolvedType))
                        continue;

                    if (IsMessageTypeGloballySquelched(resolvedType))
                        continue;
                    if (hud != null && chat.Kind == ChatKind.Channel && !string.IsNullOrWhiteSpace(chat.SenderName))
                    {
                        if ((chat.Channel & Channel.Monarch) != 0)
                            hud.Chat.LastMonarchSender = chat.SenderName.Trim();
                        else if ((chat.Channel & Channel.Patron) != 0)
                            hud.Chat.LastPatronSender = chat.SenderName.Trim();
                    }
                    var (line, color) = FormatChatMessage(chat, resolvedType);
                    if (string.IsNullOrEmpty(line))
                        continue;

                    // Retail EoR 11.6096 ClientCommunicationSystem::Handle_Communication__TextboxString: [PKDe] filter & tag strip.
                    if (line.IndexOf("[PKDe]", StringComparison.Ordinal) >= 0)
                    {
                        if (!client.Character.HasOption(CharacterOptions2.HearPKDeath))
                            continue;
                        line = line.Replace("[PKDe]", string.Empty, StringComparison.Ordinal).TrimStart();
                        if (string.IsNullOrEmpty(line))
                            continue;
                    }

                    hud?.AddChatMessage(line, color, resolvedType, chat.SenderName);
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
                    case GameMessageOpcode.DDD_DataMessage:
                        if (msg.TryRead(out GameMessageDDDDataMessage inWorldDdd))
                            datPatchApplier.StageData(inWorldDdd.FileType, inWorldDdd.FileId, inWorldDdd.DataId, inWorldDdd.Iteration, inWorldDdd.IsCompressed, inWorldDdd.Data.Span);
                        break;

                    case GameMessageOpcode.DDD_EndDDD:
                        if (datPatchApplier.HasPendingChanges)
                            ApplyPendingDddPatches();
                        break;

                    case GameMessageOpcode.CharacterError:
                        if (data.Length >= 8)
                        {
                            var err = (CharacterError)BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(4));
                            var errText = FormatCharacterError(err);
                            if (IsFatalCharacterError(err))
                            {
                                ShowDisconnected(ctx, errText);
                                return;
                            }
                            hud?.AddChatMessage(errText, ChatManager.GetChannelColor(ChatMessageType.Combat), ChatMessageType.System);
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
                            HandlePlayEffectMessage(ctx, objId, playScript, mod);
                        }
                        break;

                    case GameMessageOpcode.PlayScriptId:
                        if (data.Length >= 12)
                        {
                            var objId = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(4));
                            var scriptId = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(8));
                            HandlePlayScriptIdMessage(ctx, objId, scriptId);
                        }
                        break;

                    case GameMessageOpcode.PlayerTeleport:
                        StepPortalTransition(ctx, 0.0, worldLoadingOrTeleporting: true);
                        break;

                    case GameMessageOpcode.AccountBoot:
                        TeardownWorldState(ctx);
                        if (msg.TryRead(out GameMessageAccountBoot boot))
                            ShowDisconnected(ctx, FormatAccountBoot(boot));
                        else
                            ShowDisconnected(ctx, "You have been booted from Asheron's Call.");
                        return;

                    case GameMessageOpcode.AccountBanned:
                        TeardownWorldState(ctx);
                        if (msg.TryRead(out GameMessageAccountBanned banned))
                            ShowDisconnected(ctx, FormatAccountBanned(banned));
                        else
                            ShowDisconnected(ctx, "This account has been banned from Asheron's Call.");
                        return;

                    case GameMessageOpcode.CharacterList:
                        if (msg.TryRead(out GameMessageCharacterList forceList))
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
                            if (deletedObj.ObjectId == lastAttackTargetId)
                            {
                                lastAttackTargetId = 0;
                                if (client.Combat.IsAttackInProgress && attackCancelTime < 0.0)
                                    attackCancelTime = inWorldSeconds;
                            }
                        }
                        break;

                    case GameMessageOpcode.InventoryRemoveObject:
                        inventorySyncDirty = true;
                        if (data.Length >= 8 && client.Objects.TryGet(BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(4)), out var removedInvObj))
                            ModRuntimeBridge.NotifyObjectChanged(removedInvObj);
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
                                        hud.TargetHealthFraction = hp.Health;
                                    if (hud.ShowExaminePanel && hud.CurrentExamine != null && hud.CurrentExamine.ObjectId == hp.ObjectId)
                                        UpdateExamineHealthRow(hud.CurrentExamine, hp.Health);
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
                                lastAttackActivityTime = inWorldSeconds;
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
                                lastAttackActivityTime = inWorldSeconds;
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
                                if (client.Combat.IsAttackInProgress && (lastAttackTargetId == 0 || !IsValidCombatTarget(lastAttackTargetId)))
                                    attackCancelTime = inWorldSeconds;
                                break;
                            case GameEventType.VictimNotification:
                                if (msg.TryReadEvent(out GameEventVictimNotification victim))
                                {
                                    if (!string.IsNullOrWhiteSpace(victim.Text))
                                        hud?.AddChatMessage(victim.Text, ChatManager.GetChannelColor(ChatMessageType.Broadcast), ChatMessageType.Broadcast);
                                    queuedAttack = null;
                                    attackCancelTime = -1.0;
                                    lastAttackTargetId = 0;
                                    client.Combat.AbandonAttack();
                                    hud?.CancelAttackCharge();
                                    hud?.CancelUseTargetMode();
                                    hud?.CancelItemDrag();
                                    if (openGroundContainerId != 0)
                                    {
                                        openGroundContainerId = 0;
                                        activeGroundContainerId = 0;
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
                            case GameEventType.CombatCommenceAttack:
                                lastAttackActivityTime = inWorldSeconds;
                                // Retail freezes the powerbar at requestedAttackPower when the swing commences.
                                if (hud != null && !hud.IsChargingAttack)
                                    hud.FreezeAttackPowerBar(lastSentAttackPower);
                                break;
                            case GameEventType.AttackDone:
                                lastAttackActivityTime = inWorldSeconds;
                                attackCancelTime = -1.0;
                                ModRuntimeBridge.NotifyAttackDone();
                                if (msg.TryReadEvent(out GameEventAttackDone atkDone))
                                {
                                    if (atkDone.Error != WeenieError.None)
                                    {
                                        queuedAttack = null;
                                        hud?.CancelAttackCharge();
                                    }
                                    else if (queuedAttack is var (queuedHeight, queuedPower))
                                    {
                                        queuedAttack = null;
                                        ExecuteCombatAttack(queuedHeight, queuedPower);
                                    }
                                    else if (client.Combat.RepeatsAttacks && client.Combat.IsAttackPending && hud != null)
                                    {
                                        if (!hud.AdvancedCombatUi
                                            && MathF.Abs(hud.DesiredAttackPower - lastSentAttackPower) > 0.01f
                                            && IsValidCombatTarget(selectedTargetId))
                                        {
                                            lastSentAttackPower = hud.DesiredAttackPower;
                                            client.Combat.SendRepeatPowerUpdate(selectedTargetId, hud.SelectedAttackHeight, lastSentAttackPower);
                                        }
                                        hud.RestartAutoRepeatPowerBar();
                                    }
                                    else
                                        hud?.CancelAttackCharge();
                                }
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
                                if (msg.TryReadEvent(out GameEventViewContents viewed) && !IsObjectOwnedByPlayer(viewed.ContainerId))
                                {
                                    var isSubPack = openGroundContainerId != 0
                                        && client.Objects.TryGet(viewed.ContainerId, out var vcObj)
                                        && vcObj.ContainerId == openGroundContainerId;
                                    if (!isSubPack)
                                    {
                                        if (openGroundContainerId != 0 && openGroundContainerId != viewed.ContainerId)
                                            client.Inventory.CloseGroundContainer(openGroundContainerId);
                                        openGroundContainerId = viewed.ContainerId;
                                    }
                                    activeGroundContainerId = viewed.ContainerId;
                                    ModRuntimeBridge.SetOpenGroundContainer(openGroundContainerId);
                                    ModRuntimeBridge.NotifyContainerOpened(viewed.ContainerId);
                                    openedCorpses.Add(viewed.ContainerId);
                                    inventorySyncDirty = true;
                                }
                                break;
                            case GameEventType.CloseGroundContainer:
                                if (msg.TryReadEvent(out GameEventCloseGroundContainer closed)
                                    && (closed.ContainerId == openGroundContainerId || closed.ContainerId == 0))
                                {
                                    var closedId = closed.ContainerId != 0 ? closed.ContainerId : openGroundContainerId;
                                    openGroundContainerId = 0;
                                    activeGroundContainerId = 0;
                                    ModRuntimeBridge.SetOpenGroundContainer(0);
                                    ModRuntimeBridge.NotifyContainerClosed(closedId);
                                    hud?.CloseGroundContainer(notify: false);
                                }
                                break;
                            case GameEventType.InventoryPutObjInContainer:
                            case GameEventType.WieldObject:
                            case GameEventType.InventoryPutObjectIn3D:
                                inventorySyncDirty = true;
                                if (data.Length >= 20 && client.Objects.TryGet(BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(16)), out var movedItem))
                                    ModRuntimeBridge.NotifyItemMoved(movedItem);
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
                                    hud?.AddChatMessage(statusLine, ChatManager.GetChannelColor(ChatMessageType.Allegiance), ChatMessageType.Allegiance);
                                }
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
                                wasInFellowship = false;
                                knownFellowNames.Clear();
                                hud?.AddChatMessage("Your fellowship has been disbanded.", ChatManager.GetChannelColor(ChatMessageType.Fellowship), ChatMessageType.Fellowship);
                                break;
                            case GameEventType.PingResponse:
                                if (lastPingRequestTime >= 0.0)
                                {
                                    measuredPingRttMs = (float)Math.Max(0.0, (inWorldSeconds - lastPingRequestTime) * 1000.0);
                                    lastPingRequestTime = -1.0;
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
                                    hud?.ApplyBookPageDeleted(delPage.BookId, delPage.Page, delPage.Success);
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
                                {
                                    var status = hud.Chess.HandleGameOver(chessOver.BoardId, chessOver.Winner);
                                    hud.MiniGameActive = hud.Chess.IsActive;
                                    if (!string.IsNullOrEmpty(status))
                                        hud.AddChatMessage(status, ChatManager.GetChannelColor(ChatMessageType.Broadcast), ChatMessageType.Broadcast);
                                }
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

        private void HandleSoundMessage(GameWindowContext ctx, uint objectId, Sound soundType, float volume)
        {
            uint tableId = 0;
            Vector3? pos = null;
            if (client.Objects.TryGet(objectId, out var obj))
            {
                tableId = obj.Physics.SoundTableId ?? 0u;
                if (tableId == 0 && bridge.TryGetVisual(objectId, out var visual))
                    tableId = visual.SoundTableId;
                if (objectId != client.Objects.PlayerId && obj.Position.IsInWorld)
                    pos = KnownObjectBridge.ToWorldOrigin(obj.Position);
            }
            if (tableId == 0)
                return;

            // Retail SoundManager::PlaySoundA(SoundType, CPhysicsObj*, float) routes all 0xF750 events to Effect using packet volume.
            ctx.PlaySoundEvent(tableId, soundType, pos, volume);
        }

        private void HandlePlayEffectMessage(GameWindowContext ctx, uint objectId, PlayScript scriptType, float mod)
        {
            if (!client.Objects.TryGet(objectId, out var obj) || obj.Physics.PhysicsScriptTableId is not uint tableId || tableId == 0)
                return;

            // Route entity scripts onto the AnimatedObject's own runner so visual hooks (fade/materialize/scale/glow) and PartIndex emitters bind directly to the entity.
            if (bridge.TryGetVisual(objectId, out var visual))
            {
                visual.QueueScriptFromTable(tableId, scriptType, mod);
                return;
            }

            var (getOrigin, getRot, getCellId, indoor) = GetScriptAnchor(objectId, obj);
            ctx.SpawnScriptFromTable(tableId, scriptType, mod, getOrigin, getRot, indoor, getCellId, obj.Physics.SoundTableId ?? 0u);
        }

        private void HandlePlayScriptIdMessage(GameWindowContext ctx, uint objectId, uint scriptId)
        {
            if (scriptId == 0 || !client.Objects.TryGet(objectId, out var obj))
                return;

            if (bridge.TryGetVisual(objectId, out var visual))
            {
                visual.QueueScript(scriptId);
                return;
            }

            var (getOrigin, getRot, getCellId, indoor) = GetScriptAnchor(objectId, obj);
            ctx.SpawnScript(scriptId, getOrigin, getRot, indoor, getCellId, obj.Physics.SoundTableId ?? 0u);
        }

        private void HandleApproachVendor(GameEventApproachVendor ev)
        {
            if (hud == null)
                return;

            if (openGroundContainerId != 0)
            {
                openGroundContainerId = 0;
                activeGroundContainerId = 0;
                hud.CloseGroundContainer(notify: true);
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
            v.PlayerPyreals = CountCarriedPyreals(client.Objects.PlayerId);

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
                    Name = wd.Name ?? $"Item 0x{item.ObjectId:X8}",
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

            if (v.StockItems.Count > 0 && (v.SelectedStockIndex < 0 || v.SelectedStockIndex >= v.StockItems.Count))
                v.SelectedStockIndex = 0;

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

            var title = !string.IsNullOrWhiteSpace(ev.Inscription)
                ? ev.Inscription
                : client.Objects.TryGet(ev.BookId, out var obj) ? obj.Name : "Book";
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
            hud.OpenBook(ev.BookId, title, ev.MaxPages, ev.MaxCharactersPerPage, client.Objects.PlayerId, pages);
        }

        private static ChatMessageType ResolveChatMessageType(ChatMessage chat)
        {
            if (chat.Type is ChatMessageType explicitType)
                return explicitType;

            if (chat.Kind == ChatKind.Transient)
                return (ChatMessageType)ChatManager.TransientNoticeChannel;

            if (chat.Kind == ChatKind.Error)
                return ResolveWeenieErrorChannel(chat.Error.Error != WeenieError.None ? (uint)chat.Error.Error : (uint)chat.Error.ErrorWithText);

            if (chat.Kind == ChatKind.Room)
                return chat.RoomType switch
                {
                    ChatType.Allegiance => ChatMessageType.Allegiance,
                    ChatType.General => (ChatMessageType)27,
                    ChatType.Trade => (ChatMessageType)28,
                    ChatType.LFG => (ChatMessageType)29,
                    ChatType.Roleplay => (ChatMessageType)30,
                    ChatType.Society or ChatType.SocietyCelHan or ChatType.SocietyEldWeb or ChatType.SocietyRadBlo => (ChatMessageType)32,
                    ChatType.Olthoi => (ChatMessageType)33,
                    _ => ChatMessageType.Channel
                };

            if (chat.Kind == ChatKind.Channel)
            {
                if ((chat.Channel & Channel.Abuse) != 0)
                    return ChatMessageType.Abuse;
                if ((chat.Channel & Channel.Help) != 0)
                    return ChatMessageType.Help;
                if ((chat.Channel & Channel.Fellow) != 0)
                    return ChatMessageType.Fellowship;
                if ((chat.Channel & (Channel.Vassals | Channel.Patron | Channel.Monarch | Channel.AllegianceBroadcast)) != 0)
                    return ChatMessageType.Allegiance;
                return ChatMessageType.Channel;
            }

            return ChatMessageType.Broadcast;
        }

        private static string FormatChatRoomLabel(ChatType roomType) => roomType switch
        {
            ChatType.Allegiance => "Allegiance",
            ChatType.General => "General",
            ChatType.Trade => "Trade",
            ChatType.LFG => "LFG",
            ChatType.Roleplay => "Roleplay",
            ChatType.Olthoi => "Olthoi",
            ChatType.Society => "Society",
            ChatType.SocietyCelHan => "Celestial Hand",
            ChatType.SocietyEldWeb => "Eldrytch Web",
            ChatType.SocietyRadBlo => "Radiant Blood",
            _ => "Chat"
        };

        // Retail ClientCommunicationSystem::HandleFailureEvent (CommunicationSystem.c:3012-5466):
        // routes WeenieError / WeenieErrorWithString codes to channel 0x1A (top-center gmSpewBoxUI notice), 7 (Magic), or 0 (Broadcast).
        private static ChatMessageType ResolveWeenieErrorChannel(uint errorCode) => errorCode switch
        {
            0x17 or 0x1D or 0x20 or 0x23 or 0x24 or 0x26 or 0x28 or 0x29 or 0x2A
                or 0x36 or 0x37 or 0x38 or 0x39 or 0x3A or 0x3D or 0x3E or 0x48 or 0x49 or 0x4D
                or 0x3EE or 0x3F1 or 0x3F7 or 0x3F8 or 0x3F9 or 0x3FA or 0x3FE or 0x3FF
                or 0x400 or 0x401 or 0x403 or 0x404 or 0x407 or 0x408 or 0x40A or 0x40B or 0x40C
                or 0x413 or 0x414 or 0x416 or 0x41D or 0x41E or 0x41F
                or 0x422 or 0x423 or 0x424 or 0x425 or 0x427 or 0x428 or 0x429
                or 0x432 or 0x433 or 0x434 or 0x435 or 0x437 or 0x438 or 0x439 or 0x43A or 0x43B or 0x43C
                or 0x45E or 0x45F or 0x47F or 0x480 or 0x481 or 0x482
                or 0x48E or 0x48F or 0x490 or 0x491 or 0x492 or 0x493 or 0x494 or 0x495 or 0x498 or 0x499 or 0x49A
                or 0x4AF or 0x4B0 or 0x4B1 or 0x4B3 or 0x4B4 or 0x4B5 or 0x4B6 or 0x4B7 or 0x4BF or 0x4C0
                or 0x4C5 or 0x4C6 or 0x4C7 or 0x4C8 or 0x4C9 or 0x4CA or 0x4CB or 0x4EB
                or 0x4FC or 0x4FD or 0x4FE or 0x4FF or 0x500 or 0x501 or 0x505 or 0x506 or 0x50F
                or 0x51A or 0x51F or 0x526 or 0x527 or 0x529 or 0x52A or 0x52B
                or 0x54D or 0x550 or 0x552 or 0x553 or 0x554 or 0x555 or 0x561 or 0x584 or 0x585 or 0x586
                => (ChatMessageType)ChatManager.TransientNoticeChannel,

            0x4E or 0x4F or 0x50 or 0x51 or 0x52 or 0x53 or 0x54
                or 0x402 or 0x43D or 0x45C or 0x45D or 0x466 or 0x474
                or 0x49B or 0x49C or 0x49D or 0x49E or 0x49F or 0x4A0 or 0x4A1 or 0x4A2 or 0x4A3
                or 0x4A4 or 0x4A5 or 0x4A6 or 0x4A7 or 0x4A8 or 0x4AA or 0x4AB or 0x4AC or 0x4AD or 0x4AE
                or 0x4C4 or 0x4CC
                or 0x4F3 or 0x4F4 or 0x4F5 or 0x4F6 or 0x4F7 or 0x4F8 or 0x4F9 or 0x4FA or 0x4FB
                or 0x502 or 0x503 or 0x509 or 0x50A
                or 0x587 or 0x588 or 0x589 or 0x58B or 0x58C or 0x58D or 0x58E or 0x58F or 0x590 or 0x591 or 0x592 or 0x593
                => ChatMessageType.Magic,

            _ => ChatMessageType.Broadcast
        };

        private bool IsMessageTypeGloballySquelched(ChatMessageType type)
        {
            var global = client?.Social.GetGlobalSquelch();
            if (!global.HasValue || global.Value.Filters == null || global.Value.Filters.Count == 0)
                return false;

            var code = (uint)type;
            for (var i = 0; i < global.Value.Filters.Count; i++)
                if (global.Value.Filters[i] == code)
                    return true;
            return false;
        }

        private bool IsIncomingChatSquelched(ChatMessage chat, ChatMessageType resolvedType)
        {
            if (client == null || chat == null)
                return false;
            if (chat.Kind != ChatKind.Speech && chat.Kind != ChatKind.Tell && chat.Kind != ChatKind.Emote
                && chat.Kind != ChatKind.Room && chat.Kind != ChatKind.Channel)
                return false;

            var squelched = client.Social.GetSquelchedCharacters();
            if (squelched.Length == 0)
                return false;

            var code = (uint)resolvedType;
            for (var i = 0; i < squelched.Length; i++)
            {
                var sq = squelched[i];
                var matchesSender = (chat.SenderId != 0 && sq.CharacterId == chat.SenderId)
                    || (!string.IsNullOrEmpty(chat.SenderName) && !string.IsNullOrEmpty(sq.Info.Name)
                        && string.Equals(sq.Info.Name, chat.SenderName, StringComparison.OrdinalIgnoreCase));
                if (!matchesSender)
                    continue;

                var filters = sq.Info.Filters;
                if (filters == null || filters.Count == 0)
                    return true;
                for (var f = 0; f < filters.Count; f++)
                    if (filters[f] == 0u || filters[f] == code)
                        return true;
            }
            return false;
        }

        private void DisplayAllegianceInfoResponse(GameEventAllegianceInfoResponse info)
        {
            if (hud == null)
                return;

            var color = ChatManager.GetChannelColor(ChatMessageType.Allegiance);
            var h = info.Profile.Hierarchy;
            var allegName = !string.IsNullOrWhiteSpace(h.AllegianceName) ? h.AllegianceName : "(Unnamed Allegiance)";
            var monarchName = h.Monarch is AllegianceData m ? m.Name : "None";
            hud.AddChatMessage($"Allegiance Info — {allegName} | Monarch: {monarchName} | Members: {info.Profile.TotalMembers}, Vassals: {info.Profile.TotalVassals}", color, ChatMessageType.Allegiance);
        }

        private void HandleFellowshipFullUpdateChat(GameEventFellowshipFullUpdate full)
        {
            var wasIn = wasInFellowship;
            wasInFellowship = true;
            knownFellowNames.Clear();
            if (full.Fellows != null)
                for (var i = 0; i < full.Fellows.Count; i++)
                    knownFellowNames[full.Fellows[i].CharacterId] = full.Fellows[i].Name;

            if (!wasIn && !string.IsNullOrWhiteSpace(full.Name))
            {
                var selfId = client?.Objects.PlayerId ?? 0u;
                var msg = full.LeaderId == selfId
                    ? $"You have created the fellowship of {full.Name}."
                    : $"You have joined the fellowship of {full.Name}.";
                hud?.AddChatMessage(msg, ChatManager.GetChannelColor(ChatMessageType.Fellowship), ChatMessageType.Fellowship);
            }
        }

        private void HandleFellowshipMemberUpdateChat(GameEventFellowshipUpdateFellow upd)
        {
            var id = upd.Fellow.CharacterId;
            var name = upd.Fellow.Name;
            var isNew = id != 0 && !knownFellowNames.ContainsKey(id);
            if (id != 0 && !string.IsNullOrEmpty(name))
                knownFellowNames[id] = name;

            if (isNew && upd.UpdateType == FellowUpdateType.Full && id != (client?.Objects.PlayerId ?? 0u) && !string.IsNullOrEmpty(name))
                hud?.AddChatMessage($"{name} has joined your fellowship.", ChatManager.GetChannelColor(ChatMessageType.Fellowship), ChatMessageType.Fellowship);
        }

        private void HandleFellowshipLeaveChat(uint playerId, bool dismissed)
        {
            var selfId = client?.Objects.PlayerId ?? 0u;
            knownFellowNames.TryGetValue(playerId, out var name);
            knownFellowNames.Remove(playerId);

            if (playerId == selfId)
            {
                wasInFellowship = false;
                knownFellowNames.Clear();
                var selfMsg = dismissed ? "You have been dismissed from your fellowship." : "You have left your fellowship.";
                hud?.AddChatMessage(selfMsg, ChatManager.GetChannelColor(ChatMessageType.Fellowship), ChatMessageType.Fellowship);
                return;
            }

            if (!string.IsNullOrEmpty(name))
            {
                var otherMsg = dismissed ? $"{name} has been dismissed from your fellowship." : $"{name} has left your fellowship.";
                hud?.AddChatMessage(otherMsg, ChatManager.GetChannelColor(ChatMessageType.Fellowship), ChatMessageType.Fellowship);
            }
        }

        private static void UpdateExamineHealthRow(AppraisalData data, float healthFraction)
        {
            if (data == null || data.CreatureStats.Count == 0)
                return;

            for (var i = 0; i < data.CreatureStats.Count; i++)
            {
                var row = data.CreatureStats[i];
                if (!string.Equals(row.Label, "Health", StringComparison.OrdinalIgnoreCase) || string.IsNullOrEmpty(row.Value))
                    continue;

                var slash = row.Value.IndexOf('/');
                if (slash < 0)
                    continue;

                var maxPart = row.Value.Substring(slash + 1).Trim().Replace(",", string.Empty);
                if (int.TryParse(maxPart, out var maxHp) && maxHp > 0)
                {
                    var curHp = Math.Clamp((int)MathF.Round(healthFraction * maxHp), 0, maxHp);
                    data.CreatureStats[i] = row with { Value = $"{curHp} / {maxHp}" };
                }
                break;
            }
        }
    }
}
