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

    public readonly record struct CharacterSlotInfo(uint CharacterId, string Name, int WireSlot, uint SecondsGreyedOut = 0, bool IsPendingDelete = false)
    {
        public bool PendingDelete => IsPendingDelete || SecondsGreyedOut > 0;
    }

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
        private double deleteCountdownAccum;
        private Func<uint, UiFont> currentFontResolver;

        private CharacterSlotInfo? pendingDeleteConfirm;
        private string deleteConfirmInput = string.Empty;
        private string dialogTitle;
        private string dialogMessage;
        private Action dialogOnDismiss;
        private UiRect modalOkRect;
        private UiRect modalCancelRect;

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
        public string WorldAnnouncement { get; set; } = string.Empty;
        public string StatusMessage { get; set; } = "Connected!";
        public string PatchStatusMessage { get; set; } = "Update progress";
        public float ConnectProgress { get; set; } = 1f;
        public float PatchProgress { get; set; }
        public int NumAllowedCharacters { get; set; } = 11;
        public int SelectedRowIndex { get; set; } = -1;
        public bool HasActiveModal => pendingDeleteConfirm.HasValue || !string.IsNullOrEmpty(dialogMessage);
        public string DeleteConfirmInput => deleteConfirmInput;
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
                    if (SelectedCharacter is CharacterSlotInfo c && c.PendingDelete)
                        RestoreCharacterRequested?.Invoke(c);
                };
            }

            deleteBtnEl = root.FindById(CharSelectDeleteBtnId);
            if (deleteBtnEl != null)
                deleteBtnEl.Clicked = _ =>
                {
                    if (SelectedCharacter is CharacterSlotInfo c && !c.PendingDelete)
                        BeginDeleteConfirmation(c);
                };

            enterBtnEl = root.FindById(CharSelectEnterBtnId);
            if (enterBtnEl != null)
                enterBtnEl.Clicked = _ =>
                {
                    if (SelectedCharacter is CharacterSlotInfo c && !c.PendingDelete)
                        EnterWorldRequested?.Invoke(c);
                };

            createBtnEl = root.FindById(CharSelectCreateBtnId);
            if (createBtnEl != null)
                createBtnEl.Clicked = _ =>
                {
                    if (sortedCharacters.Count < NumAllowedCharacters)
                        CreateCharacterRequested?.Invoke();
                };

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
                .Select(c => c with { IsPendingDelete = c.IsPendingDelete || c.SecondsGreyedOut > 0 })
                .OrderBy(c => c.Name, StringComparer.Ordinal));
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
            for (var i = 0; i < sortedCharacters.Count; i++)
                if (sortedCharacters[i].CharacterId == characterId)
                {
                    sortedCharacters[i] = sortedCharacters[i] with { SecondsGreyedOut = 0, IsPendingDelete = false };
                    break;
                }
        }

        /// <summary>
        /// Advances live pending-delete countdown timers on Character Select (1-second ticks) without clearing the pending-delete flag.
        /// </summary>
        public void Update(double dt)
        {
            if (Mode != PregameScreenMode.CharacterSelect || dt <= 0.0)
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

        /// <summary>
        /// Opens the retail typed-DELETE confirmation prompt for <paramref name="slot"/>.
        /// </summary>
        public void BeginDeleteConfirmation(CharacterSlotInfo slot)
        {
            pendingDeleteConfirm = slot;
            deleteConfirmInput = string.Empty;
        }

        /// <summary>
        /// Shows a modal message dialog (used for CharacterError, delete/create failures, and notices).
        /// </summary>
        public void ShowDialog(string title, string message, Action onDismiss = null)
        {
            pendingDeleteConfirm = null;
            deleteConfirmInput = string.Empty;
            dialogTitle = string.IsNullOrWhiteSpace(title) ? "Notice" : title;
            dialogMessage = string.IsNullOrWhiteSpace(message) ? "An error occurred." : message;
            dialogOnDismiss = onDismiss;
        }

        public void DismissModal()
        {
            pendingDeleteConfirm = null;
            deleteConfirmInput = string.Empty;
            var cb = dialogOnDismiss;
            dialogTitle = null;
            dialogMessage = null;
            dialogOnDismiss = null;
            cb?.Invoke();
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
                var hasSel = SelectedCharacter is CharacterSlotInfo sel;
                var pendingDelete = hasSel && SelectedCharacter.Value.PendingDelete;
                if (enterBtnEl != null)
                    enterBtnEl.Enabled = hasSel && !pendingDelete;
                if (createBtnEl != null)
                    createBtnEl.Enabled = sortedCharacters.Count < NumAllowedCharacters;
                if (restoreBtnEl != null)
                {
                    restoreBtnEl.Visible = pendingDelete;
                    restoreBtnEl.Enabled = pendingDelete;
                }
                if (deleteBtnEl != null)
                {
                    deleteBtnEl.Visible = !pendingDelete;
                    deleteBtnEl.Enabled = hasSel && !pendingDelete;
                }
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
            var fullClip = new UiRect(0, 0, viewportWidth, viewportHeight);
            root.EmitDraws(list, getTextureSize, ResolveFont, fullClip);

            if (!string.IsNullOrWhiteSpace(WorldAnnouncement))
            {
                var font = ResolveFont(DefaultFontId);
                var barH = Math.Max(22, (font?.LineHeight ?? 14) + 8);
                var barRect = new UiRect(12, viewportHeight - barH - 10, Math.Max(0, viewportWidth - 24), barH);
                list.AddSolid(barRect, new UiColor(12, 14, 22, 210), fullClip);
                font?.EmitText(list, WorldAnnouncement, barRect.X + 8, barRect.Y + 4, Math.Max(0, barRect.Width - 16), new UiColor(240, 220, 150, 255), null, barRect, oneLine: true);
            }

            if (HasActiveModal)
                DrawModalOverlay(list, ResolveFont(DefaultFontId), fullClip);
        }

        private void DrawModalOverlay(UiDrawList list, UiFont font, UiRect fullClip)
        {
            list.AddSolid(fullClip, new UiColor(0, 0, 0, 150), fullClip);
            var boxW = Math.Min(420, Math.Max(260, viewportWidth - 40));
            var boxH = pendingDeleteConfirm.HasValue ? 170 : 140;
            var bx = (viewportWidth - boxW) / 2;
            var by = (viewportHeight - boxH) / 2;
            var box = new UiRect(bx, by, boxW, boxH);

            list.AddSolid(box, new UiColor(24, 22, 28, 245), fullClip);
            list.AddSolid(new UiRect(bx, by, boxW, 2), new UiColor(168, 145, 92, 255), fullClip);
            list.AddSolid(new UiRect(bx, by + boxH - 2, boxW, 2), new UiColor(168, 145, 92, 255), fullClip);
            list.AddSolid(new UiRect(bx, by, 2, boxH), new UiColor(168, 145, 92, 255), fullClip);
            list.AddSolid(new UiRect(bx + boxW - 2, by, 2, boxH), new UiColor(168, 145, 92, 255), fullClip);

            if (pendingDeleteConfirm is CharacterSlotInfo target)
            {
                font?.EmitText(list, "Confirm Character Deletion", bx + 14, by + 12, boxW - 28, new UiColor(245, 220, 150, 255), null, box, oneLine: true);
                font?.EmitText(list, $"Type DELETE to remove '{target.Name}':", bx + 14, by + 40, boxW - 28, UiColor.White, null, box, oneLine: true);

                var inputRect = new UiRect(bx + 14, by + 68, boxW - 28, 26);
                list.AddSolid(inputRect, new UiColor(10, 10, 14, 255), box);
                font?.EmitText(list, deleteConfirmInput + "_", inputRect.X + 6, inputRect.Y + 5, inputRect.Width - 12, UiColor.White, null, inputRect, oneLine: true);

                var canConfirm = string.Equals(deleteConfirmInput, "DELETE", StringComparison.OrdinalIgnoreCase);
                modalOkRect = new UiRect(bx + boxW - 186, by + boxH - 38, 80, 26);
                modalCancelRect = new UiRect(bx + boxW - 96, by + boxH - 38, 80, 26);
                list.AddSolid(modalOkRect, canConfirm ? new UiColor(135, 45, 40, 255) : new UiColor(60, 55, 55, 220), box);
                list.AddSolid(modalCancelRect, new UiColor(55, 58, 72, 255), box);
                font?.EmitText(list, "Delete", modalOkRect.X + 16, modalOkRect.Y + 6, modalOkRect.Width - 8, canConfirm ? UiColor.White : new UiColor(150, 150, 150, 255), null, modalOkRect, oneLine: true);
                font?.EmitText(list, "Cancel", modalCancelRect.X + 16, modalCancelRect.Y + 6, modalCancelRect.Width - 8, UiColor.White, null, modalCancelRect, oneLine: true);
                return;
            }

            font?.EmitText(list, dialogTitle ?? "Notice", bx + 14, by + 12, boxW - 28, new UiColor(245, 220, 150, 255), null, box, oneLine: true);
            font?.EmitText(list, dialogMessage ?? string.Empty, bx + 14, by + 40, boxW - 28, UiColor.White, null, new UiRect(bx + 14, by + 40, boxW - 28, boxH - 86), oneLine: false);

            modalOkRect = new UiRect(bx + (boxW - 84) / 2, by + boxH - 38, 84, 26);
            modalCancelRect = default;
            list.AddSolid(modalOkRect, new UiColor(65, 72, 92, 255), box);
            font?.EmitText(list, "OK", modalOkRect.X + 30, modalOkRect.Y + 6, modalOkRect.Width - 8, UiColor.White, null, modalOkRect, oneLine: true);
        }

        public bool ContainsPoint(int x, int y) => HasActiveModal || root?.HitTest(x, y) != null;

        public bool HandleMouseDown(int x, int y)
        {
            if (HasActiveModal)
            {
                if (pendingDeleteConfirm is CharacterSlotInfo target)
                {
                    if (modalOkRect.Contains(x, y) && string.Equals(deleteConfirmInput, "DELETE", StringComparison.OrdinalIgnoreCase))
                    {
                        pendingDeleteConfirm = null;
                        deleteConfirmInput = string.Empty;
                        DeleteCharacterRequested?.Invoke(target);
                        return true;
                    }
                    if (modalCancelRect.Contains(x, y))
                        DismissModal();
                    return true;
                }

                if (modalOkRect.Contains(x, y))
                    DismissModal();
                return true;
            }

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
                        if (isDoubleClick && !sortedCharacters[idx].PendingDelete)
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
            if (HasActiveModal)
            {
                if (c == '\x1B')
                {
                    DismissModal();
                    return true;
                }

                if (pendingDeleteConfirm is CharacterSlotInfo target)
                {
                    if (c == '\r' || c == '\n')
                    {
                        if (string.Equals(deleteConfirmInput, "DELETE", StringComparison.OrdinalIgnoreCase))
                        {
                            pendingDeleteConfirm = null;
                            deleteConfirmInput = string.Empty;
                            DeleteCharacterRequested?.Invoke(target);
                        }
                        return true;
                    }
                    if (c == '\b')
                    {
                        if (deleteConfirmInput.Length > 0)
                            deleteConfirmInput = deleteConfirmInput.Substring(0, deleteConfirmInput.Length - 1);
                        return true;
                    }
                    if (!char.IsControl(c) && deleteConfirmInput.Length < 12)
                        deleteConfirmInput += c;
                    return true;
                }

                if (c == '\r' || c == '\n')
                    DismissModal();
                return true;
            }

            if (Mode == PregameScreenMode.CharacterSelect)
            {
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

                var pending = sortedCharacters[i].PendingDelete;
                var label = pending
                    ? sortedCharacters[i].SecondsGreyedOut > 1
                        ? $"{sortedCharacters[i].Name} ({FormatDeleteCountdown(sortedCharacters[i].SecondsGreyedOut)})"
                        : $"{sortedCharacters[i].Name} (Pending Delete)"
                    : sortedCharacters[i].Name;
                var rowColor = pending ? deletedColor : textColor;
                font?.EmitText(list, label, el.Bounds.X + 4, y + Math.Max(0, (rowH - font.LineHeight) / 2), Math.Max(0, el.Bounds.Width - 8), rowColor, null, clip, oneLine: true);
            }
        }
    }
}
