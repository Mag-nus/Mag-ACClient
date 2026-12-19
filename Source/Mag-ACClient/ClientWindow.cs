using System;
using System.Diagnostics;

using Silk.NET.Input;
using Silk.NET.Maths;
using Silk.NET.OpenGL;
using Silk.NET.Windowing;

using Mag_ACClient.Rendering;
using Mag_ACClient.Ui;

namespace Mag_ACClient
{
    /// <summary>
    /// The window: it turns the keyboard and the mouse into an <see cref="InputState"/>, runs the <see cref="ClientApp"/> once a frame, and draws what
    /// it lists. Everything happens on the one thread that owns the window.
    /// </summary>
    internal static unsafe class ClientWindow
    {
        // retail: CInputManager takes how soon and how fast a held key repeats from Windows' keyboard settings.
        // These are what its sums give for Windows' own defaults.
        private const double KeyRepeatDelay = 0.5;
        private const double KeyRepeatInterval = 1 / 30.0;

        // The window's first size, in the screens' units.
        private const int StartWidth = 1280;
        private const int StartHeight = 820;

        public static void Run(ClientAppOptions options)
        {
            var windowOptions = WindowOptions.Default;
            windowOptions.Title = "Mag-ACClient";
            windowOptions.Size = new Vector2D<int>(StartWidth, StartHeight);
            windowOptions.VSync = true;
            windowOptions.PreferredDepthBufferBits = 24;
            // Desktop OpenGL 3.3, which has all of OpenGL ES 3.0 that the renderer keeps to.
            windowOptions.API = new GraphicsAPI(ContextAPI.OpenGL, ContextProfile.Core, ContextFlags.ForwardCompatible, new APIVersion(3, 3));

            var input = new InputState();
            var clock = Stopwatch.StartNew();
            GlRenderer renderer = null;
            WorldRenderer worldRenderer = null;
            ClientApp app = null;
            // How many pixels one of the screens' units is, and whether to work it out again.
            var scale = 1f;
            var scaleMayHaveChanged = false;
            // The key that is held, if it is one that repeats, and when it next does.
            UiKey? held = null;
            var heldRepeatsAt = 0.0;

            using (var window = Window.Create(windowOptions))
            {
                window.Load += () =>
                {
                    scale = PixelsPerUnit(window);
                    GrowForDisplay(window, scale);

                    renderer = new GlRenderer(GL.GetApi(window));
                    worldRenderer = new WorldRenderer(GL.GetApi(window));
                    app = new ClientApp(options, new UiContext(new FontSet(scale)));
                    app.Connect();

                    var devices = window.CreateInput();

                    foreach (var keyboard in devices.Keyboards)
                    {
                        keyboard.KeyChar += (_, character) => input.Typed.Add(character);
                        keyboard.KeyDown += (_, key, _) =>
                        {
                            SetModifier(input, key, true);

                            // retail: the dat's keymap gives Control+V and Shift+Insert to pasting.
                            if ((key == Key.V && input.Control) || (key == Key.Insert && input.Shift))
                                Paste(input, keyboard);

                            if (ToUiKey(key) is UiKey known)
                            {
                                input.Keys.Add(known);
                                held = Repeats(known) ? known : null;
                                heldRepeatsAt = clock.Elapsed.TotalSeconds + KeyRepeatDelay;
                            }
                        };
                        keyboard.KeyUp += (_, key, _) =>
                        {
                            SetModifier(input, key, false);

                            if (ToUiKey(key) == held)
                                held = null;
                        };
                    }

                    foreach (var mouse in devices.Mice)
                    {
                        mouse.MouseMove += (_, position) =>
                        {
                            // The mouse is told in the window's own units, which aren't the screens' where the display is scaled.
                            var toUnits = WindowPixels(window) / scale;
                            input.MouseX = position.X * toUnits;
                            input.MouseY = position.Y * toUnits;
                        };
                        mouse.MouseDown += (_, button) =>
                        {
                            if (button == MouseButton.Left)
                            {
                                input.MouseDown = true;
                                input.MousePressed = true;
                            }
                        };
                        mouse.MouseUp += (_, button) =>
                        {
                            if (button == MouseButton.Left)
                            {
                                input.MouseDown = false;
                                input.MouseReleased = true;
                            }
                        };
                        mouse.Scroll += (_, wheel) => input.Wheel += wheel.Y;
                    }
                };

                // A window that is moved or resized may have gone to a display with another scale.
                window.Move += _ => scaleMayHaveChanged = true;
                window.FocusChanged += hasFocus =>
                {
                    // A key let go while another window has the keyboard is never heard of, so none is held when this one loses it.
                    if (!hasFocus)
                    {
                        held = null;
                        input.Shift = false;
                        input.Control = false;
                    }
                };
                window.FramebufferResize += _ => scaleMayHaveChanged = true;

                window.Render += _ =>
                {
                    if (scaleMayHaveChanged)
                    {
                        scaleMayHaveChanged = false;
                        var measured = PixelsPerUnit(window);

                        if (measured != scale)
                        {
                            // The letters are drawn again at the new size, so that they stay sharp.
                            scale = measured;
                            app.Ui.Fonts = new FontSet(scale);
                            renderer.ForgetImages();
                        }
                    }

                    // A key that is held is pressed again and again, as the system's own text fields have it.
                    var now = clock.Elapsed.TotalSeconds;

                    if (held != null && now >= heldRepeatsAt)
                    {
                        // One a frame at most, so that a frame that took long isn't followed by a burst.
                        input.Keys.Add(held.Value);
                        heldRepeatsAt = Math.Max(heldRepeatsAt + KeyRepeatInterval, now);
                    }

                    // The screens are laid out in units, which a dense or a scaled display has more than one pixel to each of.
                    var pixels = window.FramebufferSize;
                    app.Frame(input, pixels.X / scale, pixels.Y / scale, now);
                    input.EndFrame();

                    var world = app.World;
                    renderer.Clear(pixels.X, pixels.Y, world != null ? world.Sky : Theme.Background);

                    if (world != null)
                        worldRenderer.Render(world, pixels.X, pixels.Y);

                    renderer.Render(app.Ui.Draw, pixels.X, pixels.Y, scale);

                    if (app.WantsToQuit)
                        window.Close();
                };

                window.Closing += () =>
                {
                    // Tells the server the client is going, and doesn't hold the window open long for it.
                    app?.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(3));
                    worldRenderer?.Dispose();
                    renderer?.Dispose();
                };

                window.Run();
            }
        }

