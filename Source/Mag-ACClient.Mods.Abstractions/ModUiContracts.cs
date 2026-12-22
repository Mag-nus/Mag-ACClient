using System;
using System.Collections.Generic;
using System.Numerics;

namespace Mag_ACClient.Mods.UI
{
    public enum ModLayoutMode
    {
        Fixed,
        VerticalStack,
        HorizontalStack,
        Grid
    }

    public enum ModTextAlignment
    {
        Left,
        Center,
        Right
    }

    public enum ModListColumnKind
    {
        Text,
        Checkbox,
        Icon
    }

    public enum ModBarOrientation
    {
        Horizontal,
        Vertical
    }

    public enum ModBarGroupingMode
    {
        InlineGrouped,
        FlyoutGrouped
    }

    [AttributeUsage(AttributeTargets.Property)]
    public sealed class ModSettingAttribute : Attribute
    {
        public ModSettingAttribute(string label, string description = null, string category = "General", float min = 0f, float max = 100f, float step = 1f)
        {
            Label = label ?? string.Empty;
            Description = description ?? string.Empty;
            Category = string.IsNullOrWhiteSpace(category) ? "General" : category;
            Min = min;
            Max = max;
            Step = step;
        }

        public string Label { get; }
        public string Description { get; }
        public string Category { get; }
        public float Min { get; }
        public float Max { get; }
        public float Step { get; }
    }

    public sealed class ModContextMenuItem
    {
        public string Label { get; init; } = string.Empty;
        public bool Enabled { get; init; } = true;
        public bool IsSeparator { get; init; }
        public bool IsChecked { get; init; }
        public Action OnClick { get; init; }

        public static ModContextMenuItem Separator => new ModContextMenuItem { IsSeparator = true };
    }

    public abstract class ModControl
    {
        public string Id { get; set; } = string.Empty;
        public int X { get; set; }
        public int Y { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public bool FillWidth { get; set; }
        public bool FillHeight { get; set; }
        public bool Visible { get; set; } = true;
        public bool Enabled { get; set; } = true;
        public string Tooltip { get; set; }
        public object Tag { get; set; }
        public ModRect ComputedBounds { get; internal set; }
        public ModControl Parent { get; internal set; }
    }

    public class ModPanel : ModControl
    {
        private readonly List<ModControl> children = new List<ModControl>();

        public ModLayoutMode LayoutMode { get; set; } = ModLayoutMode.Fixed;
        public int Padding { get; set; } = 4;
        public int Spacing { get; set; } = 4;
        public int GridColumns { get; set; } = 2;
        public ModColor BackgroundColor { get; set; } = ModColor.Transparent;
        public ModColor BorderColor { get; set; } = ModColor.Transparent;
        public IReadOnlyList<ModControl> Children => children;

        public T Add<T>(T child) where T : ModControl
        {
            if (child == null)
                return null;
            child.Parent = this;
            children.Add(child);
            return child;
        }

        public bool Remove(ModControl child)
        {
            if (child == null || !children.Remove(child))
                return false;
            child.Parent = null;
            return true;
        }

        public void Clear()
        {
            for (var i = 0; i < children.Count; i++)
                children[i].Parent = null;
            children.Clear();
        }
    }

    public sealed class ModScrollPanel : ModPanel
    {
        public int ScrollOffset { get; set; }
        public int ContentHeight { get; internal set; }

        public ModScrollPanel()
        {
            LayoutMode = ModLayoutMode.VerticalStack;
            Padding = 4;
            Spacing = 4;
        }
    }

    public sealed class ModTabPage
    {
        public string Title { get; set; } = string.Empty;
        public ModControl Content { get; set; }
        public object Tag { get; set; }
    }

    public sealed class ModTabControl : ModControl
    {
        private readonly List<ModTabPage> pages = new List<ModTabPage>();

        public int TabHeight { get; set; } = 25;
        public int SelectedIndex { get; set; }
        public IReadOnlyList<ModTabPage> Pages => pages;
        public ModTabPage SelectedPage => SelectedIndex >= 0 && SelectedIndex < pages.Count ? pages[SelectedIndex] : null;
        public event Action<int> SelectedIndexChanged;

        public ModTabPage AddTab(string title, ModControl content, object tag = null)
        {
            var page = new ModTabPage { Title = title ?? string.Empty, Content = content, Tag = tag };
            if (content != null)
                content.Parent = this;
            pages.Add(page);
            return page;
        }

        public void SelectTab(int index)
        {
            if (index < 0 || index >= pages.Count || index == SelectedIndex)
                return;
            SelectedIndex = index;
            SelectedIndexChanged?.Invoke(index);
        }
    }

