using System;
using System.Collections.Generic;

using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameMessages;

using Mag_ACClient.Core;
using Mag_ACClient.Core.Networking;
using Mag_ACClient.Physics;
using Mag_ACClient.UI;

namespace Mag_ACClient
{
    public sealed partial class LiveSessionController
    {
        // retail: the ClientCommunicationSystem::Handle_Communication__ functions
        private void HandleChatMessage(ArrivedMessage arrived, ChatMessage chat)
        {
            if (chat.Kind == ChatKind.Popup)
            {
                hud?.ShowPopupNotice(chat.Text);
                return;
            }

            if (chat.Kind == ChatKind.Error)
            {
                var error = chat.Error;
                ShowFailure(error.ErrorWithText != 0 ? (uint)error.ErrorWithText : (uint)error.Error, chat.Text);
                return;
            }

            var playerId = client.Objects.PlayerId;
            var own = chat.SenderId != 0 && chat.SenderId == playerId;

            // retail: Handle_Communication__HearSoulEmote ignores the character's own, which was shown when it was made.
            if (own && (GameMessageOpcode)arrived.Opcode == GameMessageOpcode.SoulEmote)
                return;

            // retail: gmCCommunicationSystem drops a chat room line that isn't safe to show.
            if (chat.Kind == ChatKind.Room && !Mag_ACClient.Core.Chat.IsMessageSafe(chat.Text))
                return;

            if (!own && chat.Kind is ChatKind.Speech or ChatKind.Emote && !IsWithinEarshot(chat))
                return;

            var senderName = chat.SenderName;
            var garbled = !own && chat.Kind == ChatKind.Speech && !string.IsNullOrEmpty(senderName)
                ? OlthoiSpeech.Garble(ref senderName, hud?.IsPlayerOlthoi == true, client.Character.GetBool(PropertyBool.NoOlthoiTalk) == true)
                : null;

            var (line, type) = ChatLineFormatter.Format(chat.Kind, chat.Text, senderName, chat.SenderId, own, chat.Channel, chat.RoomType, chat.Type);
            line = garbled ?? line;
            if (string.IsNullOrEmpty(line) || IsMessageTypeGloballySquelched(type) || (!own && IsSenderSquelched(chat, type)))
                return;

            // retail: Handle_Communication__TextboxString hides a player killer death notice from whoever doesn't hear them.
            if (line.Contains("[PKDe]", StringComparison.Ordinal))
            {
                if (!client.Character.HasOption(CharacterOptions2.HearPKDeath))
                    return;
                line = line.Replace("[PKDe]", string.Empty, StringComparison.Ordinal).TrimStart();
                if (line.Length == 0)
                    return;
            }

            if (hud != null && chat.Kind == ChatKind.Channel && !string.IsNullOrEmpty(chat.SenderName))
            {
                if (chat.Channel == Channel.Monarch)
                    hud.Chat.LastMonarchSender = chat.SenderName;
                else if (chat.Channel == Channel.Patron)
                    hud.Chat.LastPatronSender = chat.SenderName;
            }

            hud?.AddChatMessage(line, ChatManager.GetChannelColor(type), type);
        }

        // retail: gmCCommunicationSystem::CanHear hears up to the radar's range, and speech that names a range up to that.
        private bool IsWithinEarshot(ChatMessage chat)
        {
            if (!playerBodyInitialized || chat.SenderId == 0 || !client.Objects.TryGet(chat.SenderId, out var sender) || !sender.Position.IsInWorld)
                return true;

            var origin = ResolveObjectOrigin(sender);
            if (chat.Range <= 0)
                return SelectionController.IsWithinSelectionRange(playerBody.WorldOrigin, origin, DatWorldCollision.IsIndoor(playerBody.CellId));

            var offset = origin - playerBody.WorldOrigin;
            return offset.X * offset.X + offset.Y * offset.Y <= chat.Range * chat.Range;
        }

        // Shows what retail shows for a failure code from the server, which for many codes is nothing.
        private void ShowFailure(uint code, string name = null)
        {
            if (FailureMessages.TryGet(code, name, out var type, out var text))
                hud?.AddChatMessage(text, ChatManager.GetChannelColor(type), type);
        }

        // retail: gmMainChatUI::RecvNotice_SelectionChanged and UseTime
        private void SyncSpeakTarget()
        {
            if (selectedTargetId != client.Objects.PlayerId && TryGetSpeakable(selectedTargetId, out var selected))
                hud.SetSpeakTarget(selected.Id, selected.Name);
            else if (hud.SpeakTargetId != 0 && !TryGetSpeakable(hud.SpeakTargetId, out _))
                hud.SetSpeakTarget(0, null);
            hud.RevertUnavailableTalkFocus();
        }

        // A creature in radar range. retail: PublicWeenieDesc::IsTalkable
        private bool TryGetSpeakable(uint id, out KnownObject obj)
        {
            obj = null;
            return id != 0 && client.Objects.TryGet(id, out obj) && obj.Weenie.Type == ItemType.Creature && obj.Position.IsInWorld
                && SelectionController.IsWithinSelectionRange(playerBody.WorldOrigin, ResolveObjectOrigin(obj), DatWorldCollision.IsIndoor(playerBody.CellId));
        }

        private void ShowChannelNames(string heading, IReadOnlyList<string> names)
        {
            ShowInfo(heading);
            foreach (var name in names)
                ShowInfo("   " + name);
        }

        // retail: a chat room's refusals are lines in the chat window, every other one a notice at the top of the screen.
        private void ShowChatResult(ChatInputResult result)
        {
            if (string.IsNullOrEmpty(result.Message))
                return;

            if (result.Outcome == ChatInputOutcome.Refused && !result.InChat)
                ShowNotice(result.Message);
            else
                ShowInfo(result.Message);

            if (result.AlsoNotValid)
                ShowNotValid();
        }

        private bool IsMessageTypeGloballySquelched(ChatMessageType type)
        {
            var global = client?.Social.GetGlobalSquelch();
            return global.HasValue && Mag_ACClient.Core.Chat.MaskCovers(global.Value.Filters, type);
        }

        // retail: SquelchDB::IsSquelched by the speaker's ID, which a chat room asks about "all" alone and a channel line doesn't carry
        private bool IsSenderSquelched(ChatMessage chat, ChatMessageType type)
        {
            if (chat.SenderId == 0 || type == ChatMessageType.Appraisal
                || chat.Kind is not (ChatKind.Speech or ChatKind.Tell or ChatKind.Emote or ChatKind.Room))
                return false;

            var asked = chat.Kind == ChatKind.Room ? ChatMessageType.AllChannels : type;
            foreach (var squelched in client.Social.GetSquelchedCharacters())
                if (squelched.CharacterId == chat.SenderId)
                    return Mag_ACClient.Core.Chat.MaskCovers(squelched.Info.Filters, asked);

            return false;
        }
    }
}
