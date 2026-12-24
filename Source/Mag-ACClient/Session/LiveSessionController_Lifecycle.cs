using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Logging;

using ACE.Common.Logging;
using ACE.DatLoader;
using ACE.Entity;
using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Client;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.GameMessages;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Assets;
using Mag_ACClient.Core;
using Mag_ACClient.Core.Movement;
using Mag_ACClient.Core.Networking;
using Mag_ACClient.Mods;
using Mag_ACClient.Physics;
using Mag_ACClient.Render;
using Mag_ACClient.UI;

namespace Mag_ACClient
{
    // The session around the world: login, character selection and creation, entering and leaving, and what is reset in between.
    public sealed partial class LiveSessionController
    {

        private void BeginLogoff(GameWindowContext ctx)
        {
            if (ctx == null || phase != Phase.InWorld || client == null || logoffTask != null)
                return;

            // Retail gmGamePlayUI.c:361-380 blocks logoff while airborne (transient_state & CONTACT_TS == 0) with transient notice (channel 0x1A).
            if (playerBodyInitialized && !playerBody.InContact)
            {
                hud?.AddChatMessage("Cannot log off while in mid-air.", null, (ChatMessageType)ChatManager.TransientNoticeChannel);
                return;
            }

            phase = Phase.LoggingOff;
            client.Motion.StopAll();
            logoffFadeStarted = false;
            var isPk = IsPlayerCurrentlyPk() || IsPlayerCurrentlyPkLite();
            // Retail CPlayerSystem::RequestLogOff waits 3 s (+20 s if PK) so the server's logout animation plays before WorldFadeOut.
            logoffFadeStartAt = ctx.ElapsedSeconds + 3.0 + (isPk ? 20.0 : 0.0);
            hud?.Chat.StopLogging();
            hud?.AddChatMessage("Logging off...", ChatManager.GetChannelColor(ChatMessageType.Broadcast), ChatMessageType.Broadcast);
            logoffTask = client.LeaveWorldAsync(shutdownCts.Token);
        }

        private void UpdateLoggingOff(double dt, GameWindowContext ctx)
        {
            if (client != null)
            {
                hud?.Update(dt);
                DrainInboundMessages(ctx);
                if (phase != Phase.LoggingOff)
                    return;

                client.Motion.Tick();
                var interpAlpha = client.Motion.CopySnapshots(physicsSnapshots);
                var allObjects = client.Objects.ToArray();
                if (allObjects.Length > 0)
                {
                    SyncBridge(allObjects, interpAlpha);
                    ctx.SyncAnimatedObjects(bridge.CopyRootObjects(rootObjectsScratch));
                }
            }

            var logoffDue = !logoffFadeStarted && ctx.ElapsedSeconds >= logoffFadeStartAt;
            StepPortalTransition(ctx, dt, worldLoadingOrTeleporting: logoffFadeStarted || logoffDue, logOffDue: logoffDue);
            if (logoffTask == null || !logoffTask.IsCompleted)
                return;

            var task = logoffTask;
            logoffTask = null;
            TeardownWorldState(ctx);
            DrainPregameMessages(ctx);
            if (phase == Phase.Disconnected)
                return;

            if (task.IsFaulted || task.IsCanceled)
            {
                var rejected = task.Exception?.Flatten().InnerExceptions.FirstOrDefault() as LoginRejectedException;
                if (rejected?.ErrorCode is uint code && !IsFatalCharacterError((CharacterError)code) && client.Session.Characters is GameMessageCharacterList kept)
                    ReturnToCharacterSelect(ctx, kept, FormatLoginRejection("Logoff failed", task.Exception));
                else if (rejected != null)
                    ShowDisconnected(ctx, FormatLoginRejection("Logoff failed", task.Exception));
                else
                    ShowConnectionLost(ctx);
                return;
            }

            EnterCharacterSelect(ctx, task.Result, allowAutoEnter: false);
        }

        private void TeardownWorldState(GameWindowContext ctx)
        {
            client?.Motion.HandleLogOff();
            ctx.SetPortalTransition(false, null, 0f);
            ctx.ResetWorld();
            bridge.Clear();
            pendingEffects.Clear();
            pendingBarrierHits.Clear();
            ResetCharacterState(ctx);
            if (hud != null)
            {
                ModRuntimeBridge.NotifyLogoff();
                ModRuntimeBridge.BindSession(null, null, null, null, null, null);
                CloseHud();
            }
        }

