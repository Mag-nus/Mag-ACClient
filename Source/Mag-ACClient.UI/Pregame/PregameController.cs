using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;

using ACE.DatLoader;
using ACE.DatLoader.Entity;
using ACE.Entity.Enum;
using LayoutDesc = ACE.DatLoader.FileTypes.LayoutDesc;

using Mag_ACClient.Assets;

namespace Mag_ACClient.UI
{
    public enum PregameScreenMode
    {
        Login = 0,
        CharacterSelect = 1,
        Disconnected = 2,
        Intro = 3
    }

    public enum DataPatchPhase
    {
        Idle = 0,
        LookingForData = 1,
        Queued = 2,
        Patching = 3,
        Progress = 4,
        Done = 5,
        Error = 6
    }

    public readonly record struct CharacterSlotInfo(uint CharacterId, string Name, int WireSlot, uint SecondsGreyedOut = 0, bool IsPendingDelete = false)
    {
        public bool PendingDelete => IsPendingDelete || SecondsGreyedOut > 0;
    }

    /// <summary>
    /// Mounts and drives retail pre-game DAT layouts: Login/DataPatch (0x21000000), Character Select (0x21000004),
    /// Credits (0x21000003), Disconnected (0x21000002), and retail 0x2100003C modal dialogs.
    /// </summary>
    public sealed class PregameController : IUiScreen, IMoviePlaybackScreen
    {
        public const uint LayoutLogin = 0x21000000u;
        public const uint LayoutIntro = 0x21000001u;
        public const uint LayoutDisconnected = 0x21000002u;
        public const uint LayoutCredits = 0x21000003u;
        public const uint LayoutCharSelect = 0x21000004u;
        public const uint PregameStringTableId = 0x23000002u;
        public const uint DefaultFontId = 0x40000000u;

        // Retail gmDataPatchUI connect text states on 0x10000420 (StringTable 0x23000002).
        public const uint StateConnectDefault = 0x1u;
        public const uint StateConnecting = 0x1000003Bu;
        public const uint StateConnected = 0x1000003Cu;

        // Retail StringTable 0x23000002 IDs.
        public const uint StrConnectProgress = 0x045DA533u;
        public const uint StrConnecting = 0x0032A2F7u;
        public const uint StrConnected = 0x0B032A54u;
        public const uint StrUpdateProgress = 0x0712A673u;
        public const uint StrLookingForData = 0x0132734Eu;
        public const uint StrPatchQueue = 0x01D0BCB7u;
        public const uint StrPatchingData = 0x03A8A1E7u;
        public const uint StrPatchProgress = 0x03640523u;
        public const uint StrPatchingDone = 0x01E81EE5u;
        public const uint StrConfirmExit = 0x0E58DC54u;
        public const uint StrDeleteWarning = 0x065F1B8Eu;
        public const uint StrDeleteWord = 0x0F5F99D5u;
        public const uint StrEnteringWorld = 0x03058D84u;
        public const uint StrPleaseWait = 0x007151A4u;
        public const uint StrConnectionLost = 0x0646EB64u;

        // Top-level screen roots (ignoring sibling template elements 0x10000422 in Login and 0x100003A5 in CharSelect).
        private const uint LoginRootId = 0x1000041Au;
        private const uint LoginCancelBtnId = 0x1000041Cu;
        private const uint LoginConnectMeterId = 0x1000041Eu;
        private const uint LoginPatchMeterId = 0x1000041Fu;
        private const uint LoginConnectTextId = 0x10000420u;
        private const uint LoginPatchTextId = 0x10000421u;
        private const uint IntroRootId = 0x10000419u;
        private const uint IntroStatesPropId = 0x10000047u;

        private const uint DisconnectedRootId = 0x10000416u;
        private const uint DisconnectedTextId = 0x10000417u;
        private const uint DisconnectedQuitBtnId = 0x10000418u;

        private const uint CharSelectRootId = 0x1000039Au;
        private const uint CharSelectWorldNameId = 0x1000039Bu;
        private const uint CharSelectListId = 0x1000039Du;
        private const uint CharSelectRestoreBtnId = 0x1000039Eu;
        private const uint CharSelectDeleteBtnId = 0x1000039Fu;
        private const uint CharSelectCreateBtnId = 0x100003A0u;
        private const uint CharSelectEnterBtnId = 0x100003A2u;
        private const uint CharSelectCreditsBtnId = 0x100003A3u;
        private const uint CharSelectExitBtnId = 0x100003A4u;

        // Selected row highlight art from retail template 0x21000004:0x100003A5 (base 0x21000042:0x10000488).
        private const uint RowSelectedTopId = 0x06005EA7u;
        private const uint RowSelectedBodyId = 0x06005EA9u;
        private const uint RowSelectedBottomId = 0x06005EABu;
        private const int MinRowDivisor = 0x14;

        private const uint CreditsTextFieldId = 0x10000410u;
        private const uint CreditsAltTextFieldId = 0x10000412u;
        private const uint CreditsPictureFieldId = 0x10000413u;
        private const uint CreditsAltPictureFieldId = 0x10000414u;
        private const uint CreditsTextElemPropId = 0x10000002u;
        private const uint CreditsTableDidPropId = 0x10000003u;
        private const uint CreditsSpeedPropId = 0x10000004u;
        private const uint CreditsPicturesPropId = 0x10000005u;

        private static readonly string[] CreditsIntroHeader =
        {
            "Mag-ACClient",
            "Open-source client for Asheron's Call",
            "",
            "",
            "ASHERON'S CALL",
            "",
            "Originally created by Turbine Entertainment Software",
            "1999 - 2017"
        };

        private readonly record struct IntroMediaStep(MediaType Type, uint File, uint SoundType, float Duration, float StartAlpha, float EndAlpha, string MovieFileName = null);
        private readonly record struct IntroFrameTimeline(uint TargetElementId, IntroMediaStep[] Steps);

        private readonly Dictionary<uint, UiFont> fonts = new Dictionary<uint, UiFont>();
        private readonly List<CharacterSlotInfo> sortedCharacters = new List<CharacterSlotInfo>();
        private readonly List<UiElement> interactiveButtons = new List<UiElement>();
        private readonly Queue<uint> introStates = new Queue<uint>();
        private readonly Dictionary<uint, IntroFrameTimeline> introTimelines = new Dictionary<uint, IntroFrameTimeline>();
        private readonly string mediaDirectory;
        private IntroFrameTimeline? activeIntroTimeline;
        private int activeIntroStepIndex;
        private double activeIntroStepElapsed;
        private float activeIntroAlpha = 1f;
        private AviCinepakMovie activeMovie;
        private double activeMovieElapsed;
        private int activeMovieLastFrame = -1;
        private uint activeMovieTextureId;
        private int activeMovieAudioVoice = -1;
        private uint activeMovieTargetElementId;
        private readonly RetailDialogHost dialog;
        private UiElement root;
        private int designWidth = 800;
        private int designHeight = 600;
        private int viewportWidth = 800;
        private int viewportHeight = 600;
        private int lastMouseX;
        private int lastMouseY;
        private int lastClickedRowIndex = -1;
        private long lastRowClickTicks;
        private double deleteCountdownAccum;
        private double creditsScrollOffset;
        private bool showingCredits;
        private bool creditsLoaded;
        private bool creditsLoadedAlternate;
        private double creditsSpeedProp = 1.0;
        private int creditsChunkCount = 1;
        private double creditsPixelsPerSecond = 28.0;
        private string[] creditsLines;
        private uint[] creditsPictures;
        private UiElement creditsTextFieldEl;
        private UiElement creditsPictureFieldEl;
        private uint creditsFontId = DefaultFontId;
        private UiColor creditsTextColor = UiColor.White;
        private uint creditsHJust = 1u;
        private int creditsDesignWidth = 800;
        private int creditsDesignHeight = 600;
        private bool useCustomConnectMessage;
        private Func<uint, UiFont> currentFontResolver;
        private double hoverIdleSeconds;

