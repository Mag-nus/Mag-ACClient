using System;
using System.Collections.Generic;

using Mag_ACClient.Tui.Drawing;
using Mag_ACClient.Tui.Layout;

namespace Mag_ACClient.Tui.Views
{
    /// <summary>
    /// Draws the whole screen from the model: the windows where the settings put them, and a box on top if one is up.
    /// </summary>
    internal static class GameView
    {
        /// <summary>
        /// Draws a frame, and returns where the text cursor goes, or null to hide it.
        /// </summary>
        public static (int X, int Y)? Draw(ScreenBuffer buffer, UiModel model, TuiSettings settings)
        {
            (int X, int Y)? cursor = null;

            switch (model.Screen)
            {
                case AppScreen.Selection:
                    cursor = SelectionView.Draw(buffer, model);
                    break;

                case AppScreen.Game:
                    cursor = DrawWindows(buffer, model, settings);
                    break;

                default:
                    WaitingView.Draw(buffer, model);
                    break;
            }

            if (model.Dialog != null)
            {
                DialogBox.Draw(buffer, model.Dialog);
                cursor = null;
            }

            return cursor;
        }

        /// <summary>
        /// Where the settings put each window on a screen of this size.
        /// </summary>
        public static Dictionary<string, Rect> Arrange(TuiSettings settings, int width, int height)
        {
            return LayoutSolver.Solve(settings.Choose(width, height).Root, new Rect(0, 0, width, height));
        }

        /// <summary>
        /// A window's frame: the settings', over the window's usual one.
        /// </summary>
        public static WindowFrame GetFrame(TuiSettings settings, string window)
        {
            return settings.GetFrame(window, Usual(window));
        }

        private static (int X, int Y)? DrawWindows(ScreenBuffer buffer, UiModel model, TuiSettings settings)
        {
            (int X, int Y)? cursor = null;

            foreach (var pair in Arrange(settings, buffer.Width, buffer.Height))
            {
                var frame = GetFrame(settings, pair.Key);
                var area = pair.Value;

                switch (pair.Key)
                {
                    case WindowNames.Vitals:
                        VitalsWindow.Draw(buffer, area, frame, model);
                        break;

                    case WindowNames.Status:
                        StatusWindow.Draw(buffer, area, frame, model);
                        break;

                    case WindowNames.Dashboard:
                        DashboardWindow.Draw(buffer, area, frame, model.Focus == FocusedPane.Dashboard, model);
                        break;

                    case WindowNames.Chat:
                        ChatWindow.Draw(buffer, area, frame, model.Focus == FocusedPane.Chat, model);
                        break;

                    case WindowNames.Context:
                        ContextWindow.Draw(buffer, area, frame, model.Focus == FocusedPane.Context, model);
                        break;

                    case WindowNames.Target:
                        TargetWindow.Draw(buffer, area, frame, model);
                        break;

                    case WindowNames.Input:
                        cursor = InputWindow.Draw(buffer, area, frame, model.Focus == FocusedPane.Input, model);
                        break;

                    case WindowNames.Network:
                        NetworkWindow.Draw(buffer, area, frame, model);
                        break;
                }
            }

            return cursor;
        }

        /// <summary>
        /// Each window's frame when the settings say nothing about it: a plain border that turns double with the keyboard, and the bar a rule.
        /// A null title is one the window writes for itself.
        /// </summary>
        private static WindowFrame Usual(string window)
        {
            switch (window)
            {
                case WindowNames.Vitals:
                    return WindowFrame.Pane(" Vitals ");

                case WindowNames.Status:
                    return WindowFrame.Pane(" Status ");

                case WindowNames.Input:
                    return WindowFrame.Pane(" Input ([ENTER] to focus) ");

                case WindowNames.Target:
                    return WindowFrame.Pane(null) with { TopOnly = true };

                default:
                    return WindowFrame.Pane(null);
            }
        }
    }
}
