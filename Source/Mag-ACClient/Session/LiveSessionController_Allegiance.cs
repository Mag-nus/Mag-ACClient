using System;

using ACE.Entity.Enum;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameActions;

using Mag_ACClient.Core;
using Mag_ACClient.Core.Networking;
using Mag_ACClient.UI;

namespace Mag_ACClient
{
    public sealed partial class LiveSessionController
    {
        private const string SpecifyName = "Please specify an actual name.";
        private const string SpecifyMember = "Please specify the name of an allegiance member.";
        private const uint NotValidCommandCode = 0x26;

        private void ShowNotice(string text) => hud?.AddChatMessage(text, null, (ChatMessageType)ChatManager.TransientNoticeChannel);

        private void ShowInfo(string text) => hud?.AddChatMessage(text, ChatManager.GetChannelColor(ChatMessageType.Broadcast), ChatMessageType.Broadcast);

        // retail: ClientCommunicationSystem::DoCommand, when a command's own function says the command was wrong
        private void ShowNotValid() => ShowFailure(NotValidCommandCode);

        // The words as one name, without the plus signs that mark a server's staff. retail: JoinArgsAsName
        private static string JoinName(ReadOnlySpan<string> words) => string.Join(' ', words).Trim().TrimStart('+');

        private void SendAllegianceAction<T>(in T action) where T : IGameAction<T> => client.Session.SendAction(action);

        // retail: ClientCommunicationSystem::DoAllegiance
        private void HandleAllegianceCommand(ReadOnlySpan<string> words)
        {
            if (client == null || client.Session.State != ClientSessionState.InWorld)
                return;

            var sub = words.Length > 0 ? words[0].ToLowerInvariant() : string.Empty;
            var rest = words.Length > 0 ? words[1..] : words;
            switch (sub)
            {
                case "boot":
                    BootFromAllegiance(rest);
                    break;
                case "info":
                    var member = JoinName(rest);
                    if (member.Length == 0)
                        ShowNotice(SpecifyName);
                    else
                        SendAllegianceAction(new GameActionAllegianceInfoRequest(member));
                    break;
                case "chat":
                case "ch":
                    HandleAllegianceChatCommand(rest);
                    break;
                case "broadcast":
                case "br":
                    if (rest.Length > 0)
                        client.Chat.SendToChannel(Channel.AllegianceBroadcast, string.Join(' ', rest));
                    break;
                case "ban":
                    HandleAllegianceBanCommand(rest);
                    break;
                case "officer":
                    HandleAllegianceOfficerCommand(rest);
                    break;
                case "title":
                    HandleAllegianceTitleCommand(rest);
                    break;
                case "hometown":
                case "ho":
                    SendAllegianceAction(new GameActionRecallAllegianceHometown());
                    break;
                case "motd":
                    HandleMotdCommand(rest);
                    break;
                case "name":
                    HandleAllegianceNameCommand(rest);
                    break;
                case "lock":
                    HandleAllegianceLockCommand(rest);
                    break;
                case "house":
                    HandleAllegianceHouseCommand(rest);
                    break;
                default:
                    ShowNotice("Please see @help Allegiance for more information on how to use this command.");
                    break;
            }
        }

        // retail: ClientCommunicationSystem::DoMotd
        private void HandleMotdCommand(ReadOnlySpan<string> words)
        {
            if (client == null || client.Session.State != ClientSessionState.InWorld)
                return;

            if (words.Length == 0)
                SendAllegianceAction(new GameActionQueryMotd());
            else if (words[0].Equals("set", StringComparison.OrdinalIgnoreCase))
                SendAllegianceAction(new GameActionSetMotd(string.Join(' ', words[1..])));
            else if (words[0].Equals("clear", StringComparison.OrdinalIgnoreCase))
                SendAllegianceAction(new GameActionClearMotd());
            else
                ShowNotValid();
        }

