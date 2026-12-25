using System;
using System.Collections.Generic;
using System.Numerics;

using Silk.NET.Input;

namespace Mag_ACClient.Render
{
    /// <summary>
    /// Input sent by the automation bridge, which takes the same way through the window as the real devices.
    /// </summary>
    public sealed partial class GameWindow
    {
        private readonly HashSet<Key> automationKeys = new HashSet<Key>();
        private readonly AutomationMouse automationMouse = new AutomationMouse();
        private AutomationKeyboard automationKeyboard;

        // Once driven, the window takes held keys whether or not it has the focus.
        private bool automationDriven;

        private bool TakesInput => windowFocused || automationDriven;

        private IKeyboard Keyboard => input != null && input.Keyboards.Count > 0 ? automationKeyboard ??= new AutomationKeyboard(input.Keyboards[0], automationKeys) : null;

        internal bool SetAutomationKey(string keyName, bool down)
        {
            var key = ParseKey(keyName);
            if (!key.HasValue)
                return false;

            automationDriven = true;
            LastInputSeconds = elapsedSeconds;
            if (down && automationKeys.Add(key.Value))
                OnKeyDown(key.Value);
            else if (!down && automationKeys.Remove(key.Value))
                OnKeyUp(key.Value);
            return true;
        }

        /// <param name="x">In framebuffer pixels, as a screenshot shows them.</param>
        internal void MoveAutomationMouse(int x, int y)
        {
            automationDriven = true;
            var (width, height) = ToFramebufferPoint(new Vector2(window.Size.X, window.Size.Y));
            automationMouse.Move(new Vector2(x * (float)window.Size.X / width, y * (float)window.Size.Y / height));
        }

        internal void SetAutomationButton(MouseButton button, bool down)
        {
            automationDriven = true;
            automationMouse.SetButton(button, down);
        }

        /// <param name="notches">Positive turns the wheel away from the user, as a real one reports it.</param>
        internal void TurnAutomationWheel(float notches)
        {
            automationDriven = true;
            automationMouse.Turn(notches);
        }

        /// <summary>
        /// The real keyboard, with the keys that the automation holds added to it.
        /// </summary>
        private sealed class AutomationKeyboard : IKeyboard
        {
            private readonly IKeyboard keyboard;
            private readonly HashSet<Key> held;

            public AutomationKeyboard(IKeyboard keyboard, HashSet<Key> held)
            {
                this.keyboard = keyboard;
                this.held = held;
            }

            public string Name => keyboard.Name;
            public int Index => keyboard.Index;
            public bool IsConnected => keyboard.IsConnected;
            public IReadOnlyList<Key> SupportedKeys => keyboard.SupportedKeys;

            public string ClipboardText
            {
                get => keyboard.ClipboardText;
                set => keyboard.ClipboardText = value;
            }

            public bool IsKeyPressed(Key key) => held.Contains(key) || keyboard.IsKeyPressed(key);
            public bool IsScancodePressed(int scancode) => keyboard.IsScancodePressed(scancode);
            public void BeginInput() => keyboard.BeginInput();
            public void EndInput() => keyboard.EndInput();

            public event Action<IKeyboard, Key, int> KeyDown
            {
                add => keyboard.KeyDown += value;
                remove => keyboard.KeyDown -= value;
            }

            public event Action<IKeyboard, Key, int> KeyUp
            {
                add => keyboard.KeyUp += value;
                remove => keyboard.KeyUp -= value;
            }

            public event Action<IKeyboard, char> KeyChar
            {
                add => keyboard.KeyChar += value;
                remove => keyboard.KeyChar -= value;
            }
        }

        /// <summary>
        /// A mouse with no device behind it, wired as the real ones are. It has no cursor to lock.
        /// </summary>
        private sealed class AutomationMouse : IMouse
        {
            private readonly HashSet<MouseButton> held = new HashSet<MouseButton>();

            public string Name => "Automation";
            public int Index => -1;
            public bool IsConnected => true;
            public IReadOnlyList<MouseButton> SupportedButtons => Array.Empty<MouseButton>();
            public IReadOnlyList<ScrollWheel> ScrollWheels => Array.Empty<ScrollWheel>();
            public Vector2 Position { get; set; }
            public ICursor Cursor => null;
            public int DoubleClickTime { get; set; }
            public int DoubleClickRange { get; set; }

            public bool IsButtonPressed(MouseButton button) => held.Contains(button);

            public void Move(Vector2 position)
            {
                Position = position;
                MouseMove?.Invoke(this, position);
            }

            public void SetButton(MouseButton button, bool down)
            {
                if (down && held.Add(button))
                    MouseDown?.Invoke(this, button);
                else if (!down && held.Remove(button))
                    MouseUp?.Invoke(this, button);
            }

            public void Turn(float notches)
            {
                Scroll?.Invoke(this, new ScrollWheel(0, notches));
            }

            public event Action<IMouse, MouseButton> MouseDown;
            public event Action<IMouse, MouseButton> MouseUp;
            public event Action<IMouse, MouseButton, Vector2> Click { add { } remove { } }
            public event Action<IMouse, MouseButton, Vector2> DoubleClick { add { } remove { } }
            public event Action<IMouse, Vector2> MouseMove;
            public event Action<IMouse, ScrollWheel> Scroll;
        }
    }
}
