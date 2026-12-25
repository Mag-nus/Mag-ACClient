using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Numerics;

using ACE.Entity.Enum;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameEvents;

using Mag_ACClient.Core;
using Mag_ACClient.Render;
using Mag_ACClient.UI;

namespace Mag_ACClient.Mods
{
    /// <summary>
    /// Fault-guarded runtime bridge between live client systems (<see cref="GameWindowContext"/>, <see cref="GameClient"/>, <see cref="HudController"/>)
    /// and per-mod scoped high-level APIs. Keeps all registrations tracked per <see cref="ModContainer"/> for zero-leak unload.
    /// </summary>
    internal static class ModRuntimeBridge
    {
        private readonly record struct BillboardTextRequest(Vector3 WorldPos, string Text, UiColor Color, bool Outlined);
        private readonly record struct BillboardIconRequest(Vector3 WorldPos, uint TextureId, int Width, int Height, UiColor Tint);

        private sealed class HotkeyEntry
        {
            public ModContainer Owner;
            public string Name;
            public string KeyName;
            public ModKeyModifiers Modifiers;
            public bool AllowInPregame;
            public Action Handler;
        }

        private static readonly object SyncLock = new object();

        private static readonly List<(ModContainer Owner, Action Handler)> LoginCompleteHooks = new List<(ModContainer, Action)>();
        private static readonly List<(ModContainer Owner, Action Handler)> LogoffHooks = new List<(ModContainer, Action)>();
        private static readonly List<(ModContainer Owner, Action<bool> Handler)> PortalModeHooks = new List<(ModContainer, Action<bool>)>();
        private static readonly List<(ModContainer Owner, Action<uint> Handler)> SelectionHooks = new List<(ModContainer, Action<uint>)>();
        private static readonly List<(ModContainer Owner, Action<ModObjectSnapshot> Handler)> ObjectCreatedHooks = new List<(ModContainer, Action<ModObjectSnapshot>)>();
        private static readonly List<(ModContainer Owner, Action<ModObjectSnapshot> Handler)> ObjectChangedHooks = new List<(ModContainer, Action<ModObjectSnapshot>)>();
        private static readonly List<(ModContainer Owner, Action<ModObjectSnapshot> Handler)> ItemMovedHooks = new List<(ModContainer, Action<ModObjectSnapshot>)>();
        private static readonly List<(ModContainer Owner, Action<uint> Handler)> ObjectDeletedHooks = new List<(ModContainer, Action<uint>)>();
        private static readonly List<(ModContainer Owner, Action<ModAppraisalData> Handler)> ObjectIdentifiedHooks = new List<(ModContainer, Action<ModAppraisalData>)>();
        private static readonly List<(ModContainer Owner, Action<uint> Handler)> ContainerOpenedHooks = new List<(ModContainer, Action<uint>)>();
        private static readonly List<(ModContainer Owner, Action<uint> Handler)> ContainerClosedHooks = new List<(ModContainer, Action<uint>)>();
        private static readonly List<(ModContainer Owner, Action<uint> Handler)> VendorOpenedHooks = new List<(ModContainer, Action<uint>)>();
        private static readonly List<(ModContainer Owner, Action<uint> Handler)> VendorClosedHooks = new List<(ModContainer, Action<uint>)>();
        private static readonly List<(ModContainer Owner, Action<uint> Handler)> TradeOpenedHooks = new List<(ModContainer, Action<uint>)>();
        private static readonly List<(ModContainer Owner, Action<uint> Handler)> TradeClosedHooks = new List<(ModContainer, Action<uint>)>();
        private static readonly List<(ModContainer Owner, Action<ModTradeItemAddedEvent> Handler)> TradeItemAddedHooks = new List<(ModContainer, Action<ModTradeItemAddedEvent>)>();
        private static readonly List<(ModContainer Owner, Action<uint> Handler)> TradeAcceptedHooks = new List<(ModContainer, Action<uint>)>();
        private static readonly List<(ModContainer Owner, Action<uint, uint> Handler)> SpellCastHooks = new List<(ModContainer, Action<uint, uint>)>();
        private static readonly List<(ModContainer Owner, Action<ModCombatHitEvent> Handler)> CombatHitHooks = new List<(ModContainer, Action<ModCombatHitEvent>)>();
        private static readonly List<(ModContainer Owner, Action Handler)> AttackDoneHooks = new List<(ModContainer, Action)>();
        private static readonly List<(ModContainer Owner, Action<ModVitalChangeEvent> Handler)> VitalChangedHooks = new List<(ModContainer, Action<ModVitalChangeEvent>)>();
        private static readonly List<(ModContainer Owner, Action<ModExperienceChangeEvent> Handler)> ExperienceChangedHooks = new List<(ModContainer, Action<ModExperienceChangeEvent>)>();
        private static readonly List<(ModContainer Owner, Action<ModFellowshipInfo> Handler)> FellowshipChangedHooks = new List<(ModContainer, Action<ModFellowshipInfo>)>();
        private static readonly List<(ModContainer Owner, Action<string> Handler)> PlayerDeathHooks = new List<(ModContainer, Action<string>)>();
        private static readonly List<(ModContainer Owner, Action<int, int> Handler)> ViewportResizedHooks = new List<(ModContainer, Action<int, int>)>();
        private static readonly List<(ModContainer Owner, Action<ModNetworkMessageEvent> Handler)> InboundMessageHooks = new List<(ModContainer, Action<ModNetworkMessageEvent>)>();
        private static readonly List<(ModContainer Owner, uint EventId, Action<ModNetworkMessageEvent> Handler)> GameEventHooks = new List<(ModContainer, uint, Action<ModNetworkMessageEvent>)>();
        private static readonly List<(ModContainer Owner, Action<ModOutboundActionEvent> Handler)> OutboundActionHooks = new List<(ModContainer, Action<ModOutboundActionEvent>)>();
        private static readonly List<(ModContainer Owner, Action<ModChatMessageEvent> Handler)> ChatReceiveHooks = new List<(ModContainer, Action<ModChatMessageEvent>)>();
        private static readonly List<(ModContainer Owner, Action<ModStatusTextEvent> Handler)> StatusTextHooks = new List<(ModContainer, Action<ModStatusTextEvent>)>();
        private static readonly List<(ModContainer Owner, Action<ModChatCommandEvent> Handler)> CommandSendingHooks = new List<(ModContainer, Action<ModChatCommandEvent>)>();
        private static readonly List<(ModContainer Owner, Action<ModChatLinkEvent> Handler)> ChatLinkHooks = new List<(ModContainer, Action<ModChatLinkEvent>)>();
        private static readonly List<HotkeyEntry> HotkeyEntries = new List<HotkeyEntry>();
        private static readonly List<(ModContainer Owner, Action<IWorldOverlayDraw> Handler)> WorldOverlayHooks = new List<(ModContainer, Action<IWorldOverlayDraw>)>();