        // retail: ClientCommunicationSystem::DoAllegianceName
        private void HandleAllegianceNameCommand(ReadOnlySpan<string> words)
        {
            if (words.Length == 0)
                SendAllegianceAction(new GameActionQueryAllegianceName());
            else if (words[0].Equals("set", StringComparison.OrdinalIgnoreCase))
                SendAllegianceAction(new GameActionSetAllegianceName(string.Join(' ', words[1..]).Trim()));
            else if (words[0].Equals("clear", StringComparison.OrdinalIgnoreCase))
                SendAllegianceAction(new GameActionClearAllegianceName());
            else
                ShowNotValid();
        }

        // retail: ClientCommunicationSystem::DoAllegianceBoot
        private void BootFromAllegiance(ReadOnlySpan<string> words)
        {
            var name = JoinName(words);
            if (name.Length == 0)
            {
                ShowNotice(SpecifyName);
                return;
            }

            var at = name.IndexOf("-account", StringComparison.OrdinalIgnoreCase);
            if (at >= 0)
                name = name.Remove(at, "-account".Length).Trim();

            ShowInfo($"Attempting to boot {name}{(at >= 0 ? " (Account)" : string.Empty)}...");
            SendAllegianceAction(new GameActionBreakAllegianceBoot(name, at >= 0));
        }

        // retail: ClientCommunicationSystem::DoAllegianceChat
        private void HandleAllegianceChatCommand(ReadOnlySpan<string> words)
        {
            var sub = words.Length > 0 ? words[0].ToLowerInvariant() : string.Empty;
            var rest = words.Length > 0 ? words[1..] : words;
            var joined = string.Join(' ', rest).Trim();
            switch (sub)
            {
                case "on":
                case "off":
                    client.SetCharacterOption(CharacterOption.ListenToAllegianceChat, sub == "on");
                    break;
                case "kick":
                    var comma = joined.IndexOf(',');
                    var kicked = comma < 0 ? joined : joined.Substring(0, comma).Trim();
                    var reason = comma < 0 ? string.Empty : joined.Substring(comma + 1).Trim();
                    SendAllegianceAction(new GameActionAllegianceChatBoot(kicked, reason.Length == 0 ? "No reason given." : reason));
                    break;
                case "gag":
                case "ungag":
                    if (joined.Length == 0)
                        ShowNotice(SpecifyName);
                    else
                        SendAllegianceAction(new GameActionAllegianceChatGag(joined, sub == "gag"));
                    break;
                default:
                    ShowNotValid();
                    break;
            }
        }

        // retail: ClientCommunicationSystem::DoAllegianceBan
        private void HandleAllegianceBanCommand(ReadOnlySpan<string> words)
        {
            var sub = words.Length > 0 ? words[0].ToLowerInvariant() : string.Empty;
            if (sub == "list")
            {
                SendAllegianceAction(new GameActionListAllegianceBans());
                return;
            }

            if (sub != "add" && sub != "remove")
            {
                ShowNotValid();
                return;
            }

            var name = JoinName(words[1..]);
            if (name.Length == 0)
                ShowNotice(SpecifyName);
            else if (sub == "add")
                SendAllegianceAction(new GameActionAddAllegianceBan(name));
            else
                SendAllegianceAction(new GameActionRemoveAllegianceBan(name));
        }

        // retail: ClientCommunicationSystem::DoAllegianceOfficer
        private void HandleAllegianceOfficerCommand(ReadOnlySpan<string> words)
        {
            var sub = words.Length > 0 ? words[0].ToLowerInvariant() : "list";
            switch (sub)
            {
                case "list":
                    SendAllegianceAction(new GameActionListAllegianceOfficers());
                    break;
                case "clear":
                    SendAllegianceAction(new GameActionClearAllegianceOfficers());
                    break;
                case "remove":
                    var removed = JoinName(words[1..]);
                    if (removed.Length == 0)
                        ShowNotice(SpecifyMember);
                    else
                        SendAllegianceAction(new GameActionRemoveAllegianceOfficer(removed));
                    break;
                case "set":
                case "add":
                    if (!TryParseOfficerLevel(words, out var level))
                    {
                        ShowNotice("Please specify a valid officer level as a number between 1 and 3. Check the game help files for more information on officer levels.");
                        break;
                    }

                    var officer = JoinName(words[2..]);
                    if (officer.Length == 0)
                        ShowNotice(SpecifyMember);
                    else
                        SendAllegianceAction(new GameActionSetAllegianceOfficer(officer, level));
                    break;
                default:
                    ShowNotValid();
                    break;
            }
        }