        private void CloseHud()
        {
            if (hud != null)
            {
                WritePreferences();
                if (hud.Journal.Dirty)
                    hud.Journal.SaveToFile();
            }
            hud = null;
        }

        // Everything kept about one character's time in the world, so that none of it reaches the next one.
        private void ResetCharacterState(GameWindowContext ctx)
        {
            teleportAnim.Reset();
            latestAnnouncement = string.Empty;
            entryPortalCompleted = false;
            logoffFadeStarted = false;
            logoffFadeStartAt = 0.0;
            inPortalSpace = false;
            portalWorldWaitSeconds = 0.0;
            maxPortalWorldWaitSeconds = 0.0;
            earlyStreamStarted = false;
            earlySkySynced = false;
            portalFrameTimesMs.Clear();
            physicsSnapshots.Clear();
            openedCorpses.Clear();
            ResetHostInputTracking();
            autoRunActive = false;
            appraisalTask = null;
            appraisalTargetId = 0;
            playerBodyInitialized = false;
            attachedPlayerVisual = null;
            selectedTargetId = 0;
            previousSelectedTargetId = 0;
            lastQueriedHealthTargetId = 0;
            lastQueriedManaTargetId = 0;
            lastSelectionRangeCheck = 0.0;
            openGroundContainerId = 0;
            activeGroundContainerId = 0;
            groundContainerPacks.Clear();
            lastTradeVersion = -1;
            lastTradeAcceptanceClearedVersion = client?.Trade.AcceptanceClearedVersion ?? 0;
            pendingTradeAddItemId = 0;
            pendingTradePartnerId = 0;
            pendingVendorSellVendorId = 0;
            pendingVendorSellItemId = 0;
            pendingSplitStagings.Clear();
            inventorySyncDirty = false;
            lastAttackerName = null;
            lastAttackerId = 0;
            lastAttackerTime = -100.0;
            vitaeInitialized = false;
            ownedComponentWcids.Clear();
            lastSyncedCombatMode = CombatMode.NonCombat;
            while (pendingFeedback.TryDequeue(out _))
                ;
            pendingFailures.Clear();
            lastCharacterVersion = -1;
            lastVitalsCharVersion = -1;
            lastSyncedObjectCount = -1;
            lastSocialVersion = -1;
            lastSocialCharacterVersion = -1;
            lastSocialTargetId = 0;
            lastContractCharacterVersion = -1;
            lastSalvageResultVersion = client?.Character.SalvageResultVersion ?? 0;
            lastHouseProfileVersion = client?.Character.HouseProfileVersion ?? 0;
            houseTransactionPending = false;
            lastBarberVersion = client?.Character.BarberVersion ?? 0;
            lastAllegianceRefreshVersion = client?.Character.AllegianceRefreshVersion ?? 0;
            lastEncumbranceTier = -1;
            wasInFellowship = false;
            knownFellowNames.Clear();
            lastContractSyncTime = -10.0;
            lastPingRequestTime = -1.0;
            measuredPingRttMs = null;
            lastMapSyncTime = -10.0;
            lastPushedStance = MotionStance.NonCombat;
            lastPushedStamina = -1;
            ctx?.StopAmbientAudio();
            lastEnchantSyncTime = -10.0;
            lastServerPacketTime = 0.0;
            lastTransportDatagramsReceived = 0;
            linkSamples.Clear();
            nextLinkSampleTime = 0.0;
            lastSkyDayGroup = -1;
            lastSkyPhase = -1f;
            lastPersistentAtDay = false;
            lastWeatherEnabled = true;
            lastDistanceFogDisabled = false;
            teleportOccurredPending = false;
            wasSessionTeleporting = false;
            localDayOverride = null;
        }

