using System;
using System.Collections.Generic;

using Mag_ACClient.Rendering;

namespace Mag_ACClient.Ui
{
    /// <summary>
    /// The widgets. A screen calls one for each thing it shows, every frame, and is told at once whether the player used it.
    /// So a screen keeps no widgets: what it shows is whatever its own state is when the frame is drawn.
    /// A widget that has something to remember between frames, such as being held, is known by the name the screen gives it.
    /// </summary>
    internal sealed class UiContext
    {
        private const float ScrollBarWidth = 8;

        private readonly Dictionary<string, float> scrolls = new Dictionary<string, float>();
        private readonly List<(string Id, RectF Rect, float Content)> openScrolls = new List<(string, RectF, float)>();

        // The widget the main button went down on, until it comes up.
        private string held;
        // The text field that takes what is typed.
        private string focus;
        private bool clickedNothing;

        public UiContext(FontSet fonts)
        {
            Fonts = fonts;
        }

        /// <summary>
        /// The fonts, which the window makes again when it moves to a display with another scale.
        /// </summary>
        public FontSet Fonts { get; set; }

        public DrawList Draw { get; } = new DrawList();

        public InputState Input { get; private set; }

        /// <summary>
        /// Seconds since the client started, for what blinks.
        /// </summary>
        public double Time { get; private set; }

        /// <summary>
        /// Whether widgets answer the player. A screen turns it off to draw what is behind a dialog.
        /// </summary>
        public bool Enabled { get; set; } = true;

        public void Begin(InputState input, float width, float height, double time)
        {
            Input = input;
            Time = time;
            Enabled = true;
            Draw.Begin(width, height);
            clickedNothing = input.MousePressed;
        }

        public void End()
        {
            if (!Input.MouseDown)
                held = null;
            // A click that no text field took leaves none of them with the keyboard.
            if (clickedNothing)
                focus = null;
        }

        /// <summary>
        /// Gives the keyboard to a text field.
        /// </summary>
        public void Focus(string id)
        {
            focus = id;
            clickedNothing = false;
        }

        /// <summary>
        /// Whether the pointer is over the rectangle, where it isn't clipped away.
        /// </summary>
        public bool Hovering(RectF rect)
        {
            return Enabled && rect.Contains(Input.MouseX, Input.MouseY) && Draw.Clip.Contains(Input.MouseX, Input.MouseY);
        }

        public void Panel(RectF rect)
        {
            Draw.Rect(rect, Theme.Panel);
            Draw.Border(rect, Theme.PanelEdge);
        }

        /// <summary>
        /// One line of text, in the middle of the rectangle's height.
        /// </summary>
        public void Label(RectF rect, string text, Font font = null, Color? color = null, Align align = Align.Left)
        {
            if (string.IsNullOrEmpty(text))
                return;

            font ??= Fonts.Normal;
            var width = font.Measure(text);
            var x = align == Align.Left ? rect.X : align == Align.Right ? rect.Right - width : rect.X + (rect.Width - width) / 2;
            var y = rect.Y + (rect.Height - font.LineHeight) / 2;

            // Only text that doesn't fit is clipped, since each clip is one more thing for the renderer to draw apart.
            var clipped = width > rect.Width;
            if (clipped)
                Draw.PushClip(rect);

            Draw.Text(font, text, x, y, color ?? Theme.Text);

            if (clipped)
                Draw.PopClip();
        }

        /// <summary>
        /// Text broken into lines that fit the rectangle's width, from its top.
        /// </summary>
        /// <returns>The height the lines take.</returns>
        public float Paragraph(RectF rect, string text, Font font = null, Color? color = null)
        {
            font ??= Fonts.Normal;
            var y = rect.Y;

            foreach (var line in font.Wrap(text, rect.Width))
            {
                Draw.Text(font, line, rect.X, y, color ?? Theme.Text);
                y += font.LineHeight;
            }

            return y - rect.Y;
        }

        /// <returns>True in the frame the button is let go of with the pointer still on it.</returns>
        public bool Button(string id, RectF rect, string text, bool enabled = true, ButtonKind kind = ButtonKind.Normal)
        {
            var clicked = Press(id, rect, enabled, out var hot, out var down);

            Color fill;
            var textColor = Theme.Text;

            if (!enabled)
            {
                fill = Theme.ButtonDown;
                textColor = Theme.FaintText;
            }
            else if (kind == ButtonKind.Primary)
            {
                fill = hot ? Theme.AccentHot : Theme.Accent;
                textColor = Theme.AccentText;
            }
            else if (kind == ButtonKind.Danger)
            {
                fill = hot ? Theme.DangerHot : Theme.Danger;
            }
            else
            {
                fill = down ? Theme.ButtonDown : hot ? Theme.ButtonHot : Theme.Button;
            }

            Draw.Rect(rect, fill);
            if (kind == ButtonKind.Normal)
                Draw.Border(rect, Theme.PanelEdge);

            Label(rect.Inset(6, 0), text, color: textColor, align: Align.Center);

            return clicked;
        }

        /// <summary>
        /// A line of a list, which the screen then writes on.
        /// </summary>
        /// <returns>True in the frame the main button goes down on it.</returns>
        public bool Row(string id, RectF rect, bool selected, bool enabled = true)
        {
            var hot = enabled && Hovering(rect);

            if (selected)
                Draw.Rect(rect, Theme.Selected);
            else if (hot)
                Draw.Rect(rect, Theme.RowHot);

            if (selected)
                Draw.Rect(new RectF(rect.X, rect.Y, 3, rect.Height), Theme.Accent);

            if (hot && Input.MousePressed)
            {
                held = id;
                return true;
            }

            return false;
        }

