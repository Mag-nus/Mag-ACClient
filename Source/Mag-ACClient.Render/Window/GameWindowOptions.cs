using System;
using System.Collections.Generic;
using System.Numerics;

using ACE.Entity.Enum;

using Mag_ACClient.Assets;
using Mag_ACClient.Audio;
using Mag_ACClient.Mods;
using Mag_ACClient.Physics;
using Mag_ACClient.UI;

namespace Mag_ACClient.Render
{
    /// <summary>
    /// What a key does with the selected item.
    /// </summary>
    public enum ItemKeyAction
    {
        CreateShortcut,
        PutInMainPack,
        GiveToPreviousSelection,
        Drop,
        TellSelected
    }

    public enum WorldClickKind
    {
        Select,
        Use,
        RightExamine
    }

    public enum SelectionKeyAction
    {
        ClosestCompassItem,
        NextCompassItem,
        PreviousCompassItem,
        ClosestItem,
        NextItem,
        PreviousItem,
        ClosestMonster,
        NextMonster,
        PreviousMonster,
        ClosestPlayer,
        NextPlayer,
        PreviousPlayer,
        PreviousSelection,
        ClosestUnopenedCorpse,
        NextUnopenedCorpse,
        UseClosestUnopenedCorpse,
        UseNextUnopenedCorpse
    }

    public sealed class GameWindowOptions
    {
        public int BlockX;
        public int BlockY;
        public uint CameraCell;
        public int Radius = 1;

        /// <summary>
        /// When set, the viewer renders one frame from the initial camera, saves it as a PNG and exits.
        /// </summary>
        public string ScreenshotPath;

        /// <summary>
        /// Runs the viewer into a hidden window backed by a resizable offscreen framebuffer (for automated UI/live testing without stealing focus).
        /// </summary>
        public bool HeadlessWindow;

        public Vector3? CameraPosition;
        public float Yaw;
        public float Pitch = -0.5f;

        /// <summary>
        /// Rotates the client's local axes (x right, y forward, z up) to the world's, as the retail camera frame does; it replaces yaw and pitch.
        /// </summary>
        public Quaternion? Orientation;

        /// <summary>
        /// Draws the landscape detail texture over the ground near the camera, as the retail client does when its Landscape Detail Textures option is on.
        /// </summary>
        public bool LandscapeDetail;

        /// <summary>
        /// Draws the retail building and environment multiplicative detail texture (0x05001787) on buildings and EnvCell structures.
        /// </summary>
        public bool BuildingDetail = true;

        /// <summary>
        /// The landscape texture detail setting: 0 Full, 1 half, 2 quarter, 3 sixteenth of the region's merge size.
        /// </summary>
        public int TextureDetail;

        /// <summary>
        /// True when <see cref="TextureDetail"/> was explicitly forced on the command line (takes precedence over UserPreferences.ini).
        /// </summary>
        public bool HasExplicitTextureDetail;

        /// <summary>
        /// Prints how long loading the blocks and merging the textures took.
        /// </summary>
        public bool Verbose;

        /// <summary>
        /// Draws the landblocks away from the camera with fewer cells and smaller textures, as the retail client does.
        /// </summary>
        public bool Lod = true;

        /// <summary>
        /// Draws the static objects, buildings and scenery of the full-detail landblocks within <see cref="ObjectRadius"/> blocks of the camera's (retail uses 1: the 3x3 ring).
        /// </summary>
        public bool Objects = true;
        public int ObjectRadius = 1;

        /// <summary>
        /// The day group and time of day whose sky objects are drawn; none when the group is not set.
        /// </summary>
        public int? SkyGroup;

        /// <summary>
        /// Draws the sky objects (when a day group is known) and clears to the fog colour. The texture scrolling of the cloud layers is not applied yet.
        /// </summary>
        public bool SkyObjects = true;

        /// <summary>
        /// The client's weather effects option (off when the character has Disable Most Weather Effects): the sky's weather objects are only drawn when it is on.
        /// </summary>
        public bool Weather = true;

        /// <summary>
        /// Debugging: draws only the sky pieces with these indexes (of those that pass the weather test).
        /// </summary>
        public HashSet<int> SkyOnly;
        public float SkyTime = 0.5f;

        /// <summary>
        /// The most GPU memory the merged ground textures may take, in MB; default 1024 MB keeps a full 3x3 high-detail ring resident without slot starvation.
        /// </summary>
        public int TextureBudgetMb = 1024;

        /// <summary>
        /// The client's texture filtering preference: Bilinear picks a mip level by distance without blending between levels, Trilinear blends them.
        /// </summary>
        public bool Trilinear = true;

        /// <summary>
        /// The light and fog of the moment drawn; the client's own default lighting without fog when not set.
        /// </summary>
        public SkyState Sky = SkyState.Default;

