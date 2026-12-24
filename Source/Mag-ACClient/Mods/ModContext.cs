using System;
using System.Collections.Generic;

using Microsoft.Extensions.Logging;

using ACE.Common.Logging;

using Mag_ACClient.Mods.UI;

namespace Mag_ACClient.Mods
{
    internal sealed class ModLoggerAdapter : IModLogger
    {
        private readonly ILogger logger;

        public ModLoggerAdapter(string modId)
        {
            logger = LogManager.GetLogger($"Mod.{modId}");
        }

        public void Debug(string message) => logger.LogDebug("{Message}", message);
        public void Info(string message) => logger.LogInformation("{Message}", message);
        public void Warn(string message) => logger.LogWarning("{Message}", message);
        public void Error(string message, Exception exception = null) => logger.LogError(exception, "{Message}", message);
    }

    internal sealed class ModContext : IModContext
    {
        private readonly object trackLock = new object();
        private readonly List<IDisposable> tracked = new List<IDisposable>();
        private readonly ModGameFacades facades;

        public ModContext(
            ModContainer container,
            IModStorage storage,
            ModServiceRegistry serviceRegistry,
            IModHostApi host)
        {
            Container = container;
            Manifest = container.Manifest;
            ModFolder = container.FolderPath;
            Logger = new ModLoggerAdapter(container.Manifest.EffectiveId);
            Storage = storage;
            Host = host;
            Services = new ScopedModServiceRegistry(serviceRegistry, container, TrackDisposable);
            facades = new ModGameFacades(this);
        }

        internal ModContainer Container { get; }
        public ModManifest Manifest { get; }
        public string ModFolder { get; }
        public IModLogger Logger { get; }
        public IModStorage Storage { get; }
        public IModServiceRegistry Services { get; }
        public IModHostApi Host { get; }
        public IClientStateApi ClientState => facades.ClientState;
        public ICharacterApi Character => facades.Character;
        public IWorldApi World => facades.World;
        public IInventoryApi Inventory => facades.Inventory;
        public IVendorApi Vendor => facades.Vendor;
        public ITradeApi Trade => facades.Trade;
        public IDatApi Dat => facades.Dat;
        public IGameEventsApi Events => facades.Events;
        public INetworkApi Network => facades.Network;
        public IChatApi Chat => facades.Chat;
        public IActionApi Actions => facades.Actions;
        public IAudioApi Audio => facades.Audio;
        public IHotkeyApi Hotkeys => facades.Hotkeys;
        public IUiLayoutApi UiLayout => facades.UiLayout;
        public ITextureApi Textures => facades.Textures;
        public IWorldOverlayApi WorldOverlay => facades.WorldOverlay;
        public IModUiApi Ui => facades.Ui;
        public IModBarService ModBar => facades.ModBar;
        public ClientPhase CurrentPhase => ModManager.CurrentPhase;

        public void RunOnMainThread(Action action)
        {
            if (action == null)
                return;

            ModManager.QueueMainThreadAction(() =>
            {
                // Still running when only a restart can unload it, but not for a reload, which is another instance with another context.
                if (!Container.IsRunning || Container.Context != this)
                    return;

                try
                {
                    action();
                }
                catch (Exception ex)
                {
                    Container.FaultGuard.RecordFault(Container, "RunOnMainThread", ex, isHotCallback: false);
                }
            });
        }

        public IDisposable OnFrameUpdate(Action<double, ClientPhase> handler)
        {
            var token = ModManager.RegisterFrameUpdate(this, handler);
            TrackDisposable(token);
            return token;
        }

        public IDisposable RegisterCommand(string command, Func<string[], bool> handler)
        {
            var token = ModManager.RegisterCommand(this, command, handler);
            TrackDisposable(token);
            return token;
        }

        public IDisposable RegisterCustomGameEvent(uint eventId, CustomGameEventHandler handler)
        {
            var token = ModManager.RegisterCustomGameEvent(this, eventId, handler);
            TrackDisposable(token);
            return token;
        }

        public void TrackDisposable(IDisposable resource)
        {
            if (resource == null)
                return;

            lock (trackLock)
                tracked.Add(resource);
        }

        internal void DisposeAllTracked()
        {
            IDisposable[] snapshot;
            lock (trackLock)
            {
                snapshot = tracked.ToArray();
                tracked.Clear();
            }

            for (var i = snapshot.Length - 1; i >= 0; i--)
            {
                try
                {
                    snapshot[i].Dispose();
                }
                catch (Exception ex)
                {
                    Container.FaultGuard.RecordFault(Container, "DisposeTracked", ex, isHotCallback: false);
                }
            }
        }
    }
}