    public sealed class ModLabel : ModControl
    {
        public string Text { get; set; } = string.Empty;
        public ModColor Color { get; set; } = new ModColor(238, 224, 186, 255);
        public bool Outlined { get; set; } = true;
        public bool Wrap { get; set; }
        public ModTextAlignment Alignment { get; set; } = ModTextAlignment.Left;
        public uint FontId { get; set; }

        public ModLabel()
        {
            Height = 18;
        }
    }

    public sealed class ModButton : ModControl
    {
        public string Text { get; set; } = string.Empty;
        public uint IconTextureId { get; set; }
        public ModTextureHandle IconTexture { get; set; }
        public int IconSize { get; set; } = 16;
        public bool IsPrimary { get; set; }
        public event Action Clicked;

        public ModButton()
        {
            Width = 84;
            Height = 22;
        }

        internal void RaiseClick() => Clicked?.Invoke();
    }

    public sealed class ModToggleButton : ModControl
    {
        private bool isChecked;

        public string Text { get; set; } = string.Empty;
        public uint IconTextureId { get; set; }
        public ModTextureHandle IconTexture { get; set; }
        public int IconSize { get; set; } = 16;
        public bool IsChecked
        {
            get => isChecked;
            set
            {
                if (isChecked == value)
                    return;
                isChecked = value;
                Toggled?.Invoke(isChecked);
            }
        }
        public event Action<bool> Toggled;

        public ModToggleButton()
        {
            Width = 84;
            Height = 22;
        }
    }

    public sealed class ModCheckbox : ModControl
    {
        private bool isChecked;

        public string Label { get; set; } = string.Empty;
        public bool IsChecked
        {
            get => isChecked;
            set
            {
                if (isChecked == value)
                    return;
                isChecked = value;
                CheckedChanged?.Invoke(isChecked);
            }
        }
        public event Action<bool> CheckedChanged;

        public ModCheckbox()
        {
            Height = 20;
        }
    }

    public sealed class ModTextBox : ModControl
    {
        private string text = string.Empty;

        public string Text
        {
            get => text;
            set
            {
                var next = value ?? string.Empty;
                if (MaxLength > 0 && next.Length > MaxLength)
                    next = next.Substring(0, MaxLength);
                if (text == next)
                    return;
                text = next;
                CaretIndex = Math.Clamp(CaretIndex, 0, text.Length);
                TextChanged?.Invoke(text);
            }
        }
        public string Placeholder { get; set; } = string.Empty;
        public int MaxLength { get; set; } = 256;
        public bool ReadOnly { get; set; }
        public int CaretIndex { get; set; }
        public event Action<string> TextChanged;
        public event Action<string> Submitted;

        public ModTextBox()
        {
            Width = 140;
            Height = 22;
        }

        internal void RaiseSubmitted() => Submitted?.Invoke(text);
    }

    public sealed class ModComboBox : ModControl
    {
        private int selectedIndex = -1;

        public List<string> Items { get; } = new List<string>();
        public int SelectedIndex
        {
            get => selectedIndex;
            set
            {
                var clamped = Items.Count == 0 ? -1 : Math.Clamp(value, -1, Items.Count - 1);
                if (selectedIndex == clamped)
                    return;
                selectedIndex = clamped;
                SelectedIndexChanged?.Invoke(selectedIndex);
            }
        }
        public string SelectedItem => selectedIndex >= 0 && selectedIndex < Items.Count ? Items[selectedIndex] : string.Empty;
        public int MaxDropdownItems { get; set; } = 8;
        public event Action<int> SelectedIndexChanged;

        public ModComboBox()
        {
            Width = 140;
            Height = 22;
        }
    }

    public sealed class ModSlider : ModControl
    {
        private float value;

        public float Min { get; set; }
        public float Max { get; set; } = 100f;
        public float Step { get; set; } = 1f;
        public bool ShowValue { get; set; } = true;
        public string ValueFormat { get; set; } = "0.##";
        public float Value
        {
            get => value;
            set
            {
                var clamped = Math.Clamp(value, Min, Max);
                if (Step > 0f)
                    clamped = Min + MathF.Round((clamped - Min) / Step) * Step;
                clamped = Math.Clamp(clamped, Min, Max);
                if (MathF.Abs(this.value - clamped) < 1e-5f)
                    return;
                this.value = clamped;
                ValueChanged?.Invoke(this.value);
            }
        }
        public event Action<float> ValueChanged;

