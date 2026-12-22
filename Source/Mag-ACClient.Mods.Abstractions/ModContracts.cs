using System;
using System.Collections.Generic;

using Mag_ACClient.Mods.UI;

namespace Mag_ACClient.Mods
{
    public delegate void CustomGameEventHandler(ReadOnlySpan<byte> payload);

    public interface IModLogger
    {
        void Debug(string message);
        void Info(string message);
        void Warn(string message);
        void Error(string message, Exception exception = null);
    }

    public interface IModStorage
    {
        string ModFolder { get; }
        string GetAssetPath(string relativePath);
        string GetDataDirectory(ModStorageScope scope = ModStorageScope.Global, string customKey = null);
        T LoadJson<T>(string fileName = "Settings.json", ModStorageScope scope = ModStorageScope.Global, string customKey = null) where T : new();
        void SaveJson<T>(T value, string fileName = "Settings.json", ModStorageScope scope = ModStorageScope.Global, string customKey = null);
    }

    public interface IModServiceRegistry
    {
        IDisposable Register<TService>(TService implementation) where TService : class;
        TService Get<TService>() where TService : class;
        bool TryGet<TService>(out TService service) where TService : class;
        event Action<Type> ServiceChanged;
    }

    public interface IModHostApi
    {
        string ModsDirectory { get; }
        bool ModsDisabled { get; }
        bool SafeModeActive { get; }
        string ActiveServerKey { get; }
        string ActiveCharacterKey { get; }
        IReadOnlyList<ModInfo> GetMods();
        ModInfo GetMod(string idOrName);
        bool EnableMod(string idOrName, ModProfileScope scope = ModProfileScope.Global);
        bool DisableMod(string idOrName, ModProfileScope scope = ModProfileScope.Global);
        bool ClearProfileOverride(string idOrName, ModProfileScope scope);
        bool ReloadMod(string idOrName);
        void ReloadAll();
        IReadOnlyList<ModFaultRecord> GetFaults(string idOrName);
        void ClearFaults(string idOrName);
    }

    public interface IModContext
    {
        ModManifest Manifest { get; }
        string ModFolder { get; }
        IModLogger Logger { get; }
        IModStorage Storage { get; }
        IModServiceRegistry Services { get; }
        IModHostApi Host { get; }
        IClientStateApi ClientState { get; }
        ICharacterApi Character { get; }
        IWorldApi World { get; }
        IInventoryApi Inventory { get; }
        IVendorApi Vendor { get; }
        ITradeApi Trade { get; }
        IDatApi Dat { get; }
        IGameEventsApi Events { get; }
        INetworkApi Network { get; }
        IChatApi Chat { get; }
        IActionApi Actions { get; }
        IAudioApi Audio { get; }
        IHotkeyApi Hotkeys { get; }
        IUiLayoutApi UiLayout { get; }
        ITextureApi Textures { get; }
        IWorldOverlayApi WorldOverlay { get; }
        IModUiApi Ui { get; }
        IModBarService ModBar { get; }
        ClientPhase CurrentPhase { get; }
        void RunOnMainThread(Action action);
        IDisposable OnFrameUpdate(Action<double, ClientPhase> handler);
        IDisposable RegisterCommand(string command, Func<string[], bool> handler);
        IDisposable RegisterCustomGameEvent(uint eventId, CustomGameEventHandler handler);
        void TrackDisposable(IDisposable resource);
    }

    public interface IMod : IDisposable
    {
        void Initialize(IModContext context);
    }

    /// <summary>
    /// Base class for Mag-ACClient mods. Stores the scoped <see cref="IModContext"/> and invokes <see cref="OnInitialize"/> / <see cref="OnDispose"/>.
    /// </summary>
    public abstract class ClientMod : IMod
    {
        protected IModContext Context { get; private set; }
        protected IModLogger Logger => Context?.Logger;
        protected IModStorage Storage => Context?.Storage;

        public virtual void Initialize(IModContext context)
        {
            Context = context ?? throw new ArgumentNullException(nameof(context));
            OnInitialize(context);
        }

        public virtual void Dispose()
        {
            OnDispose();
        }

        protected virtual void OnInitialize(IModContext context)
        {
        }

        protected virtual void OnDispose()
        {
        }
    }
}
