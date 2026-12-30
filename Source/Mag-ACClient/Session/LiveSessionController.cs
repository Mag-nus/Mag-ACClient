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
        private const double ServerSilenceLimitSeconds = 40.0;
        private const double IdleLogoffSeconds = 1200.0;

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
            Disconnected,
            Epilogue
        }

        private readonly LiveSessionOptions options;
        private readonly CancellationTokenSource shutdownCts = new CancellationTokenSource();
        private readonly KnownObjectBridge bridge = new KnownObjectBridge();
        private readonly PhysicsBody playerBody = new PhysicsBody();
        private readonly Dictionary<uint, WorldObjectSnapshot> physicsSnapshots = new Dictionary<uint, WorldObjectSnapshot>();

        private GameClient client;
        private Phase phase = Phase.Connecting;
        // the interface asked to quit, acted on by the next update so no screen is torn down under its own handler
        private bool quitRequested;
        private PregameController pregame;
        private HudController hud;
        private ClientPreferencesStore preferences;

        private ClientPhysics clientPhysics;
        private uint lastHoveredWorldObjectId;
        private uint flashingObjectId;
        private uint dollSelectionId;
        private uint dollFlashedParts;
        private double dollFlashStart;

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
        // the selection, when it is a fellow who had no object as it was made
        private uint absentFellowId;
        private uint lastQueriedHealthTargetId;
        private uint lastQueriedManaTargetId;
        private uint openGroundContainerId;
        private uint activeGroundContainerId;
        // The container Core had open when the panel last looked.
        private uint seenGroundContainerId;
        private long lastTradeVersion = -1;
        private enum PendingSplitTarget
        {
            VendorSell,
            SecureTrade,
            Slumlord
        }

        private readonly record struct PendingSplitStaging(PendingSplitTarget Target, Task<SplitResult> Split);

        private uint pendingVendorSellVendorId;
        private uint pendingVendorSellItemId;
        private readonly List<PendingSplitStaging> pendingSplitStagings = new List<PendingSplitStaging>();
        private bool inventorySyncDirty;
        private string lastAttackerName;
        private uint lastAttackerId;
        private double lastAttackerTime = -100.0;
        private bool vitaeInitialized;
        private CombatMode lastSyncedCombatMode = CombatMode.NonCombat;
        private readonly ConcurrentQueue<string> pendingFeedback = new ConcurrentQueue<string>();
        private readonly ConcurrentQueue<uint> pendingFailures = new ConcurrentQueue<uint>();
        private uint newSplitStackId;
        private uint newSpellId;
        private readonly ConcurrentQueue<(uint ObjectId, PlayScript Script, float Intensity)> pendingBarrierHits = new ConcurrentQueue<(uint, PlayScript, float)>();
        private double lastSelectionRangeCheck;
        private double lastSpeakTargetCheck;
        private readonly HashSet<uint> openedCorpses = new HashSet<uint>();
        private readonly List<RadarBlip> radarBlipsScratch = new List<RadarBlip>();
        private readonly List<AnimatedObject> rootObjectsScratch = new List<AnimatedObject>();
        private long lastVitalsCharVersion = -1;
        private HudVitals cachedVitals = new HudVitals(0, 1, 0, 1, 0, 1);
        private int lastSyncedObjectCount = -1;
        private GameWindowContext currentContext;
        private long lastCharacterVersion = -1;
        private (IReadOnlyList<uint>, uint) lastTitles;
        private (IReadOnlyList<FriendData>, IReadOnlyList<SquelchedCharacter>, GameEventFellowshipFullUpdate?, GameEventAllegianceUpdate?, int) lastSocialState;
        private long lastSocialCharacterVersion = -1;
        private uint lastSocialTargetId;
        private long lastContractVersion = -1;
        private long lastSalvageResultVersion;
        private long lastHouseProfileVersion;
        private bool houseTransactionPending;
        private long lastBarberVersion;
        private int shownAllegianceUpdates;
        private int lastEncumbranceTier = -1;
        private bool wasInFellowship;
        private readonly Dictionary<uint, string> knownFellowNames = new Dictionary<uint, string>();
        private string fellowshipName = string.Empty;
        private uint fellowshipLeaderId;
        private double lastContractSyncTime = -10.0;
        private double lastPingRequestTime = -1.0;
        private float? measuredPingRttMs;
        private double lastMapSyncTime = -10.0;
        private MotionStance lastPushedStance = MotionStance.NonCombat;
        private int lastPushedStamina = -1;
        private double lastEnchantSyncTime = -10.0;
        private double lastServerPacketTime;
        private long lastTransportDatagramsReceived;
        private readonly Queue<(long Total, long Lost)> linkSamples = new Queue<(long Total, long Lost)>();
        private double nextLinkSampleTime;
        private int lastSkyDayGroup = -1;
        private float lastSkyPhase = -1f;
        private bool lastPersistentAtDay;
        private bool lastWeatherEnabled = true;
        private bool lastDistanceFogDisabled;
        private bool? localDayOverride;
        private double inWorldSeconds;
        private double lastFrameDt = 1.0 / 60.0;
        private bool screenshotRequested;
        private bool burstRequested;
        private bool closeAfterScreenshotFrame;

        public string CurrentPhaseName => phase.ToString();

        public ClientConnectionStatistics? GetNetworkStatistics() =>
            client?.Session.Connection.GetStatistics();

        /// <summary>
        /// Where the character is and what is selected, for the automation bridge: null before the character is in the world.
        /// </summary>
        public object DescribeGame()
        {
            if (!playerBodyInitialized)
                return null;

            client.Objects.TryGet(selectedTargetId, out var selected);
            var origin = playerBody.Origin;
            var turn = playerBody.Orientation;
            return new
            {
                selectedId = $"{selectedTargetId:X8}",
                selectedName = selected?.Name,
                cell = $"{playerBody.CellId:X8}",
                origin = new[] { origin.X, origin.Y, origin.Z },
                orientationWXYZ = new[] { turn.W, turn.X, turn.Y, turn.Z },
                heading = Math.Round(WorldGeometry.GetHeading(BodyPlace.Value), 1)
            };
        }

        public LiveSessionController(LiveSessionOptions options)
        {
            this.options = options ?? throw new ArgumentNullException(nameof(options));
            dataPatch = CreateDatPatchManager(options.DatsFolder);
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
            viewerOptions.OnWorldHoverLeft = ClearWorldHover;
            viewerOptions.OnWorldDragStart = OnWorldDragStart;
            viewerOptions.OnSelectionKey = OnSelectionKey;
            // retail: ClientUISystem::OnAction. The keys do as the toolbar's buttons, and the examine key also closes the examine panel.
            viewerOptions.OnExamineSelected = () =>
            {
                if (hud?.ShowExaminePanel == true)
                    hud.CloseExaminePanel();
                else
                    hud?.ExamineTargetRequested?.Invoke();
            };
            viewerOptions.OnUseSelected = () => hud?.UseSelectedRequested?.Invoke();
            viewerOptions.OnPickupSelected = () => RequestPickup(selectedTargetId);
            viewerOptions.OnItemKey = OnItemKey;
            viewerOptions.OnCombatToggle = ToggleCombatMode;
            viewerOptions.OnInterruptAction = InterruptAction;
            viewerOptions.OnClearSelection = TryClearSelectedTarget;
            viewerOptions.OnSelectLastAttacker = SelectLastAttacker;
            viewerOptions.OnSelectSelf = SelectSelf;
            viewerOptions.OnSelectFellow = SelectFellow;
            viewerOptions.OnEmoteKey = PerformEmoteKey;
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
                    if (containerId == 0 || containerId != client?.Container.OpenId)
                        return;

                    // Closing the panel closes the container.
                    if (containerId == openGroundContainerId && hud != null)
                        hud.CloseGroundContainer(notify: true);
                    else
                        WatchUseTask(client.Container.CloseAsync(shutdownCts.Token));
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

            if (quitRequested)
            {
                quitRequested = false;
                ShowEpilogue(ctx);
            }

            lastFrameDt = Math.Clamp(dt, 0.0, 0.1);
            if (phase is Phase.CharacterSelect or Phase.CharacterCreate or Phase.EnteringWorld or Phase.InWorld or Phase.LoggingOff && IsServerSilent(ctx))
                ShowConnectionLost(ctx);

            // retail: CPlayerSystem::UseTime
            if (subscriptionEndSeconds is double end && ctx.ElapsedSeconds >= end)
                ShowDisconnected(ctx, FormatCharacterError(CharacterError.SubscriptionExpired));

            // before any phase that makes visuals, entering the world included
            bridge.VisualMade ??= ctx.WireObjectAudio;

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
                case Phase.Epilogue:
                    pregame?.Update(dt);
                    break;
            }

            var modPhase = GetModClientPhase();
            ModManager.UiHost.UiLocked = hud?.LockUi ?? false;
            if (hud != null)
            {
                ModManager.UiHost.TooltipDelay = hud.DefaultTooltipDelay;
                ModManager.UiHost.ShowTooltips = hud.ShowTooltips;
                if (hud.IndicatorsBounds is { } lamps)
                    ModManager.UiHost.DefaultBarPosition = (lamps.Right, lamps.Y);
            }
            if ((phase == Phase.CharacterSelect || (phase == Phase.EnteringWorld && !enterSwitchedToPortal)) && pregame != null)
            {
                var anchor = pregame.GetModsButtonBounds();
                ModManager.UiHost.ShowPregameModsButton = anchor.HasValue;
                ModManager.UiHost.PregameModsButtonRect = anchor;
                ModManager.UiHost.PregameModsButtonInteractive = !pregame.HasActiveModal;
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

        // retail: CPlayerSystem::UseTime takes a server that has been silent this long for gone
        private bool IsServerSilent(GameWindowContext ctx)
        {
            if (client == null)
                return false;

            var received = client.Session.Connection.GetStatistics().DatagramsReceived;
            if (received != lastTransportDatagramsReceived)
            {
                lastTransportDatagramsReceived = received;
                lastServerPacketTime = ctx.ElapsedSeconds;
            }
            return ctx.ElapsedSeconds - lastServerPacketTime > ServerSilenceLimitSeconds;
        }

        // retail: PlayerDesc::PlayerIsPSR
        private bool IsPlayerPsr() =>
            client.Character.GetBool(PropertyBool.IsAdmin) == true || client.Character.GetBool(PropertyBool.IsArch) == true
            || client.Character.GetBool(PropertyBool.IsPsr) == true;

        private ClientPhase GetModClientPhase() => phase switch
        {
            Phase.EnteringWorld => enterSwitchedToPortal ? ClientPhase.EnteringWorld : ClientPhase.Pregame,
            Phase.InWorld => ClientPhase.InWorld,
            Phase.LoggingOff => ClientPhase.LoggingOut,
            _ => ClientPhase.Pregame
        };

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
                    ShowConnectionLost(ctx);
                return;
            }

            // retail: ClientUISystem::UseTime logs an idle player off, unless it is an admin or a PSR; a scripted run gives no input
            if (options.Automation == null && options.LiveBridge == null && ctx.ElapsedSeconds - ctx.LastInputSeconds > IdleLogoffSeconds
                && !IsPlayerPsr())
            {
                // retail: it goes straight to CPlayerSystem::LogOffCharacter, in the air or not
                BeginLogoff(ctx, inAirToo: true);
                return;
            }

            if (!inPortalSpace && teleportAnim.State == TeleportAnimState.Off)
                inWorldSeconds += dt;
            hud.DegradeBias = ctx.DegradeBias;
            hud.Update(dt);
            DrainInboundMessages(ctx);
            if (phase != Phase.InWorld)
                return;
            PollAppraisalResult();

            var waitForWorld = teleportAnim.State == TeleportAnimState.Tunnel && AwaitsWorld(ctx);
            if (waitForWorld)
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

            var teleportStillLoading = sessionTeleporting && !client.Session.IsReadyForTeleportComplete;
            var loadingOrTeleporting = teleportStillLoading || !playerBodyInitialized || waitForWorld;
            StepPortalTransition(ctx, dt, loadingOrTeleporting);
            UpdateDownloadBar(ctx);

            client.Motion.Tick();
            client.Settings.SaveChanged(CharacterSettings.SaveDelay);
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
            if (selectedTargetId != 0 && selectedTargetId == absentFellowId && hud != null && client.Objects.TryGet(absentFellowId, out var arrived))
                SelectTarget(absentFellowId, arrived);
            else if (selectedTargetId != 0 && !client.Objects.TryGet(selectedTargetId, out _) && hud?.Vendor.FindStock(selectedTargetId) == null
                && !(selectedTargetId == absentFellowId && IsFellow(selectedTargetId)))
                ClearSelection(willinglyLost: false);

            if (hud != null && inWorldSeconds - lastSpeakTargetCheck >= 1.0)
            {
                lastSpeakTargetCheck = inWorldSeconds;
                SyncSpeakTarget();
            }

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
                    // retail: CPlayerSystem::OnObjectRangeExit keeps a selection that is still drawn
                    if (!SelectionController.IsWithinSelectionRange(playerBody.WorldOrigin, targetPos, playerIndoor) && !IsSelectionInView(ctx))
                        ClearSelection(willinglyLost: false);
                }
            }

            client.Combat.UpdateAttackRequest();

            SyncBridge(allObjects, interpAlpha);
            if (!hasPhysicsWorld)
                bridge.UpdateInterpolators(dt, client.Objects.PlayerId);

            if (playerBodyInitialized && bridge.TryGetVisual(client.Objects.PlayerId, out var playerVisual) && !ReferenceEquals(playerVisual, attachedPlayerVisual))
            {
                playerVisual.IsLocalPlayer = true;
                attachedPlayerVisual = playerVisual;
                ctx.SetPlayer(playerBody, playerVisual);
            }

            ctx.SyncAnimatedObjects(bridge.CopyRootObjects(rootObjectsScratch));
            // after SyncBridge, which starts the materialise script of a player no longer hidden
            if (IsArriving && !inPortalSpace && teleportAnim.State == TeleportAnimState.Off
                && player?.State.HasFlag(PhysicsState.Hidden) != true && attachedPlayerVisual?.HasPassingEffects != true)
                IsArriving = false;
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

        private int lastCoordNsTenths = int.MinValue;
        private int lastCoordEwTenths = int.MinValue;
        private string cachedCoordText = string.Empty;
    }
}