        public ModSlider()
        {
            Width = 160;
            Height = 20;
        }
    }

    public sealed class ModProgressBar : ModControl
    {
        public float Value { get; set; }
        public string Text { get; set; } = string.Empty;
        public ModColor FillColor { get; set; } = new ModColor(168, 132, 56, 255);

        public ModProgressBar()
        {
            Width = 160;
            Height = 16;
        }
    }

    public sealed class ModListColumn
    {
        public string Title { get; set; } = string.Empty;
        public int Width { get; set; } = 100;
        public ModListColumnKind Kind { get; set; } = ModListColumnKind.Text;
    }

    public sealed class ModListCell
    {
        public string Text { get; set; } = string.Empty;
        public bool Checked { get; set; }
        public uint IconTextureId { get; set; }
        public ModTextureHandle IconTexture { get; set; }
        public ModColor? Color { get; set; }

        public static ModListCell FromText(string text, ModColor? color = null) => new ModListCell { Text = text ?? string.Empty, Color = color };
        public static ModListCell FromCheck(bool isChecked) => new ModListCell { Checked = isChecked };
        public static ModListCell FromIcon(uint iconId) => new ModListCell { IconTextureId = iconId };
        public static ModListCell FromIcon(ModTextureHandle iconTexture) => new ModListCell { IconTexture = iconTexture };
    }

    public sealed class ModListRow
    {
        public List<ModListCell> Cells { get; } = new List<ModListCell>();
        public object Tag { get; set; }
    }

    public sealed class ModListView : ModControl
    {
        private int selectedIndex = -1;

        public List<ModListColumn> Columns { get; } = new List<ModListColumn>();
        public List<ModListRow> Rows { get; } = new List<ModListRow>();
        public int RowHeight { get; set; } = 20;
        public bool ShowHeader { get; set; } = true;
        public int ScrollOffset { get; set; }
        public int SelectedIndex
        {
            get => selectedIndex;
            set
            {
                var clamped = Rows.Count == 0 ? -1 : Math.Clamp(value, -1, Rows.Count - 1);
                if (selectedIndex == clamped)
                    return;
                selectedIndex = clamped;
                SelectionChanged?.Invoke(selectedIndex);
            }
        }
        public event Action<int> SelectionChanged;
        public event Action<int, int> CellClicked;
        public event Action<int, int, bool> CellCheckboxChanged;

        public ModListView()
        {
            Width = 260;
            Height = 160;
        }

        internal void RaiseCellClicked(int row, int col) => CellClicked?.Invoke(row, col);
        internal void RaiseCellCheckboxChanged(int row, int col, bool val) => CellCheckboxChanged?.Invoke(row, col, val);
    }

    public sealed class ModCanvas : ModControl
    {
        public string DynamicTooltip { get; set; }
        public event Action<IModCanvas2D> Draw;
        public event Action<int, int, ModMouseButton, ModKeyModifiers> MouseDown;
        public event Action<int, int, ModMouseButton, ModKeyModifiers> MouseUp;
        public event Action<int, int, ModKeyModifiers> MouseMove;
        public event Action<int, int, int, ModKeyModifiers> MouseWheel;

        public ModCanvas()
        {
            Width = 256;
            Height = 256;
        }

        internal void RaiseDraw(IModCanvas2D canvas) => Draw?.Invoke(canvas);
        internal void RaiseMouseDown(int lx, int ly, ModMouseButton button, ModKeyModifiers mods) => MouseDown?.Invoke(lx, ly, button, mods);
        internal void RaiseMouseUp(int lx, int ly, ModMouseButton button, ModKeyModifiers mods) => MouseUp?.Invoke(lx, ly, button, mods);
        internal void RaiseMouseMove(int lx, int ly, ModKeyModifiers mods) => MouseMove?.Invoke(lx, ly, mods);
        internal void RaiseMouseWheel(int lx, int ly, int delta, ModKeyModifiers mods) => MouseWheel?.Invoke(lx, ly, delta, mods);
    }

    public sealed class ModWindowOptions
    {
        public string WindowId { get; init; } = "main";
        public string Title { get; init; } = "Mod Window";
        public int X { get; init; } = 120;
        public int Y { get; init; } = 100;
        public int Width { get; init; } = 360;
        public int Height { get; init; } = 280;
        public int MinWidth { get; init; } = 160;
        public int MinHeight { get; init; } = 100;
        public bool Visible { get; init; }
        public bool Resizable { get; init; } = true;
        public bool Draggable { get; init; } = true;
        public bool Closable { get; init; } = true;
        public bool ShowInPregame { get; init; }
        public bool KeepContentVisibleWhenClosed { get; init; }
        public float ActiveOpacity { get; init; } = 0.96f;
        public float InactiveOpacity { get; init; } = 0.88f;
        public bool AutoBindBarEntry { get; init; }
        public uint BarIconTextureId { get; init; }
        public ModTextureHandle BarIconTexture { get; init; }
        public string BarTooltip { get; init; }
    }

