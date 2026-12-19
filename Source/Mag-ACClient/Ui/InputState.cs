using System;
using System.Collections.Generic;

namespace Mag_ACClient.Ui
{
    /// <summary>
    /// What the player did since the last frame.
    /// The window fills one in, and so does a test.
    /// </summary>
    internal sealed class InputState
    {
        /// <summary>
        /// Where the pointer is, in the screens' units.
        /// </summary>
        public float MouseX;
        public float MouseY;

        /// <summary>
        /// Whether the main button is held.
        /// </summary>
        public bool MouseDown;

        /// <summary>
        /// Whether it went down, or came up, since the last frame.
        /// </summary>
        public bool MousePressed;
        public bool MouseReleased;

        /// <summary>
        /// How far the wheel turned, in notches: away from the player is more than 0.
        /// </summary>
        public float Wheel;

        /// <summary>
        /// Whether a Shift key is held, and likewise a Control key.
        /// </summary>
        public bool Shift;
        public bool Control;

        /// <summary>
        /// The characters typed, in order.
        /// </summary>
        public List<char> Typed { get; } = new List<char>();

        /// <summary>
        /// The keys pressed, in order, with one more for each time a held key repeats.
        /// </summary>
        public List<UiKey> Keys { get; } = new List<UiKey>();

        /// <summary>
        /// Forgets what happened in the frame, and keeps where the pointer is and whether its button is held.
        /// </summary>
        public void EndFrame()
        {
            MousePressed = false;
            MouseReleased = false;
            Wheel = 0;
            Typed.Clear();
            Keys.Clear();
        }

        /// <summary>
        /// Whether the key was pressed, which uses the press up: a second asker in the frame is told no.
        /// </summary>
        public bool Take(UiKey key)
        {
            return Keys.Remove(key);
        }
    }
}