        /// <summary>
        /// Explicit vertical FOV override (used by --fov / compare_retail.py); null computes retail m_fGameFOV / (aspect - 0.1).
        /// </summary>
        public float? FovDegrees;

        /// <summary>
        /// Retail Render.FieldOfView preference in degrees (10..160, default 90).
        /// </summary>
        public float GameFovDegrees = 90f;
        /// <summary>
        /// Retail Render.AspectRatio preference: Auto, Normal or Wide.
        /// </summary>
        public string AspectRatio = "Normal";
        public int Width = 1280;
        public int Height = 720;
        public bool FullScreen;

        /// <summary>
        /// Animated characters or creatures placed in the scene, ticked on every frame.
        /// </summary>
        public List<AnimatedObject> AnimatedObjects { get; } = new List<AnimatedObject>();

        /// <summary>
        /// Optional playable character controlled with WASD/QE/Shift/Space and followed by <see cref="FollowCamera"/>.
        /// </summary>
        public AnimatedObject PlayerVisual;
        public PhysicsBody PlayerBody;

        /// <summary>
        /// Optional retail HUD controller drawn over the 3D scene via <see cref="UiLayer"/>.
        /// </summary>
        public HudController Hud;

        /// <summary>
        /// Active UI screen (Login, Character Select, or HUD). Falls back to <see cref="Hud"/> when null.
        /// </summary>
        public IUiScreen Screen;

        /// <summary>
        /// Skips 3D terrain/object loading and rendering (used for full-screen pregame layouts such as Login and Character Select).
        /// </summary>
        public bool SkipWorldRender;

        /// <summary>
        /// Optional audio backend; interactive sessions create an <see cref="OpenAlAudioEngine"/> automatically if unset.
        /// </summary>
        public IAudioBackend Audio;

        /// <summary>
        /// Active PhysicsScript runners (particles, visual hooks, sound triggers) attached to world positions.
        /// </summary>
        public List<(PhysicsScriptRunner Runner, Func<Vector3> Origin, Func<Quaternion> Orientation, bool Indoor, Func<uint> CellId)> ScriptRunners { get; } = new List<(PhysicsScriptRunner, Func<Vector3>, Func<Quaternion>, bool, Func<uint>)>();

        /// <summary>
        /// Streams terrain and object landblocks dynamically as the player or camera moves across Dereth.
        /// </summary>
        public bool EnableDynamicStreaming;

        /// <summary>
        /// Optional host lifecycle hooks so an application layer (e.g. a live network session) can drive screens, entities, movement, and audio without coupling Render to Networking.
        /// </summary>
        public Action<GameWindowContext> OnHostLoad;
        public Action<double, GameWindowContext> OnHostUpdate;
        public Action OnHostClosing;
        public Action<MovementSyncEvent, PhysicsBody> OnMovementSync;
        public Action<HostPlayerInput> OnHostPlayerInput;
        public Func<(bool Visible, double ChargeSeconds)> OnQueryJumpState;
        public ViewerSweepHandler OnViewerSweep;
        public LocalViewerSweepHandler OnLocalViewerSweep;
        public Action<Vector3, Vector3, WorldClickKind> OnWorldClick;
        public Action<Vector3, Vector3> OnWorldHover;
        public Action OnWorldHoverLeft;
        public Action<Vector3, Vector3, int, int> OnWorldDragStart;
        public Action<SelectionKeyAction> OnSelectionKey;
        public Action OnExamineSelected;
        public Action OnUseSelected;
        public Action OnPickupSelected;
        public Action<ItemKeyAction> OnItemKey;
        public Action OnCombatToggle;
        public Func<bool> OnInterruptAction;
        public Func<bool> OnClearSelection;
        public Action OnSelectLastAttacker;
        public Action OnSelectSelf;
        public Action<bool> OnSelectFellow;
        public Action<MotionCommand> OnEmoteKey;
        public Action<AttackHeight, bool> OnAttackKey;
        public Action OnLogoffRequested;

        /// <summary>
        /// Dormant-when-null hooks for the mod UI host, mod hotkeys, and 3D world-space overlays.
        /// </summary>
        public Func<int, int, ModMouseButton, ModKeyModifiers, bool> OnModMouseDown;
        public Func<int, int, ModMouseButton, ModKeyModifiers, bool> OnModMouseUp;
        public Func<int, int, ModKeyModifiers, bool> OnModMouseMove;
        public Func<int, int, int, ModKeyModifiers, bool> OnModScroll;
        public Func<int, int, bool> IsOverModUi;
        public Func<char, bool> OnModChar;
        public Func<string, ModKeyModifiers, bool> OnModKeyDown;
        public Func<bool> IsModTextInputFocused;
        public Func<bool> OnTogglePluginManager;
        public Action<UiDrawList, Func<uint, (int Width, int Height)>, Func<uint, UiFont>, int, int> OnModUiBuild;
        public Action<WorldOverlayLayer, RenderOrigin> OnWorldOverlayRender;
    }
}
