using System;

using Mag_ACClient.Mods.UI;

namespace Mag_ACClient.UI
{
    /// <summary>
    /// The game's vertical scrollbar on a scrolling mod control.
    /// </summary>
    internal sealed class ModScrollbar
    {
        // a list's scrollbar in one of the game's panel layouts
        private const uint LayoutId = 0x21000009u;
        private const uint ElementId = 0x10000026u;

        private readonly UiElement element;
        private readonly ScrollState state = new ScrollState();
        private readonly ScrollbarDrag drag = new ScrollbarDrag();
        private readonly Action<int> apply;
        private UiElement heldArrow;
        private Action repeat;
        private long nextRepeatAt;
        private int mouseX;
        private int mouseY;

        public ModControl Owner { get; }

        private ModScrollbar(UiElement element, ModControl owner, Action<int> apply)
        {
            this.element = element;
            Owner = owner;
            this.apply = apply;
        }

        /// <summary>
        /// Null without the dats.
        /// </summary>
        public static ModScrollbar Create(ModControl owner, Action<int> apply)
        {
            var element = UiElement.FromLayoutChild(LayoutId, ElementId);
            return element == null ? null : new ModScrollbar(element, owner, apply);
        }

        /// <param name="content">The sizes and the offset are in the control's own unit, pixels or rows.</param>
        public void Draw(UiDrawList list, UiRect track, int offset, int content, int step, int view, Func<uint, (int Width, int Height)> getTextureSize, Func<uint, UiFont> getFont, UiRect clip)
        {
            state.Measure(content, step, view);
            state.MoveTo(offset);

            element.ResizeAuthored(element.AuthoredWidth, track.Height);
            element.AuthoredX = 0;
            element.AuthoredY = 0;
            element.Layout(track, element.AuthoredWidth, track.Height);
            element.SyncScrollbar(state);

            var (first, last) = element.GetScrollbarButtons();
            SetState(first, first == heldArrow);
            SetState(last, last == heldArrow);
            SetState(element.ScrollbarThumb, drag.IsActive);
            if (getTextureSize != null)
                element.EmitDraws(list, getTextureSize, getFont, clip);

            void SetState(UiElement part, bool pressed)
            {
                if (part != null)
                    part.SetState(pressed ? UiElement.StatePressed : part.Bounds.Contains(mouseX, mouseY) ? UiElement.StateHover : UiElement.StateNormal);
            }
        }

        public void Press(int x, int y)
        {
            Move(x, y);
            var (first, last) = element.GetScrollbarButtons();
            var arrow = first != null && first.Bounds.Contains(x, y) ? first : last != null && last.Bounds.Contains(x, y) ? last : null;
            if (arrow != null)
            {
                heldArrow = arrow;
                arrow.Clicked?.Invoke(arrow);
                StartRepeat(arrow, () => arrow.Clicked?.Invoke(arrow));
            }
            else
                drag.TryPress(element, x, y, () => (mouseX, mouseY), StartRepeat);
            apply(state.Offset);
        }

        public void Move(int x, int y)
        {
            mouseX = x;
            mouseY = y;
            if (!drag.IsActive)
                return;

            drag.Move(x, y);
            apply(state.Offset);
        }

        /// <summary>
        /// Repeats a held arrow or page click.
        /// </summary>
        public void Update()
        {
            if (repeat == null || Environment.TickCount64 < nextRepeatAt)
                return;

            repeat();
            apply(state.Offset);
            nextRepeatAt = Environment.TickCount64 + (long)((heldArrow ?? element).ButtonHotClickRepeat * 1000);
        }

        public void Release()
        {
            drag.End();
            heldArrow = null;
            repeat = null;
        }

        private void StartRepeat(UiElement target, Action action)
        {
            repeat = action;
            nextRepeatAt = Environment.TickCount64 + (long)(target.ButtonHotClickDelay * 1000);
        }
    }
}
