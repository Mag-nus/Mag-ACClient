using System;
using System.Collections.Generic;

using ACE.DatLoader.Entity;
using ACE.Entity.Enum;
using Mag_ACClient.Assets;

namespace Mag_ACClient.UI
{
    /// <summary>
    /// One UI widget/region in the retail layout tree: resolves edge anchors, z-order (lower ZLevel = frontmost), media images, text, and mouse/drag/click events.
    /// </summary>
    public sealed partial class UiElement
    {
        public const uint StateNormal = 1u;
        public const uint StateHover = 2u;
        public const uint StatePressed = 3u;
        public const uint StateFocused = 4u;
        public const uint StateSelected = 6u;
        public const uint StateSelectedHover = 7u;
        public const uint StateSelectedPressed = 8u;
        public const uint StateTabUnselected = 0xBu;
        public const uint StateTabSelected = 0xCu;
        public const uint StateDisabled = 0xDu;
        public const uint ButtonElementType = 1u;
        public const uint DragbarElementType = 2u;
        public const uint MenuElementType = 6u;
        public const uint ResizeBarElementType = 9u;
        public const uint ScrollbarElementType = 11u;

        // Retail UIElement_ResizeBar border edge flags (0x2A Bottom, 0x2B Left, 0x2C Right, 0x2D Top).
        public const byte ResizeEdgeBottom = 1;
        public const byte ResizeEdgeRight = 2;
        public const byte ResizeEdgeLeft = 4;
        public const byte ResizeEdgeTop = 8;
        public const uint TextElementType = 12u;
        public const uint ItemListElementType = 0x10000031u;
        public const uint KeyboardElementType = 0x1000000Eu;
        public static uint LayoutItemSlot => DatIds.Layout(0x10000038);
        public const uint ItemSlotEmptyState = 0x1000001Cu;
        public const uint ItemSlotOccupiedState = 0x1000001Du;
        public const uint ItemSlotIconChildId = 0x1000033Bu;
        public const uint ItemSlotSelectedChildId = 0x10000342u;
        public const uint ItemSlotTextId = 0x10000344u;
        public const uint ItemSlotCapacityBarId = 0x10000347u;
        public const uint ItemSlotStructureBarId = 0x10000348u;
        public const uint ItemSlotGhostId = 0x10000349u;
        public const uint ItemSlotNumeralId = 0x1000034Au;
        public const uint ItemSlotOpenContainerId = 0x10000450u;
        public const uint ItemSlotDragAcceptId = 0x1000045Au;
        public const uint ItemSlotQuantityId = 0x100004F5u;
        public const uint ItemSlotStatusOverlay1Id = 0x10000437u;
        public const uint ItemSlotStatusOverlay2Id = 0x10000438u;
        public const uint ItemSlotCooldownFirstId = 0x1000054Fu;
        public const uint ItemSlotCooldownLastId = 0x10000558u;
        public const uint DragAcceptStateNone = 0x1000003Fu;
        public const uint DragAcceptStateAccept = 0x10000040u;
        public const uint DragAcceptStateRefuse = 0x10000041u;
        public const uint DragAcceptStateIntoContainer = 0x10000046u;

        // Retail UIElement_Meter fill directions (attribute 0x6F).
        public const uint MeterDirectionLeft = 1u;
        public const uint MeterDirectionTop = 2u;
        public const uint MeterDirectionRight = 3u;
        public const uint MeterDirectionBottom = 4u;