        private sealed class PendingTextureUpload
        {
            public ModTextureHandle Handle;
            public int Width;
            public int Height;
            public byte[] Rgba;
        }

        private static readonly List<BillboardTextRequest> PendingBillboardTexts = new List<BillboardTextRequest>();
        private static readonly List<BillboardIconRequest> PendingBillboardIcons = new List<BillboardIconRequest>();
        private static readonly List<(ModContainer Owner, Action<IWorldOverlayDraw> Handler)> WorldOverlaySnapshot = new List<(ModContainer, Action<IWorldOverlayDraw>)>();
        private static readonly List<PendingTextureUpload> PendingTextureUploads = new List<PendingTextureUpload>();
        private static readonly ConcurrentDictionary<uint, ModAppraisalData> AppraisalCache = new ConcurrentDictionary<uint, ModAppraisalData>();
        private static readonly Dictionary<uint, UiFont> SharedFontCache = new Dictionary<uint, UiFont>();
        private static readonly Queue<uint> PendingIdentifyQueue = new Queue<uint>();
        private static readonly HashSet<uint> PendingIdentifySet = new HashSet<uint>();
        private const double IdentifyThrottleSeconds = 0.22;
        private static double lastQueuedIdentifyAt = -10.0;
        private static uint lastVendorId;

        private static GameWindowContext windowContext;
        private static GameClient gameClient;
        private static HudController hudController;
        private static string serverName = string.Empty;
        private static uint openGroundContainerId;
        private static uint lastSelectedId;
        private static int lastViewportW;
        private static int lastViewportH;
        private static bool inPortalSpace;
        private static uint lastHealthCur;
        private static uint lastStaminaCur;
        private static uint lastManaCur;
        private static long lastTotalXp = -1;
        private static long lastUnassignedXp = -1;
        private static GameEventFellowshipFullUpdate? lastFellowship;
        private static Action<string> commandInvoker;
        private static Action<uint> selectObjectAction;
        private static Action<bool> setAutorunAction;
        private static Action logoffAction;
        private static Action<uint> enterWorldAction;
        private static Action<uint> closeContainerAction;
        private static IReadOnlyList<ModPregameCharacterSnapshot> pregameCharacters = Array.Empty<ModPregameCharacterSnapshot>();

        public static GameWindowContext WindowContext => windowContext;
        public static GameClient GameClient => gameClient;
        public static HudController Hud => hudController;
        public static string ServerName => serverName;
        public static uint OpenGroundContainerId => openGroundContainerId;
        public static bool IsInPortalSpace => inPortalSpace;
        public static IReadOnlyList<ModPregameCharacterSnapshot> PregameCharacters => pregameCharacters;
        public static bool HasWorldOverlayHooks
        {
            get
            {
                lock (SyncLock)
                    return WorldOverlayHooks.Count > 0;
            }
        }

        public static void BindWindowContext(GameWindowContext ctx)
        {
            windowContext = ctx;
            if (ctx != null)
                FlushPendingTextureUploads(ctx);
        }

        public static void EnqueueOrUpdatePendingTexture(ModTextureHandle handle, int width, int height, byte[] rgba)
        {
            if (handle == null || handle.IsDisposed || width <= 0 || height <= 0 || rgba == null || rgba.Length < width * height * 4)
                return;

            var copy = new byte[width * height * 4];
            Buffer.BlockCopy(rgba, 0, copy, 0, copy.Length);
            lock (SyncLock)
            {
                for (var i = 0; i < PendingTextureUploads.Count; i++)
                {
                    if (ReferenceEquals(PendingTextureUploads[i].Handle, handle))
                    {
                        PendingTextureUploads[i].Width = width;
                        PendingTextureUploads[i].Height = height;
                        PendingTextureUploads[i].Rgba = copy;
                        return;
                    }
                }
                PendingTextureUploads.Add(new PendingTextureUpload { Handle = handle, Width = width, Height = height, Rgba = copy });
            }
        }

        public static void RemovePendingTexture(ModTextureHandle handle)
        {
            if (handle == null)
                return;
            lock (SyncLock)
                PendingTextureUploads.RemoveAll(p => ReferenceEquals(p.Handle, handle));
        }

        private static void FlushPendingTextureUploads(GameWindowContext ctx)
        {
            List<PendingTextureUpload> batch = null;
            lock (SyncLock)
            {
                if (PendingTextureUploads.Count == 0)
                    return;
                batch = new List<PendingTextureUpload>(PendingTextureUploads);
                PendingTextureUploads.Clear();
            }

            List<PendingTextureUpload> retry = null;
            for (var i = 0; i < batch.Count; i++)
            {
                var item = batch[i];
                if (item.Handle == null || item.Handle.IsDisposed)
                    continue;
                var id = ctx.UploadDynamicTexture(item.Handle.TextureId, item.Width, item.Height, item.Rgba);
                if (id != 0)
                    item.Handle.UpdateMeta(id, item.Width, item.Height);
                else
                    (retry ??= new List<PendingTextureUpload>()).Add(item);
            }

            if (retry != null)
            {
                lock (SyncLock)
                    PendingTextureUploads.AddRange(retry);
            }
        }

        public static void BindSession(
            GameClient client,
            HudController hud,
            string worldName,
            Action<string> invokeCommand,
            Action<uint> selectObject,
            Action<bool> setAutorun)
        {
            gameClient = client;
            hudController = hud;
            serverName = worldName ?? string.Empty;
            commandInvoker = invokeCommand;
            selectObjectAction = selectObject;
            setAutorunAction = setAutorun;
            if (client == null)
            {
                AppraisalCache.Clear();
                openGroundContainerId = 0;
                lastSelectedId = 0;
                lastTotalXp = -1;
                lastUnassignedXp = -1;
                lastFellowship = null;
                lastVendorId = 0;
                lock (SyncLock)
                {
                    PendingIdentifyQueue.Clear();
                    PendingIdentifySet.Clear();
                }
            }
            else
            {
                client.Session.OutboundActionObserver = NotifyOutboundAction;
                lastFellowship = client.Fellowship.Current;
            }
        }

        public static void BindSessionLifecycleActions(Action logoff, Action<uint> enterWorld, Action<uint> closeContainer)
        {
            logoffAction = logoff;
            enterWorldAction = enterWorld;
            closeContainerAction = closeContainer;
        }

        public static void SetHud(HudController hud) => hudController = hud;
        public static void SetServerName(string name) => serverName = name ?? string.Empty;
        public static void SetPregameCharacters(IReadOnlyList<ModPregameCharacterSnapshot> chars) => pregameCharacters = chars ?? Array.Empty<ModPregameCharacterSnapshot>();
        public static void SetOpenGroundContainer(uint containerId) => openGroundContainerId = containerId;