        private void BeginEnterWorld(GameWindowContext ctx, CharacterSlotInfo slot)
        {
            if (phase != Phase.CharacterSelect || client == null)
                return;

            phase = Phase.EnteringWorld;
            lastSelectedCharacterId = slot.CharacterId;
            ResetCharacterState(ctx);
            CloseHud();
            enteringCharacterName = slot.Name;
            enterSwitchedToPortal = false;
            pregame?.ShowWait(PregameController.GetRetailString(PregameController.StrEnteringWorld, "Entering World"));

            if (options.Verbose)
                Console.WriteLine($"Entering world as '{slot.Name}' (0x{slot.CharacterId:X8})...");

            enterTask = client.EnterWorldAsync(slot.CharacterId, shutdownCts.Token);
        }

        private void UpdateEnteringWorld(double dt, GameWindowContext ctx)
        {
            if (!enterSwitchedToPortal && client != null && (client.Session.HasSentEnterWorld || client.Objects.Player != null
                || client.Session.IsTeleporting || client.Session.State == ClientSessionState.InWorld))
            {
                enterSwitchedToPortal = true;
                ctx.SetCharacterPreview(default);
                hud = CreateHudController(enteringCharacterName ?? "Character");
                hud.PreferencesDirectory = !string.IsNullOrWhiteSpace(options.PreferencesPath)
                    ? System.IO.Path.GetDirectoryName(options.PreferencesPath)
                    : null;
                ctx.SetScreen(hud, renderWorld: true, activeHud: hud);
                if (preferences != null)
                    hud.ApplyPreferences(preferences);
                StepPortalTransition(ctx, 0.0, worldLoadingOrTeleporting: true);
            }

            if (enterSwitchedToPortal)
            {
                if (client != null)
                {
                    client.Motion.Tick();
                    var interpAlpha = client.Motion.CopySnapshots(physicsSnapshots);
                    var allObjects = client.Objects.ToArray();
                    var hasPhysicsWorld = client.Motion.IsAvailable;

                    if (hasPhysicsWorld && physicsSnapshots.TryGetValue(client.Objects.PlayerId, out var earlySnap))
                    {
                        if (!playerBodyInitialized || earlySnap.TeleportSequence != lastPlayerTeleportSeq)
                        {
                            earlyStreamStarted = true;
                            SnapPlayerBody(ctx, earlySnap.Position, earlySnap.TeleportSequence, earlySnap.ForcePositionSequence, earlySnap.Grounded);
                        }
                    }
                    else if (client.Objects.Player is KnownObject earlyPlayer && earlyPlayer.Position.IsInWorld)
                    {
                        if (!playerBodyInitialized || earlyPlayer.TeleportSequence != lastPlayerTeleportSeq)
                        {
                            earlyStreamStarted = true;
                            SnapPlayerBody(ctx, earlyPlayer.Position, earlyPlayer.TeleportSequence, earlyPlayer.Physics.Sequences.ForcePosition, grounded: true);
                        }
                    }

                    // Sync objects, local player visual, and live sky while still in portal space so nothing pops in after portal exit.
                    if (allObjects.Length > 0)
                    {
                        SyncBridge(allObjects, interpAlpha);
                        if (playerBodyInitialized && bridge.TryGetVisual(client.Objects.PlayerId, out var earlyPlayerVisual) && !ReferenceEquals(earlyPlayerVisual, attachedPlayerVisual))
                        {
                            earlyPlayerVisual.IsLocalPlayer = true;
                            attachedPlayerVisual = earlyPlayerVisual;
                            ctx.SetPlayer(playerBody, earlyPlayerVisual);
                        }
                        ctx.SyncAnimatedObjects(bridge.CopyRootObjects(rootObjectsScratch));
                    }
                    if (playerBodyInitialized && !earlySkySynced)
                    {
                        earlySkySynced = true;
                        SyncLiveSky(ctx, force: true);
                    }
                }
                var entryStillLoading = !entryPortalCompleted
                    && (!(client?.Session.IsReadyForLoginComplete ?? false)
                        || !playerBodyInitialized
                        || (earlyStreamStarted && ctx.HasPendingWorldLoad));
                StepPortalTransition(ctx, dt, worldLoadingOrTeleporting: entryStillLoading);
            }
            else
                pregame?.Update(dt);

            if (enterTask == null || !enterTask.IsCompleted)
                return;

            var task = enterTask;
            enterTask = null;
            if (task.IsFaulted || task.IsCanceled)
            {
                if (enterSwitchedToPortal)
                    TeardownWorldState(ctx);
                DrainPregameMessages(ctx);
                if (phase == Phase.Disconnected)
                    return;

                // retail: CPlayerSystem::UseTime, which gives the server up when the character does not arrive
                if (task.Exception?.Flatten().InnerExceptions.FirstOrDefault() is TimeoutException)
                {
                    ShowConnectionLost(ctx);
                    return;
                }

                var message = FormatLoginRejection("Enter world failed", task.Exception);
                if (client != null && client.Session.State == ClientSessionState.CharacterSelect && client.Session.Characters is GameMessageCharacterList charList)
                {
                    EnterCharacterSelect(ctx, charList, allowAutoEnter: false);
                    pregame?.ShowDialog("Character Error", message);
                    return;
                }
                ShowDisconnected(ctx, message);
                return;
            }

            phase = Phase.InWorld;
            inWorldSeconds = 0.0;
            screenshotRequested = false;
            burstRequested = false;

            var charName = client.Character.GetString(PropertyString.Name) ?? client.Objects.Player?.Name ?? enteringCharacterName ?? "Character";
            if (hud == null)
            {
                enterSwitchedToPortal = true;
                hud = CreateHudController(charName);
                ctx.SetScreen(hud, renderWorld: true, activeHud: hud);
                StepPortalTransition(ctx, 0.0, worldLoadingOrTeleporting: true);
            }
            else
                hud.CharacterName = charName;
            ModManager.SetSessionIdentity($"{options.Host}:{options.Port}", options.Account, charName);
            ModRuntimeBridge.BindSession(
                client,
                hud,
                client?.Session.Server?.Name,
                text => hud?.ChatSubmitted?.Invoke(text),
                id => SelectTarget(id, client != null && client.Objects.TryGet(id, out var ko) ? ko : null),
                enabled => client?.Motion.Start(enabled ? MotionCommand.AutoRun : MotionCommand.Ready));
            ModRuntimeBridge.NotifyLoginComplete();

            // retail: CPlayerSystem::InitializePlayer, the map's house icon needs the position before the House tab is opened
            client.QueryHouse();

            hud.Journal.LoadFromFile(BuildJournalFilePath(charName));
            if (preferences != null)
            {
                hud.Options.LoadPreferences(preferences);
                ctx.ApplyPreferences(preferences);
                client.Motion.SetUseMouseTurning(preferences.TurnWithTheMouse);
            }
            TryLoadCharacterScreenLayout(ctx);

            DrainInboundMessages(ctx);
            if (phase != Phase.InWorld)
                return;
            client.Motion.Tick();
            client.Motion.CopySnapshots(physicsSnapshots);

            if (physicsSnapshots.TryGetValue(client.Objects.PlayerId, out var playerSnap))
            {
                if (!playerBodyInitialized || playerSnap.TeleportSequence != lastPlayerTeleportSeq)
                    SnapPlayerBody(ctx, playerSnap.Position, playerSnap.TeleportSequence, playerSnap.ForcePositionSequence, playerSnap.Grounded);
            }
            else if (client.Objects.Player is KnownObject player && player.Position.IsInWorld)
            {
                if (!playerBodyInitialized || player.TeleportSequence != lastPlayerTeleportSeq)
                    SnapPlayerBody(ctx, player.Position, player.TeleportSequence, player.Physics.Sequences.ForcePosition, grounded: true);
            }

            SyncLiveSky(ctx, force: true);

            if (options.Verbose)
                Console.WriteLine($"Entered world as '{hud.CharacterName}' at cell 0x{playerBody.CellId:X8}.");
        }

        private void OnClosing()
        {
            WritePreferences();
            shutdownCts.Cancel();

            // retail: gmEpilogueUI closes the connection at once, with no log off request to wait for
            var old = client;
            client = null;
            if (old != null)
            {
                try
                {
                    // retail: CPlayerSystem::LogOffCharacter sends the held options first
                    if (old.Session.State == ClientSessionState.InWorld)
                        old.SaveChangedCharacterOptions();
                    old.Session.Connection.LogOff();
                    old.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(3));
                }
                catch
                {
                    // Ignore transport teardown errors on exit.
                }
            }
        }
    }
}