        private sealed class StateVisual
        {
            public bool PassToChildren;
            public List<MediaDesc> Media;
            public uint? AlphaMaskTextureId;
            public bool? Visible;
            public bool? BlocksClicks;
            public bool? Draggable;
            public byte? ResizeEdges;
            public bool? ButtonIsCheckBox;
            public bool? ButtonClickWhenDisabled;
            public bool? ButtonHotClick;
            public float? ButtonHotClickDelay;
            public float? ButtonHotClickRepeat;
            public float? Alpha;
            public bool? OwnsSurface;
            public bool? DrawAfterChildren;
            public int? TilingOffsetX;
            public int? TilingOffsetY;
            public float? MeterPosition;
            public float? MeterTargetPosition;
            public uint? MeterDirection;
            public bool? MeterFrameMode;
            public bool? MeterMoveFill;
            public bool? MeterAnimate;
            public float? MeterAnimDuration;
            public uint[] MeterFrameTextures;
            public uint? MeterFrameDrawMode;
            public int? MaxWidth;
            public int? MaxHeight;
            public int? MinWidth;
            public int? MinHeight;
            public uint? ItemSlotTemplateId;
            public int? ItemListColumns;
            public int? ItemListSlotCount;
            public string Text;
            public uint? FontId;
            public UiColor? TextColor;
            public IReadOnlyList<UiColor> FontColors;
            public int? MaxTextLength;
            public bool? TextTrimsFromTop;
            public Dictionary<uint, int> GameIntegers;
            public bool? TextOneLine;
            public bool? TextEditable;
            public bool? TextSelectable;
            public string TruncateString;
            public bool? AutoTooltipOnTruncate;
            public bool? TextOutlineEnabled;
            public UiColor? TextOutlineColor;
            public uint? HorizontalJustification;
            public uint? VerticalJustification;
            public int? MarginLeft;
            public int? MarginRight;
            public int? MarginTop;
            public int? MarginBottom;
            public string TooltipText;
            public bool? TooltipEnabled;
            public uint? TooltipRootId;
            public uint? TooltipLayoutId;
            public float? TooltipDelay;
            public uint? MenuListId;
            public bool? MenuCentersPopup;
            public bool? MenuOpensUpward;
            public bool? ListFillsRowsFirst;
            public uint? MenuPopupElementId;
            public uint? MenuPopupLayoutId;
            public uint? MenuDisplayElementId;
            public uint? MenuRowTemplateId;
            public uint? MenuRowTemplateLayoutId;
            public uint? ScrollbarDecButtonId;
            public uint? ScrollbarIncButtonId;
            public bool? ScrollbarIsHorizontal;
            public bool? ScrollbarHideDisabled;
            public bool? ScrollbarGhostWhenDisabled;
            public bool? ScrollbarMoveToTouched;
            public bool? ScrollbarProportional;
            public int? ScrollbarMinThumbSize;
            public uint[] ShortcutNumeralTextures;
            public uint[] ShortcutNumeralAltTextures;
            public uint[] ShortcutNumeralEmptyTextures;
            public List<(uint TabId, uint PageId, bool DefaultOpen)> PanelTabPairs;
            public uint? InputAction;
            public uint? ScrollbarId;
            public uint? HorizontalScrollbarId;
            public uint? TooltipTextId;
            public Dictionary<uint, uint> GameElementIds;
            public Dictionary<uint, uint> GameDataIds;
            public uint[] ActionKeyCellIds;
            public (uint LayoutId, uint ElementId)[] RowTemplates;
            public uint[] BoardPieceTextures;
        }

        private List<UiElement> drawOrderScratch;
        private bool isItemSlotEmpty;
        internal bool IsItemSlotEmpty => isItemSlotEmpty;

        // retail: UIElementManager::CreateElementRecursiveFromFullDesc creates children from a hash table of this many buckets
        private uint childBucketCount;
        private uint creationOrder = uint.MaxValue;

        public uint ElementId { get; set; }
        public uint Type { get; set; }
        public uint UiReadOrder { get; set; }
        public int AuthoredX { get; set; }
        public int AuthoredY { get; set; }
        public int AuthoredWidth { get; set; }
        public int AuthoredHeight { get; set; }
        public int ZLevel { get; set; }
        public uint LeftEdge { get; set; }
        public uint TopEdge { get; set; }
        public uint RightEdge { get; set; }
        public uint BottomEdge { get; set; }