        public bool ShowTooltips { get; set; } = true;
        public double TooltipDelay { get; set; } = 0.5;
        public string ActiveTooltipText { get; private set; }
        public double CreditsPixelsPerSecond => creditsPixelsPerSecond;

        private UiElement connectMeterEl;
        private UiElement patchMeterEl;
        private UiElement statusTextEl;
        private UiElement patchTextEl;
        private UiElement worldNameEl;
        private UiElement charListEl;
        private UiElement enterBtnEl;
        private UiElement createBtnEl;
        private UiElement deleteBtnEl;
        private UiElement restoreBtnEl;
        private UiElement creditsBtnEl;
        private UiElement exitBtnEl;
        private UiElement hoveredBtnEl;
        private UiElement pressedBtnEl;

        private string statusMessage;

        public PregameScreenMode Mode { get; }
        public bool RetailLayoutsLoaded { get; }
        public string WorldName { get; set; } = "Dereth";
        public string WorldAnnouncement { get; set; } = string.Empty;

        public string StatusMessage
        {
            get => statusMessage;
            set
            {
                statusMessage = value ?? string.Empty;
                useCustomConnectMessage = true;
            }
        }

        public string PatchStatusMessage { get; set; }
        public float ConnectProgress { get; set; }
        public float PatchProgress { get; set; }
        public int NumAllowedCharacters { get; set; } = 11;
        public int SelectedRowIndex { get; set; } = -1;
        public bool HasActiveModal => dialog.IsOpen;
        public bool IsShowingCredits => showingCredits;
        public string DeleteConfirmInput => dialog.InputText;
        public IReadOnlyList<CharacterSlotInfo> SortedCharacters => sortedCharacters;
        public CharacterSlotInfo? SelectedCharacter =>
            SelectedRowIndex >= 0 && SelectedRowIndex < sortedCharacters.Count ? sortedCharacters[SelectedRowIndex] : null;

        public Action<CharacterSlotInfo> EnterWorldRequested { get; set; }
        public Action CreateCharacterRequested { get; set; }
        public Action<CharacterSlotInfo> DeleteCharacterRequested { get; set; }
        public Action<CharacterSlotInfo> RestoreCharacterRequested { get; set; }
        public Action ExitRequested { get; set; }
        public Action IntroCompleted { get; set; }
        public Action<uint, uint> UiSoundTriggered { get; set; }
        public Func<uint, int, int, byte[], uint> DynamicTextureUploader { get; set; }
        public Action<uint> DynamicTextureReleaser { get; set; }
        public Func<byte[], ushort, ushort, int, ushort, int> MovieAudioStart { get; set; }
        public Action<int> MovieAudioStop { get; set; }
        public int RemainingIntroFrames => introStates.Count;
        public bool IntroDone { get; private set; }
        public bool IsPlayingMovie => activeMovie != null;
        public uint ModsButtonFontId => creditsBtnEl != null && creditsBtnEl.FontId != 0 ? creditsBtnEl.FontId : DefaultFontId;
        public UiColor ModsButtonTextColor => creditsBtnEl != null ? creditsBtnEl.TextColor : new UiColor(255, 178, 25, 255);

        /// <summary>
        /// Returns screen-space bounds immediately to the left of the retail Character Select Credits button
        /// (matching its exact size and button pitch), or null when not on Character Select or a modal/credits overlay is active.
        /// </summary>
        public UiRect? GetModsButtonBounds()
        {
            if (Mode != PregameScreenMode.CharacterSelect || showingCredits || creditsBtnEl == null)
                return null;

            var cb = creditsBtnEl.Bounds;
            if (cb.Width <= 0 || cb.Height <= 0)
                return null;

            var pitch = exitBtnEl != null && exitBtnEl.Bounds.X > cb.X
                ? exitBtnEl.Bounds.X - cb.X
                : (int)MathF.Round(cb.Width * (150f / 170f));
            return new UiRect(cb.X - pitch, cb.Y, cb.Width, cb.Height);
        }

        public PregameController(PregameScreenMode mode, bool loadRetailLayouts = true, string mediaDirectory = null)
        {
            Mode = mode;
            this.mediaDirectory = mediaDirectory;
            dialog = new RetailDialogHost(loadRetailLayouts);
            dialog.UiSoundTriggered = (tableOrWaveId, soundType) => UiSoundTriggered?.Invoke(tableOrWaveId, soundType);

            statusMessage = GetRetailString(StrConnectProgress, "Connect progress");
            PatchStatusMessage = GetRetailString(StrUpdateProgress, "Update progress");

            var (layoutId, rootElementId) = mode switch
            {
                PregameScreenMode.CharacterSelect => (LayoutCharSelect, CharSelectRootId),
                PregameScreenMode.Disconnected => (LayoutDisconnected, DisconnectedRootId),
                PregameScreenMode.Intro => (LayoutIntro, IntroRootId),
                _ => (LayoutLogin, LoginRootId)
            };

            if (loadRetailLayouts)
            {
                var mounted = UiElement.FromLayout(layoutId, out designWidth, out designHeight, rootElementId);
                if (mounted != null)
                {
                    root = mounted;
                    RetailLayoutsLoaded = true;
                    BindRetailElements();
                    return;
                }
            }

            BuildFallbackScreen(layoutId);
        }

        public static string GetRetailString(uint stringId, string fallback) =>
            UiElement.ResolveStringTableText(PregameStringTableId, stringId, fallback)?.TrimEnd('\r', '\n') ?? fallback;

        /// <summary>
        /// Sets the Login/DataPatch connection progress and updates retail state <c>0x1</c> / <c>0x1000003B</c> / <c>0x1000003C</c> on <c>0x10000420</c>.
        /// </summary>
        public void SetConnectProgress(float level)
        {
            ConnectProgress = Math.Clamp(level, 0f, 1f);
            useCustomConnectMessage = false;

            uint targetState;
            if (ConnectProgress <= 0f)
            {
                targetState = StateConnectDefault;
                statusMessage = GetRetailString(StrConnectProgress, "Connect progress");
            }
            else if (ConnectProgress < 1f)
            {
                targetState = StateConnecting;
                statusMessage = GetRetailString(StrConnecting, "Connecting...");
            }
            else
            {
                targetState = StateConnected;
                statusMessage = GetRetailString(StrConnected, "Connected!");
            }

            if (statusTextEl != null && statusTextEl.HasState(targetState))
                statusTextEl.SetState(targetState);
        }

        /// <summary>
        /// Sets the Login/DataPatch DDD phase and text from retail <c>StringTable 0x23000002</c>.
        /// </summary>
        public void SetPatchState(DataPatchPhase phase, long completedBytes = 0, long totalBytes = 0, int queuePosition = 0, string errorDetail = null, double bytesPerSecond = 0.0)
        {
            switch (phase)
            {
                case DataPatchPhase.Idle:
                    PatchProgress = 0f;
                    PatchStatusMessage = GetRetailString(StrUpdateProgress, "Update progress");
                    break;
                case DataPatchPhase.LookingForData:
                    PatchProgress = Math.Max(PatchProgress, 0.15f);
                    PatchStatusMessage = GetRetailString(StrLookingForData, "Looking for data to patch...");
                    break;
                case DataPatchPhase.Queued:
                    PatchProgress = Math.Max(PatchProgress, 0.25f);
                    PatchStatusMessage = FormatQueueMessage(queuePosition);
                    break;
                case DataPatchPhase.Patching:
                    PatchProgress = totalBytes > 0 ? Math.Clamp((float)completedBytes / totalBytes, 0.25f, 0.99f) : Math.Max(PatchProgress, 0.5f);
                    PatchStatusMessage = GetRetailString(StrPatchingData, "Patching data...");
                    break;
                case DataPatchPhase.Progress:
                    var lvl = totalBytes > 0 ? Math.Clamp((float)completedBytes / totalBytes, 0f, 1f) : PatchProgress;
                    var pct = Math.Clamp((int)(lvl * 100f), 0, 100);
                    var totalKb = totalBytes > 0 ? totalBytes >> 10 : 0L;
                    PatchProgress = lvl;
                    var baseMsg = FormatPatchProgressMessage(pct, totalKb);
                    PatchStatusMessage = bytesPerSecond > 0.0
                        ? string.Create(CultureInfo.InvariantCulture, $"{baseMsg} ({bytesPerSecond / 1024.0:0.0} KB/s)")
                        : baseMsg;
                    break;
                case DataPatchPhase.Done:
                    PatchProgress = 1f;
                    PatchStatusMessage = GetRetailString(StrPatchingDone, "Patching Done!");
                    break;
                case DataPatchPhase.Error:
                    PatchStatusMessage = string.IsNullOrWhiteSpace(errorDetail)
                        ? "DAT update error."
                        : $"DAT update error: {errorDetail}";
                    break;
            }
        }