        public static void InvokeCommand(string text) => commandInvoker?.Invoke(text);
        public static void SelectObject(uint objectId) => selectObjectAction?.Invoke(objectId);
        public static void SetAutorun(bool enabled) => setAutorunAction?.Invoke(enabled);
        public static void RequestLogoff() => logoffAction?.Invoke();
        public static void RequestEnterWorld(uint characterId) => enterWorldAction?.Invoke(characterId);
        public static void RequestCloseContainer(uint containerId) => closeContainerAction?.Invoke(containerId);

        public static void QueueIdentify(uint objectId)
        {
            if (objectId == 0)
                return;
            lock (SyncLock)
                if (PendingIdentifySet.Add(objectId))
                    PendingIdentifyQueue.Enqueue(objectId);
        }

        internal static int PendingIdentifyCount
        {
            get
            {
                lock (SyncLock)
                    return PendingIdentifyQueue.Count;
            }
        }

        public static ModAppraisalData GetCachedAppraisal(uint objectId) =>
            AppraisalCache.TryGetValue(objectId, out var data) ? data : null;

        public static UiFont ResolveFont(uint fontId, Func<uint, (int Width, int Height)> getTextureSize = null)
        {
            var id = fontId != 0 ? fontId : 0x40000000u;
            if (SharedFontCache.TryGetValue(id, out var cached))
                return cached;

            var sizeResolver = getTextureSize ?? (windowContext != null ? windowContext.GetUiTextureSize : null);
            if (sizeResolver == null)
                return null;

            try
            {
                var font = UiFont.LoadFromDat(id, sizeResolver);
                if (font != null)
                    SharedFontCache[id] = font;
                return font;
            }
            catch
            {
                return null;
            }
        }

        public static void CheckViewportAndSelectionChanges()
        {
            if (windowContext != null)
            {
                var (vw, vh) = windowContext.ViewportSize;
                if (vw > 0 && vh > 0 && (vw != lastViewportW || vh != lastViewportH))
                {
                    lastViewportW = vw;
                    lastViewportH = vh;
                    NotifyViewportResized(vw, vh);
                }
            }

            var sel = gameClient?.Combat.SelectedId ?? 0u;
            if (sel != lastSelectedId)
            {
                lastSelectedId = sel;
                NotifySelectionChanged(sel);
            }

            var vendorId = hudController?.Vendor.IsOpen == true ? hudController.Vendor.VendorId : 0u;
            if (vendorId != lastVendorId)
            {
                var prevVendor = lastVendorId;
                lastVendorId = vendorId;
                if (prevVendor != 0)
                    DispatchArg(VendorClosedHooks, "VendorClosed", prevVendor);
                if (vendorId != 0)
                    DispatchArg(VendorOpenedHooks, "VendorOpened", vendorId);
            }

            if (gameClient != null)
            {
                // Drain at most one queued identify request every IdentifyThrottleSeconds to avoid flooding the server.
                var nowSec = gameClient.ElapsedSeconds;
                if (nowSec - lastQueuedIdentifyAt >= IdentifyThrottleSeconds)
                {
                    uint nextId = 0;
                    lock (SyncLock)
                    {
                        if (PendingIdentifyQueue.Count > 0)
                        {
                            nextId = PendingIdentifyQueue.Dequeue();
                            PendingIdentifySet.Remove(nextId);
                        }
                    }
                    if (nextId != 0)
                    {
                        lastQueuedIdentifyAt = nowSec;
                        _ = gameClient.AppraiseAsync(nextId);
                    }
                }
                if (HasHooks(VitalChangedHooks))
                {
                    var v = LiveSessionController.ComputeVitals(gameClient.Character);
                    var hc = (uint)Math.Max(0, v.Health);
                    var sc = (uint)Math.Max(0, v.Stamina);
                    var mc = (uint)Math.Max(0, v.Mana);
                    if (hc != lastHealthCur)
                    {
                        lastHealthCur = hc;
                        DispatchArg(VitalChangedHooks, "VitalChanged", new ModVitalChangeEvent(0, hc, (uint)Math.Max(1, v.MaxHealth)));
                    }
                    if (sc != lastStaminaCur)
                    {
                        lastStaminaCur = sc;
                        DispatchArg(VitalChangedHooks, "VitalChanged", new ModVitalChangeEvent(1, sc, (uint)Math.Max(1, v.MaxStamina)));
                    }
                    if (mc != lastManaCur)
                    {
                        lastManaCur = mc;
                        DispatchArg(VitalChangedHooks, "VitalChanged", new ModVitalChangeEvent(2, mc, (uint)Math.Max(1, v.MaxMana)));
                    }
                }

                if (HasHooks(ExperienceChangedHooks))
                {
                    var tot = gameClient.Character.GetInt64(ACE.Entity.Enum.Properties.PropertyInt64.TotalExperience) ?? 0L;
                    var un = gameClient.Character.GetInt64(ACE.Entity.Enum.Properties.PropertyInt64.AvailableExperience) ?? 0L;
                    if (tot != lastTotalXp || un != lastUnassignedXp)
                    {
                        var first = lastTotalXp < 0;
                        lastTotalXp = tot;
                        lastUnassignedXp = un;
                        if (!first)
                            DispatchArg(ExperienceChangedHooks, "ExperienceChanged", new ModExperienceChangeEvent(tot, un));
                    }
                }

                if (HasHooks(FellowshipChangedHooks))
                {
                    // Every change of the fellowship makes another value of it.
                    var fellowship = gameClient.Fellowship.Current;
                    if (!Equals(fellowship, lastFellowship))
                    {
                        lastFellowship = fellowship;
                        DispatchArg(FellowshipChangedHooks, "FellowshipChanged", ModGameFacades.ToFellowshipInfo(gameClient.Fellowship));
                    }
                }
            }
        }

