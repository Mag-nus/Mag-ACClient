using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;

using ACE.DatLoader;
using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Client;
using ACE.Networking.Client.Messages;
using ACE.Networking.Common.GameAction;
using ACE.Networking.Common.GameEvent;
using ACE.Networking.Common.GameMessages;

using Mag_ACClient.Assets;
using Mag_ACClient.Audio;
using Mag_ACClient.Core;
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
        public ClientFeatureFlags Features { get; init; } = ClientFeatureFlags.CreateRetail();
        public double? ScreenshotAfterSeconds { get; init; }
        public string ScreenshotAfterPath { get; init; }
        public bool ExitAfterScreenshot { get; init; }
        public bool Verbose { get; init; }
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

        private enum Phase
        {
            Connecting,
            CharacterSelect,
            EnteringWorld,
            InWorld,
            Disconnected
        }

        private readonly LiveSessionOptions options;
        private readonly CancellationTokenSource shutdownCts = new CancellationTokenSource();
        private readonly KnownObjectBridge bridge = new KnownObjectBridge();
        private readonly PhysicsBody playerBody = new PhysicsBody();

        private GameClient client;
        private Phase phase = Phase.Connecting;
        private PregameController pregame;
        private HudController hud;

        private Task<CharacterList> loginTask;
        private Task enterTask;
        private Task<CharacterList> deleteTask;
        private Task<Appraisal> appraisalTask;
        private uint appraisalTargetId;

        private bool playerBodyInitialized;
        private ushort lastPlayerTeleportSeq;
        private ushort lastPlayerForceSeq;
        private AnimatedObject attachedPlayerVisual;
        private uint selectedTargetId;
        private uint lastQueriedHealthTargetId;
        private TerrainViewerContext currentContext;
        private long lastCharacterVersion = -1;
        private MotionStance lastPushedStance = MotionStance.NonCombat;
        private int lastPushedStamina = -1;
        private double lastInventorySyncTime = -10.0;
        private double inWorldSeconds;
        private bool screenshotRequested;
        private bool closeAfterScreenshotFrame;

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
            viewerOptions.OnMovementSync = OnMovementSync;
            viewerOptions.OnWorldClick = OnWorldClick;
            viewerOptions.OnExamineSelected = () => RequestExamine(selectedTargetId);
            viewerOptions.OnUseSelected = () => RequestUse(selectedTargetId);
        }

        private void OnLoad(TerrainViewerContext ctx)
        {
            currentContext = ctx;
            pregame = new PregameController(PregameScreenMode.Login, loadRetailLayouts: true, flags: options.Features)
            {
                WorldName = options.Features.ClientVersionString == "c119" ? "CustomDM" : "Dereth",
                StatusMessage = $"Connecting to {options.Host}:{options.Port}...",
                ConnectProgress = 0.35f,
                PatchProgress = 0f,
                ExitRequested = ctx.Close
            };
            ctx.SetScreen(pregame, renderWorld: false);

            var dats = ReadDatIterations();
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
                ObjectTracking = ObjectTracking.All
            };

            if (options.Verbose)
                Console.WriteLine($"Connecting to {options.Host}:{options.Port} as '{options.Account}' (version={options.Features.ClientVersionString}, dats=P:{dats.Portal}/C:{dats.Cell}/L:{dats.Language})...");

            client = new GameClient(clientOptions);
            phase = Phase.Connecting;
            loginTask = client.LogInAsync(shutdownCts.Token);
        }

        private void OnUpdate(double dt, TerrainViewerContext ctx)
        {
            if (closeAfterScreenshotFrame)
            {
                closeAfterScreenshotFrame = false;
                ctx.Close();
                return;
            }

            switch (phase)
            {
                case Phase.Connecting:
                    UpdateConnecting(ctx);
                    break;
                case Phase.CharacterSelect:
                    UpdateCharacterSelect(ctx);
                    break;
                case Phase.EnteringWorld:
                    UpdateEnteringWorld(ctx);
                    break;
                case Phase.InWorld:
                    UpdateInWorld(dt, ctx);
                    break;
            }
        }

        private void UpdateConnecting(TerrainViewerContext ctx)
        {
            if (loginTask == null)
                return;

            if (!loginTask.IsCompleted)
            {
                if (pregame != null)
                    pregame.ConnectProgress = MathF.Min(0.95f, pregame.ConnectProgress + 0.01f);
                return;
            }

            var task = loginTask;
            loginTask = null;
            if (task.IsFaulted || task.IsCanceled)
            {
                ShowDisconnected(ctx, FormatTaskError("Login failed", task.Exception));
                return;
            }

            EnterCharacterSelect(ctx, task.Result);
        }

        private void EnterCharacterSelect(TerrainViewerContext ctx, CharacterList list)
        {
            phase = Phase.CharacterSelect;
            var worldName = client.Session.Server?.Name;
            if (string.IsNullOrWhiteSpace(worldName))
                worldName = options.Features.ClientVersionString == "c119" ? "CustomDM" : "Dereth";

            pregame = new PregameController(PregameScreenMode.CharacterSelect, loadRetailLayouts: true, flags: options.Features)
            {
                WorldName = worldName,
                ExitRequested = ctx.Close,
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

            var autoSlot = PickAutoCharacter(pregame.SortedCharacters, options.CharacterName, options.CharacterIndex);
            if (autoSlot is CharacterSlotInfo chosen)
                BeginEnterWorld(ctx, chosen);
        }

        private void UpdateCharacterSelect(TerrainViewerContext ctx)
        {
            if (deleteTask != null && deleteTask.IsCompleted)
            {
                var task = deleteTask;
                deleteTask = null;
                if (!task.IsFaulted && !task.IsCanceled)
                    EnterCharacterSelect(ctx, task.Result);
            }

            if (client != null && pregame != null)
                while (client.Messages.TryRead(out var msg))
                    if (msg.Opcode == (uint)GameMessageOpcode.CharacterRestoreResponse && msg.Data.Length >= 12)
                    {
                        var status = BinaryPrimitives.ReadUInt32LittleEndian(msg.Data.Span.Slice(4));
                        var charId = BinaryPrimitives.ReadUInt32LittleEndian(msg.Data.Span.Slice(8));
                        if (status == 1)
                            pregame.MarkCharacterRestored(charId);
                    }
        }

        private void BeginRestoreCharacter(CharacterSlotInfo slot)
        {
            if (client == null || client.Session.State != ClientSessionState.CharacterSelect)
                return;

            Span<byte> buf = stackalloc byte[8];
            BinaryPrimitives.WriteUInt32LittleEndian(buf, (uint)GameMessageOpcode.CharacterRestore);
            BinaryPrimitives.WriteUInt32LittleEndian(buf.Slice(4), slot.CharacterId);
            client.Session.Connection.Send(buf, ACE.Networking.Common.GameMessageGroup.LoginQueue);
        }

        private void BeginDeleteCharacter(CharacterSlotInfo slot)
        {
            if (deleteTask != null || client == null)
                return;

            deleteTask = client.DeleteCharacterAsync(slot.CharacterId, shutdownCts.Token);
        }

        private void BeginEnterWorld(TerrainViewerContext ctx, CharacterSlotInfo slot)
        {
            if (phase != Phase.CharacterSelect || client == null)
                return;

            phase = Phase.EnteringWorld;
            playerBodyInitialized = false;
            attachedPlayerVisual = null;
            selectedTargetId = 0;
            lastCharacterVersion = -1;

            pregame = new PregameController(PregameScreenMode.Login, loadRetailLayouts: true, flags: options.Features)
            {
                WorldName = client.Session.Server?.Name ?? "Dereth",
                StatusMessage = $"Entering Dereth as {slot.Name}...",
                ConnectProgress = 1f,
                PatchProgress = 1f,
                ExitRequested = ctx.Close
            };
            ctx.SetScreen(pregame, renderWorld: false);

            if (options.Verbose)
                Console.WriteLine($"Entering world as '{slot.Name}' (0x{slot.CharacterId:X8})...");

            enterTask = client.EnterWorldAsync(slot.CharacterId, shutdownCts.Token);
        }

        private void UpdateEnteringWorld(TerrainViewerContext ctx)
        {
            if (enterTask == null || !enterTask.IsCompleted)
                return;

            var task = enterTask;
            enterTask = null;
            if (task.IsFaulted || task.IsCanceled)
            {
                ShowDisconnected(ctx, FormatTaskError("Enter world failed", task.Exception));
                return;
            }

            phase = Phase.InWorld;
            inWorldSeconds = 0.0;
            screenshotRequested = false;

            hud = new HudController(loadRetailLayouts: true, flags: options.Features)
            {
                CharacterName = client.Character.GetString(PropertyString.Name) ?? client.Objects.Player?.Name ?? "Character",
                ChatSubmitted = line =>
                {
                    if (client != null && client.Session.State == ClientSessionState.InWorld)
                        client.Chat.Submit(line);
                },
                ExamineTargetRequested = () => RequestExamine(selectedTargetId),
                InventoryItemClicked = item =>
                {
                    selectedTargetId = item.ObjectId;
                    hud.TargetName = item.Name;
                    hud.TargetHealthFraction = 1f;
                    RequestExamine(item.ObjectId);
                }
            };

            ctx.SetScreen(hud, renderWorld: true, activeHud: hud);
            ctx.UpdateSky(0, 0.5f);

            var (ownPos, _, ownTeleportSeq, ownForceSeq) = client.Session.GetOwnPositionState();
            if (ownPos.IsInWorld)
                SnapPlayerBody(ctx, ownPos, ownTeleportSeq, ownForceSeq);
            else if (client.Objects.Player is KnownObject player && player.Position.IsInWorld)
                SnapPlayerBody(ctx, player.Position, player.TeleportSequence, ownForceSeq);

            if (options.Verbose)
                Console.WriteLine($"Entered world as '{hud.CharacterName}' at cell 0x{playerBody.CellId:X8}.");
        }

        private void UpdateInWorld(double dt, TerrainViewerContext ctx)
        {
            if (client == null || hud == null)
                return;

            if (client.Session.State != ClientSessionState.InWorld && client.Session.State != ClientSessionState.EnteringWorld)
            {
                ShowDisconnected(ctx, "Disconnected from server.");
                return;
            }

            inWorldSeconds += dt;
            DrainInboundMessages(ctx);
            PollAppraisalResult();

            var allObjects = client.Objects.ToArray();
            var player = client.Objects.Player;
            var (ownPos, forcedPos, ownTeleportSeq, ownForceSeq) = client.Session.GetOwnPositionState();
            if (ownPos.IsInWorld)
            {
                if (!playerBodyInitialized || ownTeleportSeq != lastPlayerTeleportSeq)
                    SnapPlayerBody(ctx, ownPos, ownTeleportSeq, ownForceSeq);
                else if (ownForceSeq != lastPlayerForceSeq && forcedPos.IsInWorld)
                    ApplyForcedPlayerPosition(ctx, forcedPos, ownForceSeq);
            }
            else if (player != null && player.Position.IsInWorld)
            {
                if (!playerBodyInitialized || player.TeleportSequence != lastPlayerTeleportSeq)
                    SnapPlayerBody(ctx, player.Position, player.TeleportSequence, lastPlayerForceSeq);
            }

            if (selectedTargetId != 0 && !client.Objects.TryGet(selectedTargetId, out _))
                ClearSelection();

            bridge.Sync(allObjects);
            bridge.UpdateInterpolators(dt, client.Objects.PlayerId);

            if (playerBodyInitialized && bridge.TryGetVisual(client.Objects.PlayerId, out var playerVisual) && !ReferenceEquals(playerVisual, attachedPlayerVisual))
            {
                attachedPlayerVisual = playerVisual;
                ctx.SetPlayer(playerBody, playerVisual);
            }

            ctx.SyncAnimatedObjects(bridge.RootObjects);
            SyncHudState(ctx, allObjects, player, ctx.ElapsedSeconds);

            if (!screenshotRequested && options.ScreenshotAfterSeconds is double waitSec && !string.IsNullOrEmpty(options.ScreenshotAfterPath) && inWorldSeconds >= waitSec)
            {
                screenshotRequested = true;
                ctx.RequestScreenshot(options.ScreenshotAfterPath);
                if (options.ExitAfterScreenshot)
                    closeAfterScreenshotFrame = true;
            }
        }

        private void SnapPlayerBody(TerrainViewerContext ctx, WorldPosition pos, ushort teleportSeq, ushort forceSeq)
        {
            playerBodyInitialized = true;
            lastPlayerTeleportSeq = teleportSeq;
            lastPlayerForceSeq = forceSeq;
            playerBody.Teleport(pos.Cell, pos.Origin, pos.Orientation, grounded: true);
            ctx.StreamWorldAround(playerBody.CellId, playerBody.WorldOrigin);
            bridge.TryGetVisual(client.Objects.PlayerId, out var visual);
            attachedPlayerVisual = visual;
            ctx.SetPlayer(playerBody, visual);
            ctx.ResetPlayerMovementAndCamera(playerBody);
        }

        private void ApplyForcedPlayerPosition(TerrainViewerContext ctx, WorldPosition pos, ushort forceSeq)
        {
            var prevWorld = playerBody.WorldOrigin;
            var wasIndoor = DatWorldCollision.IsIndoor(playerBody.CellId);
            lastPlayerForceSeq = forceSeq;
            playerBody.ApplyForcedPosition(pos.Cell, pos.Origin);
            ctx.SyncPlayerPosition(playerBody);
            ctx.StreamWorldAround(playerBody.CellId, playerBody.WorldOrigin);
            ctx.ReseedCameraIfFar(playerBody, prevWorld, wasIndoor || DatWorldCollision.IsIndoor(pos.Cell));
        }

        private void DrainInboundMessages(TerrainViewerContext ctx)
        {
            while (client.Messages.TryRead(out var msg))
            {
                if (ChatMessage.TryRead(msg, out var chat))
                {
                    var (line, color) = FormatChatMessage(chat);
                    if (!string.IsNullOrEmpty(line))
                        hud.AddChatMessage(line, color);
                    continue;
                }

                var data = msg.Data.Span;
                switch ((GameMessageOpcode)msg.Opcode)
                {
                    case GameMessageOpcode.Sound:
                        if (data.Length >= 16)
                        {
                            var objId = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(4));
                            var soundType = (Sound)BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(8));
                            HandleSoundMessage(ctx, objId, soundType);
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

                    case GameMessageOpcode.GameEvent:
                        if (data.Length >= 16)
                        {
                            var eventType = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(12));
                            if (eventType == (uint)GameEventType.UpdateHealth && HealthUpdate.TryParse(data, out var hp))
                            {
                                if (hp.ObjectId == selectedTargetId)
                                    hud.TargetHealthFraction = hp.Health;
                            }
                            else if (eventType == TreasureMapState.GameEventId && data.Length > 16)
                                hud.ApplyTreasureMapEvent(data.Slice(16));
                        }
                        break;
                }
            }
        }

        private void HandleSoundMessage(TerrainViewerContext ctx, uint objectId, Sound soundType)
        {
            uint tableId = AudioTriggerController.EorUiSoundTableId;
            Vector3? pos = null;
            if (client.Objects.TryGet(objectId, out var obj))
            {
                if (obj.Physics?.SoundTableId > 0)
                    tableId = obj.Physics.SoundTableId;
                if (objectId != client.Objects.PlayerId && obj.Position.IsInWorld)
                    pos = KnownObjectBridge.ToWorldOrigin(obj.Position);
            }
            ctx.PlaySoundTable(tableId, soundType, pos);
        }

        private void HandlePlayEffectMessage(TerrainViewerContext ctx, uint objectId, PlayScript scriptType, float mod)
        {
            if (!client.Objects.TryGet(objectId, out var obj) || obj.Physics == null || obj.Physics.PhysicsScriptTableId == 0)
                return;

            var (getOrigin, getRot, indoor) = GetScriptAnchor(objectId, obj);
            ctx.SpawnScriptFromTable(obj.Physics.PhysicsScriptTableId, scriptType, mod, getOrigin, getRot, indoor);
        }

        private void HandlePlayScriptIdMessage(TerrainViewerContext ctx, uint objectId, uint scriptId)
        {
            if (scriptId == 0 || !client.Objects.TryGet(objectId, out var obj))
                return;

            var (getOrigin, getRot, indoor) = GetScriptAnchor(objectId, obj);
            ctx.SpawnScript(scriptId, getOrigin, getRot, indoor);
        }

        private (Func<Vector3> Origin, Func<Quaternion> Orientation, bool Indoor) GetScriptAnchor(uint objectId, KnownObject fallback)
        {
            var fallbackPos = fallback.Position.IsInWorld ? KnownObjectBridge.ToWorldOrigin(fallback.Position) : playerBody.WorldOrigin;
            var fallbackRot = fallback.Position.IsInWorld ? fallback.Position.Orientation : Quaternion.Identity;
            var indoor = fallback.Position.IsInWorld && (fallback.Position.Cell & 0xFFFF) >= 0x0100;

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
                indoor);
        }

        private void SyncHudState(TerrainViewerContext ctx, KnownObject[] allObjects, KnownObject player, double now)
        {
            var vitals = ComputeVitals(client.Character, options.Features.ShowHungerTicks);
            hud.Vitals = vitals;
            hud.CoordinatesText = FormatCoordinates(playerBodyInitialized ? playerBody.WorldOrigin : (player != null && player.Position.IsInWorld ? KnownObjectBridge.ToWorldOrigin(player.Position) : Vector3.Zero));

            var playerOrigin = playerBodyInitialized ? playerBody.WorldOrigin : (player != null && player.Position.IsInWorld ? KnownObjectBridge.ToWorldOrigin(player.Position) : Vector3.Zero);
            var blips = new List<RadarBlip>();
            foreach (var obj in allObjects)
            {
                if (obj.Id == client.Objects.PlayerId || !obj.Position.IsInWorld || obj.Weenie == null)
                    continue;
                if (obj.Weenie.RadarBehavior == RadarBehavior.Undefined || obj.Weenie.RadarBehavior == RadarBehavior.ShowNever)
                    continue;

                var objOrigin = KnownObjectBridge.ToWorldOrigin(obj.Position);
                var dx = objOrigin.X - playerOrigin.X;
                var dy = objOrigin.Y - playerOrigin.Y;
                if (dx * dx + dy * dy > 100f * 100f)
                    continue;

                blips.Add(new RadarBlip(dx, dy, RadarColorToUi(obj.Weenie.RadarColor)));
            }
            hud.SetRadarBlips(blips);

            var charVer = client.Character.Version;
            var stance = player?.Motion?.Stance is MotionStance ms && ms != MotionStance.Invalid ? ms : MotionStance.NonCombat;
            if (charVer != lastCharacterVersion || stance != lastPushedStance || vitals.Stamina != lastPushedStamina)
            {
                lastPushedStance = stance;
                lastPushedStamina = vitals.Stamina;
                PushMovementStats(ctx, vitals.Stamina, stance);
            }

            if (charVer != lastCharacterVersion || now - lastInventorySyncTime >= 0.5)
            {
                lastCharacterVersion = charVer;
                lastInventorySyncTime = now;

                var name = client.Character.GetString(PropertyString.Name) ?? player?.Name;
                if (!string.IsNullOrEmpty(name))
                    hud.CharacterName = name;

                var strength = GetEffectiveAttribute(client.Character, PropertyAttribute.Strength, 100);
                var encumbrance = client.Character.GetInt(PropertyInt.EncumbranceVal) ?? 0;
                var encumberAugs = (uint)Math.Max(0, client.Character.GetInt(PropertyInt.AugmentationIncreasedCarryingCapacity) ?? 0);
                var capacity = MovementRules.GetBurdenCapacity((uint)Math.Max(0, strength), encumberAugs, options.Features.EncumbranceStrengthBonus);
                hud.BurdenPercent = capacity > 0f ? Math.Clamp((int)MathF.Floor(encumbrance * 100f / capacity), 0, 300) : 0;

                SyncInventoryAndSpells();
            }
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

            var invEntries = new List<HudItemEntry>();
            foreach (var item in client.Objects.GetContents(playerId))
                invEntries.Add(ToHudItemEntry(item, item.Id == selectedTargetId));
            hud.SetInventoryItems(invEntries);

            var equippedEntries = new List<HudItemEntry>();
            foreach (var item in client.Objects.GetWielded(playerId))
                equippedEntries.Add(ToHudItemEntry(item, item.Id == selectedTargetId));
            hud.SetEquippedItems(equippedEntries);

            var spellIds = client.Character.GetSpells();
            var spellTable = DatManager.PortalDat?.SpellTable;
            if (spellTable != null && spellIds.Length > 0)
            {
                var spells = new List<SpellbookEntry>(spellIds.Length);
                foreach (var spellId in spellIds)
                {
                    if (spellTable.Spells.TryGetValue(spellId, out var sb))
                    {
                        spells.Add(new SpellbookEntry
                        {
                            SpellId = spellId,
                            Name = sb.Name ?? $"Spell {spellId}",
                            School = sb.School,
                            IconId = sb.Icon,
                            ManaCost = sb.BaseMana
                        });
                    }
                }
                spells.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
                hud.SetSpellbookEntries(spells);
            }
        }

        private void OnMovementSync(MovementSyncEvent sync, PhysicsBody body)
        {
            if (phase != Phase.InWorld || client == null || client.Session.State != ClientSessionState.InWorld)
                return;

            var grounded = body.InContact && body.OnWalkable;
            var wp = new WorldPosition(body.CellId, body.Origin, body.Orientation);
            if (sync.SendJump)
            {
                var jumpWp = new WorldPosition(sync.JumpCellId, sync.JumpOrigin, sync.JumpOrientation);
                client.Session.SendJump(sync.JumpExtent, sync.JumpLocalVelocity, jumpWp);
            }
            if (sync.SendMoveToState)
                client.Session.SendMoveToState(
                    sync.RawHoldKey,
                    sync.Stance,
                    sync.RawForwardCommand,
                    1.0f,
                    sync.RawSidestepCommand,
                    1.0f,
                    sync.RawTurnCommand,
                    sync.RawTurnSpeed,
                    wp,
                    grounded,
                    sync.IsLongJump);
            if (sync.SendPositionReport)
                client.Session.SendAutonomousPosition(wp, grounded);
        }

        private void OnWorldClick(Vector3 rayOrigin, Vector3 rayDir, WorldClickKind kind)
        {
            if (phase != Phase.InWorld || client == null || hud == null)
                return;

            var excludeId = currentContext != null && currentContext.IsFirstPerson ? client.Objects.PlayerId : 0u;
            var pickedId = PickWorldObject(rayOrigin, rayDir, excludeId, bridge.TrackedRootObjects);
            if (pickedId == 0 || !client.Objects.TryGet(pickedId, out var known))
                return;

            SelectTarget(pickedId, known);

            if (kind == WorldClickKind.Use)
                RequestUse(pickedId);
            else if (kind == WorldClickKind.RightExamine)
                RequestExamine(pickedId);
        }

        private void SelectTarget(uint objectId, KnownObject known)
        {
            if (lastQueriedHealthTargetId != 0 && lastQueriedHealthTargetId != objectId)
            {
                client.Session.SendGameAction(GameActionType.QueryHealth, BitConverter.GetBytes(0u));
                lastQueriedHealthTargetId = 0;
            }

            selectedTargetId = objectId;
            hud.TargetName = known.Name ?? $"Object 0x{objectId:X8}";

            var isHealthTarget = objectId == client.Objects.PlayerId
                || (known.Weenie != null && (known.Weenie.Type == ItemType.Creature || known.Weenie.ObjectFlags.HasFlag(ObjectDescriptionFlag.Attackable)));
            if (isHealthTarget)
            {
                if (lastQueriedHealthTargetId != objectId)
                {
                    lastQueriedHealthTargetId = objectId;
                    client.Session.SendGameAction(GameActionType.QueryHealth, BitConverter.GetBytes(objectId));
                }
            }
            else
                hud.TargetHealthFraction = 1f;
        }

        private void ClearSelection()
        {
            if (lastQueriedHealthTargetId != 0 && client != null && client.Session.State == ClientSessionState.InWorld)
                client.Session.SendGameAction(GameActionType.QueryHealth, BitConverter.GetBytes(0u));
            lastQueriedHealthTargetId = 0;
            selectedTargetId = 0;
            if (hud != null)
            {
                hud.TargetName = string.Empty;
                hud.TargetHealthFraction = 0f;
            }
        }

        private void RequestUse(uint objectId)
        {
            if (objectId == 0 || client == null || client.Session.State != ClientSessionState.InWorld)
                return;

            _ = client.ItemUse.UseAsync(objectId, shutdownCts.Token);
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
            hud.CurrentExamine = ToAppraisalData(task.Result, known);
            hud.CurrentExamineIcon = known?.Weenie != null
                ? new ItemIconSpec(known.Weenie.IconId, known.Weenie.IconUnderlayId, known.Weenie.IconOverlayId, known.Weenie.Type, known.Weenie.UiEffects)
                : default;
            hud.ShowExaminePanel = true;
        }

        private void ShowDisconnected(TerrainViewerContext ctx, string message)
        {
            phase = Phase.Disconnected;
            if (options.Verbose)
                Console.WriteLine(message);

            pregame = new PregameController(PregameScreenMode.Disconnected, loadRetailLayouts: true, flags: options.Features)
            {
                StatusMessage = message,
                ConnectProgress = 0f,
                PatchProgress = 0f,
                ExitRequested = ctx.Close
            };
            ctx.SetScreen(pregame, renderWorld: false);
        }

        private void OnClosing()
        {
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

            try
            {
                client.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(3));
            }
            catch
            {
                // Ignore transport teardown errors on exit.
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

            var maxHp = hp.HasValue ? (endurance + 1) / 2 + (int)hp.Value.Initial + (int)hp.Value.Ranks : 100;
            var maxStam = stam.HasValue ? endurance + (int)stam.Value.Initial + (int)stam.Value.Ranks : 100;
            var maxMana = mana.HasValue ? self + (int)mana.Value.Initial + (int)mana.Value.Ranks : 100;

            var curHp = hp.HasValue ? (int)hp.Value.Current : maxHp;
            var curStam = stam.HasValue ? (int)stam.Value.Current : maxStam;
            var curMana = mana.HasValue ? (int)mana.Value.Current : maxMana;

            var hpFood = includeFoodPools ? (float)(character.GetFloat(ExtraHealthRegenPool) ?? 0.0) : 0f;
            var stamFood = includeFoodPools ? (float)(character.GetFloat(ExtraStaminaRegenPool) ?? 0.0) : 0f;
            var manaFood = includeFoodPools ? (float)(character.GetFloat(ExtraManaRegenPool) ?? 0.0) : 0f;

            return new HudVitals(curHp, Math.Max(1, maxHp), curStam, Math.Max(1, maxStam), curMana, Math.Max(1, maxMana), hpFood, stamFood, manaFood);
        }

        private static int GetEffectiveAttribute(CharacterState character, PropertyAttribute attr, int fallback)
        {
            var state = character.GetAttribute(attr);
            if (!state.HasValue)
                return fallback;

            double value = state.Value.Initial + state.Value.Ranks;
            var (mult, add) = SumDueledEnchantments(character.GetEnchantments(), EnchantmentTypeFlags.Attribute, (uint)attr);
            // Retail does not apply Vitae to primary attributes (only skills and vitals).
            return Math.Max(1, RoundHalfUp(value * mult + add));
        }

        public static uint ComputeEffectiveSkill(CharacterState character, Skill skill, uint fallback = 20)
        {
            if (character == null)
                return fallback;

            var state = character.GetSkill(skill);
            if (!state.HasValue)
                return fallback;

            double baseVal = state.Value.Initial + state.Value.Ranks;
            var skillTable = DatManager.PortalDat?.SkillTable;
            if (skillTable != null && skillTable.SkillBaseHash.TryGetValue((uint)skill, out var skillBase) && skillBase.Formula.Z > 0)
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

            var (mult, add) = SumDueledEnchantments(character.GetEnchantments(), EnchantmentTypeFlags.Skill, (uint)skill);
            if (character.Vitae != null && character.Vitae.StatModValue > 0f && character.Vitae.StatModValue < 1f)
                mult *= character.Vitae.StatModValue;

            return (uint)Math.Max(0, RoundHalfUp(baseVal * mult + add));
        }

        private static (double Mult, double Add) SumDueledEnchantments(Enchantment[] enchantments, EnchantmentTypeFlags statFlag, uint statKey)
        {
            var topMult = new Dictionary<SpellCategory, Enchantment>();
            var topAdd = new Dictionary<SpellCategory, Enchantment>();
            foreach (var ench in enchantments)
            {
                if (!ench.StatModType.HasFlag(statFlag))
                    continue;
                if (!ench.StatModType.HasFlag(EnchantmentTypeFlags.MultipleStat) && ench.StatModKey != statKey)
                    continue;

                if (ench.StatModType.HasFlag(EnchantmentTypeFlags.Multiplicative))
                {
                    if (!topMult.TryGetValue(ench.Category, out var prev) || ench.PowerLevel >= prev.PowerLevel)
                        topMult[ench.Category] = ench;
                }
                else if (ench.StatModType.HasFlag(EnchantmentTypeFlags.Additive))
                {
                    if (!topAdd.TryGetValue(ench.Category, out var prev) || ench.PowerLevel >= prev.PowerLevel)
                        topAdd[ench.Category] = ench;
                }
            }

            double mult = 1.0;
            foreach (var e in topMult.Values)
                mult *= e.StatModValue;

            double add = 0.0;
            foreach (var e in topAdd.Values)
                add += e.StatModValue;

            return (mult, add);
        }

        private static int RoundHalfUp(double value) => (int)Math.Floor(value + 0.5);

        public static string FormatCoordinates(Vector3 worldOrigin)
        {
            var ew = worldOrigin.X / 240f - 101.95f;
            var ns = worldOrigin.Y / 240f - 101.95f;
            return string.Create(CultureInfo.InvariantCulture, $"{MathF.Abs(ns):F1}{(ns >= 0f ? 'N' : 'S')}, {MathF.Abs(ew):F1}{(ew >= 0f ? 'E' : 'W')}");
        }

        public static uint PickWorldObject(Vector3 rayOrigin, Vector3 rayDir, uint excludeObjectId, IEnumerable<(uint ObjectId, AnimatedObject Visual)> candidates, float maxDistance = 80f)
        {
            uint bestId = 0;
            var bestT = maxDistance;
            foreach (var (id, vis) in candidates)
            {
                if (id == 0 || id == excludeObjectId || vis == null || vis.NoDraw)
                    continue;

                var scale = vis.Scale > 0.05f ? vis.Scale : 1f;
                var center = vis.WorldOrigin + new Vector3(0f, 0f, 0.9f * scale);
                var radius = 0.85f * scale;
                var t = RaySphereDistance(rayOrigin, rayDir, center, radius);
                if (t >= 0f && t < bestT)
                {
                    bestT = t;
                    bestId = id;
                }
            }
            return bestId;
        }

        public static float RaySphereDistance(Vector3 origin, Vector3 dir, Vector3 center, float radius)
        {
            var oc = origin - center;
            var b = Vector3.Dot(oc, dir);
            var c = Vector3.Dot(oc, oc) - radius * radius;
            var disc = b * b - c;
            if (disc < 0f)
                return -1f;

            var sqrt = MathF.Sqrt(disc);
            var t = -b - sqrt;
            if (t >= 0f)
                return t;

            t = -b + sqrt;
            return t >= 0f ? t : -1f;
        }

        public static AppraisalData ToAppraisalData(Appraisal appraisal, KnownObject known)
        {
            if (appraisal == null)
                return null;

            var ints = appraisal.Ints;
            var bools = appraisal.Bools;
            var strings = appraisal.Strings;
            var weenie = known?.Weenie;

            var data = new AppraisalData
            {
                Name = weenie?.Name ?? strings.GetValueOrDefault(PropertyString.Name) ?? $"Object 0x{appraisal.ObjectId:X8}",
                Value = ints.TryGetValue(PropertyInt.Value, out var val) ? val : (weenie != null && weenie.Value > 0 ? (int)weenie.Value : null),
                Burden = ints.TryGetValue(PropertyInt.EncumbranceVal, out var burden) ? burden : (weenie != null && weenie.Burden > 0 ? weenie.Burden : null),
                ArmorLevel = ints.TryGetValue(PropertyInt.ArmorLevel, out var al) ? al : null,
                IsShield = weenie != null && weenie.ValidLocations.HasFlag(EquipMask.Shield),
                ShieldLevel = ints.TryGetValue(PropertyInt.ArmorLevel, out var sl) && weenie != null && weenie.ValidLocations.HasFlag(EquipMask.Shield) ? sl : null,
                ImbuedEffect = ints.TryGetValue(PropertyInt.ImbuedEffect, out var imbue) ? (ImbuedEffectType)imbue : ImbuedEffectType.Undef,
                ResistanceCleaving = ints.TryGetValue(PropertyInt.ResistanceModifierType, out var rc) ? (DamageType)rc : DamageType.Undef,
                RequiredSkillId = ints.TryGetValue(PropertyInt.WieldSkillType, out var reqSkill) ? reqSkill : null,
                RequiredSkillLevel = ints.TryGetValue(PropertyInt.WieldDifficulty, out var reqLvl) ? reqLvl : null,
                IsCreature = appraisal.Creature.HasValue || (weenie != null && weenie.Type == ItemType.Creature),
                Description = strings.GetValueOrDefault(PropertyString.LongDesc) ?? strings.GetValueOrDefault(PropertyString.ShortDesc),
                ShowUnenchantableLegend = ints.TryGetValue(PropertyInt.ResistMagic, out var resMagic) && resMagic >= 9999
            };

            if (appraisal.Weapon is AppraisedWeapon w)
            {
                data.MaxDamage = (int)w.Damage;
                data.DamageVariance = w.DamageVariance;
                data.DamageType = w.DamageType;
                data.WeaponTime = (int)w.Time;
            }

            if (appraisal.Spells.Count > 0 && DatManager.PortalDat?.SpellTable != null)
            {
                foreach (var rawSpell in appraisal.Spells)
                {
                    var spellId = rawSpell & 0x7FFFFFFFu;
                    if (DatManager.PortalDat.SpellTable.Spells.TryGetValue(spellId, out var sb) && !string.IsNullOrEmpty(sb.Name))
                        data.Spells.Add(sb.Name);
                }
            }

            return data;
        }

        private static HudItemEntry ToHudItemEntry(KnownObject item, bool selected)
        {
            var w = item.Weenie;
            return new HudItemEntry
            {
                ObjectId = item.Id,
                Name = w?.Name ?? $"Item 0x{item.Id:X8}",
                Icon = w != null ? new ItemIconSpec(w.IconId, w.IconUnderlayId, w.IconOverlayId, w.Type, w.UiEffects) : default,
                StackCount = Math.Max(1, (int)item.StackSize),
                Burden = w?.Burden ?? 0,
                Value = (int)item.Value,
                EquipSlot = item.WieldLocation,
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

        private static (string Line, UiColor Color) FormatChatMessage(ChatMessage chat)
        {
            if (chat == null)
                return (null, UiColor.White);

            if (chat.Kind == ChatKind.Error)
            {
                if (chat.Error.ErrorWithText == WeenieErrorWithString.YouHaveEnteredThe_Channel && !string.IsNullOrEmpty(chat.Text))
                    return ($"You have entered the {chat.Text} channel.", new UiColor(160, 220, 255, 255));
                if (chat.Error.ErrorWithText == WeenieErrorWithString.YouHaveLeftThe_Channel && !string.IsNullOrEmpty(chat.Text))
                    return ($"You have left the {chat.Text} channel.", new UiColor(160, 220, 255, 255));
                if (string.IsNullOrEmpty(chat.Text))
                    return (chat.Error.Error != 0 ? chat.Error.Error.ToString() : null, new UiColor(255, 110, 110, 255));
            }

            var color = chat.Type switch
            {
                ChatMessageType.Tell => new UiColor(255, 255, 110, 255),
                ChatMessageType.OutgoingTell => new UiColor(160, 220, 255, 255),
                ChatMessageType.Combat or ChatMessageType.CombatEnemy => new UiColor(255, 130, 110, 255),
                ChatMessageType.CombatSelf => new UiColor(255, 195, 110, 255),
                ChatMessageType.Magic => new UiColor(190, 165, 255, 255),
                ChatMessageType.Emote => new UiColor(175, 215, 240, 255),
                ChatMessageType.WorldBroadcast or ChatMessageType.Broadcast => new UiColor(240, 210, 120, 255),
                _ => chat.Kind == ChatKind.Error ? new UiColor(255, 110, 110, 255) : new UiColor(235, 235, 235, 255)
            };

            var text = chat.Text?.TrimEnd('\r', '\n');
            if (string.IsNullOrEmpty(text))
                return (null, color);

            var formatted = chat.Kind switch
            {
                ChatKind.Speech when !string.IsNullOrEmpty(chat.SenderName) => $"{chat.SenderName} says, \"{text}\"",
                ChatKind.Tell when !string.IsNullOrEmpty(chat.SenderName) => $"{chat.SenderName} tells you, \"{text}\"",
                ChatKind.Emote when !string.IsNullOrEmpty(chat.SenderName) => $"{chat.SenderName} {text}",
                _ => text
            };
            return (formatted, color);
        }

        public static UiColor RadarColorToUi(RadarColor color) => color switch
        {
            RadarColor.Blue => new UiColor(90, 150, 255, 255),
            RadarColor.Gold => new UiColor(255, 171, 0, 255),
            RadarColor.Purple => new UiColor(191, 99, 255, 255),
            RadarColor.Red => new UiColor(255, 70, 70, 255),
            RadarColor.Pink => new UiColor(255, 140, 210, 255),
            RadarColor.Green => new UiColor(80, 210, 80, 255),
            RadarColor.BrightGreen => new UiColor(120, 255, 120, 255),
            RadarColor.Yellow => new UiColor(255, 255, 128, 255),
            RadarColor.Cyan => new UiColor(100, 240, 255, 255),
            _ => UiColor.White
        };

        private static string FormatTaskError(string prefix, AggregateException ex)
        {
            var inner = ex?.Flatten().InnerExceptions.FirstOrDefault() ?? (Exception)ex;
            return inner != null ? $"{prefix}: {inner.Message}" : prefix;
        }
    }
}