        private static string FormatQueueMessage(int queuePos)
        {
            var parts = UiElement.ResolveStringTableParts(PregameStringTableId, StrPatchQueue);
            if (parts != null && parts.Count >= 2)
                return $"{parts[0]}{queuePos}{parts[1]}";
            return $"Too many people patching.  We're #{queuePos} in line...";
        }

        private static string FormatPatchProgressMessage(int percent, long totalKb)
        {
            var parts = UiElement.ResolveStringTableParts(PregameStringTableId, StrPatchProgress);
            if (parts != null && parts.Count >= 3)
                return $"{parts[0]}{percent}{parts[1]}{totalKb}{parts[2]}";
            return $"{percent}% of {totalKb}K complete...";
        }

        private static string FormatDeleteWarning(string characterName)
        {
            var parts = UiElement.ResolveStringTableParts(PregameStringTableId, StrDeleteWarning);
            if (parts != null && parts.Count >= 2)
                return $"{parts[0]}{characterName}{parts[1]}";
            return $"WARNING! {characterName} will be deleted. Type 'DELETE' in the box below and press the Done button.";
        }

        public UiElement RootElement => root;

        public UiElement FindElement(uint elementId) => root?.FindById(elementId);

        private void RegisterButton(UiElement btn, Action onClick)
        {
            if (btn == null)
                return;

            btn.Clicked = _ => onClick();
            interactiveButtons.Add(btn);
        }

        private void BindRetailElements()
        {
            interactiveButtons.Clear();
            if (Mode == PregameScreenMode.Intro)
            {
                LoadIntroStates();
                AdvanceIntroFrame();
                return;
            }

            if (Mode == PregameScreenMode.Disconnected)
            {
                statusTextEl = root.FindById(DisconnectedTextId) ?? root.FindById(LoginConnectTextId);
                exitBtnEl = root.FindById(DisconnectedQuitBtnId) ?? root.FindById(LoginCancelBtnId);
                RegisterButton(exitBtnEl, () => ExitRequested?.Invoke());
                return;
            }

            if (Mode == PregameScreenMode.Login)
            {
                connectMeterEl = root.FindById(LoginConnectMeterId);
                patchMeterEl = root.FindById(LoginPatchMeterId);
                statusTextEl = root.FindById(LoginConnectTextId);
                patchTextEl = root.FindById(LoginPatchTextId);
                exitBtnEl = root.FindById(LoginCancelBtnId);
                RegisterButton(exitBtnEl, () => ExitRequested?.Invoke());
                return;
            }

            worldNameEl = root.FindById(CharSelectWorldNameId);
            charListEl = root.FindById(CharSelectListId);
            if (charListEl != null)
            {
                charListEl.ClipChildren = true;
                charListEl.PostCustomDraw = DrawCharacterRows;
            }

            // Retail gmCharacterManagementUI::UpdateButtons shows Restore only for characters pending deletion; Delete is active otherwise.
            restoreBtnEl = root.FindById(CharSelectRestoreBtnId);
            if (restoreBtnEl != null)
            {
                restoreBtnEl.Visible = false;
                RegisterButton(restoreBtnEl, () =>
                {
                    if (SelectedCharacter is CharacterSlotInfo c && c.PendingDelete)
                        RestoreCharacterRequested?.Invoke(c);
                });
            }

            deleteBtnEl = root.FindById(CharSelectDeleteBtnId);
            RegisterButton(deleteBtnEl, () =>
            {
                if (SelectedCharacter is CharacterSlotInfo c && !c.PendingDelete)
                    BeginDeleteConfirmation(c);
            });

            enterBtnEl = root.FindById(CharSelectEnterBtnId);
            RegisterButton(enterBtnEl, () =>
            {
                if (SelectedCharacter is CharacterSlotInfo c && !c.PendingDelete)
                    EnterWorldRequested?.Invoke(c);
            });

            createBtnEl = root.FindById(CharSelectCreateBtnId);
            RegisterButton(createBtnEl, () =>
            {
                if (sortedCharacters.Count < NumAllowedCharacters)
                    CreateCharacterRequested?.Invoke();
            });

            creditsBtnEl = root.FindById(CharSelectCreditsBtnId);
            RegisterButton(creditsBtnEl, () => ShowCredits());

            exitBtnEl = root.FindById(CharSelectExitBtnId);
            RegisterButton(exitBtnEl, RequestExitConfirmation);
        }

        private void BuildFallbackScreen(uint layoutId)
        {
            interactiveButtons.Clear();
            root = new UiElement
            {
                ElementId = layoutId,
                AuthoredWidth = 800,
                AuthoredHeight = 600,
                RightEdge = 1,
                BottomEdge = 1,
                BackgroundColor = new UiColor(10, 12, 18, 255)
            };

            if (Mode == PregameScreenMode.CharacterSelect)
            {
                charListEl = new UiElement
                {
                    ElementId = CharSelectListId,
                    AuthoredX = 40,
                    AuthoredY = 120,
                    AuthoredWidth = 180,
                    AuthoredHeight = 320,
                    BackgroundColor = new UiColor(20, 22, 30, 230),
                    BorderColor = new UiColor(120, 105, 72, 230),
                    ClipChildren = true,
                    CustomDraw = DrawCharacterRows
                };
                root.AddChild(charListEl);
            }
            else
            {
                statusTextEl = new UiElement
                {
                    ElementId = LoginConnectTextId,
                    AuthoredX = 200,
                    AuthoredY = 280,
                    AuthoredWidth = 400,
                    AuthoredHeight = 30,
                    TextColor = UiColor.White
                };
                root.AddChild(statusTextEl);
            }
        }

        /// <summary>
        /// Sets the character list sorted alphabetically with pending-delete characters placed at the bottom (retail gmCharacterManagementUI::RebuildCharacterList).
        /// </summary>
        public void SetCharacters(IEnumerable<CharacterSlotInfo> characters, int allowedSlots = 11)
        {
            NumAllowedCharacters = Math.Max(1, allowedSlots);
            var prevSelectedId = SelectedCharacter?.CharacterId ?? 0u;
            sortedCharacters.Clear();
            sortedCharacters.AddRange(characters
                .Where(c => c.CharacterId != 0)
                .Select(c => c with { IsPendingDelete = c.IsPendingDelete || c.SecondsGreyedOut > 0 })
                .OrderBy(c => c.PendingDelete)
                .ThenBy(c => c.Name, StringComparer.Ordinal));

            if (prevSelectedId != 0)
            {
                var prevIdx = sortedCharacters.FindIndex(c => c.CharacterId == prevSelectedId);
                if (prevIdx >= 0)
                {
                    SelectedRowIndex = prevIdx;
                    return;
                }
            }

            SelectedRowIndex = sortedCharacters.Count > 0 ? 0 : -1;
        }

        public void SelectCharacterById(uint characterId)
        {
            for (var i = 0; i < sortedCharacters.Count; i++)
                if (sortedCharacters[i].CharacterId == characterId)
                {
                    SelectedRowIndex = i;
                    return;
                }
        }