        // The level is the second word, from 1 to 3.
        private static bool TryParseOfficerLevel(ReadOnlySpan<string> words, out uint level)
        {
            level = 0;
            return words.Length > 1 && uint.TryParse(words[1], out level) && level is >= 1 and <= 3;
        }

        // retail: ClientCommunicationSystem::DoAllegianceOfficerTitle
        private void HandleAllegianceTitleCommand(ReadOnlySpan<string> words)
        {
            var sub = words.Length > 0 ? words[0].ToLowerInvariant() : "list";
            switch (sub)
            {
                case "list":
                    SendAllegianceAction(new GameActionListAllegianceOfficerTitles());
                    break;
                case "clear":
                    SendAllegianceAction(new GameActionClearAllegianceOfficerTitles());
                    break;
                case "set":
                    if (TryParseOfficerLevel(words, out var level))
                        SendAllegianceAction(new GameActionSetAllegianceOfficerTitle(level, JoinName(words[2..])));
                    else
                        ShowNotice("Please specify a valid officer level as a number between 1 and 3.");
                    break;
                default:
                    ShowNotValid();
                    break;
            }
        }

        // retail: ClientCommunicationSystem::DoAllegianceLock
        private void HandleAllegianceLockCommand(ReadOnlySpan<string> words)
        {
            AllegianceLockAction? action = (words.Length > 0 ? words[0].ToLowerInvariant() : "check") switch
            {
                "off" => AllegianceLockAction.Off,
                "on" => AllegianceLockAction.On,
                "toggle" => AllegianceLockAction.Toggle,
                "check" => AllegianceLockAction.Check,
                _ => null
            };
            if (action.HasValue)
            {
                SendAllegianceAction(new GameActionDoAllegianceLockAction(action.Value));
                return;
            }

            if (!words[0].Equals("bypass", StringComparison.OrdinalIgnoreCase))
            {
                ShowNotValid();
                return;
            }

            var vassal = JoinName(words[1..]);
            if (vassal.Length == 0)
                SendAllegianceAction(new GameActionDoAllegianceLockAction(AllegianceLockAction.CheckApproved));
            else if (vassal.Equals("clear", StringComparison.OrdinalIgnoreCase))
                SendAllegianceAction(new GameActionDoAllegianceLockAction(AllegianceLockAction.ClearApproved));
            else
                SendAllegianceAction(new GameActionSetAllegianceApprovedVassal(vassal));
        }

        // retail: ClientCommunicationSystem::DoAllegianceHouse
        private void HandleAllegianceHouseCommand(ReadOnlySpan<string> words)
        {
            var action = words.Length < 2 ? AllegianceHouseAction.Help : (words[0].ToLowerInvariant(), words[1].ToLowerInvariant()) switch
            {
                ("guest", "open") => AllegianceHouseAction.GuestOpen,
                ("guest", "close") => AllegianceHouseAction.GuestClose,
                ("storage", "open") => AllegianceHouseAction.StorageOpen,
                ("storage", "close") => AllegianceHouseAction.StorageClose,
                _ => AllegianceHouseAction.Undef
            };
            if (action == AllegianceHouseAction.Undef)
                ShowNotValid();
            else
                SendAllegianceAction(new GameActionDoAllegianceHouseAction(action));
        }
    }
}