        public static IDisposable AddLoginComplete(ModContainer owner, Action handler) => AddHook(LoginCompleteHooks, owner, handler);
        public static IDisposable AddLogoff(ModContainer owner, Action handler) => AddHook(LogoffHooks, owner, handler);
        public static IDisposable AddPortalModeChanged(ModContainer owner, Action<bool> handler) => AddHook(PortalModeHooks, owner, handler);
        public static IDisposable AddSelectionChanged(ModContainer owner, Action<uint> handler) => AddHook(SelectionHooks, owner, handler);
        public static IDisposable AddObjectCreated(ModContainer owner, Action<ModObjectSnapshot> handler) => AddHook(ObjectCreatedHooks, owner, handler);
        public static IDisposable AddObjectChanged(ModContainer owner, Action<ModObjectSnapshot> handler) => AddHook(ObjectChangedHooks, owner, handler);
        public static IDisposable AddItemMoved(ModContainer owner, Action<ModObjectSnapshot> handler) => AddHook(ItemMovedHooks, owner, handler);
        public static IDisposable AddObjectDeleted(ModContainer owner, Action<uint> handler) => AddHook(ObjectDeletedHooks, owner, handler);
        public static IDisposable AddObjectIdentified(ModContainer owner, Action<ModAppraisalData> handler) => AddHook(ObjectIdentifiedHooks, owner, handler);
        public static IDisposable AddContainerOpened(ModContainer owner, Action<uint> handler) => AddHook(ContainerOpenedHooks, owner, handler);
        public static IDisposable AddContainerClosed(ModContainer owner, Action<uint> handler) => AddHook(ContainerClosedHooks, owner, handler);
        public static IDisposable AddVendorOpened(ModContainer owner, Action<uint> handler) => AddHook(VendorOpenedHooks, owner, handler);
        public static IDisposable AddVendorClosed(ModContainer owner, Action<uint> handler) => AddHook(VendorClosedHooks, owner, handler);
        public static IDisposable AddTradeOpened(ModContainer owner, Action<uint> handler) => AddHook(TradeOpenedHooks, owner, handler);
        public static IDisposable AddTradeClosed(ModContainer owner, Action<uint> handler) => AddHook(TradeClosedHooks, owner, handler);
        public static IDisposable AddTradeItemAdded(ModContainer owner, Action<ModTradeItemAddedEvent> handler) => AddHook(TradeItemAddedHooks, owner, handler);
        public static IDisposable AddTradeAccepted(ModContainer owner, Action<uint> handler) => AddHook(TradeAcceptedHooks, owner, handler);
        public static IDisposable AddSpellCast(ModContainer owner, Action<uint, uint> handler) => AddHook(SpellCastHooks, owner, handler);
        public static IDisposable AddCombatHit(ModContainer owner, Action<ModCombatHitEvent> handler) => AddHook(CombatHitHooks, owner, handler);
        public static IDisposable AddAttackDone(ModContainer owner, Action handler) => AddHook(AttackDoneHooks, owner, handler);
        public static IDisposable AddVitalChanged(ModContainer owner, Action<ModVitalChangeEvent> handler) => AddHook(VitalChangedHooks, owner, handler);
        public static IDisposable AddExperienceChanged(ModContainer owner, Action<ModExperienceChangeEvent> handler) => AddHook(ExperienceChangedHooks, owner, handler);
        public static IDisposable AddFellowshipChanged(ModContainer owner, Action<ModFellowshipInfo> handler) => AddHook(FellowshipChangedHooks, owner, handler);
        public static IDisposable AddPlayerDeath(ModContainer owner, Action<string> handler) => AddHook(PlayerDeathHooks, owner, handler);
        public static IDisposable AddViewportResized(ModContainer owner, Action<int, int> handler) => AddHook(ViewportResizedHooks, owner, handler);
        public static IDisposable AddInboundMessage(ModContainer owner, Action<ModNetworkMessageEvent> handler) => AddHook(InboundMessageHooks, owner, handler);
        public static IDisposable AddOutboundAction(ModContainer owner, Action<ModOutboundActionEvent> handler) => AddHook(OutboundActionHooks, owner, handler);
        public static IDisposable AddChatReceiving(ModContainer owner, Action<ModChatMessageEvent> handler) => AddHook(ChatReceiveHooks, owner, handler);
        public static IDisposable AddStatusTextReceiving(ModContainer owner, Action<ModStatusTextEvent> handler) => AddHook(StatusTextHooks, owner, handler);
        public static IDisposable AddCommandSending(ModContainer owner, Action<ModChatCommandEvent> handler) => AddHook(CommandSendingHooks, owner, handler);
        public static IDisposable AddChatLinkClicked(ModContainer owner, Action<ModChatLinkEvent> handler) => AddHook(ChatLinkHooks, owner, handler);
        public static IDisposable AddWorldOverlayRender(ModContainer owner, Action<IWorldOverlayDraw> handler) => AddHook(WorldOverlayHooks, owner, handler);

        public static IDisposable AddGameEvent(ModContainer owner, uint eventId, Action<ModNetworkMessageEvent> handler)
        {
            if (owner == null || handler == null)
                return new ActionDisposable(null);

            var entry = (owner, eventId, handler);
            lock (SyncLock)
                GameEventHooks.Add(entry);
            return new ActionDisposable(() =>
            {
                lock (SyncLock)
                    GameEventHooks.Remove(entry);
            });
        }

        public static IDisposable RegisterHotkey(ModContainer owner, string name, string keyName, ModKeyModifiers modifiers, Action handler, bool allowInPregame)
        {
            if (owner == null || string.IsNullOrWhiteSpace(keyName) || handler == null)
                return new ActionDisposable(null);

            var entry = new HotkeyEntry
            {
                Owner = owner,
                Name = name ?? keyName,
                KeyName = keyName.Trim(),
                Modifiers = modifiers,
                AllowInPregame = allowInPregame,
                Handler = handler
            };
            lock (SyncLock)
                HotkeyEntries.Add(entry);
            return new ActionDisposable(() =>
            {
                lock (SyncLock)
                    HotkeyEntries.Remove(entry);
            });
        }

        public static IReadOnlyList<(string ModId, string Name, string KeyName, ModKeyModifiers Modifiers)> GetRegisteredHotkeys()
        {
            lock (SyncLock)
            {
                var list = new List<(string, string, string, ModKeyModifiers)>(HotkeyEntries.Count);
                for (var i = 0; i < HotkeyEntries.Count; i++)
                {
                    var h = HotkeyEntries[i];
                    list.Add((h.Owner.Manifest.EffectiveId, h.Name, h.KeyName, h.Modifiers));
                }
                return list;
            }
        }

        public static bool TryDispatchHotkey(string keyName, ModKeyModifiers modifiers, ClientPhase phase)
        {
            if (string.IsNullOrWhiteSpace(keyName))
                return false;

            List<HotkeyEntry> matches = null;
            lock (SyncLock)
            {
                for (var i = 0; i < HotkeyEntries.Count; i++)
                {
                    var h = HotkeyEntries[i];
                    if (phase != ClientPhase.InWorld && !h.AllowInPregame)
                        continue;
                    if (h.Modifiers == modifiers && string.Equals(h.KeyName, keyName, StringComparison.OrdinalIgnoreCase))
                        (matches ??= new List<HotkeyEntry>()).Add(h);
                }
            }

            if (matches == null)
                return false;

            for (var i = 0; i < matches.Count; i++)
            {
                var h = matches[i];
                try
                {
                    h.Handler();
                }
                catch (Exception ex)
                {
                    h.Owner.FaultGuard.RecordFault(h.Owner, $"Hotkey:{h.Name}", ex, isHotCallback: false);
                }
            }
            return true;
        }