        public void MarkCharacterRestored(uint characterId)
        {
            var found = false;
            for (var i = 0; i < sortedCharacters.Count; i++)
                if (sortedCharacters[i].CharacterId == characterId)
                {
                    sortedCharacters[i] = sortedCharacters[i] with { SecondsGreyedOut = 0, IsPendingDelete = false };
                    found = true;
                    break;
                }

            if (!found)
                return;

            sortedCharacters.Sort((a, b) =>
            {
                var delCmp = a.PendingDelete.CompareTo(b.PendingDelete);
                return delCmp != 0 ? delCmp : string.Compare(a.Name, b.Name, StringComparison.Ordinal);
            });
            SelectCharacterById(characterId);
        }

        /// <summary>
        /// Advances retail UI media animations (such as the 15-frame DataPatch meters), Credits scroll, and Character Select pending-delete countdowns.
        /// </summary>
        public void Update(double dt)
        {
            if (dt <= 0.0)
                return;

            root?.UpdateAnimations(dt);

            if (Mode == PregameScreenMode.Intro && !IntroDone)
                StepIntroTimeline(dt);

            if (showingCredits)
                creditsScrollOffset += dt * creditsPixelsPerSecond;

            if (ShowTooltips && !HasActiveModal && !showingCredits && root != null)
            {
                hoverIdleSeconds += dt;
                if (hoverIdleSeconds >= TooltipDelay)
                {
                    var hit = root.HitTest(lastMouseX, lastMouseY);
                    string tip = null;
                    for (var cur = hit; cur != null; cur = cur.Parent)
                        if (!string.IsNullOrEmpty(cur.EffectiveTooltipText))
                        {
                            tip = cur.EffectiveTooltipText;
                            break;
                        }
                    ActiveTooltipText = tip;
                }
            }
            else
                ActiveTooltipText = null;

            if (Mode != PregameScreenMode.CharacterSelect)
                return;

            deleteCountdownAccum += dt;
            if (deleteCountdownAccum < 1.0)
                return;

            var wholeSeconds = (uint)Math.Floor(deleteCountdownAccum);
            deleteCountdownAccum -= wholeSeconds;
            for (var i = 0; i < sortedCharacters.Count; i++)
            {
                // Preserve IsPendingDelete when the countdown reaches 0 (ACE sends 1 as an opaque pending-delete flag).
                var sec = sortedCharacters[i].SecondsGreyedOut;
                if (sec > 1)
                    sortedCharacters[i] = sortedCharacters[i] with { SecondsGreyedOut = sec > wholeSeconds ? sec - wholeSeconds : 0 };
            }
        }

        public IReadOnlyList<string> CreditsLines => EnsureCreditsLoaded(alternate: false);

        public void ShowCredits(bool alternate = false)
        {
            if (Mode != PregameScreenMode.CharacterSelect || HasActiveModal)
                return;

            EnsureCreditsLoaded(alternate);
            showingCredits = true;
            creditsScrollOffset = 0.0;
        }

        public void HideCredits()
        {
            showingCredits = false;
            creditsScrollOffset = 0.0;
        }

        private string[] EnsureCreditsLoaded(bool alternate = false)
        {
            if (creditsLoaded && creditsLines != null && creditsLoadedAlternate == alternate)
                return creditsLines;

            creditsLoaded = true;
            creditsLoadedAlternate = alternate;
            creditsSpeedProp = 1.0;
            creditsChunkCount = 1;
            var lines = new List<string>(CreditsIntroHeader);
            var pics = new List<uint>();

            // Retail gmCreditsUI::gmCreditsUI / Initialize (0x004E70A0 / 0x004E7310): resolve layout enum 0x10000004 via DidMapper 0x2500000E (fallback 0x21000003), then read text/picture fields & ID_Credits1..N.
            var textFieldId = alternate ? CreditsAltTextFieldId : CreditsTextFieldId;
            var picFieldId = alternate ? CreditsAltPictureFieldId : CreditsPictureFieldId;
            var creditsLayoutId = ResolveCreditsLayoutDid();
            if (DatManager.LanguageDat != null && creditsLayoutId != 0 && DatManager.LanguageDat.AllFiles.ContainsKey(creditsLayoutId))
            {
                var layout = DatManager.LanguageDat.ReadFromDat<LayoutDesc>(creditsLayoutId);
                if (layout != null)
                {
                    creditsDesignWidth = layout.DisplayWidth > 0 ? layout.DisplayWidth : 800;
                    creditsDesignHeight = layout.DisplayHeight > 0 ? layout.DisplayHeight : 600;

                    if (TryFindDesc(layout, picFieldId, out var picDesc) || (alternate && TryFindDesc(layout, CreditsPictureFieldId, out picDesc)))
                    {
                        creditsPictureFieldEl = UiElement.FromElementDesc(picDesc, layout);
                        if (TryFindProperty(picDesc, layout, CreditsPicturesPropId, out var picProp)
                            && picProp.PropertyType == BasePropertyType.Array && picProp.ValueArray != null)
                            foreach (var item in picProp.ValueArray)
                                if (item.ValueDataFile != 0)
                                    pics.Add(item.ValueDataFile);
                    }

                    if (TryFindDesc(layout, textFieldId, out var textFieldDesc) || (alternate && TryFindDesc(layout, CreditsTextFieldId, out textFieldDesc)))
                    {
                        creditsTextFieldEl = UiElement.FromElementDesc(textFieldDesc, layout);
                        if (TryFindProperty(textFieldDesc, layout, CreditsSpeedPropId, out var speedProp) && speedProp.ValueFloat > 0.01f)
                            creditsSpeedProp = speedProp.ValueFloat;

                        if (TryFindProperty(textFieldDesc, layout, CreditsTextElemPropId, out var textElemProp))
                        {
                            var textElemId = textElemProp.ValueEnum != 0 ? textElemProp.ValueEnum : (uint)textElemProp.ValueInt;
                            var textAreaEl = textElemId != 0 ? creditsTextFieldEl?.FindById(textElemId) : null;
                            if (textAreaEl != null)
                            {
                                if (textAreaEl.FontId != 0)
                                    creditsFontId = textAreaEl.FontId;
                                creditsTextColor = textAreaEl.TextColor;
                                creditsHJust = textAreaEl.HorizontalJustification;
                            }
                        }

                        if (TryFindProperty(textFieldDesc, layout, CreditsTableDidPropId, out var tableProp))
                        {
                            var tableDid = tableProp.ValueDataFile != 0 ? tableProp.ValueDataFile : tableProp.ValueEnum;
                            if (tableDid != 0)
                                creditsChunkCount = Math.Max(1, AppendRetailCreditChunks(tableDid, lines));
                        }
                    }
                }
            }

            // Fallback: scan language StringTables for ID_Credits1 if the layout didn't resolve a table DID directly.
            if (lines.Count == CreditsIntroHeader.Length && DatManager.LanguageDat != null)
            {
                var id1Hash = CharGenController.ComputeRetailStringHash("ID_Credits1");
                foreach (var fileId in DatManager.LanguageDat.AllFiles.Keys)
                    if ((fileId >> 24) == 0x23u && UiElement.ResolveStringTableText(fileId, id1Hash, null) != null)
                    {
                        creditsChunkCount = Math.Max(1, AppendRetailCreditChunks(fileId, lines));
                        break;
                    }
            }

            creditsPictures = pics.ToArray();
            creditsLines = lines.ToArray();
            return creditsLines;
        }

        private static int AppendRetailCreditChunks(uint tableDid, List<string> lines)
        {
            var sb = new StringBuilder();
            var chunks = 0;
            for (var i = 1; i <= 500; i++)
            {
                var hash = CharGenController.ComputeRetailStringHash($"ID_Credits{i}");
                var chunk = UiElement.ResolveStringTableText(tableDid, hash, null);
                if (chunk == null)
                    break;
                sb.Append(chunk);
                chunks++;
            }

            if (sb.Length > 0)
            {
                if (lines.Count > 0)
                {
                    lines.Add(string.Empty);
                    lines.Add(string.Empty);
                }
                var normalized = sb.ToString().Replace("\r\n", "\n").Replace('\r', '\n');
                foreach (var rawLine in normalized.Split('\n'))
                    lines.Add(rawLine);
            }
            return chunks;
        }

