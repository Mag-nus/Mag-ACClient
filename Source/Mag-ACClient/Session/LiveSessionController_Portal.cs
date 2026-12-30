using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using ACE.Entity;
using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameMessages;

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
        private Task enterTask;
        private Task<GameMessageCharacterList> logoffTask;

        private string enteringCharacterName;
        private bool enterSwitchedToPortal;

        private readonly List<double> portalFrameTimesMs = new List<double>();
        private readonly TeleportAnim teleportAnim = new TeleportAnim(1);
        private bool inPortalSpace;

        /// <summary>
        /// From portal space until the character has materialised, which to the player is still the same teleport.
        /// </summary>
        public bool IsArriving { get; private set; }
        private bool entryPortalCompleted;
        private bool logoffFadeStarted;
        private double logoffFadeStartAt;
        private double portalWorldWaitSeconds;
        private double maxPortalWorldWaitSeconds;
        private bool earlyStreamStarted;
        private bool earlySkySynced;

        private bool teleportOccurredPending;
        private bool wasSessionTeleporting;

        private void StepPortalTransition(GameWindowContext ctx, double dt, bool worldLoadingOrTeleporting, bool logOffDue = false)
        {
            var inputs = new TeleportInputs
            {
                WorldTeleportInProgress = worldLoadingOrTeleporting,
                TeleportOccurred = teleportOccurredPending,
                LogOffDue = logOffDue,
                GameViewDistance = ctx.GameViewDistance,
                PortalAnimFrame = ctx.PortalAnimFrame
            };
            teleportOccurredPending = false;
            teleportAnim.Update(ctx.ElapsedSeconds, in inputs);

            foreach (var effect in teleportAnim.TakeEffects())
            {
                switch (effect)
                {
                    case TeleportEffect.PlayEnterPortalSound:
                        ctx.PlayPortalEnter();
                        break;
                    case TeleportEffect.ShowPortalMessage:
                        // retail: gmSmartBoxUI::UseTime sends it on channel 0x1A at every roll of the tunnel's camera, so it stays up
                        hud?.AddChatMessage("In Portal Space - Please Wait...", null, (ChatMessageType)ChatManager.TransientNoticeChannel);
                        break;
                    case TeleportEffect.StartPortalAnimation:
                        ctx.StartPortalTunnelAnimation();
                        break;
                    case TeleportEffect.ClearPortalAnimation:
                        ctx.ClearPortalTunnelAnimation();
                        break;
                    case TeleportEffect.PlayExitPortalSound:
                        ctx.PlayPortalExit();
                        break;
                    case TeleportEffect.SetLogOffStarted:
                        logoffFadeStarted = true;
                        break;
                    case TeleportEffect.SendLoginComplete:
                        if (phase == Phase.EnteringWorld)
                            entryPortalCompleted = true;
                        client?.Session.NotifyPortalAnimationComplete();
                        break;
                }
            }

            var wasPortalVisible = inPortalSpace;
            inPortalSpace = teleportAnim.PortalSpaceVisible;
            IsArriving |= inPortalSpace;
            if (inPortalSpace != wasPortalVisible)
            {
                ModRuntimeBridge.NotifyPortalModeChanged(inPortalSpace);
            }
            if (options.Verbose)
            {
                if (inPortalSpace && dt > 0.0)
                    portalFrameTimesMs.Add(dt * 1000.0);
                else if (wasPortalVisible && !inPortalSpace && portalFrameTimesMs.Count > 0)
                {
                    portalFrameTimesMs.Sort();
                    var avg = 0.0;
                    for (var i = 0; i < portalFrameTimesMs.Count; i++)
                        avg += portalFrameTimesMs[i];
                    avg /= portalFrameTimesMs.Count;
                    var p95 = portalFrameTimesMs[(int)((portalFrameTimesMs.Count - 1) * 0.95)];
                    var max = portalFrameTimesMs[portalFrameTimesMs.Count - 1];
                    Console.WriteLine($"[portal-load] {portalFrameTimesMs.Count} frames: avg {avg:F1} ms, p95 {p95:F1} ms, max {max:F1} ms (worldWait {maxPortalWorldWaitSeconds:F2}s)");
                    portalFrameTimesMs.Clear();
                    maxPortalWorldWaitSeconds = 0.0;
                }
            }

            ctx.SetPortalTransition(teleportAnim.PortalSpaceVisible, teleportAnim.ViewDistanceOverride, (float)teleportAnim.RotationAngleDegrees);
        }

        private void SnapPlayerBody(GameWindowContext ctx, WorldPosition pos, ushort teleportSeq, ushort forceSeq, bool grounded)
        {
            playerBodyInitialized = true;
            lastPlayerTeleportSeq = teleportSeq;
            lastPlayerForceSeq = forceSeq;
            playerBody.Teleport(pos.Cell, pos.Frame.Origin, pos.Frame.Orientation, grounded);
            ctx.StreamWorldAround(playerBody.CellId, playerBody.WorldOrigin);
            bridge.TryGetVisual(client.Objects.PlayerId, out var visual);
            if (visual != null)
                visual.IsLocalPlayer = true;
            attachedPlayerVisual = visual;
            ctx.SetPlayer(playerBody, visual);
            ctx.ResetPlayerMovementAndCamera(playerBody);
        }

        private void ApplyForcedPlayerPosition(GameWindowContext ctx, WorldPosition pos, ushort forceSeq, bool grounded)
        {
            var prevWorld = playerBody.WorldOrigin;
            var wasIndoor = DatWorldCollision.IsIndoor(playerBody.CellId);
            lastPlayerForceSeq = forceSeq;
            playerBody.SyncFromWorld(pos.Cell, pos.Frame.Origin, pos.Frame.Orientation, grounded);
            ctx.SyncPlayerPosition(playerBody);
            ctx.StreamWorldAround(playerBody.CellId, playerBody.WorldOrigin);
            ctx.ReseedCameraIfFar(playerBody, prevWorld, wasIndoor || DatWorldCollision.IsIndoor(pos.Cell));
        }

        private void BeginLogoff(GameWindowContext ctx, bool inAirToo = false)
        {
            if (ctx == null || phase != Phase.InWorld || client == null || logoffTask != null)
                return;

            // Retail gmGamePlayUI.c:361-380 blocks logoff while airborne (transient_state & CONTACT_TS == 0) with transient notice (channel 0x1A).
            if (!inAirToo && playerBodyInitialized && !client.Motion.IsInContact)
            {
                hud?.AddChatMessage("Cannot log off while in mid-air.", null, (ChatMessageType)ChatManager.TransientNoticeChannel);
                return;
            }

            phase = Phase.LoggingOff;
            // retail: CPlayerSystem::RequestLogOff disables the interpreter, which tells the server once that the character stops
            client.Motion.HandleLogOff();
            ResetHostInputTracking();
            hadHostFocus = false;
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
                // retail: gmGamePlayUI::RecvNotice_PlayerDescReceived, the saved layout is in place when the portal tunnel shows
                RestoreWindowPlaces(ctx, atLogin: true);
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
                // retail handles the server's messages in the portal tunnel, so the welcome lines show there.
                // Not before the player is here: until then a rejection belongs to the code that reads the entry's outcome.
                if (client?.Objects.Player != null)
                {
                    DrainInboundMessages(ctx);
                    if (phase != Phase.EnteringWorld)
                        return;
                }

                var entryStillLoading = !entryPortalCompleted
                    && (!(client?.Session.IsReadyForLoginComplete ?? false)
                        || !playerBodyInitialized
                        || (earlyStreamStarted && AwaitsWorld(ctx)));
                StepPortalTransition(ctx, dt, worldLoadingOrTeleporting: entryStillLoading);
                UpdateDownloadBar(ctx);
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
                    pregame?.ShowDialog(message);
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
            client.Housing.Query();

            hud.Journal.LoadFromFile(BuildJournalFilePath(charName));
            if (preferences != null)
            {
                hud.Options.LoadPreferences(preferences);
                ctx.ApplyPreferences(preferences);
                client.Motion.SetUseMouseTurning(preferences.TurnWithTheMouse);
            }
            hud.LoadStoredChatOptions(client.Character);
            RestoreWindowPlaces(ctx, atLogin: true);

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
    }
}