    public interface IModWindow : IDisposable
    {
        string ModId { get; }
        string WindowId { get; }
        string Title { get; set; }
        int X { get; set; }
        int Y { get; set; }
        int Width { get; set; }
        int Height { get; set; }
        bool Visible { get; set; }
        bool HudMode { get; set; }
        bool KeepContentVisibleWhenClosed { get; set; }
        bool ShowInPregame { get; set; }
        float ActiveOpacity { get; set; }
        float InactiveOpacity { get; set; }
        ModControl Content { get; set; }
        IModBarEntry BarEntry { get; }
        event Action<bool> VisibleChanged;
        event Action<bool> HudModeChanged;
        event Action<ModRect> BoundsChanged;
        void BringToFront();
        void ResetPosition();
    }

    public sealed class ModHudOverlayOptions
    {
        public string OverlayId { get; init; } = "hud";
        public int X { get; init; } = 240;
        public int Y { get; init; } = 80;
        public int Width { get; init; } = 128;
        public int Height { get; init; } = 128;
        public bool Visible { get; init; }
        public bool ClickThrough { get; init; } = true;
        public bool AllowCtrlDrag { get; init; } = true;
        public bool ShowInPregame { get; init; }
        public float Opacity { get; init; } = 1f;
    }

    public interface IModHudOverlay : IDisposable
    {
        string ModId { get; }
        string OverlayId { get; }
        int X { get; set; }
        int Y { get; set; }
        int Width { get; set; }
        int Height { get; set; }
        bool Visible { get; set; }
        bool ClickThrough { get; set; }
        bool AllowCtrlDrag { get; set; }
        bool ShowInPregame { get; set; }
        float Opacity { get; set; }
        ModControl Content { get; set; }
        event Action<bool> VisibleChanged;
        event Action<ModRect> BoundsChanged;
    }

    public sealed class ModBarEntryOptions
    {
        public string EntryId { get; init; } = "main";
        public string GroupId { get; init; }
        public string Title { get; init; } = string.Empty;
        public string Tooltip { get; init; } = string.Empty;
        public uint IconTextureId { get; init; }
        public ModTextureHandle IconTexture { get; init; }
        public bool IsActive { get; init; }
        public string BadgeText { get; init; } = string.Empty;
        public int Order { get; init; }
        public bool ShowInPregame { get; init; }
        public Action OnClick { get; init; }
    }

    public interface IModBarEntry : IDisposable
    {
        string ModId { get; }
        string GroupId { get; }
        string EntryId { get; }
        string Title { get; set; }
        string Tooltip { get; set; }
        uint IconTextureId { get; set; }
        ModTextureHandle IconTexture { get; set; }
        bool IsActive { get; set; }
        string BadgeText { get; set; }
        bool PinnedToBar { get; set; }
        bool ShowInPregame { get; set; }
    }

    public sealed class ModSettingsHostInfo
    {
        public string ModId { get; init; } = string.Empty;
        public string DisplayName { get; init; } = string.Empty;
        public Func<ModControl> CreateSettingsView { get; init; }
    }

    public interface IModBarService
    {
        ModBarOrientation Orientation { get; set; }
        ModBarGroupingMode GroupingMode { get; set; }
        float Opacity { get; set; }
        (int X, int Y) BarPosition { get; set; }
        IModBarEntry RegisterEntry(ModBarEntryOptions options);
        IReadOnlyList<IModBarEntry> GetEntries();
        void SetEntryPinned(string modId, string entryId, bool pinned);
        void ResetBarPosition();
    }

    public interface IModUiApi
    {
        IModWindow CreateWindow(ModWindowOptions options);
        IModHudOverlay CreateHudOverlay(ModHudOverlayOptions options);
        void ShowContextMenu(int screenX, int screenY, IReadOnlyList<ModContextMenuItem> items);
        IDisposable RegisterSettingsObject(object settingsInstance, Action onChanged = null);
        IDisposable RegisterCustomSettingsPanel(Func<ModControl> createView);
        IReadOnlyList<ModSettingsHostInfo> GetRegisteredSettingsHosts();
        void ResetAllWindowPositions();
    }
}
