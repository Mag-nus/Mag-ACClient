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

            // retail: HearSpeech and HandleRangedTalkEvent drop speech from no one.
            if (chat.Kind == ChatKind.Speech && chat.SenderId == 0)
                return;

            var playerId = client.Objects.PlayerId;
            var ranged = (GameMessageOpcode)arrived.Opcode == GameMessageOpcode.HearRangedSpeech;
            // retail: HearDirectSpeech takes a tell as the character's own thought when it was said to its sender.
            // HandleRangedTalkEvent has no such case: the character's own ranged speech reads as anyone's.
            var own = chat.Kind == ChatKind.Tell ? chat.SenderId == chat.TargetId : !ranged && chat.SenderId != 0 && chat.SenderId == playerId;

            // retail: Handle_Communication__HearSoulEmote ignores the character's own, which was shown when it was made.
            if (own && (GameMessageOpcode)arrived.Opcode == GameMessageOpcode.SoulEmote)
                return;

            // retail: gmCCommunicationSystem drops a chat room line that isn't safe to show.
            if (chat.Kind == ChatKind.Room && (!Mag_ACClient.Core.Chat.IsMessageSafe(chat.Text) || !client.Chat.TryMatchRoom(chat)))
                return;

            if (!own && chat.Kind is ChatKind.Speech or ChatKind.Emote && !IsWithinEarshot(chat, ranged))
                return;

            var senderName = chat.SenderName;
            // retail: ClientCommunicationSystem HearDirectSpeech and HearEmote treat names as HearSpeech does; a soul emote is left alone
            var garbled = !own && !ranged && chat.Kind is ChatKind.Speech or ChatKind.Tell or ChatKind.Emote
                && (GameMessageOpcode)arrived.Opcode != GameMessageOpcode.SoulEmote && !string.IsNullOrEmpty(senderName)
                ? OlthoiSpeech.Garble(ref senderName, hud?.IsPlayerOlthoi == true, client.Character.GetBool(PropertyBool.NoOlthoiTalk) == true)
                : null;

            var (line, type) = ChatLineFormatter.Format(chat.Kind, chat.Text, senderName, chat.SenderId, own, chat.Channel, chat.RoomType, chat.Type);
            line = garbled ?? line;
            if (string.IsNullOrEmpty(line) || client.Squelches.Hides(chat))
                return;

            if (chat.Kind == ChatKind.Tell)
            {
                // retail: HearDirectSpeech shows nothing of a tell between two others, unless it is garbled.
                if (!own && garbled == null && chat.TargetId != playerId)
                    return;

                if (hud != null)
                    hud.Chat.LastTellSender = client.Chat.LastTellerName;
            }

            // retail: Handle_Communication__TextboxString hides a player killer death notice from whoever doesn't hear them.
            if (chat.Kind == ChatKind.ServerText && line.Contains("[PKDe]", StringComparison.Ordinal))
            {
                if (!client.Character.HasOption(CharacterOptions2.HearPKDeath))
                    return;
                line = line.Replace("[PKDe]", string.Empty, StringComparison.Ordinal);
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

        // retail: gmCCommunicationSystem::CanHear hears up to the radar's range, and whom it doesn't know.
        // Ranged speech is heard up to its range in three dimensions, from a known speaker only (ACCWeenieObject::ObjectsInRange).
        private bool IsWithinEarshot(ChatMessage chat, bool ranged)
        {
            if (!playerBodyInitialized || chat.SenderId == client.Objects.PlayerId)
                return true;

            if (!client.Objects.TryGet(chat.SenderId, out var sender) || !sender.Position.IsInWorld)
                return !ranged;

            var origin = ResolveObjectOrigin(sender);
            return ranged
                ? (origin - playerBody.WorldOrigin).Length() <= chat.Range
                : SelectionController.IsWithinSelectionRange(playerBody.WorldOrigin, origin, DatWorldCollision.IsIndoor(playerBody.CellId));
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
            return client != null && Mag_ACClient.Core.Chat.MaskCovers(client.Squelches.Everyone.Filters, type);
        }
    }
}
