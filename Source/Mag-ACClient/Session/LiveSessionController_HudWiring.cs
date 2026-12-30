using System;
using System.Collections.Generic;
using System.Linq;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Numerics;
using System.Threading;

using Microsoft.Extensions.Logging;

using ACE.Common;
using ACE.DatLoader;
using ACE.Entity;
using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameActions;
using ACE.Networking.Common.Messages.Structures;
using ACE.Physics.Common;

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
                MapPressed = (landX, landY) =>
                {
                    // retail: gmMapUI::ListenToElementMessage, which teleports an admin or a PSR to where they press (PlayerDesc::PlayerIsPSR)
                    if (client?.Objects.Player is not { } self || !IsPlayerPsr())
                        return;

                    var cell = (uint)LandDefs.LcoordToGid(landX, landY);
                    client.Session.SendAction(new GameActionAdvocateTeleport("",
                        new WorldPosition(cell, new Vector3(10f, 10f, 0f), Quaternion.Identity)));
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
                            hud.TargetName = item.StackCount > 1 ? $"{item.StackCount} {item.AppropriateName}" : item.Name;
                            hud.TargetAppropriateName = item.AppropriateName;
                            hud.TargetHasHealthBar = false;
                            hud.TargetHealthFraction = 0f;
                            hud.SetSelectedItemDetails(item.ObjectId, item.StackCount, item.ManaFraction);
                        }
                        if (hud != null && hud.ShowExaminePanel)
                            RequestExamine(item.ObjectId);
                    }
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
                    ForgetGroundContainer();
                    if (client != null && client.Session.State == ClientSessionState.InWorld)
                    {
                        if (client.Container.OpenId == containerId && client.Objects.TryGet(containerId, out var container))
                        {
                            WatchUseTask(client.Container.CloseAsync(shutdownCts.Token));
                            EnqueueFeedback($"Using the {container.Name}");
                        }
                        ClearSelectionInContainer(containerId, prevActive);
                    }
                },
                GroundContainerSubPackSelected = subPackId =>
                {
                    if (openGroundContainerId == 0 || subPackId == 0)
                        return;
                    activeGroundContainerId = subPackId;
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
                ItemDroppedOnShortcut = OnItemDroppedOnShortcut,
                ItemDroppedOnContainer = OnItemDroppedOnContainer,
                ItemDroppedOnItem = OnItemDroppedOnItem,
                ItemCooldownPhase = id => client?.ItemCooldownPhase(id) ?? 0,
                IsWieldLegal = id => client?.Inventory.IsWieldLegal(id) ?? true,
                IsWearLegal = id => client?.Inventory.IsWearLegal(id) ?? true,
                IsShopBusy = () => client?.Inventory.IsRequestPending == true,
                ItemDroppedOnPaperdoll = OnItemDroppedOnPaperdoll,
                ItemDroppedOnWorld = OnItemDroppedOnWorld,
                UseTargetSelected = targetId =>
                {
                    if (hud?.UseTarget is HudUseTargetState ut)
                        RequestUseWithTarget(ut.SourceObjectId, targetId);
                },
                CombatToggleRequested = ToggleCombatMode,
                AttackButtonChanged = OnAttackKey,
                DesiredAttackPowerChanged = power => client?.Combat.DesiredPower = power,
                CharacterOptionChanged = SetCharacterOption,
                RaiseAttributeRequested = (attr, points) =>
                {
                    if (client != null && client.Session.State == ClientSessionState.InWorld)
                        WatchAskedTask(client.Advancement.RaiseAsync(new Stat(attr), points, AnswerTimeout()));
                },
                RaiseVitalRequested = (vital, points) =>
                {
                    if (client != null && client.Session.State == ClientSessionState.InWorld)
                        WatchAskedTask(client.Advancement.RaiseAsync(new Stat(vital), points, AnswerTimeout()));
                },
                RaiseSkillRequested = (skill, points) =>
                {
                    if (client != null && client.Session.State == ClientSessionState.InWorld)
                        WatchAskedTask(client.Advancement.RaiseAsync(new Stat(skill), points, AnswerTimeout()));
                },
                TrainSkillRequested = (skill, credits) =>
                {
                    if (client != null && client.Session.State == ClientSessionState.InWorld)
                        WatchAskedTask(client.Advancement.TrainAsync(skill, AnswerTimeout()));
                },
                SetDisplayTitleRequested = titleId =>
                {
                    if (client != null && client.Session.State == ClientSessionState.InWorld)
                        WatchAskedTask(client.Titles.ShowAsync(titleId, AnswerTimeout()));
                },
                CreateFellowshipRequested = (name, shareXp) =>
                {
                    if (client != null && client.Session.State == ClientSessionState.InWorld)
                        WatchAskedTask(client.Fellowship.CreateAsync(name, shutdownCts.Token));
                },
                QuitFellowshipRequested = disband =>
                {
                    if (client != null && client.Session.State == ClientSessionState.InWorld)
                        WatchAskedTask(disband ? client.Fellowship.DisbandAsync(shutdownCts.Token) : client.Fellowship.QuitAsync(shutdownCts.Token));
                },
                DismissFellowRequested = id =>
                {
                    if (client != null && client.Session.State == ClientSessionState.InWorld)
                        WatchAskedTask(client.Fellowship.DismissAsync(id, shutdownCts.Token));
                },
                RecruitFellowRequested = id =>
                {
                    if (client != null && client.Session.State == ClientSessionState.InWorld)
                        WatchAskedTask(client.Fellowship.RecruitAsync(id, shutdownCts.Token));
                },
                AssignFellowshipLeaderRequested = id =>
                {
                    if (client != null && client.Session.State == ClientSessionState.InWorld)
                        WatchAskedTask(client.Fellowship.SetLeaderAsync(id, shutdownCts.Token));
                },
                SetFellowshipOpenRequested = open =>
                {
                    if (client != null && client.Session.State == ClientSessionState.InWorld)
                    {
                        WatchAskedTask(client.Fellowship.SetOpenAsync(open, shutdownCts.Token));
                        client.Fellowship.ShowOpen(open);
                    }
                },
                FellowshipPanelVisibilityChanged = open =>
                {
                    if (client != null && client.Session.State == ClientSessionState.InWorld)
                        WatchAskedTask(client.Fellowship.WatchAsync(open, shutdownCts.Token));
                },
                SwearAllegianceRequested = id =>
                {
                    if (client != null && client.Session.State == ClientSessionState.InWorld)
                        WatchAskedTask(client.Allegiance.SwearAsync(id, shutdownCts.Token));
                },
                BreakAllegianceRequested = id =>
                {
                    if (client != null && client.Session.State == ClientSessionState.InWorld)
                        WatchAskedTask(client.Allegiance.Patron?.CharacterId == id
                            ? client.Allegiance.BreakFromPatronAsync(shutdownCts.Token)
                            : client.Allegiance.BreakFromVassalAsync(id, shutdownCts.Token));
                },
                AllegiancePanelVisibilityChanged = open =>
                {
                    if (client != null && client.Session.State == ClientSessionState.InWorld)
                        client.SetAllegiancePanelOpen(open);
                },
                AddFriendRequested = name =>
                {
                    if (client != null && client.Session.State == ClientSessionState.InWorld)
                        client.Friends.Add(name);
                },
                RemoveFriendRequested = id =>
                {
                    if (client != null && client.Session.State == ClientSessionState.InWorld)
                        client.Friends.Remove(id);
                },
                SetCharacterSquelchRequested = (squelch, id, name) =>
                {
                    if (client != null && client.Session.State == ClientSessionState.InWorld)
                        client.Squelches.SetCharacter(id, name, squelch);
                },
                SetAccountSquelchRequested = (squelch, name) =>
                {
                    if (client != null && client.Session.State == ClientSessionState.InWorld)
                        client.Squelches.SetAccount(name, squelch);
                },
                SelectWorldObjectRequested = id =>
                {
                    if (client != null)
                        SelectObjectOrFellow(id);
                },
                AbandonContractRequested = contractId =>
                {
                    if (client != null && client.Session.State == ClientSessionState.InWorld)
                        WatchUseTask(client.Contracts.AbandonAsync(contractId, AnswerTimeout()));
                },
                JournalChanged = () => hud?.Journal.SaveToFile(),
                LeaveWorldRequested = () => BeginLogoff(currentContext),
                QuitGameRequested = () => quitRequested = true,
                CharacterOptionsApplied = () =>
                {
                    if (client != null && client.Session.State == ClientSessionState.InWorld)
                        client.Settings.SaveChanged();
                },
                ChatOptionsApplied = () =>
                {
                    if (client != null && client.Session.State == ClientSessionState.InWorld)
                        client.Settings.SaveChanged();
                },
                ChatFilterChanged = window =>
                    client?.Settings.SetWindow(HudOptionsState.ChatWindowNumbers[window], new GameplayWindow(Filter: hud.Options.PendingChatFilters[window])),
                ChatOpacityChanged = () =>
                    client?.Settings.SetChatOpacities(hud.Options.PendingChatInactiveOpacity, hud.Options.PendingChatActiveOpacity),
                ConfigOptionsChanged = live =>
                {
                    currentContext?.ApplyPreferences(live);
                    client?.Motion.SetUseMouseTurning(live.TurnWithTheMouse);
                },
                ConfigOptionsApplied = WritePreferences,
                KeyboardBindingsSaved = WritePreferences,
                SpellbookFilterChanged = mask =>
                {
                    if (client != null && client.Session.State == ClientSessionState.InWorld)
                        client.SetSpellbookFilter(mask);
                },
                SpellAddedToBar = (spellId, barIndex, insertIndex) =>
                {
                    if (client == null || client.Session.State != ClientSessionState.InWorld || barIndex < 0 || barIndex >= CharacterState.SpellBarCount)
                        return;
                    // retail: SpellCastSubMenu::AddFavorite sends an appended spell's position as the count that includes it.
                    var pos = insertIndex >= 0
                        ? (uint)insertIndex
                        : (uint)(client.Character.GetSpellBar(barIndex).Length + (client.Character.HasSpellOnBar((uint)barIndex, spellId) ? 0 : 1));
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
                EndowmentUseRequested = RequestUseEndowment,
                ComponentRowClicked = objectId =>
                {
                    if (objectId == 0)
                        ClearSelection();
                    else if (client != null && client.Objects.TryGet(objectId, out var known))
                        SelectTarget(objectId, known);
                },
                // retail: gmExaminationUI::ListenToElementMessage selects a formula's component without examining it.
                SpellComponentIconClicked = objectId =>
                {
                    if (client != null && client.Objects.TryGet(objectId, out var known))
                        SelectTarget(objectId, known, examine: false);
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
                        client.Books.RequestContents(bookId);
                },
                BookPageRequested = (bookId, pageIndex) =>
                {
                    if (client != null && client.Session.State == ClientSessionState.InWorld)
                        client.Books.RequestPage(bookId, pageIndex);
                },
                BookPageAddRequested = bookId =>
                {
                    if (client != null && client.Session.State == ClientSessionState.InWorld)
                        client.Books.AddPage(bookId);
                },
                BookPageDeleteRequested = (bookId, pageIndex) =>
                {
                    if (client != null && client.Session.State == ClientSessionState.InWorld)
                        client.Books.DeletePage(bookId, pageIndex);
                },
                BookPageModifyRequested = (bookId, pageIndex, text) =>
                {
                    if (client != null && client.Session.State == ClientSessionState.InWorld)
                        client.Books.ModifyPage(bookId, pageIndex, text);
                },
                VendorBuyRequested = (vendorId, items) =>
                {
                    if (client == null || client.Session.State != ClientSessionState.InWorld || items == null || items.Count == 0)
                        return;
                    var profiles = new List<ItemProfile>(items.Count);
                    foreach (var (objId, count) in items)
                        profiles.Add(new ItemProfile(count, objId));
                    WatchAskedTask(client.Shop.BuyAsync(profiles, shutdownCts.Token));
                    inventorySyncDirty = true;
                },
                VendorSellRequested = (vendorId, items) =>
                {
                    if (client == null || client.Session.State != ClientSessionState.InWorld || items == null || items.Count == 0)
                        return;
                    WatchAskedTask(client.Shop.SellListedAsync(items.Select(item => item.Item1).ToList(), shutdownCts.Token));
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
                        WatchUseTask(client.Trade.DeclineAsync(shutdownCts.Token));
                },
                TradeResetRequested = () =>
                {
                    if (client != null && client.Session.State == ClientSessionState.InWorld)
                        WatchUseTask(client.Trade.ClearAsync(shutdownCts.Token));
                },
                TradeCloseRequested = () =>
                {
                    if (client != null && client.Session.State == ClientSessionState.InWorld)
                        WatchUseTask(client.Trade.CloseAsync(shutdownCts.Token));
                },
                ItemDroppedOnTrade = payload =>
                {
                    if (client == null || client.Session.State != ClientSessionState.InWorld || payload.Item == null || !client.Trade.IsOpen)
                        return;
                    if (!IsObjectOwnedByPlayer(payload.Item.ObjectId) || !client.Objects.TryGet(payload.Item.ObjectId, out var known))
                    {
                        EnqueueFeedback("You can only trade items you are carrying");
                        return;
                    }
                    // retail: gmSecureTradeUI::DragItemAcceptable ignores what is offered already
                    if (Array.IndexOf(client.Trade.GetOwnItems(), known.Id) >= 0)
                        return;
                    var stack = Math.Max(1, (int)known.StackSize);
                    if (payload.SplitAmount > 0 && payload.SplitAmount < stack)
                    {
                        RequestSplitAndStage(known, payload.SplitAmount, PendingSplitTarget.SecureTrade);
                        return;
                    }
                    WatchUseTask(OfferDraggedAsync(known.Id));
                }
            };
            controller.ItemDroppedOnSalvage = OnItemDroppedOnSalvage;
            controller.SalvageAccepts = IsAcceptedForSalvage;
            controller.ItemStowed = id => RequestPickup(id);
            controller.VendorAccepts = IsAcceptedForSale;
            controller.SalvageRequested = (toolId, items) =>
            {
                if (client != null && client.Session.State == ClientSessionState.InWorld && toolId != 0 && items.Count > 0)
                    client.Salvaging.SalvageListed(toolId, items);
            };
            controller.HouseTabOpened = () =>
            {
                if (client != null && client.Session.State == ClientSessionState.InWorld)
                    client.Housing.Query();
            };
            controller.ItemDroppedOnSlumlord = OnItemDroppedOnSlumlord;
            controller.SlumlordAccepts = IsAcceptedForSlumlord;
            controller.GroundAccepts = id => client?.Container.TakesKind(id) != false;
            controller.ItemEntryOf = id => client != null && client.Objects.TryGet(id, out var item)
                ? ToHudItemEntry(item, selected: false, containedItemCount: client.Objects.GetContainerItems(id).Count)
                : null;
            controller.SlumlordBuyRequested = (slumlordId, items) =>
            {
                if (client != null && client.Session.State == ClientSessionState.InWorld)
                    client.Housing.Buy(slumlordId, items);
            };
            controller.SlumlordRentRequested = (slumlordId, items) =>
            {
                if (client != null && client.Session.State == ClientSessionState.InWorld && items.Count > 0)
                    client.Housing.PayRent(slumlordId, items);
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
                var existing = client.Squelches.Characters.FirstOrDefault(s => string.Equals(s.Info.Name, targetName, StringComparison.OrdinalIgnoreCase));
                if (existing.CharacterId != 0)
                    client.Squelches.SetCharacter(existing.CharacterId, existing.Info.Name, false);
                else
                    client.Squelches.SetCharacter(controller.SpeakTargetId, targetName, true);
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
                        if (!controller.SubmittingPlainSpeech && TrySendViaTalkFocus(controller, trimmed))
                            return;

                        if (TryProcessSpeechPoses(controller, trimmed, out var remainingSpeech))
                        {
                            if (string.IsNullOrEmpty(remainingSpeech))
                                return;
                            line = remainingSpeech;
                        }
                    }

                    ShowChatResult(client.Chat.Submit(line));
                }
            };
            controller.LockUiChanged = () => SetCharacterOption(CharacterOption.LockUI, controller.LockUi);
            // retail: gmGameplayOptionsUI::ListenToElementMessage opens the page in the browser.
            controller.WebPageRequested = (address, purpose) =>
            {
                try
                {
                    Process.Start(new ProcessStartInfo(address) { UseShellExecute = true });
                }
                catch (Exception ex)
                {
                    log.LogError(ex, "The web browser was not started for {Address}", address);
                    var code = (ex as Win32Exception)?.NativeErrorCode ?? 0;
                    controller.AddChatMessage($"An error occurred while trying to launch your web browser. (Error code {code})\nThe web site to submit {purpose} is listed below. Please go there to complete your request.\n{address}\n", type: ChatMessageType.Broadcast);
                }
            };
            controller.WindowChanged = (number, values) => client?.Settings.SetWindow(number, values);
            controller.ViewportResized = () =>
            {
                if (phase == Phase.InWorld)
                    RestoreWindowPlaces(currentContext, atLogin: false);
            };
            controller.Chat.MessageInterceptor = ModRuntimeBridge.InterceptChatMessage;
            controller.ChatLinkClicked = ModRuntimeBridge.DispatchChatLinkClick;
            controller.CustomSync = ModManager.DispatchHudSync;
            controller.CustomOverlayDraw = ModManager.DispatchHudOverlay;
            return controller;
        }

        private void SetCharacterOption(CharacterOption option, bool value)
        {
            if (option == CharacterOption.AlwaysDaylightOutdoors)
                localDayOverride = null;
            if (client != null && client.Session.State == ClientSessionState.InWorld)
                client.Settings.Set(option, value);
        }

        private void WritePreferences()
        {
            if (preferences == null || string.IsNullOrWhiteSpace(options.PreferencesPath))
                return;

            try
            {
                preferences.Save(options.PreferencesPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                log.LogError(ex, "The settings were not saved to {Path}", options.PreferencesPath);
                EnqueueFeedback("Your settings could not be saved.");
            }
        }

        private string GetAutoScreenLayoutPath(GameWindowContext ctx, string characterName)
        {
            var worldName = client?.Session.Server?.Name;
            if (string.IsNullOrWhiteSpace(worldName))
                worldName = "Dereth";
            var charName = !string.IsNullOrWhiteSpace(characterName) ? characterName : "Character";
            var (vw, vh) = ctx?.UiViewportSize ?? (1280, 720);
            return HudController.ResolveScreenLayoutPath(options.PreferencesPath, "#auto", worldName, charName, vw, vh);
        }

        // retail: gmGamePlayUI::RecvNotice_PlayerDescReceived, the saved layout goes before the places the server stores
        private void RestoreWindowPlaces(GameWindowContext ctx, bool atLogin)
        {
            if (hud == null)
                return;

            var (vw, vh) = ctx?.UiViewportSize ?? (1280, 720);
            hud.Layout(vw, vh);

            var loaded = false;
            var path = string.IsNullOrWhiteSpace(options.PreferencesPath) ? null : GetAutoScreenLayoutPath(ctx, hud.CharacterName);
            if (File.Exists(path))
            {
                try
                {
                    loaded = hud.ApplyScreenLayout(File.ReadAllText(path)) > 0;
                }
                catch (IOException)
                {
                }
            }

            // retail: gmGamePlayUI::ListenToGlobalMessage, a new resolution takes places from the new size's layout file only
            if (client != null && hud.ApplyStoredWindows(client.Character.GetGameplayWindow, places: atLogin && !loaded))
                client.Settings.MarkWindowsPlaced();
            // retail: gmFloatyChatUI::MoveTo and ResizeTo and their like store a place whatever moved the window
            if (!atLogin)
                hud.ReportPlaces();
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
            var nsTenths = (int)Math.Round(HudMapState.CoordOfMeters(worldOrigin.Y) * 10.0);
            var ewTenths = (int)Math.Round(HudMapState.CoordOfMeters(worldOrigin.X) * 10.0);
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
                cachedVitals = ComputeVitals(client);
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
                    obj.AppropriateName,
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
                lastPushedStance = stance;
                lastPushedStamina = vitals.Stamina;
                PushMovementStats(ctx, vitals.Stamina, stance);
            }

            var currentMode = client.Combat.Mode;
            if (currentMode != lastSyncedCombatMode)
            {
                lastSyncedCombatMode = currentMode;
                OnCombatModeChanged(currentMode);
            }
            hud.CurrentCombatMode = currentMode;
            hud.AdvancedCombatUi = client.Combat.UsesAdvancedMode;
            hud.SelectedAttackHeight = client.Combat.RequestedHeight;
            hud.DesiredAttackPower = client.Combat.DesiredPower;
            hud.SetAttackPowerBar((HudPowerBarMode)client.Combat.PowerBarMode, client.Combat.PowerBarLevel);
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
            var netStats = client.Session.Connection.GetStatistics();
            // retail: CLinkStatusAverages, packets asked for or sent again against all of them, over the last 40 samples two seconds apart
            var totalNetPkts = netStats.DatagramsSent + netStats.DatagramsReceived;
            var lostNetPkts = netStats.PacketsRequested + netStats.PacketsResent;
            if (inWorldSeconds >= nextLinkSampleTime)
            {
                nextLinkSampleTime = inWorldSeconds + 2.0;
                linkSamples.Enqueue((totalNetPkts, lostNetPkts));
                if (linkSamples.Count > 41)
                    linkSamples.Dequeue();

                var (oldTotal, oldLost) = linkSamples.Peek();
                hud.LinkPacketLoss = totalNetPkts > oldTotal ? 2f * (lostNetPkts - oldLost) / (totalNetPkts - oldTotal) : 0f;
            }
            hud.SecondsSinceLastServerPacket = Math.Max(0.0, now - lastServerPacketTime);
            hud.LinkRoundTripMs = measuredPingRttMs;
            var selUseable = true;
            if (selectedTargetId != 0 && client.Objects.TryGet(selectedTargetId, out var selObj))
            {
                // retail: gmToolbarUI::HandleSelectionChanged, ItemUses::IsUseable only looks for the "not usable" bit
                selUseable = (selObj.Weenie.CombatUse ?? CombatUse.None) != CombatUse.None
                    || (selObj.Weenie.Type & (ItemType.Armor | ItemType.Clothing | ItemType.Jewelry)) != 0
                    || ((selObj.Weenie.Usable ?? Usable.Undef) & Usable.No) == 0;
            }
            hud.SelectedTargetUseable = selUseable;
            hud.LinkDatagramsSent = netStats.DatagramsSent;
            hud.LinkDatagramsReceived = netStats.DatagramsReceived;
            hud.LinkPacketsResent = netStats.PacketsResent;
            hud.RecklessnessTrained = (client.Character.GetSkill((Skill)0x32)?.Advancement ?? 0) >= SkillAdvancementClass.Trained;

            // retail: ClientCombatSystem::UpdateTargetTracking, which aims half a metre above the target's origin
            var trackedId = hud.KeepTargetInViewOption && currentMode is CombatMode.Melee or CombatMode.Missile ? GetAttackTarget() : 0;
            ctx.TrackTarget(trackedId != 0 && IsValidCombatTarget(trackedId) && client.Objects.TryGet(trackedId, out var tracked) && tracked.Position.IsInWorld
                ? ResolveObjectOrigin(tracked) + new Vector3(0f, 0f, 0.5f)
                : null);

            SyncSelectedSpellTargetCompatibility();

            // retail: ClientSystem::AddTextToScroll, a notice also reaches the chat windows that take its type
            while (pendingFeedback.TryDequeue(out var text))
                hud.AddChatMessage(text, null, (ChatMessageType)ChatManager.TransientNoticeChannel);

            while (pendingFailures.TryDequeue(out var code))
                ShowFailure(code);

            var splitStackId = Interlocked.Exchange(ref newSplitStackId, 0);
            if (splitStackId != 0 && client.Objects.TryGet(splitStackId, out var splitStack))
                SelectTarget(splitStackId, splitStack);

            SyncGroundContainer();
            client.Inventory.ListedItems = hud.GetListedItems();

            // retail: gmVendorUI::OpenVendor, a range handler with the vendor's use radius
            vendorRange ??= new PanelRange(client);
            if (vendorRange.HasLeft(hud.Vendor.VendorId))
                hud.CloseVendor(confirmIfBasketsNonEmpty: false);
            if (hud.Vendor.IsOpen)
                SyncVendorPurseAndRoom();

            if (hud.WaitingItemId != 0 && client.Inventory.PendingItemId != hud.WaitingItemId)
                hud.EndWaiting();

            var tradeVer = client.Trade.Version;
            if (tradeVer != lastTradeVersion || inventorySyncDirty)
            {
                lastTradeVersion = tradeVer;
                SyncTradeState();
            }

            var titles = (client.Titles.All, client.Titles.Shown);
            var characterChanged = charVer != lastCharacterVersion || !titles.Equals(lastTitles);
            var objectCountChanged = allObjects.Length != lastSyncedObjectCount;
            // A learned spell is told after the character's version has moved on, so it asks for the sync itself.
            if (inventorySyncDirty || characterChanged || objectCountChanged || Volatile.Read(ref newSpellId) != 0)
            {
                inventorySyncDirty = false;
                lastCharacterVersion = charVer;
                lastTitles = titles;
                lastSyncedObjectCount = allObjects.Length;

                var name = client.Character.GetString(PropertyString.Name) ?? player?.Name;
                if (!string.IsNullOrEmpty(name))
                    hud.CharacterName = name;

                if (characterChanged)
                {
                    var encumbrance = client.Character.GetInt(PropertyInt.EncumbranceVal) ?? 0;
                    var capacity = EnchantmentRules.GetCarryingCapacity(client.Character, client.Character.GetEnchantments());
                    var burdenPct = capacity > 0 ? Math.Clamp((int)MathF.Floor(encumbrance * 100f / capacity), 0, 300) : 0;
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

            var socialState = (client.Friends.All, client.Squelches.Characters, client.Fellowship.Current, client.Allegiance.Current, client.Allegiance.Updates);
            if (!socialState.Equals(lastSocialState) || charVer != lastSocialCharacterVersion || selectedTargetId != lastSocialTargetId)
            {
                lastSocialState = socialState;
                lastSocialCharacterVersion = charVer;
                lastSocialTargetId = selectedTargetId;
                SyncSocialState();
                SyncSpeakTarget();
            }

            if (now - lastMapSyncTime >= 0.25 || (hud.ShowPanelsDock && hud.ActiveTab == HudPanelTab.Map))
            {
                lastMapSyncTime = now;
                SyncMapState(playerOrigin, playerIndoor);
            }

            hud.Contracts.CurrentClockSeconds = client.ElapsedSeconds;
            hud.Options.SyncCharacterOptions(client.Character.Options1, client.Character.Options2);
            if (inPortalSpace)
                ctx.HoldAmbientAudio(lastFrameDt);
            else
                ctx.UpdateAmbientAudio(playerCellId, playerOrigin, lastFrameDt);
            if (client.Contracts.Version != lastContractVersion || (hud.Contracts.Contracts.Count > 0 && hud.ShowPanelsDock && hud.ActiveTab == HudPanelTab.Journal && now - lastContractSyncTime >= 0.5))
            {
                lastContractVersion = client.Contracts.Version;
                lastContractSyncTime = now;
                SyncContractsState();
            }

            // retail: gmBookUI::OpenBook, only a book that isn't carried
            bookRange ??= new PanelRange(client);
            if (bookRange.HasLeft(hud.Book.IsOpen && !IsObjectOwnedByPlayer(hud.Book.BookId) ? hud.Book.BookId : 0))
                hud.CloseDockOrRestorePrevious();

            SyncSalvageHousingAndBarber(playerOrigin);
            SyncPaperdollPreview(ctx, player);
        }

        private (uint ObjectId, float Aspect, Vector3 Camera) examineFraming;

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
                        BackgroundSetupId: DatManager.PortalDat?.CharGen.HeritageGroups.GetValueOrDefault(barberHeritage)?.EnvironmentSetupID ?? 0,
                        AppearanceVersion: hud.Barber.AppearanceVersion,
                        Appearance: barberAppearance,
                        HeadingDegrees: hud.Barber.HeadingDegrees,
                        // retail: gmBarberUI::InitializePage
                        CameraPosition: hud.Barber.IsGearKnight || hud.Barber.IsOlthoi ? new Vector3(0f, -0.8f, 1.5f) : new Vector3(0f, -0.65f, 1.7f),
                        IsOlthoi: hud.Barber.IsOlthoi,
                        InlineElementId: HudController.BarberViewportElementId));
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
                // retail: BasicCreatureExamineUI::Init shows a fresh copy of the model, which holds its placement pose, and frames the camera from that copy's box as turned to face it
                var rect = hud.ExamineCreatureViewportRect;
                var aspect = rect.Width > 0 ? (float)rect.Height / rect.Width : 1f;
                if (examineFraming.ObjectId != hud.CurrentExamine.ObjectId || examineFraming.Aspect != aspect)
                {
                    var (min, max) = new AnimatedObject(examineVisual.SetupId, appearance: examineVisual.Appearance).GetBoundingBox(HudController.PaperdollHeadingDegrees);
                    var size = max - min;
                    var fit = size.Z >= size.X * aspect ? size.Z : size.X * aspect;
                    var camera = (min + max) * 0.5f;
                    camera.Y -= fit * 1.2071068f + size.Y * 0.5f;
                    examineFraming = (hud.CurrentExamine.ObjectId, aspect, camera);
                }
                ctx.SetInlineCharacterPreview(HudController.ExamineCreatureViewportElementId, new CharacterPreviewState(
                    Visible: true,
                    Viewport: rect,
                    SetupId: examineVisual.SetupId,
                    BackgroundSetupId: 0,
                    // The counter is per object, so two creatures of one model would otherwise keep the first one's look
                    AppearanceVersion: HashCode.Combine(examineVisual.Appearance, examineVisual.AppearanceVersion),
                    Appearance: examineVisual.Appearance,
                    HeadingDegrees: hud.ExamineCurrentHeading,
                    CameraPosition: examineFraming.Camera,
                    IsOlthoi: false,
                    InlineElementId: HudController.ExamineCreatureViewportElementId));
            }
            else
                ctx.SetInlineCharacterPreview(HudController.ExamineCreatureViewportElementId, default);

            // retail: gmPaperDollUI::BeginPartSelectionLighting, bright and then dim for 0.2 s each when the selection changes
            if (selectedTargetId != dollSelectionId)
            {
                dollSelectionId = selectedTargetId;
                dollFlashedParts = hud.DollPartsOf(selectedTargetId);
                dollFlashStart = inWorldSeconds;
            }
            var dollFlashAge = inWorldSeconds - dollFlashStart;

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
                    HeadingDegrees: HudController.PaperdollHeadingDegrees,
                    CameraPosition: HudController.GetPaperdollCameraPosition(heritage),
                    IsOlthoi: heritage == HeritageGroup.Olthoi || heritage == HeritageGroup.OlthoiAcid,
                    InlineElementId: HudController.PaperdollViewportElementId,
                    MotionTableId: paperdollAnimId != 0 ? 0u : (player.Physics.MotionTableId ?? 0),
                    AnimationId: paperdollAnimId,
                    AnimationFps: 0f,
                    StillFrame: 1,
                    FlashedParts: dollFlashAge < 0.4 ? dollFlashedParts : 0u,
                    FlashedPartsBright: dollFlashAge < 0.2));
            }
            else
                ctx.SetInlineCharacterPreview(HudController.PaperdollViewportElementId, default);
        }

        private void PushMovementStats(GameWindowContext ctx, int currentStamina, MotionStance stance)
        {
            var runSkill = ComputeEffectiveSkill(client.Character, Skill.Run, fallback: 20);
            var jumpSkill = ComputeEffectiveSkill(client.Character, Skill.Jump, fallback: 20);
            var encumbrance = client.Character.GetInt(PropertyInt.EncumbranceVal) ?? 0;
            var capacity = EnchantmentRules.GetCarryingCapacity(client.Character, client.Character.GetEnchantments());
            var burdenLoad = capacity > 0 ? encumbrance / (float)capacity : 0f;
            var runByDefault = client.Character.HasOption(CharacterOptions1.ToggleRun);
            ctx.UpdateMovementStats(runSkill, jumpSkill, currentStamina, burdenLoad, stance, runByDefault);
        }

        private void ClearSelectionInContainer(uint containerId, uint subPackId)
        {
            if (selectedTargetId != 0
                && client.Objects.TryGet(selectedTargetId, out var sel)
                && (sel.ContainerId == containerId || (subPackId != 0 && sel.ContainerId == subPackId)))
                ClearSelection(willinglyLost: true);
        }

        private void EnqueueFeedback(string text)
        {
            if (!string.IsNullOrWhiteSpace(text))
                pendingFeedback.Enqueue(text);
        }

        private static string FormatConfirmationPrompt(ConfirmationType type, string rawText)
        {
            if (string.IsNullOrWhiteSpace(rawText))
                return string.Empty;

            if (type == ConfirmationType.CraftInteraction
                || type == ConfirmationType.AlterSkill
                || type == ConfirmationType.AlterAttribute
                || type == ConfirmationType.Augmentation)
            {
                // retail: gmGamePlayUI's confirmation notices add it to whatever the server sent.
                return rawText + " Continue?";
            }

            return type switch
            {
                ConfirmationType.SwearAllegiance => FormatConfirmationString("ID_Allegiance_AcceptSwearConfirmation", rawText, $"{rawText} would like to swear allegiance to you. Do you accept?"),
                ConfirmationType.Fellowship => FormatConfirmationString("ID_Fellowship_FellowshipRequest", rawText, $"{rawText} has invited you to join their fellowship. Do you accept?"),
                _ => rawText
            };
        }

        private static string FormatConfirmationString(string key, string name, string fallback) =>
            UiElement.FormatStringTableText(0x23000001u, CharGenController.ComputeRetailStringHash(key), name, fallback);

        // retail: gmMapUI places the house by Position::get_outside_cell_id, so that one indoors has its place too
        private static bool TryOutsideCoords(WorldPosition position, out double coordX, out double coordY)
        {
            LandDefs.AdjustToOutside(ref position);
            return HudMapState.TryCellIdToCoords(position.Cell, out coordX, out coordY);
        }

        public static string FormatCoordinates(Vector3 worldOrigin)
        {
            var ew = HudMapState.CoordOfMeters(worldOrigin.X);
            var ns = HudMapState.CoordOfMeters(worldOrigin.Y);
            // A coordinate of exactly 0 has no letter.
            var nsLetter = ns > 0 ? "N" : ns < 0 ? "S" : string.Empty;
            var ewLetter = ew > 0 ? "E" : ew < 0 ? "W" : string.Empty;
            return string.Create(CultureInfo.InvariantCulture, $"{Math.Abs(ns):F1}{nsLetter},{Math.Abs(ew):F1}{ewLetter}");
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

        // retail: GameTime::CalcDayBegin, CalcTimeOfDay and GetDateTimeString
        private static string FormatMapDateTime(ACE.DatLoader.Entity.GameTime calendar, double time)
        {
            var total = time + calendar.ZeroTimeOfYear;
            var yearLength = (double)calendar.DayLength * calendar.DaysPerYear;
            var year = Math.Floor(total / yearLength);
            var days = (total - year * yearLength) / calendar.DayLength;
            var day = (int)days;
            var season = calendar.Seasons.FindLast(s => s.StartDate <= day) ?? calendar.Seasons[0];
            var timeOfDay = calendar.TimesOfDay.FindLast(t => t.Start <= days - day) ?? calendar.TimesOfDay[0];
            return $"Date: {season.Name} {day - season.StartDate + 1}, {calendar.ZeroYear + year} {calendar.YearSpec}\nTime: {timeOfDay.Name}";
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
                map.PlayerCoordX = HudMapState.CoordOfMeters(playerOrigin.X);
                map.PlayerCoordY = HudMapState.CoordOfMeters(playerOrigin.Y);
            }
            else
                map.HasPlayerPosition = false;

            if (client.Session.Connection.ServerTime is double serverTime && DatManager.PortalDat?.RegionDesc?.GameTime is { DaysPerYear: > 0 } calendar)
                map.DateTimeText = FormatMapDateTime(calendar, serverTime);

            if (client.Housing.Own is HouseData house && house.Type != HouseType.Apartment && house.Position.Cell != 0 && TryOutsideCoords(house.Position, out var hx, out var hy))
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

            var tracked = client.Contracts.GetTracked();
            // one reading for all: contracts with the same time left are sorted by name
            var now = client.ElapsedSeconds;
            var table = DatManager.PortalDat?.ContractTable?.Contracts;
            hud.Contracts.Rebuild(() =>
            {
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
                    var contactPos = useEndNpc ? dat.LocationNPCEnd : dat?.LocationNPCStart;
                    var hasTimer = !string.IsNullOrEmpty(dat?.QuestflagTimer);
                    var hasRepeat = !string.IsNullOrEmpty(dat?.QuestflagRepeatTime) || tr.TimeWhenRepeats > 0.0;

                    list.Add(new HudContractEntry(
                        tr.ContractId,
                        !string.IsNullOrEmpty(dat?.ContractName) ? dat.ContractName : $"Contract #{tr.ContractId}",
                        (uint)tr.Stage,
                        tr.TimeWhenDone,
                        tr.TimeWhenRepeats,
                        now - tc.Age.TotalSeconds,
                        dat?.Description ?? string.Empty,
                        dat?.DescriptionProgress ?? string.Empty,
                        contactName,
                        FormatDatPosition(contactPos),
                        FormatDatPosition(dat?.LocationQuestArea),
                        hasTimer,
                        hasRepeat));
                }
            });
        }

        private void SyncVendorPurseAndRoom()
        {
            hud.Vendor.PlayerPyreals = client.Character.GetInt(PropertyInt.CoinValue) ?? 0;
            var playerId = client.Objects.PlayerId;
            if (client.Objects.Player is not { } player)
                return;
            hud.Vendor.FreeItemSlots = (player.Weenie.ItemsCapacity ?? 0) - client.Objects.GetContainerItems(playerId).Count;
            hud.Vendor.FreeContainerSlots = (player.Weenie.ContainersCapacity ?? 0) - client.Objects.GetSubContainers(playerId).Count;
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
            (int)RadarColor.Blue => new UiColor(64, 168, 255, 255),
            (int)RadarColor.Gold => new UiColor(255, 171, 0, 255),
            (int)RadarColor.Purple => new UiColor(191, 99, 255, 255),
            (int)RadarColor.Red => new UiColor(255, 64, 99, 255),
            (int)RadarColor.Pink => new UiColor(255, 168, 191, 255),
            (int)RadarColor.Green => new UiColor(0, 128, 64, 255),
            // retail: gmRadarUI::GetBlipColor knows 1 to 10 only, so ACE's BrightGreen (0x10) draws white.
            10 => FellowBlipColor,
            (int)RadarColor.Yellow => new UiColor(255, 255, 128, 255),
            (int)RadarColor.Cyan => new UiColor(0, 255, 255, 255),
            _ => UiColor.White
        };

        private static readonly UiColor FellowBlipColor = new(0, 255, 0, 255);

        private static (UiColor Color, RadarBlipShape Shape) ResolveRadarBlipVisual(KnownObject obj, HudSocialState social, bool selfIsPk, bool selfIsPkLite, uint playerMonarchId = 0u)
        {
            var flags = obj.Weenie.ObjectFlags;
            var isFellow = social.InFellowship && social.Fellows.Exists(f => f.CharacterId == obj.Id);
            var isFellowLeader = isFellow && social.FellowshipLeaderId == obj.Id;
            var isAllegiance = (playerMonarchId != 0 && obj.Weenie.MonarchId == playerMonarchId)
                || (social.HasAllegiance
                    && ((social.Monarch.HasValue && social.Monarch.Value.CharacterId == obj.Id)
                        || (social.Patron.HasValue && social.Patron.Value.CharacterId == obj.Id)
                        || social.Vassals.Exists(v => v.CharacterId == obj.Id)));
            var mutualPk = (selfIsPk && (flags & ObjectDescriptionFlag.PlayerKiller) != 0)
                || (selfIsPkLite && (flags & ObjectDescriptionFlag.PkLiteStatus) != 0);

            // retail: gmRadarUI::GetBlipColor
            UiColor color;
            if ((flags & ObjectDescriptionFlag.UiHidden) != 0)
                color = UiColor.White;
            else if (obj.Weenie.RadarColor is RadarColor explicitColor && explicitColor != RadarColor.Default)
                color = RadarColorToUi(explicitColor);
            else if ((flags & ObjectDescriptionFlag.Portal) != 0)
                color = RadarColorToUi(RadarColor.Purple);
            else if ((flags & ObjectDescriptionFlag.Vendor) != 0)
                color = RadarColorToUi(RadarColor.Yellow);
            else if ((flags & ObjectDescriptionFlag.Player) == 0)
                color = (obj.Weenie.Type & ItemType.Creature) != 0 && (flags & ObjectDescriptionFlag.Attackable) != 0
                    ? RadarColorToUi(RadarColor.Gold)
                    : UiColor.White;
            else if (isFellow)
                color = FellowBlipColor;
            else if ((flags & ObjectDescriptionFlag.Admin) != 0 && (flags & ObjectDescriptionFlag.HiddenAdmin) == 0)
                color = RadarColorToUi(RadarColor.Cyan);
            else if ((flags & ObjectDescriptionFlag.PlayerKiller) != 0)
                color = RadarColorToUi(RadarColor.Red);
            else if ((flags & ObjectDescriptionFlag.PkLiteStatus) != 0)
                color = RadarColorToUi(RadarColor.Pink);
            else if ((flags & ObjectDescriptionFlag.FreePkStatus) != 0)
                color = RadarColorToUi(RadarColor.Gold);
            else
                color = UiColor.White;

            RadarBlipShape shape;
            if (isFellowLeader)
                shape = RadarBlipShape.Triangle;
            else if (isFellow)
                shape = RadarBlipShape.InvertedTriangle;
            else if (isAllegiance)
                shape = RadarBlipShape.Hollow;
            else if (mutualPk)
                shape = RadarBlipShape.X;
            else
                shape = RadarBlipShape.Cross;

            return (color, shape);
        }
    }
}