        public static (bool Eat, string Text, UiColor? Color) InterceptChatMessage(string rawText, ChatMessageType type)
        {
            if ((int)type == ChatManager.TransientNoticeChannel && HasHooks(StatusTextHooks))
            {
                List<(ModContainer Owner, Action<ModStatusTextEvent> Handler)> statusSnap;
                lock (SyncLock)
                    statusSnap = new List<(ModContainer, Action<ModStatusTextEvent>)>(StatusTextHooks);

                var sev = new ModStatusTextEvent { Text = rawText ?? string.Empty };
                for (var i = 0; i < statusSnap.Count; i++)
                {
                    var (owner, handler) = statusSnap[i];
                    try
                    {
                        handler(sev);
                        if (sev.Eat)
                            return (true, null, null);
                    }
                    catch (Exception ex)
                    {
                        owner.FaultGuard.RecordFault(owner, "StatusTextReceiving", ex, isHotCallback: false);
                    }
                }
            }

            List<(ModContainer Owner, Action<ModChatMessageEvent> Handler)> snapshot;
            lock (SyncLock)
            {
                if (ChatReceiveHooks.Count == 0)
                    return (false, null, null);
                snapshot = new List<(ModContainer, Action<ModChatMessageEvent>)>(ChatReceiveHooks);
            }

            var ev = new ModChatMessageEvent { RawText = rawText, Channel = (int)type };
            for (var i = 0; i < snapshot.Count; i++)
            {
                var (owner, handler) = snapshot[i];
                try
                {
                    handler(ev);
                    if (ev.Eat)
                        return (true, null, null);
                }
                catch (Exception ex)
                {
                    owner.FaultGuard.RecordFault(owner, "ChatMessageReceiving", ex, isHotCallback: false);
                }
            }

            UiColor? color = ev.ReplacedColor.HasValue ? ModCanvas2DAdapter.ToUiColor(ev.ReplacedColor.Value) : null;
            return (false, ev.ReplacedText, color);
        }

        public static bool InterceptCommandSending(string text)
        {
            if (string.IsNullOrEmpty(text))
                return false;

            List<(ModContainer Owner, Action<ModChatCommandEvent> Handler)> snapshot;
            lock (SyncLock)
            {
                if (CommandSendingHooks.Count == 0)
                    return false;
                snapshot = new List<(ModContainer, Action<ModChatCommandEvent>)>(CommandSendingHooks);
            }

            var ev = new ModChatCommandEvent { Text = text };
            for (var i = 0; i < snapshot.Count; i++)
            {
                var (owner, handler) = snapshot[i];
                try
                {
                    handler(ev);
                    if (ev.Eat)
                        return true;
                }
                catch (Exception ex)
                {
                    owner.FaultGuard.RecordFault(owner, "CommandSending", ex, isHotCallback: false);
                }
            }
            return false;
        }

        public static bool DispatchChatLinkClick(uint linkId, string payload, ModKeyModifiers modifiers)
        {
            List<(ModContainer Owner, Action<ModChatLinkEvent> Handler)> snapshot;
            lock (SyncLock)
            {
                if (ChatLinkHooks.Count == 0)
                    return false;
                snapshot = new List<(ModContainer, Action<ModChatLinkEvent>)>(ChatLinkHooks);
            }

            var ev = new ModChatLinkEvent { LinkId = linkId, Payload = payload ?? string.Empty, Modifiers = modifiers };
            for (var i = 0; i < snapshot.Count; i++)
            {
                var (owner, handler) = snapshot[i];
                try
                {
                    handler(ev);
                    if (ev.Eat)
                        return true;
                }
                catch (Exception ex)
                {
                    owner.FaultGuard.RecordFault(owner, "ChatLinkClicked", ex, isHotCallback: false);
                }
            }
            return false;
        }

        public static void RenderWorldOverlays(WorldOverlayLayer layer, RenderOrigin renderOrigin)
        {
            PendingBillboardTexts.Clear();
            PendingBillboardIcons.Clear();
            WorldOverlaySnapshot.Clear();

            lock (SyncLock)
            {
                if (WorldOverlayHooks.Count == 0)
                    return;
                WorldOverlaySnapshot.AddRange(WorldOverlayHooks);
            }

            var draw = new WorldOverlayDrawAdapter(layer, renderOrigin, PendingBillboardTexts, PendingBillboardIcons);
            for (var i = 0; i < WorldOverlaySnapshot.Count; i++)
            {
                var (owner, handler) = WorldOverlaySnapshot[i];
                try
                {
                    handler(draw);
                    owner.FaultGuard.ResetConsecutiveHotFaults("WorldOverlay3D");
                }
                catch (Exception ex)
                {
                    owner.FaultGuard.RecordFault(owner, "WorldOverlay3D", ex, isHotCallback: true);
                }
            }
        }

        public static void EmitWorldOverlayBillboards(UiDrawList list, Func<uint, (int Width, int Height)> getTextureSize)
        {
            if (windowContext == null || (PendingBillboardTexts.Count == 0 && PendingBillboardIcons.Count == 0))
                return;

            var clip = windowContext.WorldView;
            for (var i = 0; i < PendingBillboardIcons.Count; i++)
            {
                var req = PendingBillboardIcons[i];
                if (!windowContext.TryProjectWorldToScreen(req.WorldPos, out var sp, out _))
                    continue;
                var x = (int)MathF.Round(sp.X - req.Width * 0.5f);
                var y = (int)MathF.Round(sp.Y - req.Height * 0.5f);
                list.AddImage(req.TextureId, new UiRect(x, y, req.Width, req.Height), new Vector4(0f, 0f, 1f, 1f), req.Tint, clip);
            }

            if (PendingBillboardTexts.Count > 0)
            {
                var font = ResolveFont(0, getTextureSize);
                if (font != null)
                {
                    for (var i = 0; i < PendingBillboardTexts.Count; i++)
                    {
                        var req = PendingBillboardTexts[i];
                        if (!windowContext.TryProjectWorldToScreen(req.WorldPos, out var sp, out _))
                            continue;
                        var (tw, th) = font.Measure(req.Text, 0, oneLine: true);
                        var x = (int)MathF.Round(sp.X - tw * 0.5f);
                        var y = (int)MathF.Round(sp.Y - th * 0.5f);
                        UiColor? outline = req.Outlined ? new UiColor(0, 0, 0, req.Color.A) : null;
                        font.EmitText(list, req.Text, x, y, 0, req.Color, outline, clip, oneLine: true);
                    }
                }
            }
        }

