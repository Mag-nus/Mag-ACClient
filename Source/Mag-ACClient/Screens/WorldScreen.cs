using System;

using ACE.Entity.Enum;
using Mag_ACClient.Core;
using Mag_ACClient.Rendering;
using Mag_ACClient.Ui;
using Mag_ACClient.World;

namespace Mag_ACClient.Screens
{
    /// <summary>
    /// The world, once a character is in it: the view of the ground and the objects around the character, with their names written over it,
    /// and the console.
    /// It has none of the game's windows or controls yet.
    /// </summary>
    internal sealed class WorldScreen
    {
        public const string Waiting = "Waiting for the server to place the character";
        public const string Indoors = "Indoors: only the objects are drawn";

        // How many rows of text the console shows, and how wide it may be, in the screens' units.
        private const int ConsoleRows = 9;
        private const float ConsoleNarrowest = 360;
        private const float ConsoleWidest = 760;

        private readonly WorldScene scene = new WorldScene();
        private bool hasView;

        /// <summary>
        /// What the renderer is to draw behind this frame's text, or null while there is nothing to see.
        /// </summary>
        public WorldFrame Frame => hasView ? scene.Frame : null;

        public GameConsole Console { get; } = new GameConsole();

        /// <summary>
        /// Puts something the character heard into the console.
        /// </summary>
        public void Hear(ChatMessage chat, uint characterId)
        {
            Console.Add(ChatWording.Of(chat, characterId), ConsolePalette.Of(chat));
        }

        /// <summary>
        /// Puts something the client itself has to say into the console.
        /// </summary>
        public void Tell(string text)
        {
            Console.Add(text, ConsolePalette.Notice);
        }

        /// <param name="area">The whole window, which the view fills.</param>
        public WorldAction Draw(UiContext ui, RectF area, GameClient client)
        {
            var font = ui.Fonts.Normal;
            var consoleWidth = Math.Min(Math.Clamp(area.Width * 0.5f, ConsoleNarrowest, ConsoleWidest), area.Width - 2 * Theme.Padding);
            var consoleHeight = ConsoleRows * font.LineHeight + font.LineHeight + 16;
            var consoleArea = new RectF(area.X + Theme.Padding, area.Bottom - Theme.Padding - consoleHeight, consoleWidth, consoleHeight);

            // The wheel moves the console's text when the pointer is over it, and the camera otherwise.
            if (ui.Enabled && ui.Input.Wheel != 0)
            {
                if (ui.Hovering(consoleArea))
                    Console.TurnWheel(ui.Input.Wheel);
                else
                    scene.Zoom(ui.Input.Wheel);
            }

            hasView = scene.Update(client, area.Width, area.Height);

            if (!hasView)
            {
                ui.Label(area, Waiting, ui.Fonts.Large, Theme.DimText, Align.Center);
            }
            else
            {
                var small = ui.Fonts.Small;

                // What isn't drawn is said, so that an empty view isn't taken for a broken one.
                if (scene.IsIndoors)
                    ui.Label(new RectF(area.X, area.Y + Theme.Padding, area.Width, small.LineHeight), Indoors, small, Theme.Warning, Align.Center);

                foreach (var label in scene.Labels)
                {
                    var left = MathF.Round(label.X - small.Measure(label.Text) / 2);
                    var top = MathF.Round(label.Y - small.LineHeight);

                    // A dark copy behind the letters keeps them readable over any ground.
                    ui.Draw.Text(small, label.Text, left + 1, top + 1, WorldPalette.LabelShadow);
                    ui.Draw.Text(small, label.Text, left, top, label.Color);
                }
            }

            // retail: the dat's keymap gives Shift+Escape to the action that logs the character off, and Escape alone to another.
            var logsOut = ui.Enabled && ui.Input.Shift && ui.Input.Take(UiKey.Escape);

            var line = Console.Draw(ui, consoleArea, client.Character.HasOption(CharacterOptions1.StayInChatMode));

            if (line != null)
                Send(client, line);

            return logsOut ? WorldAction.LogOut : WorldAction.None;
        }

        /// <summary>
        /// Forgets the world that was shown, for when the character leaves it.
        /// </summary>
        public void Reset()
        {
            scene.Reset();
            Console.Reset();
            hasView = false;
        }

        // The line goes the way one typed into the retail client's chat box does, and no command is added to that client's.
        private void Send(GameClient client, string line)
        {
            try
            {
                var result = client.Chat.Submit(line);

                if (result.Message != null)
                    Tell(result.Message);
            }
            catch (InvalidOperationException e)
            {
                Tell(e.Message);
            }
        }
    }
}
