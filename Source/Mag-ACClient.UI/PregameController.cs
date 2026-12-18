using System;
using System.Collections.Generic;
using System.Linq;

using Mag_ACClient.Assets;

namespace Mag_ACClient.UI
{
    public enum PregameScreenMode
    {
        Login = 0,
        CharacterSelect = 1,
        Disconnected = 2
    }

    public readonly record struct CharacterSlotInfo(uint CharacterId, string Name, int WireSlot, uint SecondsGreyedOut = 0);

    /// <summary>
    /// Mounts and drives retail pre-game DAT layouts: Login/Splash (0x21000000), Character Select (0x21000004), and Disconnected (0x21000002),
    /// plus CustomDM character-generation rule helpers.
    /// </summary>
    public sealed class PregameController : IUiScreen
    {
        public const uint LayoutLogin = 0x21000000u;
        public const uint LayoutDisconnected = 0x21000002u;
        public const uint LayoutCharSelect = 0x21000004u;
        public const uint DefaultFontId = 0x40000000u;

        // Top-level screen roots (ignoring sibling template elements 0x10000422 in Login and 0x100003A5 in CharSelect).
        private const uint LoginRootId = 0x1000041Au;
        private const uint LoginCancelBtnId = 0x1000041Cu;
        private const uint LoginConnectMeterId = 0x1000041Eu;
        private const uint LoginPatchMeterId = 0x1000041Fu;
        private const uint LoginConnectTextId = 0x10000420u;
        private const uint LoginPatchTextId = 0x10000421u;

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
        private const uint CharSelectExitBtnId = 0x100003A4u;

        // Selected row highlight art from retail template 0x21000004:0x100003A5 (base 0x21000042:0x10000488).
        private const uint RowSelectedTopId = 0x06005EA7u;
        private const uint RowSelectedBodyId = 0x06005EA9u;
        private const uint RowSelectedBottomId = 0x06005EABu;
        private const int MinRowDivisor = 0x14;

        private readonly Dictionary<uint, UiFont> fonts = new Dictionary<uint, UiFont>();
        private readonly List<CharacterSlotInfo> sortedCharacters = new List<CharacterSlotInfo>();
        private UiElement root;
        private int designWidth = 800;
        private int designHeight = 600;
        private int viewportWidth = 800;
        private int viewportHeight = 600;
        private int lastClickedRowIndex = -1;
        private long lastRowClickTicks;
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

        public ClientFeatureFlags Flags { get; }
        public PregameScreenMode Mode { get; }
        public bool RetailLayoutsLoaded { get; }
        public string WorldName { get; set; } = "Dereth";
        public string StatusMessage { get; set; } = "Connected!";
        public string PatchStatusMessage { get; set; } = "Update progress";
        public float ConnectProgress { get; set; } = 1f;
        public float PatchProgress { get; set; }
        public int NumAllowedCharacters { get; set; } = 11;
        public int SelectedRowIndex { get; set; } = -1;
        public IReadOnlyList<CharacterSlotInfo> SortedCharacters => sortedCharacters;
        public CharacterSlotInfo? SelectedCharacter =>
            SelectedRowIndex >= 0 && SelectedRowIndex < sortedCharacters.Count ? sortedCharacters[SelectedRowIndex] : null;

        public Action<CharacterSlotInfo> EnterWorldRequested { get; set; }
        public Action CreateCharacterRequested { get; set; }
        public Action<CharacterSlotInfo> DeleteCharacterRequested { get; set; }
        public Action<CharacterSlotInfo> RestoreCharacterRequested { get; set; }
        public Action ExitRequested { get; set; }
        public Action<uint, uint> UiSoundTriggered { get; set; }