        /// <summary>
        /// How many pixels one of the screens' units is on the window's display.
        /// macOS and Wayland size a window in units already, and give it more pixels than that on a dense display.
        /// Windows and X11 size it in pixels, and say apart how much the display is scaled: 1.5 for 150%.
        /// </summary>
        internal static float PixelsPerUnit(IWindow window)
        {
            return Math.Max(WindowPixels(window), DisplayScale(window));
        }

        // How many pixels one of the window's own units is.
        private static float WindowPixels(IWindow window)
        {
            return window.Size.X > 0 ? (float)window.FramebufferSize.X / window.Size.X : 1;
        }

        // The scale of the display the window is on, or 1 where that can't be asked.
        private static float DisplayScale(IWindow window)
        {
            try
            {
                if (window.Native?.Glfw == null)
                    return 1;

                var glfw = Silk.NET.GLFW.GlfwProvider.GLFW.Value;
                var monitors = glfw.GetMonitors(out var count);
                var index = window.Monitor?.Index ?? 0;
                var monitor = monitors != null && index >= 0 && index < count ? monitors[index] : glfw.GetPrimaryMonitor();

                if (monitor == null)
                    return 1;

                glfw.GetMonitorContentScale(monitor, out var across, out _);

                return across > 1 ? across : 1;
            }
            catch (Exception)
            {
                return 1;
            }
        }

        // Where the window is sized in pixels and the display is scaled, the window is made larger by as much, up to what the display has room for.
        private static void GrowForDisplay(IWindow window, float scale)
        {
            var grow = scale / WindowPixels(window);

            if (grow <= 1)
                return;

            try
            {
                var width = (int)(StartWidth * grow);
                var height = (int)(StartHeight * grow);
                var display = window.Monitor?.Bounds;

                if (display != null && display.Value.Size.X > 0 && display.Value.Size.Y > 0)
                {
                    // Room is left for the window's title and the desktop's own bars.
                    width = Math.Min(width, display.Value.Size.X * 9 / 10);
                    height = Math.Min(height, display.Value.Size.Y * 85 / 100);
                    window.Position = display.Value.Origin + new Vector2D<int>((display.Value.Size.X - width) / 2, (display.Value.Size.Y - height) / 2);
                }

                window.Size = new Vector2D<int>(width, height);
            }
            catch (Exception)
            {
                // The window stays as the system made it.
            }
        }

        // The keys that move through text or take it away repeat. Enter, Escape and Tab are pressed once however long they are held.
        private static bool Repeats(UiKey key)
        {
            return key != UiKey.Enter && key != UiKey.Escape && key != UiKey.Tab;
        }

        // retail: the dat's keymap names only the left Shift as its modifier. Either is taken here.
        private static void SetModifier(InputState input, Key key, bool isDown)
        {
            if (key == Key.ShiftLeft || key == Key.ShiftRight)
                input.Shift = isDown;
            else if (key == Key.ControlLeft || key == Key.ControlRight)
                input.Control = isDown;
        }

        // What is on the clipboard goes in as if it were typed, without its line ends.
        private static void Paste(InputState input, IKeyboard keyboard)
        {
            string text;

            try
            {
                text = keyboard.ClipboardText;
            }
            catch (Exception)
            {
                return;
            }

            foreach (var c in text ?? "")
            {
                if (!char.IsControl(c))
                    input.Typed.Add(c);
            }
        }

        private static UiKey? ToUiKey(Key key)
        {
            switch (key)
            {
                case Key.Enter:
                case Key.KeypadEnter: return UiKey.Enter;
                case Key.Escape: return UiKey.Escape;
                case Key.Backspace: return UiKey.Backspace;
                case Key.Delete: return UiKey.Delete;
                case Key.Tab: return UiKey.Tab;
                case Key.Up: return UiKey.Up;
                case Key.Down: return UiKey.Down;
                case Key.Left: return UiKey.Left;
                case Key.Right: return UiKey.Right;
                case Key.Home: return UiKey.Home;
                case Key.End: return UiKey.End;
                case Key.PageUp: return UiKey.PageUp;
                case Key.PageDown: return UiKey.PageDown;
                default: return null;
            }
        }
    }
}