        public bool Visible { get; set; } = true;
        public bool Enabled { get; set; } = true;
        public bool MouseVisible { get; set; } = true;
        public bool BlocksClicks { get; set; }
        public bool ClipChildren { get; set; }
        public bool Draggable { get; set; }
        public byte ResizeEdges { get; set; }
        public bool ButtonIsCheckBox { get; set; }
        public bool ButtonClickWhenDisabled { get; set; }
        public bool ButtonHotClick { get; set; }
        /// <summary>Unset, a scrollbar and its arrows wait 0.5 s and repeat every 0.125 s, any other button 0.2 s and 0.05 s.</summary>
        public float? ButtonHotClickDelay { get; set; }
        public float? ButtonHotClickRepeat { get; set; }
        public bool DrawAfterChildren { get; set; }
        public int TilingOffsetX { get; set; }
        public int TilingOffsetY { get; set; }
        public string TooltipText { get; set; }
        public string AutoTooltipText { get; private set; }
        // retail: UIElement_Text::RecalculateTruncation puts a cut-off text in place of the tooltip
        public string EffectiveTooltipText => !string.IsNullOrEmpty(AutoTooltipText) ? AutoTooltipText : TooltipText;
        public bool TooltipEnabled { get; set; } = true;
        public uint TooltipRootId { get; set; }
        public uint TooltipLayoutId { get; set; }
        public float? TooltipDelay { get; set; }
        public float Alpha { get; set; } = 1f;
        // retail: an element with an ObjectMode (attribute 0xCD) draws itself and its descendants into a surface of its own
        public bool OwnsSurface { get; set; }
        public float SurfaceOpacity { get; set; } = 1f;
        public int MaxWidth { get; set; }
        public int MaxHeight { get; set; }
        public int MinWidth { get; set; }
        public int MinHeight { get; set; }
        public float FillFraction { get; set; } = 1f;
        public float? MeterTargetFraction { get; private set; }
        public bool MeterFrameMode { get; set; }
        public bool MeterMoveFill { get; set; }
        public bool MeterAnimate { get; set; }
        public float MeterAnimDuration { get; set; }
        public uint[] MeterFrameTextures { get; set; }
        public uint MeterFrameDrawMode { get; set; } = 1u;
        public uint FillDirection { get; set; } = MeterDirectionLeft;
        private float meterAnimStart;
        private double meterAnimElapsed;
        private List<MediaDesc> media;
        public MediaDesc CursorMedia { get; private set; }
        private int mediaIndex;
        private double mediaElapsed;
        private double? mediaPause;
        // set by the first frame; retail's Message steps wait for the element to be initialized
        private bool initialized;
        /// <summary>Plays the sounds the media of this element and its descendants reach; set on a screen's root.</summary>
        public Action<uint, uint> MediaSound { get; set; }
        /// <summary>Hears the messages the media of this element and its descendants send.</summary>
        public Action<UiElement, uint> MediaMessage { get; set; }
        /// <summary>Set on a screen's root that times its media's fades and sounds itself.</summary>
        public bool ScreenPlaysFadesAndSounds { get; set; }
        public uint ItemSlotTemplateId { get; set; }
        public int ItemListColumns { get; set; }
        public int ItemListSlotCount { get; set; }
        public uint StateId { get; set; }
        public uint ImageTextureId { get; set; }
        public uint ImageDrawMode { get; set; }
        public uint AlphaMaskTextureId { get; set; }
        public bool HasPressedState { get; set; }
        public Dictionary<uint, uint> StateImages { get; } = new Dictionary<uint, uint>();
        public UiColor BackgroundColor { get; set; } = UiColor.Transparent;
        public UiColor BorderColor { get; set; } = UiColor.Transparent;
        private string text;

        // retail: GlyphList::AddText cuts what is over the dat's limit, whoever wrote it, from the end or the top
        public string Text
        {
            get => text;
            set => text = MaxTextLength > 0 && value?.Length > MaxTextLength
                ? TextTrimsFromTop ? value[^MaxTextLength..] : value[..MaxTextLength]
                : value;
        }
        public IReadOnlyList<(int Start, int Length, UiColor Color)> TextColorRuns { get; set; }
        public uint FontId { get; set; } = 0x40000000u;
        public UiColor TextColor { get; set; } = UiColor.White;