        private static uint ResolveCreditsLayoutDid()
        {
            if (DatManager.PortalDat != null && DatManager.PortalDat.AllFiles.ContainsKey(0x2500000Eu))
            {
                var mapper = DatManager.PortalDat.ReadFromDat<ACE.DatLoader.FileTypes.DidMapper>(0x2500000Eu);
                if (mapper != null && mapper.ClientEnumToID.TryGetValue(0x10000004u, out var did) && did != 0)
                    return did;
            }
            return LayoutCredits;
        }

        private static bool TryFindDesc(LayoutDesc layout, uint elementId, out ElementDesc found)
        {
            if (layout.Elements.TryGetValue(elementId, out found))
                return true;
            foreach (var rootDesc in layout.Elements.Values)
                if (TryFindDescRecursive(rootDesc, elementId, out found))
                    return true;
            found = null;
            return false;
        }

        private static bool TryFindDescRecursive(ElementDesc node, uint elementId, out ElementDesc found)
        {
            if (node.ElementId == elementId)
            {
                found = node;
                return true;
            }
            foreach (var child in node.Children.Values)
                if (TryFindDescRecursive(child, elementId, out found))
                    return true;
            found = null;
            return false;
        }

        private static bool TryFindProperty(ElementDesc desc, LayoutDesc currentLayout, uint propId, out BaseProperty prop, int depth = 0)
        {
            if (desc.Properties.TryGetValue(propId, out prop))
                return true;
            foreach (var st in desc.States.Values)
                if (st.Properties.TryGetValue(propId, out prop))
                    return true;
            if (desc.BaseElement != 0 && depth < 16)
            {
                var baseLayout = desc.BaseLayout != 0 && DatManager.LanguageDat != null && DatManager.LanguageDat.AllFiles.ContainsKey(desc.BaseLayout)
                    ? DatManager.LanguageDat.ReadFromDat<LayoutDesc>(desc.BaseLayout)
                    : currentLayout;
                if (baseLayout != null && baseLayout.Elements.TryGetValue(desc.BaseElement, out var baseDesc))
                    return TryFindProperty(baseDesc, baseLayout, propId, out prop, depth + 1);
            }
            prop = null;
            return false;
        }

        public void StopMoviePlayback()
        {
            if (activeMovieAudioVoice >= 0)
            {
                MovieAudioStop?.Invoke(activeMovieAudioVoice);
                activeMovieAudioVoice = -1;
            }
            if (activeMovieTextureId != 0)
            {
                var target = activeMovieTargetElementId != 0 ? root?.FindById(activeMovieTargetElementId) : null;
                if (target != null && target.ImageTextureId == activeMovieTextureId)
                    target.ImageTextureId = 0;
                DynamicTextureReleaser?.Invoke(activeMovieTextureId);
                activeMovieTextureId = 0;
            }
            activeMovie = null;
            activeMovieElapsed = 0.0;
            activeMovieLastFrame = -1;
            activeMovieTargetElementId = 0;
        }

        public void AdvanceIntroFrame()
        {
            if (Mode != PregameScreenMode.Intro || IntroDone)
                return;

            StopMoviePlayback();

            if (introStates.Count > 0)
            {
                var nextState = introStates.Dequeue();
                if (root != null && root.HasState(nextState))
                    root.SetState(nextState);

                if (introTimelines.TryGetValue(nextState, out var timeline))
                {
                    activeIntroTimeline = timeline;
                    activeIntroStepIndex = 0;
                    activeIntroStepElapsed = 0.0;
                    activeIntroAlpha = timeline.Steps.Length > 0 && (timeline.Steps[0].Type == MediaType.Pause || timeline.Steps[0].Type == MediaType.Fade)
                        ? 0f
                        : 1f;
                    var target = root?.FindById(timeline.TargetElementId);
                    if (target != null)
                    {
                        target.Alpha = activeIntroAlpha;
                        target.ImageDrawMode = 3u;
                    }
                }
                else
                {
                    activeIntroTimeline = null;
                    activeIntroStepIndex = 0;
                    activeIntroStepElapsed = 0.0;
                }
                return;
            }

            SkipIntro();
        }

        public void SkipIntro()
        {
            if (Mode != PregameScreenMode.Intro || IntroDone)
                return;

            StopMoviePlayback();
            introStates.Clear();
            activeIntroTimeline = null;
            IntroDone = true;
            IntroCompleted?.Invoke();
        }

        private void StepIntroTimeline(double dt)
        {
            if (activeIntroTimeline is not IntroFrameTimeline timeline)
                return;

            var target = root?.FindById(timeline.TargetElementId);
            var remaining = dt;
            while (activeIntroStepIndex < timeline.Steps.Length)
            {
                var step = timeline.Steps[activeIntroStepIndex];
                switch (step.Type)
                {
                    case MediaType.Image:
                        if (target != null)
                        {
                            if (step.File != 0)
                                target.ImageTextureId = step.File;
                            target.ImageDrawMode = 3u;
                            target.Visible = true;
                            target.Alpha = activeIntroAlpha;
                        }
                        activeIntroStepIndex++;
                        activeIntroStepElapsed = 0.0;
                        continue;

                    case MediaType.Movie:
                    {
                        if (activeMovie == null)
                        {
                            var moviePath = ResolveMoviePath(step.MovieFileName);
                            var loaded = AviCinepakMovie.TryLoad(moviePath);
                            if (loaded == null)
                            {
                                activeIntroStepIndex++;
                                activeIntroStepElapsed = 0.0;
                                continue;
                            }
                            activeMovie = loaded;
                            activeMovieElapsed = 0.0;
                            activeMovieLastFrame = -1;
                            activeMovieTargetElementId = timeline.TargetElementId;
                            if (loaded.HasAudio)
                                activeMovieAudioVoice = MovieAudioStart?.Invoke(
                                    loaded.AudioData,
                                    loaded.AudioFormatTag,
                                    loaded.AudioChannels,
                                    loaded.AudioSampleRate,
                                    loaded.AudioBitsPerSample) ?? -1;
                        }

                        var frameIndex = Math.Clamp((int)(activeMovieElapsed * activeMovie.Fps), 0, activeMovie.FrameCount - 1);
                        if (frameIndex != activeMovieLastFrame)
                        {
                            var rgba = activeMovie.DecodeFrame(frameIndex);
                            activeMovieLastFrame = frameIndex;
                            if (DynamicTextureUploader != null)
                                activeMovieTextureId = DynamicTextureUploader(activeMovieTextureId, activeMovie.Width, activeMovie.Height, rgba);
                            if (target != null)
                            {
                                target.ImageTextureId = activeMovieTextureId;
                                target.ImageDrawMode = 3u;
                                target.Visible = true;
                                target.Alpha = 1f;
                            }
                        }

                        activeMovieElapsed += remaining;
                        if (activeMovieElapsed >= activeMovie.DurationSeconds)
                        {
                            StopMoviePlayback();
                            activeIntroStepIndex++;
                            activeIntroStepElapsed = 0.0;
                            remaining = 0.0;
                            continue;
                        }
                        return;
                    }

                    case MediaType.Sound:
                        // Route intro audio through UiSoundTriggered -> AudioCategory.Interface so user volume/mute settings apply.
                        if (step.File != 0 || step.SoundType != 0)
                            UiSoundTriggered?.Invoke(step.File, step.SoundType);
                        activeIntroStepIndex++;
                        activeIntroStepElapsed = 0.0;
                        continue;

                    case MediaType.Pause:
                    {
                        var dur = step.Duration;
                        if (target != null)
                            target.Alpha = activeIntroAlpha;
                        if (dur <= 0f)
                        {
                            activeIntroStepIndex++;
                            activeIntroStepElapsed = 0.0;
                            continue;
                        }
                        var need = dur - activeIntroStepElapsed;
                        if (remaining >= need)
                        {
                            remaining -= need;
                            activeIntroStepIndex++;
                            activeIntroStepElapsed = 0.0;
                            continue;
                        }
                        activeIntroStepElapsed += remaining;
                        return;
                    }

                    case MediaType.Fade:
                    {
                        var dur = step.Duration;
                        if (dur <= 0f)
                        {
                            activeIntroAlpha = step.EndAlpha;
                            if (target != null)
                                target.Alpha = activeIntroAlpha;
                            activeIntroStepIndex++;
                            activeIntroStepElapsed = 0.0;
                            continue;
                        }
                        var need = dur - activeIntroStepElapsed;
                        if (remaining >= need)
                        {
                            remaining -= need;
                            activeIntroAlpha = step.EndAlpha;
                            if (target != null)
                                target.Alpha = activeIntroAlpha;
                            activeIntroStepIndex++;
                            activeIntroStepElapsed = 0.0;
                            continue;
                        }
                        activeIntroStepElapsed += remaining;
                        var t = Math.Clamp((float)(activeIntroStepElapsed / dur), 0f, 1f);
                        activeIntroAlpha = step.StartAlpha + (step.EndAlpha - step.StartAlpha) * t;
                        if (target != null)
                        {
                            target.ImageDrawMode = 3u;
                            target.Alpha = activeIntroAlpha;
                        }
                        return;
                    }

                    case MediaType.Message:
                        AdvanceIntroFrame();
                        return;

                    default:
                        activeIntroStepIndex++;
                        activeIntroStepElapsed = 0.0;
                        continue;
                }
            }

            if (target != null)
                target.Alpha = activeIntroAlpha;
        }