        public static void NotifyLoginComplete() => DispatchSimple(LoginCompleteHooks, "LoginComplete");
        public static void NotifyLogoff() => DispatchSimple(LogoffHooks, "Logoff");
        public static void NotifyPortalModeChanged(bool inPortal)
        {
            inPortalSpace = inPortal;
            DispatchArg(PortalModeHooks, "PortalModeChanged", inPortal);
        }
        public static void NotifySelectionChanged(uint selectedId) => DispatchArg(SelectionHooks, "SelectionChanged", selectedId);
        public static void NotifyObjectCreated(KnownObject obj)
        {
            if (obj == null || !HasHooks(ObjectCreatedHooks))
                return;
            DispatchArg(ObjectCreatedHooks, "ObjectCreated", ModGameFacades.ToObjectSnapshot(obj, gameClient));
        }
        public static void NotifyObjectChanged(KnownObject obj)
        {
            if (obj == null || !HasHooks(ObjectChangedHooks))
                return;
            DispatchArg(ObjectChangedHooks, "ObjectChanged", ModGameFacades.ToObjectSnapshot(obj, gameClient));
        }
        public static void NotifyItemMoved(KnownObject obj)
        {
            if (obj == null || !HasHooks(ItemMovedHooks))
                return;
            DispatchArg(ItemMovedHooks, "ItemMoved", ModGameFacades.ToObjectSnapshot(obj, gameClient));
        }
        public static void NotifyTradeOpened(uint partnerId) => DispatchArg(TradeOpenedHooks, "TradeOpened", partnerId);
        public static void NotifyTradeClosed(uint partnerId) => DispatchArg(TradeClosedHooks, "TradeClosed", partnerId);
        public static void NotifyTradeItemAdded(uint itemId, bool isSelf) => DispatchArg(TradeItemAddedHooks, "TradeItemAdded", new ModTradeItemAddedEvent(itemId, isSelf));
        public static void NotifyTradeAccepted(uint sourceId) => DispatchArg(TradeAcceptedHooks, "TradeAccepted", sourceId);
        public static void NotifyCombatHit(ModCombatHitEvent hit) => DispatchArg(CombatHitHooks, "CombatHit", hit);
        public static void NotifyAttackDone() => DispatchSimple(AttackDoneHooks, "AttackDone");
        public static void NotifyOutboundAction(uint actionOpcode, ReadOnlySpan<byte> payload)
        {
            if (actionOpcode == (uint)GameActionType.CastTargetedSpell && payload.Length >= 20)
                NotifySpellCast(BinaryPrimitives.ReadUInt32LittleEndian(payload.Slice(16)), BinaryPrimitives.ReadUInt32LittleEndian(payload.Slice(12)));
            else if (actionOpcode == (uint)GameActionType.CastUntargetedSpell && payload.Length >= 16)
                NotifySpellCast(BinaryPrimitives.ReadUInt32LittleEndian(payload.Slice(12)), 0u);

            List<(ModContainer Owner, Action<ModOutboundActionEvent> Handler)> snapshot;
            lock (SyncLock)
            {
                if (OutboundActionHooks.Count == 0)
                    return;
                snapshot = new List<(ModContainer, Action<ModOutboundActionEvent>)>(OutboundActionHooks);
            }

            var ev = new ModOutboundActionEvent { ActionOpcode = actionOpcode, Payload = payload.ToArray() };
            for (var i = 0; i < snapshot.Count; i++)
            {
                var (owner, handler) = snapshot[i];
                try
                {
                    handler(ev);
                }
                catch (Exception ex)
                {
                    owner.FaultGuard.RecordFault(owner, $"OutboundAction:0x{actionOpcode:X4}", ex, isHotCallback: false);
                }
            }
        }
        public static void NotifyObjectDeleted(uint objectId)
        {
            AppraisalCache.TryRemove(objectId, out _);
            DispatchArg(ObjectDeletedHooks, "ObjectDeleted", objectId);
        }
        public static void NotifyObjectIdentified(GameEventIdentifyObjectResponse response)
        {
            var data = BuildAppraisalData(response);
            AppraisalCache[data.ObjectId] = data;
            DispatchArg(ObjectIdentifiedHooks, "ObjectIdentified", data);
        }
        public static void NotifyContainerOpened(uint containerId) => DispatchArg(ContainerOpenedHooks, "ContainerOpened", containerId);
        public static void NotifyContainerClosed(uint containerId) => DispatchArg(ContainerClosedHooks, "ContainerClosed", containerId);
        public static void NotifySpellCast(uint spellId, uint targetId)
        {
            List<(ModContainer Owner, Action<uint, uint> Handler)> snapshot;
            lock (SyncLock)
            {
                if (SpellCastHooks.Count == 0)
                    return;
                snapshot = new List<(ModContainer, Action<uint, uint>)>(SpellCastHooks);
            }
            for (var i = 0; i < snapshot.Count; i++)
            {
                var (owner, handler) = snapshot[i];
                try
                {
                    handler(spellId, targetId);
                }
                catch (Exception ex)
                {
                    owner.FaultGuard.RecordFault(owner, "SpellCast", ex, isHotCallback: false);
                }
            }
        }
        public static void NotifyPlayerDeath(string message) => DispatchArg(PlayerDeathHooks, "PlayerDeath", message ?? string.Empty);
        public static void NotifyViewportResized(int width, int height)
        {
            List<(ModContainer Owner, Action<int, int> Handler)> snapshot;
            lock (SyncLock)
            {
                if (ViewportResizedHooks.Count == 0)
                    return;
                snapshot = new List<(ModContainer, Action<int, int>)>(ViewportResizedHooks);
            }
            for (var i = 0; i < snapshot.Count; i++)
            {
                var (owner, handler) = snapshot[i];
                try
                {
                    handler(width, height);
                }
                catch (Exception ex)
                {
                    owner.FaultGuard.RecordFault(owner, "ViewportResized", ex, isHotCallback: false);
                }
            }
        }

        public static void NotifyInboundMessage(uint opcode, uint gameEventId, ReadOnlySpan<byte> payload)
        {
            List<(ModContainer Owner, Action<ModNetworkMessageEvent> Handler)> allSnap = null;
            List<(ModContainer Owner, Action<ModNetworkMessageEvent> Handler)> evSnap = null;
            lock (SyncLock)
            {
                if (InboundMessageHooks.Count > 0)
                    allSnap = new List<(ModContainer, Action<ModNetworkMessageEvent>)>(InboundMessageHooks);
                if (gameEventId != 0 && GameEventHooks.Count > 0)
                {
                    for (var i = 0; i < GameEventHooks.Count; i++)
                        if (GameEventHooks[i].EventId == gameEventId)
                            (evSnap ??= new List<(ModContainer, Action<ModNetworkMessageEvent>)>()).Add((GameEventHooks[i].Owner, GameEventHooks[i].Handler));
                }
            }

            if (allSnap == null && evSnap == null)
                return;

            var ev = new ModNetworkMessageEvent
            {
                Opcode = opcode,
                GameEventId = gameEventId,
                Payload = payload.ToArray()
            };

            if (allSnap != null)
                for (var i = 0; i < allSnap.Count; i++)
                {
                    var (owner, handler) = allSnap[i];
                    try
                    {
                        handler(ev);
                    }
                    catch (Exception ex)
                    {
                        owner.FaultGuard.RecordFault(owner, $"InboundMessage:0x{opcode:X4}", ex, isHotCallback: false);
                    }
                }

            if (evSnap != null)
                for (var i = 0; i < evSnap.Count; i++)
                {
                    var (owner, handler) = evSnap[i];
                    try
                    {
                        handler(ev);
                    }
                    catch (Exception ex)
                    {
                        owner.FaultGuard.RecordFault(owner, $"GameEvent:0x{gameEventId:X4}", ex, isHotCallback: false);
                    }
                }
        }