        /// <summary>
        /// The colours the dat gives this text, of which <see cref="TextColor"/> starts as the first.
        /// </summary>
        public IReadOnlyList<UiColor> FontColors { get; private set; }
        public int MaxTextLength { get; private set; }
        public bool TextTrimsFromTop { get; private set; }
        /// <summary>The layout this element was made from.</summary>
        public uint LayoutId { get; private set; }
        /// <summary>
        /// The integer properties the game's screens define for themselves (ids from 0x10000000), by id.
        /// </summary>
        public Dictionary<uint, int> GameIntegers { get; private set; }
        public int GameInteger(uint id, int fallback) => GameIntegers != null && GameIntegers.TryGetValue(id, out var value) ? value : fallback;
        public bool TextOneLine { get; set; }
        public bool TextEditable { get; set; }
        public bool TextSelectable { get; set; }
        public string TruncateString { get; set; }
        public bool AutoTooltipOnTruncate { get; set; }
        public int SelectionStart { get; set; } = -1;
        public int SelectionEnd { get; set; } = -1;
        public int CaretIndex { get; set; } = -1;
        public bool CaretVisible { get; set; }
        public bool TextOutlineEnabled { get; set; }
        public UiColor? TextOutlineColor { get; set; } = UiColor.Black;
        public uint HorizontalJustification { get; set; } = 2u;
        public uint VerticalJustification { get; set; } = 4u;
        public int MarginLeft { get; set; }
        public int MarginTop { get; set; }
        public int MarginRight { get; set; }
        public int MarginBottom { get; set; }
        public int TextScrollOffsetX { get; set; }
        // the cursor position a multi-line text last scrolled to
        private int followedCaret = -1;
        public uint MenuListId { get; set; }
        public bool MenuCentersPopup { get; set; }
        public bool MenuOpensUpward { get; set; }
        public bool ListFillsRowsFirst { get; set; }
        public uint MenuPopupElementId { get; set; }
        public uint MenuPopupLayoutId { get; set; }
        public uint MenuDisplayElementId { get; set; }
        public uint MenuRowTemplateId { get; set; }
        public uint MenuRowTemplateLayoutId { get; set; }
        public uint ScrollbarDecButtonId { get; set; }
        public uint ScrollbarIncButtonId { get; set; }
        public bool ScrollbarIsHorizontal { get; set; }
        public bool ScrollbarHideDisabled { get; set; }
        public bool ScrollbarGhostWhenDisabled { get; set; }
        public bool ScrollbarMoveToTouched { get; set; }
        public bool ScrollbarProportional { get; set; }
        public int ScrollbarMinThumbSize { get; set; }
        public uint[] ShortcutNumeralTextures { get; private set; }
        public uint[] ShortcutNumeralAltTextures { get; private set; }
        public uint[] ShortcutNumeralEmptyTextures { get; private set; }
        public List<(uint TabId, uint PageId, bool DefaultOpen)> PanelTabPairs { get; private set; }
        public uint InputAction { get; set; }
        public uint ScrollbarId { get; set; }
        public uint HorizontalScrollbarId { get; set; }
        /// <summary>
        /// The child of a tooltip box that holds its text.
        /// </summary>
        public uint TooltipTextId { get; private set; }
        /// <summary>
        /// The children the game's screens name in their own properties (ids from 0x10000000), by property.
        /// </summary>
        public Dictionary<uint, uint> GameElementIds { get; private set; }
        public uint[] ActionKeyCellIds { get; private set; }
        /// <summary>
        /// The dat files the game's screens name in their own properties (ids from 0x10000000), by property.
        /// </summary>
        public Dictionary<uint, uint> GameDataIds { get; private set; }
        public uint GameDataId(uint property) => GameDataIds != null && GameDataIds.TryGetValue(property, out var id) ? id : 0u;
        public (uint LayoutId, uint ElementId)[] RowTemplates { get; private set; }
        public uint[] BoardPieceTextures { get; private set; }

        /// <summary>
        /// A row template the list's dat entry names. An item list names its one by element alone.
        /// </summary>
        public (uint LayoutId, uint ElementId) RowTemplate(int index)
        {
            if (index < RowTemplates?.Length)
                return RowTemplates[index];
            return index == 0 && ItemSlotTemplateId != 0 ? (LayoutItemSlot, ItemSlotTemplateId) : default;
        }

        public UiRect Bounds { get; private set; }
        public UiElement Parent { get; private set; }
        public List<UiElement> Children { get; } = new List<UiElement>();