        private string ResolveMoviePath(string fileName)
        {
            if (string.IsNullOrWhiteSpace(fileName))
                return null;

            if (Path.IsPathRooted(fileName) && File.Exists(fileName))
                return fileName;

            if (!string.IsNullOrWhiteSpace(mediaDirectory))
            {
                var candidate = Path.Combine(mediaDirectory, fileName);
                if (File.Exists(candidate))
                    return candidate;
            }

            var baseCandidate = Path.Combine(AppContext.BaseDirectory, fileName);
            return File.Exists(baseCandidate) ? baseCandidate : null;
        }

        private void LoadIntroStates()
        {
            introStates.Clear();
            introTimelines.Clear();
            activeIntroTimeline = null;
            if (DatManager.LanguageDat == null || !DatManager.LanguageDat.AllFiles.ContainsKey(LayoutIntro))
                return;

            var layout = DatManager.LanguageDat.ReadFromDat<LayoutDesc>(LayoutIntro);
            if (layout == null || !TryFindDesc(layout, IntroRootId, out var desc))
                return;

            var orderedStates = new List<uint>();
            if (TryFindProperty(desc, layout, IntroStatesPropId, out var prop)
                && prop.PropertyType == BasePropertyType.Array && prop.ValueArray != null)
            {
                foreach (var item in prop.ValueArray)
                    if (item.ValueEnum != 0)
                        orderedStates.Add(item.ValueEnum);
                    else if (item.ValueInt != 0)
                        orderedStates.Add((uint)item.ValueInt);
            }
            if (orderedStates.Count == 0)
                foreach (var stId in desc.States.Keys)
                    if (stId != 0)
                        orderedStates.Add(stId);

            foreach (var stateId in orderedStates)
            {
                if (TryBuildIntroTimeline(desc, stateId, out var timeline, out var unplayableMovieOnly))
                {
                    // Skip Movie-only states when the referenced .avi file is not present on disk.
                    if (unplayableMovieOnly)
                        continue;
                    introTimelines[stateId] = timeline;
                }
                introStates.Enqueue(stateId);
            }
        }

        private bool TryBuildIntroTimeline(ElementDesc rootDesc, uint stateId, out IntroFrameTimeline timeline, out bool unplayableMovieOnly)
        {
            foreach (var child in rootDesc.Children.Values)
            {
                if (!child.States.TryGetValue(stateId, out var st) || st.Media == null || st.Media.Count == 0)
                    continue;

                var steps = new List<IntroMediaStep>(st.Media.Count);
                var hasMovie = false;
                var hasPlayableMedia = false;
                foreach (var m in st.Media)
                {
                    if (m.Type == MediaType.Movie)
                    {
                        hasMovie = true;
                        var resolved = ResolveMoviePath(m.FileName);
                        if (resolved != null)
                        {
                            hasPlayableMedia = true;
                            steps.Add(new IntroMediaStep(MediaType.Movie, 0u, 0u, 0f, 1f, 1f, resolved));
                        }
                        continue;
                    }
                    if (m.Type == MediaType.Image || m.Type == MediaType.Sound || m.Type == MediaType.Animation)
                        hasPlayableMedia = true;
                    var dur = m.Type == MediaType.Pause
                        ? (m.MinDuration > 0f ? m.MinDuration : Math.Max(0f, m.Duration))
                        : Math.Max(0f, m.Duration);
                    steps.Add(new IntroMediaStep(
                        m.Type,
                        m.File,
                        m.SType,
                        dur,
                        Math.Clamp(m.StartAlpha, 0f, 1f),
                        Math.Clamp(m.EndAlpha, 0f, 1f)));
                }
                unplayableMovieOnly = hasMovie && !hasPlayableMedia;
                timeline = new IntroFrameTimeline(child.ElementId, steps.ToArray());
                return true;
            }

            timeline = default;
            unplayableMovieOnly = false;
            return false;
        }

        public void RequestExitConfirmation()
        {
            if (HasActiveModal)
                return;

            var prompt = GetRetailString(StrConfirmExit, "Are you sure you want to leave?");
            dialog.ShowConfirm("Exit Asheron's Call", prompt, () => ExitRequested?.Invoke());
        }

        /// <summary>
        /// Opens the retail typed-DELETE confirmation prompt for <paramref name="slot"/>.
        /// </summary>
        public void BeginDeleteConfirmation(CharacterSlotInfo slot)
        {
            var warning = FormatDeleteWarning(slot.Name);
            var requiredWord = GetRetailString(StrDeleteWord, "DELETE");
            dialog.ShowTextInputConfirm("Confirm Character Deletion", warning, requiredWord, () => DeleteCharacterRequested?.Invoke(slot));
        }

        /// <summary>
        /// Shows a modal message dialog (used for CharacterError, delete/create failures, and notices).
        /// </summary>
        public void ShowDialog(string title, string message, Action onDismiss = null)
        {
            dialog.ShowMessage(title, message, onDismiss);
        }

        /// <summary>
        /// Shows the retail non-dismissible Wait dialog (e.g. "Entering World" or "Please Wait").
        /// </summary>
        public void ShowWait(string message = null)
        {
            var text = string.IsNullOrWhiteSpace(message) ? GetRetailString(StrPleaseWait, "Please Wait") : message;
            dialog.ShowWait(text);
        }

        public void DismissModal()
        {
            dialog.Dismiss(invokeCancel: true);
        }

        /// <summary>
        /// Formats remaining character-deletion wait seconds cleanly (H:MM:SS or MM:SS).
        /// </summary>
        public static string FormatDeleteCountdown(uint seconds)
        {
            if (seconds == 0)
                return string.Empty;

            var hours = seconds / 3600;
            var mins = (seconds % 3600) / 60;
            var secs = seconds % 60;
            return hours > 0 ? $"{hours}:{mins:D2}:{secs:D2}" : $"{mins}:{secs:D2}";
        }

