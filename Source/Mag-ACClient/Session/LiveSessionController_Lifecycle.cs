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
    // The session around the world: login, character selection and creation, entering and leaving, and what is reset in between.
    public sealed partial class LiveSessionController
    {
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
            ResetDataPatch();
            lastLoginProgressSeconds = ctx.ElapsedSeconds;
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
            clientPhysics = DatManager.PortalDat != null && DatManager.CellDat != null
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
            // The motion events also come from the receiving thread, so their notices are queued for the UI thread.
            client.Motion.AutoRunChanged += on =>
            {
                autoRunActive = on;
                EnqueueFeedback(on ? "AutoRun ON" : "AutoRun OFF", isError: false);
            };
            client.Combat.AttackTarget = GetAttackTarget;
            client.Combat.Refused += text => EnqueueFeedback(text);
            client.Inventory.Moving += text => EnqueueFeedback(text, isError: false);
            client.Inventory.Merging += OnStackMerging;
            client.Motion.MovementRefused += err =>
            {
                var text = err switch
                {
                    WeenieError.YouAreTooTiredToDoThat => "You are too tired to move!",
                    WeenieError.YouCantJumpWhileInTheAir => "You can't jump while in the air",
                    WeenieError.YouCantJumpFromThisPosition => "You can't jump from this position",
                    WeenieError.CantJumpLoadedDown => "You're too loaded down to jump",
                    WeenieError.CantCrouchInCombat => "You can't crouch while in combat mode",
                    WeenieError.CantSitInCombat => "You can't sit down while in combat mode",
                    WeenieError.CantLieDownInCombat => "You can't lie down while in combat mode",
                    WeenieError.CantChatEmoteInCombat => "You can't use chat emotes in combat mode",
                    WeenieError.CantChatEmoteNotStanding => "You can't use chat emotes from this position",
                    _ => null
                };
                EnqueueFeedback(text, isError: false);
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

        private void UpdateConnecting(double dt, GameWindowContext ctx)
        {
            pregame?.Update(dt);
            DrainPregameMessages(ctx);
            if (phase != Phase.Connecting || loginTask == null)
                return;

            // retail: the data patch holds the login until it is in, so that no character enters the world halfway through it.
            if (!loginTask.IsCompleted || loginTask.IsCompletedSuccessfully && !IsDataCheckDone(ctx))
            {
                if (loginTask.IsCompleted && client.Session.State == ClientSessionState.Closed)
                {
                    ShowDisconnected(ctx, PregameController.GetRetailString(PregameController.StrConnectionLost, "The connection to the server has been lost!"));
                    return;
                }

                if (ctx.ElapsedSeconds - lastLoginProgressSeconds > LoginTimeoutSeconds)
                {
                    ShowDisconnected(ctx, "The server did not answer the login.");
                    return;
                }

                if (pregame != null && !dataPatchStarted)
                {
                    if (client.Session.State == ClientSessionState.LoggingIn && pregame.ConnectProgress < 0.75f)
                        pregame.SetConnectProgress(0.6f);
                    else if (client.Session.State == ClientSessionState.CharacterSelect)
                        pregame.SetConnectProgress(1f);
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

        private void ReadPregameMessages(GameWindowContext ctx)
        {
            while (client != null && client.Messages.TryRead(out var msg))
            {
                drainedOpcode = msg.Opcode;
                lastLoginProgressSeconds = ctx.ElapsedSeconds;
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
                        pregame?.SetConnectProgress(1f);
                        pregame?.SetPatchState(DataPatchPhase.LookingForData);
                        break;

                    case GameMessageOpcode.DDD_BeginDDD:
                        BeginDataPatch(ctx, msg);
                        break;

                    case GameMessageOpcode.DDD_DataMessage:
                        StageDataPatchRecord(ctx, msg);
                        break;

                    case GameMessageOpcode.DDD_EndDDD:
                        EndDataPatch(ctx);
                        break;

                    case GameMessageOpcode.DDD_ErrorMessage:
                        FailDataPatch(ctx, msg.TryRead(out GameMessageDDDErrorMessage dddErr)
                            ? $"Resource 0x{dddErr.ResourceType:X} ID 0x{dddErr.DataId:X8} (error 0x{dddErr.Error:X})"
                            : "the server reported an error");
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
            client?.Motion.HandleLogOff();
            ctx.SetPortalTransition(false, null, 0f);
            ctx.ResetWorld();
            bridge.Clear();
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
                SaveCurrentPreferences();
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
            if (portalHumVoiceHandle >= 0)
            {
                ctx?.StopAudioVoice(portalHumVoiceHandle);
                portalHumVoiceHandle = -1;
            }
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
            ResetDataPatch();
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
