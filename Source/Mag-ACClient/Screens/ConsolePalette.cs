using System;

using ACE.Entity.Enum;
using Mag_ACClient.Core;
using Mag_ACClient.Rendering;
using Mag_ACClient.Ui;

namespace Mag_ACClient.Screens
{
    /// <summary>
    /// The colors of the console's text, which are this client's own.
    /// </summary>
    internal static class ConsolePalette
    {
        /// <summary>
        /// What the client itself tells the player.
        /// </summary>
        public static readonly Color Notice = Color.Rgb(0xE6D9A0);

        private static readonly Color Error = Color.Rgb(0xE8806B);
        private static readonly Color Tell = Color.Rgb(0xD78BD9);
        private static readonly Color Combat = Color.Rgb(0xE89A8A);
        private static readonly Color Magic = Color.Rgb(0xB9A2F0);
        private static readonly Color Fellowship = Color.Rgb(0x9FD98A);
        private static readonly Color Allegiance = Color.Rgb(0x8FD3E8);
        private static readonly Color Broadcast = Color.Rgb(0x8FB4F0);
        private static readonly Color Deed = Color.Rgb(0x7FCFD0);

        public static Color Of(ChatMessage chat)
        {
            switch (chat.Kind)
            {
                case ChatKind.Error:
                    return Error;

                case ChatKind.Tell:
                    return Tell;

                case ChatKind.Emote:
                    return Theme.Good;

                case ChatKind.Popup:
                    return Theme.Warning;
            }

            switch (chat.Type)
            {
                case ChatMessageType.Tell:
                case ChatMessageType.OutgoingTell:
                case ChatMessageType.AdminTell:
                    return Tell;

                case ChatMessageType.Emote:
                    return Theme.Good;

                case ChatMessageType.Combat:
                case ChatMessageType.CombatEnemy:
                case ChatMessageType.CombatSelf:
                    return Combat;

                case ChatMessageType.Magic:
                case ChatMessageType.Spellcasting:
                    return Magic;

                case ChatMessageType.Fellowship:
                    return Fellowship;

                case ChatMessageType.Allegiance:
                    return Allegiance;

                case ChatMessageType.Help:
                case ChatMessageType.Advancement:
                    return Theme.Warning;

                case ChatMessageType.Broadcast:
                case ChatMessageType.System:
                case ChatMessageType.WorldBroadcast:
                    return Broadcast;

                case ChatMessageType.Appraisal:
                case ChatMessageType.Recall:
                case ChatMessageType.Craft:
                case ChatMessageType.Salvaging:
                    return Deed;
            }

            // A channel or a chat room with no type of its own.
            return chat.Kind == ChatKind.Channel || chat.Kind == ChatKind.Room ? Notice : Theme.Text;
        }
    }
}