        /// <summary>
        /// Retail gmCharacterManagementUI::RebuildCharacterList row height formula: max(H / max(allowed, count), H / 0x14).
        /// </summary>
        public static int ComputeCharRowHeight(int listHeight, int allowedSlots, int numCharacters)
        {
            var floor = listHeight / MinRowDivisor;
            var divisor = Math.Max(allowedSlots, numCharacters);
            if (divisor <= 0)
                return floor;
            return Math.Max(listHeight / divisor, floor);
        }

        public void Layout(int width, int height)
        {
            viewportWidth = Math.Max(1, width);
            viewportHeight = Math.Max(1, height);
            root.Layout(new UiRect(0, 0, viewportWidth, viewportHeight), designWidth, designHeight);
        }

        public void BuildDrawList(UiDrawList list, Func<uint, (int Width, int Height)> getTextureSize, Func<uint, UiFont> fontResolver = null, Func<ItemIconSpec, uint> iconResolver = null)
        {
            list.Clear();
            if (connectMeterEl != null)
                connectMeterEl.FillFraction = Math.Clamp(ConnectProgress, 0f, 1f);
            if (patchMeterEl != null)
                patchMeterEl.FillFraction = Math.Clamp(PatchProgress, 0f, 1f);
            if (statusTextEl != null && (Mode != PregameScreenMode.Login || useCustomConnectMessage || !RetailLayoutsLoaded))
                statusTextEl.Text = statusMessage;
            if (patchTextEl != null && !string.IsNullOrEmpty(PatchStatusMessage))
                patchTextEl.Text = PatchStatusMessage;
            if (worldNameEl != null)
                worldNameEl.Text = WorldName;

            SyncAllButtonStates();
            Layout(viewportWidth, viewportHeight);

            UiFont ResolveFont(uint id)
            {
                if (fontResolver != null)
                    return fontResolver(id);

                if (!fonts.TryGetValue(id, out var font))
                    fonts[id] = font = UiFont.LoadFromDat(id, getTextureSize);
                return font;
            }

            currentFontResolver = ResolveFont;
            var fullClip = new UiRect(0, 0, viewportWidth, viewportHeight);
            root.EmitDraws(list, getTextureSize, ResolveFont, fullClip);

            if (showingCredits)
                DrawCreditsOverlay(list, getTextureSize, ResolveFont, fullClip);

            if (!HasActiveModal && !showingCredits && !string.IsNullOrEmpty(ActiveTooltipText))
                HudController.DrawTooltipBox(list, ResolveFont(DefaultFontId), ActiveTooltipText, lastMouseX, lastMouseY, viewportWidth, viewportHeight, fullClip);

            if (HasActiveModal)
                dialog.Draw(list, viewportWidth, viewportHeight, getTextureSize, ResolveFont, fullClip);
        }

        private void SyncAllButtonStates()
        {
            if (Mode == PregameScreenMode.CharacterSelect)
            {
                var hasSel = SelectedCharacter is CharacterSlotInfo;
                var pendingDelete = hasSel && SelectedCharacter.Value.PendingDelete;
                var canCreate = sortedCharacters.Count < NumAllowedCharacters;

                if (enterBtnEl != null)
                    enterBtnEl.SyncButtonState(hasSel && !pendingDelete, hoveredBtnEl == enterBtnEl, pressedBtnEl == enterBtnEl);
                if (createBtnEl != null)
                    createBtnEl.SyncButtonState(canCreate, hoveredBtnEl == createBtnEl, pressedBtnEl == createBtnEl);
                if (restoreBtnEl != null)
                {
                    restoreBtnEl.Visible = pendingDelete;
                    restoreBtnEl.SyncButtonState(pendingDelete, hoveredBtnEl == restoreBtnEl, pressedBtnEl == restoreBtnEl);
                }
                if (deleteBtnEl != null)
                {
                    deleteBtnEl.Visible = !pendingDelete;
                    deleteBtnEl.SyncButtonState(hasSel && !pendingDelete, hoveredBtnEl == deleteBtnEl, pressedBtnEl == deleteBtnEl);
                }
                if (creditsBtnEl != null)
                    creditsBtnEl.SyncButtonState(true, hoveredBtnEl == creditsBtnEl, pressedBtnEl == creditsBtnEl);
                if (exitBtnEl != null)
                    exitBtnEl.SyncButtonState(true, hoveredBtnEl == exitBtnEl, pressedBtnEl == exitBtnEl);
                return;
            }

            if (exitBtnEl != null)
                exitBtnEl.SyncButtonState(true, hoveredBtnEl == exitBtnEl, pressedBtnEl == exitBtnEl);
        }

        private void DrawCreditsOverlay(UiDrawList list, Func<uint, (int Width, int Height)> getTextureSize, Func<uint, UiFont> resolveFont, UiRect fullClip)
        {
            list.AddSolid(fullClip, UiColor.Black, fullClip);

            var lines = EnsureCreditsLoaded(creditsLoadedAlternate);
            var font = resolveFont(creditsFontId) ?? resolveFont(DefaultFontId);
            if (font == null)
                return;

            // Render retail scrolling concept-art picture column once without looping (gmCreditsUI::ScrollPictures).
            if (creditsPictureFieldEl != null && creditsPictures != null && creditsPictures.Length > 0)
            {
                creditsPictureFieldEl.Layout(fullClip, creditsDesignWidth, creditsDesignHeight);
                var picArea = creditsPictureFieldEl.Bounds.Intersect(fullClip);
                if (!picArea.IsEmpty)
                {
                    var y = picArea.Bottom - (int)creditsScrollOffset;
                    for (var i = 0; i < creditsPictures.Length && y < picArea.Bottom; i++)
                    {
                        var (tw, th) = getTextureSize(creditsPictures[i]);
                        if (tw <= 0 || th <= 0)
                            (tw, th) = (picArea.Width, Math.Max(120, picArea.Width * 3 / 4));
                        var drawW = Math.Min(tw, picArea.Width);
                        var drawH = tw > 0 ? Math.Max(1, (int)MathF.Round(th * (drawW / (float)tw))) : th;
                        if (y + drawH > picArea.Y)
                        {
                            var px = picArea.X + Math.Max(0, (picArea.Width - drawW) / 2);
                            list.AddImage(creditsPictures[i], new UiRect(px, y, drawW, drawH), new Vector4(0f, 0f, 1f, 1f), UiColor.White, picArea);
                        }
                        y += drawH + 1;
                    }
                }
            }

            UiRect textArea;
            if (creditsTextFieldEl != null)
            {
                creditsTextFieldEl.Layout(fullClip, creditsDesignWidth, creditsDesignHeight);
                textArea = creditsTextFieldEl.Bounds.Intersect(fullClip);
                if (textArea.Width < 120 || textArea.Height < 120)
                    textArea = new UiRect(40, 24, Math.Max(0, viewportWidth - 80), Math.Max(0, viewportHeight - 48));
            }
            else
                textArea = new UiRect(40, 24, Math.Max(0, viewportWidth - 80), Math.Max(0, viewportHeight - 48));

            var textClip = textArea;
            var lineH = Math.Max(20, font.LineHeight + 5);
            var yCursor = textClip.Bottom - (int)creditsScrollOffset;
            var startY = yCursor;
            var gold = new UiColor(245, 220, 150, 255);

            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                if (string.IsNullOrEmpty(line))
                {
                    yCursor += lineH;
                    continue;
                }

                var (_, measuredH) = font.Measure(line, textClip.Width, oneLine: false);
                var rowH = Math.Max(lineH, measuredH + 4);
                if (yCursor + rowH >= textClip.Y && yCursor < textClip.Bottom)
                {
                    var color = i == 0 || i == 4 ? gold : creditsTextColor;
                    font.EmitText(list, line, textClip.X, yCursor, textClip.Width, color, UiColor.Black, textClip, horizontalJustification: creditsHJust, oneLine: false);
                }
                yCursor += rowH;
            }

            // Retail gmCreditsUI::Initialize speed from element property 0x10000004: (contentH / chunks + fieldH) / speedProp.
            var contentH = Math.Max(lineH, yCursor - startY);
            if (creditsSpeedProp > 0.01)
                creditsPixelsPerSecond = Math.Clamp((contentH / (double)Math.Max(1, creditsChunkCount) + textClip.Height) / creditsSpeedProp, 12.0, 200.0);

