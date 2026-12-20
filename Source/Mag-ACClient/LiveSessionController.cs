using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;

using ACE.Common;
using ACE.DatLoader;
using ACE.Entity;
using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Client;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameActions;
using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.GameMessages;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Assets;
using Mag_ACClient.Audio;
using Mag_ACClient.Core;
using Mag_ACClient.Core.Movement;
using Mag_ACClient.Core.Networking;
using Mag_ACClient.Physics;
using Mag_ACClient.Render;
using Mag_ACClient.UI;

namespace Mag_ACClient
{
    public sealed class LiveSessionOptions
    {
        public string Host { get; init; } = "127.0.0.1";
        public int Port { get; init; } = 9000;
        public string Account { get; init; } = string.Empty;
        public string Password { get; init; } = string.Empty;
        public string CharacterName { get; init; }
        public int? CharacterIndex { get; init; }
        public string DatsFolder { get; init; } = "Dats";
        public ClientFeatureFlags Features { get; init; } = ClientFeatureFlags.CreateRetail();
        public double? ScreenshotAfterSeconds { get; init; }
        public string ScreenshotAfterPath { get; init; }
        public double? BurstAfterSeconds { get; init; }
        public int BurstFrameCount { get; init; }
        public string BurstOutputDirectory { get; init; }
        public bool ExitAfterScreenshot { get; init; }
        public bool Verbose { get; init; }
        public UiAutomationRunner Automation { get; init; }
        public LiveBridgeServer LiveBridge { get; init; }
        public string PreferencesPath { get; init; } = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Mag-ACClient",
            ClientPreferencesStore.FileName);
    }

    /// <summary>
    /// Orchestrates a live graphical session against an Asheron's Call server (EoR or CustomDM):
    /// Login -> Character Select -> Enter World -> live 3D streaming, physics/movement sync, entity interpolation, HUD, audio, and clean logoff.
    /// </summary>
    public sealed class LiveSessionController
    {
        // CustomDM hunger-ticks food pool PropertyFloat IDs (ClassicACE PropertyFloat.Extra*RegenPool).
        private const PropertyFloat ExtraHealthRegenPool = (PropertyFloat)10010;
        private const PropertyFloat ExtraStaminaRegenPool = (PropertyFloat)10011;
        private const PropertyFloat ExtraManaRegenPool = (PropertyFloat)10012;
        private const uint PortalSpaceWaveId = 0x0A000316u;
        private const float PortalSpaceWaveVolume = 0.3f;

        private enum Phase
        {
            Connecting,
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
        private Task<CharacterIdentity> createTask;
        private Task enterTask;
        private Task<GameMessageCharacterList> logoffTask;
        private Task<GameMessageCharacterList> deleteTask;
        private Task<GameEventIdentifyObjectResponse> appraisalTask;
        private uint appraisalTargetId;
        private string latestAnnouncement = string.Empty;
        private string lastPregamePopupString;
        private long dddTotalBytes;
        private long dddReceivedBytes;
        private readonly DatPatchApplier datPatchApplier = new DatPatchApplier();
        private bool dddEndSent;
        private uint lastHoveredWorldObjectId;
        private string enteringCharacterName;
        private bool enterSwitchedToPortal;

        private bool playerBodyInitialized;
        private ushort lastPlayerTeleportSeq;
        private ushort lastPlayerForceSeq;
        private HostPlayerInput lastHostInput;
        private bool hadHostFocus = true;
        private bool jumpCancelledWhileHeld;
        private MotionCommand lastMouseTurnCmd = MotionCommand.Invalid;
        private float lastMouseTurnSpeed;
        private AnimatedObject attachedPlayerVisual;
        private uint selectedTargetId;
        private uint previousSelectedTargetId;
        private uint lastQueriedHealthTargetId;
        private uint openGroundContainerId;
        private uint activeGroundContainerId;
        private long lastTradeVersion = -1;
        private long lastTradeAcceptanceClearedVersion;
        private uint pendingTradeAddItemId;
        private uint pendingTradePartnerId;
        private uint pendingVendorSellVendorId;
        private uint pendingVendorSellItemId;
        private bool inventorySyncDirty;
        private string lastAttackerName;
        private uint lastAttackerId;
        private double lastAttackerTime = -100.0;
        private float lastSentAttackPower = 0.5f;
        private (AttackHeight Height, float Power)? queuedAttack;
        private CombatMode lastSyncedCombatMode = CombatMode.NonCombat;
        private readonly ConcurrentQueue<(string Text, UiColor Color, bool Notice)> pendingFeedback = new ConcurrentQueue<(string, UiColor, bool)>();
        private double lastSelectionRangeCheck;
        private readonly HashSet<uint> openedCorpses = new HashSet<uint>();
        private readonly List<RadarBlip> radarBlipsScratch = new List<RadarBlip>();
        private readonly List<double> portalFrameTimesMs = new List<double>();
        private readonly TeleportAnim teleportAnim = new TeleportAnim(1);
        private bool inPortalSpace;
        private bool logoffFadePending;
        private double portalAudioTimer;
        private int portalHumVoiceHandle = -1;
        private double portalWorldWaitSeconds;
        private double maxPortalWorldWaitSeconds;
        private bool earlyStreamStarted;
        private TerrainViewerContext currentContext;
        private long lastCharacterVersion = -1;
        private long lastSocialVersion = -1;
        private long lastSocialCharacterVersion = -1;
        private uint lastSocialTargetId;
        private long lastContractCharacterVersion = -1;
        private long lastSalvageResultVersion;
        private long lastHouseProfileVersion;
        private long lastHouseTransactionVersion;
        private long lastBarberVersion;
        private long lastAllegianceRefreshVersion;
        private int lastEncumbranceTier = -1;
        private bool wasInFellowship;
        private readonly Dictionary<uint, string> knownFellowNames = new Dictionary<uint, string>();
        private double lastContractSyncTime = -10.0;
        private double lastMapSyncTime = -10.0;
        private MotionStance lastPushedStance = MotionStance.NonCombat;
        private int lastPushedStamina = -1;
        private double lastInventorySyncTime = -10.0;
        private double lastEnchantSyncTime = -10.0;
        private double lastServerPacketTime;
        private double lastSkySyncSeconds = -10.0;
        private int lastSkyDayGroup = -1;
        private float lastSkyPhase = -1f;
        private bool lastPersistentAtDay;
        private bool lastWeatherEnabled = true;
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

        public void Attach(TerrainViewerOptions viewerOptions)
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
            viewerOptions.OnCombatToggle = ToggleCombatMode;
            viewerOptions.OnCancelAttack = CancelActiveCombatAttack;
            viewerOptions.OnSelectLastAttacker = SelectLastAttacker;
            viewerOptions.OnSelectSelf = SelectSelf;
            viewerOptions.OnSelectFellow = SelectFellow;
            viewerOptions.OnBoundEmote = PerformBoundEmote;
            viewerOptions.OnAttackKey = OnAttackKey;
            viewerOptions.OnLogoffRequested = () => BeginLogoff(currentContext);
        }

        private void OnLoad(TerrainViewerContext ctx)
        {
            currentContext = ctx;
            preferences = ClientPreferencesStore.LoadOrDefault(options.PreferencesPath);
            StartConnection(ctx);
        }

        private void StartConnection(TerrainViewerContext ctx)
        {
            DisposeClient();
            loginTask = null;
            createTask = null;
            enterTask = null;
            logoffTask = null;
            deleteTask = null;
            charGen = null;
            latestAnnouncement = string.Empty;
            dddTotalBytes = 0;
            dddReceivedBytes = 0;
            datPatchApplier.Reset();
            dddEndSent = false;
            lastHoveredWorldObjectId = 0;
            ctx.SetCursor(0u, 0, 0);

            pregame = new PregameController(PregameScreenMode.Login, loadRetailLayouts: true, flags: options.Features)
            {
                WorldName = options.Features.ClientVersionString == "c119" ? "CustomDM" : "Dereth",
                ExitRequested = ctx.Close
            };
            pregame.SetConnectProgress(0.25f);
            pregame.SetPatchState(DataPatchPhase.Idle);
            ctx.SetScreen(pregame, renderWorld: false);

            var dats = ReadDatIterations();
            var clientPhysics = DatManager.PortalDat != null && DatManager.CellDat != null
                ? ClientPhysics.FromDatabases(options.DatsFolder, DatManager.PortalDat, DatManager.CellDat)
                : null;
            var clientOptions = new GameClientOptions
            {
                Session = new ClientSessionOptions
                {
                    Connection = new ClientConnectionOptions
                    {
                        Host = options.Host,
                        Port = options.Port,
                        Account = options.Account,
                        Password = options.Password,
                        ClientVersion = options.Features.ClientVersionString
                    },
                    Dats = dats,
                    LoginCompleteDelay = TimeSpan.FromSeconds(1.5)
                },
                ObjectTracking = ObjectTracking.All,
                Physics = clientPhysics,
                ManualPhysicsTick = clientPhysics != null
            };

            if (options.Verbose)
                Console.WriteLine($"Connecting to {options.Host}:{options.Port} as '{options.Account}' (version={options.Features.ClientVersionString}, dats=P:{dats.Portal}/C:{dats.Cell}/L:{dats.Language})...");

            client = new GameClient(clientOptions);
            client.Motion.AutoRunChanged += on => hud?.AddChatMessage(on ? "AutoRun ON" : "AutoRun OFF", ChatManager.GetChannelColor(0));
            client.Motion.MovementRefused += err =>
            {
                var text = err switch
                {
                    WeenieError.YouAreTooTiredToDoThat => "You are too tired to do that!",
                    WeenieError.YouCantJumpWhileInTheAir => "You can't jump while in the air.",
                    WeenieError.YouCantJumpFromThisPosition => "You can't jump from this position.",
                    WeenieError.CantJumpLoadedDown => "You are too encumbered to jump.",
                    WeenieError.CantCrouchInCombat => "You can't crouch in combat.",
                    WeenieError.CantSitInCombat => "You can't sit in combat.",
                    WeenieError.CantLieDownInCombat => "You can't lie down in combat.",
                    WeenieError.CantChatEmoteInCombat => "You can't do that in combat.",
                    WeenieError.CantChatEmoteNotStanding => "You can't do that from this position.",
                    _ => null
                };
                if (!string.IsNullOrEmpty(text))
                    hud?.AddChatMessage(text, ChatManager.GetChannelColor(0));
            };
            phase = Phase.Connecting;
            loginTask = client.LogInAsync(shutdownCts.Token);
        }

        private void DisposeClient()
        {
            var old = client;
            if (old == null)
                return;

            client = null;
            _ = old.DisposeAsync().AsTask().ContinueWith(_ => { }, TaskContinuationOptions.OnlyOnFaulted);
        }

        private void OnUpdate(double dt, TerrainViewerContext ctx)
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

            options.Automation?.Update(ctx);
            options.LiveBridge?.Update(ctx);
        }

        private void UpdateConnecting(double dt, TerrainViewerContext ctx)
        {
            pregame?.Update(dt);
            DrainPregameMessages(ctx);
            if (phase != Phase.Connecting)
                return;

            if (loginTask == null)
                return;

            if (!loginTask.IsCompleted)
            {
                if (pregame != null && client != null)
                {
                    if (client.Session.State == ClientSessionState.LoggingIn && pregame.ConnectProgress < 0.75f)
                        pregame.SetConnectProgress(0.6f);
                    else if (client.Session.State == ClientSessionState.CharacterSelect)
                    {
                        pregame.SetConnectProgress(1f);
                        pregame.SetPatchState(DataPatchPhase.Done);
                    }
                    if (!string.IsNullOrEmpty(latestAnnouncement))
                        pregame.WorldAnnouncement = latestAnnouncement;
                }
                return;
            }

            var task = loginTask;
            loginTask = null;
            if (task.IsFaulted || task.IsCanceled)
            {
                ShowDisconnected(ctx, FormatLoginRejection("Login failed", task.Exception));
                return;
            }

            EnterCharacterSelect(ctx, task.Result, allowAutoEnter: true);
        }

        private void EnterCharacterSelect(TerrainViewerContext ctx, GameMessageCharacterList list, bool allowAutoEnter = false)
        {
            phase = Phase.CharacterSelect;
            var worldName = client.Session.Server?.Name;
            if (string.IsNullOrWhiteSpace(worldName))
                worldName = options.Features.ClientVersionString == "c119" ? "CustomDM" : "Dereth";

            pregame = new PregameController(PregameScreenMode.CharacterSelect, loadRetailLayouts: true, flags: options.Features)
            {
                WorldName = worldName,
                WorldAnnouncement = latestAnnouncement,
                ExitRequested = ctx.Close,
                CreateCharacterRequested = () => BeginCharacterCreate(ctx),
                EnterWorldRequested = slot => BeginEnterWorld(ctx, slot),
                DeleteCharacterRequested = slot => BeginDeleteCharacter(slot),
                RestoreCharacterRequested = slot => BeginRestoreCharacter(slot)
            };

            var slots = new List<CharacterSlotInfo>(list.Characters.Count);
            for (var i = 0; i < list.Characters.Count; i++)
            {
                var c = list.Characters[i];
                slots.Add(new CharacterSlotInfo(c.Id, c.Name, i, c.SecondsGreyedOut));
            }
            pregame.SetCharacters(slots, (int)Math.Max(1, list.SlotCount));
            ctx.SetScreen(pregame, renderWorld: false);

            if (options.Verbose)
                Console.WriteLine($"Character select on '{worldName}': {slots.Count} character(s).");

            if (allowAutoEnter)
            {
                var autoSlot = PickAutoCharacter(pregame.SortedCharacters, options.CharacterName, options.CharacterIndex);
                if (autoSlot is CharacterSlotInfo chosen)
                    BeginEnterWorld(ctx, chosen);
            }
        }

        private void UpdateCharacterSelect(double dt, TerrainViewerContext ctx)
        {
            pregame?.Update(dt);

            if (deleteTask != null && deleteTask.IsCompleted)
            {
                var task = deleteTask;
                deleteTask = null;
                pregame?.DismissModal();
                if (!task.IsFaulted && !task.IsCanceled)
                    EnterCharacterSelect(ctx, task.Result, allowAutoEnter: false);
                else
                    pregame?.ShowDialog("Delete Failed", FormatLoginRejection("Could not delete character", task.Exception));
            }

            DrainPregameMessages(ctx);
            if (phase != Phase.CharacterSelect)
                return;

            if (client == null || client.Session.State == ClientSessionState.Closed)
                ShowDisconnected(ctx, PregameController.GetRetailString(PregameController.StrConnectionLost, "The connection to the server has been lost!"));
        }

        private void BeginCharacterCreate(TerrainViewerContext ctx)
        {
            if (ctx == null || phase != Phase.CharacterSelect || client == null)
                return;

            var model = CharGenModel.FromDats(options.Features);
            if (model == null)
            {
                pregame?.ShowDialog("Character Creation Unavailable", "Character generation tables (0x0E000002 / 0x0E000004) were not found in the portal DAT.");
                return;
            }

            // Retail gmCharGenMainUI::gmCharGenMainUI randomizes the character on entry (skipped under deterministic automation/live-bridge runs).
            if (options.Automation == null && options.LiveBridge == null)
                model.RandomizeAll(Random.Shared);

            var slot = (uint)(client.Session.Characters?.Characters.Count ?? 0);
            phase = Phase.CharacterCreate;
            charGen = new CharGenController(model, slot)
            {
                ExitConfirmed = () =>
                {
                    ctx.SetCharacterPreview(default);
                    charGen = null;
                    createTask = null;
                    if (client != null && client.Session.Characters is GameMessageCharacterList list)
                        EnterCharacterSelect(ctx, list, allowAutoEnter: false);
                    else
                        ShowDisconnected(ctx, "Character list unavailable.");
                },
                CreateSubmitted = result =>
                {
                    if (client != null && createTask == null)
                        createTask = client.CreateCharacterAsync(result, shutdownCts.Token);
                }
            };
            ctx.SetScreen(charGen, renderWorld: false);
        }

        private void UpdateCharacterCreate(TerrainViewerContext ctx)
        {
            DrainPregameMessages(ctx);
            if (phase != Phase.CharacterCreate)
                return;

            if (client != null && client.Session.State == ClientSessionState.Closed)
            {
                ShowDisconnected(ctx, "Disconnected from server.");
                return;
            }

            if (createTask == null || !createTask.IsCompleted)
                return;

            var task = createTask;
            createTask = null;
            if (task.IsFaulted || task.IsCanceled)
            {
                var inner = task.Exception?.Flatten().InnerExceptions.FirstOrDefault() ?? (Exception)task.Exception;
                string errMsg;
                if (inner is LoginRejectedException rej && rej.ErrorCode is uint code)
                    errMsg = rej.Message.Contains("character error", StringComparison.OrdinalIgnoreCase)
                        ? FormatCharacterError((CharacterError)code)
                        : !string.IsNullOrWhiteSpace(lastPregamePopupString) && (CharacterGenerationVerificationResponse)code == CharacterGenerationVerificationResponse.Pending
                            ? lastPregamePopupString
                            : FormatCharacterCreateResponse((CharacterGenerationVerificationResponse)code);
                else
                    errMsg = FormatTaskError("Could not create character", task.Exception);
                lastPregamePopupString = null;

                if (client == null || client.Session.State == ClientSessionState.Closed)
                    ShowDisconnected(ctx, errMsg);
                else
                    charGen?.ShowError("Character Creation Failed", errMsg);
                return;
            }

            var created = task.Result;
            ctx.SetCharacterPreview(default);
            charGen = null;
            if (client != null && client.Session.Characters is GameMessageCharacterList updated)
            {
                EnterCharacterSelect(ctx, updated, allowAutoEnter: false);
                pregame?.SelectCharacterById(created.Id);
                if (pregame?.SelectedCharacter is CharacterSlotInfo newSlot && !newSlot.PendingDelete)
                    BeginEnterWorld(ctx, newSlot);
            }
            else
                ShowDisconnected(ctx, "Character created, but character list was unavailable.");
        }

        private void DrainPregameMessages(TerrainViewerContext ctx)
        {
            while (client != null && client.Messages.TryRead(out var msg))
            {
                var data = msg.Data.Span;
                switch ((GameMessageOpcode)msg.Opcode)
                {
                    case GameMessageOpcode.CharacterList:
                        if (phase == Phase.CharacterSelect && msg.TryRead(out GameMessageCharacterList updatedList))
                            EnterCharacterSelect(ctx, updatedList, allowAutoEnter: false);
                        break;

                    case GameMessageOpcode.CharacterRestoreResponse:
                        if (pregame != null && msg.TryRead(out GameMessageCharacterCreateResponse resp))
                        {
                            pregame.DismissModal();
                            if (resp.Response == CharacterGenerationVerificationResponse.Ok && resp.Character is CharacterIdentity restored)
                                pregame.MarkCharacterRestored(restored.Id);
                            else
                                pregame.ShowDialog("Restore Failed", FormatCharacterCreateResponse(resp.Response));
                        }
                        break;

                    case GameMessageOpcode.ServerMessage:
                        if (msg.TryRead(out GameMessageServerMessage serverMsg) && !string.IsNullOrWhiteSpace(serverMsg.Text))
                        {
                            latestAnnouncement = serverMsg.Text.Trim();
                            if (pregame != null)
                                pregame.WorldAnnouncement = latestAnnouncement;
                        }
                        break;

                    case GameMessageOpcode.DDD_Interrogation:
                        if (pregame != null)
                        {
                            pregame.SetConnectProgress(1f);
                            pregame.SetPatchState(DataPatchPhase.LookingForData);
                        }
                        break;

                    case GameMessageOpcode.DDD_BeginDDD:
                        dddReceivedBytes = 0;
                        dddEndSent = false;
                        datPatchApplier.Reset();
                        if (msg.TryRead(out GameMessageDDDBeginDDD beginDdd))
                        {
                            dddTotalBytes = beginDdd.DataExpected;
                            var stagedMissing = new List<(int, int, uint, IReadOnlyList<uint>, IReadOnlyList<uint>)>(beginDdd.MissingIterations?.Count ?? 0);
                            if (beginDdd.MissingIterations != null)
                                for (var i = 0; i < beginDdd.MissingIterations.Count; i++)
                                {
                                    var mi = beginDdd.MissingIterations[i];
                                    stagedMissing.Add((mi.FileType, mi.FileId, mi.Iteration, mi.IdsToDownload, mi.IdsToPurge));
                                }
                            datPatchApplier.StageBeginDDD(stagedMissing);
                            foreach (var (resType, dataId) in datPatchApplier.TakeCellPullRequests())
                                client.Session.Send(new GameMessageDDDRequestDataMessage(resType, dataId));
                            if (datPatchApplier.IsBeginDddComplete)
                            {
                                ApplyPendingDddPatches();
                                dddEndSent = true;
                                client.Session.Send(new GameMessageDDDEndDDD());
                            }
                        }
                        else
                            dddTotalBytes = data.Length >= 8 ? BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(4)) : 0;
                        if (pregame != null)
                        {
                            pregame.SetConnectProgress(1f);
                            pregame.SetPatchState(DataPatchPhase.Patching, 0, dddTotalBytes);
                        }
                        break;

                    case GameMessageOpcode.DDD_DataMessage:
                        dddReceivedBytes += Math.Max(0, data.Length - 4);
                        if (msg.TryRead(out GameMessageDDDDataMessage dddData))
                        {
                            datPatchApplier.StageData(dddData.FileType, dddData.FileId, dddData.DataId, dddData.Iteration, dddData.IsCompressed, dddData.Data.Span);
                            if (datPatchApplier.IsBeginDddComplete && !dddEndSent)
                            {
                                ApplyPendingDddPatches();
                                dddEndSent = true;
                                client.Session.Send(new GameMessageDDDEndDDD());
                            }
                        }
                        if (pregame != null)
                        {
                            pregame.SetConnectProgress(1f);
                            pregame.SetPatchState(DataPatchPhase.Progress, dddReceivedBytes, Math.Max(dddTotalBytes, dddReceivedBytes));
                        }
                        break;

                    case GameMessageOpcode.DDD_EndDDD:
                        if (datPatchApplier.HasPendingChanges)
                            ApplyPendingDddPatches();
                        if (pregame != null)
                        {
                            pregame.SetConnectProgress(1f);
                            pregame.SetPatchState(DataPatchPhase.Done);
                        }
                        break;

                    case GameMessageOpcode.DDD_ErrorMessage:
                        if (pregame != null)
                            pregame.SetPatchState(DataPatchPhase.Error);
                        break;

                    case GameMessageOpcode.CharacterError:
                        if (data.Length >= 8)
                        {
                            var err = (CharacterError)BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(4));
                            var msgText = FormatCharacterError(err);
                            if (IsFatalCharacterError(err))
                            {
                                ShowDisconnected(ctx, msgText);
                                return;
                            }
                            else if (phase == Phase.CharacterCreate && charGen != null)
                                charGen.ShowError("Character Error", msgText);
                            else
                                pregame?.ShowDialog("Character Error", msgText);
                        }
                        break;

                    case GameMessageOpcode.GameEvent:
                        if (data.Length >= 16 && BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(12)) == (uint)GameEventType.PopupString)
                        {
                            var r = new MessageReader(data.Slice(16));
                            var popup = r.ReadString16();
                            if (!r.Failed && !string.IsNullOrWhiteSpace(popup))
                                lastPregamePopupString = popup.Trim();
                        }
                        break;

                    case GameMessageOpcode.AccountBoot:
                        if (msg.TryRead(out GameMessageAccountBoot boot))
                        {
                            ShowDisconnected(ctx, FormatAccountBoot(boot));
                            return;
                        }
                        break;

                    case GameMessageOpcode.AccountBanned:
                        if (msg.TryRead(out GameMessageAccountBanned banned))
                            ShowDisconnected(ctx, FormatAccountBanned(banned));
                        else
                            ShowDisconnected(ctx, "This account has been banned from Asheron's Call.");
                        return;
                }
            }
        }

        private void BeginLogoff(TerrainViewerContext ctx)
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
            logoffFadePending = true;
            hud?.AddChatMessage("Logging off...", new UiColor(240, 220, 150, 255));
            logoffTask = client.LeaveWorldAsync(shutdownCts.Token);
        }

        private void UpdateLoggingOff(double dt, TerrainViewerContext ctx)
        {
            StepPortalTransition(ctx, dt, worldLoadingOrTeleporting: true, logOffDue: logoffFadePending);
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
                ShowDisconnected(ctx, FormatLoginRejection("Logoff failed", task.Exception));
                return;
            }

            EnterCharacterSelect(ctx, task.Result, allowAutoEnter: false);
        }

        private void TeardownWorldState(TerrainViewerContext ctx)
        {
            SaveCurrentPreferences();
            client?.Motion.HandleLogOff();
            teleportAnim.Reset();
            logoffFadePending = false;
            inPortalSpace = false;
            portalWorldWaitSeconds = 0.0;
            maxPortalWorldWaitSeconds = 0.0;
            earlyStreamStarted = false;
            portalFrameTimesMs.Clear();
            ctx.SetPortalTransition(false, null, 0f);
            ctx.ResetWorld();
            bridge.Clear();
            physicsSnapshots.Clear();
            openedCorpses.Clear();
            ResetHostInputTracking();
            appraisalTask = null;
            appraisalTargetId = 0;
            playerBodyInitialized = false;
            attachedPlayerVisual = null;
            selectedTargetId = 0;
            previousSelectedTargetId = 0;
            lastQueriedHealthTargetId = 0;
            openGroundContainerId = 0;
            activeGroundContainerId = 0;
            lastTradeVersion = -1;
            lastTradeAcceptanceClearedVersion = client?.Trade.AcceptanceClearedVersion ?? 0;
            pendingTradeAddItemId = 0;
            pendingTradePartnerId = 0;
            pendingVendorSellVendorId = 0;
            pendingVendorSellItemId = 0;
            inventorySyncDirty = false;
            lastAttackerName = null;
            lastAttackerId = 0;
            lastAttackerTime = -100.0;
            lastSentAttackPower = 0.5f;
            queuedAttack = null;
            lastSyncedCombatMode = CombatMode.NonCombat;
            while (pendingFeedback.TryDequeue(out _))
                ;
            lastCharacterVersion = -1;
            lastSocialVersion = -1;
            lastSocialCharacterVersion = -1;
            lastSocialTargetId = 0;
            lastContractCharacterVersion = -1;
            lastSalvageResultVersion = client?.Character.SalvageResultVersion ?? 0;
            lastHouseProfileVersion = client?.Character.HouseProfileVersion ?? 0;
            lastHouseTransactionVersion = client?.Character.HouseTransactionVersion ?? 0;
            lastBarberVersion = client?.Character.BarberVersion ?? 0;
            lastContractSyncTime = -10.0;
            lastMapSyncTime = -10.0;
            if (portalHumVoiceHandle >= 0)
            {
                ctx?.StopAudioVoice(portalHumVoiceHandle);
                portalHumVoiceHandle = -1;
            }
            ctx?.StopAmbientAudio();
            lastEnchantSyncTime = -10.0;
            lastServerPacketTime = 0.0;
            lastSkySyncSeconds = -10.0;
            lastSkyDayGroup = -1;
            lastSkyPhase = -1f;
            lastPersistentAtDay = false;
            lastWeatherEnabled = true;
            localDayOverride = null;
            if (hud != null && hud.Journal.Dirty)
                hud.Journal.SaveToFile();
            hud = null;
        }

        public static string FormatCharacterError(CharacterError error) => error switch
        {
            CharacterError.Logon => "Cannot have two accounts logged on at the same time.",
            CharacterError.AccountLogin => "Server could not access your account information. Please try again in a few minutes.",
            CharacterError.ServerCrash1 or CharacterError.ServerCrash2 => "The server has disconnected. Please try again in a few minutes.",
            CharacterError.Logoff => "Server could not log off your character.",
            CharacterError.Delete => "Server could not delete your character.",
            CharacterError.AccountInvalid => "The account name you specified was not valid.",
            CharacterError.AccountDoesntExist => "The account you specified doesn't exist.",
            CharacterError.EnterGameGeneric => "Could not enter the game with this character.",
            CharacterError.EnterGameStressAccount => "Cannot enter the game with a stress account.",
            CharacterError.EnterGameCharacterInWorld => "One of your characters is still in the world. Please try again in a moment.",
            CharacterError.EnterGamePlayerAccountMissing => "Server could not locate your account.",
            CharacterError.EnterGameCharacterNotOwned => "You do not own that character.",
            CharacterError.EnterGameCharacterInWorldServer => "That character is currently in the world.",
            CharacterError.EnterGameOldCharacter => "That character is incompatible with this server.",
            CharacterError.EnterGameCorruptCharacter => "That character appears to be corrupt.",
            CharacterError.EnterGameStartServerDown => "The starting server is currently unavailable.",
            CharacterError.EnterGameCouldntPlaceCharacter => "Could not place your character in the world.",
            CharacterError.LogonServerFull => "The server is currently full. Please try again later.",
            CharacterError.EnterGameCharacterLocked => "That character is currently locked and cannot enter the game.",
            CharacterError.SubscriptionExpired => "Your subscription has expired.",
            _ => $"Character error ({error})."
        };

        public static string FormatCharacterCreateResponse(CharacterGenerationVerificationResponse response) => response switch
        {
            CharacterGenerationVerificationResponse.NameInUse =>
                PregameController.GetRetailString(CharGenController.ComputeRetailStringHash("ID_Character_Err_NameReserved"), "That character name is already in use."),
            CharacterGenerationVerificationResponse.NameBanned =>
                PregameController.GetRetailString(CharGenController.ComputeRetailStringHash("ID_Character_Err_NameBanned"), "That character name is not allowed."),
            CharacterGenerationVerificationResponse.Corrupt => "Character data was rejected by the server.",
            CharacterGenerationVerificationResponse.DatabaseDown =>
                PregameController.GetRetailString(CharGenController.ComputeRetailStringHash("ID_Character_Err_NameDBDown"), "The character database is currently unavailable."),
            CharacterGenerationVerificationResponse.AdminPrivilegeDenied =>
                PregameController.GetRetailString(CharGenController.ComputeRetailStringHash("ID_Character_Err_NameAdminDenied"), "Administrative privileges are required for that character."),
            _ => $"The server rejected the character request ({response})."
        };

        public static string FormatAccountBoot(GameMessageAccountBoot boot)
        {
            var reason = boot.Reason?.Trim();
            if (string.IsNullOrEmpty(reason))
                return "You have been booted from Asheron's Call.";
            return reason.EndsWith(".", StringComparison.Ordinal)
                ? $"You have been booted from Asheron's Call{boot.Reason}"
                : $"You have been booted from Asheron's Call{boot.Reason}.";
        }

        public static string FormatAccountBanned(GameMessageAccountBanned banned)
        {
            var duration = banned.SecondsLeft > 0 ? $" Time remaining: {PregameController.FormatDeleteCountdown(banned.SecondsLeft)}." : string.Empty;
            var reason = string.IsNullOrWhiteSpace(banned.Reason) ? string.Empty : $" {banned.Reason.Trim()}";
            return $"This account has been banned from Asheron's Call.{duration}{reason}";
        }

        /// <summary>
        /// Retail gmUIFlow::RecvNotice_CharacterError split between fatal errors (Disconnected screen) and recoverable errors (MessageDialog).
        /// </summary>
        public static bool IsFatalCharacterError(CharacterError error) => (uint)error is 1u or 3u or 4u or 8u or 9u or 10u or 14u or 21u or 24u;

        private void BeginRestoreCharacter(CharacterSlotInfo slot)
        {
            if (client == null || client.Session.State != ClientSessionState.CharacterSelect)
                return;

            pregame?.ShowWait();
            client.Session.Send(new GameMessageCharacterRestore(slot.CharacterId, string.Empty, string.Empty));
        }

        private void BeginDeleteCharacter(CharacterSlotInfo slot)
        {
            if (deleteTask != null || client == null)
                return;

            pregame?.ShowWait();
            deleteTask = client.DeleteCharacterAsync(slot.CharacterId, shutdownCts.Token);
        }

        private void BeginEnterWorld(TerrainViewerContext ctx, CharacterSlotInfo slot)
        {
            if (phase != Phase.CharacterSelect || client == null)
                return;

            phase = Phase.EnteringWorld;
            playerBodyInitialized = false;
            physicsSnapshots.Clear();
            ResetHostInputTracking();
            attachedPlayerVisual = null;
            selectedTargetId = 0;
            previousSelectedTargetId = 0;
            lastQueriedHealthTargetId = 0;
            openGroundContainerId = 0;
            activeGroundContainerId = 0;
            lastTradeVersion = -1;
            lastTradeAcceptanceClearedVersion = client?.Trade.AcceptanceClearedVersion ?? 0;
            pendingTradeAddItemId = 0;
            pendingTradePartnerId = 0;
            pendingVendorSellVendorId = 0;
            pendingVendorSellItemId = 0;
            inventorySyncDirty = false;
            lastAttackerName = null;
            lastAttackerId = 0;
            lastAttackerTime = -100.0;
            lastSentAttackPower = 0.5f;
            queuedAttack = null;
            lastSyncedCombatMode = CombatMode.NonCombat;
            while (pendingFeedback.TryDequeue(out _))
                ;
            openedCorpses.Clear();
            lastCharacterVersion = -1;
            lastSocialVersion = -1;
            lastSocialCharacterVersion = -1;
            lastSocialTargetId = 0;
            lastContractCharacterVersion = -1;
            lastSalvageResultVersion = client?.Character.SalvageResultVersion ?? 0;
            lastHouseProfileVersion = client?.Character.HouseProfileVersion ?? 0;
            lastHouseTransactionVersion = client?.Character.HouseTransactionVersion ?? 0;
            lastBarberVersion = client?.Character.BarberVersion ?? 0;
            lastContractSyncTime = -10.0;
            lastMapSyncTime = -10.0;
            if (portalHumVoiceHandle >= 0)
            {
                ctx?.StopAudioVoice(portalHumVoiceHandle);
                portalHumVoiceHandle = -1;
            }
            ctx?.StopAmbientAudio();
            lastEnchantSyncTime = -10.0;
            lastServerPacketTime = 0.0;
            lastSkySyncSeconds = -10.0;
            lastSkyDayGroup = -1;
            lastSkyPhase = -1f;
            lastPersistentAtDay = false;
            lastWeatherEnabled = true;
            localDayOverride = preferences != null && preferences.GetString("Render", "PersistentAtDay", null) != null
                ? preferences.PersistentAtDay
                : null;

            enteringCharacterName = slot.Name;
            enterSwitchedToPortal = false;
            if (hud != null && hud.Journal.Dirty)
                hud.Journal.SaveToFile();
            hud = null;
            teleportAnim.Reset();
            logoffFadePending = false;
            portalWorldWaitSeconds = 0.0;
            maxPortalWorldWaitSeconds = 0.0;
            earlyStreamStarted = false;
            portalFrameTimesMs.Clear();
            pregame?.ShowWait(PregameController.GetRetailString(PregameController.StrEnteringWorld, "Entering World"));

            if (options.Verbose)
                Console.WriteLine($"Entering world as '{slot.Name}' (0x{slot.CharacterId:X8})...");

            enterTask = client.EnterWorldAsync(slot.CharacterId, shutdownCts.Token);
        }

        private HudController CreateHudController(string characterName)
        {
            var controller = new HudController(loadRetailLayouts: true, flags: options.Features)
            {
                CharacterName = characterName,
                LocalEchoSubmittedChat = false,
                ConfirmationResponded = (type, contextId, accepted) =>
                {
                    if (client != null && client.Session.State == ClientSessionState.InWorld)
                        client.Session.SendAction(new GameActionConfirmationResponse(type, contextId, accepted));
                },
                ExamineTargetRequested = () => RequestExamine(selectedTargetId),
                UseSelectedRequested = () => RequestUse(selectedTargetId),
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
                            hud.TargetHealthFraction = 1f;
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
                        EnqueueFeedback("You must split the stack before trading it.");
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
                var trimmed = line?.Trim();
                if (TryHandleLocalSlashCommand(controller, trimmed))
                    return;
                if (client != null && client.Session.State == ClientSessionState.InWorld)
                {
                    if (!string.IsNullOrEmpty(trimmed) && trimmed[0] != '@' && trimmed[0] != '/' && trimmed[0] != ':' && trimmed[0] != ';'
                        && TrySendViaTalkFocus(controller, trimmed))
                        return;

                    var result = client.Chat.Submit(line);
                    if (!string.IsNullOrEmpty(result.Message))
                        controller.AddChatMessage(result.Message, ChatManager.GetChannelColor(ChatMessageType.System), ChatMessageType.System);
                }
            };
            if (preferences != null)
            {
                controller.ApplyPreferences(preferences);
                controller.LockUiChanged = SaveCurrentPreferences;
                controller.LayoutChanged = SaveCurrentPreferences;
            }
            return controller;
        }

        private bool TryHandleLocalSlashCommand(HudController controller, string trimmed)
        {
            if (string.IsNullOrEmpty(trimmed) || (trimmed[0] != '@' && trimmed[0] != '/'))
                return false;

            var parts = trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var cmd = parts[0].Substring(1).ToLowerInvariant();
            switch (cmd)
            {
                case "logoff":
                case "logout":
                    BeginLogoff(currentContext);
                    return true;
                case "fillcomps":
                    FillVendorComponents();
                    return true;

                case "lockui":
                    controller.SetLockUi(!controller.LockUi);
                    controller.AddScreenNotice(controller.LockUi ? "UI Locked" : "UI Unlocked");
                    return true;

                case "loc":
                    controller.AddChatMessage(
                        $"Location: {controller.CoordinatesText} (Cell 0x{playerBody.CellId:X8}, World {playerBody.WorldOrigin.X:F1}, {playerBody.WorldOrigin.Y:F1}, {playerBody.WorldOrigin.Z:F1})",
                        ChatManager.GetChannelColor(ChatMessageType.Broadcast),
                        ChatMessageType.Broadcast);
                    return true;

                case "day":
                    localDayOverride = !(localDayOverride ?? lastPersistentAtDay);
                    if (preferences != null)
                        preferences.PersistentAtDay = localDayOverride.Value;
                    SaveCurrentPreferences();
                    if (currentContext != null)
                        SyncLiveSky(currentContext, force: true);
                    controller.AddScreenNotice(localDayOverride.Value ? "Persistent Daytime Lighting: ON" : "Persistent Daytime Lighting: OFF");
                    return true;

                case "timestamps":
                    controller.Chat.ShowTimestamps = !controller.Chat.ShowTimestamps;
                    SaveCurrentPreferences();
                    controller.AddChatMessage(
                        $"Chat timestamps {(controller.Chat.ShowTimestamps ? "enabled" : "disabled")}.",
                        ChatManager.GetChannelColor(ChatMessageType.System),
                        ChatMessageType.System);
                    return true;

                case "tab":
                    if (parts.Length >= 2 && int.TryParse(parts[1], out var tabIdx) && tabIdx >= 0 && tabIdx < ChatManager.TabCount)
                    {
                        controller.Chat.SelectTab(tabIdx);
                        return true;
                    }
                    controller.AddChatMessage("Usage: @tab <0-4>", ChatManager.GetChannelColor(ChatMessageType.System), ChatMessageType.System);
                    return true;

                case "filter":
                    if (parts.Length >= 3 && int.TryParse(parts[1], out var fTab) && Enum.TryParse<ChatMessageType>(parts[2], ignoreCase: true, out var chType) && fTab >= 0 && fTab < ChatManager.TabCount)
                    {
                        var enabled = controller.Chat.ToggleTabChannel(fTab, chType);
                        controller.AddChatMessage(
                            $"Tab {fTab} ({controller.Chat.Tabs[fTab].Name}): {chType} {(enabled ? "ON" : "OFF")}.",
                            ChatManager.GetChannelColor(ChatMessageType.System),
                            ChatMessageType.System);
                        return true;
                    }
                    controller.AddChatMessage("Usage: @filter <0-4> <ChannelName>", ChatManager.GetChannelColor(ChatMessageType.System), ChatMessageType.System);
                    return true;

                case "house":
                    return HandleHouseSlashCommand(controller, parts);

                case "die":
                    return HandleDieSlashCommand(controller, parts);

                case "corpse":
                case "cor":
                    return HandleCorpseSlashCommand(controller);

                case "consent":
                    return HandleConsentSlashCommand(controller, parts);

                case "permit":
                    return HandlePermitSlashCommand(controller, parts);

                case "pklite":
                case "pkl":
                    return HandlePkLiteSlashCommand(controller, parts);

                case "pkarena":
                case "pka":
                    return HandlePkArenaSlashCommand(controller, parts, pkLite: false);

                case "pklarena":
                case "pla":
                    return HandlePkArenaSlashCommand(controller, parts, pkLite: true);

                case "allegiance":
                case "all":
                    return HandleAllegianceSlashCommand(controller, parts);

                case "motd":
                    return HandleMotdSlashCommand(controller, trimmed, parts);

                case "friends":
                case "friend":
                    return HandleFriendsSlashCommand(controller, parts);

                case "squelch":
                    return HandleSquelchSlashCommand(controller, parts, squelch: true);

                case "unsquelch":
                    return HandleSquelchSlashCommand(controller, parts, squelch: false);

                case "title":
                    return HandleTitleSlashCommand(controller, parts);

                case "endurance":
                case "end":
                    return HandleEnduranceSlashCommand(controller);

                default:
                    return false;
            }
        }

        private bool HandleDieSlashCommand(HudController controller, string[] parts)
        {
            if (parts.Length > 1)
            {
                controller.AddChatMessage(
                    "Please see @help die for more information on how to use this command.",
                    ChatManager.GetChannelColor((ChatMessageType)ChatManager.TransientNoticeChannel),
                    (ChatMessageType)ChatManager.TransientNoticeChannel);
                return true;
            }

            controller.ShowLocalConfirmation(
                "Do you really want to kill your character? You may drop items and accrue a vitae penalty.",
                accepted =>
                {
                    if (accepted && client != null && client.Session.State == ClientSessionState.InWorld)
                        client.Session.SendAction(new GameActionSuicide());
                });
            return true;
        }

        private bool HandleCorpseSlashCommand(HudController controller)
        {
            var corpsePos = client?.Character.GetPosition(PositionType.LastOutsideDeath);
            string text;
            if (corpsePos.HasValue && corpsePos.Value.Cell != 0 && HudMapState.TryCellIdToCoords(corpsePos.Value.Cell, out var cx, out var cy))
                text = $"The last time you died outside, your corpse was located at ({HudMapState.FormatCoordinates(cx, cy)}).";
            else
                text = "We're sorry, but we have no record of your last outside corpse location.";

            controller.AddChatMessage(text, ChatManager.GetChannelColor(ChatMessageType.Broadcast), ChatMessageType.Broadcast);
            return true;
        }

        private bool HandleConsentSlashCommand(HudController controller, string[] parts)
        {
            if (client == null || parts.Length < 2)
            {
                controller.AddChatMessage("Usage: @consent on | off | who | clear | remove <name>", ChatManager.GetChannelColor(ChatMessageType.System), ChatMessageType.System);
                return true;
            }

            var sub = parts[1].ToLowerInvariant();
            switch (sub)
            {
                case "on":
                    client.SetCharacterOption(CharacterOption.AcceptCorpseLootingPermissions, true);
                    controller.AddChatMessage("You can now accept corpse looting permissions from other players.", ChatManager.GetChannelColor(ChatMessageType.Broadcast), ChatMessageType.Broadcast);
                    return true;
                case "off":
                    client.SetCharacterOption(CharacterOption.AcceptCorpseLootingPermissions, false);
                    controller.AddChatMessage("You are no longer accepting corpse looting permissions from other players.", ChatManager.GetChannelColor(ChatMessageType.Broadcast), ChatMessageType.Broadcast);
                    return true;
                case "who":
                    client.Session.SendAction(new GameActionDisplayPlayerConsentList());
                    return true;
                case "clear":
                    client.Session.SendAction(new GameActionClearPlayerConsentList());
                    return true;
                case "remove":
                    if (parts.Length < 3)
                    {
                        controller.AddChatMessage("Please specify a person to remove from your consent list.", ChatManager.GetChannelColor(ChatMessageType.System), ChatMessageType.System);
                        return true;
                    }
                    client.Session.SendAction(new GameActionRemoveFromPlayerConsentList(string.Join(' ', parts, 2, parts.Length - 2)));
                    return true;
                default:
                    controller.AddChatMessage("Please specify a valid consent command.", ChatManager.GetChannelColor(ChatMessageType.System), ChatMessageType.System);
                    return true;
            }
        }

        private bool HandlePermitSlashCommand(HudController controller, string[] parts)
        {
            if (client == null || parts.Length < 2)
            {
                controller.AddChatMessage("Please specify a valid permit command.", ChatManager.GetChannelColor(ChatMessageType.System), ChatMessageType.System);
                return true;
            }

            var sub = parts[1].ToLowerInvariant();
            if (sub != "add" && sub != "remove")
            {
                controller.AddChatMessage("Please specify a valid permit command.", ChatManager.GetChannelColor(ChatMessageType.System), ChatMessageType.System);
                return true;
            }

            if (parts.Length < 3)
            {
                controller.AddChatMessage("Please specify a person for the permit command.", ChatManager.GetChannelColor(ChatMessageType.System), ChatMessageType.System);
                return true;
            }

            var targetName = string.Join(' ', parts, 2, parts.Length - 2);
            if (sub == "add")
                client.Session.SendAction(new GameActionAddPlayerPermission(targetName));
            else
                client.Session.SendAction(new GameActionRemovePlayerPermission(targetName));
            return true;
        }

        private bool IsPlayerCurrentlyPk()
        {
            var flags = client?.Objects.Player?.Weenie.ObjectFlags ?? ObjectDescriptionFlag.None;
            if ((flags & ObjectDescriptionFlag.PlayerKiller) != 0)
                return true;
            var status = (PlayerKillerStatus)(client?.Character.GetInt(PropertyInt.PlayerKillerStatus) ?? 0);
            return status.HasFlag(PlayerKillerStatus.PK);
        }

        private bool IsPlayerCurrentlyPkLite()
        {
            var flags = client?.Objects.Player?.Weenie.ObjectFlags ?? ObjectDescriptionFlag.None;
            if ((flags & ObjectDescriptionFlag.PkLiteStatus) != 0)
                return true;
            var status = (PlayerKillerStatus)(client?.Character.GetInt(PropertyInt.PlayerKillerStatus) ?? 0);
            return status.HasFlag(PlayerKillerStatus.PKLite);
        }

        private bool HandlePkLiteSlashCommand(HudController controller, string[] parts)
        {
            if (parts.Length > 1)
            {
                controller.AddChatMessage(
                    "Please see @help pklite for more information on how to use this command.",
                    ChatManager.GetChannelColor((ChatMessageType)ChatManager.TransientNoticeChannel),
                    (ChatMessageType)ChatManager.TransientNoticeChannel);
                return true;
            }

            if (IsPlayerCurrentlyPk())
            {
                controller.AddChatMessage(
                    "You can't enter PK Lite while you are a Player Killer.",
                    ChatManager.GetChannelColor((ChatMessageType)ChatManager.TransientNoticeChannel),
                    (ChatMessageType)ChatManager.TransientNoticeChannel);
                return true;
            }

            client?.Session.SendAction(new GameActionEnterPkLite());
            return true;
        }

        private bool HandlePkArenaSlashCommand(HudController controller, string[] parts, bool pkLite)
        {
            if (parts.Length > 1)
            {
                var topic = pkLite ? "pklarena" : "pkarena";
                controller.AddChatMessage(
                    $"Please see @help {topic} for more information on how to use this command.",
                    ChatManager.GetChannelColor((ChatMessageType)ChatManager.TransientNoticeChannel),
                    (ChatMessageType)ChatManager.TransientNoticeChannel);
                return true;
            }

            if (pkLite)
            {
                if (!IsPlayerCurrentlyPkLite())
                {
                    controller.AddChatMessage(
                        "You must be a Player Killer Lite to enter the PK Lite Arena.",
                        ChatManager.GetChannelColor((ChatMessageType)ChatManager.TransientNoticeChannel),
                        (ChatMessageType)ChatManager.TransientNoticeChannel);
                    return true;
                }
                client?.Session.SendAction(new GameActionTeleToPklArena());
            }
            else
            {
                if (!IsPlayerCurrentlyPk())
                {
                    controller.AddChatMessage(
                        "You must be a Player Killer to enter the PK Arena.",
                        ChatManager.GetChannelColor((ChatMessageType)ChatManager.TransientNoticeChannel),
                        (ChatMessageType)ChatManager.TransientNoticeChannel);
                    return true;
                }
                client?.Session.SendAction(new GameActionTeleToPkArena());
            }

            return true;
        }

        private bool TrySendViaTalkFocus(HudController controller, string text)
        {
            if (client == null || controller == null || string.IsNullOrWhiteSpace(text))
                return false;

            var focus = controller.ActiveTalkFocus;
            if (focus == HudChatTalkFocus.Say)
                return false;

            string commandLine;
            switch (focus)
            {
                case HudChatTalkFocus.TellSelected:
                    if (selectedTargetId == 0 || !controller.Social.IsWorldTargetPlayer || string.IsNullOrWhiteSpace(controller.TargetName))
                    {
                        controller.SetTalkFocus(HudChatTalkFocus.Say);
                        return false;
                    }
                    client.Chat.Tell(selectedTargetId, text);
                    return true;
                case HudChatTalkFocus.Fellowship:
                    commandLine = "@f " + text;
                    break;
                case HudChatTalkFocus.Patron:
                    commandLine = "@p " + text;
                    break;
                case HudChatTalkFocus.Monarch:
                    commandLine = "@m " + text;
                    break;
                case HudChatTalkFocus.Vassals:
                    commandLine = "@v " + text;
                    break;
                case HudChatTalkFocus.Allegiance:
                    commandLine = "@a " + text;
                    break;
                case HudChatTalkFocus.General:
                    commandLine = "@cg " + text;
                    break;
                case HudChatTalkFocus.Trade:
                    commandLine = "@ct " + text;
                    break;
                case HudChatTalkFocus.Lfg:
                    commandLine = "@lfg " + text;
                    break;
                case HudChatTalkFocus.Roleplay:
                    commandLine = "@rp " + text;
                    break;
                case HudChatTalkFocus.Society:
                    commandLine = "@s " + text;
                    break;
                case HudChatTalkFocus.Olthoi:
                    commandLine = "@o " + text;
                    break;
                default:
                    return false;
            }

            var result = client.Chat.Submit(commandLine);
            if (!string.IsNullOrEmpty(result.Message))
                controller.AddChatMessage(result.Message, ChatManager.GetChannelColor(ChatMessageType.System), ChatMessageType.System);
            return true;
        }

        private bool HandleAllegianceSlashCommand(HudController controller, string[] parts)
        {
            if (client == null || client.Session.State != ClientSessionState.InWorld)
                return true;

            if (parts.Length < 2)
            {
                client.Session.SendAction(new GameActionQueryAllegianceName());
                return true;
            }

            var sub = parts[1].ToLowerInvariant();
            var rest = parts.Length >= 3 ? string.Join(' ', parts, 2, parts.Length - 2) : string.Empty;
            switch (sub)
            {
                case "info":
                    client.Session.SendAction(new GameActionAllegianceInfoRequest(string.IsNullOrWhiteSpace(rest) ? controller.CharacterName : rest));
                    return true;
                case "name":
                    if (string.IsNullOrWhiteSpace(rest))
                        client.Session.SendAction(new GameActionQueryAllegianceName());
                    else if (rest.Equals("clear", StringComparison.OrdinalIgnoreCase))
                        client.Session.SendAction(new GameActionClearAllegianceName());
                    else
                        client.Session.SendAction(new GameActionSetAllegianceName(rest));
                    return true;
                case "hometown":
                    client.Session.SendAction(new GameActionRecallAllegianceHometown());
                    return true;
                case "ban":
                    if (parts.Length >= 3)
                    {
                        var banSub = parts[2].ToLowerInvariant();
                        var banTarget = parts.Length >= 4 ? string.Join(' ', parts, 3, parts.Length - 3) : string.Empty;
                        if (banSub == "list")
                            client.Session.SendAction(new GameActionListAllegianceBans());
                        else if (banSub == "add" && !string.IsNullOrWhiteSpace(banTarget))
                            client.Session.SendAction(new GameActionAddAllegianceBan(banTarget));
                        else if (banSub == "remove" && !string.IsNullOrWhiteSpace(banTarget))
                            client.Session.SendAction(new GameActionRemoveAllegianceBan(banTarget));
                        else
                            client.Session.SendAction(new GameActionAddAllegianceBan(rest));
                    }
                    else
                        client.Session.SendAction(new GameActionListAllegianceBans());
                    return true;
                case "unban":
                    if (!string.IsNullOrWhiteSpace(rest))
                        client.Session.SendAction(new GameActionRemoveAllegianceBan(rest));
                    return true;
                case "officer":
                case "officers":
                    if (parts.Length < 3 || parts[2].Equals("list", StringComparison.OrdinalIgnoreCase))
                        client.Session.SendAction(new GameActionListAllegianceOfficers());
                    else if (parts[2].Equals("clear", StringComparison.OrdinalIgnoreCase))
                        client.Session.SendAction(new GameActionClearAllegianceOfficers());
                    else if (parts[2].Equals("remove", StringComparison.OrdinalIgnoreCase) && parts.Length >= 4)
                        client.Session.SendAction(new GameActionRemoveAllegianceOfficer(string.Join(' ', parts, 3, parts.Length - 3)));
                    else if (parts[2].Equals("set", StringComparison.OrdinalIgnoreCase) && parts.Length >= 5 && uint.TryParse(parts[3], out var lvl))
                        client.Session.SendAction(new GameActionSetAllegianceOfficer(string.Join(' ', parts, 4, parts.Length - 4), lvl));
                    else if (parts[2].Equals("titles", StringComparison.OrdinalIgnoreCase))
                    {
                        if (parts.Length >= 4 && parts[3].Equals("clear", StringComparison.OrdinalIgnoreCase))
                            client.Session.SendAction(new GameActionClearAllegianceOfficerTitles());
                        else if (parts.Length >= 5 && uint.TryParse(parts[3], out var tLvl))
                            client.Session.SendAction(new GameActionSetAllegianceOfficerTitle(tLvl, string.Join(' ', parts, 4, parts.Length - 4)));
                        else
                            client.Session.SendAction(new GameActionListAllegianceOfficerTitles());
                    }
                    return true;
                case "lock":
                    client.Session.SendAction(new GameActionDoAllegianceLockAction(AllegianceLockAction.On));
                    return true;
                case "unlock":
                    client.Session.SendAction(new GameActionDoAllegianceLockAction(AllegianceLockAction.Off));
                    return true;
                case "approve":
                    if (!string.IsNullOrWhiteSpace(rest))
                        client.Session.SendAction(new GameActionSetAllegianceApprovedVassal(rest));
                    return true;
                case "boot":
                    if (!string.IsNullOrWhiteSpace(rest))
                        client.Session.SendAction(new GameActionAllegianceChatBoot(rest, string.Empty));
                    return true;
                case "gag":
                    if (!string.IsNullOrWhiteSpace(rest))
                        client.Session.SendAction(new GameActionAllegianceChatGag(rest, true));
                    return true;
                case "ungag":
                    if (!string.IsNullOrWhiteSpace(rest))
                        client.Session.SendAction(new GameActionAllegianceChatGag(rest, false));
                    return true;
                case "chat":
                    if (!string.IsNullOrWhiteSpace(rest))
                        client.Chat.Submit("@a " + rest);
                    return true;
                default:
                    controller.AddChatMessage("Usage: /allegiance <info|name|hometown|ban|unban|officer|lock|unlock|approve|boot|gag|ungag|chat>", ChatManager.GetChannelColor(ChatMessageType.System), ChatMessageType.System);
                    return true;
            }
        }

        private bool HandleMotdSlashCommand(HudController controller, string trimmed, string[] parts)
        {
            if (client == null || client.Session.State != ClientSessionState.InWorld)
                return true;

            if (parts.Length < 2)
            {
                client.Session.SendAction(new GameActionQueryMotd());
                return true;
            }

            var sub = parts[1].ToLowerInvariant();
            if (sub == "clear")
            {
                client.Session.SendAction(new GameActionClearMotd());
                return true;
            }

            var firstSpace = trimmed.IndexOf(' ');
            var body = firstSpace >= 0 ? trimmed.Substring(firstSpace + 1).Trim() : string.Empty;
            if (sub == "set" && parts.Length >= 3)
                body = string.Join(' ', parts, 2, parts.Length - 2);
            if (!string.IsNullOrWhiteSpace(body))
                client.Session.SendAction(new GameActionSetMotd(body));
            else
                client.Session.SendAction(new GameActionQueryMotd());
            return true;
        }

        private bool HandleFriendsSlashCommand(HudController controller, string[] parts)
        {
            if (client == null || client.Session.State != ClientSessionState.InWorld)
                return true;

            if (parts.Length < 2 || parts[1].Equals("list", StringComparison.OrdinalIgnoreCase))
            {
                var friends = client.Social.GetFriends();
                if (friends.Length == 0)
                    controller.AddChatMessage("Your friends list is empty.", ChatManager.GetChannelColor(ChatMessageType.Broadcast), ChatMessageType.Broadcast);
                else
                {
                    var names = new List<string>(friends.Length);
                    for (var i = 0; i < friends.Length; i++)
                        names.Add(friends[i].IsOnline && !friends[i].AppearsOffline ? $"{friends[i].Name} (online)" : friends[i].Name);
                    controller.AddChatMessage("Friends: " + string.Join(", ", names), ChatManager.GetChannelColor(ChatMessageType.Broadcast), ChatMessageType.Broadcast);
                }
                return true;
            }

            var sub = parts[1].ToLowerInvariant();
            var target = parts.Length >= 3 ? string.Join(' ', parts, 2, parts.Length - 2) : string.Empty;
            switch (sub)
            {
                case "add":
                    if (!string.IsNullOrWhiteSpace(target))
                        client.AddFriend(target);
                    else
                        controller.AddChatMessage("Usage: /friends add <name>", ChatManager.GetChannelColor(ChatMessageType.System), ChatMessageType.System);
                    return true;
                case "remove":
                case "rem":
                    if (!string.IsNullOrWhiteSpace(target))
                    {
                        var found = Array.Find(client.Social.GetFriends(), f => string.Equals(f.Name, target, StringComparison.OrdinalIgnoreCase));
                        if (found.Id != 0)
                            client.RemoveFriend(found.Id);
                        else
                            controller.AddChatMessage($"{target} is not on your friends list.", ChatManager.GetChannelColor(ChatMessageType.System), ChatMessageType.System);
                    }
                    else
                        controller.AddChatMessage("Usage: /friends remove <name>", ChatManager.GetChannelColor(ChatMessageType.System), ChatMessageType.System);
                    return true;
                case "clear":
                case "remove_all":
                    client.Session.SendAction(new GameActionRemoveAllFriends());
                    return true;
                default:
                    controller.AddChatMessage("Usage: /friends <list|add|remove|clear> [name]", ChatManager.GetChannelColor(ChatMessageType.System), ChatMessageType.System);
                    return true;
            }
        }

        private bool HandleSquelchSlashCommand(HudController controller, string[] parts, bool squelch)
        {
            if (client == null || client.Session.State != ClientSessionState.InWorld)
                return true;

            if (parts.Length < 2)
            {
                var list = client.Social.GetSquelchedCharacters();
                if (list.Length == 0)
                    controller.AddChatMessage("You are not squelching anyone.", ChatManager.GetChannelColor(ChatMessageType.Broadcast), ChatMessageType.Broadcast);
                else
                {
                    var names = new List<string>(list.Length);
                    for (var i = 0; i < list.Length; i++)
                        names.Add(list[i].Info.Name);
                    controller.AddChatMessage("Squelched: " + string.Join(", ", names), ChatManager.GetChannelColor(ChatMessageType.Broadcast), ChatMessageType.Broadcast);
                }
                return true;
            }

            var accountScope = parts[1].Equals("-account", StringComparison.OrdinalIgnoreCase);
            var startIdx = accountScope ? 2 : 1;
            if (parts.Length <= startIdx)
            {
                controller.AddChatMessage("Usage: /squelch [-account] <name> | /unsquelch [-account] <name>", ChatManager.GetChannelColor(ChatMessageType.System), ChatMessageType.System);
                return true;
            }

            var name = string.Join(' ', parts, startIdx, parts.Length - startIdx);
            if (accountScope)
                client.SetAccountSquelch(squelch, name);
            else
            {
                uint charId = 0;
                var existing = Array.Find(client.Social.GetSquelchedCharacters(), s => string.Equals(s.Info.Name, name, StringComparison.OrdinalIgnoreCase));
                if (existing.CharacterId != 0)
                    charId = existing.CharacterId;
                else if (FindObjectByName(name) is KnownObject obj)
                    charId = obj.Id;
                client.SetCharacterSquelch(squelch, charId, name);
            }
            return true;
        }

        private bool HandleTitleSlashCommand(HudController controller, string[] parts)
        {
            if (client == null || client.Session.State != ClientSessionState.InWorld)
                return true;

            var titles = hud?.CharacterSheet.Titles;
            if (parts.Length < 2 || parts[1].Equals("list", StringComparison.OrdinalIgnoreCase))
            {
                if (titles == null || titles.Count == 0)
                    controller.AddChatMessage("You have no titles.", ChatManager.GetChannelColor(ChatMessageType.Broadcast), ChatMessageType.Broadcast);
                else
                {
                    var labels = new List<string>(titles.Count);
                    for (var i = 0; i < titles.Count; i++)
                        labels.Add($"{titles[i].TitleId}: {titles[i].Name}");
                    controller.AddChatMessage("Titles: " + string.Join(", ", labels), ChatManager.GetChannelColor(ChatMessageType.Broadcast), ChatMessageType.Broadcast);
                }
                return true;
            }

            var query = string.Join(' ', parts, 1, parts.Length - 1);
            if (uint.TryParse(query, out var parsedId))
            {
                client.SetDisplayTitle(parsedId);
                return true;
            }

            if (titles != null)
            {
                for (var i = 0; i < titles.Count; i++)
                    if (string.Equals(titles[i].Name, query, StringComparison.OrdinalIgnoreCase))
                    {
                        client.SetDisplayTitle(titles[i].TitleId);
                        return true;
                    }
            }

            controller.AddChatMessage($"Unknown title '{query}'. Use /title list to see available titles.", ChatManager.GetChannelColor(ChatMessageType.System), ChatMessageType.System);
            return true;
        }

        private bool HandleEnduranceSlashCommand(HudController controller)
        {
            if (client == null)
                return true;

            var end = GetEffectiveAttribute(client.Character, PropertyAttribute.Endurance, 10);
            var vitals = ComputeVitals(client.Character, options.Features.ShowHungerTicks);
            controller.AddChatMessage(
                $"Endurance: {end} | Health: {vitals.Health}/{vitals.MaxHealth} | Stamina: {vitals.Stamina}/{vitals.MaxStamina}",
                ChatManager.GetChannelColor(ChatMessageType.Broadcast),
                ChatMessageType.Broadcast);
            return true;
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

        private void StepPortalTransition(TerrainViewerContext ctx, double dt, bool worldLoadingOrTeleporting, bool logOffDue = false)
        {
            var inputs = new TeleportInputs
            {
                WorldTeleportInProgress = worldLoadingOrTeleporting,
                LogOffDue = logOffDue,
                GameViewDistance = ctx.GameViewDistance,
                PortalAnimFrame = ctx.PortalAnimFrame
            };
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
                        hud?.CancelAttackCharge();
                        hud?.AddChatMessage("In Portal Space", new UiColor(200, 175, 255, 255));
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
                        logoffFadePending = false;
                        break;
                }
            }

            var wasPortalVisible = inPortalSpace;
            inPortalSpace = teleportAnim.PortalSpaceVisible;
            if (inPortalSpace != wasPortalVisible)
                client?.Motion.SetDisabled(inPortalSpace);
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

        private void UpdateEnteringWorld(double dt, TerrainViewerContext ctx)
        {
            if (!enterSwitchedToPortal && client != null && (client.Objects.Player != null || client.Session.IsTeleporting || client.Session.State == ClientSessionState.InWorld))
            {
                enterSwitchedToPortal = true;
                hud = CreateHudController(enteringCharacterName ?? "Character");
                ctx.SetScreen(hud, renderWorld: true, activeHud: hud);
                StepPortalTransition(ctx, 0.0, worldLoadingOrTeleporting: true);
            }

            if (enterSwitchedToPortal)
            {
                if (!earlyStreamStarted && client != null && client.Objects.Player is KnownObject earlyPlayer && earlyPlayer.Position.IsInWorld)
                {
                    earlyStreamStarted = true;
                    ctx.StreamWorldAround(earlyPlayer.Position.Cell, KnownObjectBridge.ToWorldOrigin(earlyPlayer.Position));
                }
                StepPortalTransition(ctx, dt, worldLoadingOrTeleporting: true);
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

                var message = FormatLoginRejection("Enter world failed", task.Exception);
                if (client != null && client.Session.State == ClientSessionState.CharacterSelect && client.Session.Characters is GameMessageCharacterList charList)
                {
                    if (!enterSwitchedToPortal && pregame != null)
                    {
                        phase = Phase.CharacterSelect;
                        pregame.DismissModal();
                        pregame.ShowDialog("Character Error", message);
                    }
                    else
                    {
                        EnterCharacterSelect(ctx, charList, allowAutoEnter: false);
                        pregame?.ShowDialog("Character Error", message);
                    }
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

            hud.Journal.LoadFromFile(BuildJournalFilePath(charName));
            if (preferences != null)
            {
                hud.Options.LoadPreferences(preferences);
                hud.Keyboard.LoadFromPreferences(preferences);
                ctx.ApplyPreferences(preferences);
                client.Motion.SetUseMouseTurning(preferences.TurnWithTheMouse);
            }

            DrainInboundMessages(ctx);
            client.Motion.Tick();
            client.Motion.CopySnapshots(physicsSnapshots);

            if (physicsSnapshots.TryGetValue(client.Objects.PlayerId, out var playerSnap))
                SnapPlayerBody(ctx, playerSnap.Position, playerSnap.TeleportSequence, playerSnap.ForcePositionSequence, playerSnap.Grounded);
            else if (client.Objects.Player is KnownObject player && player.Position.IsInWorld)
                SnapPlayerBody(ctx, player.Position, player.TeleportSequence, player.Physics.Sequences.ForcePosition, grounded: true);

            SyncLiveSky(ctx, force: true);

            if (options.Verbose)
                Console.WriteLine($"Entered world as '{hud.CharacterName}' at cell 0x{playerBody.CellId:X8}.");
        }

        private void UpdateInWorld(double dt, TerrainViewerContext ctx)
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

            var waitForWorld = teleportAnim.State == TeleportAnimState.Tunnel && ctx.HasPendingWorldLoad;
            var loadingOrTeleporting = client.Session.IsTeleporting || !playerBodyInitialized || waitForWorld;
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
                    playerBody.SyncFromWorld(playerSnap.ResolvedCellId, new Vector3(interpLocal.X + dxBlock, interpLocal.Y + dyBlock, interpLocal.Z), interpRot, playerSnap.Grounded);
                }
            }
            else if (!hasPhysicsWorld && player != null && player.Position.IsInWorld && (!playerBodyInitialized || player.TeleportSequence != lastPlayerTeleportSeq))
                SnapPlayerBody(ctx, player.Position, player.TeleportSequence, player.Physics.Sequences.ForcePosition, grounded: true);

            if (selectedTargetId != 0 && !client.Objects.TryGet(selectedTargetId, out _))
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

            if (hud.IsChargingAttack && !IsPlayerInReadyPosition())
            {
                queuedAttack = null;
                client.Combat.CancelAttack();
                hud.CancelAttackCharge();
            }

            bridge.Sync(allObjects, hasPhysicsWorld ? physicsSnapshots : null, interpAlpha);
            if (!hasPhysicsWorld)
                bridge.UpdateInterpolators(dt, client.Objects.PlayerId);

            if (playerBodyInitialized && bridge.TryGetVisual(client.Objects.PlayerId, out var playerVisual) && !ReferenceEquals(playerVisual, attachedPlayerVisual))
            {
                playerVisual.IsLocalPlayer = true;
                attachedPlayerVisual = playerVisual;
                ctx.SetPlayer(playerBody, playerVisual);
            }

            ctx.SyncAnimatedObjects(bridge.RootObjects);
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

        private void SnapPlayerBody(TerrainViewerContext ctx, WorldPosition pos, ushort teleportSeq, ushort forceSeq, bool grounded)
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

        private void ApplyForcedPlayerPosition(TerrainViewerContext ctx, WorldPosition pos, ushort forceSeq, bool grounded)
        {
            var prevWorld = playerBody.WorldOrigin;
            var wasIndoor = DatWorldCollision.IsIndoor(playerBody.CellId);
            lastPlayerForceSeq = forceSeq;
            playerBody.SyncFromWorld(pos.Cell, pos.Frame.Origin, pos.Frame.Orientation, grounded);
            ctx.SyncPlayerPosition(playerBody);
            ctx.StreamWorldAround(playerBody.CellId, playerBody.WorldOrigin);
            ctx.ReseedCameraIfFar(playerBody, prevWorld, wasIndoor || DatWorldCollision.IsIndoor(pos.Cell));
        }

        private void DrainInboundMessages(TerrainViewerContext ctx)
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

                    // Retail gmCCommunicationSystem::DoSquelchQuery filters speech/tells/emotes/rooms from squelched players.
                    if (IsIncomingChatSquelched(chat))
                        continue;

                    var resolvedType = ResolveChatMessageType(chat);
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
                switch ((GameMessageOpcode)msg.Opcode)
                {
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
                            if (env.Change == EnvironChangeType.BlackFog2 && hud != null)
                                hud.RadarBlank = true;
                            else if (env.Change == EnvironChangeType.Clear && hud != null)
                                hud.RadarBlank = false;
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
                            openedCorpses.Remove(deletedObj.ObjectId);
                        break;

                    case GameMessageOpcode.InventoryRemoveObject:
                    case GameMessageOpcode.SetStackSize:
                        inventorySyncDirty = true;
                        break;

                    case GameMessageOpcode.PlayerKilled:
                        if (msg.TryRead(out GameMessagePlayerKilled pk)
                            && pk.VictimId != client.Objects.PlayerId
                            && pk.KillerId != client.Objects.PlayerId
                            && !string.IsNullOrWhiteSpace(pk.Text))
                            hud?.AddChatMessage(pk.Text, ChatManager.GetChannelColor(ChatMessageType.Broadcast), ChatMessageType.Broadcast);
                        break;

                    case GameMessageOpcode.GameEvent:
                        switch (msg.EventType())
                        {
                            case GameEventType.UpdateHealth:
                                if (msg.TryReadEvent(out GameEventUpdateHealth hp) && hp.ObjectId == selectedTargetId && hud != null)
                                    hud.TargetHealthFraction = hp.Health;
                                break;
                            case GameEventType.QueryItemManaResponse:
                                if (msg.TryReadEvent(out GameEventQueryItemManaResponse itemMana) && itemMana.ObjectId == selectedTargetId && hud != null)
                                    hud.TargetItemManaFraction = itemMana.Success ? Math.Clamp(itemMana.Mana, 0f, 1f) : null;
                                break;
                            case GameEventType.AttackerNotification:
                                if (msg.TryReadEvent(out GameEventAttackerNotification atk))
                                {
                                    var line = CombatMessageFormatter.FormatAttackerNotification(atk.DefenderName, atk.DamageType, atk.Percent, atk.Damage, atk.CriticalHit, atk.AttackConditions);
                                    hud?.AddChatMessage(line, ChatManager.GetChannelColor((ChatMessageType)22), (ChatMessageType)22);
                                }
                                break;
                            case GameEventType.DefenderNotification:
                                if (msg.TryReadEvent(out GameEventDefenderNotification def))
                                {
                                    var line = CombatMessageFormatter.FormatDefenderNotification(def.AttackerName, def.DamageType, def.Percent, def.Damage, (uint)def.Location, def.CriticalHit, def.AttackConditions);
                                    hud?.AddChatMessage(line, ChatManager.GetChannelColor((ChatMessageType)21), (ChatMessageType)21);
                                    RecordAttackerAndAutoTarget(def.AttackerName);
                                }
                                break;
                            case GameEventType.EvasionAttackerNotification:
                                if (msg.TryReadEvent(out GameEventEvasionAttackerNotification evAtk))
                                    hud?.AddChatMessage(CombatMessageFormatter.FormatEvasionAttacker(evAtk.DefenderName), ChatManager.GetChannelColor((ChatMessageType)22), (ChatMessageType)22);
                                break;
                            case GameEventType.EvasionDefenderNotification:
                                if (msg.TryReadEvent(out GameEventEvasionDefenderNotification evDef))
                                {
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
                                    queuedAttack = null;
                                    client.Combat.CancelAttack();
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
                                // Retail freezes the powerbar at requestedAttackPower when the swing commences.
                                if (hud != null && !hud.IsChargingAttack)
                                    hud.FreezeAttackPowerBar(lastSentAttackPower);
                                break;
                            case GameEventType.AttackDone:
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
                                    openedCorpses.Add(viewed.ContainerId);
                                    inventorySyncDirty = true;
                                }
                                break;
                            case GameEventType.CloseGroundContainer:
                                if (msg.TryReadEvent(out GameEventCloseGroundContainer closed)
                                    && (closed.ContainerId == openGroundContainerId || closed.ContainerId == 0))
                                {
                                    openGroundContainerId = 0;
                                    activeGroundContainerId = 0;
                                    hud?.CloseGroundContainer(notify: false);
                                }
                                break;
                            case GameEventType.InventoryPutObjInContainer:
                            case GameEventType.WieldObject:
                            case GameEventType.InventoryPutObjectIn3D:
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
                            default:
                                if (data.Length > 16 && BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(12)) == TreasureMapState.GameEventId)
                                    hud?.ApplyTreasureMapEvent(data.Slice(16));
                                break;
                        }
                        break;
                }
            }
        }

        private void HandleSoundMessage(TerrainViewerContext ctx, uint objectId, Sound soundType, float volume)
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

        private void HandlePlayEffectMessage(TerrainViewerContext ctx, uint objectId, PlayScript scriptType, float mod)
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

        private void HandlePlayScriptIdMessage(TerrainViewerContext ctx, uint objectId, uint scriptId)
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

        private void SyncLiveSky(TerrainViewerContext ctx, bool force)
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

            var serverTime = client.Session.Connection.ServerTime;
            if (!force && !(firstSync && serverTime.HasValue) && lastSkySyncSeconds >= 0.0 && persistentAtDay == lastPersistentAtDay && inWorldSeconds - lastSkySyncSeconds < 0.5)
                return;

            if (serverTime is double t)
            {
                var (dayGroup, phase) = SkyState.ComputeDayGroupAndPhase(region, t);
                if (!force && !firstSync && dayGroup == lastSkyDayGroup && persistentAtDay == lastPersistentAtDay && MathF.Abs(phase - lastSkyPhase) < 0.0002f)
                {
                    lastSkySyncSeconds = inWorldSeconds;
                    return;
                }

                lastSkySyncSeconds = inWorldSeconds;
                lastSkyDayGroup = dayGroup;
                lastSkyPhase = phase;
                lastPersistentAtDay = persistentAtDay;
                ctx.UpdateSky(dayGroup, phase, persistentAtDay ? 0.5f : null);
            }
            else if (force || firstSync)
            {
                lastSkySyncSeconds = inWorldSeconds;
                lastPersistentAtDay = persistentAtDay;
                ctx.UpdateSky(0, 0.5f, persistentAtDay ? 0.5f : null);
            }
        }

        private int lastCoordNsTenths = int.MinValue;
        private int lastCoordEwTenths = int.MinValue;
        private string cachedCoordText = string.Empty;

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

        private void SyncHudState(TerrainViewerContext ctx, KnownObject[] allObjects, KnownObject player, double now)
        {
            var vitals = ComputeVitals(client.Character, options.Features.ShowHungerTicks);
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

            var charVer = client.Character.Version;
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
            hud.AdvancedCombatUi = client.Character.HasOption(CharacterOptions1.AdvancedCombatUI);
            hud.AutoRepeatAttackOption = client.Character.HasOption(CharacterOptions1.AutoRepeatAttack);
            hud.AutoTargetOption = client.Character.HasOption(CharacterOptions1.AutoTarget);
            hud.KeepTargetInViewOption = client.Character.HasOption(CharacterOptions1.ViewCombatTarget);
            hud.ShowSpellDurations = client.Character.HasOption(CharacterOptions1.SpellDuration);
            hud.StayInChatMode = client.Character.HasOption(CharacterOptions1.StayInChatMode);
            hud.Chat.ShowTimestamps = client.Character.HasOption(CharacterOptions2.TimeStamp);
            var allegRefreshVer = client.Character.AllegianceRefreshVersion;
            if (allegRefreshVer != lastAllegianceRefreshVersion)
            {
                lastAllegianceRefreshVersion = allegRefreshVer;
                client.SetAllegiancePanelOpen(true);
            }
            hud.SecondsSinceLastServerPacket = Math.Max(0.0, inWorldSeconds - lastServerPacketTime);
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
                hud.AddChatMessage(fb.Text, fb.Color, ChatMessageType.System);
                if (fb.Notice)
                    hud.AddScreenNotice(fb.Text, fb.Color);
            }

            if (openGroundContainerId != 0)
            {
                if (!client.Objects.TryGet(openGroundContainerId, out var gc)
                    || (gc.Position.IsInWorld && Vector3.DistanceSquared(playerOrigin, ResolveObjectOrigin(gc)) > 8.5f * 8.5f))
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
            if (inventorySyncDirty || characterChanged || now - lastInventorySyncTime >= 0.5)
            {
                inventorySyncDirty = false;
                lastCharacterVersion = charVer;
                lastInventorySyncTime = now;

                var name = client.Character.GetString(PropertyString.Name) ?? player?.Name;
                if (!string.IsNullOrEmpty(name))
                    hud.CharacterName = name;

                var strength = GetEffectiveAttribute(client.Character, PropertyAttribute.Strength, 100);
                var encumbrance = client.Character.GetInt(PropertyInt.EncumbranceVal) ?? 0;
                var encumberAugs = (uint)Math.Max(0, client.Character.GetInt(PropertyInt.AugmentationIncreasedCarryingCapacity) ?? 0);
                var capacity = MovementRules.GetBurdenCapacity((uint)Math.Max(0, strength), encumberAugs, options.Features.EncumbranceStrengthBonus);
                var burdenPct = capacity > 0f ? Math.Clamp((int)MathF.Floor(encumbrance * 100f / capacity), 0, 300) : 0;
                hud.BurdenPercent = burdenPct;
                // Retail CPlayerSystem::OnLoadChanged emits encumbrance warnings when crossing 100% / 200% thresholds.
                var encTier = burdenPct >= 200 ? 2 : burdenPct >= 100 ? 1 : 0;
                if (lastEncumbranceTier >= 0 && encTier > lastEncumbranceTier)
                {
                    var encMsg = encTier >= 2 ? "You are severely encumbered!" : "You are encumbered!";
                    hud.AddChatMessage(encMsg, ChatManager.GetChannelColor(ChatMessageType.System), ChatMessageType.System);
                }
                lastEncumbranceTier = encTier;
                hud.AetheriaSlotsMask = client.Character.GetInt((PropertyInt)0x142) ?? 0;

                if (characterChanged)
                    hud.ClearAwaitingStatRaise();

                var vitaeMult = client.Character.Vitae is Enchantment ve && ve.StatModValue > 0f ? ve.StatModValue : 1f;
                var deathLvl = client.Character.GetInt(PropertyInt.DeathLevel) ?? 0;
                var charLvl = client.Character.GetInt(PropertyInt.Level) ?? 1;
                var vitaePool = client.Character.GetInt(PropertyInt.VitaeCpPool) ?? 0;
                hud.UpdateVitae(vitaeMult, deathLvl, charLvl, vitaePool);

                SyncInventoryAndSpells();
                SyncCharacterSheet();
                SyncEnchantments();
                lastEnchantSyncTime = now;
            }
            else if (now - lastEnchantSyncTime >= 0.25)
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
            if (charVer != lastContractCharacterVersion || now - lastContractSyncTime >= 0.5)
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

        private void SyncPaperdollPreview(TerrainViewerContext ctx, KnownObject player)
        {
            if (inPortalSpace || player == null)
            {
                ctx.SetCharacterPreview(default);
                return;
            }

            if (hud.IsBarberViewportActive)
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
                    return;
                }
            }

            if (!hud.IsPaperdollViewportActive
                || !bridge.TryGetVisual(client.Objects.PlayerId, out var playerVisual)
                || playerVisual.SetupId == 0)
            {
                ctx.SetCharacterPreview(default);
                return;
            }

            var heritage = (HeritageGroup)(client.Character.GetInt(PropertyInt.HeritageGroup) ?? 0);
            ctx.SetCharacterPreview(new CharacterPreviewState(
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
                MotionTableId: player.Physics.MotionTableId ?? 0));
        }

        private void PushMovementStats(TerrainViewerContext ctx, int currentStamina, MotionStance stance)
        {
            var runSkill = ComputeEffectiveSkill(client.Character, Skill.Run, fallback: 20);
            var jumpSkill = ComputeEffectiveSkill(client.Character, Skill.Jump, fallback: 20);
            var strength = GetEffectiveAttribute(client.Character, PropertyAttribute.Strength, 100);
            var encumbrance = client.Character.GetInt(PropertyInt.EncumbranceVal) ?? 0;
            var encumberAugs = (uint)Math.Max(0, client.Character.GetInt(PropertyInt.AugmentationIncreasedCarryingCapacity) ?? 0);
            var capacity = MovementRules.GetBurdenCapacity((uint)Math.Max(0, strength), encumberAugs, options.Features.EncumbranceStrengthBonus);
            var burdenLoad = capacity > 0f ? encumbrance / capacity : 0f;
            var runByDefault = client.Character.HasOption(CharacterOptions1.ToggleRun);
            ctx.UpdateMovementStats(runSkill, jumpSkill, currentStamina, burdenLoad, stance, runByDefault);
        }

        private void SyncInventoryAndSpells()
        {
            var playerId = client.Objects.PlayerId;
            if (playerId == 0)
                return;

            var mainItems = new List<HudItemEntry>();
            var mainContents = client.Objects.GetContainerItems(playerId);
            for (var i = 0; i < mainContents.Count; i++)
                mainItems.Add(ToHudItemEntry(mainContents[i], mainContents[i].Id == selectedTargetId, i));

            var packs = new List<HudItemEntry>();
            var packContents = new Dictionary<uint, IReadOnlyList<HudItemEntry>>();
            var subPacks = client.Objects.GetSubContainers(playerId);
            for (var i = 0; i < subPacks.Count; i++)
            {
                var pack = subPacks[i];
                var itemsInPack = client.Objects.GetContainerItems(pack.Id);
                var list = new List<HudItemEntry>(itemsInPack.Count);
                for (var j = 0; j < itemsInPack.Count; j++)
                    list.Add(ToHudItemEntry(itemsInPack[j], itemsInPack[j].Id == selectedTargetId, j));
                packContents[pack.Id] = list;
                packs.Add(ToHudItemEntry(pack, pack.Id == selectedTargetId, i, itemsInPack.Count));
            }
            hud.SetInventoryContents(playerId, mainItems, packs, packContents);

            var equippedEntries = new List<HudItemEntry>();
            foreach (var item in client.Objects.GetWielded(playerId))
                equippedEntries.Add(ToHudItemEntry(item, item.Id == selectedTargetId));
            hud.SetEquippedItems(equippedEntries);

            if (openGroundContainerId != 0 && client.Objects.TryGet(openGroundContainerId, out var rootGc))
            {
                var gcSubs = client.Objects.GetSubContainers(openGroundContainerId);
                if (activeGroundContainerId != openGroundContainerId && !gcSubs.Exists(s => s.Id == activeGroundContainerId))
                    activeGroundContainerId = openGroundContainerId;
                var activeId = activeGroundContainerId != 0 ? activeGroundContainerId : openGroundContainerId;
                var subEntries = new List<HudItemEntry>(gcSubs.Count);
                for (var i = 0; i < gcSubs.Count; i++)
                {
                    var subItems = client.Objects.GetContainerItems(gcSubs[i].Id);
                    subEntries.Add(ToHudItemEntry(gcSubs[i], gcSubs[i].Id == selectedTargetId, i, subItems.Count));
                }

                var gcItems = client.Objects.GetContainerItems(activeId);
                var itemEntries = new List<HudItemEntry>(gcItems.Count);
                for (var i = 0; i < gcItems.Count; i++)
                    itemEntries.Add(ToHudItemEntry(gcItems[i], gcItems[i].Id == selectedTargetId, i));

                var rootEntry = ToHudItemEntry(rootGc, rootGc.Id == selectedTargetId, 0, client.Objects.GetContainerItems(openGroundContainerId).Count);
                hud.SetGroundContainer(openGroundContainerId, rootEntry, activeId, subEntries, itemEntries);
            }

            var spellTable = DatManager.PortalDat?.SpellTable;
            var shortcuts = client.Character.GetShortcuts();
            var hudShortcuts = new List<HudShortcutEntry>(shortcuts.Length);
            foreach (var sc in shortcuts)
            {
                if (sc.Index >= 9)
                    continue;
                if (sc.ObjectId != 0 && client.Objects.TryGet(sc.ObjectId, out var scObj))
                {
                    var w = scObj.Weenie;
                    var isSelfPack = sc.ObjectId == playerId;
                    hudShortcuts.Add(new HudShortcutEntry
                    {
                        SlotIndex = (int)sc.Index,
                        ObjectId = sc.ObjectId,
                        Name = w.Name ?? $"Item 0x{sc.ObjectId:X8}",
                        Icon = isSelfPack
                            ? new ItemIconSpec(0, IsPlayer: true)
                            : new ItemIconSpec(w.IconId, w.IconUnderlayId ?? 0, w.IconOverlayId ?? 0, w.Type, w.UiEffects ?? UiEffects.Undef),
                        StackCount = Math.Max(1, (int)scObj.StackSize)
                    });
                }
                else if (sc.SpellId != 0 && spellTable != null && spellTable.Spells.TryGetValue(sc.SpellId & 0xFFFFu, out var sb))
                {
                    hudShortcuts.Add(new HudShortcutEntry
                    {
                        SlotIndex = (int)sc.Index,
                        SpellId = sc.SpellId,
                        Name = sb.Name ?? $"Spell {sc.SpellId}",
                        Icon = new ItemIconSpec(sb.Icon)
                    });
                }
            }
            hud.SetToolbarShortcuts(hudShortcuts);

            if (selectedTargetId != 0 && client.Objects.TryGet(selectedTargetId, out var selectedObj))
                hud.SetSelectedItemDetails(selectedObj.Id, Math.Max(1, (int)selectedObj.StackSize), updateManaFraction: false);

            var spellIds = client.Character.GetSpells();
            if (spellTable != null)
            {
                var spells = new List<SpellbookEntry>(spellIds.Length);
                foreach (var spellId in spellIds)
                {
                    if (spellTable.Spells.TryGetValue(spellId & 0xFFFFu, out var sb))
                    {
                        spells.Add(new SpellbookEntry
                        {
                            SpellId = spellId,
                            Name = sb.Name ?? $"Spell {spellId}",
                            Description = sb.Desc ?? string.Empty,
                            School = sb.School,
                            Level = SpellFormulaResolver.GetSpellLevel(sb),
                            IconId = sb.Icon,
                            ManaCost = sb.BaseMana,
                            DisplayOrder = sb.DisplayOrder,
                            Bitfield = sb.Bitfield,
                            TargetType = SpellFormulaResolver.GetSpellTargetType(sb)
                        });
                    }
                }
                spells.Sort((a, b) =>
                {
                    var cmp = a.DisplayOrder.CompareTo(b.DisplayOrder);
                    return cmp != 0 ? cmp : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
                });
                hud.SetSpellbookEntries(spells);
            }

            hud.SpellbookFilterMask = client.Character.SpellbookFilters;
            hud.SetSpellBars(client.Character.GetSpellBars());
            SyncSpellComponentsAndEndowment(playerId, spellTable);
            hud.Vendor.PlayerPyreals = CountCarriedPyreals(playerId);
        }

        private int CountCarriedPyreals(uint playerId)
        {
            long total = 0;
            void Scan(IReadOnlyList<KnownObject> items)
            {
                foreach (var obj in items)
                    if ((obj.Weenie.Type & ItemType.Money) != 0)
                        total += Math.Max(1, obj.StackSize);
            }
            Scan(client.Objects.GetContainerItems(playerId));
            foreach (var pack in client.Objects.GetSubContainers(playerId))
                Scan(client.Objects.GetContainerItems(pack.Id));
            return (int)Math.Min(total, int.MaxValue);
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
                    Icon = new ItemIconSpec(wd.IconId, wd.IconUnderlayId ?? 0, wd.IconOverlayId ?? 0, wd.Type, wd.UiEffects ?? UiEffects.Undef),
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

        private void OnItemDroppedOnVendor(HudItemDragPayload payload)
        {
            if (hud == null || client == null || !hud.Vendor.IsOpen || payload.Item == null)
                return;
            if (!IsObjectOwnedByPlayer(payload.Item.ObjectId) || !client.Objects.TryGet(payload.Item.ObjectId, out var known))
                return;

            if (ObjectTable.IsContainerObject(known))
            {
                var children = client.Objects.GetContainerItems(known.Id);
                if (children.Count > 0)
                {
                    EnqueueFeedback($"Selling contents of {known.Name}", isError: false);
                    foreach (var child in children)
                        if (!ObjectTable.IsContainerObject(child))
                            TryAddItemToVendorSellBasket(child);
                    return;
                }
            }

            var stack = Math.Max(1, (int)known.StackSize);
            if (payload.SplitAmount > 0 && payload.SplitAmount < stack)
            {
                EnqueueFeedback("Split the stack in your backpack before selling a partial stack.");
                return;
            }

            TryAddItemToVendorSellBasket(known, feedbackOnReject: true);
        }

        private void TryAddItemToVendorSellBasket(KnownObject known, bool feedbackOnReject = false)
        {
            var w = known.Weenie;
            var hasMagic = (w.UiEffects ?? UiEffects.Undef).HasFlag(UiEffects.Magical);
            var stack = Math.Max(1, (int)known.StackSize);
            var totalVal = (int)known.Value;
            var unitVal = stack > 1 ? totalVal / stack : totalVal;
            if (!hud.Vendor.AcceptsItemForSale(w.Type, unitVal, hasMagic))
            {
                if (feedbackOnReject)
                    EnqueueFeedback($"{hud.Vendor.VendorName} does not buy {known.Name}.");
                return;
            }

            if (hud.Vendor.SellBasket.Exists(s => s.ObjectId == known.Id))
                return;

            hud.Vendor.SellBasket.Add(new VendorBasketEntry
            {
                ObjectId = known.Id,
                Name = known.Name,
                Icon = ToHudItemEntry(known, selected: false).Icon,
                UnitValue = unitVal,
                Count = stack,
                MaxCount = stack,
                IsTradeNote = (w.Type & ItemType.PromissoryNote) != 0
            });
            hud.SelectVendorTab(2);
        }

        private void FillVendorComponents()
        {
            if (hud == null || client == null || !hud.Vendor.IsOpen)
                return;

            var added = 0;
            foreach (var comp in hud.SpellComponents)
            {
                var need = comp.DesiredCount - comp.OwnedCount;
                if (need <= 0)
                    continue;
                var stock = hud.Vendor.StockItems.Find(s => s.WeenieClassId == comp.WeenieClassId);
                if (stock == null)
                    continue;

                var cap = stock.StockAmount > 0 ? Math.Min(5000, stock.StockAmount) : 5000;
                var existing = hud.Vendor.BuyBasket.Find(b => b.ObjectId == stock.ObjectId);
                if (existing != null)
                    existing.Count = Math.Clamp(existing.Count + need, 1, cap);
                else
                    hud.Vendor.BuyBasket.Add(new VendorBasketEntry
                    {
                        ObjectId = stock.ObjectId,
                        Name = stock.Name,
                        Icon = stock.Icon,
                        UnitValue = stock.UnitValue,
                        Count = Math.Clamp(need, 1, cap),
                        MaxCount = cap,
                        IsTradeNote = stock.IsTradeNote
                    });
                added++;
            }

            if (added > 0)
            {
                hud.SelectVendorTab(1);
                EnqueueFeedback($"Added {added} component type(s) to buy list.", isError: false);
            }
            else
                EnqueueFeedback("No needed spell components found at this vendor.", isError: false);
        }

        private void SyncTradeState()
        {
            if (hud == null || client == null)
                return;

            var t = hud.Trade;
            if (!client.Trade.IsOpen)
            {
                if (t.Visible)
                {
                    t.Reset();
                    t.Visible = false;
                }
                return;
            }

            t.Visible = true;
            t.PartnerName = client.Objects.TryGet(client.Trade.PartnerId, out var partner) ? partner.Name : "Player";

            var clearedVer = client.Trade.AcceptanceClearedVersion;
            if (clearedVer != lastTradeAcceptanceClearedVersion)
            {
                lastTradeAcceptanceClearedVersion = clearedVer;
                t.Reset();
                return;
            }

            t.SelfAccepted = client.Trade.HasAccepted;
            t.PartnerAccepted = client.Trade.PartnerHasAccepted;

            t.SelfItems.Clear();
            foreach (var id in client.Trade.GetOwnItems())
                if (client.Objects.TryGet(id, out var ownObj))
                    t.SelfItems.Add(ToHudItemEntry(ownObj, selected: false));

            t.PartnerItems.Clear();
            foreach (var id in client.Trade.GetPartnerItems())
                if (client.Objects.TryGet(id, out var pObj))
                    t.PartnerItems.Add(ToHudItemEntry(pObj, selected: false));
        }

        private void SyncSpellComponentsAndEndowment(uint playerId, ACE.DatLoader.FileTypes.SpellTable spellTable)
        {
            var desired = client.Character.GetDesiredComponents();
            var ownedByWcid = new Dictionary<uint, (string Name, ItemIconSpec Icon, int Count, uint SampleId)>();

            void ScanContainer(IReadOnlyList<KnownObject> items)
            {
                foreach (var obj in items)
                {
                    if ((obj.Weenie.Type & ItemType.SpellComponents) == 0)
                        continue;

                    var wcid = obj.Weenie.ClassId;
                    var stack = Math.Max(1, (int)obj.StackSize);
                    if (ownedByWcid.TryGetValue(wcid, out var cur))
                        ownedByWcid[wcid] = (cur.Name, cur.Icon, cur.Count + stack, cur.SampleId);
                    else
                    {
                        var w = obj.Weenie;
                        var icon = new ItemIconSpec(w.IconId, w.IconUnderlayId ?? 0, w.IconOverlayId ?? 0, w.Type, w.UiEffects ?? UiEffects.Undef);
                        ownedByWcid[wcid] = (w.Name ?? $"Component {wcid}", icon, stack, obj.Id);
                    }
                }
            }

            ScanContainer(client.Objects.GetContainerItems(playerId));
            foreach (var pack in client.Objects.GetSubContainers(playerId))
                ScanContainer(client.Objects.GetContainerItems(pack.Id));

            var compEntries = new List<SpellComponentEntry>(ownedByWcid.Count);
            foreach (var (wcid, info) in ownedByWcid)
            {
                compEntries.Add(new SpellComponentEntry
                {
                    WeenieClassId = wcid,
                    Name = info.Name,
                    Category = ClassifyComponentCategory(info.Name),
                    Icon = info.Icon,
                    OwnedCount = info.Count,
                    DesiredCount = (int)desired.GetValueOrDefault(wcid),
                    SampleObjectId = info.SampleId
                });
            }
            hud.SetSpellComponents(compEntries);

            HudEndowmentInfo? endowment = null;
            if (spellTable != null)
            {
                foreach (var item in client.Objects.GetWielded(playerId))
                {
                    if ((item.WieldLocation & EquipMask.Held) == 0
                        || (item.Weenie.Type & ItemType.Caster) == 0
                        || item.Weenie.SpellId is not ushort endowSpellId
                        || endowSpellId == 0)
                        continue;
                    if (!spellTable.Spells.TryGetValue(endowSpellId, out var endowSpell))
                        continue;

                    var w = item.Weenie;
                    endowment = new HudEndowmentInfo(
                        item.Id,
                        w.Name ?? "Caster",
                        endowSpellId,
                        endowSpell.Name ?? $"Spell {endowSpellId}",
                        endowSpell.Icon,
                        new ItemIconSpec(w.IconId, w.IconUnderlayId ?? 0, w.IconOverlayId ?? 0, w.Type, w.UiEffects ?? UiEffects.Undef),
                        SpellFormulaResolver.GetSpellTargetType(endowSpell),
                        (endowSpell.Bitfield & SpellFormulaResolver.SpellFlagSelfTargeted) != 0);
                    break;
                }
            }
            var ammoCount = 0;
            foreach (var worn in client.Objects.GetWielded(playerId))
                if ((worn.WieldLocation & EquipMask.MissileAmmo) != 0
                    || ((worn.WieldLocation & EquipMask.MissileWeapon) != 0 && worn.StackSize > 1))
                    ammoCount += Math.Max(1, (int)worn.StackSize);
            hud.MissileAmmoCount = ammoCount > 0 ? ammoCount : null;

            hud.CurrentEndowment = endowment;
        }

        private void SyncEnchantments()
        {
            if (hud == null || client == null)
                return;

            var spellTable = DatManager.PortalDat?.SpellTable;
            if (spellTable == null)
            {
                hud.SetActiveEnchantments(Array.Empty<HudEnchantmentEntry>());
                return;
            }

            var nowElapsed = client.ElapsedSeconds;
            var timed = client.Character.GetEnchantmentsInEffect();
            var active = new List<HudEnchantmentEntry>(timed.Length);
            foreach (var (ench, receivedAt) in timed)
            {
                // Retail EffectsPanel omits vitae and cooldowns (spellId >= 0x8000 or Cooldown flag).
                if ((ench.StatModType & (EnchantmentTypeFlags.Vitae | EnchantmentTypeFlags.Cooldown)) != 0 || ench.SpellId >= 0x8000)
                    continue;
                if (!spellTable.Spells.TryGetValue(ench.SpellId, out var sb))
                    continue;

                double? remaining = ench.Duration < 0.0
                    ? null
                    : Math.Max(0.0, (receivedAt + ench.StartTime + ench.Duration) - nowElapsed);
                active.Add(new HudEnchantmentEntry
                {
                    SpellId = ench.SpellId,
                    Layer = ench.Layer,
                    Name = sb.Name ?? $"Spell {ench.SpellId}",
                    Description = sb.Desc ?? string.Empty,
                    IconId = sb.Icon,
                    RemainingSeconds = remaining,
                    IsBeneficial = (sb.Bitfield & SpellFormulaResolver.SpellFlagBeneficial) != 0
                });
            }
            hud.SetActiveEnchantments(active);
        }

        private static uint ClassifyComponentCategory(string name)
        {
            if (string.IsNullOrEmpty(name))
                return 3;

            var table = DatManager.PortalDat?.SpellComponentsTable;
            if (table != null)
                foreach (var comp in table.SpellComponents.Values)
                    if (string.Equals(comp.Name, name, StringComparison.OrdinalIgnoreCase))
                        return comp.Category < 7 ? comp.Category : 3u;

            if (name.Contains("Scarab", StringComparison.OrdinalIgnoreCase))
                return 0;
            if (name.Contains("Taper", StringComparison.OrdinalIgnoreCase))
                return 5;
            if (name.Contains("Talisman", StringComparison.OrdinalIgnoreCase))
                return 4;
            if (name.Contains("Pea", StringComparison.OrdinalIgnoreCase))
                return 6;
            return 3;
        }

        private void ResetHostInputTracking()
        {
            lastHostInput = default;
            hadHostFocus = true;
            jumpCancelledWhileHeld = false;
            lastMouseTurnCmd = MotionCommand.Invalid;
            lastMouseTurnSpeed = 0f;
        }

        private bool OnViewerSweep(Vector3 pivotWorld, Vector3 soughtWorld, Quaternion soughtOrientation, float radius, out Vector3 realizedWorld, out uint realizedCellId)
        {
            if (phase == Phase.InWorld && client != null && client.Motion.IsAvailable)
                return client.Motion.SweepViewer(pivotWorld, soughtWorld, soughtOrientation, radius, out realizedWorld, out realizedCellId);

            realizedWorld = soughtWorld;
            realizedCellId = 0;
            return false;
        }

        private bool OnLocalViewerSweep(uint pivotCellId, Vector3 pivotLocal, Vector3 soughtLocal, Quaternion soughtOrientation, float radius, out Vector3 realizedLocal, out uint realizedCellId)
        {
            if (phase == Phase.InWorld && client != null && client.Motion.IsAvailable)
                return client.Motion.SweepViewerLocal(pivotCellId, pivotLocal, soughtLocal, soughtOrientation, radius, out realizedLocal, out realizedCellId);

            realizedLocal = soughtLocal;
            realizedCellId = 0;
            return false;
        }

        private void OnHostPlayerInput(HostPlayerInput input)
        {
            if (phase != Phase.InWorld || inPortalSpace || client == null || client.Session.State != ClientSessionState.InWorld || client.Session.IsTeleporting || !client.Motion.IsAvailable)
            {
                if (hadHostFocus && client != null && client.Motion.IsAvailable)
                {
                    client.Motion.SetMouseLeft(false);
                    client.Motion.SetMouseLook(false, MotionCommand.Invalid, 0f, false);
                    client.Motion.LoseKeyboardFocus();
                    ResetHostInputTracking();
                    hadHostFocus = false;
                }
                return;
            }

            if (!input.HasKeyboardFocus)
            {
                if (hadHostFocus)
                {
                    client.Motion.SetMouseLeft(false);
                    client.Motion.SetMouseLook(false, MotionCommand.Invalid, 0f, false);
                    client.Motion.LoseKeyboardFocus();
                    ResetHostInputTracking();
                    hadHostFocus = false;
                }
                return;
            }

            hadHostFocus = true;

            if (input.CancelJumpPressed)
            {
                client.Motion.CancelJump();
                if (input.JumpHeld)
                    jumpCancelledWhileHeld = true;
            }

            if (input.HoldRun != lastHostInput.HoldRun)
                client.Motion.SetKey(MotionCommand.HoldRun, input.HoldRun);
            if (input.HoldSidestep != lastHostInput.HoldSidestep)
                client.Motion.SetKey(MotionCommand.HoldSidestep, input.HoldSidestep);

            if (input.WalkForward != lastHostInput.WalkForward)
                client.Motion.SetKey(MotionCommand.WalkForward, input.WalkForward);
            if (input.WalkBackwards != lastHostInput.WalkBackwards)
                client.Motion.SetKey(MotionCommand.WalkBackwards, input.WalkBackwards);
            if (input.TurnLeft != lastHostInput.TurnLeft)
                client.Motion.SetKey(MotionCommand.TurnLeft, input.TurnLeft);
            if (input.TurnRight != lastHostInput.TurnRight)
                client.Motion.SetKey(MotionCommand.TurnRight, input.TurnRight);
            if (input.SideStepLeft != lastHostInput.SideStepLeft)
                client.Motion.SetKey(MotionCommand.SideStepLeft, input.SideStepLeft);
            if (input.SideStepRight != lastHostInput.SideStepRight)
                client.Motion.SetKey(MotionCommand.SideStepRight, input.SideStepRight);

            if (input.ToggleAutoRunPressed)
                client.Motion.SetKey(MotionCommand.AutoRun, true);

            var run = client.Character.HasOption(CharacterOptions1.ToggleRun) ^ input.HoldRun;
            var mouseTurnCmd = input.MouseLookActive && MathF.Abs(input.MouseTurnSpeed) >= 0.02f
                ? (input.MouseTurnSpeed > 0f ? MotionCommand.TurnRight : MotionCommand.TurnLeft)
                : MotionCommand.Invalid;
            var mouseTurnMag = mouseTurnCmd != MotionCommand.Invalid ? Math.Clamp(MathF.Abs(input.MouseTurnSpeed), 0.02f, 1.5f) : 0f;

            if (input.MouseLookActive != lastHostInput.MouseLookActive
                || mouseTurnCmd != lastMouseTurnCmd
                || MathF.Abs(mouseTurnMag - lastMouseTurnSpeed) > 1e-3f)
            {
                client.Motion.SetMouseLook(input.MouseLookActive, mouseTurnCmd, mouseTurnMag, run);
                lastMouseTurnCmd = mouseTurnCmd;
                lastMouseTurnSpeed = mouseTurnMag;
            }

            if (input.MouseLeftDown != lastHostInput.MouseLeftDown)
                client.Motion.SetMouseLeft(input.MouseLeftDown);

            if (input.JumpHeld && !lastHostInput.JumpHeld)
            {
                jumpCancelledWhileHeld = false;
                client.Motion.BeginJump();
            }
            else if (!input.JumpHeld && lastHostInput.JumpHeld)
            {
                if (!jumpCancelledWhileHeld)
                    client.Motion.CompleteJump();
                jumpCancelledWhileHeld = false;
            }

            lastHostInput = input;
        }

        private void OnWorldClick(Vector3 rayOrigin, Vector3 rayDir, WorldClickKind kind)
        {
            if (phase != Phase.InWorld || inPortalSpace || client == null || hud == null)
                return;

            var excludeId = currentContext != null && currentContext.IsFirstPerson ? client.Objects.PlayerId : 0u;
            var pickedId = WorldPicker.Pick(rayOrigin, rayDir, bridge.TrackedRootObjects, currentContext != null ? currentContext.IsObjectAdmittedInScene : null, excludeId);
            if (pickedId == 0 || !client.Objects.TryGet(pickedId, out var known))
                return;

            // Retail rejects PublicWeenieDesc UI-hidden (0x80) after winning the pick without falling through.
            if (known.Weenie.ObjectFlags.HasFlag(ObjectDescriptionFlag.UiHidden))
                return;

            if (hud.IsUseTargetMode && kind != WorldClickKind.RightExamine)
            {
                var sourceId = hud.UseTarget.Value.SourceObjectId;
                hud.CancelUseTargetMode();
                RequestUseWithTarget(sourceId, pickedId);
                return;
            }

            SelectTarget(pickedId, known);

            if (kind == WorldClickKind.Use)
                RequestUse(pickedId);
            else if (kind == WorldClickKind.RightExamine)
                RequestExamine(pickedId);
        }

        private void OnWorldHover(Vector3 rayOrigin, Vector3 rayDir)
        {
            if (phase != Phase.InWorld || inPortalSpace || client == null || hud == null)
            {
                lastHoveredWorldObjectId = 0;
                if (hud != null)
                    hud.WorldHoverTooltip = null;
                return;
            }

            var excludeId = currentContext != null && currentContext.IsFirstPerson ? client.Objects.PlayerId : 0u;
            var pickedId = WorldPicker.Pick(rayOrigin, rayDir, bridge.TrackedRootObjects, currentContext != null ? currentContext.IsObjectAdmittedInScene : null, excludeId);
            if (pickedId == 0
                || !client.Objects.TryGet(pickedId, out var known)
                || known.Weenie.ObjectFlags.HasFlag(ObjectDescriptionFlag.UiHidden))
            {
                lastHoveredWorldObjectId = 0;
                hud.WorldHoverTooltip = null;
                return;
            }

            lastHoveredWorldObjectId = pickedId;
            hud.WorldHoverTooltip = hud.ShowTooltips
                ? (known.StackSize > 1 ? $"{known.StackSize} {known.Name}" : known.Name)
                : null;
        }

        private void UpdateLiveCursor(TerrainViewerContext ctx)
        {
            if (ctx == null || hud == null || client == null || inPortalSpace)
            {
                ctx?.SetCursor(0u, 0, 0);
                return;
            }

            KnownObject hoveredObj = null;
            var hasHover = lastHoveredWorldObjectId != 0 && client.Objects.TryGet(lastHoveredWorldObjectId, out hoveredObj);
            var targetMode = hud.IsUseTargetMode ? CursorTargetMode.UseWithTarget : CursorTargetMode.None;
            var compatible = hasHover && targetMode == CursorTargetMode.UseWithTarget
                && hoveredObj != null
                && !hoveredObj.Weenie.ObjectFlags.HasFlag(ObjectDescriptionFlag.UiHidden);
            var combatCategory = client.Combat.Mode switch
            {
                CombatMode.Melee or CombatMode.Missile => CursorCombatCategory.MeleeOrMissile,
                CombatMode.Magic => CursorCombatCategory.Magic,
                _ => CursorCombatCategory.Peace
            };
            var state = CursorResolver.ResolveState(hasHover, hud.IsChargingAttack, targetMode, compatible, combatCategory);
            ctx.SetCursor(state.TextureId, state.HotspotX, state.HotspotY);
        }

        private void ApplyPendingDddPatches()
        {
            if (!datPatchApplier.HasPendingChanges || string.IsNullOrWhiteSpace(options.DatsFolder))
                return;

            try
            {
                var result = datPatchApplier.ApplyToDatsFolder(options.DatsFolder, reopenDatManager: true, keepOpen: true);
                if (options.Verbose && result.FilesUpdated > 0)
                    Console.WriteLine($"[DDD] Applied patch to {result.FilesUpdated} DAT(s): {result.RecordsWritten} written, {result.RecordsPurged} purged ({string.Join(", ", result.UpdatedDatNames)}).");
            }
            catch (Exception ex)
            {
                if (options.Verbose)
                    Console.WriteLine($"[DDD] Writeback failed: {ex.Message}");
                datPatchApplier.Reset();
            }
        }

        private void OnWorldDragStart(Vector3 rayOrigin, Vector3 rayDir, int screenX, int screenY)
        {
            // Retail UIElement_SmartBoxWrapper::RecvNotice_SmartBoxObjectFound (SearchReason == 6): Peace-mode world item drag.
            if (phase != Phase.InWorld || inPortalSpace || client == null || hud == null || client.Combat.Mode != CombatMode.NonCombat)
                return;

            var excludeId = currentContext != null && currentContext.IsFirstPerson ? client.Objects.PlayerId : 0u;
            var pickedId = WorldPicker.Pick(rayOrigin, rayDir, bridge.TrackedRootObjects, currentContext != null ? currentContext.IsObjectAdmittedInScene : null, excludeId);
            if (pickedId == 0 || !client.Objects.TryGet(pickedId, out var known))
                return;

            var flags = known.Weenie.ObjectFlags;
            if (flags.HasFlag(ObjectDescriptionFlag.UiHidden) || known.ContainerId != 0)
                return;

            var isSelf = pickedId == client.Objects.PlayerId;
            if (!isSelf && (flags.HasFlag(ObjectDescriptionFlag.Stuck) || (known.Weenie.Type & ItemType.Creature) != 0 || known.WielderId != 0))
                return;

            hud.BeginWorldItemDrag(ToHudItemEntry(known, selected: pickedId == selectedTargetId));
        }

        private void OnSelectionKey(SelectionKeyAction action)
        {
            if (phase != Phase.InWorld || inPortalSpace || client == null || hud == null || !playerBodyInitialized)
                return;

            var playerIndoor = DatWorldCollision.IsIndoor(playerBody.CellId);
            var combatStance = lastPushedStance == MotionStance.SwordCombat
                || lastPushedStance == MotionStance.TwoHandedSwordCombat
                || lastPushedStance == MotionStance.TwoHandedStaffCombat
                || lastPushedStance == MotionStance.BowCombat
                || lastPushedStance == MotionStance.CrossbowCombat
                || lastPushedStance == MotionStance.SlingCombat
                || lastPushedStance == MotionStance.DualWieldCombat
                || lastPushedStance == MotionStance.HandCombat;

            var playerFlags = client.Objects.Player?.Weenie.ObjectFlags ?? ObjectDescriptionFlag.None;
            var foundId = SelectionController.ExecuteAction(
                action,
                client.Objects.ToArray(),
                client.Objects.PlayerId,
                playerBody.WorldOrigin,
                playerIndoor,
                combatStance,
                selectedTargetId,
                previousSelectedTargetId,
                ResolveObjectOrigin,
                openedCorpses,
                playerFlags,
                isFellow: id => hud?.Social.Fellows.Exists(f => f.CharacterId == id) == true);

            if (foundId != 0 && client.Objects.TryGet(foundId, out var known))
                SelectTarget(foundId, known);
        }

        private Vector3 ResolveObjectOrigin(KnownObject obj)
        {
            if (physicsSnapshots.TryGetValue(obj.Id, out var snap))
                return KnownObjectBridge.ToWorldOrigin(snap.Position);
            return KnownObjectBridge.ToWorldOrigin(obj.Position);
        }

        private void UpdateTargetIndicator(TerrainViewerContext ctx)
        {
            if (hud == null)
                return;

            if (inPortalSpace
                || selectedTargetId == 0
                || client == null
                || selectedTargetId == client.Objects.PlayerId
                || !client.Character.HasOption(CharacterOptions1.VividTargetingIndicator)
                || !client.Objects.TryGet(selectedTargetId, out var target)
                || target.ContainerId != 0
                || target.WielderId == client.Objects.PlayerId
                || !bridge.TryGetVisual(selectedTargetId, out var visual)
                || visual.NoDraw)
            {
                hud.TargetIndicator = default;
                return;
            }

            var (center, radius) = visual.GetWorldSelectionSphere();
            var selfFlags = client.Objects.Player?.Weenie.ObjectFlags ?? ObjectDescriptionFlag.None;
            var selfIsPk = (selfFlags & ObjectDescriptionFlag.PlayerKiller) != 0;
            var selfIsPkLite = (selfFlags & ObjectDescriptionFlag.PkLiteStatus) != 0;
            var (tint, _) = ResolveRadarBlipVisual(target, hud.Social, selfIsPk, selfIsPkLite, client.Objects.Player?.Weenie.MonarchId ?? 0u);
            hud.TargetIndicator = ctx.ProjectTargetIndicator(center, radius, tint);
        }

        private void SelectTarget(uint objectId, KnownObject known)
        {
            // Retail RecvNotice_SelectionChanged cancels auto-repeat when switching target.
            if (selectedTargetId != objectId && client != null && client.Combat.IsRepeating)
            {
                queuedAttack = null;
                client.Combat.CancelAttack();
                hud?.CancelAttackCharge();
            }

            if (lastQueriedHealthTargetId != 0 && lastQueriedHealthTargetId != objectId)
            {
                client.Session.SendAction(new GameActionQueryHealth(0));
                lastQueriedHealthTargetId = 0;
            }

            if (selectedTargetId != objectId)
                previousSelectedTargetId = selectedTargetId;
            selectedTargetId = objectId;
            lastSelectionRangeCheck = inWorldSeconds;
            hud.TargetName = known.Name ?? $"Object 0x{objectId:X8}";
            hud.SetSelectedItemDetails(objectId, Math.Max(1, (int)known.StackSize));

            var isHealthTarget = objectId == client.Objects.PlayerId
                || (known.Weenie.Type & ItemType.Creature) != 0
                || known.Weenie.ObjectFlags.HasFlag(ObjectDescriptionFlag.Attackable);
            hud.TargetHasHealthBar = isHealthTarget;
            if (isHealthTarget)
            {
                hud.TargetItemManaFraction = null;
                if (lastQueriedHealthTargetId != objectId)
                {
                    lastQueriedHealthTargetId = objectId;
                    client.Session.SendAction(new GameActionQueryHealth(objectId));
                }
            }
            else
            {
                hud.TargetHealthFraction = 0f;
                var wantsMana = (known.Weenie.UiEffects?.HasFlag(UiEffects.Magical) ?? false)
                    || (known.Weenie.Type & ItemType.ManaStone) != 0;
                if (wantsMana && (IsObjectOwnedByPlayer(objectId) || options.Features.QueryItemManaOnOverworldSelect))
                    client.Session.SendAction(new GameActionQueryItemMana(objectId));
            }
        }

        private void ClearSelection(bool willinglyLost = true)
        {
            queuedAttack = null;
            client?.Combat.CancelAttack();
            hud?.CancelAttackCharge();
            if (lastQueriedHealthTargetId != 0 && client != null && client.Session.State == ClientSessionState.InWorld)
                client.Session.SendAction(new GameActionQueryHealth(0));
            lastQueriedHealthTargetId = 0;
            if (selectedTargetId != 0)
                previousSelectedTargetId = selectedTargetId;
            selectedTargetId = 0;
            if (hud != null)
            {
                hud.TargetName = string.Empty;
                hud.TargetHasHealthBar = false;
                hud.TargetHealthFraction = 0f;
                hud.TargetItemManaFraction = null;
                hud.SetSelectedItemDetails(0, 0);
                hud.TargetIndicator = default;
                if (hud.ActiveTalkFocus == HudChatTalkFocus.TellSelected)
                    hud.SetTalkFocus(HudChatTalkFocus.Say);
            }

            // Retail RecvNotice_SelectionChanged auto-targets when a target dies or leaves range unexpectedly.
            if (!willinglyLost
                && client != null
                && (client.Combat.Mode == CombatMode.Melee || client.Combat.Mode == CombatMode.Missile)
                && client.Character.HasOption(CharacterOptions1.AutoTarget))
                TryAutoSelectCombatTarget();
        }

        private void EnqueueFeedback(string text, bool isError = true, bool notice = false)
        {
            if (string.IsNullOrWhiteSpace(text))
                return;

            var color = isError
                ? ChatManager.GetChannelColor(ChatMessageType.Combat)
                : ChatManager.GetChannelColor(ChatMessageType.System);
            pendingFeedback.Enqueue((text, color, notice));
        }

        private void WatchInventoryTask(Task<InventoryResult> task)
        {
            _ = task.ContinueWith(t =>
            {
                inventorySyncDirty = true;
                if (t.IsCompletedSuccessfully)
                {
                    var res = t.Result;
                    if (res.Outcome == InventoryOutcome.Busy)
                        EnqueueFeedback("You can only move or use one item at a time");
                    else if (res.Outcome == InventoryOutcome.Refused && res.Error != WeenieError.None)
                        EnqueueFeedback(CombatMessageFormatter.FormatWeenieError(res.Error));
                }
            }, TaskScheduler.Default);
        }

        private void WatchEquipTask(Task<EquipResult> task)
        {
            _ = task.ContinueWith((Task<EquipResult> t) =>
            {
                inventorySyncDirty = true;
                if (t.IsCompletedSuccessfully)
                {
                    var res = t.Result;
                    if (res.Outcome != InventoryOutcome.Moved)
                    {
                        if (!string.IsNullOrEmpty(res.Message))
                            EnqueueFeedback(res.Message);
                        else if (res.Outcome == InventoryOutcome.Busy)
                            EnqueueFeedback("You can only move or use one item at a time");
                        else if (res.Error != WeenieError.None)
                            EnqueueFeedback(CombatMessageFormatter.FormatWeenieError(res.Error));
                    }
                }
            }, TaskScheduler.Default);
        }

        private void WatchUseTask(Task<UseResult> task)
        {
            _ = task.ContinueWith((Task<UseResult> t) =>
            {
                inventorySyncDirty = true;
                if (t.IsCompletedSuccessfully)
                {
                    var res = t.Result;
                    if (!res.Succeeded)
                    {
                        var text = !string.IsNullOrEmpty(res.Message)
                            ? res.Message
                            : CombatMessageFormatter.FormatWeenieError(res.Error);
                        if (!string.IsNullOrEmpty(text))
                            EnqueueFeedback(text);
                    }
                }
            }, TaskScheduler.Default);
        }

        private void OnCombatModeChanged(CombatMode mode)
        {
            if (mode == CombatMode.NonCombat)
            {
                queuedAttack = null;
                hud?.CancelAttackCharge();
                return;
            }

            if (mode != CombatMode.Melee && mode != CombatMode.Missile)
                return;

            // Retail SetCombatMode clears non-attackable selection (unless self) and auto-targets when entering Melee/Missile.
            if (selectedTargetId != 0 && selectedTargetId != client.Objects.PlayerId && !IsValidCombatTarget(selectedTargetId))
                ClearSelection(willinglyLost: true);

            if (selectedTargetId == 0 && client.Character.HasOption(CharacterOptions1.AutoTarget))
                TryAutoSelectCombatTarget();
        }

        private void ToggleCombatMode()
        {
            if (phase != Phase.InWorld || inPortalSpace || client == null || client.Session.State != ClientSessionState.InWorld)
                return;

            var error = client.Combat.ToggleMode();
            if (!string.IsNullOrEmpty(error))
            {
                EnqueueFeedback(error);
                return;
            }

            lastSyncedCombatMode = client.Combat.Mode;
            OnCombatModeChanged(client.Combat.Mode);
        }

        private void CancelActiveCombatAttack()
        {
            if (client == null || client.Session.State != ClientSessionState.InWorld)
                return;

            queuedAttack = null;
            client.Combat.CancelAttack();
            hud?.CancelAttackCharge();
        }

        private bool IsPlayerInReadyPosition() =>
            client == null || !client.Motion.IsAvailable || client.Motion.IsPlayerInReadyPosition(client.Combat.Mode);

        private bool ValidateAndPrepareAttackStart()
        {
            if (phase != Phase.InWorld || inPortalSpace || client == null || client.Session.State != ClientSessionState.InWorld)
                return false;

            var mode = client.Combat.Mode;
            if (mode != CombatMode.Melee && mode != CombatMode.Missile)
                return false;

            if (!IsValidCombatTarget(selectedTargetId))
            {
                EnqueueFeedback("You must select a valid combat target before attacking");
                return false;
            }

            if (!IsPlayerInReadyPosition())
                return false;

            // Retail StartAttackRequest yields local movement/autorun control to the server upfront.
            client.Motion.YieldControlToServer();
            return true;
        }

        private void OnAttackKey(AttackHeight height, bool pressed)
        {
            if (phase != Phase.InWorld || inPortalSpace || client == null || hud == null)
                return;

            if (pressed)
                hud.BeginAttackCharge(height);
            else
                hud.ReleaseAttackCharge();
        }

        private void ExecuteCombatAttack(AttackHeight height, float power)
        {
            if (phase != Phase.InWorld || inPortalSpace || client == null || client.Session.State != ClientSessionState.InWorld)
                return;

            var mode = client.Combat.Mode;
            if (mode != CombatMode.Melee && mode != CombatMode.Missile)
                return;

            if (!IsValidCombatTarget(selectedTargetId))
            {
                EnqueueFeedback("You must select a valid combat target before attacking");
                hud?.CancelAttackCharge();
                return;
            }

            if (!IsPlayerInReadyPosition())
            {
                hud?.CancelAttackCharge();
                return;
            }

            // Retail EndAttackRequest queues attacks pressed while a server response is pending for replay in AttackDone.
            if (client.Combat.IsAttackInProgress)
            {
                queuedAttack = (height, power);
                return;
            }

            lastSentAttackPower = power;
            var task = mode == CombatMode.Missile
                ? client.Combat.FireMissileAsync(selectedTargetId, height, power)
                : client.Combat.AttackAsync(selectedTargetId, height, power);
            WatchAttackTask(task);
        }

        private void OnOverchargeRepeatFollowUp(AttackHeight height, float desiredPower)
        {
            if (client == null || !client.Combat.RepeatsAttacks || !IsValidCombatTarget(selectedTargetId))
                return;

            lastSentAttackPower = desiredPower;
            client.Combat.SendRepeatPowerUpdate(selectedTargetId, height, desiredPower, allowWhileAwaitingDone: true);
        }

        private void OnDesiredAttackPowerChanged(float power)
        {
            // Retail applies slider changes on the next AttackDone while auto-repeating rather than cancelling the in-flight swing.
        }

        private void WatchAttackTask(Task<AttackResult> task)
        {
            _ = task.ContinueWith((Task<AttackResult> t) =>
            {
                if (t.IsCompletedSuccessfully)
                {
                    var res = t.Result;
                    if (res.Outcome == AttackOutcome.Declined && !string.IsNullOrEmpty(res.Message))
                        EnqueueFeedback(res.Message);
                }
            }, TaskScheduler.Default);
        }

        private bool IsValidCombatTarget(uint objectId) =>
            client != null && client.Combat.IsAttackable(objectId);

        private void RecordAttackerAndAutoTarget(string attackerName)
        {
            var currentAttackerId = client?.Character.GetInstanceId(PropertyInstanceId.CurrentAttacker) ?? 0u;
            if (currentAttackerId != 0)
                lastAttackerId = currentAttackerId;
            if (!string.IsNullOrWhiteSpace(attackerName))
                lastAttackerName = attackerName;
            if (currentAttackerId != 0 || !string.IsNullOrWhiteSpace(attackerName))
                lastAttackerTime = inWorldSeconds;

            // Retail Defender/Evasion AutoTarget only triggers when nothing is currently selected (selectedID == 0).
            if (client != null
                && selectedTargetId == 0
                && (client.Combat.Mode == CombatMode.Melee || client.Combat.Mode == CombatMode.Missile)
                && client.Character.HasOption(CharacterOptions1.AutoTarget))
                TryAutoSelectCombatTarget();
        }

        private KnownObject ResolveLastAttackerObject()
        {
            var attackerId = client?.Character.GetInstanceId(PropertyInstanceId.CurrentAttacker) ?? 0u;
            if (attackerId == 0)
                attackerId = lastAttackerId;
            if (attackerId != 0
                && attackerId != client.Objects.PlayerId
                && client.Objects.TryGet(attackerId, out var byId)
                && byId.Position.IsInWorld
                && byId.ContainerId == 0)
                return byId;

            return !string.IsNullOrEmpty(lastAttackerName) ? FindObjectByName(lastAttackerName) : null;
        }

        private void SelectLastAttacker()
        {
            if (phase != Phase.InWorld || inPortalSpace || client == null)
                return;

            var found = ResolveLastAttackerObject();
            if (found != null)
                SelectTarget(found.Id, found);
        }

        private void SelectSelf()
        {
            if (phase != Phase.InWorld || inPortalSpace || client == null)
                return;

            var selfId = client.Objects.PlayerId;
            if (selfId != 0 && client.Objects.TryGet(selfId, out var selfObj))
                SelectTarget(selfId, selfObj);
        }

        private void SelectFellow(bool forward)
        {
            if (phase != Phase.InWorld || inPortalSpace || client == null)
                return;

            var fellowSnap = client.Social.GetFellowship();
            if (!fellowSnap.InFellowship || fellowSnap.Fellows.Length == 0)
                return;

            var selfId = client.Objects.PlayerId;
            var candidates = new List<KnownObject>(fellowSnap.Fellows.Length);
            for (var i = 0; i < fellowSnap.Fellows.Length; i++)
            {
                var id = fellowSnap.Fellows[i].CharacterId;
                if (id != 0 && id != selfId && client.Objects.TryGet(id, out var known))
                    candidates.Add(known);
            }
            if (candidates.Count == 0)
                return;

            var curIdx = candidates.FindIndex(c => c.Id == selectedTargetId);
            var nextIdx = curIdx < 0
                ? (forward ? 0 : candidates.Count - 1)
                : (curIdx + (forward ? 1 : candidates.Count - 1)) % candidates.Count;
            var chosen = candidates[nextIdx];
            SelectTarget(chosen.Id, chosen);
        }

        private void PerformBoundEmote(string emoteCmd)
        {
            if (phase != Phase.InWorld || inPortalSpace || client == null || string.IsNullOrWhiteSpace(emoteCmd))
                return;

            client.Chat.Submit("@" + emoteCmd);
        }

        private void TryAutoSelectCombatTarget()
        {
            if (client == null || IsValidCombatTarget(selectedTargetId))
                return;

            // Retail AutoTarget prefers CurrentAttacker (IID 0x0B) within 15s, else closest compass item.
            if (inWorldSeconds - lastAttackerTime < 15.0)
            {
                var attacker = ResolveLastAttackerObject();
                if (attacker != null && IsValidCombatTarget(attacker.Id))
                {
                    SelectTarget(attacker.Id, attacker);
                    return;
                }
            }

            OnSelectionKey(SelectionKeyAction.ClosestCompassItem);
        }

        private KnownObject FindObjectByName(string name)
        {
            KnownObject best = null;
            var bestDistSq = float.MaxValue;
            var origin = playerBodyInitialized ? playerBody.WorldOrigin : Vector3.Zero;
            foreach (var obj in client.Objects.ToArray())
            {
                if (obj.Id == client.Objects.PlayerId || !obj.Position.IsInWorld)
                    continue;
                if (!string.Equals(obj.Name, name, StringComparison.OrdinalIgnoreCase))
                    continue;
                var dSq = Vector3.DistanceSquared(origin, ResolveObjectOrigin(obj));
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    best = obj;
                }
            }
            return best;
        }

        private bool IsItemInOwnTrade(uint objectId)
        {
            if (client == null || !client.Trade.IsOpen || objectId == 0)
                return false;

            foreach (var id in client.Trade.GetOwnItems())
                if (id == objectId)
                    return true;

            return false;
        }

        private void ExecuteWorldUse(uint objectId, KnownObject known)
        {
            if (client == null)
                return;

            if (known != null && !IsObjectOwnedByPlayer(objectId) && known.Position.IsInWorld)
                client.Motion.YieldControlToServer();

            WatchUseTask(client.ItemUse.UseAsync(objectId, shutdownCts.Token));
            if (known != null)
            {
                var notice = (known.Weenie.Type & ItemType.Creature) != 0
                    ? $"Approaching {known.Name}"
                    : $"Using the {known.Name}";
                EnqueueFeedback(notice, isError: false);
            }
        }

        private void RequestUse(uint objectId)
        {
            if (objectId == 0 || client == null || client.Session.State != ClientSessionState.InWorld)
                return;

            client.Objects.TryGet(objectId, out var obj);
            if (obj != null && hud != null && hud.Vendor.IsOpen && obj.ContainerId == hud.Vendor.VendorId)
                return;

            if (objectId != client.Objects.PlayerId
                && obj != null
                && obj.Weenie.ObjectFlags.HasFlag(ObjectDescriptionFlag.Player))
            {
                if (client.Combat.Mode != CombatMode.NonCombat)
                    EnqueueFeedback("You must be in peace mode to trade with another player.");
                else
                    client.Trade.Open(objectId);
                return;
            }

            if (obj != null && IsObjectOwnedByPlayer(objectId) && ObjectTable.IsContainerObject(obj))
            {
                if (hud != null)
                {
                    hud.ShowPanelsDock = true;
                    hud.SelectTab(HudPanelTab.Inventory);
                    hud.SelectInventoryContainer(objectId);
                }
                return;
            }

            if (obj != null && IsItemInOwnTrade(objectId))
            {
                EnqueueFeedback($"You cannot use the {obj.Name} because you are trading it");
                return;
            }

            var plan = client.ItemUse.InspectUse(objectId, openGroundContainerId);
            switch (plan.Action)
            {
                case RetailUseAction.PickUp:
                    if (obj != null && !IsObjectOwnedByPlayer(objectId) && obj.Position.IsInWorld)
                        client.Motion.YieldControlToServer();
                    WatchInventoryTask(client.Inventory.PickUpAsync(objectId));
                    break;

                case RetailUseAction.Unequip:
                    WatchEquipTask(client.Inventory.UnequipAsync(objectId));
                    break;

                case RetailUseAction.Wear:
                case RetailUseAction.Wield:
                case RetailUseAction.WieldLeft:
                    WatchEquipTask(client.Inventory.AutoEquipAsync(
                        objectId,
                        preferLeftHand: plan.Action == RetailUseAction.WieldLeft,
                        allowShieldWithAnyWeapon: options.Features.AllowShieldWithAnyWeapon,
                        allowTrinketSwitching: options.Features.AllowTrinketSwitching));
                    break;

                case RetailUseAction.UseWithTarget:
                    if (obj != null && hud != null)
                    {
                        var w = obj.Weenie;
                        var icon = new ItemIconSpec(w.IconId, w.IconUnderlayId ?? 0, w.IconOverlayId ?? 0, w.Type, w.UiEffects ?? UiEffects.Undef);
                        hud.BeginUseTargetMode(objectId, obj.Name, icon);
                        EnqueueFeedback($"Choose a target for the {obj.Name}", isError: false);
                        hud.AddScreenNotice($"Select a target for {obj.Name}...", durationSeconds: 3.0);
                    }
                    break;

                case RetailUseAction.Salvage:
                    if (obj != null && hud != null)
                        hud.OpenSalvagePanel(objectId, obj.Name);
                    break;

                case RetailUseAction.Use:
                    if (obj != null && hud != null && obj.Weenie.ObjectFlags.HasFlag(ObjectDescriptionFlag.PkSwitch))
                    {
                        hud.ShowLocalConfirmation(
                            "Using this altar will make you a player killer, able to attack or be attacked by other player killers. Are you sure you want to do this?",
                            accepted => { if (accepted) ExecuteWorldUse(objectId, obj); });
                        break;
                    }
                    if (obj != null && hud != null && obj.Weenie.ObjectFlags.HasFlag(ObjectDescriptionFlag.NpkSwitch))
                    {
                        hud.ShowLocalConfirmation(
                            "Using this altar will make you a non-player killer, unable to attack or be attacked by other player killers. Are you sure you want to do this?",
                            accepted => { if (accepted) ExecuteWorldUse(objectId, obj); });
                        break;
                    }
                    if (obj != null && hud != null
                        && obj.Weenie.ObjectFlags.HasFlag(ObjectDescriptionFlag.VolatileRare)
                        && client.Character.HasOption(CharacterOptions2.ConfirmVolatileRareUse))
                    {
                        hud.ShowLocalConfirmation(
                            "Are you sure you want to use this rare item?",
                            accepted => { if (accepted) ExecuteWorldUse(objectId, obj); });
                        break;
                    }
                    ExecuteWorldUse(objectId, obj);
                    break;

                default:
                    if (obj != null && objectId != client.Objects.PlayerId)
                    {
                        if (obj.Weenie.ObjectFlags.HasFlag(ObjectDescriptionFlag.Door))
                        {
                            EnqueueFeedback($"You can't open or close this {obj.Name} that way");
                            break;
                        }
                        if (ObjectTable.IsContainerObject(obj) && !IsObjectOwnedByPlayer(objectId) && !obj.Weenie.ObjectFlags.HasFlag(ObjectDescriptionFlag.Openable))
                        {
                            EnqueueFeedback($"The {obj.Name} is locked");
                            break;
                        }
                        if (client.Combat.IsAttackable(objectId) && client.Combat.Mode == CombatMode.NonCombat)
                        {
                            EnqueueFeedback($"To attack {obj.Name}, click on the dove icon first");
                            break;
                        }
                    }
                    if (!string.IsNullOrEmpty(plan.RefusalReason))
                        EnqueueFeedback(plan.RefusalReason);
                    break;
            }
        }

        private void ExecuteUseWithTarget(uint sourceObjectId, uint targetObjectId, KnownObject source, KnownObject target)
        {
            if (client == null)
                return;

            if (target != null && !IsObjectOwnedByPlayer(targetObjectId) && target.Position.IsInWorld)
                client.Motion.YieldControlToServer();

            WatchUseTask(client.ItemUse.UseAsync(sourceObjectId, targetObjectId, shutdownCts.Token));
        }

        private void RequestUseWithTarget(uint sourceObjectId, uint targetObjectId)
        {
            if (sourceObjectId == 0 || targetObjectId == 0 || client == null || client.Session.State != ClientSessionState.InWorld)
                return;

            client.Objects.TryGet(sourceObjectId, out var srcObj);
            client.Objects.TryGet(targetObjectId, out var tgtObj);
            if (srcObj != null && IsItemInOwnTrade(targetObjectId))
            {
                EnqueueFeedback($"You can't use the {srcObj.Name} on an item you are trading");
                return;
            }

            var refusal = client.ItemUse.ValidateTarget(sourceObjectId, targetObjectId);
            if (!string.IsNullOrEmpty(refusal))
            {
                EnqueueFeedback(refusal);
                return;
            }

            if (srcObj != null && tgtObj != null)
            {
                var useLine = tgtObj.Weenie.ObjectFlags.HasFlag(ObjectDescriptionFlag.Player)
                    ? $"Using the {srcObj.Name} on {tgtObj.Name}"
                    : $"Using the {srcObj.Name} with the {tgtObj.Name}";
                EnqueueFeedback(useLine, isError: false);

                // Retail ItemHolder::TargetAcquired (0x588EF0): empty Mana Stone Retained guard & drain confirmation.
                var isEmptyManaStone = (srcObj.Weenie.Type & ItemType.ManaStone) != 0
                    && ((srcObj.Weenie.UiEffects ?? UiEffects.Undef) & UiEffects.Magical) == 0;
                if (isEmptyManaStone)
                {
                    if (tgtObj.Weenie.ObjectFlags.HasFlag(ObjectDescriptionFlag.Retained))
                    {
                        EnqueueFeedback("You cannot drain the mana of this item because it is \"Retained\".");
                        return;
                    }
                    if (hud != null)
                    {
                        hud.ShowLocalConfirmation(
                            $"Are you sure you want to attempt to destroy your {tgtObj.Name} and drain its mana into this stone?",
                            accepted => { if (accepted) ExecuteUseWithTarget(sourceObjectId, targetObjectId, srcObj, tgtObj); });
                        return;
                    }
                }

                // Retail ItemHolder::TargetAcquired: salvage application warning when UseCraftSuccessDialog is off.
                if ((srcObj.Weenie.Type & ItemType.TinkeringMaterial) != 0
                    && !client.Character.HasOption(CharacterOptions1.UseCraftSuccessDialog)
                    && hud != null)
                {
                    var materialName = (srcObj.Name ?? "salvage").Replace(" (100)", string.Empty, StringComparison.Ordinal);
                    hud.ShowLocalConfirmation(
                        $"Are you sure you want to apply the {materialName} to the {tgtObj.Name}? The {tgtObj.Name} may be destroyed.",
                        accepted => { if (accepted) ExecuteUseWithTarget(sourceObjectId, targetObjectId, srcObj, tgtObj); });
                    return;
                }
            }

            ExecuteUseWithTarget(sourceObjectId, targetObjectId, srcObj, tgtObj);
        }

        private void OnShortcutActivated(int slotIndex)
        {
            if (client == null || client.Session.State != ClientSessionState.InWorld)
                return;

            foreach (var sc in client.Character.GetShortcuts())
                if (sc.Index == (uint)slotIndex)
                {
                    if (sc.ObjectId != 0)
                    {
                        if (hud != null && hud.IsUseTargetMode)
                        {
                            var sourceId = hud.UseTarget.Value.SourceObjectId;
                            hud.CancelUseTargetMode();
                            RequestUseWithTarget(sourceId, sc.ObjectId);
                        }
                        else if (hud != null && (sc.ObjectId == client.Objects.PlayerId
                            || (client.Objects.TryGet(sc.ObjectId, out var scPack) && ObjectTable.IsContainerObject(scPack) && IsObjectOwnedByPlayer(sc.ObjectId))))
                        {
                            hud.ShowPanelsDock = true;
                            hud.SelectTab(HudPanelTab.Inventory);
                            hud.SelectInventoryContainer(sc.ObjectId);
                        }
                        else
                            RequestUse(sc.ObjectId);
                    }
                    else if (sc.SpellId != 0)
                        RequestCastSpell(sc.SpellId);
                    return;
                }
        }

        private void NotifyEnchantmentExpired(uint rawSpellId)
        {
            var baseSpellId = (ushort)(rawSpellId & 0xFFFFu);
            if (baseSpellId == 0 || baseSpellId >= 0x8000 || hud == null)
                return;

            string text;
            if (baseSpellId == 666)
                text = "Vitae penalty has expired.";
            else if (DatManager.PortalDat?.SpellTable?.Spells.TryGetValue(baseSpellId, out var sb) == true && !string.IsNullOrEmpty(sb.Name))
                text = $"{sb.Name} has expired.";
            else
                return;

            hud.AddChatMessage(text, ChatManager.GetChannelColor(ChatMessageType.Magic), ChatMessageType.Magic);
        }

        private bool HasFocusOrInfusedMagic(MagicSchool school)
        {
            if (client == null)
                return false;

            if (SpellFormulaResolver.GetInfusedMagicProperty(school) is PropertyInt augProp
                && (client.Character.GetInt(augProp) ?? 0) > 0)
                return true;

            var focusWcid = SpellFormulaResolver.GetFocusWcidForSchool(school);
            if (focusWcid == 0)
                return false;

            var playerId = client.Objects.PlayerId;
            foreach (var item in client.Objects.GetContainerItems(playerId))
                if (item.Weenie.ClassId == focusWcid)
                    return true;
            foreach (var pack in client.Objects.GetSubContainers(playerId))
                foreach (var item in client.Objects.GetContainerItems(pack.Id))
                    if (item.Weenie.ClassId == focusWcid)
                        return true;
            return false;
        }

        private void SyncSelectedSpellTargetCompatibility()
        {
            if (hud == null || client == null)
                return;

            ItemType targetType = ItemType.None;
            if (hud.EndowmentSelected && hud.CurrentEndowment is HudEndowmentInfo endow)
                targetType = endow.IsSelfTargeted ? ItemType.None : endow.TargetType;
            else if (hud.SelectedSpellBarSpellId != 0
                && DatManager.PortalDat?.SpellTable?.Spells.TryGetValue(hud.SelectedSpellBarSpellId & 0xFFFFu, out var sb) == true)
                targetType = SpellFormulaResolver.GetSpellTargetType(sb);

            hud.SelectedSpellRequiresTarget = targetType != ItemType.None;
            if (targetType == ItemType.None)
            {
                hud.IsSelectedSpellTargetCompatible = true;
                return;
            }

            if (selectedTargetId == 0 || !client.Objects.TryGet(selectedTargetId, out var target))
            {
                hud.IsSelectedSpellTargetCompatible = false;
                return;
            }

            hud.IsSelectedSpellTargetCompatible = SpellFormulaResolver.CheckTargetCompatibility(
                targetType,
                target.Weenie.Type,
                target.Weenie.ObjectFlags,
                target.Id == client.Objects.PlayerId,
                target.StackSize,
                target.Name ?? string.Empty) == null;
        }

        private void RequestCastSpell(uint spellId)
        {
            if (phase != Phase.InWorld || inPortalSpace || client == null || client.Session.State != ClientSessionState.InWorld)
                return;

            var baseSpellId = spellId & 0xFFFFu;
            var spellTable = DatManager.PortalDat?.SpellTable;
            if (spellTable == null || !spellTable.Spells.TryGetValue(baseSpellId, out var sb))
                return;

            if (client.Combat.Mode != CombatMode.Magic)
            {
                EnqueueFeedback("You are unprepared to cast a spell");
                return;
            }

            if ((sb.Bitfield & SpellFormulaResolver.SpellFlagSelfTargeted) != 0)
            {
                client.Motion.YieldControlToServer();
                var selfId = client.Objects.PlayerId;
                WatchUseTask(selfId != 0
                    ? client.ItemUse.CastTargetedSpellAsync(selfId, baseSpellId, shutdownCts.Token)
                    : client.ItemUse.CastUntargetedSpellAsync(baseSpellId, shutdownCts.Token));
                return;
            }

            var targetType = SpellFormulaResolver.GetFormulaTargetType(sb.Formula);
            if (targetType == ItemType.None)
            {
                client.Motion.YieldControlToServer();
                WatchUseTask(client.ItemUse.CastUntargetedSpellAsync(baseSpellId, shutdownCts.Token));
                return;
            }

            if (selectedTargetId == 0 || !client.Objects.TryGet(selectedTargetId, out var target))
            {
                EnqueueFeedback("You must select a target for that spell.");
                return;
            }

            var compatError = SpellFormulaResolver.CheckTargetCompatibility(
                targetType,
                target.Weenie.Type,
                target.Weenie.ObjectFlags,
                target.Id == client.Objects.PlayerId,
                target.StackSize,
                target.Name ?? string.Empty);
            if (compatError != null)
            {
                EnqueueFeedback(compatError);
                return;
            }

            client.Motion.YieldControlToServer();
            EnqueueFeedback($"Casting {sb.Name}", isError: false);
            WatchUseTask(client.ItemUse.CastTargetedSpellAsync(selectedTargetId, baseSpellId, shutdownCts.Token));
        }

        private void RequestUseEndowment()
        {
            if (phase != Phase.InWorld || inPortalSpace || client == null || hud?.CurrentEndowment is not HudEndowmentInfo endow)
                return;

            if (endow.IsSelfTargeted && client.Objects.PlayerId != 0)
                WatchUseTask(client.ItemUse.UseAsync(endow.ItemObjectId, client.Objects.PlayerId, shutdownCts.Token));
            else if (endow.TargetType != ItemType.None && selectedTargetId != 0)
                WatchUseTask(client.ItemUse.UseAsync(endow.ItemObjectId, selectedTargetId, shutdownCts.Token));
            else
                WatchUseTask(client.ItemUse.UseAsync(endow.ItemObjectId, shutdownCts.Token));
        }

        private void ExamineSpell(uint spellId)
        {
            var spellTable = DatManager.PortalDat?.SpellTable;
            if (hud == null || spellTable == null || !spellTable.Spells.TryGetValue(spellId & 0xFFFFu, out var sb))
                return;

            var level = SpellFormulaResolver.GetSpellLevel(sb);
            var compTable = DatManager.PortalDat?.SpellComponentsTable;
            var formula = HasFocusOrInfusedMagic(sb.School)
                ? SpellFormulaResolver.ResolveScarabOnly(sb.Formula)
                : SpellFormulaResolver.Resolve(spellTable, spellId & 0xFFFFu, options.Account ?? string.Empty, options.Features.EnableSpellFormulaV4);
            var words = compTable != null
                ? ACE.DatLoader.FileTypes.SpellComponentsTable.GetSpellWords(compTable, formula)
                : string.Empty;

            var schoolSkill = sb.School switch
            {
                MagicSchool.WarMagic => Skill.WarMagic,
                MagicSchool.LifeMagic => Skill.LifeMagic,
                MagicSchool.ItemEnchantment => Skill.ItemEnchantment,
                MagicSchool.CreatureEnchantment => Skill.CreatureEnchantment,
                MagicSchool.VoidMagic => Skill.VoidMagic,
                _ => Skill.None
            };
            var casterSkill = schoolSkill != Skill.None && client != null ? ComputeEffectiveSkill(client.Character, schoolSkill, 0) : 0u;
            var rangeMeters = sb.BaseRangeConstant > 0 ? Math.Min(75.0, sb.BaseRangeConstant + sb.BaseRangeMod * casterSkill) : 0.0;

            var data = new AppraisalData
            {
                ObjectId = 0x80000000u | (spellId & 0xFFFFu),
                Kind = AppraisalKind.Spell,
                Name = sb.Name ?? $"Spell {spellId}",
                SpellSchoolName = FormatMagicSchoolName(sb.School),
                SpellLevel = level,
                SpellManaCost = sb.BaseMana,
                SpellDurationText = sb.Duration > 0 ? SpellFormulaResolver.FormatEnchantmentDuration(sb.Duration) : "Instant",
                SpellRangeText = rangeMeters > 0 ? $"{rangeMeters / 0.9144:0.#} yds" : "Self / Touch",
                SpellWords = words,
                Description = sb.Desc ?? string.Empty
            };

            if (compTable != null)
            {
                var componentsRequired = client?.Character.GetBool(PropertyBool.SpellComponentsRequired) ?? true;
                var ownedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var c in hud.SpellComponents)
                    if (c.OwnedCount > 0)
                        ownedNames.Add(c.Name);

                foreach (var compId in formula)
                {
                    if (compId == 0 || !compTable.SpellComponents.TryGetValue(compId, out var compBase))
                        continue;
                    var compName = compBase.Name ?? $"Component {compId}";
                    var missing = componentsRequired && !ownedNames.Contains(compName);
                    data.SpellComponents.Add(new SpellComponentRequirement(compName, compBase.Icon, missing));
                }
            }

            hud.CurrentExamine = data;
            hud.CurrentExamineIcon = new ItemIconSpec(sb.Icon);
            hud.ShowExaminePanel = true;
        }

        private static string FormatMagicSchoolName(MagicSchool school) => school switch
        {
            MagicSchool.WarMagic => "War Magic",
            MagicSchool.LifeMagic => "Life Magic",
            MagicSchool.ItemEnchantment => "Item Enchantment",
            MagicSchool.CreatureEnchantment => "Creature Enchantment",
            MagicSchool.VoidMagic => "Void Magic",
            _ => school.ToString()
        };

        private bool IsObjectOwnedByPlayer(uint objectId)
        {
            var playerId = client?.Objects.PlayerId ?? 0u;
            if (playerId == 0 || objectId == 0)
                return false;
            if (objectId == playerId)
                return true;
            if (!client.Objects.TryGet(objectId, out var obj))
                return false;
            if (obj.ContainerId == playerId || obj.WielderId == playerId)
                return true;
            return obj.ContainerId != 0 && client.Objects.TryGet(obj.ContainerId, out var pack) && pack.ContainerId == playerId;
        }

        private void OnItemDroppedOnContainer(HudItemDragPayload payload, uint targetContainerId, int targetSlotIndex)
        {
            if (client == null || client.Session.State != ClientSessionState.InWorld || payload.Item == null || targetContainerId == 0)
                return;
            if (client.Combat.IsAttackInProgress)
            {
                EnqueueFeedback("You cannot move or use an item while attacking");
                return;
            }

            var itemId = payload.Item.ObjectId;
            var isSplit = payload.SplitAmount > 0 && payload.SplitAmount < payload.Item.StackCount;
            var adjustedSlot = Math.Max(0, targetSlotIndex);
            // Moving a whole stack downward within the same container shifts indices left by 1 once removed.
            if (!isSplit && payload.SourceContainerId == targetContainerId && payload.SourceSlotIndex >= 0 && payload.SourceSlotIndex < adjustedSlot)
                adjustedSlot--;

            var slot = (uint)adjustedSlot;
            if (isSplit)
                WatchInventoryTask(client.Inventory.SplitToContainerAsync(itemId, targetContainerId, slot, payload.SplitAmount));
            else
                WatchInventoryTask(client.Inventory.PutInContainerAsync(itemId, targetContainerId, slot));
        }

        private void OnItemDroppedOnItem(HudItemDragPayload payload, HudItemEntry targetItem)
        {
            if (client == null || client.Session.State != ClientSessionState.InWorld || payload.Item == null || targetItem == null)
                return;
            if (client.Combat.IsAttackInProgress)
            {
                EnqueueFeedback("You cannot move or use an item while attacking");
                return;
            }

            if (client.Objects.TryGet(payload.Item.ObjectId, out var srcObj)
                && client.Objects.TryGet(targetItem.ObjectId, out var dstObj)
                && Inventory.CanMergeStacks(srcObj, dstObj, out var mergeCount))
            {
                var amount = payload.SplitAmount > 0 ? Math.Min(payload.SplitAmount, mergeCount) : mergeCount;
                WatchInventoryTask(client.Inventory.MergeAsync(srcObj.Id, dstObj.Id, amount));
                return;
            }

            if (targetItem.ContainerId != 0)
                OnItemDroppedOnContainer(payload, targetItem.ContainerId, targetItem.SlotIndex);
        }

        private void OnItemDroppedOnPaperdoll(HudItemDragPayload payload, EquipMask targetMask)
        {
            if (client == null || client.Session.State != ClientSessionState.InWorld || payload.Item == null)
                return;
            if (client.Combat.IsAttackInProgress)
            {
                EnqueueFeedback("You cannot move or use an item while attacking");
                return;
            }

            EquipMask? requested = targetMask != EquipMask.None ? targetMask : null;
            WatchEquipTask(client.Inventory.AutoEquipAsync(
                payload.Item.ObjectId,
                targetSlot: requested,
                preferLeftHand: targetMask == EquipMask.Shield,
                allowShieldWithAnyWeapon: options.Features.AllowShieldWithAnyWeapon,
                allowTrinketSwitching: options.Features.AllowTrinketSwitching,
                splitAmount: payload.SplitAmount));
        }

        private void OnItemDroppedOnWorld(HudItemDragPayload payload, int screenX, int screenY)
        {
            if (client == null || client.Session.State != ClientSessionState.InWorld || payload.Item == null)
                return;
            if (client.Combat.IsAttackInProgress)
            {
                EnqueueFeedback("You cannot move or use an item while attacking");
                return;
            }

            var itemId = payload.Item.ObjectId;
            if (!IsObjectOwnedByPlayer(itemId))
            {
                EnqueueFeedback($"You must first pick up the {payload.Item.Name}");
                return;
            }
            if (IsItemInOwnTrade(itemId))
            {
                EnqueueFeedback($"You are trading the {payload.Item.Name}, it cannot be dropped");
                return;
            }

            var isSplit = payload.SplitAmount > 0 && payload.SplitAmount < payload.Item.StackCount;
            var amount = isSplit ? payload.SplitAmount : Math.Max(1, payload.Item.StackCount);

            if (currentContext != null)
            {
                var (rayOrigin, rayDir) = currentContext.ScreenPointToWorldRay(screenX, screenY);
                var excludeId = currentContext.IsFirstPerson ? client.Objects.PlayerId : 0u;
                var pickedId = WorldPicker.Pick(rayOrigin, rayDir, bridge.TrackedRootObjects, currentContext.IsObjectAdmittedInScene, excludeId);
                if (pickedId != 0 && client.Objects.TryGet(pickedId, out var target) && !target.Weenie.ObjectFlags.HasFlag(ObjectDescriptionFlag.UiHidden))
                {
                    if (pickedId == client.Objects.PlayerId)
                    {
                        OnItemDroppedOnContainer(payload, client.Objects.PlayerId, 0);
                        return;
                    }
                    if (client.Objects.TryGet(itemId, out var srcObj) && Inventory.CanMergeStacks(srcObj, target, out var mergeCount))
                    {
                        WatchInventoryTask(client.Inventory.MergeAsync(itemId, pickedId, Math.Min(amount, mergeCount)));
                        return;
                    }
                    if (target.Weenie.ObjectFlags.HasFlag(ObjectDescriptionFlag.Vendor))
                    {
                        if (isSplit)
                        {
                            EnqueueFeedback("You must split the stack before selling it.");
                            return;
                        }
                        if (hud != null && hud.Vendor.IsOpen && hud.Vendor.VendorId == pickedId)
                        {
                            OnItemDroppedOnVendor(payload);
                            return;
                        }
                        pendingVendorSellVendorId = pickedId;
                        pendingVendorSellItemId = itemId;
                        ExecuteWorldUse(pickedId, target);
                        return;
                    }
                    if (target.Weenie.ObjectFlags.HasFlag(ObjectDescriptionFlag.Player) && pickedId != client.Objects.PlayerId)
                    {
                        if (isSplit)
                        {
                            EnqueueFeedback("You must split the stack before trading it.");
                            return;
                        }
                        if (client.Trade.IsOpen && client.Trade.PartnerId == pickedId)
                        {
                            client.Trade.AddItem(itemId, (uint)client.Trade.GetOwnItems().Length);
                            return;
                        }
                        if (client.Trade.IsOpen && client.Trade.PartnerId != pickedId)
                        {
                            EnqueueFeedback("You are already trading with someone else.");
                            return;
                        }
                        if (client.Combat.Mode != CombatMode.NonCombat)
                        {
                            EnqueueFeedback("You need to be in peace mode to trade.");
                            return;
                        }
                        if (client.Character.HasOption(CharacterOptions1.DragItemOnPlayerOpensSecureTrade))
                        {
                            pendingTradeAddItemId = itemId;
                            pendingTradePartnerId = pickedId;
                            client.Trade.Open(pickedId);
                            return;
                        }
                    }
                    if ((target.Weenie.Type & ItemType.Creature) != 0)
                    {
                        client.Motion.YieldControlToServer();
                        WatchInventoryTask(client.Inventory.GiveAsync(pickedId, itemId, amount));
                        return;
                    }
                    if (ObjectTable.IsContainerObject(target))
                    {
                        if (!target.Weenie.ObjectFlags.HasFlag(ObjectDescriptionFlag.Openable))
                        {
                            EnqueueFeedback($"The {target.Name} is locked");
                            return;
                        }
                        if (pickedId != openGroundContainerId)
                        {
                            EnqueueFeedback($"You must open the {target.Name} first");
                            return;
                        }
                        OnItemDroppedOnContainer(payload, openGroundContainerId, 0);
                        return;
                    }
                }
            }

            if (playerBodyInitialized && !playerBody.InContact)
            {
                EnqueueFeedback("You cannot do that in mid air");
                return;
            }

            if (isSplit)
                WatchInventoryTask(client.Inventory.SplitTo3DAsync(itemId, payload.SplitAmount));
            else
                WatchInventoryTask(client.Inventory.DropAsync(itemId));
        }

        private void RequestExamine(uint objectId)
        {
            if (objectId == 0 || client == null || client.Session.State != ClientSessionState.InWorld)
                return;

            appraisalTargetId = objectId;
            appraisalTask = client.AppraiseAsync(objectId, shutdownCts.Token);
        }

        private void PollAppraisalResult()
        {
            if (appraisalTask == null || !appraisalTask.IsCompleted)
                return;

            var task = appraisalTask;
            var targetId = appraisalTargetId;
            appraisalTask = null;
            if (task.IsFaulted || task.IsCanceled || hud == null)
                return;

            client.Objects.TryGet(targetId, out var known);
            var examData = ToAppraisalData(task.Result, known);
            examData.CanEditInscription = examData.IsInscribable
                && IsObjectOwnedByPlayer(targetId)
                && (string.IsNullOrEmpty(examData.ScribeName)
                    || string.Equals(examData.ScribeName, hud.CharacterName, StringComparison.OrdinalIgnoreCase));
            hud.CurrentExamine = examData;
            hud.CurrentExamineIcon = known != null
                ? new ItemIconSpec(known.Weenie.IconId, known.Weenie.IconUnderlayId ?? 0, known.Weenie.IconOverlayId ?? 0, known.Weenie.Type, known.Weenie.UiEffects ?? UiEffects.Undef)
                : default;
            hud.ShowExaminePanel = true;
        }

        private void ShowDisconnected(TerrainViewerContext ctx, string message)
        {
            TeardownWorldState(ctx);
            DisposeClient();
            ctx.SetCharacterPreview(default);
            charGen = null;
            loginTask = null;
            createTask = null;
            enterTask = null;
            logoffTask = null;
            deleteTask = null;
            latestAnnouncement = string.Empty;
            dddTotalBytes = 0;
            dddReceivedBytes = 0;
            datPatchApplier.Reset();
            dddEndSent = false;
            lastHoveredWorldObjectId = 0;
            ctx.SetCursor(0u, 0, 0);
            phase = Phase.Disconnected;
            if (options.Verbose)
                Console.WriteLine(message);

            pregame = new PregameController(PregameScreenMode.Disconnected, loadRetailLayouts: true, flags: options.Features)
            {
                StatusMessage = string.IsNullOrWhiteSpace(message)
                    ? PregameController.GetRetailString(PregameController.StrConnectionLost, "The connection to the server has been lost!")
                    : message,
                ConnectProgress = 0f,
                PatchProgress = 0f,
                ExitRequested = ctx.Close,
                ReconnectRequested = () => StartConnection(ctx)
            };
            ctx.SetScreen(pregame, renderWorld: false);
        }

        private void OnClosing()
        {
            SaveCurrentPreferences();
            shutdownCts.Cancel();
            if (client == null)
                return;

            try
            {
                if (client.Session.State == ClientSessionState.InWorld)
                {
                    using var leaveCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                    client.LeaveWorldAsync(leaveCts.Token).GetAwaiter().GetResult();
                }
            }
            catch
            {
                // Best-effort clean logoff during window close.
            }

            var old = client;
            client = null;
            if (old != null)
            {
                try
                {
                    old.Session.Connection.LogOff();
                    old.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(3));
                }
                catch
                {
                    // Ignore transport teardown errors on exit.
                }
            }
        }

        public static DatIterations ReadDatIterations()
        {
            var portal = DatManager.PortalDat?.Iteration ?? DatIterations.EndOfRetail.Portal;
            var cell = DatManager.CellDat?.Iteration ?? DatIterations.EndOfRetail.Cell;
            var language = DatManager.LanguageDat?.Iteration ?? DatIterations.EndOfRetail.Language;
            return new DatIterations(portal, cell, language);
        }

        public static HudVitals ComputeVitals(CharacterState character, bool includeFoodPools)
        {
            if (character == null)
                return new HudVitals(0, 1, 0, 1, 0, 1);

            var endurance = GetEffectiveAttribute(character, PropertyAttribute.Endurance, 10);
            var self = GetEffectiveAttribute(character, PropertyAttribute.Self, 10);

            var hp = character.Health;
            var stam = character.Stamina;
            var mana = character.Mana;

            var gearMaxHp = Math.Max(0, character.GetInt(PropertyInt.GearMaxHealth) ?? 0);
            // Retail EoR 11.6096 CACQualities::InqAttribute2nd adds 2 * Enlightenment (0x186) to Max Health only.
            var enlightenment = Math.Max(0, character.GetInt(PropertyInt.Enlightenment) ?? 0);
            var baseMaxHp = hp.HasValue ? (endurance + 1) / 2 + (int)hp.Value.Initial + (int)hp.Value.Ranks + gearMaxHp + 2 * enlightenment : 100;
            var baseMaxStam = stam.HasValue ? endurance + (int)stam.Value.Initial + (int)stam.Value.Ranks : 100;
            var baseMaxMana = mana.HasValue ? self + (int)mana.Value.Initial + (int)mana.Value.Ranks : 100;

            var maxHp = ApplyVitalModifiers(character, PropertyAttribute2nd.MaxHealth, baseMaxHp);
            var maxStam = ApplyVitalModifiers(character, PropertyAttribute2nd.MaxStamina, baseMaxStam);
            var maxMana = ApplyVitalModifiers(character, PropertyAttribute2nd.MaxMana, baseMaxMana);

            var curHp = hp.HasValue ? (int)hp.Value.Current : maxHp;
            var curStam = stam.HasValue ? (int)stam.Value.Current : maxStam;
            var curMana = mana.HasValue ? (int)mana.Value.Current : maxMana;

            var hpFood = includeFoodPools ? (float)(character.GetFloat(ExtraHealthRegenPool) ?? 0.0) : 0f;
            var stamFood = includeFoodPools ? (float)(character.GetFloat(ExtraStaminaRegenPool) ?? 0.0) : 0f;
            var manaFood = includeFoodPools ? (float)(character.GetFloat(ExtraManaRegenPool) ?? 0.0) : 0f;

            return new HudVitals(curHp, Math.Max(1, maxHp), curStam, Math.Max(1, maxStam), curMana, Math.Max(1, maxMana), hpFood, stamFood, manaFood);
        }

        private static int ApplyVitalModifiers(CharacterState character, PropertyAttribute2nd vital, int baseMax)
        {
            var (mult, add) = character.GetDueledModifiers(EnchantmentTypeFlags.SecondAtt, (uint)vital);
            // Retail and ACE multiply base * mult * vitae left-to-right in single-precision float before rounding.
            var scaled = (float)baseMax * (float)mult;
            if (character.Vitae is Enchantment vitae && vitae.StatModValue > 0f && vitae.StatModValue < 1f)
                scaled *= vitae.StatModValue;
            return Math.Max(1, RoundHalfUp(scaled + (float)add));
        }

        private static int GetRawAttribute(CharacterState character, PropertyAttribute attr, int fallback)
        {
            var state = character.GetAttribute(attr);
            return state.HasValue ? (int)(state.Value.Initial + state.Value.Ranks) : fallback;
        }

        private static int GetEffectiveAttribute(CharacterState character, PropertyAttribute attr, int fallback)
        {
            var state = character.GetAttribute(attr);
            if (!state.HasValue)
                return fallback;

            double value = state.Value.Initial + state.Value.Ranks;
            var (mult, add) = character.GetDueledModifiers(EnchantmentTypeFlags.Attribute, (uint)attr);
            // Retail does not apply Vitae to primary attributes (only skills and vitals).
            return Math.Max(1, RoundHalfUp(value * mult + add));
        }

        public static uint ComputeEffectiveSkill(CharacterState character, Skill skill, uint fallback = 20)
        {
            if (character == null)
                return fallback;

            var state = character.GetSkill(skill);
            var skillTable = DatManager.PortalDat?.SkillTable;
            ACE.DatLoader.Entity.SkillBase skillBase = null;
            var hasBase = skillTable != null && skillTable.SkillBaseHash.TryGetValue((uint)skill, out skillBase);
            var adv = state?.Advancement ?? SkillAdvancementClass.Untrained;
            if (hasBase && (uint)adv < skillBase.MinLevel)
                return 0;
            if (!state.HasValue && !hasBase)
                return fallback;

            double baseVal = state.HasValue ? state.Value.Initial + state.Value.Ranks : 0.0;
            if (hasBase && skillBase.Formula.Z > 0)
            {
                var f = skillBase.Formula;
                var a1 = f.Attr1 != 0 ? GetEffectiveAttribute(character, (PropertyAttribute)f.Attr1, 10) : 0;
                var a2 = f.Attr2 != 0 ? GetEffectiveAttribute(character, (PropertyAttribute)f.Attr2, 10) : 0;
                baseVal += RoundHalfUp((f.W + a1 * (double)f.X + a2 * (double)f.Y) / f.Z);
            }
            else if (skill == Skill.Run)
                baseVal += GetEffectiveAttribute(character, PropertyAttribute.Quickness, 10);
            else if (skill == Skill.Jump)
                baseVal += RoundHalfUp((GetEffectiveAttribute(character, PropertyAttribute.Strength, 10) + GetEffectiveAttribute(character, PropertyAttribute.Coordination, 10)) / 2.0);

            baseVal += Math.Max(0, character.GetInt(PropertyInt.LumAugAllSkills) ?? 0);
            baseVal += GetSkilledAugmentationBonus(character, skill);
            // Retail EoR 11.6096 CACQualities::InqSkill adds Enlightenment (0x186) to every Trained+ skill before EnchantSkill.
            if (adv >= SkillAdvancementClass.Trained)
                baseVal += Math.Max(0, character.GetInt(PropertyInt.Enlightenment) ?? 0);

            var (mult, add) = character.GetDueledModifiers(EnchantmentTypeFlags.Skill, (uint)skill);
            var scaled = (float)baseVal * (float)mult;
            if (character.Vitae is Enchantment vitae && vitae.StatModValue > 0f && vitae.StatModValue < 1f)
                scaled *= vitae.StatModValue;

            var eff = RoundHalfUp(scaled + (float)add);
            if ((character.GetInt(PropertyInt.AugmentationJackOfAllTrades) ?? 0) > 0)
                eff += 5;
            if (adv == SkillAdvancementClass.Specialized)
                eff += 2 * Math.Max(0, character.GetInt(PropertyInt.LumAugSkilledSpec) ?? 0);

            return (uint)Math.Max(0, eff);
        }

        private static int GetSkilledAugmentationBonus(CharacterState ch, Skill skill) => skill switch
        {
            Skill.HeavyWeapons or Skill.LightWeapons or Skill.FinesseWeapons or Skill.TwoHandedCombat or Skill.DualWield
                => (ch.GetInt(PropertyInt.AugmentationSkilledMelee) ?? 0) > 0 ? 10 : 0,
            Skill.MissileWeapons
                => (ch.GetInt(PropertyInt.AugmentationSkilledMissile) ?? 0) > 0 ? 10 : 0,
            Skill.CreatureEnchantment or Skill.ItemEnchantment or Skill.LifeMagic or Skill.WarMagic or Skill.VoidMagic
                => (ch.GetInt(PropertyInt.AugmentationSkilledMagic) ?? 0) > 0 ? 10 : 0,
            _ => 0
        };

        private void SyncCharacterSheet()
        {
            if (client == null || hud == null)
                return;

            var ch = client.Character;
            var sheet = hud.CharacterSheet;
            var portal = DatManager.PortalDat;
            var xpTable = portal != null && portal.AllFiles.ContainsKey(ACE.DatLoader.FileTypes.XpTable.FILE_ID)
                ? portal.ReadFromDat<ACE.DatLoader.FileTypes.XpTable>(ACE.DatLoader.FileTypes.XpTable.FILE_ID)
                : null;
            var skillTable = portal?.SkillTable;
            var charGenTable = portal != null && portal.AllFiles.ContainsKey(ACE.DatLoader.FileTypes.CharGen.FILE_ID)
                ? portal.ReadFromDat<ACE.DatLoader.FileTypes.CharGen>(ACE.DatLoader.FileTypes.CharGen.FILE_ID)
                : null;

            var baseName = ch.GetString(PropertyString.Name) ?? hud.CharacterName;
            var heritageId = (uint)Math.Max(0, ch.GetInt(PropertyInt.HeritageGroup) ?? 1);
            var genderId = ch.GetInt(PropertyInt.Gender) ?? 1;
            var allegRank = Math.Max(0, ch.GetInt(PropertyInt.AllegianceRank) ?? 0);
            var rankTitle = allegRank > 0
                ? HudSocialState.ResolveAllegianceRankTitle((HeritageGroup)heritageId, (Gender)genderId, (ushort)allegRank)
                : string.Empty;
            // Retail gmStatManagementUI::UpdateCharacterInfo prefixes character name with AllegianceData::GetFullName rank title.
            sheet.Name = !string.IsNullOrWhiteSpace(rankTitle) ? $"{rankTitle} {baseName}" : baseName;
            var heritageName = charGenTable != null && charGenTable.HeritageGroups.TryGetValue(heritageId, out var hg)
                ? hg.Name
                : ((HeritageGroup)heritageId).ToString();
            var genderName = genderId == 2 ? "Female" : "Male";
            sheet.HeritageGenderText = $"{genderName} {heritageName}";

            sheet.DisplayTitleId = ch.DisplayTitle;
            sheet.DisplayTitleName = HudCharacterSheetState.ResolveTitleName(ch.DisplayTitle);
            // Retail gmStatManagementUI::UpdatePKStatus checks ACCWeenieObject PK/PKL flags (and PropertyInt.PlayerKillerStatus fallback).
            sheet.PkStatusText = IsPlayerCurrentlyPk()
                ? "Player Killer"
                : IsPlayerCurrentlyPkLite()
                    ? "Player Killer Lite"
                    : "Non-Player Killer";

            sheet.Level = ch.GetInt(PropertyInt.Level) ?? 1;
            sheet.TotalExperience = (ulong)Math.Max(0L, ch.GetInt64(PropertyInt64.TotalExperience) ?? 0L);
            sheet.UnassignedExperience = (ulong)Math.Max(0L, ch.GetInt64(PropertyInt64.AvailableExperience) ?? 0L);
            sheet.AvailableSkillCredits = ch.GetInt(PropertyInt.AvailableSkillCredits) ?? 0;
            sheet.Luminance = ch.GetInt64(PropertyInt64.AvailableLuminance) ?? 0L;
            sheet.MaxLuminance = ch.GetInt64(PropertyInt64.MaximumLuminance) ?? 0L;

            if (xpTable?.CharacterLevelXPList != null && xpTable.CharacterLevelXPList.Count > 1)
            {
                var maxLvl = xpTable.CharacterLevelXPList.Count - 1;
                if (sheet.Level >= maxLvl)
                {
                    sheet.IsMaxLevel = true;
                    sheet.XpToNextLevel = 0;
                    sheet.LevelProgressFraction = 1f;
                }
                else
                {
                    sheet.IsMaxLevel = false;
                    var curFloor = sheet.Level > 0 && sheet.Level < xpTable.CharacterLevelXPList.Count ? xpTable.CharacterLevelXPList[sheet.Level] : 0ul;
                    var nextFloor = xpTable.CharacterLevelXPList[Math.Min(maxLvl, sheet.Level + 1)];
                    sheet.XpToNextLevel = nextFloor > sheet.TotalExperience ? nextFloor - sheet.TotalExperience : 0ul;
                    var span = nextFloor > curFloor ? nextFloor - curFloor : 1ul;
                    var gained = sheet.TotalExperience > curFloor ? sheet.TotalExperience - curFloor : 0ul;
                    sheet.LevelProgressFraction = Math.Clamp((float)(gained / (double)span), 0f, 1f);
                }
            }

            var hasVitae = ch.Vitae is Enchantment ve && ve.StatModValue > 0f && ve.StatModValue < 1f;
            sheet.Attributes.Clear();
            var attrOrder = new (PropertyAttribute Attr, string Name)[]
            {
                (PropertyAttribute.Strength, "Strength"),
                (PropertyAttribute.Endurance, "Endurance"),
                (PropertyAttribute.Coordination, "Coordination"),
                (PropertyAttribute.Quickness, "Quickness"),
                (PropertyAttribute.Focus, "Focus"),
                (PropertyAttribute.Self, "Self")
            };
            var attrTable = xpTable?.AttributeXpList;
            var attrMaxRanks = attrTable != null && attrTable.Count > 0 ? attrTable.Count - 1 : 190;
            foreach (var (attr, label) in attrOrder)
            {
                var st = ch.GetAttribute(attr);
                var baseVal = st.HasValue ? (int)(st.Value.Initial + st.Value.Ranks) : 10;
                var effVal = GetEffectiveAttribute(ch, attr, baseVal);
                var ranks = st.HasValue ? (int)st.Value.Ranks : 0;
                var xpSpent = st.HasValue ? st.Value.ExperienceSpent : 0u;
                var cost1 = HudCharacterSheetState.ComputeXpCost(attrTable, ranks, xpSpent, 1, out _);
                var cost10 = HudCharacterSheetState.ComputeXpCost(attrTable, ranks, xpSpent, 10, out _);
                var tone = effVal > baseVal ? HudStatTone.Buffed : effVal < baseVal ? HudStatTone.Debuffed : HudStatTone.Base;
                sheet.Attributes.Add(new HudAttributeEntry(
                    (uint)attr, false, label, HudCharacterSheetState.ResolveStatIcon(false, (uint)attr),
                    baseVal, effVal, effVal, ranks, xpSpent, cost1, cost10, attrMaxRanks, tone, string.Empty));
            }

            var vitals = ComputeVitals(ch, options.Features.ShowHungerTicks);
            var endRaw = GetRawAttribute(ch, PropertyAttribute.Endurance, 10);
            var selfRaw = GetRawAttribute(ch, PropertyAttribute.Self, 10);
            var vitalTable = xpTable?.VitalXpList;
            var vitalMaxRanks = vitalTable != null && vitalTable.Count > 0 ? vitalTable.Count - 1 : 196;
            var gearMaxHp = Math.Max(0, ch.GetInt(PropertyInt.GearMaxHealth) ?? 0);
            var enlightenment = Math.Max(0, ch.GetInt(PropertyInt.Enlightenment) ?? 0);
            var vitalDefs = new (PropertyAttribute2nd Vital, string Name, VitalState? State, int BaseAttr, int Cur, int Max)[]
            {
                (PropertyAttribute2nd.MaxHealth, "Health", ch.Health, (endRaw + 1) / 2 + gearMaxHp + 2 * enlightenment, vitals.Health, vitals.MaxHealth),
                (PropertyAttribute2nd.MaxStamina, "Stamina", ch.Stamina, endRaw, vitals.Stamina, vitals.MaxStamina),
                (PropertyAttribute2nd.MaxMana, "Mana", ch.Mana, selfRaw, vitals.Mana, vitals.MaxMana)
            };
            foreach (var (vital, label, st, baseAttr, cur, max) in vitalDefs)
            {
                var ranks = st.HasValue ? (int)st.Value.Ranks : 0;
                var xpSpent = st.HasValue ? st.Value.ExperienceSpent : 0u;
                var baseMax = baseAttr + (st.HasValue ? (int)st.Value.Initial + ranks : 0);
                var cost1 = HudCharacterSheetState.ComputeXpCost(vitalTable, ranks, xpSpent, 1, out _);
                var cost10 = HudCharacterSheetState.ComputeXpCost(vitalTable, ranks, xpSpent, 10, out _);
                var tone = max > baseMax ? HudStatTone.Buffed : hasVitae && max < baseMax ? HudStatTone.Vitae : max < baseMax ? HudStatTone.Debuffed : HudStatTone.Base;
                sheet.Attributes.Add(new HudAttributeEntry(
                    (uint)vital, true, label, HudCharacterSheetState.ResolveStatIcon(true, (uint)vital),
                    baseMax, max, cur, ranks, xpSpent, cost1, cost10, vitalMaxRanks, tone, string.Empty));
            }

            sheet.Skills.Clear();
            if (skillTable?.SkillBaseHash != null)
            {
                var skillsTmp = new List<HudSkillEntry>();
                foreach (var (skillId, sb) in skillTable.SkillBaseHash)
                {
                    if (string.IsNullOrEmpty(sb.Name))
                        continue;

                    var skillEnum = (Skill)skillId;
                    var st = ch.GetSkill(skillEnum);
                    var adv = st?.Advancement ?? SkillAdvancementClass.Untrained;
                    if (adv == SkillAdvancementClass.Untrained && sb.MinLevel > 1)
                        adv = SkillAdvancementClass.Inactive;

                    var ranks = st.HasValue ? (int)st.Value.Ranks : 0;
                    var xpSpent = st.HasValue ? st.Value.ExperienceSpent : 0u;
                    var table = adv == SkillAdvancementClass.Specialized ? xpTable?.SpecializedSkillXpList : xpTable?.TrainedSkillXpList;
                    var maxRanks = table != null && table.Count > 0 ? table.Count - 1 : (adv == SkillAdvancementClass.Specialized ? 226 : 208);
                    var cost1 = adv == SkillAdvancementClass.Trained || adv == SkillAdvancementClass.Specialized
                        ? HudCharacterSheetState.ComputeXpCost(table, ranks, xpSpent, 1, out _)
                        : 0u;
                    var cost10 = adv == SkillAdvancementClass.Trained || adv == SkillAdvancementClass.Specialized
                        ? HudCharacterSheetState.ComputeXpCost(table, ranks, xpSpent, 10, out _)
                        : 0u;

                    var nextProg = 0f;
                    if (table != null && ranks >= 0 && ranks + 1 < table.Count)
                    {
                        var floorXp = table[ranks];
                        var ceilXp = table[ranks + 1];
                        var span = ceilXp > floorXp ? ceilXp - floorXp : 1u;
                        nextProg = xpSpent > floorXp ? Math.Clamp((xpSpent - floorXp) / (float)span, 0f, 1f) : 0f;
                    }

                    // Post-chargen skill training always uses SkillBase.TrainedCost (retail gmSkillUI::GetCostToRaise).
                    var trainCost = sb.TrainedCost;

                    var baseSkill = 0;
                    if ((uint)adv >= sb.MinLevel && sb.Formula != null && sb.Formula.Z > 0)
                    {
                        var a1 = sb.Formula.Attr1 != 0 ? GetRawAttribute(ch, (PropertyAttribute)sb.Formula.Attr1, 10) : 0;
                        var a2 = sb.Formula.Attr2 != 0 ? GetRawAttribute(ch, (PropertyAttribute)sb.Formula.Attr2, 10) : 0;
                        baseSkill = RoundHalfUp((sb.Formula.W + a1 * (double)sb.Formula.X + a2 * (double)sb.Formula.Y) / sb.Formula.Z);
                    }
                    baseSkill += st.HasValue ? (int)(st.Value.Initial + st.Value.Ranks) : 0;
                    if ((uint)adv >= sb.MinLevel)
                        baseSkill += Math.Max(0, ch.GetInt(PropertyInt.LumAugAllSkills) ?? 0) + GetSkilledAugmentationBonus(ch, skillEnum);
                    if (adv >= SkillAdvancementClass.Trained)
                        baseSkill += enlightenment;
                    var effSkill = (int)ComputeEffectiveSkill(ch, skillEnum, fallback: (uint)Math.Max(0, baseSkill));
                    var tone = adv == SkillAdvancementClass.Inactive
                        ? HudStatTone.Base
                        : effSkill > baseSkill ? HudStatTone.Buffed : hasVitae && effSkill < baseSkill ? HudStatTone.Vitae : effSkill < baseSkill ? HudStatTone.Debuffed : HudStatTone.Base;

                    var formulaText = FormatSkillFormula(sb.Formula);
                    skillsTmp.Add(new HudSkillEntry(
                        skillId, sb.Name, sb.IconId, adv, baseSkill, effSkill, ranks, xpSpent,
                        cost1, cost10, maxRanks, trainCost, nextProg, tone, formulaText, sb.Description ?? string.Empty));
                }
                skillsTmp.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
                sheet.Skills.AddRange(skillsTmp);
            }

            sheet.Titles.Clear();
            var rawTitles = ch.GetTitles();
            var titlesTmp = new List<HudTitleEntry>(rawTitles.Length);
            for (var i = 0; i < rawTitles.Length; i++)
                titlesTmp.Add(new HudTitleEntry(rawTitles[i], HudCharacterSheetState.ResolveTitleName(rawTitles[i])));
            titlesTmp.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
            sheet.Titles.AddRange(titlesTmp);

            var effStr = GetEffectiveAttribute(ch, PropertyAttribute.Strength, 10);
            var effEnd = GetEffectiveAttribute(ch, PropertyAttribute.Endurance, 10);
            var initStr = (int)(ch.GetAttribute(PropertyAttribute.Strength)?.Initial ?? 10u);
            var initEnd = (int)(ch.GetAttribute(PropertyAttribute.Endurance)?.Initial ?? 10u);
            var initCoord = (int)(ch.GetAttribute(PropertyAttribute.Coordination)?.Initial ?? 10u);
            var initQuick = (int)(ch.GetAttribute(PropertyAttribute.Quickness)?.Initial ?? 10u);
            var initFocus = (int)(ch.GetAttribute(PropertyAttribute.Focus)?.Initial ?? 10u);
            var initSelf = (int)(ch.GetAttribute(PropertyAttribute.Self)?.Initial ?? 10u);
            var encVal = ch.GetInt(PropertyInt.EncumbranceVal) ?? 0;
            var encAugs = (uint)Math.Max(0, ch.GetInt(PropertyInt.AugmentationIncreasedCarryingCapacity) ?? 0);
            var encCap = MovementRules.GetBurdenCapacity((uint)Math.Max(0, effStr), encAugs, options.Features.EncumbranceStrengthBonus);
            var loadRatio = encCap > 0f ? encVal / encCap : 0f;
            sheet.InfoSummaryText = HudCharacterSheetState.BuildCharacterInfoSummary(
                ch.GetInt,
                effStr,
                effEnd,
                initStr,
                initEnd,
                initCoord,
                initQuick,
                initFocus,
                initSelf,
                encVal,
                (int)MathF.Round(encCap),
                loadRatio);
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

        private void SyncSocialState()
        {
            if (client == null || hud == null)
                return;

            var s = hud.Social;
            var ch = client.Character;
            var selfId = client.Objects.PlayerId;
            s.SelfId = selfId;
            s.WorldTargetId = selectedTargetId;
            if (selectedTargetId != 0 && client.Objects.TryGet(selectedTargetId, out var targetObj))
            {
                s.WorldTargetName = targetObj.Name ?? string.Empty;
                s.IsWorldTargetPlayer = targetObj.Weenie.ObjectFlags.HasFlag(ObjectDescriptionFlag.Player);
            }
            else
            {
                s.WorldTargetName = string.Empty;
                s.IsWorldTargetPlayer = false;
            }

            var playerHeritage = (HeritageGroup)(ch.GetInt(PropertyInt.HeritageGroup) ?? 0);
            hud.IsPlayerOlthoi = playerHeritage == HeritageGroup.Olthoi || playerHeritage == HeritageGroup.OlthoiAcid;
            if (hud.ActiveTalkFocus == HudChatTalkFocus.TellSelected && !s.IsWorldTargetPlayer)
                hud.SetTalkFocus(HudChatTalkFocus.Say);

            var opt1 = ch.Options1;
            var opt2 = ch.Options2;
            s.IgnoreAllegianceRequests = opt1.HasFlag(CharacterOptions1.IgnoreAllegianceRequests);
            s.IgnoreFellowshipRequests = opt1.HasFlag(CharacterOptions1.IgnoreFellowshipRequests);
            s.AutoAcceptFellowship = opt1.HasFlag(CharacterOptions1.AutoAcceptFellowRequest);
            s.ShareFellowshipXpOption = opt1.HasFlag(CharacterOptions1.FellowshipShareXP);
            s.ShareFellowshipLootOption = opt1.HasFlag(CharacterOptions1.FellowshipShareLoot);
            s.AppearOffline = opt2.HasFlag(CharacterOptions2.AppearOffline);

            var fellowSnap = client.Social.GetFellowship();
            s.InFellowship = fellowSnap.InFellowship;
            s.FellowshipName = fellowSnap.Name;
            s.FellowshipLeaderId = fellowSnap.LeaderId;
            s.FellowshipShareXp = fellowSnap.ShareExperience;
            s.FellowshipEvenShare = fellowSnap.EvenShare;
            s.FellowshipIsOpen = fellowSnap.IsOpen;
            s.FellowshipIsLocked = fellowSnap.IsLocked;
            s.Fellows.Clear();
            if (fellowSnap.InFellowship && fellowSnap.Fellows.Length > 0)
            {
                var xpList = DatManager.PortalDat != null && DatManager.PortalDat.AllFiles.ContainsKey(ACE.DatLoader.FileTypes.XpTable.FILE_ID)
                    ? DatManager.PortalDat.ReadFromDat<ACE.DatLoader.FileTypes.XpTable>(ACE.DatLoader.FileTypes.XpTable.FILE_ID)?.CharacterLevelXPList
                    : null;
                var evenPct = HudSocialState.ComputeEvenSplitXpPercent(fellowSnap.Fellows.Length);
                double totalLevelDelta = 0;
                if (fellowSnap.ShareExperience && !fellowSnap.EvenShare && xpList != null && xpList.Count > 1)
                    foreach (var f in fellowSnap.Fellows)
                        totalLevelDelta += LevelXpDelta(xpList, (int)f.Level);

                foreach (var f in fellowSnap.Fellows)
                {
                    var pct = 0;
                    if (fellowSnap.ShareExperience)
                    {
                        if (fellowSnap.EvenShare || totalLevelDelta <= 0)
                            pct = evenPct;
                        else
                            pct = Math.Clamp((int)(100.0 * LevelXpDelta(xpList, (int)f.Level) / totalLevelDelta), 0, 100);
                    }
                    s.Fellows.Add(new HudFellowEntry(f.CharacterId, f.Name ?? string.Empty, f.Level, pct, f.Health, f.MaxHealth, f.Stamina, f.MaxStamina, f.Mana, f.MaxMana));
                }
            }

            var allegSnap = client.Social.GetAllegiance();
            s.Vassals.Clear();
            s.Monarch = null;
            s.Patron = null;
            s.WorldTargetInAllegiance = false;
            if (allegSnap.Profile is AllegianceProfile profile && profile.Hierarchy.Monarch is AllegianceData monarchData)
            {
                s.HasAllegiance = true;
                s.AllegianceName = profile.Hierarchy.AllegianceName ?? string.Empty;
                s.TotalMembers = profile.TotalMembers;
                s.TotalVassals = profile.TotalVassals;
                s.Monarch = ToHudAllegianceMember(monarchData);
                if (selectedTargetId == monarchData.CharacterId)
                    s.WorldTargetInAllegiance = true;

                uint patronId = 0;
                AllegianceData selfData = monarchData.CharacterId == selfId ? monarchData : default;
                var foundSelf = monarchData.CharacterId == selfId;
                var recs = profile.Hierarchy.Records;
                if (recs != null)
                {
                    for (var i = 0; i < recs.Count; i++)
                    {
                        var rec = recs[i];
                        if (rec.Data.CharacterId == selectedTargetId)
                            s.WorldTargetInAllegiance = true;
                        if (rec.Data.CharacterId == selfId)
                        {
                            selfData = rec.Data;
                            patronId = rec.TreeParentId;
                            foundSelf = true;
                        }
                        else if (rec.TreeParentId == selfId)
                            s.Vassals.Add(ToHudAllegianceMember(rec.Data));
                    }

                    if (patronId != 0)
                    {
                        if (patronId == monarchData.CharacterId)
                            s.Patron = s.Monarch;
                        else
                            for (var i = 0; i < recs.Count; i++)
                                if (recs[i].Data.CharacterId == patronId)
                                {
                                    s.Patron = ToHudAllegianceMember(recs[i].Data);
                                    break;
                                }
                    }
                }

                s.Vassals.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
                var rawRank = foundSelf ? selfData.Rank : (ushort)allegSnap.Rank;
                var buffedRank = (ushort)Math.Max(rawRank, ch.GetInt(PropertyInt.AllegianceRank) ?? rawRank);
                var heritage = foundSelf ? selfData.Heritage : (HeritageGroup)(ch.GetInt(PropertyInt.HeritageGroup) ?? 1);
                var gender = foundSelf ? selfData.Gender : (Gender)(ch.GetInt(PropertyInt.Gender) ?? 1);
                s.PlayerRank = rawRank;
                s.PlayerBuffedRank = buffedRank;
                s.PlayerRankTitle = HudSocialState.ResolveAllegianceRankTitle(heritage, gender, buffedRank);
                s.PlayerCpTithed = foundSelf ? selfData.CpTithed : 0u;
            }
            else
            {
                s.HasAllegiance = false;
                s.AllegianceName = string.Empty;
                s.TotalMembers = 0;
                s.TotalVassals = 0;
                s.PlayerRank = 0;
                s.PlayerBuffedRank = 0;
                s.PlayerRankTitle = string.Empty;
                s.PlayerCpTithed = 0;
            }

            s.Friends.Clear();
            var rawFriends = client.Social.GetFriends();
            for (var i = 0; i < rawFriends.Length; i++)
            {
                var f = rawFriends[i];
                s.Friends.Add(new HudFriendEntry(f.Id, f.Name ?? string.Empty, f.IsOnline && !f.AppearsOffline));
            }
            s.Friends.Sort((a, b) =>
            {
                var onlineCmp = b.IsOnline.CompareTo(a.IsOnline);
                return onlineCmp != 0 ? onlineCmp : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            });

            s.Squelches.Clear();
            var rawSquelches = client.Social.GetSquelchedCharacters();
            for (var i = 0; i < rawSquelches.Length; i++)
            {
                var sq = rawSquelches[i];
                s.Squelches.Add(new HudSquelchEntry(sq.CharacterId, sq.Info.Name ?? string.Empty, sq.Info.IsAccount));
            }
            s.Squelches.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        }

        private static double LevelXpDelta(List<ulong> xpList, int level)
        {
            if (xpList == null || xpList.Count < 2)
                return 1.0;
            var cur = Math.Clamp(level, 0, xpList.Count - 2);
            var delta = xpList[cur + 1] > xpList[cur] ? xpList[cur + 1] - xpList[cur] : 1ul;
            return delta;
        }

        private static HudAllegianceMember ToHudAllegianceMember(AllegianceData d) =>
            new HudAllegianceMember(
                d.CharacterId,
                d.Name ?? string.Empty,
                HudSocialState.ResolveAllegianceRankTitle(d.Heritage, d.Gender, d.Rank),
                d.Rank,
                d.CpTithed,
                d.Flags.HasFlag(AllegianceIndex.LoggedIn));

        private static string FormatSkillFormula(ACE.DatLoader.Entity.SkillFormula formula)
        {
            if (formula == null || formula.Z == 0)
                return string.Empty;

            var parts = new List<string>(2);
            if (formula.Attr1 != 0 && formula.X != 0)
                parts.Add(ShortAttributeName((PropertyAttribute)formula.Attr1));
            if (formula.Attr2 != 0 && formula.Y != 0)
                parts.Add(ShortAttributeName((PropertyAttribute)formula.Attr2));
            if (parts.Count == 0)
                return string.Empty;

            var num = string.Join(" + ", parts);
            return formula.Z > 1 ? $"({num}) / {formula.Z}" : num;
        }

        private static string ShortAttributeName(PropertyAttribute attr) => attr switch
        {
            PropertyAttribute.Strength => "Str",
            PropertyAttribute.Endurance => "End",
            PropertyAttribute.Coordination => "Coord",
            PropertyAttribute.Quickness => "Quick",
            PropertyAttribute.Focus => "Focus",
            PropertyAttribute.Self => "Self",
            _ => attr.ToString()
        };

        private static int RoundHalfUp(double value) => (int)Math.Floor(value + 0.5);

        public static string FormatCoordinates(Vector3 worldOrigin)
        {
            var ew = worldOrigin.X / 240f - 101.95f;
            var ns = worldOrigin.Y / 240f - 101.95f;
            return string.Create(CultureInfo.InvariantCulture, $"{MathF.Abs(ns):F1}{(ns >= 0f ? 'N' : 'S')},{MathF.Abs(ew):F1}{(ew >= 0f ? 'E' : 'W')}");
        }

        public static AppraisalData ToAppraisalData(GameEventIdentifyObjectResponse appraisal, KnownObject known)
        {
            var ints = new Dictionary<PropertyInt, int>();
            if (appraisal.Ints != null)
                foreach (var entry in appraisal.Ints)
                    ints[entry.Property] = entry.Value;

            var int64s = new Dictionary<PropertyInt64, long>();
            if (appraisal.Int64s != null)
                foreach (var entry in appraisal.Int64s)
                    int64s[entry.Property] = entry.Value;

            var bools = new Dictionary<PropertyBool, bool>();
            if (appraisal.Bools != null)
                foreach (var entry in appraisal.Bools)
                    bools[entry.Property] = entry.Value;

            var floats = new Dictionary<PropertyFloat, double>();
            if (appraisal.Floats != null)
                foreach (var entry in appraisal.Floats)
                    floats[entry.Property] = entry.Value;

            var strings = new Dictionary<PropertyString, string>();
            if (appraisal.Strings != null)
                foreach (var entry in appraisal.Strings)
                    strings[entry.Property] = entry.Value;

            var dataIds = new Dictionary<PropertyDataId, uint>();
            if (appraisal.DataIds != null)
                foreach (var entry in appraisal.DataIds)
                    dataIds[entry.Property] = entry.Value;

            var hasWeenie = known != null;
            var weenie = hasWeenie ? known.Weenie : default;
            var validLocs = weenie.ValidLocations ?? EquipMask.None;
            var isCreature = appraisal.Creature.HasValue || (hasWeenie && (weenie.Type & ItemType.Creature) != 0);
            var isPlayer = hasWeenie && weenie.ObjectFlags.HasFlag(ObjectDescriptionFlag.Player);

            var combinedImbue = (ints.TryGetValue(PropertyInt.ImbuedEffect, out var im1) ? (ImbuedEffectType)im1 : ImbuedEffectType.Undef)
                | (ints.TryGetValue(PropertyInt.ImbuedEffect2, out var im2) ? (ImbuedEffectType)im2 : ImbuedEffectType.Undef)
                | (ints.TryGetValue(PropertyInt.ImbuedEffect3, out var im3) ? (ImbuedEffectType)im3 : ImbuedEffectType.Undef)
                | (ints.TryGetValue(PropertyInt.ImbuedEffect4, out var im4) ? (ImbuedEffectType)im4 : ImbuedEffectType.Undef)
                | (ints.TryGetValue(PropertyInt.ImbuedEffect5, out var im5) ? (ImbuedEffectType)im5 : ImbuedEffectType.Undef);
            var isManaStone = hasWeenie && (weenie.Type & ItemType.ManaStone) != 0;
            var data = new AppraisalData
            {
                ObjectId = appraisal.ObjectId,
                Kind = isCreature ? AppraisalKind.Creature : AppraisalKind.Item,
                Name = (hasWeenie ? weenie.Name : null) ?? strings.GetValueOrDefault(PropertyString.Name) ?? $"Object 0x{appraisal.ObjectId:X8}",
                StackSize = hasWeenie ? Math.Max(1, (int)known.StackSize) : 1,
                AppraisalFailed = !appraisal.Success,
                Value = ints.TryGetValue(PropertyInt.Value, out var val) ? val : (hasWeenie && weenie.Value is uint wVal && wVal > 0 ? (int)wVal : null),
                Burden = ints.TryGetValue(PropertyInt.EncumbranceVal, out var burden) ? burden : (hasWeenie && weenie.Burden is ushort wBurden && wBurden > 0 ? wBurden : null),
                Workmanship = ints.TryGetValue(PropertyInt.ItemWorkmanship, out var itemWm) && itemWm > 0
                    ? (ints.TryGetValue(PropertyInt.NumItemsInMaterial, out var numMat) && numMat > 1 ? (double)itemWm / numMat : (double)itemWm)
                    : (hasWeenie ? weenie.Workmanship : null),
                MaterialName = ints.TryGetValue(PropertyInt.MaterialType, out var mat) && mat > 0 ? ((MaterialType)mat).ToString() : null,
                TinkerCount = ints.TryGetValue(PropertyInt.NumTimesTinkered, out var tinks) && tinks > 0 ? tinks : null,
                EquipmentSetName = ints.TryGetValue(PropertyInt.EquipmentSetId, out var setId) && setId > 0 ? ((EquipmentSet)setId).ToString() : null,
                ArmorLevel = ints.TryGetValue(PropertyInt.ArmorLevel, out var al) ? al : null,
                ArmorLevelTone = ResolveHighlightTone(appraisal.ArmorEnchantments is ArmorHighlight armorLevelHi && armorLevelHi.Highlights.HasFlag(ArmorMask.ArmorLevel), appraisal.ArmorEnchantments?.Colors.HasFlag(ArmorMask.ArmorLevel) ?? false),
                CoverageText = FormatArmorCoverage(validLocs),
                IsShield = validLocs.HasFlag(EquipMask.Shield),
                ShieldLevel = ints.TryGetValue(PropertyInt.ArmorLevel, out var sl) && validLocs.HasFlag(EquipMask.Shield) ? sl : null,
                ImbuedEffect = combinedImbue,
                ResistanceCleaving = ints.TryGetValue(PropertyInt.ResistanceModifierType, out var rc) ? (DamageType)rc : DamageType.Undef,
                HasCrushingBlow = floats.TryGetValue(PropertyFloat.CriticalMultiplier, out var cbF) && cbF > 0,
                HasBitingStrike = floats.TryGetValue(PropertyFloat.CriticalFrequency, out var bsF) && bsF > 0,
                HasArmorCleaving = floats.TryGetValue(PropertyFloat.IgnoreArmor, out var acF) && acF > 0,
                HasIgnoreShield = floats.TryGetValue(PropertyFloat.IgnoreShield, out var igSh) && igSh > 0,
                IsDyeable = bools.TryGetValue(PropertyBool.Dyable, out var dye) && dye,
                IsUnique = ints.TryGetValue(PropertyInt.Unique, out var uniq) && uniq > 0,
                HasMultiStrike = ints.TryGetValue(PropertyInt.AttackType, out var atkType) && ((AttackType)atkType & (AttackType.MultiStrike | AttackType.DoubleSlash | AttackType.TripleSlash | AttackType.DoubleThrust | AttackType.TripleThrust)) != 0,
                HasCleave = ints.TryGetValue(PropertyInt.Cleaving, out var cleave) && cleave > 0,
                CastOnStrikeSpellName = dataIds.TryGetValue(PropertyDataId.ProcSpell, out var procId) && procId != 0 && DatManager.PortalDat?.SpellTable?.Spells.TryGetValue(procId, out var procSb) == true ? procSb.Name : null,
                CooldownDuration = floats.TryGetValue(PropertyFloat.CooldownDuration, out var cdDur) && cdDur > 0 ? cdDur : null,
                MinLevel = ints.TryGetValue(PropertyInt.MinLevel, out var minLvl) && minLvl > 0 ? minLvl : null,
                MaxLevel = ints.TryGetValue(PropertyInt.MaxLevel, out var maxLvl) && maxLvl > 0 ? maxLvl : null,
                SpellDamageType = ints.TryGetValue(PropertyInt.DamageType, out var sDmgType) ? (DamageType)sDmgType : DamageType.Undef,
                FlatElementalDamageBonus = ints.TryGetValue(PropertyInt.ElementalDamageBonus, out var flatElem) && flatElem != 0 ? flatElem : null,
                GearVitality = ints.TryGetValue(PropertyInt.GearMaxHealth, out var gearVit) && gearVit != 0 ? gearVit : null,
                ManaStoneStoredMana = isManaStone && ints.TryGetValue(PropertyInt.ItemCurMana, out var msMana) ? msMana : null,
                ManaStoneEfficiency = isManaStone && floats.TryGetValue(PropertyFloat.ItemEfficiency, out var msEff) ? msEff : null,
                ManaStoneDestroyChance = isManaStone && floats.TryGetValue(PropertyFloat.ManaStoneDestroyChance, out var msDest) ? msDest : null,
                SlayerCreatureName = ints.TryGetValue(PropertyInt.SlayerCreatureType, out var slayer) && slayer > 0 ? ((CreatureType)slayer).ToString() : null,
                SlayerBonus = floats.TryGetValue(PropertyFloat.SlayerDamageBonus, out var slayerBonus) && slayerBonus > 0 ? slayerBonus : null,
                IsAttuned = ints.TryGetValue(PropertyInt.Attuned, out var att) && att > 0,
                IsBonded = ints.TryGetValue(PropertyInt.Bonded, out var bond) && bond > 0,
                IsIvoryable = bools.TryGetValue(PropertyBool.Ivoryable, out var ivory) && ivory,
                IsRetained = bools.TryGetValue(PropertyBool.Retained, out var ret) && ret,
                IsUnenchantable = ints.TryGetValue(PropertyInt.ResistMagic, out var resMagic) && resMagic >= 9999,
                CannotBeSold = bools.TryGetValue(PropertyBool.IsSellable, out var sellable) && !sellable,
                RareId = ints.TryGetValue(PropertyInt.RareId, out var rareId) && rareId > 0 ? rareId : null,
                ManaCurrent = !isManaStone && ints.TryGetValue(PropertyInt.ItemCurMana, out var mCur) ? mCur : null,
                ManaMax = !isManaStone && ints.TryGetValue(PropertyInt.ItemMaxMana, out var mMax) ? mMax : null,
                ManaRate = floats.TryGetValue(PropertyFloat.ManaRate, out var mRate) ? mRate : null,
                Spellcraft = ints.TryGetValue(PropertyInt.ItemSpellcraft, out var sc) ? sc : null,
                HealKitSkillBonus = hasWeenie && weenie.ObjectFlags.HasFlag(ObjectDescriptionFlag.Healer) && ints.TryGetValue(PropertyInt.BoostValue, out var healBoost) ? healBoost : null,
                BoostText = hasWeenie && !weenie.ObjectFlags.HasFlag(ObjectDescriptionFlag.Healer) && ints.TryGetValue(PropertyInt.BoosterEnum, out var boostEnum) && ints.TryGetValue(PropertyInt.BoostValue, out var boostVal) && boostVal != 0
                    ? $"Restores {boostVal} {(PropertyAttribute2nd)boostEnum} when used." : null,
                HookText = appraisal.Hook is HookProfile hp && hp.Flags != 0 ? $"Usable on housing hooks ({hp.Flags})." : null,
                UsesRemaining = ints.TryGetValue(PropertyInt.Structure, out var appUse) ? appUse : (hasWeenie && weenie.Structure is ushort curUse && (weenie.MaxStructure ?? 0) > 0 ? curUse : null),
                UsesMax = ints.TryGetValue(PropertyInt.MaxStructure, out var appMaxUse) ? appMaxUse : (hasWeenie && weenie.MaxStructure is ushort maxUse && maxUse > 0 ? maxUse : null),
                LockpickDifficulty = ints.TryGetValue(PropertyInt.ResistLockpick, out var lockDiff) && lockDiff > 0 ? lockDiff : null,
                ItemsCapacity = hasWeenie && (weenie.ItemsCapacity ?? 0) > 0 ? weenie.ItemsCapacity : null,
                ContainersCapacity = hasWeenie && (weenie.ContainersCapacity ?? 0) > 0 ? weenie.ContainersCapacity : null,
                CraftsmanName = strings.GetValueOrDefault(PropertyString.CraftsmanName),
                LifespanRemaining = ints.TryGetValue(PropertyInt.RemainingLifespan, out var remLife) ? remLife : (ints.TryGetValue(PropertyInt.Lifespan, out var life) ? life : null),
                PortalDestination = strings.GetValueOrDefault(PropertyString.AppraisalPortalDestination),
                ShortDescription = strings.GetValueOrDefault(PropertyString.ShortDesc),
                Description = strings.GetValueOrDefault(PropertyString.LongDesc),
                Inscription = strings.GetValueOrDefault(PropertyString.Inscription),
                ScribeName = strings.GetValueOrDefault(PropertyString.ScribeName),
                IsInscribable = hasWeenie && weenie.ObjectFlags.HasFlag(ObjectDescriptionFlag.Inscribable),
                IsCreature = isCreature,
                IsPlayer = isPlayer,
                Level = ints.TryGetValue(PropertyInt.Level, out var lvl) ? lvl : null,
                Species = ints.TryGetValue(PropertyInt.CreatureType, out var ct) && ct > 0 ? ((CreatureType)ct).ToString() : null,
                Heritage = ints.TryGetValue(PropertyInt.HeritageGroup, out var hg) && hg > 0 ? ((HeritageGroup)hg).ToString() : null,
                Profession = strings.GetValueOrDefault(PropertyString.Template),
                AllegianceName = strings.GetValueOrDefault(PropertyString.AllegianceName),
                IsPlayerKillerLite = hasWeenie && weenie.ObjectFlags.HasFlag(ObjectDescriptionFlag.PkLiteStatus),
                PkStatusText = hasWeenie && weenie.ObjectFlags.HasFlag(ObjectDescriptionFlag.PlayerKiller)
                    ? "Player Killer"
                    : hasWeenie && weenie.ObjectFlags.HasFlag(ObjectDescriptionFlag.PkLiteStatus) ? "Player Killer Lite" : "Non-Player Killer",
                ShowUnenchantableLegend = ints.TryGetValue(PropertyInt.ResistMagic, out var resMagic2) && resMagic2 >= 9999
            };

            // Retail EoR 11.6096 ItemExamineUI::Appraisal_ShowRatings (14 gear ratings).
            AddGearRating(data.GearRatings, ints, PropertyInt.GearDamage, "Dam");
            AddGearRating(data.GearRatings, ints, PropertyInt.GearDamageResist, "Dam Resist");
            AddGearRating(data.GearRatings, ints, PropertyInt.GearCrit, "Crit");
            AddGearRating(data.GearRatings, ints, PropertyInt.GearCritDamage, "Crit Dam");
            AddGearRating(data.GearRatings, ints, PropertyInt.GearCritResist, "Crit Resist");
            AddGearRating(data.GearRatings, ints, PropertyInt.GearCritDamageResist, "Crit Dam Resist");
            AddGearRating(data.GearRatings, ints, PropertyInt.GearOverpower, "Overpower%");
            AddGearRating(data.GearRatings, ints, PropertyInt.GearOverpowerResist, "Overpower Reduction%");
            AddGearRating(data.GearRatings, ints, PropertyInt.GearPKDamageRating, "PK Dam");
            AddGearRating(data.GearRatings, ints, PropertyInt.GearPKDamageResistRating, "PK Dam Resist");
            AddGearRating(data.GearRatings, ints, PropertyInt.GearHealingBoost, "Heal Boost");
            AddGearRating(data.GearRatings, ints, PropertyInt.GearNetherResist, "Nether Resist");
            AddGearRating(data.GearRatings, ints, PropertyInt.GearLifeResist, "Life Resist");

            if (ints.TryGetValue(PropertyInt.ItemMaxLevel, out var itemMaxLvl) && itemMaxLvl > 0
                && int64s.TryGetValue(PropertyInt64.ItemBaseXp, out var itemBaseXp) && itemBaseXp > 0
                && ints.TryGetValue(PropertyInt.ItemXpStyle, out var itemXpStyleInt) && itemXpStyleInt > 0)
            {
                var itemTotalXp = int64s.TryGetValue(PropertyInt64.ItemTotalXp, out var totalXp) ? Math.Max(0L, totalXp) : 0L;
                var xpStyle = (ItemXpStyle)itemXpStyleInt;
                var curItemLevel = ComputeItemLevel((ulong)itemTotalXp, (ulong)itemBaseXp, itemMaxLvl, xpStyle);
                data.ItemLevel = curItemLevel;
                data.ItemXp = itemTotalXp;
                data.ItemMaxXp = (long)ComputeItemLevelTotalXp(Math.Min(curItemLevel + 1, itemMaxLvl), (ulong)itemBaseXp, itemMaxLvl, xpStyle);
            }

            AddWieldRequirementSlot(data, ints, PropertyInt.WieldRequirements, PropertyInt.WieldSkillType, PropertyInt.WieldDifficulty, isPrimarySlot: true);
            AddWieldRequirementSlot(data, ints, PropertyInt.WieldRequirements2, PropertyInt.WieldSkillType2, PropertyInt.WieldDifficulty2, isPrimarySlot: false);
            AddWieldRequirementSlot(data, ints, PropertyInt.WieldRequirements3, PropertyInt.WieldSkillType3, PropertyInt.WieldDifficulty3, isPrimarySlot: false);
            AddWieldRequirementSlot(data, ints, PropertyInt.WieldRequirements4, PropertyInt.WieldSkillType4, PropertyInt.WieldDifficulty4, isPrimarySlot: false);

            if (ints.TryGetValue(PropertyInt.ItemDifficulty, out var actLore) && actLore > 0)
                data.ActivationRequirements.Add($"Activation requires Arcane Lore: {actLore}");
            if (ints.TryGetValue(PropertyInt.ItemSkillLevelLimit, out var skillLvlLim) && skillLvlLim > 0)
            {
                if (ints.TryGetValue(PropertyInt.AppraisalItemSkill, out var appSkill) && appSkill > 0)
                    data.ActivationRequirements.Add($"Activation requires {(Skill)appSkill}: {skillLvlLim}");
                else if (dataIds.TryGetValue(PropertyDataId.ItemSkillLimit, out var skillLim) && skillLim > 0)
                    data.ActivationRequirements.Add($"Activation requires {(Skill)skillLim}: {skillLvlLim}");
            }

            var rh = appraisal.ResistEnchantments;
            if (floats.TryGetValue(PropertyFloat.WeaponDefense, out var meleeDef))
                data.MeleeDefenseBonus = meleeDef;
            if (floats.TryGetValue(PropertyFloat.WeaponMagicDefense, out var magicDef))
                data.MagicDefenseBonus = magicDef;
            if (floats.TryGetValue(PropertyFloat.WeaponMissileDefense, out var missileDef))
                data.MissileDefenseBonus = missileDef;
            if (floats.TryGetValue(PropertyFloat.ManaConversionMod, out var manaConv))
            {
                data.ManaConversionBonus = manaConv;
                data.ManaConversionBonusTone = ResolveHighlightTone(rh is ResistHighlight r1 && r1.Highlights.HasFlag(ResistMask.ManaConversionMod), rh?.Colors.HasFlag(ResistMask.ManaConversionMod) ?? false);
            }
            if (floats.TryGetValue(PropertyFloat.ElementalDamageMod, out var elemMod))
            {
                data.ElementalDamageBonus = elemMod;
                data.ElementalDamageBonusTone = ResolveHighlightTone(rh is ResistHighlight r2 && r2.Highlights.HasFlag(ResistMask.ElementalDamageMod), rh?.Colors.HasFlag(ResistMask.ElementalDamageMod) ?? false);
            }

            if (appraisal.Weapon is WeaponProfile w)
            {
                var wh = appraisal.WeaponEnchantments;
                data.WeaponSkillName = w.Skill != Skill.None ? w.Skill.ToString() : null;
                data.MaxDamage = (int)w.Damage;
                data.DamageVariance = w.DamageVariance;
                data.DamageType = w.DamageType;
                data.WeaponTime = (int)w.Time;
                data.AttackBonus = w.Offense;
                data.WeaponDamageMod = w.DamageModifier;
                var dmgHi = wh is WeaponHighlight h && (h.Highlights.HasFlag(WeaponMask.Damage) || h.Highlights.HasFlag(WeaponMask.DamageVariance));
                var dmgGood = wh is WeaponHighlight hGood && (hGood.Colors.HasFlag(WeaponMask.Damage) || hGood.Colors.HasFlag(WeaponMask.DamageVariance));
                data.DamageTone = ResolveHighlightTone(dmgHi, dmgGood);
                data.SpeedTone = ResolveHighlightTone(wh is WeaponHighlight h2 && h2.Highlights.HasFlag(WeaponMask.Speed), wh?.Colors.HasFlag(WeaponMask.Speed) ?? false);
                data.AttackBonusTone = ResolveHighlightTone(wh is WeaponHighlight h3 && h3.Highlights.HasFlag(WeaponMask.AttackSkill), wh?.Colors.HasFlag(WeaponMask.AttackSkill) ?? false);
                data.MeleeDefenseBonusTone = ResolveHighlightTone(wh is WeaponHighlight h4 && h4.Highlights.HasFlag(WeaponMask.MeleeDefense), wh?.Colors.HasFlag(WeaponMask.MeleeDefense) ?? false);
                data.WeaponDamageModTone = ResolveHighlightTone(wh is WeaponHighlight h5 && h5.Highlights.HasFlag(WeaponMask.DamageMod), wh?.Colors.HasFlag(WeaponMask.DamageMod) ?? false);
            }

            if (appraisal.Armor is ArmorProfile ap)
            {
                var armorHi = appraisal.ArmorEnchantments;
                var baseAl = data.ArmorLevel ?? 0;
                AddArmorProt(data.ArmorProtections, "Slashing", ap.Slashing, baseAl, armorHi, ArmorMask.SlashingProtection);
                AddArmorProt(data.ArmorProtections, "Piercing", ap.Piercing, baseAl, armorHi, ArmorMask.PiercingProtection);
                AddArmorProt(data.ArmorProtections, "Bludgeoning", ap.Bludgeoning, baseAl, armorHi, ArmorMask.BludgeoningProtection);
                AddArmorProt(data.ArmorProtections, "Fire", ap.Fire, baseAl, armorHi, ArmorMask.FireProtection);
                AddArmorProt(data.ArmorProtections, "Cold", ap.Cold, baseAl, armorHi, ArmorMask.ColdProtection);
                AddArmorProt(data.ArmorProtections, "Acid", ap.Acid, baseAl, armorHi, ArmorMask.AcidProtection);
                AddArmorProt(data.ArmorProtections, "Electric", ap.Lightning, baseAl, armorHi, ArmorMask.LightningProtection);
                if (ap.Nether > 0f)
                {
                    var netherTone = ResolveHighlightTone(rh is ResistHighlight rN && rN.Highlights.HasFlag(ResistMask.ResistNether), rh?.Colors.HasFlag(ResistMask.ResistNether) ?? false);
                    data.ArmorProtections.Add(new AppraisalStatRow("Nether", FormatArmorProtection(ap.Nether, baseAl), netherTone));
                }
            }

            if (appraisal.Creature is CreatureProfile cp)
            {
                var failedTone = !appraisal.Success ? AppraisalTone.AssessFailed : AppraisalTone.Normal;
                var ch = cp.Highlight;
                var healthPct = cp.MaxHealth > 0 ? $" ({(int)Math.Round(100.0 * cp.Health / cp.MaxHealth)}%)" : string.Empty;
                if (cp.Attributes is CreatureAttributes attrs)
                {
                    data.CreatureStats.Add(new AppraisalStatRow("Strength", attrs.Strength.ToString(), ResolveAttrTone(ch, AttributeMask.Strength, failedTone)));
                    data.CreatureStats.Add(new AppraisalStatRow("Endurance", attrs.Endurance.ToString(), ResolveAttrTone(ch, AttributeMask.Endurance, failedTone)));
                    data.CreatureStats.Add(new AppraisalStatRow("Coordination", attrs.Coordination.ToString(), ResolveAttrTone(ch, AttributeMask.Coordination, failedTone)));
                    data.CreatureStats.Add(new AppraisalStatRow("Quickness", attrs.Quickness.ToString(), ResolveAttrTone(ch, AttributeMask.Quickness, failedTone)));
                    data.CreatureStats.Add(new AppraisalStatRow("Focus", attrs.Focus.ToString(), ResolveAttrTone(ch, AttributeMask.Focus, failedTone)));
                    data.CreatureStats.Add(new AppraisalStatRow("Self", attrs.Self.ToString(), ResolveAttrTone(ch, AttributeMask.Self, failedTone)));
                    data.CreatureStats.Add(new AppraisalStatRow("Health", $"{cp.Health} / {cp.MaxHealth}{healthPct}", ResolveAttrTone(ch, AttributeMask.Health, failedTone)));
                    data.CreatureStats.Add(new AppraisalStatRow("Stamina", $"{attrs.Stamina} / {attrs.MaxStamina}", ResolveAttrTone(ch, AttributeMask.Stamina, failedTone)));
                    data.CreatureStats.Add(new AppraisalStatRow("Mana", $"{attrs.Mana} / {attrs.MaxMana}", ResolveAttrTone(ch, AttributeMask.Mana, failedTone)));
                }
                else
                {
                    foreach (var lbl in new[] { "Strength", "Endurance", "Coordination", "Quickness", "Focus", "Self" })
                        data.CreatureStats.Add(new AppraisalStatRow(lbl, "???", AppraisalTone.AssessFailed));
                    data.CreatureStats.Add(new AppraisalStatRow("Health", $"{cp.Health} / {cp.MaxHealth}{healthPct}", ResolveAttrTone(ch, AttributeMask.Health, failedTone)));
                    data.CreatureStats.Add(new AppraisalStatRow("Stamina", "???", AppraisalTone.AssessFailed));
                    data.CreatureStats.Add(new AppraisalStatRow("Mana", "???", AppraisalTone.AssessFailed));
                }

                if (appraisal.ArmorLevels is BodyArmorLevels bal)
                {
                    AddBodyArmor(data, "Head AL", bal.Head);
                    AddBodyArmor(data, "Chest AL", bal.Chest);
                    AddBodyArmor(data, "Abdomen AL", bal.Abdomen);
                    AddBodyArmor(data, "Upper Arm AL", bal.UpperArm);
                    AddBodyArmor(data, "Lower Arm AL", bal.LowerArm);
                    AddBodyArmor(data, "Hand AL", bal.Hand);
                    AddBodyArmor(data, "Upper Leg AL", bal.UpperLeg);
                    AddBodyArmor(data, "Lower Leg AL", bal.LowerLeg);
                    AddBodyArmor(data, "Foot AL", bal.Foot);
                }
                foreach (var prot in data.ArmorProtections)
                    data.CreatureExtraLines.Add(new AppraisalLine($"{prot.Label}: {prot.Value}", prot.Tone));

                // Retail EoR 11.6096 CreatureExamineUI / CharExamineUI combat ratings & Enlightenment.
                AddCreatureCombatRatings(data.CreatureExtraLines, ints);
                if (ints.TryGetValue(PropertyInt.Enlightenment, out var enlight) && enlight > 0)
                    data.CreatureExtraLines.Add(new AppraisalLine($"Enlightenment: {enlight}"));
                if (isPlayer)
                {
                    if (ints.TryGetValue(PropertyInt.Gender, out var gen) && gen > 0)
                        data.CreatureExtraLines.Add(new AppraisalLine($"Gender: {(Gender)gen}"));
                    if ((strings.TryGetValue(PropertyString.MonarchsTitle, out var mon) && !string.IsNullOrEmpty(mon)) ||
                        (strings.TryGetValue(PropertyString.MonarchsName, out mon) && !string.IsNullOrEmpty(mon)))
                        data.CreatureExtraLines.Add(new AppraisalLine($"Monarch: {mon}"));
                    if (strings.TryGetValue(PropertyString.PatronsTitle, out var pat) && !string.IsNullOrEmpty(pat))
                        data.CreatureExtraLines.Add(new AppraisalLine($"Patron: {pat}"));
                    if (strings.TryGetValue(PropertyString.Fellowship, out var fel) && !string.IsNullOrEmpty(fel))
                        data.CreatureExtraLines.Add(new AppraisalLine($"Fellowship: {fel}"));
                    if (ints.TryGetValue(PropertyInt.NumDeaths, out var deaths) && deaths > 0)
                        data.CreatureExtraLines.Add(new AppraisalLine($"Deaths: {deaths}"));
                }
                if (!string.IsNullOrEmpty(data.Description))
                    data.CreatureExtraLines.Add(new AppraisalLine(data.Description));
                if (data.ShowUnenchantableLegend)
                    data.CreatureExtraLines.Add(new AppraisalLine("* = Unenchantable"));
            }

            if (appraisal.Spells != null && appraisal.Spells.Count > 0 && DatManager.PortalDat?.SpellTable != null)
            {
                foreach (var rawSpell in appraisal.Spells)
                {
                    var isEnchantment = (rawSpell & 0x80000000u) != 0;
                    var spellId = rawSpell & 0x7FFFFFFFu;
                    if (DatManager.PortalDat.SpellTable.Spells.TryGetValue(spellId, out var sb) && !string.IsNullOrEmpty(sb.Name))
                    {
                        if (isEnchantment)
                            data.Enchantments.Add(sb.Name);
                        else
                            data.Spells.Add(sb.Name);
                    }
                }
            }

            return data;
        }

        private static AppraisalTone ResolveHighlightTone(bool highlighted, bool beneficial) =>
            !highlighted ? AppraisalTone.Normal : beneficial ? AppraisalTone.ModHigh : AppraisalTone.ModLow;

        private static AppraisalTone ResolveAttrTone(AttributeHighlight? h, AttributeMask mask, AppraisalTone fallback) =>
            fallback == AppraisalTone.AssessFailed
                ? AppraisalTone.AssessFailed
                : h is AttributeHighlight ah && ah.Highlights.HasFlag(mask)
                    ? (ah.Colors.HasFlag(mask) ? AppraisalTone.ModHigh : AppraisalTone.ModLow)
                    : fallback;

        private static void AddArmorProt(List<AppraisalStatRow> list, string label, float value, int armorLevel, ArmorHighlight? h, ArmorMask mask)
        {
            var tone = ResolveHighlightTone(h is ArmorHighlight ah && ah.Highlights.HasFlag(mask), h?.Colors.HasFlag(mask) ?? false);
            list.Add(new AppraisalStatRow(label, FormatArmorProtection(value, armorLevel), tone));
        }

        private static string FormatArmorProtection(float mod, int armorLevel)
        {
            var rating = mod >= 2.0f ? "Unparalleled"
                : mod >= 1.6f ? "Excellent"
                : mod >= 1.2f ? "Above Average"
                : mod >= 0.8f ? "Average"
                : mod >= 0.4f ? "Below Average"
                : "Poor";
            return armorLevel > 0
                ? $"{rating} ({(int)Math.Round(armorLevel * mod)})"
                : $"{rating} ({mod:0.00})";
        }

        private static void AddWieldRequirementSlot(
            AppraisalData data,
            Dictionary<PropertyInt, int> ints,
            PropertyInt reqProp,
            PropertyInt typeProp,
            PropertyInt diffProp,
            bool isPrimarySlot)
        {
            if (!ints.TryGetValue(reqProp, out var reqInt) || reqInt <= 0)
                return;
            ints.TryGetValue(typeProp, out var typeVal);
            ints.TryGetValue(diffProp, out var diffVal);
            var req = (WieldRequirement)reqInt;
            if (isPrimarySlot && (req == WieldRequirement.Skill || req == WieldRequirement.RawSkill) && typeVal > 0 && diffVal > 0)
            {
                data.RequiredSkillId = typeVal;
                data.RequiredSkillName = ((Skill)typeVal).ToString();
                data.RequiredSkillLevel = diffVal;
                return;
            }

            var text = req switch
            {
                WieldRequirement.Skill => $"Wield requires {(Skill)typeVal} {diffVal}",
                WieldRequirement.RawSkill => $"Wield requires base {(Skill)typeVal} {diffVal}",
                WieldRequirement.Attrib => $"Wield requires {(PropertyAttribute)typeVal} {diffVal}",
                WieldRequirement.RawAttrib => $"Wield requires base {(PropertyAttribute)typeVal} {diffVal}",
                WieldRequirement.SecondaryAttrib => $"Wield requires {(PropertyAttribute2nd)typeVal} {diffVal}",
                WieldRequirement.RawSecondaryAttrib => $"Wield requires base {(PropertyAttribute2nd)typeVal} {diffVal}",
                WieldRequirement.Level => $"Wield requires level {diffVal}",
                WieldRequirement.Training => $"Wield requires {(Skill)typeVal} to be {(SkillAdvancementClass)diffVal}",
                WieldRequirement.CreatureType => $"Wield requires {(CreatureType)typeVal}",
                WieldRequirement.HeritageType => $"Wield requires {(HeritageGroup)typeVal}",
                _ => null
            };
            if (!string.IsNullOrEmpty(text))
                data.WieldRequirements.Add(text);
        }

        private static void AddGearRating(List<string> ratings, Dictionary<PropertyInt, int> ints, PropertyInt prop, string label)
        {
            if (ints.TryGetValue(prop, out var val) && val != 0)
                ratings.Add($"{label} {val}");
        }

        private static void AddCreatureCombatRatings(List<AppraisalLine> lines, Dictionary<PropertyInt, int> ints)
        {
            var dmg = ints.GetValueOrDefault(PropertyInt.DamageRating);
            var dmgRes = ints.GetValueOrDefault(PropertyInt.DamageResistRating);
            var crit = ints.GetValueOrDefault(PropertyInt.CritRating);
            var critDmg = ints.GetValueOrDefault(PropertyInt.CritDamageRating);
            var critRes = ints.GetValueOrDefault(PropertyInt.CritResistRating);
            var critDmgRes = ints.GetValueOrDefault(PropertyInt.CritDamageResistRating);
            if (dmg != 0 || critDmg != 0 || dmgRes != 0 || critDmgRes != 0)
                lines.Add(new AppraisalLine($"Dmg/CritDmg: Rating {dmg}/{critDmg}, Resist {dmgRes}/{critDmgRes}"));
            if (crit != 0 || critRes != 0)
                lines.Add(new AppraisalLine($"Crit: Rating {crit}, Resist {critRes}"));

            var op = ints.GetValueOrDefault(PropertyInt.Overpower);
            var opRes = ints.GetValueOrDefault(PropertyInt.OverpowerResist);
            if (op != 0 || opRes != 0)
                lines.Add(new AppraisalLine($"Overpower %: +{op}/-{opRes}"));

            var pkDmg = ints.GetValueOrDefault(PropertyInt.PKDamageRating);
            var pkRes = ints.GetValueOrDefault(PropertyInt.PKDamageResistRating);
            if (pkDmg != 0 || pkRes != 0)
                lines.Add(new AppraisalLine($"PK Dmg/Res: {pkDmg}/{pkRes}"));

            var dotRes = ints.GetValueOrDefault(PropertyInt.DotResistRating);
            var lifeRes = ints.GetValueOrDefault(PropertyInt.LifeResistRating);
            if (dotRes != 0 || lifeRes != 0)
                lines.Add(new AppraisalLine($"DoT/Life Resist: {dotRes}/{lifeRes}"));

            var healBoost = ints.GetValueOrDefault(PropertyInt.HealingBoostRating);
            if (healBoost != 0)
                lines.Add(new AppraisalLine($"Healing Boost: {healBoost}"));
        }

        private static string FormatArmorCoverage(EquipMask locs)
        {
            var cov = locs & (EquipMask.HeadWear | EquipMask.ChestArmor | EquipMask.AbdomenArmor | EquipMask.UpperArmArmor | EquipMask.LowerArmArmor | EquipMask.HandWear | EquipMask.UpperLegArmor | EquipMask.LowerLegArmor | EquipMask.FootWear);
            if (cov == EquipMask.None)
                return null;

            var parts = new List<string>();
            if (cov.HasFlag(EquipMask.HeadWear)) parts.Add("Head");
            if (cov.HasFlag(EquipMask.ChestArmor)) parts.Add("Chest");
            if (cov.HasFlag(EquipMask.AbdomenArmor)) parts.Add("Abdomen");
            if (cov.HasFlag(EquipMask.UpperArmArmor)) parts.Add("Upper Arms");
            if (cov.HasFlag(EquipMask.LowerArmArmor)) parts.Add("Lower Arms");
            if (cov.HasFlag(EquipMask.HandWear)) parts.Add("Hands");
            if (cov.HasFlag(EquipMask.UpperLegArmor)) parts.Add("Upper Legs");
            if (cov.HasFlag(EquipMask.LowerLegArmor)) parts.Add("Lower Legs");
            if (cov.HasFlag(EquipMask.FootWear)) parts.Add("Feet");
            return parts.Count > 0 ? string.Join(", ", parts) : null;
        }

        private static void AddBodyArmor(AppraisalData data, string label, uint level)
        {
            if (level == 0)
                return;
            // Retail CharExamineUI / CreatureExamineUI encodes unenchantable body AL as >= 9999 -> *(level - 9999).
            if (level >= 9999u)
            {
                data.ShowUnenchantableLegend = true;
                data.CreatureExtraLines.Add(new AppraisalLine($"{label}: *{level - 9999u}"));
            }
            else
                data.CreatureExtraLines.Add(new AppraisalLine($"{label}: {level}"));
        }

        private static int ComputeItemLevel(ulong gainedXp, ulong baseXp, int maxLevel, ItemXpStyle xpStyle)
        {
            if (baseXp == 0 || gainedXp < baseXp)
                return 0;

            int level;
            switch (xpStyle)
            {
                case ItemXpStyle.Fixed:
                    level = (int)Math.Floor((double)gainedXp / baseXp);
                    break;
                case ItemXpStyle.FixedPlusBase:
                    level = gainedXp < baseXp * 3 ? 1 : (int)Math.Floor((double)(gainedXp - baseXp) / baseXp);
                    break;
                default:
                    level = 0;
                    var levelXp = baseXp;
                    var remainXp = gainedXp;
                    while (remainXp >= levelXp)
                    {
                        level++;
                        remainXp -= levelXp;
                        levelXp *= 2;
                    }
                    break;
            }
            return Math.Min(level, maxLevel);
        }

        private static ulong ComputeItemLevelTotalXp(int itemLevel, ulong baseXp, int maxLevel, ItemXpStyle xpStyle)
        {
            if (itemLevel < 1)
                return 0;
            if (itemLevel > maxLevel)
                itemLevel = maxLevel;
            if (itemLevel == 1)
                return baseXp;

            switch (xpStyle)
            {
                case ItemXpStyle.Fixed:
                    return (ulong)itemLevel * baseXp;
                case ItemXpStyle.FixedPlusBase:
                    return (ulong)itemLevel * baseXp + baseXp;
                default:
                    var levelXp = baseXp;
                    var totalXp = baseXp;
                    for (var i = itemLevel - 1; i > 0; i--)
                    {
                        levelXp *= 2;
                        totalXp += levelXp;
                    }
                    return totalXp;
            }
        }

        private static HudItemEntry ToHudItemEntry(KnownObject item, bool selected, int slotIndex = 0, int containedItemCount = 0)
        {
            var w = item.Weenie;
            var isContainer = ObjectTable.IsContainerObject(item);
            var structure = w.MaxStructure is ushort maxS && maxS > 0 && w.Structure is ushort curS
                ? Math.Clamp(curS / (float)maxS, 0f, 1f)
                : 1f;
            return new HudItemEntry
            {
                ObjectId = item.Id,
                Name = w.Name ?? $"Item 0x{item.Id:X8}",
                Icon = new ItemIconSpec(w.IconId, w.IconUnderlayId ?? 0, w.IconOverlayId ?? 0, w.Type, w.UiEffects ?? UiEffects.Undef),
                StackCount = Math.Max(1, (int)item.StackSize),
                MaxStackSize = w.MaxStackSize ?? 0,
                WeenieClassId = w.ClassId,
                Burden = w.Burden ?? 0,
                Value = (int)item.Value,
                EquipSlot = item.WieldLocation,
                ValidLocations = w.ValidLocations ?? EquipMask.None,
                IsContainer = isContainer,
                ItemsCapacity = w.ItemsCapacity ?? 0,
                ItemCount = containedItemCount,
                StructureFraction = structure,
                ContainerId = item.ContainerId,
                SlotIndex = slotIndex,
                Selected = selected
            };
        }

        private static CharacterSlotInfo? PickAutoCharacter(IReadOnlyList<CharacterSlotInfo> sorted, string name, int? oneBasedIndex)
        {
            if (sorted.Count == 0)
                return null;

            if (!string.IsNullOrEmpty(name))
            {
                foreach (var c in sorted)
                    if (string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase))
                        return c;
            }

            if (oneBasedIndex is int idx && idx >= 1 && idx <= sorted.Count)
                return sorted[idx - 1];

            return null;
        }

        private static ChatMessageType ResolveChatMessageType(ChatMessage chat)
        {
            if (chat.Type is ChatMessageType explicitType)
                return explicitType;

            if (chat.Kind == ChatKind.Transient)
                return (ChatMessageType)ChatManager.TransientNoticeChannel;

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

        private static (string Line, UiColor Color) FormatChatMessage(ChatMessage chat, ChatMessageType chatType)
        {
            if (chat == null)
                return (null, UiColor.White);

            if (chat.Kind == ChatKind.Error)
            {
                if (chat.Error.ErrorWithText == WeenieErrorWithString.YouHaveEnteredThe_Channel && !string.IsNullOrEmpty(chat.Text))
                    return ($"You have entered the {chat.Text} channel.", ChatManager.GetChannelColor(ChatMessageType.Broadcast));
                if (chat.Error.ErrorWithText == WeenieErrorWithString.YouHaveLeftThe_Channel && !string.IsNullOrEmpty(chat.Text))
                    return ($"You have left the {chat.Text} channel.", ChatManager.GetChannelColor(ChatMessageType.Broadcast));
                if (string.IsNullOrEmpty(chat.Text))
                    return (chat.Error.Error != 0 ? CombatMessageFormatter.FormatWeenieError(chat.Error.Error) : null, ChatManager.GetChannelColor(ChatMessageType.Combat));
            }

            var color = chat.Kind == ChatKind.Error && chatType == ChatMessageType.Broadcast
                ? ChatManager.GetChannelColor(ChatMessageType.Combat)
                : ChatManager.GetChannelColor(chatType);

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

        private bool IsIncomingChatSquelched(ChatMessage chat)
        {
            if (client == null || chat == null)
                return false;
            if (chat.Kind != ChatKind.Speech && chat.Kind != ChatKind.Tell && chat.Kind != ChatKind.Emote
                && chat.Kind != ChatKind.Room && chat.Kind != ChatKind.Channel)
                return false;

            var squelched = client.Social.GetSquelchedCharacters();
            if (squelched.Length == 0)
                return false;

            for (var i = 0; i < squelched.Length; i++)
            {
                var sq = squelched[i];
                if (chat.SenderId != 0 && sq.CharacterId == chat.SenderId)
                    return true;
                if (!string.IsNullOrEmpty(chat.SenderName) && !string.IsNullOrEmpty(sq.Info.Name)
                    && string.Equals(sq.Info.Name, chat.SenderName, StringComparison.OrdinalIgnoreCase))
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

        private string BuildJournalFilePath(string characterName)
        {
            var worldName = client?.Session.Server?.Name;
            if (string.IsNullOrWhiteSpace(worldName))
                worldName = options.Features.ClientVersionString == "c119" ? "CustomDM" : "Dereth";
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

        private void SyncHousePanelState()
        {
            if (hud == null || client == null)
                return;

            hud.CurrentUnixSeconds = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var h = hud.House;
            h.PurchaseCooldownTimestamp = (uint)Math.Max(0, client.Character.GetInt(PropertyInt.HousePurchaseTimestamp) ?? 0);

            if (client.Character.House is HouseData data)
            {
                h.HasHouse = true;
                h.HouseTypeId = (int)data.Type;
                h.BuyTime = data.BuyTime;
                h.RentTime = data.RentTime;
                h.MaintenanceFree = data.MaintenanceFree;
                if (data.Type != HouseType.Apartment && data.Position.Cell != 0 && HudMapState.TryCellIdToCoords(data.Position.Cell, out var hx, out var hy))
                {
                    h.HasCoordinates = true;
                    h.CoordX = hx;
                    h.CoordY = hy;
                }
                else
                    h.HasCoordinates = false;

                h.BuyCosts.Clear();
                if (data.Buy != null)
                    for (var i = 0; i < data.Buy.Count; i++)
                    {
                        var p = data.Buy[i];
                        h.BuyCosts.Add(new HudHousePaymentEntry(p.Amount, p.Paid, p.ClassId, p.Name ?? string.Empty, p.PluralName ?? string.Empty));
                    }

                h.RentCosts.Clear();
                if (data.Rent != null)
                    for (var i = 0; i < data.Rent.Count; i++)
                    {
                        var p = data.Rent[i];
                        h.RentCosts.Add(new HudHousePaymentEntry(p.Amount, p.Paid, p.ClassId, p.Name ?? string.Empty, p.PluralName ?? string.Empty));
                    }
            }
            else
                h.Clear();
        }

        private void SyncSalvageHousingAndBarber(Vector3 playerOrigin)
        {
            if (hud == null || client == null)
                return;

            var ch = client.Character;

            // Remove salvaged or moved items no longer owned by the player.
            if (hud.Salvage.IsOpen)
            {
                if (!IsObjectOwnedByPlayer(hud.Salvage.ToolId))
                    hud.CloseSalvagePanel();
                else
                    for (var i = hud.Salvage.Items.Count - 1; i >= 0; i--)
                        if (!IsObjectOwnedByPlayer(hud.Salvage.Items[i].ObjectId))
                            hud.Salvage.RemoveItem(hud.Salvage.Items[i].ObjectId);
            }

            var salvageVer = ch.SalvageResultVersion;
            if (salvageVer != lastSalvageResultVersion)
            {
                lastSalvageResultVersion = salvageVer;
                if (ch.LastSalvageResult is GameEventSalvageOperationsResult sr)
                {
                    var entries = new List<HudSalvageResultEntry>(sr.Results?.Count ?? 0);
                    if (sr.Results != null)
                        for (var i = 0; i < sr.Results.Count; i++)
                        {
                            var r = sr.Results[i];
                            entries.Add(new HudSalvageResultEntry(FormatEnumLabel(r.Material.ToString()), r.Workmanship, r.Units));
                        }

                    var notSalv = new List<string>(sr.NotSalvageable?.Count ?? 0);
                    if (sr.NotSalvageable != null)
                        for (var i = 0; i < sr.NotSalvageable.Count; i++)
                        {
                            var name = client.Objects.TryGet(sr.NotSalvageable[i], out var obj) && !string.IsNullOrWhiteSpace(obj.Name)
                                ? obj.Name
                                : "item";
                            notSalv.Add(name);
                        }

                    var lines = HudSalvageState.FormatResultMessages(FormatEnumLabel(sr.SkillUsed.ToString()), entries, notSalv, sr.AugmentationBonus);
                    var color = ChatManager.GetChannelColor(ChatMessageType.Salvaging);
                    for (var i = 0; i < lines.Count; i++)
                        hud.AddChatMessage(lines[i], color, ChatMessageType.Salvaging);
                }
            }

            var profileVer = ch.HouseProfileVersion;
            if (profileVer != lastHouseProfileVersion)
            {
                lastHouseProfileVersion = profileVer;
                if (ch.ActiveHouseProfile is GameEventHouseProfile hp)
                {
                    var buy = new List<HudHousePaymentEntry>(hp.Profile.Buy?.Count ?? 0);
                    if (hp.Profile.Buy != null)
                        for (var i = 0; i < hp.Profile.Buy.Count; i++)
                        {
                            var p = hp.Profile.Buy[i];
                            buy.Add(new HudHousePaymentEntry(p.Amount, p.Paid, p.ClassId, p.Name ?? string.Empty, p.PluralName ?? string.Empty));
                        }

                    var rent = new List<HudHousePaymentEntry>(hp.Profile.Rent?.Count ?? 0);
                    if (hp.Profile.Rent != null)
                        for (var i = 0; i < hp.Profile.Rent.Count; i++)
                        {
                            var p = hp.Profile.Rent[i];
                            rent.Add(new HudHousePaymentEntry(p.Amount, p.Paid, p.ClassId, p.Name ?? string.Empty, p.PluralName ?? string.Empty));
                        }

                    hud.CloseSalvagePanel();
                    hud.Slumlord.Open(
                        hp.SlumlordId,
                        hp.Profile.DwellingId,
                        hp.Profile.OwnerId,
                        hp.Profile.OwnerName,
                        (int)hp.Profile.Type,
                        hp.Profile.MinLevel,
                        hp.Profile.MaxLevel,
                        hp.Profile.MinAllegianceRank,
                        hp.Profile.MaxAllegianceRank,
                        hp.Profile.MaintenanceFree,
                        buy,
                        rent);
                }
            }

            var txVer = ch.HouseTransactionVersion;
            if (txVer != lastHouseTransactionVersion)
            {
                lastHouseTransactionVersion = txVer;
                if (hud.Slumlord.IsOpen && hud.Slumlord.SlumlordId != 0)
                    client.QuerySlumlord(hud.Slumlord.SlumlordId);
                client.QueryHouse();
            }

            // Retail gmSlumlordUI auto-closes once the player moves more than 9.0 meters from the slumlord.
            if (hud.Slumlord.IsOpen)
            {
                if (!client.Objects.TryGet(hud.Slumlord.SlumlordId, out var lordObj) || !lordObj.Position.IsInWorld)
                    hud.CloseSlumlordPanel();
                else if (Vector3.Distance(playerOrigin, KnownObjectBridge.ToWorldOrigin(lordObj.Position)) > 9.0f)
                    hud.CloseSlumlordPanel();
                else
                {
                    for (var i = hud.Slumlord.BuyStagedItems.Count - 1; i >= 0; i--)
                        if (!IsObjectOwnedByPlayer(hud.Slumlord.BuyStagedItems[i].ObjectId))
                            hud.Slumlord.BuyStagedItems.RemoveAt(i);
                    for (var i = hud.Slumlord.RentStagedItems.Count - 1; i >= 0; i--)
                        if (!IsObjectOwnedByPlayer(hud.Slumlord.RentStagedItems[i].ObjectId))
                            hud.Slumlord.RentStagedItems.RemoveAt(i);
                }
            }

            var barberVer = ch.BarberVersion;
            if (barberVer != lastBarberVersion)
            {
                lastBarberVersion = barberVer;
                if (ch.ActiveBarber is GameEventStartBarber b)
                {
                    var heritage = (uint)Math.Max(1, ch.GetInt(PropertyInt.HeritageGroup) ?? 1);
                    var gender = (uint)Math.Max(1, ch.GetInt(PropertyInt.Gender) ?? 1);
                    var headObj = b.HeadObject;
                    if (headObj == 0 && bridge.TryGetVisual(client.Objects.PlayerId, out var playerVis) && playerVis.Appearance.PartSwaps != null)
                        for (var i = 0; i < playerVis.Appearance.PartSwaps.Count; i++)
                            if (playerVis.Appearance.PartSwaps[i].PartIndex == 0x10)
                            {
                                headObj = playerVis.Appearance.PartSwaps[i].PartId;
                                break;
                            }
                    hud.Barber.Open(
                        new HudBarberFinishData(
                            b.BasePalette,
                            headObj,
                            b.HairTexture,
                            b.DefaultHairTexture,
                            b.EyesTexture,
                            b.DefaultEyesTexture,
                            b.NoseTexture,
                            b.DefaultNoseTexture,
                            b.MouthTexture,
                            b.DefaultMouthTexture,
                            b.SkinPalette,
                            b.HairPalette,
                            b.EyesPalette,
                            b.SetupId,
                            (uint)Math.Max(0, b.Option1),
                            (uint)Math.Max(0, b.Option2)),
                        heritage,
                        gender);
                }
            }
        }

        private void OnItemDroppedOnSalvage(HudItemDragPayload payload)
        {
            if (client == null || hud == null || !hud.Salvage.IsOpen)
                return;

            var objectId = payload.Item.ObjectId;
            if (!IsObjectOwnedByPlayer(objectId) || !client.Objects.TryGet(objectId, out var obj))
            {
                EnqueueFeedback("You must own that item to salvage it.");
                return;
            }

            if (ObjectTable.IsContainerObject(obj))
            {
                var added = StageSalvageContainerRecursive(objectId);
                if (added == 0)
                    EnqueueFeedback($"No salvageable items found in {obj.Name}.");
                return;
            }

            if (!TryStageSalvageObject(obj, out var reason) && !string.IsNullOrEmpty(reason))
                EnqueueFeedback(reason);
        }

        private int StageSalvageContainerRecursive(uint containerId)
        {
            var added = 0;
            foreach (var child in client.Objects.GetContainerItems(containerId))
                if (ObjectTable.IsContainerObject(child))
                    added += StageSalvageContainerRecursive(child.Id);
                else if (TryStageSalvageObject(child, out _))
                    added++;
            return added;
        }

        private static bool IsValidSalvageMaterial(MaterialType mat)
        {
            var id = (int)mat;
            if (id <= 0 || id > 77)
                return false;
            // Retail TinkeringSystem::IsValidMaterialType rejects generic material categories (Cloth=3, Gem=9, Metal=56, Stone=65, Wood=72).
            return id is not (3 or 9 or 56 or 65 or 72);
        }

        private void DisplayHouseAccessRestrictions(HouseAccess access)
        {
            if (hud == null)
                return;

            var color = ChatManager.GetChannelColor(ChatMessageType.System);
            var openText = (access.Flags & HARBitfield.OpenHouse) != 0 ? "open to the public" : "closed to the public";
            hud.AddChatMessage($"Your house is currently {openText}.", color, ChatMessageType.System);
            if ((access.Flags & HARBitfield.AllegianceGuests) != 0)
                hud.AddChatMessage("Your allegiance has guest access.", color, ChatMessageType.System);
            if ((access.Flags & HARBitfield.AllegianceStorage) != 0)
                hud.AddChatMessage("Your allegiance has storage access.", color, ChatMessageType.System);

            if (access.Guests == null || access.Guests.Count == 0)
            {
                hud.AddChatMessage("Guest list is empty.", color, ChatMessageType.System);
                return;
            }

            var names = new List<string>(access.Guests.Count);
            foreach (var g in access.Guests)
            {
                var label = !string.IsNullOrWhiteSpace(g.Name) ? g.Name : $"0x{g.CharacterId:X8}";
                if (g.HasStorageAccess)
                    label += " (storage)";
                names.Add(label);
            }
            hud.AddChatMessage($"Guests ({names.Count}): {string.Join(", ", names)}", color, ChatMessageType.System);
        }

        private void DisplayAvailableHouses(GameEventAvailableHouses ev)
        {
            if (hud == null)
                return;

            var color = ChatManager.GetChannelColor(ChatMessageType.System);
            var typeName = HudHouseState.FormatHouseTypeName((int)ev.Type);
            if (ev.TotalAvailable <= 0)
            {
                hud.AddChatMessage($"There are no {typeName} dwellings currently available.", color, ChatMessageType.System);
                return;
            }

            hud.AddChatMessage($"Available {typeName} dwellings: {ev.TotalAvailable}", color, ChatMessageType.System);
            if (ev.Locations != null && ev.Locations.Count > 0)
            {
                var coords = new List<string>(ev.Locations.Count);
                foreach (var cellId in ev.Locations)
                    if (HudMapState.TryCellIdToCoords(cellId, out var cx, out var cy))
                        coords.Add(HudMapState.FormatCoordinates(cx, cy));
                if (coords.Count > 0)
                    hud.AddChatMessage($"Locations: {string.Join(", ", coords)}", color, ChatMessageType.System);
            }
        }

        private bool TryStageSalvageObject(KnownObject obj, out string refusal)
        {
            refusal = null;
            if (obj == null || hud == null || !hud.Salvage.IsOpen)
                return false;

            if (obj.Id == hud.Salvage.ToolId)
            {
                refusal = "You cannot salvage the salvaging tool itself.";
                return false;
            }
            if (hud.Salvage.Contains(obj.Id))
                return false;

            var w = obj.Weenie;
            if (w.ObjectFlags.HasFlag(ObjectDescriptionFlag.Retained))
            {
                refusal = $"The {obj.Name} is retained and cannot be salvaged.";
                return false;
            }
            if (!w.Material.HasValue || !IsValidSalvageMaterial(w.Material.Value))
            {
                refusal = $"The {obj.Name} has no salvageable material.";
                return false;
            }
            if (w.Structure.HasValue && w.Structure.Value >= 100)
            {
                refusal = $"The {obj.Name} is already full salvage.";
                return false;
            }

            var allowMultiple = client.Character.HasOption(CharacterOptions2.SalvageMultiple);
            if (!allowMultiple && hud.Salvage.Items.Count > 0
                && client.Objects.TryGet(hud.Salvage.Items[0].ObjectId, out var first)
                && first.Weenie.Material != w.Material)
            {
                refusal = "Enable Salvage Multiple Materials in Character Options to salvage mixed materials at once.";
                return false;
            }

            return hud.Salvage.AddItem(ToHudItemEntry(obj, selected: false));
        }

        private void OnItemDroppedOnSlumlord(HudItemDragPayload payload)
        {
            if (client == null || hud == null || !hud.Slumlord.IsOpen)
                return;

            var objectId = payload.Item.ObjectId;
            if (!IsObjectOwnedByPlayer(objectId) || !client.Objects.TryGet(objectId, out var obj))
            {
                EnqueueFeedback("You must own that item to pay for housing.");
                return;
            }

            if (ObjectTable.IsContainerObject(obj))
            {
                var added = StageSlumlordContainerRecursive(objectId);
                if (added == 0)
                    EnqueueFeedback($"No required payment items found in {obj.Name}.");
                return;
            }

            if (!hud.Slumlord.TryStageItem(ToHudItemEntry(obj, selected: false)))
                EnqueueFeedback($"The {obj.Name} is not required for this payment.");
        }

        private int StageSlumlordContainerRecursive(uint containerId)
        {
            var added = 0;
            foreach (var child in client.Objects.GetContainerItems(containerId))
                if (ObjectTable.IsContainerObject(child))
                    added += StageSlumlordContainerRecursive(child.Id);
                else if (hud.Slumlord.TryStageItem(ToHudItemEntry(child, selected: false)))
                    added++;
            return added;
        }

        private bool HandleHouseSlashCommand(HudController controller, string[] parts)
        {
            if (client == null || client.Session.State != ClientSessionState.InWorld)
                return true;

            var sub = parts.Length >= 2 ? parts[1].ToLowerInvariant() : "query";
            switch (sub)
            {
                case "query":
                    client.QueryHouse();
                    return true;
                case "recall":
                    client.TeleToHouse();
                    return true;
                case "mansion":
                case "mansion_recall":
                case "alleg_recall":
                    client.TeleToMansion();
                    return true;
                case "open":
                    client.SetOpenHouseStatus(true);
                    return true;
                case "close":
                    client.SetOpenHouseStatus(false);
                    return true;
                case "hooks":
                    if (parts.Length >= 3 && (parts[2].Equals("on", StringComparison.OrdinalIgnoreCase) || parts[2].Equals("off", StringComparison.OrdinalIgnoreCase)))
                        client.SetHouseHooksVisibility(parts[2].Equals("on", StringComparison.OrdinalIgnoreCase));
                    else
                        controller.AddChatMessage("Usage: /house hooks <on|off>", ChatManager.GetChannelColor(ChatMessageType.System), ChatMessageType.System);
                    return true;
                case "abandon":
                    controller.ShowLocalConfirmation("Are you sure you want to abandon your house?", accepted =>
                    {
                        if (!accepted)
                            return;
                        controller.ShowLocalConfirmation("Abandoning your house is permanent and forfeits all rent paid. Abandon house?", confirmed =>
                        {
                            if (confirmed)
                                client?.AbandonHouse();
                        });
                    });
                    return true;
                case "boot_all":
                    client.BootAllHouseGuests();
                    return true;
                case "boot":
                    if (parts.Length >= 3 && parts[2].Equals("-all", StringComparison.OrdinalIgnoreCase))
                        client.BootAllHouseGuests();
                    else if (parts.Length >= 3)
                        client.BootHouseGuest(string.Join(' ', parts, 2, parts.Length - 2));
                    else
                        controller.AddChatMessage("Usage: /house boot <-all|player>", ChatManager.GetChannelColor(ChatMessageType.System), ChatMessageType.System);
                    return true;
                case "guest":
                    if (parts.Length >= 3)
                    {
                        var action = parts[2].ToLowerInvariant();
                        var target = parts.Length >= 4 ? string.Join(' ', parts, 3, parts.Length - 3) : string.Empty;
                        if (action == "add" && !string.IsNullOrWhiteSpace(target))
                            client.AddHouseGuest(target);
                        else if (action == "remove" && !string.IsNullOrWhiteSpace(target))
                            client.RemoveHouseGuest(target);
                        else if (action == "clear" || action == "remove_all")
                            client.RemoveAllHouseGuests();
                        else if (action == "add_allegiance")
                            client.ModifyAllegianceHouseGuestPermission(true);
                        else if (action == "remove_allegiance")
                            client.ModifyAllegianceHouseGuestPermission(false);
                        else if (action == "list")
                            client.RequestHouseGuestList();
                        else
                            controller.AddChatMessage("Usage: /house guest <add|remove|remove_all|add_allegiance|remove_allegiance|list> [player]", ChatManager.GetChannelColor(ChatMessageType.System), ChatMessageType.System);
                    }
                    else
                        client.RequestHouseGuestList();
                    return true;
                case "storage":
                    if (parts.Length >= 3)
                    {
                        var action = parts[2].ToLowerInvariant();
                        var target = parts.Length >= 4 ? string.Join(' ', parts, 3, parts.Length - 3) : string.Empty;
                        if (action == "add" && !string.IsNullOrWhiteSpace(target))
                            client.ChangeHouseStoragePermission(target, true);
                        else if (action == "remove" && !string.IsNullOrWhiteSpace(target))
                            client.ChangeHouseStoragePermission(target, false);
                        else if (action == "addall" || action == "add_all")
                            client.AddAllHouseStoragePermission();
                        else if (action == "removeall" || action == "remove_all")
                            client.RemoveAllHouseStoragePermission();
                        else if (action == "add_allegiance")
                            client.ModifyAllegianceHouseStoragePermission(true);
                        else if (action == "remove_allegiance")
                            client.ModifyAllegianceHouseStoragePermission(false);
                        else
                            controller.AddChatMessage("Usage: /house storage <add|remove|add_all|remove_all|add_allegiance|remove_allegiance> [player]", ChatManager.GetChannelColor(ChatMessageType.System), ChatMessageType.System);
                    }
                    else
                        controller.AddChatMessage("Usage: /house storage <add|remove|add_all|remove_all|add_allegiance|remove_allegiance> [player]", ChatManager.GetChannelColor(ChatMessageType.System), ChatMessageType.System);
                    return true;
                case "allegiance":
                    if (parts.Length >= 4)
                    {
                        var scope = parts[2].ToLowerInvariant();
                        var enable = parts[3].Equals("on", StringComparison.OrdinalIgnoreCase) || parts[3].Equals("add", StringComparison.OrdinalIgnoreCase);
                        if (scope == "guest")
                            client.ModifyAllegianceHouseGuestPermission(enable);
                        else if (scope == "storage")
                            client.ModifyAllegianceHouseStoragePermission(enable);
                        else
                            controller.AddChatMessage("Usage: /house allegiance <guest|storage> <on|off>", ChatManager.GetChannelColor(ChatMessageType.System), ChatMessageType.System);
                    }
                    else
                        controller.AddChatMessage("Usage: /house allegiance <guest|storage> <on|off>", ChatManager.GetChannelColor(ChatMessageType.System), ChatMessageType.System);
                    return true;
                case "available":
                    var houseType = parts.Length >= 3 ? parts[2].ToLowerInvariant() switch
                    {
                        "cottage" => HouseType.Cottage,
                        "villa" => HouseType.Villa,
                        "mansion" => HouseType.Mansion,
                        "apartment" => HouseType.Apartment,
                        _ => HouseType.Cottage
                    } : HouseType.Cottage;
                    client.ListAvailableHouses(houseType);
                    return true;
                default:
                    controller.AddChatMessage("Usage: /house <query|recall|mansion_recall|open|close|hooks|abandon|boot|guest|storage|available>", ChatManager.GetChannelColor(ChatMessageType.System), ChatMessageType.System);
                    return true;
            }
        }

        private static string FormatEnumLabel(string raw)
        {
            if (string.IsNullOrEmpty(raw))
                return string.Empty;
            var sb = new System.Text.StringBuilder(raw.Length + 4);
            for (var i = 0; i < raw.Length; i++)
            {
                var c = raw[i];
                if (i > 0 && char.IsUpper(c) && !char.IsUpper(raw[i - 1]))
                    sb.Append(' ');
                sb.Append(c);
            }
            return sb.ToString();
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

        private static string FormatDatPosition(ACE.DatLoader.Entity.Position pos)
        {
            if (pos == null || pos.ObjCellID == 0)
                return string.Empty;
            return HudMapState.TryCellIdToCoords(pos.ObjCellID, out var cx, out var cy)
                ? HudMapState.FormatCoordinates(cx, cy)
                : "Indoors";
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
            else if ((flags & ObjectDescriptionFlag.Attackable) != 0 && (flags & ObjectDescriptionFlag.Player) == 0)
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

        private static string FormatLoginRejection(string prefix, AggregateException ex)
        {
            var inner = ex?.Flatten().InnerExceptions.FirstOrDefault() ?? (Exception)ex;
            if (inner is LoginRejectedException rejected && rejected.ErrorCode is uint code)
                return FormatCharacterError((CharacterError)code);
            // Retail gmDisconnectedUI.c:49-57 resolves NetError (ErrorTableId / ErrorStringId) from DAT StringTable.
            if (inner is ClientConnectionException connEx && connEx.Closed.ErrorStringId != 0)
            {
                var resolved = TryResolveDatString(connEx.Closed.ErrorTableId, connEx.Closed.ErrorStringId);
                if (!string.IsNullOrWhiteSpace(resolved))
                    return resolved;
            }
            return inner != null ? $"{prefix}: {inner.Message}" : prefix;
        }

        private static string TryResolveDatString(uint tableId, uint stringId)
        {
            var resolvedTableId = tableId != 0 ? tableId : 0x23000014u;
            var lang = DatManager.LanguageDat;
            if (lang != null && lang.AllFiles.ContainsKey(resolvedTableId))
            {
                var st = lang.ReadFromDat<ACE.DatLoader.FileTypes.StringTable>(resolvedTableId);
                if (st?.StringTableData != null)
                    for (var i = 0; i < st.StringTableData.Count; i++)
                        if (st.StringTableData[i].Id == stringId && st.StringTableData[i].Strings.Count > 0)
                            return st.StringTableData[i].Strings[0];
            }
            var portal = DatManager.PortalDat;
            if (portal != null && portal.AllFiles.ContainsKey(resolvedTableId))
            {
                var st = portal.ReadFromDat<ACE.DatLoader.FileTypes.StringTable>(resolvedTableId);
                if (st?.StringTableData != null)
                    for (var i = 0; i < st.StringTableData.Count; i++)
                        if (st.StringTableData[i].Id == stringId && st.StringTableData[i].Strings.Count > 0)
                            return st.StringTableData[i].Strings[0];
            }
            return null;
        }

        private static string FormatTaskError(string prefix, AggregateException ex)
        {
            var inner = ex?.Flatten().InnerExceptions.FirstOrDefault() ?? (Exception)ex;
            return inner != null ? $"{prefix}: {inner.Message}" : prefix;
        }
    }
}