        public Action<UiElement> Clicked { get; set; }
        public bool ImageDrawnByOwner { get; set; }
        public Action<UiElement, int> Scrolled { get; set; }
        public Action<UiElement, UiDrawList, UiRect> CustomDraw { get; set; }
        public Action<UiElement, UiDrawList, UiRect> PostCustomDraw { get; set; }

        private readonly StateVisual baseVisual = new StateVisual();
        private (uint Layout, uint Element) baseRef;
        private readonly record struct AnchoredBox(
            int X, int Y, int Width, int Height, uint LeftEdge, uint TopEdge, uint RightEdge, uint BottomEdge, int ParentWidth, int ParentHeight);

        // The box ReanchorSubtree last computed and the one it was computed from, so that repeated resizes don't add up rounding.
        private AnchoredBox anchorSource;
        private AnchoredBox anchorResult;

        private readonly Dictionary<uint, StateVisual> stateVisuals = new Dictionary<uint, StateVisual>();

        private static readonly Dictionary<uint, Dictionary<uint, string>> StringTableCache = new Dictionary<uint, Dictionary<uint, string>>();
        private static readonly Dictionary<uint, Dictionary<uint, string[]>> StringTablePartsCache = new Dictionary<uint, Dictionary<uint, string[]>>();

        public void AddChild(UiElement child)
        {
            child.Parent = this;
            Children.Add(child);
        }

        public void InsertChild(int index, UiElement child)
        {
            child.Parent = this;
            Children.Insert(index, child);
        }

        public void ReplaceChild(int index, UiElement child)
        {
            child.Parent = this;
            Children[index] = child;
        }

        public bool HasState(uint stateId) => stateVisuals.ContainsKey(stateId);

        /// <summary>
        /// Retail UIElement::SetState (0x00464E70): an undefined state becomes state 0, the base description. A state without an image keeps the one shown.
        /// </summary>
        // retail: UIElement::SetMediaImageForState
        public void SetStateImage(uint stateId, uint textureId, uint drawMode)
        {
            if (!stateVisuals.TryGetValue(stateId, out var visual))
                return;
            if (visual.Media is [{ Type: MediaType.Image } current] && current.File == textureId && current.DrawMode == drawMode)
                return;
            visual.Media = new List<MediaDesc> { new MediaDesc { Type = MediaType.Image, File = textureId, DrawMode = drawMode } };
            if (StateId == stateId)
                StartMedia(visual.Media);
        }

        public void SetState(uint stateId)
        {
            stateVisuals.TryGetValue(StateId, out var previous);

            if (!stateVisuals.TryGetValue(stateId, out var next))
            {
                if (StateImages.TryGetValue(stateId, out var texId) && texId != 0)
                {
                    StateId = stateId;
                    ImageTextureId = texId;
                    return;
                }

                if (StateId == 0u)
                    return;
                stateId = 0u;
                next = baseVisual;
            }

            // retail: nothing restarts when the state is the one shown
            if (stateId == StateId)
                return;

            if (previous != null)
            {
                RestoreOverriddenBaseProperties(previous);
                // Back to an element with no media of its own, the state's picture goes with it.
                if (next == baseVisual && next.Media == null && previous.Media?.Exists(m => m.Type is MediaType.Image or MediaType.Animation) == true)
                    ImageTextureId = 0;
            }

            StateId = stateId;
            if (next != baseVisual)
                ApplyVisual(next);
            else if (next.Media != null)
                StartMedia(next.Media);
            if (next.PassToChildren)
                foreach (var child in Children)
                    child.SetState(stateId);
        }

