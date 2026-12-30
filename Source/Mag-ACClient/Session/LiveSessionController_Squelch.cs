using System;
using System.Collections.Generic;
using System.Text;

using ACE.Entity.Enum;
using ACE.Networking.Common.Messages.GameActions;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Core.Networking;

namespace Mag_ACClient
{
    public sealed partial class LiveSessionController
    {
        // The kinds of text a squelch can name, in order. retail: LogTextTypeEnumMapper::IsLegalChannel
        private static readonly (ChatMessageType Type, string Name)[] SquelchableTypes =
        {
            (ChatMessageType.Speech, "Speech"),
            (ChatMessageType.Tell, "Tell"),
            (ChatMessageType.Combat, "Combat"),
            (ChatMessageType.Magic, "Magic"),
            (ChatMessageType.Emote, "Emote"),
            (ChatMessageType.Appraisal, "Appraisal"),
            (ChatMessageType.Spellcasting, "Spellcasting"),
            (ChatMessageType.Allegiance, "Allegiance"),
            (ChatMessageType.Fellowship, "Fellowship"),
            (ChatMessageType.CombatEnemy, "Combat_Enemy"),
            (ChatMessageType.CombatSelf, "Combat_Self"),
            (ChatMessageType.Recall, "Recall"),
            (ChatMessageType.Craft, "Craft"),
            (ChatMessageType.Salvaging, "Salvaging")
        };

        // retail: ClientCommunicationSystem::DoSquelch, DoUnSquelch
        private void HandleSquelchCommand(ReadOnlySpan<string> words, bool squelch)
        {
            if (client == null || client.Session.State != ClientSessionState.InWorld)
                return;

            if (words.Length == 0)
            {
                ShowSquelchList();
                return;
            }

            if (!TryReadSquelchArguments(words, out var name, out var account, out var reply, out var type))
                return;

            if (reply)
            {
                name = hud?.Chat.LastTellSender ?? string.Empty;
                if (name.Length == 0)
                    ShowNotice("A player must @tell you before you can squelch them with this command.");
            }
            else if (name.Length == 0)
                ShowNotice("You have not specified a squelch target.");

            // With no name the request is still sent, and the server answers it.
            if (name.Length == 0)
            {
                if (account)
                    client.Session.SendAction(new GameActionModifyAccountSquelch(squelch, name));
                else
                    client.Session.SendAction(new GameActionModifyCharacterSquelch(squelch, 0, name, type));
            }
            else if (account)
                client.Squelches.SetAccount(name, squelch);
            else
                client.Squelches.SetCharacter(0, name, squelch, type);
        }

        // retail: ClientCommunicationSystem::PerformGlobalSquelchMod
        private void HandleFilterCommand(ReadOnlySpan<string> words, bool squelch)
        {
            if (client == null || client.Session.State != ClientSessionState.InWorld)
                return;

            if (words.Length == 0)
            {
                ShowFilterList();
                return;
            }

            if (!words[0].StartsWith('-'))
                ShowNotice("You must specify a valid message type prefixed by a dash.");
            else if (TryReadSquelchArguments(words, out var name, out var account, out var reply, out var type))
            {
                if (reply)
                {
                    name = hud?.Chat.LastTellSender ?? string.Empty;
                    if (name.Length == 0)
                        ShowNotice("A player must @tell you before you can squelch them with this command.");
                }

                if (account || name.Length > 0)
                    ShowNotice("Incorrect usage, use @help for proper arguements.");
                else
                    client.Session.SendAction(new GameActionModifyGlobalSquelch(squelch, type));
            }
        }

        // The leading words that start with a dash, then the name. retail: ClientCommunicationSystem::ProcessSquelchArgs
        private bool TryReadSquelchArguments(ReadOnlySpan<string> words, out string name, out bool account, out bool reply, out ChatMessageType type)
        {
            name = string.Empty;
            account = false;
            reply = false;
            type = ChatMessageType.AllChannels;

            var i = 0;
            for (; i < words.Length && words[i].StartsWith('-'); i++)
            {
                var flag = words[i].Substring(1);
                if (flag.Equals("reply", StringComparison.OrdinalIgnoreCase))
                    reply = true;
                else if (flag.Equals("account", StringComparison.OrdinalIgnoreCase))
                    account = true;
                else if (!TryParseRetailMessageType(flag, out type))
                {
                    ShowNotice($"\"{words[i]}\" is not a valid squelch category.");
                    return false;
                }
            }

            name = JoinName(words[i..]);
            return true;
        }

        // retail: gmCCommunicationSystem::ConvertSQToPString
        private static string FormatSquelchedTypes(IReadOnlyList<uint> mask)
        {
            if (Core.Chat.MaskCovers(mask, ChatMessageType.AllChannels))
                return "All message types";

            var names = new StringBuilder();
            foreach (var (type, name) in SquelchableTypes)
                if (Core.Chat.MaskCovers(mask, type))
                    names.Append(names.Length == 0 ? name : ", " + name);
            return names.ToString();
        }

        // retail: gmCCommunicationSystem::DoGlobalSquelchQuery
        private void ShowFilterList()
        {
            var types = FormatSquelchedTypes(client.Squelches.Everyone.Filters);
            ShowInfo($"The following types of messages are currently being filtered globally:\n{(types.Length == 0 ? "none" : types)}\n(For a list of filter options, type @help filter)");
        }

        // retail: gmCCommunicationSystem::DoSquelchQuery
        private void ShowSquelchList()
        {
            var list = new StringBuilder("(account) denotes a character whose account has also been squelched.\nFormat: Name : List of squelched message types.\n--------\n");
            var squelched = client.Squelches.Characters;
            if (squelched.Count == 0)
                list.Append("none");
            else
                list.Append('\n');

            foreach (var entry in squelched)
            {
                SquelchInfo info = entry.Info;
                list.Append($"  Name: {info.Name}{(info.IsAccount ? " (account) " : string.Empty)} {FormatSquelchedTypes(info.Filters)}\n");
            }

            ShowInfo(list.ToString().TrimEnd('\n'));
        }
    }
}