        public static void UnregisterAll(ModContainer owner)
        {
            if (owner == null)
                return;

            lock (SyncLock)
            {
                LoginCompleteHooks.RemoveAll(h => ReferenceEquals(h.Owner, owner));
                LogoffHooks.RemoveAll(h => ReferenceEquals(h.Owner, owner));
                PortalModeHooks.RemoveAll(h => ReferenceEquals(h.Owner, owner));
                SelectionHooks.RemoveAll(h => ReferenceEquals(h.Owner, owner));
                ObjectCreatedHooks.RemoveAll(h => ReferenceEquals(h.Owner, owner));
                ObjectChangedHooks.RemoveAll(h => ReferenceEquals(h.Owner, owner));
                ItemMovedHooks.RemoveAll(h => ReferenceEquals(h.Owner, owner));
                ObjectDeletedHooks.RemoveAll(h => ReferenceEquals(h.Owner, owner));
                ObjectIdentifiedHooks.RemoveAll(h => ReferenceEquals(h.Owner, owner));
                ContainerOpenedHooks.RemoveAll(h => ReferenceEquals(h.Owner, owner));
                ContainerClosedHooks.RemoveAll(h => ReferenceEquals(h.Owner, owner));
                VendorOpenedHooks.RemoveAll(h => ReferenceEquals(h.Owner, owner));
                VendorClosedHooks.RemoveAll(h => ReferenceEquals(h.Owner, owner));
                TradeOpenedHooks.RemoveAll(h => ReferenceEquals(h.Owner, owner));
                TradeClosedHooks.RemoveAll(h => ReferenceEquals(h.Owner, owner));
                TradeItemAddedHooks.RemoveAll(h => ReferenceEquals(h.Owner, owner));
                TradeAcceptedHooks.RemoveAll(h => ReferenceEquals(h.Owner, owner));
                SpellCastHooks.RemoveAll(h => ReferenceEquals(h.Owner, owner));
                CombatHitHooks.RemoveAll(h => ReferenceEquals(h.Owner, owner));
                AttackDoneHooks.RemoveAll(h => ReferenceEquals(h.Owner, owner));
                VitalChangedHooks.RemoveAll(h => ReferenceEquals(h.Owner, owner));
                ExperienceChangedHooks.RemoveAll(h => ReferenceEquals(h.Owner, owner));
                FellowshipChangedHooks.RemoveAll(h => ReferenceEquals(h.Owner, owner));
                PlayerDeathHooks.RemoveAll(h => ReferenceEquals(h.Owner, owner));
                ViewportResizedHooks.RemoveAll(h => ReferenceEquals(h.Owner, owner));
                InboundMessageHooks.RemoveAll(h => ReferenceEquals(h.Owner, owner));
                GameEventHooks.RemoveAll(h => ReferenceEquals(h.Owner, owner));
                OutboundActionHooks.RemoveAll(h => ReferenceEquals(h.Owner, owner));
                ChatReceiveHooks.RemoveAll(h => ReferenceEquals(h.Owner, owner));
                StatusTextHooks.RemoveAll(h => ReferenceEquals(h.Owner, owner));
                CommandSendingHooks.RemoveAll(h => ReferenceEquals(h.Owner, owner));
                ChatLinkHooks.RemoveAll(h => ReferenceEquals(h.Owner, owner));
                HotkeyEntries.RemoveAll(h => ReferenceEquals(h.Owner, owner));
                WorldOverlayHooks.RemoveAll(h => ReferenceEquals(h.Owner, owner));
            }
        }

        public static void ResetAll()
        {
            lock (SyncLock)
            {
                LoginCompleteHooks.Clear();
                LogoffHooks.Clear();
                PortalModeHooks.Clear();
                SelectionHooks.Clear();
                ObjectCreatedHooks.Clear();
                ObjectChangedHooks.Clear();
                ItemMovedHooks.Clear();
                ObjectDeletedHooks.Clear();
                ObjectIdentifiedHooks.Clear();
                ContainerOpenedHooks.Clear();
                ContainerClosedHooks.Clear();
                VendorOpenedHooks.Clear();
                VendorClosedHooks.Clear();
                TradeOpenedHooks.Clear();
                TradeClosedHooks.Clear();
                TradeItemAddedHooks.Clear();
                TradeAcceptedHooks.Clear();
                SpellCastHooks.Clear();
                CombatHitHooks.Clear();
                AttackDoneHooks.Clear();
                VitalChangedHooks.Clear();
                ExperienceChangedHooks.Clear();
                FellowshipChangedHooks.Clear();
                PlayerDeathHooks.Clear();
                ViewportResizedHooks.Clear();
                InboundMessageHooks.Clear();
                GameEventHooks.Clear();
                OutboundActionHooks.Clear();
                ChatReceiveHooks.Clear();
                StatusTextHooks.Clear();
                CommandSendingHooks.Clear();
                ChatLinkHooks.Clear();
                HotkeyEntries.Clear();
                WorldOverlayHooks.Clear();
                PendingIdentifyQueue.Clear();
                PendingIdentifySet.Clear();
                PendingTextureUploads.Clear();
            }
            WorldOverlaySnapshot.Clear();
            lastVendorId = 0;
            PendingBillboardTexts.Clear();
            PendingBillboardIcons.Clear();
            AppraisalCache.Clear();
            SharedFontCache.Clear();
        }

        private static bool HasHooks<T>(List<(ModContainer Owner, T Handler)> list)
        {
            lock (SyncLock)
                return list.Count > 0;
        }

        private static IDisposable AddHook<T>(List<(ModContainer Owner, T Handler)> list, ModContainer owner, T handler)
        {
            if (owner == null || handler == null)
                return new ActionDisposable(null);

            var entry = (owner, handler);
            lock (SyncLock)
                list.Add(entry);
            return new ActionDisposable(() =>
            {
                lock (SyncLock)
                    list.Remove(entry);
            });
        }