        private void RestoreOverriddenBaseProperties(StateVisual prevSv)
        {
            if (prevSv.Visible.HasValue)
                Visible = baseVisual.Visible ?? true;
            if (prevSv.Alpha.HasValue)
                Alpha = baseVisual.Alpha ?? 1f;
            if (prevSv.DrawAfterChildren.HasValue)
                DrawAfterChildren = baseVisual.DrawAfterChildren ?? false;
            if (prevSv.TilingOffsetX.HasValue)
                TilingOffsetX = baseVisual.TilingOffsetX ?? 0;
            if (prevSv.TilingOffsetY.HasValue)
                TilingOffsetY = baseVisual.TilingOffsetY ?? 0;
            if (prevSv.FontId.HasValue)
                FontId = baseVisual.FontId ?? 0x40000000u;
            if (prevSv.TextColor.HasValue)
                TextColor = baseVisual.TextColor ?? UiColor.White;
            if (prevSv.TextOneLine.HasValue)
                TextOneLine = baseVisual.TextOneLine ?? false;
            if (prevSv.TextEditable.HasValue)
                TextEditable = baseVisual.TextEditable ?? false;
            if (prevSv.TextSelectable.HasValue)
                TextSelectable = baseVisual.TextSelectable ?? false;
            if (prevSv.TruncateString != null)
                TruncateString = baseVisual.TruncateString;
            if (prevSv.AutoTooltipOnTruncate.HasValue)
                AutoTooltipOnTruncate = baseVisual.AutoTooltipOnTruncate ?? false;
            if (prevSv.TextOutlineEnabled.HasValue)
                TextOutlineEnabled = baseVisual.TextOutlineEnabled ?? false;
            if (prevSv.TextOutlineColor.HasValue)
                TextOutlineColor = baseVisual.TextOutlineColor ?? UiColor.Black;
            if (prevSv.HorizontalJustification.HasValue)
                HorizontalJustification = baseVisual.HorizontalJustification ?? 2u;
            if (prevSv.VerticalJustification.HasValue)
                VerticalJustification = baseVisual.VerticalJustification ?? 4u;
            if (prevSv.MarginLeft.HasValue)
                MarginLeft = baseVisual.MarginLeft ?? 0;
            if (prevSv.MarginRight.HasValue)
                MarginRight = baseVisual.MarginRight ?? 0;
            if (prevSv.MarginTop.HasValue)
                MarginTop = baseVisual.MarginTop ?? 0;
            if (prevSv.MarginBottom.HasValue)
                MarginBottom = baseVisual.MarginBottom ?? 0;
        }

        /// <summary>
        /// The button a press on this element goes to, the nearest one up with a Pressed state, or null when it is disabled.
        /// A drag bar and a resize bar are left to the window manager, which knows whether the window can move.
        /// </summary>
        public UiElement FindPressable()
        {
            for (var cur = this; cur != null; cur = cur.Parent)
                if (cur.HasPressedState)
                    return cur.Enabled && cur.Type != DragbarElementType && cur.Type != ResizeBarElementType ? cur : null;
            return null;
        }

        /// <summary>
        /// For an element borrowed from the dats and given a picture of its own: its states then change nothing but what is heard.
        /// </summary>
        public void KeepOnlyStateSounds()
        {
            foreach (var visual in stateVisuals.Values)
            {
                visual.Media?.RemoveAll(m => m.Type is not (MediaType.Sound or MediaType.Pause));
                visual.PassToChildren = false;
            }
        }

        // retail: UIElement_Button::UpdateState_, a disabled button that takes clicks still looks disabled
        public void ShowPressed()
        {
            var pressedState = StateId >= StateSelected && StateId <= StateSelectedPressed ? StateSelectedPressed : StatePressed;
            if (StateId != StateDisabled && HasState(pressedState))
                SetState(pressedState);
        }

        /// <summary>
        /// Lets go of a button <see cref="ShowPressed"/> showed, for one no sync may cover.
        /// </summary>
        public void ReleasePressed()
        {
            if (StateId is not (StatePressed or StateSelectedPressed))
                return;

            var selected = StateId == StateSelectedPressed;
            SyncButtonState(Enabled, hovered: false, pressed: false, selected);
            // a button with no Normal state of its own rests on the base one, which SetState falls back to
            if (StateId is StatePressed or StateSelectedPressed)
                SetState(selected ? StateSelected : StateNormal);
        }

        public UiElement FindById(uint elementId)
        {
            if (ElementId == elementId)
                return this;

            foreach (var child in Children)
            {
                var found = child.FindById(elementId);
                if (found != null)
                    return found;
            }
            return null;
        }

        public UiElement FindByType(uint type)
        {
            if (Type == type)
                return this;
            foreach (var child in Children)
                if (child.FindByType(type) is { } found)
                    return found;
            return null;
        }