        /// <summary>
        /// A handle on a track, for a value from 0 to 1.
        /// </summary>
        /// <returns>The value, which is a new one while the player drags.</returns>
        public float Slider(string id, RectF rect, float value)
        {
            Press(id, rect, true, out var hot, out var down);

            if (down && rect.Width > 0)
                value = Math.Clamp((Input.MouseX - rect.X) / rect.Width, 0, 1);

            var track = new RectF(rect.X, rect.Y + rect.Height / 2 - 2, rect.Width, 4);
            Draw.Rect(track, Theme.Field);
            Draw.Rect(new RectF(track.X, track.Y, track.Width * value, track.Height), Theme.Accent);

            var handle = new RectF(rect.X + rect.Width * value - 5, rect.Y + rect.Height / 2 - 9, 10, 18);
            Draw.Rect(handle, hot || down ? Theme.AccentHot : Theme.Text);

            return value;
        }

        /// <summary>
        /// A box to type one line in. What is typed goes on the end, and Backspace takes the end off.
        /// </summary>
        /// <param name="accept">Which characters it takes, or null for any.</param>
        /// <returns>True when the text changed.</returns>
        public bool TextField(string id, RectF rect, ref string text, int maxLength, Func<char, bool> accept = null, string placeholder = null)
        {
            text ??= "";

            if (Press(id, rect, true, out _, out _) || (Enabled && Input.MousePressed && Hovering(rect)))
                Focus(id);

            var focused = Enabled && focus == id;
            var changed = false;

            if (focused)
            {
                foreach (var c in Input.Typed)
                {
                    if (text.Length < maxLength && !char.IsControl(c) && (accept == null || accept(c)))
                    {
                        text += c;
                        changed = true;
                    }
                }

                Input.Typed.Clear();

                while (text.Length > 0 && Input.Take(UiKey.Backspace))
                {
                    text = text.Substring(0, text.Length - 1);
                    changed = true;
                }
            }

            Draw.Rect(rect, Theme.Field);
            Draw.Border(rect, focused ? Theme.Accent : Theme.PanelEdge);

            var inner = rect.Inset(8, 0);
            if (text.Length == 0 && !focused)
                Label(inner, placeholder, color: Theme.FaintText);
            else
                Label(inner, text);

            // The caret, on for half of each second.
            if (focused && Time % 1.0 < 0.5)
            {
                var font = Fonts.Normal;
                var x = Math.Min(inner.X + font.Measure(text) + 1, inner.Right);
                Draw.Rect(new RectF(x, rect.Y + (rect.Height - font.LineHeight) / 2, 1.5f, font.LineHeight), Theme.Text);
            }

            return changed;
        }

        /// <summary>
        /// A filled square of a color, with an edge.
        /// </summary>
        public void Swatch(RectF rect, Color color, bool selected = false)
        {
            Draw.Rect(rect, color);
            Draw.Border(rect, selected ? Theme.Text : Theme.PanelEdge, selected ? 2 : 1);
        }

        /// <summary>
        /// Starts a part that can hold more than fits, which the wheel and a bar at its right move.
        /// </summary>
        /// <param name="contentHeight">How tall everything in it is.</param>
        /// <returns>Where to draw the content: the rectangle moved up by how far it is scrolled, and narrower by the bar.</returns>
        public RectF BeginScroll(string id, RectF rect, float contentHeight)
        {
            scrolls.TryGetValue(id, out var offset);
            var most = Math.Max(0, contentHeight - rect.Height);

            if (Hovering(rect) && Input.Wheel != 0)
                offset -= Input.Wheel * Theme.RowHeight * 2;

            var bar = new RectF(rect.Right - ScrollBarWidth, rect.Y, ScrollBarWidth, rect.Height);

            if (most > 0)
            {
                Press(id + "/bar", bar, true, out _, out var dragging);
                if (dragging)
                    offset = (Input.MouseY - rect.Y) / rect.Height * contentHeight - rect.Height / 2;
            }

            offset = Math.Clamp(offset, 0, most);
            scrolls[id] = offset;

            if (most > 0)
            {
                Draw.Rect(bar, Theme.Field);
                Draw.Rect(new RectF(bar.X, bar.Y + offset / contentHeight * bar.Height, bar.Width, rect.Height / contentHeight * bar.Height), Theme.ButtonHot);
            }

            var content = new RectF(rect.X, rect.Y, rect.Width - (most > 0 ? ScrollBarWidth + 4 : 0), rect.Height);
            Draw.PushClip(content);
            openScrolls.Add((id, rect, contentHeight));

            return new RectF(content.X, content.Y - offset, content.Width, contentHeight);
        }

        public void EndScroll()
        {
            openScrolls.RemoveAt(openScrolls.Count - 1);
            Draw.PopClip();
        }

        // Follows the main button on a widget: down on it holds it, and up while still on it is a click.
        private bool Press(string id, RectF rect, bool enabled, out bool hot, out bool down)
        {
            hot = enabled && Hovering(rect) && (held == null || held == id);

            if (hot && Input.MousePressed)
                held = id;

            down = enabled && Enabled && held == id;

            return down && hot && Input.MouseReleased;
        }
    }
}