            // Auto-close once the full credits roll has scrolled past the top (retail gmCreditsUI::ScrollText).
            if (yCursor < textClip.Y - lineH)
                HideCredits();
        }

        public bool ContainsPoint(int x, int y) => HasActiveModal || showingCredits || root?.HitTest(x, y) != null;

        public void HandleMouseMove(int x, int y)
        {
            if (x != lastMouseX || y != lastMouseY)
            {
                hoverIdleSeconds = 0.0;
                ActiveTooltipText = null;
            }
            lastMouseX = x;
            lastMouseY = y;
            if (HasActiveModal)
            {
                hoveredBtnEl = null;
                dialog.HandleMouseMove(x, y);
                return;
            }

            if (showingCredits)
            {
                hoveredBtnEl = null;
                return;
            }

            hoveredBtnEl = FindInteractiveButtonAt(x, y);
        }

        public bool HandleMouseDown(int x, int y)
        {
            lastMouseX = x;
            lastMouseY = y;
            hoverIdleSeconds = 0.0;
            ActiveTooltipText = null;
            if (HasActiveModal)
                return dialog.HandleMouseDown(x, y);

            if (showingCredits)
            {
                HideCredits();
                return true;
            }

            if (Mode == PregameScreenMode.Intro)
            {
                AdvanceIntroFrame();
                return true;
            }

            var hit = root.HitTest(x, y);
            if (hit == null)
                return false;

            var btn = FindButtonAncestor(hit);
            if (btn != null)
            {
                if (!btn.Enabled)
                    return true;

                pressedBtnEl = btn;
                hoveredBtnEl = btn;
                foreach (var (tableOrWaveId, soundType) in btn.GetPressSounds())
                    UiSoundTriggered?.Invoke(tableOrWaveId, soundType);
                return true;
            }

            foreach (var (tableOrWaveId, soundType) in hit.GetPressSounds())
                UiSoundTriggered?.Invoke(tableOrWaveId, soundType);

            if (hit == charListEl && sortedCharacters.Count > 0)
            {
                var rowH = ComputeCharRowHeight(charListEl.Bounds.Height, NumAllowedCharacters, sortedCharacters.Count);
                if (rowH > 0)
                {
                    var idx = (y - charListEl.Bounds.Y) / rowH;
                    if (idx >= 0 && idx < sortedCharacters.Count)
                    {
                        var nowTicks = Environment.TickCount64;
                        var isDoubleClick = idx == lastClickedRowIndex && nowTicks - lastRowClickTicks <= 450;
                        lastClickedRowIndex = idx;
                        lastRowClickTicks = nowTicks;
                        SelectedRowIndex = idx;
                        if (isDoubleClick && !sortedCharacters[idx].PendingDelete)
                            EnterWorldRequested?.Invoke(sortedCharacters[idx]);
                    }
                }
            }

            return hit != root;
        }

        public void HandleMouseUp()
        {
            if (HasActiveModal)
            {
                pressedBtnEl = null;
                dialog.HandleMouseUp(lastMouseX, lastMouseY);
                return;
            }

            var released = pressedBtnEl;
            pressedBtnEl = null;
            if (released != null && released.Enabled && FindInteractiveButtonAt(lastMouseX, lastMouseY) == released)
                released.Clicked?.Invoke(released);
        }

        public bool HandleScroll(int x, int y, int delta) => false;

        public bool HandleChar(char c)
        {
            if (HasActiveModal)
                return dialog.HandleChar(c);

            if (showingCredits)
            {
                HideCredits();
                return true;
            }

            if (Mode == PregameScreenMode.CharacterSelect)
            {
                if (c == '\x1B')
                {
                    RequestExitConfirmation();
                    return true;
                }
                if (c == '\x1E' && sortedCharacters.Count > 0)
                {
                    SelectedRowIndex = SelectedRowIndex <= 0 ? sortedCharacters.Count - 1 : SelectedRowIndex - 1;
                    return true;
                }
                if (c == '\x1F' && sortedCharacters.Count > 0)
                {
                    SelectedRowIndex = (SelectedRowIndex + 1) % sortedCharacters.Count;
                    return true;
                }
                if ((c == '\r' || c == '\n') && SelectedCharacter is CharacterSlotInfo sel && !sel.PendingDelete)
                {
                    EnterWorldRequested?.Invoke(sel);
                    return true;
                }
            }
            else if (Mode == PregameScreenMode.Disconnected)
            {
                if (c == '\x1B' || c == '\r' || c == '\n')
                {
                    ExitRequested?.Invoke();
                    return true;
                }
            }
            else if (Mode == PregameScreenMode.Intro)
            {
                if (c == '\x1B')
                    SkipIntro();
                else
                    AdvanceIntroFrame();
                return true;
            }
            else if (Mode == PregameScreenMode.Login && c == '\x1B')
            {
                ExitRequested?.Invoke();
                return true;
            }

            return false;
        }

        private UiElement FindInteractiveButtonAt(int x, int y)
        {
            var hit = root?.HitTest(x, y);
            return hit != null ? FindButtonAncestor(hit) : null;
        }

        private UiElement FindButtonAncestor(UiElement el)
        {
            for (var cur = el; cur != null; cur = cur.Parent)
                if (interactiveButtons.Contains(cur))
                    return cur;
            return null;
        }

        private void DrawCharacterRows(UiElement el, UiDrawList list, UiRect clip)
        {
            // Retail character list row template 0x100003A5 -> 0x1000047F: Font 0x40000009, color 0xFFFFF2CC, marginLeft=6, vJust=4 (top), no outline.
            var font = currentFontResolver?.Invoke(0x40000009u) ?? currentFontResolver?.Invoke(DefaultFontId);
            var rowH = ComputeCharRowHeight(el.Bounds.Height, NumAllowedCharacters, sortedCharacters.Count);
            if (rowH <= 0)
                return;

            var textColor = new UiColor(255, 242, 204, 255);
            // Retail gmCharacterManagementUI renders characters pending deletion in red (0xFFFF0000).
            var deletedColor = new UiColor(255, 0, 0, 255);
            for (var i = 0; i < sortedCharacters.Count; i++)
            {
                var y = el.Bounds.Y + i * rowH;
                if (y >= el.Bounds.Bottom)
                    break;

                if (i == SelectedRowIndex)
                {
                    var bodyH = Math.Max(0, rowH - 8);
                    list.AddImage(RowSelectedTopId, new UiRect(el.Bounds.X, y, el.Bounds.Width, Math.Min(4, rowH)), new System.Numerics.Vector4(0f, 0f, 1f, 1f), UiColor.White, clip);
                    if (bodyH > 0)
                        list.AddImage(RowSelectedBodyId, new UiRect(el.Bounds.X, y + 4, el.Bounds.Width, bodyH), new System.Numerics.Vector4(0f, 0f, 1f, 1f), UiColor.White, clip);
                    if (rowH >= 8)
                        list.AddImage(RowSelectedBottomId, new UiRect(el.Bounds.X, y + rowH - 4, el.Bounds.Width, 4), new System.Numerics.Vector4(0f, 0f, 1f, 1f), UiColor.White, clip);
                }

                var pending = sortedCharacters[i].PendingDelete;
                var label = pending
                    ? (sortedCharacters[i].SecondsGreyedOut > 1
                        ? $"{sortedCharacters[i].Name} ({FormatDeleteCountdown(sortedCharacters[i].SecondsGreyedOut)})"
                        : $"{sortedCharacters[i].Name} (Deleted)")
                    : sortedCharacters[i].Name;
                font?.EmitText(list, label, el.Bounds.X + 6, y, Math.Max(0, el.Bounds.Width - 6), pending ? deletedColor : textColor, null, clip, oneLine: true);
            }
        }
    }
}