        private UiElement FindNamed(uint elementId) => elementId != 0 ? FindById(elementId) : null;

        public UiElement MenuDisplay => FindNamed(MenuDisplayElementId);

        /// <summary>
        /// The scrollbar a list or text names, looked for under this element.
        /// </summary>
        public UiElement ScrollbarOf(UiElement scrollable) =>
            scrollable == null ? null : FindNamed(scrollable.ScrollbarId != 0 ? scrollable.ScrollbarId : scrollable.HorizontalScrollbarId);

        /// <summary>
        /// The child this element's property names, looked for under <paramref name="within"/> or this element.
        /// </summary>
        public UiElement FindByGameAttribute(uint attribute, UiElement within = null) =>
            GameElementIds != null && GameElementIds.TryGetValue(attribute, out var id) ? (within ?? this).FindNamed(id) : null;

        /// <summary>
        /// The tab button a panel here pairs with the page, or 0.
        /// </summary>
        public uint TabOf(uint pageId)
        {
            if (PanelTabPairs != null)
                foreach (var pair in PanelTabPairs)
                    if (pair.PageId == pageId)
                        return pair.TabId;
            foreach (var child in Children)
                if (child.TabOf(pageId) is var tabId && tabId != 0)
                    return tabId;
            return 0;
        }

        /// <summary>
        /// Sets the retail <c>UIElement_Meter</c> target fill level (<c>0x66</c>); animates over <see cref="MeterAnimDuration"/> seconds when <see cref="MeterAnimate"/> (<c>0x6A</c>) is enabled, else snaps immediately.
        /// </summary>
        public void SetMeterTarget(float target)
        {
            var clamped = Math.Clamp(target, 0f, 1f);
            if (MeterAnimate && MeterAnimDuration > 0f)
            {
                if (MeterTargetFraction.HasValue && MathF.Abs(MeterTargetFraction.Value - clamped) < 1e-5f)
                    return;
                if (!MeterTargetFraction.HasValue && MathF.Abs(FillFraction - clamped) < 1e-5f)
                    return;

                meterAnimStart = FillFraction;
                meterAnimElapsed = 0.0;
                MeterTargetFraction = clamped;
            }
            else
            {
                FillFraction = clamped;
                MeterTargetFraction = null;
                meterAnimElapsed = 0.0;
                UpdateMeterFrame();
            }
        }

        public void UpdateMeterFrame()
        {
            if (MeterFrameTextures == null || MeterFrameTextures.Length == 0)
                return;
            if (!MeterFrameMode && ImageTextureId != 0 && Array.IndexOf(MeterFrameTextures, ImageTextureId) < 0)
                return;

            var idx = Math.Clamp((int)((MeterFrameTextures.Length - 1) * Math.Clamp(FillFraction, 0f, 1f) + 0.5f), 0, MeterFrameTextures.Length - 1);
            var tex = MeterFrameTextures[idx];
            if (tex != 0)
            {
                ImageTextureId = tex;
                ImageDrawMode = MeterFrameDrawMode;
            }
            else if (MeterFrameMode)
                ImageTextureId = 0;
        }

        /// <summary>
        /// Applies retail floaty-window LockUI border visibility (hides type 2/9 drag/resize borders when locked, or 0x060074BF..C6 locked borders when unlocked).
        /// </summary>
        // retail: gmFloatyChatUI has no locked borders and never hears of the lock
        public bool IgnoresUiLock { get; set; }

        public void ApplyFloatyLockState(bool locked)
        {
            locked &= !IgnoresUiLock;
            if (Type == 2 || Type == 9)
                Visible = !locked;
            else if (ImageTextureId >= 0x060074BFu && ImageTextureId <= 0x060074C6u)
                Visible = locked;

            foreach (var child in Children)
                child.ApplyFloatyLockState(locked);
        }

        // Retail UIElement_Text::CalcJustification @ 0x004674F0: 1 = center, 3/5 = far edge, else near edge (may be negative when content exceeds boxAvail).
        private static int CalcJustification(int boxAvail, int contentSize, uint justification) => justification switch
        {
            1u => (boxAvail >> 1) - (contentSize >> 1),
            3u or 5u => boxAvail - contentSize,
            _ => 0
        };
    }
}
