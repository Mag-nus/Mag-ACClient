using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Collections.Generic;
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
    /// <summary>
    /// Orchestrates a live graphical session against an Asheron's Call server:
    /// Login -> Character Select -> Enter World -> live 3D streaming, physics/movement sync, entity interpolation, HUD, audio, and clean logoff.
    /// </summary>
    public sealed partial class LiveSessionController
    {
        private const uint PortalSpaceWaveId = 0x0A000316u;
        private const float PortalSpaceWaveVolume = 0.3f;
        private const double LoginTimeoutSeconds = 60.0;

        private static readonly ILogger log = LogManager.GetLogger(typeof(LiveSessionController));

        private enum Phase
        {
            Connecting,
            Intro,
            CharacterSelect,
            CharacterCreate,
            EnteringWorld,
            InWorld,
            LoggingOff,
            Disconnected
        }

        private readonly LiveSessionOptions options;
        private readonly CancellationTokenSource shutdownCts = new CancellationTokenSource();
        private readonly KnownObjectBridge bridge = new KnownObjectBridge();
        private readonly PhysicsBody playerBody = new PhysicsBody();
        private readonly Dictionary<uint, WorldObjectSnapshot> physicsSnapshots = new Dictionary<uint, WorldObjectSnapshot>();

        private GameClient client;
        private Phase phase = Phase.Connecting;
        private PregameController pregame;
        private CharGenController charGen;
        private HudController hud;
        private ClientPreferencesStore preferences;

        private Task<GameMessageCharacterList> loginTask;
        private GameMessageCharacterList? pendingIntroCharacterList;
        private Task<CharacterIdentity> createTask;
        private Task enterTask;
        private Task<GameMessageCharacterList> logoffTask;
        private Task<GameMessageCharacterList> deleteTask;
        private Task<GameEventIdentifyObjectResponse> appraisalTask;
        private uint appraisalTargetId;
        private string latestAnnouncement = string.Empty;
        private uint lastSelectedCharacterId;
        private string lastPregamePopupString;
        private double lastLoginProgressSeconds;
        private uint drainedOpcode;
        private ClientPhysics clientPhysics;
        private uint lastHoveredWorldObjectId;
        private string enteringCharacterName;
        private bool enterSwitchedToPortal;

        private bool playerBodyInitialized;
        private ushort lastPlayerTeleportSeq;
        private ushort lastPlayerForceSeq;
        private HostPlayerInput lastHostInput;
        private bool hadHostFocus = true;
        private bool jumpCancelledWhileHeld;
        private bool autoRunActive;
        private AnimatedObject attachedPlayerVisual;
        private uint selectedTargetId;
        private uint previousSelectedTargetId;
        private uint lastQueriedHealthTargetId;
        private uint lastQueriedManaTargetId;
        private uint openGroundContainerId;
        private uint activeGroundContainerId;
        private readonly HashSet<uint> groundContainerPacks = new HashSet<uint>();
        private long lastTradeVersion = -1;
        private long lastTradeAcceptanceClearedVersion;
        private enum PendingSplitTarget
        {
            VendorSell,
            SecureTrade,
            Slumlord
        }

        private readonly record struct PendingSplitStaging(
            PendingSplitTarget Target,
            uint SourceObjectId,
            uint WeenieClassId,
            int SplitAmount,
            HashSet<uint> ExistingIds,
            double CreatedTime);

        private uint pendingTradeAddItemId;
        private uint pendingTradePartnerId;
        private uint pendingVendorSellVendorId;
        private uint pendingVendorSellItemId;
        private readonly List<PendingSplitStaging> pendingSplitStagings = new List<PendingSplitStaging>();
        private bool inventorySyncDirty;
        private string lastAttackerName;
        private uint lastAttackerId;
        private double lastAttackerTime = -100.0;
        private bool vitaeInitialized;
        private readonly HashSet<uint> ownedComponentWcids = new HashSet<uint>();
        private CombatMode lastSyncedCombatMode = CombatMode.NonCombat;
        private readonly ConcurrentQueue<(string Text, UiColor Color, bool Notice, bool Chat)> pendingFeedback = new ConcurrentQueue<(string, UiColor, bool, bool)>();
        private double lastSelectionRangeCheck;
        private readonly HashSet<uint> openedCorpses = new HashSet<uint>();
        private readonly List<RadarBlip> radarBlipsScratch = new List<RadarBlip>();
        private readonly List<AnimatedObject> rootObjectsScratch = new List<AnimatedObject>();
        private long lastVitalsCharVersion = -1;
        private HudVitals cachedVitals = new HudVitals(0, 1, 0, 1, 0, 1);
        private int lastSyncedObjectCount = -1;
        private readonly List<double> portalFrameTimesMs = new List<double>();
        private readonly TeleportAnim teleportAnim = new TeleportAnim(1);
        private bool inPortalSpace;
        private bool entryPortalCompleted;
        private bool logoffFadeStarted;
        private double logoffFadeStartAt;
        private double portalAudioTimer;
        private int portalHumVoiceHandle = -1;
        private double portalWorldWaitSeconds;
        private double maxPortalWorldWaitSeconds;
        private bool earlyStreamStarted;
        private bool earlySkySynced;
        private GameWindowContext currentContext;
        private long lastCharacterVersion = -1;
        private long lastSocialVersion = -1;
        private long lastSocialCharacterVersion = -1;
        private uint lastSocialTargetId;
        private long lastContractCharacterVersion = -1;
        private long lastSalvageResultVersion;
        private long lastHouseProfileVersion;
        private bool houseTransactionPending;
        private long lastBarberVersion;
        private long lastAllegianceRefreshVersion;
        private int lastEncumbranceTier = -1;
        private bool wasInFellowship;
        private readonly Dictionary<uint, string> knownFellowNames = new Dictionary<uint, string>();
        private double lastContractSyncTime = -10.0;
        private double lastPingRequestTime = -1.0;
        private float? measuredPingRttMs;
        private double lastMapSyncTime = -10.0;
        private MotionStance lastPushedStance = MotionStance.NonCombat;
        private int lastPushedStamina = -1;
        private double lastEnchantSyncTime = -10.0;
        private double lastServerPacketTime;
        private long lastTransportDatagramsReceived;
        private int lastSkyDayGroup = -1;
        private float lastSkyPhase = -1f;
        private bool lastPersistentAtDay;
        private bool lastWeatherEnabled = true;
        private bool lastDistanceFogDisabled;
        private bool teleportOccurredPending;
        private bool wasSessionTeleporting;
        private bool? localDayOverride;
        private double inWorldSeconds;
        private double lastFrameDt = 1.0 / 60.0;
        private bool screenshotRequested;
        private bool burstRequested;
        private bool closeAfterScreenshotFrame;

        public string CurrentPhaseName => phase.ToString();

        public ClientConnectionStatistics? GetNetworkStatistics() =>
            client?.Session.Connection.GetStatistics();

        public LiveSessionController(LiveSessionOptions options)
        {
            this.options = options ?? throw new ArgumentNullException(nameof(options));
        }

        public void Attach(GameWindowOptions viewerOptions)
        {
            viewerOptions.SkipWorldRender = true;
            viewerOptions.EnableDynamicStreaming = true;
            viewerOptions.OnHostLoad = OnLoad;
            viewerOptions.OnHostUpdate = OnUpdate;
            viewerOptions.OnHostClosing = OnClosing;
            viewerOptions.OnHostPlayerInput = OnHostPlayerInput;
            viewerOptions.OnQueryJumpState = () => client != null && client.Motion.IsAvailable
                ? (client.Motion.IsJumpPending, client.Motion.JumpChargeSeconds)
                : (false, 1.0);
            viewerOptions.OnViewerSweep = OnViewerSweep;
            viewerOptions.OnLocalViewerSweep = OnLocalViewerSweep;
            viewerOptions.OnWorldClick = OnWorldClick;
            viewerOptions.OnWorldHover = OnWorldHover;
            viewerOptions.OnWorldDragStart = OnWorldDragStart;
            viewerOptions.OnSelectionKey = OnSelectionKey;
            viewerOptions.OnExamineSelected = () => RequestExamine(selectedTargetId);
            viewerOptions.OnUseSelected = () => RequestUse(selectedTargetId);
            viewerOptions.OnPickupSelected = () => RequestPickup(selectedTargetId);
            viewerOptions.OnItemKey = OnItemKey;
            viewerOptions.OnCombatToggle = ToggleCombatMode;
            viewerOptions.OnInterruptAction = InterruptAction;
            viewerOptions.OnClearSelection = TryClearSelectedTarget;
            viewerOptions.OnSelectLastAttacker = SelectLastAttacker;
            viewerOptions.OnSelectSelf = SelectSelf;
            viewerOptions.OnSelectFellow = SelectFellow;
            viewerOptions.OnBoundEmote = PerformBoundEmote;
            viewerOptions.OnAttackKey = OnAttackKey;
            viewerOptions.OnLogoffRequested = () => BeginLogoff(currentContext);
            ModManager.AttachWindowHooks(viewerOptions);
        }

        private void OnLoad(GameWindowContext ctx)
        {
            currentContext = ctx;
            ModRuntimeBridge.BindWindowContext(ctx);
            ModRuntimeBridge.BindSessionLifecycleActions(
                logoff: () => BeginLogoff(currentContext),
                enterWorld: charId =>
                {
                    if (phase != Phase.CharacterSelect || pregame == null)
                        return;
                    var chars = pregame.SortedCharacters;
                    for (var i = 0; i < chars.Count; i++)
                        if (chars[i].CharacterId == charId)
                        {
                            BeginEnterWorld(currentContext, chars[i]);
                            return;
                        }
                },
                closeContainer: containerId =>
                {
                    if (containerId != 0 && containerId == openGroundContainerId)
                    {
                        ForgetGroundContainer();
                        hud?.CloseGroundContainer(notify: true);
                    }
                    else if (containerId != 0)
                        client?.Inventory.CloseGroundContainer(containerId);
                });
            preferences = ClientPreferencesStore.LoadOrDefault(options.PreferencesPath);
            ctx.ApplyPreferences(preferences);
            ModManager.SetSessionIdentity($"{options.Host}:{options.Port}", options.Account, null);
            StartConnection(ctx);
        }

        private void OnUpdate(double dt, GameWindowContext ctx)
        {
            if (closeAfterScreenshotFrame)
            {
                closeAfterScreenshotFrame = false;
                ctx.Close();
                return;
            }

            lastFrameDt = Math.Clamp(dt, 0.0, 0.1);
            switch (phase)
            {
                case Phase.Connecting:
                    UpdateConnecting(dt, ctx);
                    break;
                case Phase.Intro:
                    pregame?.Update(dt);
                    break;
                case Phase.CharacterSelect:
                    UpdateCharacterSelect(dt, ctx);
                    break;
                case Phase.CharacterCreate:
                    UpdateCharacterCreate(ctx);
                    break;
                case Phase.EnteringWorld:
                    UpdateEnteringWorld(dt, ctx);
                    break;
                case Phase.InWorld:
                    UpdateInWorld(dt, ctx);
                    break;
                case Phase.LoggingOff:
                    UpdateLoggingOff(dt, ctx);
                    break;
                case Phase.Disconnected:
                    pregame?.Update(dt);
                    break;
            }

            var modPhase = GetModClientPhase();
            ModManager.UiHost.UiLocked = hud?.LockUi ?? false;
            if ((phase == Phase.CharacterSelect || (phase == Phase.EnteringWorld && !enterSwitchedToPortal)) && pregame != null)
            {
                var anchor = pregame.GetModsButtonBounds();
                ModManager.UiHost.ShowPregameModsButton = anchor.HasValue;
                ModManager.UiHost.PregameModsButtonRect = anchor;
                ModManager.UiHost.PregameModsButtonInteractive = !pregame.HasActiveModal;
                ModManager.UiHost.PregameButtonFontId = pregame.ModsButtonFontId;
                ModManager.UiHost.PregameButtonTextColor = pregame.ModsButtonTextColor;
            }
            else
            {
                ModManager.UiHost.ShowPregameModsButton = false;
                ModManager.UiHost.PregameModsButtonRect = null;
            }

            ModManager.MarkFirstFrameRendered();
            ModManager.DispatchFrameUpdate(dt, modPhase, ctx, hud, client);

            options.Automation?.Update(ctx);
            options.LiveBridge?.Update(ctx);
        }

        private ClientPhase GetModClientPhase() => phase switch
        {
            Phase.EnteringWorld => enterSwitchedToPortal ? ClientPhase.EnteringWorld : ClientPhase.Pregame,
            Phase.InWorld => ClientPhase.InWorld,
            Phase.LoggingOff => ClientPhase.LoggingOut,
            _ => ClientPhase.Pregame
        };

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
                        portalAudioTimer = 0.0;
                        ClearSelection();
                        client?.Combat.CancelAttack();
                        hud?.CancelUseTargetMode();
                        hud?.CancelItemDrag();
                        // Retail gmSmartBoxUI.c:803 sends "In Portal Space - Please Wait..." on channel 0x1A (top-center transient notice).
                        hud?.AddChatMessage("In Portal Space - Please Wait...", null, (ChatMessageType)ChatManager.TransientNoticeChannel);
                        ctx.PlayPortalEnter();
                        if (portalHumVoiceHandle >= 0)
                            ctx.StopAudioVoice(portalHumVoiceHandle);
                        portalHumVoiceHandle = ctx.PlayUiWaveHandle(PortalSpaceWaveId, PortalSpaceWaveVolume);
                        break;
                    case TeleportEffect.StartPortalAnimation:
                        ctx.StartPortalTunnelAnimation();
                        break;
                    case TeleportEffect.ClearPortalAnimation:
                        ctx.ClearPortalTunnelAnimation();
                        break;
                    case TeleportEffect.PlayExitPortalSound:
                        if (portalHumVoiceHandle >= 0)
                        {
                            ctx.StopAudioVoice(portalHumVoiceHandle);
                            portalHumVoiceHandle = -1;
                        }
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

            if (inPortalSpace && dt > 0.0)
            {
                portalAudioTimer += dt;
                // Wave 0x0A000316 is 3.01 s long; replay after completion without overlapping.
                if (portalAudioTimer >= 3.05)
                {
                    portalAudioTimer = 0.0;
                    portalHumVoiceHandle = ctx.PlayUiWaveHandle(PortalSpaceWaveId, PortalSpaceWaveVolume);
                }
            }

            ctx.SetPortalTransition(teleportAnim.PortalSpaceVisible, teleportAnim.ViewDistanceOverride, (float)teleportAnim.RotationAngleDegrees);
        }

        private void UpdateInWorld(double dt, GameWindowContext ctx)
        {
            if (client == null || hud == null)
                return;

            if (client.Session.State == ClientSessionState.CharacterSelect && client.Session.Characters is GameMessageCharacterList returnedList)
            {
                TeardownWorldState(ctx);
                EnterCharacterSelect(ctx, returnedList, allowAutoEnter: false);
                return;
            }

            if (client.Session.State != ClientSessionState.InWorld && client.Session.State != ClientSessionState.EnteringWorld)
            {
                TeardownWorldState(ctx);
                DrainPregameMessages(ctx);
                if (phase != Phase.Disconnected)
                    ShowDisconnected(ctx, "Disconnected from server.");
                return;
            }

            if (!inPortalSpace && teleportAnim.State == TeleportAnimState.Off)
                inWorldSeconds += dt;
            hud.Update(dt);
            DrainInboundMessages(ctx);
            if (phase != Phase.InWorld)
                return;
            PollAppraisalResult();

            if (teleportAnim.State == TeleportAnimState.Tunnel && ctx.HasPendingWorldLoad)
            {
                portalWorldWaitSeconds += dt;
                if (portalWorldWaitSeconds > maxPortalWorldWaitSeconds)
                    maxPortalWorldWaitSeconds = portalWorldWaitSeconds;
            }
            else
                portalWorldWaitSeconds = 0.0;

            var sessionTeleporting = client.Session.IsTeleporting;
            if (sessionTeleporting && !wasSessionTeleporting)
                teleportOccurredPending = true;
            wasSessionTeleporting = sessionTeleporting;

            var waitForWorld = teleportAnim.State == TeleportAnimState.Tunnel && ctx.HasPendingWorldLoad;
            var teleportStillLoading = sessionTeleporting && !client.Session.IsReadyForTeleportComplete;
            var loadingOrTeleporting = teleportStillLoading || !playerBodyInitialized || waitForWorld;
            StepPortalTransition(ctx, dt, loadingOrTeleporting);

            client.Motion.Tick();
            var interpAlpha = client.Motion.CopySnapshots(physicsSnapshots);

            var allObjects = client.Objects.ToArray();
            var player = client.Objects.Player;
            var hasPhysicsWorld = client.Motion.IsAvailable;

            if (hasPhysicsWorld && physicsSnapshots.TryGetValue(client.Objects.PlayerId, out var playerSnap))
            {
                if (!playerBodyInitialized || playerSnap.TeleportSequence != lastPlayerTeleportSeq)
                    SnapPlayerBody(ctx, playerSnap.Position, playerSnap.TeleportSequence, playerSnap.ForcePositionSequence, playerSnap.Grounded);
                else if (playerSnap.ForcePositionSequence != lastPlayerForceSeq)
                    ApplyForcedPlayerPosition(ctx, playerSnap.Position, playerSnap.ForcePositionSequence, playerSnap.Grounded);
                else
                {
                    var (_, interpLocal, interpRot) = KnownObjectBridge.InterpolateCellPose(playerSnap.PreviousPosition, playerSnap.Position, interpAlpha);
                    var dxBlock = ((int)(playerSnap.Position.Cell >> 24) - (int)(playerSnap.ResolvedCellId >> 24)) * TerrainBuilder.BlockLength;
                    var dyBlock = ((int)(playerSnap.Position.Cell >> 16 & 0xFFu) - (int)(playerSnap.ResolvedCellId >> 16 & 0xFFu)) * TerrainBuilder.BlockLength;
                    playerBody.SyncFromWorld(
                        playerSnap.ResolvedCellId,
                        new Vector3(interpLocal.X + dxBlock, interpLocal.Y + dyBlock, interpLocal.Z),
                        interpRot,
                        playerSnap.Grounded,
                        playerSnap.ContactPlaneNormal,
                        playerSnap.Velocity);
                }
            }
            else if (!hasPhysicsWorld && player != null && player.Position.IsInWorld && (!playerBodyInitialized || player.TeleportSequence != lastPlayerTeleportSeq))
                SnapPlayerBody(ctx, player.Position, player.TeleportSequence, player.Physics.Sequences.ForcePosition, grounded: true);

            // A vendor's goods can be selected, though they are not objects of the world.
            if (selectedTargetId != 0 && !client.Objects.TryGet(selectedTargetId, out _) && hud?.Vendor.FindStock(selectedTargetId) == null)
                ClearSelection(willinglyLost: false);

            if (selectedTargetId != 0 && inWorldSeconds - lastSelectionRangeCheck >= 1.0)
            {
                lastSelectionRangeCheck = inWorldSeconds;
                if (client.Objects.TryGet(selectedTargetId, out var selObj)
                    && selObj.Id != client.Objects.PlayerId
                    && selObj.ContainerId == 0
                    && selObj.WielderId != client.Objects.PlayerId
                    && selObj.Position.IsInWorld)
                {
                    var targetPos = ResolveObjectOrigin(selObj);
                    var playerIndoor = DatWorldCollision.IsIndoor(playerBody.CellId);
                    if (!SelectionController.IsWithinSelectionRange(playerBody.WorldOrigin, targetPos, playerIndoor))
                        ClearSelection(willinglyLost: false);
                }
            }

            client.Combat.UpdateAttackRequest();

            bridge.Sync(allObjects, hasPhysicsWorld ? physicsSnapshots : null, interpAlpha);
            if (!hasPhysicsWorld)
                bridge.UpdateInterpolators(dt, client.Objects.PlayerId);

            if (playerBodyInitialized && bridge.TryGetVisual(client.Objects.PlayerId, out var playerVisual) && !ReferenceEquals(playerVisual, attachedPlayerVisual))
            {
                playerVisual.IsLocalPlayer = true;
                attachedPlayerVisual = playerVisual;
                ctx.SetPlayer(playerBody, playerVisual);
            }

            ctx.SyncAnimatedObjects(bridge.CopyRootObjects(rootObjectsScratch));
            SyncLiveSky(ctx, force: false);
            SyncHudState(ctx, allObjects, player, ctx.ElapsedSeconds);
            UpdateTargetIndicator(ctx);
            UpdateLiveCursor(ctx);

            if (!screenshotRequested && options.ScreenshotAfterSeconds is double waitSec && !string.IsNullOrEmpty(options.ScreenshotAfterPath) && inWorldSeconds >= waitSec)
            {
                screenshotRequested = true;
                ctx.RequestScreenshot(options.ScreenshotAfterPath);
                if (options.ExitAfterScreenshot)
                    closeAfterScreenshotFrame = true;
            }

            if (!burstRequested && options.BurstAfterSeconds is double burstWait && options.BurstFrameCount > 0 && !string.IsNullOrEmpty(options.BurstOutputDirectory) && inWorldSeconds >= burstWait)
            {
                burstRequested = true;
                ctx.StartCaptureBurst(options.BurstOutputDirectory, options.BurstFrameCount, options.ExitAfterScreenshot);
            }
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

        private (Func<Vector3> Origin, Func<Quaternion> Orientation, Func<uint> CellId, bool Indoor) GetScriptAnchor(uint objectId, KnownObject fallback)
        {
            var fallbackPos = fallback.Position.IsInWorld ? KnownObjectBridge.ToWorldOrigin(fallback.Position) : playerBody.WorldOrigin;
            var fallbackRot = fallback.Position.IsInWorld ? fallback.Position.Frame.Orientation : Quaternion.Identity;
            var fallbackCell = fallback.Position.IsInWorld ? fallback.Position.Cell : playerBody.CellId;
            var indoor = (fallbackCell & 0xFFFF) >= 0x0100;

            return (
                () =>
                {
                    if (objectId == client.Objects.PlayerId && playerBodyInitialized)
                        return playerBody.WorldOrigin;
                    return bridge.TryGetVisual(objectId, out var vis) ? vis.WorldOrigin : fallbackPos;
                },
                () =>
                {
                    if (objectId == client.Objects.PlayerId && playerBodyInitialized)
                        return playerBody.Orientation;
                    return bridge.TryGetVisual(objectId, out var vis) ? vis.WorldOrientation : fallbackRot;
                },
                () =>
                {
                    if (objectId == client.Objects.PlayerId && playerBodyInitialized)
                        return playerBody.CellId;
                    return bridge.TryGetVisual(objectId, out var vis) && vis.CellId != 0 ? vis.CellId : fallbackCell;
                },
                indoor);
        }

        private int lastCoordNsTenths = int.MinValue;
        private int lastCoordEwTenths = int.MinValue;
        private string cachedCoordText = string.Empty;

        private static (string Line, UiColor Color) FormatChatMessage(ChatMessage chat, ChatMessageType chatType)
        {
            if (chat == null)
                return (null, UiColor.White);

            if (chat.Kind == ChatKind.Error)
            {
                if (chat.Error.ErrorWithText != 0)
                {
                    var channelColor = chat.Error.ErrorWithText is WeenieErrorWithString.YouHaveEnteredThe_Channel or WeenieErrorWithString.YouHaveLeftThe_Channel
                        ? ChatManager.GetChannelColor(ChatMessageType.Broadcast)
                        : ChatManager.GetChannelColor(chatType);
                    return (CombatMessageFormatter.FormatWeenieErrorWithString(chat.Error.ErrorWithText, chat.Text), channelColor);
                }
                if (string.IsNullOrEmpty(chat.Text))
                    return (chat.Error.Error != 0 ? CombatMessageFormatter.FormatWeenieError(chat.Error.Error) : null, ChatManager.GetChannelColor(chatType));
            }

            var color = ChatManager.GetChannelColor(chatType);

            var text = chat.Text?.TrimEnd('\r', '\n');
            if (string.IsNullOrEmpty(text))
                return (null, color);

            var formatted = chat.Kind switch
            {
                ChatKind.Speech when !string.IsNullOrEmpty(chat.SenderName) => $"{chat.SenderName} says, \"{text}\"",
                ChatKind.Tell when !string.IsNullOrEmpty(chat.SenderName) => $"{chat.SenderName} tells you, \"{text}\"",
                ChatKind.Emote when !string.IsNullOrEmpty(chat.SenderName) => $"{chat.SenderName} {text}",
                ChatKind.Room when !string.IsNullOrEmpty(chat.SenderName) => $"[{FormatChatRoomLabel(chat.RoomType)}] {chat.SenderName} says, \"{text}\"",
                ChatKind.Room => $"[{FormatChatRoomLabel(chat.RoomType)}] {text}",
                _ => text
            };
            return (formatted, color);
        }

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

            UiColor color;
            if (isFellow)
                color = new UiColor(0, 255, 0, 255);
            else if (obj.Weenie.RadarColor is RadarColor explicitColor && explicitColor != RadarColor.Default)
                color = RadarColorToUi(explicitColor);
            else if ((flags & ObjectDescriptionFlag.Portal) != 0 || obj.Weenie.Type == ItemType.Portal)
                color = RadarColorToUi(RadarColor.Purple);
            else if ((flags & ObjectDescriptionFlag.Vendor) != 0)
                color = RadarColorToUi(RadarColor.Yellow);
            // Retail gmRadarUI::GetBlipColor checks Admin && !HiddenAdmin, then PK (Red) -> PKLite (Pink) -> FreePkStatus (Gold).
            else if ((flags & ObjectDescriptionFlag.Admin) != 0 && (flags & ObjectDescriptionFlag.HiddenAdmin) == 0)
                color = RadarColorToUi(RadarColor.Cyan);
            else if ((flags & ObjectDescriptionFlag.PlayerKiller) != 0)
                color = RadarColorToUi(RadarColor.Red);
            else if ((flags & ObjectDescriptionFlag.PkLiteStatus) != 0)
                color = RadarColorToUi(RadarColor.Pink);
            else if ((flags & ObjectDescriptionFlag.FreePkStatus) != 0)
                color = RadarColorToUi(RadarColor.Gold);
            else if ((obj.Weenie.Type & ItemType.Creature) != 0 && (flags & ObjectDescriptionFlag.Attackable) != 0 && (flags & ObjectDescriptionFlag.Player) == 0)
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