        private static void DispatchSimple(List<(ModContainer Owner, Action Handler)> list, string source)
        {
            List<(ModContainer Owner, Action Handler)> snapshot;
            lock (SyncLock)
            {
                if (list.Count == 0)
                    return;
                snapshot = new List<(ModContainer, Action)>(list);
            }
            for (var i = 0; i < snapshot.Count; i++)
            {
                var (owner, handler) = snapshot[i];
                try
                {
                    handler();
                }
                catch (Exception ex)
                {
                    owner.FaultGuard.RecordFault(owner, source, ex, isHotCallback: false);
                }
            }
        }

        private static void DispatchArg<T>(List<(ModContainer Owner, Action<T> Handler)> list, string source, T arg)
        {
            List<(ModContainer Owner, Action<T> Handler)> snapshot;
            lock (SyncLock)
            {
                if (list.Count == 0)
                    return;
                snapshot = new List<(ModContainer, Action<T>)>(list);
            }
            for (var i = 0; i < snapshot.Count; i++)
            {
                var (owner, handler) = snapshot[i];
                try
                {
                    handler(arg);
                }
                catch (Exception ex)
                {
                    owner.FaultGuard.RecordFault(owner, source, ex, isHotCallback: false);
                }
            }
        }

        private static ModAppraisalData BuildAppraisalData(GameEventIdentifyObjectResponse r)
        {
            var ints = new Dictionary<int, int>();
            if (r.Ints != null)
                for (var i = 0; i < r.Ints.Count; i++)
                    ints[(int)r.Ints[i].Key] = r.Ints[i].Value;

            var int64s = new Dictionary<int, long>();
            if (r.Int64s != null)
                for (var i = 0; i < r.Int64s.Count; i++)
                    int64s[(int)r.Int64s[i].Key] = r.Int64s[i].Value;

            var bools = new Dictionary<int, bool>();
            if (r.Bools != null)
                for (var i = 0; i < r.Bools.Count; i++)
                    bools[(int)r.Bools[i].Key] = r.Bools[i].Value;

            var floats = new Dictionary<int, double>();
            if (r.Floats != null)
                for (var i = 0; i < r.Floats.Count; i++)
                    floats[(int)r.Floats[i].Key] = r.Floats[i].Value;

            var strings = new Dictionary<int, string>();
            if (r.Strings != null)
                for (var i = 0; i < r.Strings.Count; i++)
                    strings[(int)r.Strings[i].Key] = r.Strings[i].Value;

            var dids = new Dictionary<int, uint>();
            if (r.DataIds != null)
                for (var i = 0; i < r.DataIds.Count; i++)
                    dids[(int)r.DataIds[i].Key] = r.DataIds[i].Value;

            return new ModAppraisalData
            {
                ObjectId = r.ObjectId,
                IntValues = ints,
                Int64Values = int64s,
                BoolValues = bools,
                FloatValues = floats,
                StringValues = strings,
                DataIdValues = dids,
                SpellIds = r.Spells != null ? new List<uint>(r.Spells) : Array.Empty<uint>(),
                IdentifiedAtUtc = DateTime.UtcNow
            };
        }

        private sealed class WorldOverlayDrawAdapter : IWorldOverlayDraw
        {
            private readonly WorldOverlayLayer layer;
            private readonly RenderOrigin origin;
            private readonly List<BillboardTextRequest> texts;
            private readonly List<BillboardIconRequest> icons;

            public WorldOverlayDrawAdapter(WorldOverlayLayer layer, RenderOrigin origin, List<BillboardTextRequest> texts, List<BillboardIconRequest> icons)
            {
                this.layer = layer;
                this.origin = origin;
                this.texts = texts;
                this.icons = icons;
            }

            public void DrawLine3D(Vector3 worldA, Vector3 worldB, ModColor color, bool depthTest = true) =>
                layer.AddLine(origin.ToRelativeWorld(worldA), origin.ToRelativeWorld(worldB), ModCanvas2DAdapter.ToUiColor(color), depthTest);

            public void DrawRing3D(Vector3 worldCenter, float radius, ModColor color, int segments = 24, bool depthTest = true) =>
                layer.AddRing(origin.ToRelativeWorld(worldCenter), radius, ModCanvas2DAdapter.ToUiColor(color), segments, depthTest);

            public void DrawBox3D(Vector3 worldCenter, Vector3 halfExtents, ModColor color, bool depthTest = true) =>
                layer.AddBox(origin.ToRelativeWorld(worldCenter), halfExtents, ModCanvas2DAdapter.ToUiColor(color), depthTest);

            public void DrawSphere3D(Vector3 worldCenter, float radius, ModColor color, int segments = 16, bool depthTest = true) =>
                layer.AddSphere(origin.ToRelativeWorld(worldCenter), radius, ModCanvas2DAdapter.ToUiColor(color), segments, depthTest);

            public void DrawArrow3D(Vector3 worldFrom, Vector3 worldTo, ModColor color, float headSize = 0.35f, bool depthTest = true) =>
                layer.AddArrow(origin.ToRelativeWorld(worldFrom), origin.ToRelativeWorld(worldTo), ModCanvas2DAdapter.ToUiColor(color), headSize, depthTest);

            public void DrawCylinder3D(Vector3 worldBaseCenter, float radius, float height, ModColor color, int segments = 16, bool depthTest = true) =>
                layer.AddCylinder(origin.ToRelativeWorld(worldBaseCenter), radius, height, ModCanvas2DAdapter.ToUiColor(color), segments, depthTest);

            public void DrawTriangle3D(Vector3 a, Vector3 b, Vector3 c, ModColor color, bool depthTest = true) =>
                layer.AddTriangle(origin.ToRelativeWorld(a), origin.ToRelativeWorld(b), origin.ToRelativeWorld(c), ModCanvas2DAdapter.ToUiColor(color), depthTest);

            public void DrawBillboardText3D(Vector3 worldPos, string text, ModColor color, bool outlined = true)
            {
                if (!string.IsNullOrEmpty(text))
                    texts.Add(new BillboardTextRequest(worldPos, text, ModCanvas2DAdapter.ToUiColor(color), outlined));
            }

            public void DrawBillboardIcon3D(Vector3 worldPos, uint textureId, int width, int height, ModColor tint)
            {
                if (textureId != 0 && width > 0 && height > 0)
                    icons.Add(new BillboardIconRequest(worldPos, textureId, width, height, ModCanvas2DAdapter.ToUiColor(tint)));
            }

            public void DrawBillboardIcon3D(Vector3 worldPos, ModTextureHandle texture, int width, int height, ModColor tint)
            {
                if (texture is { IsValid: true })
                    DrawBillboardIcon3D(worldPos, texture.TextureId, width, height, tint);
            }
        }
    }
}
