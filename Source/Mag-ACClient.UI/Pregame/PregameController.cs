using System;
using System.Collections.Generic;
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
    public sealed class PregameController : IUiScreen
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

        private const uint CreditsTextFieldId = 0x10000390u;
        private const uint CreditsPictureFieldId = 0x10000393u;
        private const uint CreditsTextElemPropId = 0x10000002u;
        private const uint CreditsTableDidPropId = 0x10000003u;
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

        private static readonly string CreditsDismissHint =
            "Click anywhere or press Escape to return to Character Select.";

        private readonly Dictionary<uint, UiFont> fonts = new Dictionary<uint, UiFont>();
        private readonly List<CharacterSlotInfo> sortedCharacters = new List<CharacterSlotInfo>();
        private readonly List<UiElement> interactiveButtons = new List<UiElement>();
        private readonly Queue<uint> introStates = new Queue<uint>();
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
        private UiRect reconnectBtnRect;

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
        public Action ReconnectRequested { get; set; }
        public Action IntroCompleted { get; set; }
        public Action<uint, uint> UiSoundTriggered { get; set; }
        public int RemainingIntroFrames => introStates.Count;
        public bool IntroDone { get; private set; }

        public PregameController(PregameScreenMode mode, bool loadRetailLayouts = true)
        {
            Mode = mode;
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
        public void SetPatchState(DataPatchPhase phase, long completedBytes = 0, long totalBytes = 0, int queuePosition = 0)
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
                    PatchStatusMessage = FormatPatchProgressMessage(pct, totalKb);
                    break;
                case DataPatchPhase.Done:
                    PatchProgress = 1f;
                    PatchStatusMessage = GetRetailString(StrPatchingDone, "Patching Done!");
                    break;
                case DataPatchPhase.Error:
                    PatchStatusMessage = "DAT update error.";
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
            RegisterButton(creditsBtnEl, ShowCredits);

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

            if (showingCredits)
                creditsScrollOffset += dt * 28.0;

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

        public IReadOnlyList<string> CreditsLines => EnsureCreditsLoaded();

        public void ShowCredits()
        {
            if (Mode != PregameScreenMode.CharacterSelect || HasActiveModal)
                return;

            EnsureCreditsLoaded();
            showingCredits = true;
            creditsScrollOffset = 0.0;
        }

        public void HideCredits()
        {
            showingCredits = false;
            creditsScrollOffset = 0.0;
        }

        private string[] EnsureCreditsLoaded()
        {
            if (creditsLoaded && creditsLines != null)
                return creditsLines;

            creditsLoaded = true;
            var lines = new List<string>(CreditsIntroHeader);
            var pics = new List<uint>();

            // Retail gmCreditsUI::gmCreditsUI / Initialize (0x004E70A0 / 0x004E7310): resolve layout enum 0x10000004 via DidMapper 0x2500000E (fallback 0x21000003), then read text/picture fields & ID_Credits1..N.
            var creditsLayoutId = ResolveCreditsLayoutDid();
            if (DatManager.LanguageDat != null && creditsLayoutId != 0 && DatManager.LanguageDat.AllFiles.ContainsKey(creditsLayoutId))
            {
                var layout = DatManager.LanguageDat.ReadFromDat<LayoutDesc>(creditsLayoutId);
                if (layout != null)
                {
                    creditsDesignWidth = layout.DisplayWidth > 0 ? layout.DisplayWidth : 800;
                    creditsDesignHeight = layout.DisplayHeight > 0 ? layout.DisplayHeight : 600;

                    if (TryFindDesc(layout, CreditsPictureFieldId, out var picDesc))
                    {
                        creditsPictureFieldEl = UiElement.FromElementDesc(picDesc, layout);
                        if (TryFindProperty(picDesc, layout, CreditsPicturesPropId, out var picProp)
                            && picProp.PropertyType == BasePropertyType.Array && picProp.ValueArray != null)
                            foreach (var item in picProp.ValueArray)
                                if (item.ValueDataFile != 0)
                                    pics.Add(item.ValueDataFile);
                    }

                    if (TryFindDesc(layout, CreditsTextFieldId, out var textFieldDesc))
                    {
                        creditsTextFieldEl = UiElement.FromElementDesc(textFieldDesc, layout);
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
                                AppendRetailCreditChunks(tableDid, lines);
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
                        AppendRetailCreditChunks(fileId, lines);
                        break;
                    }
            }

            creditsPictures = pics.ToArray();
            creditsLines = lines.ToArray();
            return creditsLines;
        }

        private static void AppendRetailCreditChunks(uint tableDid, List<string> lines)
        {
            var sb = new StringBuilder();
            for (var i = 1; i <= 500; i++)
            {
                var hash = CharGenController.ComputeRetailStringHash($"ID_Credits{i}");
                var chunk = UiElement.ResolveStringTableText(tableDid, hash, null);
                if (chunk == null)
                    break;
                sb.Append(chunk);
            }

            if (sb.Length > 0)
            {
                lines.Add(string.Empty);
                lines.Add(string.Empty);
                var normalized = sb.ToString().Replace("\r\n", "\n").Replace('\r', '\n');
                foreach (var rawLine in normalized.Split('\n'))
                    lines.Add(rawLine);
            }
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

        public void AdvanceIntroFrame()
        {
            if (Mode != PregameScreenMode.Intro || IntroDone)
                return;

            if (introStates.Count > 0)
            {
                var nextState = introStates.Dequeue();
                if (root != null && root.HasState(nextState))
                    root.SetState(nextState);
                return;
            }

            SkipIntro();
        }

        public void SkipIntro()
        {
            if (Mode != PregameScreenMode.Intro || IntroDone)
                return;

            introStates.Clear();
            IntroDone = true;
            IntroCompleted?.Invoke();
        }

        private void LoadIntroStates()
        {
            introStates.Clear();
            if (DatManager.LanguageDat == null || !DatManager.LanguageDat.AllFiles.ContainsKey(LayoutIntro))
                return;

            var layout = DatManager.LanguageDat.ReadFromDat<LayoutDesc>(LayoutIntro);
            if (layout == null || !TryFindDesc(layout, IntroRootId, out var desc))
                return;

            if (TryFindProperty(desc, layout, IntroStatesPropId, out var prop)
                && prop.PropertyType == BasePropertyType.Array && prop.ValueArray != null)
            {
                foreach (var item in prop.ValueArray)
                    if (item.ValueEnum != 0)
                        introStates.Enqueue(item.ValueEnum);
                    else if (item.ValueInt != 0)
                        introStates.Enqueue((uint)item.ValueInt);
            }
            if (introStates.Count == 0)
                foreach (var stId in desc.States.Keys)
                    if (stId != 0)
                        introStates.Enqueue(stId);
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

        public string FormatStarterTownName(string datName) => datName;

        public int PickRandomHeritage(int totalHeritages, Func<int, int> nextInt)
        {
            var count = Math.Max(1, totalHeritages);
            return 1 + Math.Clamp(nextInt(count), 0, count - 1);
        }

        public bool ShouldShowChargenSkillBonusText => true;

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

            reconnectBtnRect = default;
            if (Mode == PregameScreenMode.Disconnected && ReconnectRequested != null && !HasActiveModal)
                DrawReconnectButton(list, ResolveFont(DefaultFontId), fullClip);

            if (!string.IsNullOrWhiteSpace(WorldAnnouncement) && !showingCredits)
            {
                var font = ResolveFont(DefaultFontId);
                var barH = Math.Max(22, (font?.LineHeight ?? 14) + 8);
                var barRect = new UiRect(12, viewportHeight - barH - 10, Math.Max(0, viewportWidth - 24), barH);
                list.AddSolid(barRect, new UiColor(12, 14, 22, 210), fullClip);
                font?.EmitText(list, WorldAnnouncement, barRect.X + 8, barRect.Y + 4, Math.Max(0, barRect.Width - 16), new UiColor(240, 220, 150, 255), null, barRect, oneLine: true);
            }

            if (showingCredits)
                DrawCreditsOverlay(list, getTextureSize, ResolveFont, fullClip);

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

        private void DrawReconnectButton(UiDrawList list, UiFont font, UiRect fullClip)
        {
            var btnW = 132;
            var btnH = 30;
            var panel = root?.FindById(0x10000333u);
            var bx = panel != null && !panel.Bounds.IsEmpty
                ? panel.Bounds.X + (panel.Bounds.Width - btnW) / 2
                : (viewportWidth - btnW) / 2;
            var by = panel != null && !panel.Bounds.IsEmpty
                ? Math.Min(viewportHeight - btnH - 16, panel.Bounds.Bottom + 12)
                : (viewportHeight / 2) + 80;
            reconnectBtnRect = new UiRect(bx, by, btnW, btnH);
            var hovered = reconnectBtnRect.Contains(lastMouseX, lastMouseY);
            list.AddSolid(reconnectBtnRect, hovered ? new UiColor(64, 78, 108, 240) : new UiColor(36, 44, 62, 235), fullClip);
            var border = new UiColor(168, 145, 92, 255);
            list.AddSolid(new UiRect(bx, by, btnW, 1), border, fullClip);
            list.AddSolid(new UiRect(bx, by + btnH - 1, btnW, 1), border, fullClip);
            list.AddSolid(new UiRect(bx, by, 1, btnH), border, fullClip);
            list.AddSolid(new UiRect(bx + btnW - 1, by, 1, btnH), border, fullClip);
            font?.EmitText(list, "Reconnect (R)", bx + 8, by + 7, btnW - 16, UiColor.White, UiColor.Black, reconnectBtnRect, horizontalJustification: 1u, oneLine: true);
        }

        private void DrawCreditsOverlay(UiDrawList list, Func<uint, (int Width, int Height)> getTextureSize, Func<uint, UiFont> resolveFont, UiRect fullClip)
        {
            list.AddSolid(fullClip, new UiColor(0, 0, 0, 245), fullClip);

            var lines = EnsureCreditsLoaded();
            var font = resolveFont(creditsFontId) ?? resolveFont(DefaultFontId);
            if (font == null)
                return;

            // Render retail scrolling concept-art picture column when LayoutCredits (0x21000003) defines m_pictureField.
            if (creditsPictureFieldEl != null && creditsPictures != null && creditsPictures.Length > 0)
            {
                creditsPictureFieldEl.Layout(fullClip, creditsDesignWidth, creditsDesignHeight);
                var picArea = creditsPictureFieldEl.Bounds.Intersect(fullClip);
                if (!picArea.IsEmpty)
                {
                    var totalPicH = 0;
                    var picSizes = new (int W, int H)[creditsPictures.Length];
                    for (var i = 0; i < creditsPictures.Length; i++)
                    {
                        var (tw, th) = getTextureSize(creditsPictures[i]);
                        if (tw <= 0 || th <= 0)
                            (tw, th) = (picArea.Width, Math.Max(120, picArea.Width * 3 / 4));
                        var drawW = Math.Min(tw, picArea.Width);
                        var drawH = tw > 0 ? Math.Max(1, (int)MathF.Round(th * (drawW / (float)tw))) : th;
                        picSizes[i] = (drawW, drawH);
                        totalPicH += drawH + 1;
                    }

                    if (totalPicH > 0)
                    {
                        var scrollPx = (int)creditsScrollOffset % totalPicH;
                        var y = picArea.Y + picArea.Height / 2 - scrollPx;
                        for (var pass = 0; pass < 2 && y < picArea.Bottom; pass++)
                        {
                            for (var i = 0; i < creditsPictures.Length && y < picArea.Bottom; i++)
                            {
                                var (dw, dh) = picSizes[i];
                                if (y + dh > picArea.Y)
                                {
                                    var px = picArea.X + Math.Max(0, (picArea.Width - dw) / 2);
                                    list.AddImage(creditsPictures[i], new UiRect(px, y, dw, dh), new Vector4(0f, 0f, 1f, 1f), UiColor.White, picArea);
                                }
                                y += dh + 1;
                            }
                        }
                    }
                }
            }

            UiRect textArea;
            if (creditsTextFieldEl != null)
            {
                creditsTextFieldEl.Layout(fullClip, creditsDesignWidth, creditsDesignHeight);
                textArea = creditsTextFieldEl.Bounds.Intersect(fullClip);
                if (textArea.Width < 120 || textArea.Height < 120)
                    textArea = new UiRect(40, 24, Math.Max(0, viewportWidth - 80), Math.Max(0, viewportHeight - 68));
            }
            else
                textArea = new UiRect(40, 24, Math.Max(0, viewportWidth - 80), Math.Max(0, viewportHeight - 68));

            var hintH = Math.Max(22, font.LineHeight + 8);
            var textClip = new UiRect(textArea.X, textArea.Y, textArea.Width, Math.Max(0, Math.Min(textArea.Height, viewportHeight - textArea.Y - hintH - 6)));
            var lineH = Math.Max(20, font.LineHeight + 5);
            var yCursor = textClip.Y + (int)(textClip.Height * 0.42f) - (int)creditsScrollOffset;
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
                    var isTitle = i == 0 || i == 4;
                    var color = isTitle ? gold : creditsTextColor;
                    font.EmitText(list, line, textClip.X, yCursor, textClip.Width, color, UiColor.Black, textClip, horizontalJustification: creditsHJust, oneLine: false);
                }
                yCursor += rowH;
            }

            // Auto-close once the full credits roll has scrolled past the top (retail gmCreditsUI::ScrollText).
            if (yCursor < textClip.Y - lineH)
                HideCredits();

            var hintFont = resolveFont(DefaultFontId) ?? font;
            var hintRect = new UiRect(20, viewportHeight - hintH - 4, Math.Max(0, viewportWidth - 40), hintH);
            hintFont.EmitText(list, CreditsDismissHint, hintRect.X, hintRect.Y + 3, hintRect.Width, new UiColor(175, 175, 185, 220), UiColor.Black, fullClip, horizontalJustification: 1u, oneLine: true);
        }

        public bool ContainsPoint(int x, int y) => HasActiveModal || showingCredits || reconnectBtnRect.Contains(x, y) || root?.HitTest(x, y) != null;

        public void HandleMouseMove(int x, int y)
        {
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

            if (Mode == PregameScreenMode.Disconnected && ReconnectRequested != null && reconnectBtnRect.Contains(x, y))
            {
                ReconnectRequested.Invoke();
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
                if (c == '\x1B' || c == '\r' || c == '\n' || c == ' ')
                {
                    HideCredits();
                    return true;
                }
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
                if ((c == 'r' || c == 'R') && ReconnectRequested != null)
                {
                    ReconnectRequested.Invoke();
                    return true;
                }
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