        public PregameController(PregameScreenMode mode, bool loadRetailLayouts = true, ClientFeatureFlags flags = null)
        {
            Mode = mode;
            Flags = flags ?? ClientFeatureFlags.CreateRetail();
            var (layoutId, rootElementId) = mode switch
            {
                PregameScreenMode.CharacterSelect => (LayoutCharSelect, CharSelectRootId),
                PregameScreenMode.Disconnected => (LayoutDisconnected, DisconnectedRootId),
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

        private void BindRetailElements()
        {
            if (Mode == PregameScreenMode.Disconnected)
            {
                statusTextEl = root.FindById(DisconnectedTextId) ?? root.FindById(LoginConnectTextId);
                var quitBtn = root.FindById(DisconnectedQuitBtnId) ?? root.FindById(LoginCancelBtnId);
                if (quitBtn != null)
                    quitBtn.Clicked = _ => ExitRequested?.Invoke();
                return;
            }

            if (Mode == PregameScreenMode.Login)
            {
                connectMeterEl = root.FindById(LoginConnectMeterId);
                patchMeterEl = root.FindById(LoginPatchMeterId);
                statusTextEl = root.FindById(LoginConnectTextId);
                patchTextEl = root.FindById(LoginPatchTextId);
                var cancelBtn = root.FindById(LoginCancelBtnId);
                if (cancelBtn != null)
                    cancelBtn.Clicked = _ => ExitRequested?.Invoke();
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
                restoreBtnEl.Clicked = _ =>
                {
                    if (SelectedCharacter is CharacterSlotInfo c && c.SecondsGreyedOut > 0)
                        RestoreCharacterRequested?.Invoke(c);
                };
            }

            deleteBtnEl = root.FindById(CharSelectDeleteBtnId);
            if (deleteBtnEl != null)
                deleteBtnEl.Clicked = _ =>
                {
                    if (SelectedCharacter is CharacterSlotInfo c && c.SecondsGreyedOut == 0)
                        DeleteCharacterRequested?.Invoke(c);
                };

            enterBtnEl = root.FindById(CharSelectEnterBtnId);
            if (enterBtnEl != null)
                enterBtnEl.Clicked = _ =>
                {
                    if (SelectedCharacter is CharacterSlotInfo c && c.SecondsGreyedOut == 0)
                        EnterWorldRequested?.Invoke(c);
                };

            createBtnEl = root.FindById(CharSelectCreateBtnId);
            if (createBtnEl != null)
                createBtnEl.Clicked = _ => CreateCharacterRequested?.Invoke();

            var exitBtn = root.FindById(CharSelectExitBtnId);
            if (exitBtn != null)
                exitBtn.Clicked = _ => ExitRequested?.Invoke();
        }

        private void BuildFallbackScreen(uint layoutId)
        {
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
        /// Sets the character list sorted alphabetically by name while preserving each character's wire slot (retail gmCharacterManagementUI::RebuildCharacterList).
        /// </summary>
        public void SetCharacters(IEnumerable<CharacterSlotInfo> characters, int allowedSlots = 11)
        {
            NumAllowedCharacters = Math.Max(1, allowedSlots);
            sortedCharacters.Clear();
            sortedCharacters.AddRange(characters
                .Where(c => c.CharacterId != 0)
                .OrderBy(c => c.Name, StringComparer.Ordinal));
            SelectedRowIndex = sortedCharacters.Count > 0 ? 0 : -1;
        }

        public void MarkCharacterRestored(uint characterId)
        {
            for (var i = 0; i < sortedCharacters.Count; i++)
                if (sortedCharacters[i].CharacterId == characterId)
                {
                    sortedCharacters[i] = sortedCharacters[i] with { SecondsGreyedOut = 0 };
                    break;
                }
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

        /// <summary>
        /// CustomDM / retail character-generation starter town label for the Sanamar slot (retail "Sanamar", CustomDM "Other").
        /// </summary>
        public string FormatStarterTownName(string datName) =>
            !string.IsNullOrEmpty(Flags.StarterTownSanamarLabel) && string.Equals(datName, "Sanamar", StringComparison.Ordinal)
                ? Flags.StarterTownSanamarLabel
                : datName;

        /// <summary>
        /// Retail vs CustomDM random heritage pool: CustomDM restricts randomization to Aluvian (1), Gharu'ndim (2), and Sho (3).
        /// </summary>
        public int PickRandomHeritage(int totalHeritages, Func<int, int> nextInt)
        {
            var count = Flags.LimitRandomHeritageToOriginalThree ? Math.Min(3, totalHeritages) : Math.Max(1, totalHeritages);
            return 1 + Math.Clamp(nextInt(count), 0, count - 1);
        }

        public bool ShouldShowChargenSkillBonusText => !Flags.HideChargenSkillBonusText;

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
            if (statusTextEl != null)
                statusTextEl.Text = StatusMessage;
            if (patchTextEl != null && !string.IsNullOrEmpty(PatchStatusMessage))
                patchTextEl.Text = PatchStatusMessage;
            if (worldNameEl != null)
                worldNameEl.Text = WorldName;
            if (Mode == PregameScreenMode.CharacterSelect)
            {
                var pendingDelete = SelectedCharacter is CharacterSlotInfo sel && sel.SecondsGreyedOut > 0;
                if (restoreBtnEl != null)
                    restoreBtnEl.Visible = pendingDelete;
                if (deleteBtnEl != null)
                    deleteBtnEl.Visible = !pendingDelete;
            }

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
            root.EmitDraws(list, getTextureSize, ResolveFont, new UiRect(0, 0, viewportWidth, viewportHeight));
        }

        public bool ContainsPoint(int x, int y) => root?.HitTest(x, y) != null;

        public bool HandleMouseDown(int x, int y)
        {
            var hit = root.HitTest(x, y);
            if (hit == null)
                return false;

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
                        if (isDoubleClick && sortedCharacters[idx].SecondsGreyedOut == 0)
                            EnterWorldRequested?.Invoke(sortedCharacters[idx]);
                    }
                }
            }

            for (var cur = hit; cur != null; cur = cur.Parent)
                if (cur.Clicked != null)
                {
                    cur.Clicked(cur);
                    break;
                }
            return hit != root;
        }

        public void HandleMouseUp() { }
        public void HandleMouseMove(int x, int y) { }
        public bool HandleScroll(int x, int y, int delta) => false;

        public bool HandleChar(char c)
        {
            if (Mode == PregameScreenMode.CharacterSelect && (c == '\r' || c == '\n') && SelectedCharacter is CharacterSlotInfo sel && sel.SecondsGreyedOut == 0)
            {
                EnterWorldRequested?.Invoke(sel);
                return true;
            }
            return false;
        }

        private void DrawCharacterRows(UiElement el, UiDrawList list, UiRect clip)
        {
            var font = currentFontResolver?.Invoke(DefaultFontId);
            var rowH = ComputeCharRowHeight(el.Bounds.Height, NumAllowedCharacters, sortedCharacters.Count);
            if (rowH <= 0)
                return;

            var textColor = new UiColor(235, 235, 225, 255);
            var deletedColor = new UiColor(150, 140, 130, 255);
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

                var rowColor = sortedCharacters[i].SecondsGreyedOut > 0 ? deletedColor : textColor;
                font?.EmitText(list, sortedCharacters[i].Name, el.Bounds.X + 4, y + Math.Max(0, (rowH - font.LineHeight) / 2), Math.Max(0, el.Bounds.Width - 8), rowColor, null, clip, oneLine: true);
            }
        }
    }
}
