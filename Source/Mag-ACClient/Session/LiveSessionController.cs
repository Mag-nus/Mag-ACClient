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
        private long dddTotalBytes;
        private long dddReceivedBytes;
        private long dddStartTicks;
        private long dddLastDiskCheckTicks;
        private readonly DatPatchApplier datPatchApplier = new DatPatchApplier();
        private bool dddEndSent;
        private bool dddDiskSpaceFailed;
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
        private MotionCommand lastMouseTurnCmd = MotionCommand.Invalid;
        private float lastMouseTurnSpeed;
        private AnimatedObject attachedPlayerVisual;
        private uint selectedTargetId;
        private uint previousSelectedTargetId;
        private uint lastQueriedHealthTargetId;
        private uint lastQueriedManaTargetId;
        private uint openGroundContainerId;
        private uint activeGroundContainerId;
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
            uint TradeSlot,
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
        private uint lastAttackTargetId;
        private double lastAttackActivityTime = -100.0;
        private double attackCancelTime = -1.0;
        private float lastSentAttackPower = 0.5f;
        private (AttackHeight Height, float Power)? queuedAttack;
        private CombatMode? pendingCombatMode;
        private AttackHeight? heldAttackHeight;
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
            viewerOptions.OnCombatToggle = ToggleCombatMode;
            viewerOptions.OnCancelAttack = CancelActiveCombatAttack;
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
                        openGroundContainerId = 0;
                        activeGroundContainerId = 0;
                        hud?.CloseGroundContainer(notify: true);
                        ModRuntimeBridge.SetOpenGroundContainer(0);
                    }
                    else if (containerId != 0)
                        client?.Inventory.CloseGroundContainer(containerId);
                });
            preferences = ClientPreferencesStore.LoadOrDefault(options.PreferencesPath);
            ctx.ApplyPreferences(preferences);
            ModManager.SetSessionIdentity($"{options.Host}:{options.Port}", options.Account, null);
            StartConnection(ctx);
        }

        private void StartConnection(GameWindowContext ctx)
        {
            DisposeClient();
            loginTask = null;
            pendingIntroCharacterList = null;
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

            pregame = new PregameController(PregameScreenMode.Login, loadRetailLayouts: true)
            {
                WorldName = "Dereth",
                ExitRequested = ctx.Close
            };
            pregame.SetConnectProgress(0.25f);
            pregame.SetPatchState(DataPatchPhase.Idle);
            ctx.SetScreen(pregame, renderWorld: false);

            var dats = ReadDatIterations();
            var clientPhysics = DatManager.PortalDat != null && DatManager.CellDat != null
                ? ClientPhysics.FromDatabases(options.DatsFolder, DatManager.PortalDat, DatManager.CellDat)
                : null;
            var (localAddress, localPort) = ResolveNetworkBinding(preferences);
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
                        ClientVersion = options.ClientVersion,
                        LocalAddress = localAddress,
                        LocalPort = localPort
                    },
                    Dats = dats,
                    LoginCompleteDelay = TimeSpan.FromSeconds(1.5),
                    ManualLoginCompleteNotification = true
                },
                ObjectTracking = ObjectTracking.All,
                Physics = clientPhysics,
                ManualPhysicsTick = clientPhysics != null
            };

            if (options.Verbose)
                Console.WriteLine($"Connecting to {options.Host}:{options.Port} as '{options.Account}' (version={options.ClientVersion}, dats=P:{dats.Portal}/C:{dats.Cell}/L:{dats.Language})...");

            client = new GameClient(clientOptions);
            // Retail CmdInterp.c:1450,1460 emits AutoRun ON/OFF on channel 0x1A (top-center transient notice).
            client.Motion.AutoRunChanged += on =>
            {
                autoRunActive = on;
                hud?.AddChatMessage(on ? "AutoRun ON" : "AutoRun OFF", null, (ChatMessageType)ChatManager.TransientNoticeChannel);
            };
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
                    hud?.AddChatMessage(text, null, (ChatMessageType)ChatManager.TransientNoticeChannel);
            };
            phase = Phase.Connecting;
            loginTask = client.LogInAsync(shutdownCts.Token);
        }

        private void DisposeClient()
        {
            hud?.Chat.StopLogging();
            var old = client;
            if (old == null)
                return;

            client = null;
            _ = old.DisposeAsync().AsTask().ContinueWith(_ => { }, TaskContinuationOptions.OnlyOnFaulted);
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

        private void UpdateConnecting(double dt, GameWindowContext ctx)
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

            var autoEnter = !string.IsNullOrEmpty(options.CharacterName) || options.CharacterIndex.HasValue;
            var wantIntro = !autoEnter && (options.ShowIntro || !(preferences?.SkipIntro ?? true));
            if (wantIntro)
            {
                var intro = new PregameController(PregameScreenMode.Intro, loadRetailLayouts: true, mediaDirectory: options.DatsFolder);
                if (intro.RetailLayoutsLoaded && !intro.IntroDone)
                {
                    pendingIntroCharacterList = task.Result;
                    phase = Phase.Intro;
                    intro.ExitRequested = ctx.Close;
                    intro.IntroCompleted = () =>
                    {
                        if (pendingIntroCharacterList is GameMessageCharacterList list)
                        {
                            pendingIntroCharacterList = null;
                            EnterCharacterSelect(ctx, list, allowAutoEnter: false);
                        }
                    };
                    pregame = intro;
                    ctx.SetScreen(pregame, renderWorld: false);
                    return;
                }
            }

            EnterCharacterSelect(ctx, task.Result, allowAutoEnter: true);
        }

        private void EnterCharacterSelect(GameWindowContext ctx, GameMessageCharacterList list, bool allowAutoEnter = false)
        {
            phase = Phase.CharacterSelect;
            var worldName = client.Session.Server?.Name;
            if (string.IsNullOrWhiteSpace(worldName))
                worldName = "Dereth";

            pregame = new PregameController(PregameScreenMode.CharacterSelect, loadRetailLayouts: true)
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
            var modChars = new List<ModPregameCharacterSnapshot>(list.Characters.Count);
            for (var i = 0; i < list.Characters.Count; i++)
            {
                var c = list.Characters[i];
                slots.Add(new CharacterSlotInfo(c.Id, c.Name, i, c.SecondsGreyedOut));
                modChars.Add(new ModPregameCharacterSnapshot(c.Id, c.Name ?? string.Empty, c.SecondsGreyedOut));
            }
            ModRuntimeBridge.SetServerName(worldName);
            ModRuntimeBridge.SetPregameCharacters(modChars);
            pregame.SetCharacters(slots, (int)Math.Max(1, list.SlotCount));
            if (lastSelectedCharacterId != 0)
                pregame.SelectCharacterById(lastSelectedCharacterId);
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

        private void UpdateCharacterSelect(double dt, GameWindowContext ctx)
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

        private void BeginCharacterCreate(GameWindowContext ctx)
        {
            if (ctx == null || phase != Phase.CharacterSelect || client == null)
                return;

            var model = CharGenModel.FromDats();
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

        private void UpdateCharacterCreate(GameWindowContext ctx)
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
                lastSelectedCharacterId = created.Id;
                EnterCharacterSelect(ctx, updated, allowAutoEnter: false);
                pregame?.SelectCharacterById(created.Id);
                if (pregame?.SelectedCharacter is CharacterSlotInfo newSlot && !newSlot.PendingDelete)
                    BeginEnterWorld(ctx, newSlot);
            }
            else
                ShowDisconnected(ctx, "Character created, but character list was unavailable.");
        }

        private void DrainPregameMessages(GameWindowContext ctx)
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
                        // Retail routes 0xF7E0 ServerMessage strictly to in-world chat, not Character Select.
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
                        dddStartTicks = Environment.TickCount64;
                        dddLastDiskCheckTicks = dddStartTicks;
                        dddEndSent = false;
                        dddDiskSpaceFailed = false;
                        datPatchApplier.Reset();
                        var hasBeginDdd = msg.TryRead(out GameMessageDDDBeginDDD beginDdd);
                        dddTotalBytes = hasBeginDdd
                            ? beginDdd.DataExpected
                            : (data.Length >= 8 ? BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(4)) : 0);
                        if (dddTotalBytes > 0 && !HasSufficientDddDiskSpace(dddTotalBytes))
                        {
                            dddDiskSpaceFailed = true;
                            if (pregame != null)
                            {
                                pregame.SetConnectProgress(1f);
                                pregame.SetPatchState(DataPatchPhase.Error, errorDetail: "Insufficient disk space for DAT update.");
                            }
                            break;
                        }
                        if (hasBeginDdd)
                        {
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
                        if (pregame != null)
                        {
                            pregame.SetConnectProgress(1f);
                            pregame.SetPatchState(DataPatchPhase.Patching, 0, dddTotalBytes);
                        }
                        break;

                    case GameMessageOpcode.DDD_DataMessage:
                        if (dddDiskSpaceFailed)
                            break;
                        dddReceivedBytes += Math.Max(0, data.Length - 4);
                        var nowTicks = Environment.TickCount64;
                        var remainingBytes = Math.Max(0L, dddTotalBytes - dddReceivedBytes);
                        if (remainingBytes > 0 && nowTicks - dddLastDiskCheckTicks >= 60_000)
                        {
                            dddLastDiskCheckTicks = nowTicks;
                            if (!HasSufficientDddDiskSpace(remainingBytes))
                            {
                                dddDiskSpaceFailed = true;
                                datPatchApplier.Reset();
                                if (pregame != null)
                                {
                                    pregame.SetConnectProgress(1f);
                                    pregame.SetPatchState(DataPatchPhase.Error, errorDetail: "Insufficient disk space for DAT update.");
                                }
                                break;
                            }
                        }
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
                            var elapsedSec = dddStartTicks > 0 ? Math.Max(0.001, (nowTicks - dddStartTicks) / 1000.0) : 0.0;
                            var rateBps = elapsedSec > 0.0 ? dddReceivedBytes / elapsedSec : 0.0;
                            pregame.SetConnectProgress(1f);
                            pregame.SetPatchState(DataPatchPhase.Progress, dddReceivedBytes, Math.Max(dddTotalBytes, dddReceivedBytes), bytesPerSecond: rateBps);
                        }
                        break;

                    case GameMessageOpcode.DDD_EndDDD:
                        if (dddDiskSpaceFailed)
                            break;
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
                        {
                            var errDetail = msg.TryRead(out GameMessageDDDErrorMessage dddErr)
                                ? $"Resource 0x{dddErr.ResourceType:X} ID 0x{dddErr.DataId:X8} (error 0x{dddErr.Error:X})"
                                : null;
                            pregame.SetPatchState(DataPatchPhase.Error, errorDetail: errDetail);
                        }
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
            var isPk = client.Character.GetInt(PropertyInt.PlayerKillerStatus) == (int)PlayerKillerStatus.PK;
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
                    bridge.Sync(allObjects, client.Motion.IsAvailable ? physicsSnapshots : null, interpAlpha);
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
                ShowDisconnected(ctx, FormatLoginRejection("Logoff failed", task.Exception));
                return;
            }

            EnterCharacterSelect(ctx, task.Result, allowAutoEnter: false);
        }

        private void TeardownWorldState(GameWindowContext ctx)
        {
            SaveCurrentPreferences();
            client?.Motion.HandleLogOff();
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
            lastQueriedManaTargetId = 0;
            openGroundContainerId = 0;
            activeGroundContainerId = 0;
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
            lastSentAttackPower = 0.5f;
            queuedAttack = null;
            lastSyncedCombatMode = CombatMode.NonCombat;
            while (pendingFeedback.TryDequeue(out _))
                ;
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
            lastTransportDatagramsReceived = 0;
            lastAttackTargetId = 0;
            lastAttackActivityTime = -100.0;
            attackCancelTime = -1.0;
            lastSkyDayGroup = -1;
            lastSkyPhase = -1f;
            lastPersistentAtDay = false;
            lastWeatherEnabled = true;
            lastDistanceFogDisabled = false;
            teleportOccurredPending = false;
            wasSessionTeleporting = false;
            localDayOverride = null;
            if (hud != null)
            {
                ModRuntimeBridge.NotifyLogoff();
                ModRuntimeBridge.BindSession(null, null, null, null, null, null);
                SaveCurrentPreferences();
                if (hud.Journal.Dirty)
                    hud.Journal.SaveToFile();
            }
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

        private void BeginEnterWorld(GameWindowContext ctx, CharacterSlotInfo slot)
        {
            if (phase != Phase.CharacterSelect || client == null)
                return;

            phase = Phase.EnteringWorld;
            lastSelectedCharacterId = slot.CharacterId;
            playerBodyInitialized = false;
            physicsSnapshots.Clear();
            ResetHostInputTracking();
            attachedPlayerVisual = null;
            selectedTargetId = 0;
            previousSelectedTargetId = 0;
            lastQueriedHealthTargetId = 0;
            lastQueriedManaTargetId = 0;
            openGroundContainerId = 0;
            activeGroundContainerId = 0;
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
            lastSentAttackPower = 0.5f;
            queuedAttack = null;
            lastSyncedCombatMode = CombatMode.NonCombat;
            while (pendingFeedback.TryDequeue(out _))
                ;
            openedCorpses.Clear();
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
            lastTransportDatagramsReceived = 0;
            lastAttackTargetId = 0;
            lastAttackActivityTime = -100.0;
            attackCancelTime = -1.0;
            lastSkyDayGroup = -1;
            lastSkyPhase = -1f;
            lastPersistentAtDay = false;
            lastWeatherEnabled = true;
            lastDistanceFogDisabled = false;
            teleportOccurredPending = false;
            wasSessionTeleporting = false;
            localDayOverride = null;

            enteringCharacterName = slot.Name;
            enterSwitchedToPortal = false;
            if (hud != null)
            {
                SaveCurrentPreferences();
                if (hud.Journal.Dirty)
                    hud.Journal.SaveToFile();
            }
            hud = null;
            pendingCombatMode = null;
            heldAttackHeight = null;
            vitaeInitialized = false;
            ownedComponentWcids.Clear();
            teleportAnim.Reset();
            latestAnnouncement = string.Empty;
            entryPortalCompleted = false;
            logoffFadeStarted = false;
            logoffFadeStartAt = 0.0;
            portalWorldWaitSeconds = 0.0;
            maxPortalWorldWaitSeconds = 0.0;
            earlyStreamStarted = false;
            earlySkySynced = false;
            portalFrameTimesMs.Clear();
            pregame?.ShowWait(PregameController.GetRetailString(PregameController.StrEnteringWorld, "Entering World"));

            if (options.Verbose)
                Console.WriteLine($"Entering world as '{slot.Name}' (0x{slot.CharacterId:X8})...");

            enterTask = client.EnterWorldAsync(slot.CharacterId, shutdownCts.Token);
        }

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
                        hud?.CancelAttackCharge();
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
                client?.Motion.SetDisabled(inPortalSpace);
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

        private void UpdateEnteringWorld(double dt, GameWindowContext ctx)
        {
            if (!enterSwitchedToPortal && client != null && (client.Objects.Player != null || client.Session.IsTeleporting || client.Session.State == ClientSessionState.InWorld))
            {
                enterSwitchedToPortal = true;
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
                        bridge.Sync(allObjects, hasPhysicsWorld ? physicsSnapshots : null, interpAlpha);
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
            ModManager.SetSessionIdentity($"{options.Host}:{options.Port}", options.Account, charName);
            ModRuntimeBridge.BindSession(
                client,
                hud,
                client?.Session.Server?.Name,
                text => hud?.ChatSubmitted?.Invoke(text),
                id => SelectTarget(id, client != null && client.Objects.TryGet(id, out var ko) ? ko : null),
                enabled => client?.Motion.Start(enabled ? MotionCommand.AutoRun : MotionCommand.Ready));
            ModRuntimeBridge.NotifyLoginComplete();

            hud.Journal.LoadFromFile(BuildJournalFilePath(charName));
            if (preferences != null)
            {
                hud.Options.LoadPreferences(preferences);
                hud.Keyboard.LoadFromPreferences(preferences);
                ctx.ApplyPreferences(preferences);
                client.Motion.SetUseMouseTurning(preferences.TurnWithTheMouse);
            }
            TryLoadCharacterScreenLayout(ctx);

            DrainInboundMessages(ctx);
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

            if (pendingCombatMode is CombatMode queuedMode && IsPlayerInReadyPosition(considerAttackingReady: false))
            {
                pendingCombatMode = null;
                ApplyCombatModeChange(queuedMode);
            }

            if (heldAttackHeight is AttackHeight heldHeight
                && !client.Combat.IsAttackInProgress
                && !hud.IsChargingAttack
                && (client.Combat.Mode == CombatMode.Melee || client.Combat.Mode == CombatMode.Missile)
                && IsPlayerInReadyPosition())
                hud.BeginAttackCharge(heldHeight);

            if (hud.IsChargingAttack && !IsPlayerInReadyPosition())
            {
                queuedAttack = null;
                attackCancelTime = inWorldSeconds;
                client.Combat.CancelAttack();
                hud.CancelAttackCharge();
            }

            if (client.Combat.IsAttackInProgress)
            {
                var attackStuck = client.Combat.Mode == CombatMode.NonCombat
                    || (attackCancelTime >= 0.0 && inWorldSeconds - attackCancelTime >= 1.5)
                    || (lastAttackTargetId != 0 && !IsValidCombatTarget(lastAttackTargetId) && inWorldSeconds - lastAttackActivityTime >= 1.5)
                    || inWorldSeconds - lastAttackActivityTime >= 6.0;
                if (attackStuck)
                {
                    queuedAttack = null;
                    attackCancelTime = -1.0;
                    lastAttackTargetId = 0;
                    client.Combat.AbandonAttack();
                    hud.CancelAttackCharge();
                }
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

        private bool HasSufficientDddDiskSpace(long requiredBytes)
        {
            if (requiredBytes <= 0)
                return true;
            try
            {
                var targetDir = !string.IsNullOrWhiteSpace(options.DatsFolder) ? options.DatsFolder : AppContext.BaseDirectory;
                var root = Path.GetPathRoot(Path.GetFullPath(targetDir));
                if (string.IsNullOrEmpty(root))
                    return true;
                var drive = new DriveInfo(root);
                return !drive.IsReady || drive.AvailableFreeSpace >= requiredBytes;
            }
            catch
            {
                return true;
            }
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

        private void ShowDisconnected(GameWindowContext ctx, string message)
        {
            TeardownWorldState(ctx);
            DisposeClient();
            ctx.SetCharacterPreview(default);
            charGen = null;
            loginTask = null;
            pendingIntroCharacterList = null;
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

            pregame = new PregameController(PregameScreenMode.Disconnected, loadRetailLayouts: true)
            {
                StatusMessage = string.IsNullOrWhiteSpace(message)
                    ? PregameController.GetRetailString(PregameController.StrConnectionLost, "The connection to the server has been lost!")
                    : message,
                ConnectProgress = 0f,
                PatchProgress = 0f,
                ExitRequested = ctx.Close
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

        /// <summary>
        /// Resolves retail [Net] preferences (BindInterface, ComputeUniquePort, UserSpecifiedPort) into socket bind parameters.
        /// retail: Client.c:1679-1697, ClientNet.c:3470-3494
        /// </summary>
        public static (IPAddress Address, int Port) ResolveNetworkBinding(ClientPreferencesStore prefs, IEnumerable<IPAddress> availableAddresses = null)
        {
            if (prefs == null)
                return (null, 0);

            var needAddresses = !string.IsNullOrWhiteSpace(prefs.BindInterface) || prefs.ComputeUniquePort;
            var addresses = needAddresses ? (availableAddresses ?? LocalInterface.GetAddresses()) : null;

            IPAddress localAddress = null;
            if (!string.IsNullOrWhiteSpace(prefs.BindInterface))
                localAddress = LocalInterface.Find(prefs.BindInterface, addresses);

            if (prefs.ComputeUniquePort)
            {
                var seedIp = localAddress
                    ?? addresses.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a))
                    ?? IPAddress.Loopback;
                return (localAddress, ComputeRetailUniquePort(seedIp));
            }

            return (localAddress, prefs.UserSpecifiedPort);
        }

        public static int ComputeRetailUniquePort(IPAddress ipv4)
        {
            Span<byte> bytes = stackalloc byte[4];
            if (ipv4 == null || ipv4.AddressFamily != AddressFamily.InterNetwork || !ipv4.TryWriteBytes(bytes, out _))
                return 0;

            // Retail ClientNet::InitAddresses (ClientNet.c:3472-3486): host-order IPv4 % 0xFA07, adding +256 before each candidate check until >= 0x400.
            var ipHostOrder = BinaryPrimitives.ReadUInt32BigEndian(bytes);
            var start = (ushort)(ipHostOrder % 0xFA07u);
            var port = start;
            do
            {
                port = unchecked((ushort)(port + 256));
                if (port >= 0x400)
                    return port;
            }
            while (port != start);

            return 0;
        }

        private static string FormatTaskError(string prefix, AggregateException ex)
        {
            var inner = ex?.Flatten().InnerExceptions.FirstOrDefault() ?? (Exception)ex;
            return inner != null ? $"{prefix}: {inner.Message}" : prefix;
        }
    }
}
