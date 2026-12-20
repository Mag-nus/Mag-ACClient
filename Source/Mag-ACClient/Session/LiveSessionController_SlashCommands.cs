using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;

using ACE.Common;
using ACE.DatLoader;
using ACE.Entity;
using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Client;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameActions;
using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.GameMessages;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Assets;
using Mag_ACClient.Audio;
using Mag_ACClient.Core;
using Mag_ACClient.Core.Movement;
using Mag_ACClient.Core.Networking;
using Mag_ACClient.Mods;
using Mag_ACClient.Physics;
using Mag_ACClient.Render;
using Mag_ACClient.UI;

namespace Mag_ACClient
{
    public sealed partial class LiveSessionController
    {
        private bool TryHandleLocalSlashCommand(HudController controller, string trimmed)
        {
            if (string.IsNullOrEmpty(trimmed) || (trimmed[0] != '@' && trimmed[0] != '/'))
                return false;

            var parts = trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var cmd = parts[0].Substring(1).ToLowerInvariant();
            switch (cmd)
            {
                case "logoff":
                case "logout":
                    BeginLogoff(currentContext);
                    return true;
                case "fillcomps":
                    FillVendorComponents();
                    return true;

                case "lockui":
                    controller.SetLockUi(!controller.LockUi);
                    controller.AddScreenNotice(controller.LockUi ? "UI Locked" : "UI Unlocked");
                    return true;

                case "loc":
                    controller.AddChatMessage(
                        $"Location: {controller.CoordinatesText} (Cell 0x{playerBody.CellId:X8}, World {playerBody.WorldOrigin.X:F1}, {playerBody.WorldOrigin.Y:F1}, {playerBody.WorldOrigin.Z:F1})",
                        ChatManager.GetChannelColor(ChatMessageType.Broadcast),
                        ChatMessageType.Broadcast);
                    return true;

                case "day":
                    localDayOverride = !(localDayOverride ?? lastPersistentAtDay);
                    if (preferences != null)
                        preferences.PersistentAtDay = localDayOverride.Value;
                    SaveCurrentPreferences();
                    if (currentContext != null)
                        SyncLiveSky(currentContext, force: true);
                    controller.AddScreenNotice(localDayOverride.Value ? "Persistent Daytime Lighting: ON" : "Persistent Daytime Lighting: OFF");
                    return true;

                case "timestamps":
                    controller.Chat.ShowTimestamps = !controller.Chat.ShowTimestamps;
                    SaveCurrentPreferences();
                    controller.AddChatMessage(
                        $"Chat timestamps {(controller.Chat.ShowTimestamps ? "enabled" : "disabled")}.",
                        ChatManager.GetChannelColor(ChatMessageType.System),
                        ChatMessageType.System);
                    return true;

                case "tab":
                    if (parts.Length >= 2 && int.TryParse(parts[1], out var tabIdx) && tabIdx >= 0 && tabIdx < ChatManager.TabCount)
                    {
                        controller.Chat.SelectTab(tabIdx);
                        return true;
                    }
                    controller.AddChatMessage("Usage: @tab <0-4>", ChatManager.GetChannelColor(ChatMessageType.System), ChatMessageType.System);
                    return true;

                case "filter":
                    if (parts.Length >= 3 && int.TryParse(parts[1], out var fTab) && Enum.TryParse<ChatMessageType>(parts[2], ignoreCase: true, out var chType) && fTab >= 0 && fTab < ChatManager.TabCount)
                    {
                        var enabled = controller.Chat.ToggleTabChannel(fTab, chType);
                        controller.AddChatMessage(
                            $"Tab {fTab} ({controller.Chat.Tabs[fTab].Name}): {chType} {(enabled ? "ON" : "OFF")}.",
                            ChatManager.GetChannelColor(ChatMessageType.System),
                            ChatMessageType.System);
                        return true;
                    }
                    controller.AddChatMessage("Usage: @filter <0-4> <ChannelName>", ChatManager.GetChannelColor(ChatMessageType.System), ChatMessageType.System);
                    return true;

                case "house":
                    return HandleHouseSlashCommand(controller, parts);

                case "die":
                    return HandleDieSlashCommand(controller, parts);

                case "corpse":
                case "cor":
                    return HandleCorpseSlashCommand(controller);

                case "consent":
                    return HandleConsentSlashCommand(controller, parts);

                case "permit":
                    return HandlePermitSlashCommand(controller, parts);

                case "pklite":
                case "pkl":
                    return HandlePkLiteSlashCommand(controller, parts);

                case "pkarena":
                case "pka":
                    return HandlePkArenaSlashCommand(controller, parts, pkLite: false);

                case "pklarena":
                case "pla":
                    return HandlePkArenaSlashCommand(controller, parts, pkLite: true);

                case "allegiance":
                case "all":
                    return HandleAllegianceSlashCommand(controller, parts);

                case "motd":
                    return HandleMotdSlashCommand(controller, trimmed, parts);

                case "friends":
                case "friend":
                    return HandleFriendsSlashCommand(controller, parts);

                case "squelch":
                    return HandleSquelchSlashCommand(controller, parts, squelch: true);

                case "unsquelch":
                    return HandleSquelchSlashCommand(controller, parts, squelch: false);

                case "title":
                    return HandleTitleSlashCommand(controller, parts);

                case "endurance":
                case "end":
                    return HandleEnduranceSlashCommand(controller);

                case "mods":
                case "mod":
                    return HandleModsSlashCommand(controller, parts);

                default:
                    return ModManager.TryDispatchCommand(cmd, parts, controller, client);
            }
        }

        private static bool HandleModsSlashCommand(HudController controller, string[] parts)
        {
            var sysColor = ChatManager.GetChannelColor(ChatMessageType.System);
            var sub = parts.Length >= 2 ? parts[1].ToLowerInvariant() : "list";
            switch (sub)
            {
                case "list":
                    if (ModManager.ModsDisabled)
                        controller.AddChatMessage("Mods are disabled (--no-mods).", sysColor, ChatMessageType.System);
                    else if (ModManager.Mods.Count == 0)
                        controller.AddChatMessage($"No mods loaded from {ModManager.ModPath}.", sysColor, ChatMessageType.System);
                    else
                    {
                        controller.AddChatMessage($"Loaded mods ({ModManager.Mods.Count}):", sysColor, ChatMessageType.System);
                        for (var i = 0; i < ModManager.Mods.Count; i++)
                        {
                            var m = ModManager.Mods[i];
                            controller.AddChatMessage($"  {m.Meta.Name} v{m.Meta.Version} [{m.Status}] (prio={m.Meta.Priority})", sysColor, ChatMessageType.System);
                        }
                    }
                    return true;

                case "reload":
                    ModManager.ReloadAll();
                    controller.AddChatMessage($"Reloaded mods ({ModManager.Mods.Count} discovered).", sysColor, ChatMessageType.System);
                    return true;

                case "enable":
                    if (parts.Length >= 3)
                    {
                        var name = string.Join(' ', parts, 2, parts.Length - 2);
                        var ok = ModManager.EnableMod(name);
                        controller.AddChatMessage(ok ? $"Enabled mod '{name}'." : $"Failed to enable mod '{name}'.", sysColor, ChatMessageType.System);
                        return true;
                    }
                    break;

                case "disable":
                    if (parts.Length >= 3)
                    {
                        var name = string.Join(' ', parts, 2, parts.Length - 2);
                        var ok = ModManager.DisableMod(name);
                        controller.AddChatMessage(ok ? $"Disabled mod '{name}'." : $"Mod '{name}' not found.", sysColor, ChatMessageType.System);
                        return true;
                    }
                    break;
            }

            controller.AddChatMessage("Usage: @mods [list | reload | enable <name> | disable <name>]", sysColor, ChatMessageType.System);
            return true;
        }

        private bool HandleDieSlashCommand(HudController controller, string[] parts)
        {
            if (parts.Length > 1)
            {
                controller.AddChatMessage(
                    "Please see @help die for more information on how to use this command.",
                    ChatManager.GetChannelColor((ChatMessageType)ChatManager.TransientNoticeChannel),
                    (ChatMessageType)ChatManager.TransientNoticeChannel);
                return true;
            }

            controller.ShowLocalConfirmation(
                "Do you really want to kill your character? You may drop items and accrue a vitae penalty.",
                accepted =>
                {
                    if (accepted && client != null && client.Session.State == ClientSessionState.InWorld)
                        client.Session.SendAction(new GameActionSuicide());
                });
            return true;
        }

        private bool HandleCorpseSlashCommand(HudController controller)
        {
            var corpsePos = client?.Character.GetPosition(PositionType.LastOutsideDeath);
            string text;
            if (corpsePos.HasValue && corpsePos.Value.Cell != 0 && HudMapState.TryCellIdToCoords(corpsePos.Value.Cell, out var cx, out var cy))
                text = $"The last time you died outside, your corpse was located at ({HudMapState.FormatCoordinates(cx, cy)}).";
            else
                text = "We're sorry, but we have no record of your last outside corpse location.";

            controller.AddChatMessage(text, ChatManager.GetChannelColor(ChatMessageType.Broadcast), ChatMessageType.Broadcast);
            return true;
        }

        private bool HandleConsentSlashCommand(HudController controller, string[] parts)
        {
            if (client == null || parts.Length < 2)
            {
                controller.AddChatMessage("Usage: @consent on | off | who | clear | remove <name>", ChatManager.GetChannelColor(ChatMessageType.System), ChatMessageType.System);
                return true;
            }

            var sub = parts[1].ToLowerInvariant();
            switch (sub)
            {
                case "on":
                    client.SetCharacterOption(CharacterOption.AcceptCorpseLootingPermissions, true);
                    controller.AddChatMessage("You can now accept corpse looting permissions from other players.", ChatManager.GetChannelColor(ChatMessageType.Broadcast), ChatMessageType.Broadcast);
                    return true;
                case "off":
                    client.SetCharacterOption(CharacterOption.AcceptCorpseLootingPermissions, false);
                    controller.AddChatMessage("You are no longer accepting corpse looting permissions from other players.", ChatManager.GetChannelColor(ChatMessageType.Broadcast), ChatMessageType.Broadcast);
                    return true;
                case "who":
                    client.Session.SendAction(new GameActionDisplayPlayerConsentList());
                    return true;
                case "clear":
                    client.Session.SendAction(new GameActionClearPlayerConsentList());
                    return true;
                case "remove":
                    if (parts.Length < 3)
                    {
                        controller.AddChatMessage("Please specify a person to remove from your consent list.", ChatManager.GetChannelColor(ChatMessageType.System), ChatMessageType.System);
                        return true;
                    }
                    client.Session.SendAction(new GameActionRemoveFromPlayerConsentList(string.Join(' ', parts, 2, parts.Length - 2)));
                    return true;
                default:
                    controller.AddChatMessage("Please specify a valid consent command.", ChatManager.GetChannelColor(ChatMessageType.System), ChatMessageType.System);
                    return true;
            }
        }

        private bool HandlePermitSlashCommand(HudController controller, string[] parts)
        {
            if (client == null || parts.Length < 2)
            {
                controller.AddChatMessage("Please specify a valid permit command.", ChatManager.GetChannelColor(ChatMessageType.System), ChatMessageType.System);
                return true;
            }

            var sub = parts[1].ToLowerInvariant();
            if (sub != "add" && sub != "remove")
            {
                controller.AddChatMessage("Please specify a valid permit command.", ChatManager.GetChannelColor(ChatMessageType.System), ChatMessageType.System);
                return true;
            }

            if (parts.Length < 3)
            {
                controller.AddChatMessage("Please specify a person for the permit command.", ChatManager.GetChannelColor(ChatMessageType.System), ChatMessageType.System);
                return true;
            }

            var targetName = string.Join(' ', parts, 2, parts.Length - 2);
            if (sub == "add")
                client.Session.SendAction(new GameActionAddPlayerPermission(targetName));
            else
                client.Session.SendAction(new GameActionRemovePlayerPermission(targetName));
            return true;
        }

        private bool IsPlayerCurrentlyPk()
        {
            var flags = client?.Objects.Player?.Weenie.ObjectFlags ?? ObjectDescriptionFlag.None;
            if ((flags & ObjectDescriptionFlag.PlayerKiller) != 0)
                return true;
            var status = (PlayerKillerStatus)(client?.Character.GetInt(PropertyInt.PlayerKillerStatus) ?? 0);
            return status.HasFlag(PlayerKillerStatus.PK);
        }

        private bool IsPlayerCurrentlyPkLite()
        {
            var flags = client?.Objects.Player?.Weenie.ObjectFlags ?? ObjectDescriptionFlag.None;
            if ((flags & ObjectDescriptionFlag.PkLiteStatus) != 0)
                return true;
            var status = (PlayerKillerStatus)(client?.Character.GetInt(PropertyInt.PlayerKillerStatus) ?? 0);
            return status.HasFlag(PlayerKillerStatus.PKLite);
        }

        private bool HandlePkLiteSlashCommand(HudController controller, string[] parts)
        {
            if (parts.Length > 1)
            {
                controller.AddChatMessage(
                    "Please see @help pklite for more information on how to use this command.",
                    ChatManager.GetChannelColor((ChatMessageType)ChatManager.TransientNoticeChannel),
                    (ChatMessageType)ChatManager.TransientNoticeChannel);
                return true;
            }

            if (IsPlayerCurrentlyPk())
            {
                controller.AddChatMessage(
                    "You can't enter PK Lite while you are a Player Killer.",
                    ChatManager.GetChannelColor((ChatMessageType)ChatManager.TransientNoticeChannel),
                    (ChatMessageType)ChatManager.TransientNoticeChannel);
                return true;
            }

            client?.Session.SendAction(new GameActionEnterPkLite());
            return true;
        }

        private bool HandlePkArenaSlashCommand(HudController controller, string[] parts, bool pkLite)
        {
            if (parts.Length > 1)
            {
                var topic = pkLite ? "pklarena" : "pkarena";
                controller.AddChatMessage(
                    $"Please see @help {topic} for more information on how to use this command.",
                    ChatManager.GetChannelColor((ChatMessageType)ChatManager.TransientNoticeChannel),
                    (ChatMessageType)ChatManager.TransientNoticeChannel);
                return true;
            }

            if (pkLite)
            {
                if (!IsPlayerCurrentlyPkLite())
                {
                    controller.AddChatMessage(
                        "You must be a Player Killer Lite to enter the PK Lite Arena.",
                        ChatManager.GetChannelColor((ChatMessageType)ChatManager.TransientNoticeChannel),
                        (ChatMessageType)ChatManager.TransientNoticeChannel);
                    return true;
                }
                client?.Session.SendAction(new GameActionTeleToPklArena());
            }
            else
            {
                if (!IsPlayerCurrentlyPk())
                {
                    controller.AddChatMessage(
                        "You must be a Player Killer to enter the PK Arena.",
                        ChatManager.GetChannelColor((ChatMessageType)ChatManager.TransientNoticeChannel),
                        (ChatMessageType)ChatManager.TransientNoticeChannel);
                    return true;
                }
                client?.Session.SendAction(new GameActionTeleToPkArena());
            }

            return true;
        }

        private bool TrySendViaTalkFocus(HudController controller, string text)
        {
            if (client == null || controller == null || string.IsNullOrWhiteSpace(text))
                return false;

            var focus = controller.ActiveTalkFocus;
            if (focus == HudChatTalkFocus.Say)
                return false;

            string commandLine;
            switch (focus)
            {
                case HudChatTalkFocus.TellSelected:
                    if (selectedTargetId == 0 || !controller.Social.IsWorldTargetPlayer || string.IsNullOrWhiteSpace(controller.TargetName))
                    {
                        controller.SetTalkFocus(HudChatTalkFocus.Say);
                        return false;
                    }
                    client.Chat.Tell(selectedTargetId, text);
                    return true;
                case HudChatTalkFocus.Fellowship:
                    commandLine = "@f " + text;
                    break;
                case HudChatTalkFocus.Patron:
                    commandLine = "@p " + text;
                    break;
                case HudChatTalkFocus.Monarch:
                    commandLine = "@m " + text;
                    break;
                case HudChatTalkFocus.Vassals:
                    commandLine = "@v " + text;
                    break;
                case HudChatTalkFocus.Allegiance:
                    commandLine = "@a " + text;
                    break;
                case HudChatTalkFocus.General:
                    commandLine = "@cg " + text;
                    break;
                case HudChatTalkFocus.Trade:
                    commandLine = "@ct " + text;
                    break;
                case HudChatTalkFocus.Lfg:
                    commandLine = "@lfg " + text;
                    break;
                case HudChatTalkFocus.Roleplay:
                    commandLine = "@rp " + text;
                    break;
                case HudChatTalkFocus.Society:
                    commandLine = "@s " + text;
                    break;
                case HudChatTalkFocus.Olthoi:
                    commandLine = "@o " + text;
                    break;
                default:
                    return false;
            }

            var result = client.Chat.Submit(commandLine);
            if (!string.IsNullOrEmpty(result.Message))
                controller.AddChatMessage(result.Message, ChatManager.GetChannelColor(ChatMessageType.System), ChatMessageType.System);
            return true;
        }

        private bool HandleAllegianceSlashCommand(HudController controller, string[] parts)
        {
            if (client == null || client.Session.State != ClientSessionState.InWorld)
                return true;

            if (parts.Length < 2)
            {
                client.Session.SendAction(new GameActionQueryAllegianceName());
                return true;
            }

            var sub = parts[1].ToLowerInvariant();
            var rest = parts.Length >= 3 ? string.Join(' ', parts, 2, parts.Length - 2) : string.Empty;
            switch (sub)
            {
                case "info":
                    client.Session.SendAction(new GameActionAllegianceInfoRequest(string.IsNullOrWhiteSpace(rest) ? controller.CharacterName : rest));
                    return true;
                case "name":
                    if (string.IsNullOrWhiteSpace(rest))
                        client.Session.SendAction(new GameActionQueryAllegianceName());
                    else if (rest.Equals("clear", StringComparison.OrdinalIgnoreCase))
                        client.Session.SendAction(new GameActionClearAllegianceName());
                    else
                        client.Session.SendAction(new GameActionSetAllegianceName(rest));
                    return true;
                case "hometown":
                    client.Session.SendAction(new GameActionRecallAllegianceHometown());
                    return true;
                case "ban":
                    if (parts.Length >= 3)
                    {
                        var banSub = parts[2].ToLowerInvariant();
                        var banTarget = parts.Length >= 4 ? string.Join(' ', parts, 3, parts.Length - 3) : string.Empty;
                        if (banSub == "list")
                            client.Session.SendAction(new GameActionListAllegianceBans());
                        else if (banSub == "add" && !string.IsNullOrWhiteSpace(banTarget))
                            client.Session.SendAction(new GameActionAddAllegianceBan(banTarget));
                        else if (banSub == "remove" && !string.IsNullOrWhiteSpace(banTarget))
                            client.Session.SendAction(new GameActionRemoveAllegianceBan(banTarget));
                        else
                            client.Session.SendAction(new GameActionAddAllegianceBan(rest));
                    }
                    else
                        client.Session.SendAction(new GameActionListAllegianceBans());
                    return true;
                case "unban":
                    if (!string.IsNullOrWhiteSpace(rest))
                        client.Session.SendAction(new GameActionRemoveAllegianceBan(rest));
                    return true;
                case "officer":
                case "officers":
                    if (parts.Length < 3 || parts[2].Equals("list", StringComparison.OrdinalIgnoreCase))
                        client.Session.SendAction(new GameActionListAllegianceOfficers());
                    else if (parts[2].Equals("clear", StringComparison.OrdinalIgnoreCase))
                        client.Session.SendAction(new GameActionClearAllegianceOfficers());
                    else if (parts[2].Equals("remove", StringComparison.OrdinalIgnoreCase) && parts.Length >= 4)
                        client.Session.SendAction(new GameActionRemoveAllegianceOfficer(string.Join(' ', parts, 3, parts.Length - 3)));
                    else if (parts[2].Equals("set", StringComparison.OrdinalIgnoreCase) && parts.Length >= 5 && uint.TryParse(parts[3], out var lvl))
                        client.Session.SendAction(new GameActionSetAllegianceOfficer(string.Join(' ', parts, 4, parts.Length - 4), lvl));
                    else if (parts[2].Equals("titles", StringComparison.OrdinalIgnoreCase))
                    {
                        if (parts.Length >= 4 && parts[3].Equals("clear", StringComparison.OrdinalIgnoreCase))
                            client.Session.SendAction(new GameActionClearAllegianceOfficerTitles());
                        else if (parts.Length >= 5 && uint.TryParse(parts[3], out var tLvl))
                            client.Session.SendAction(new GameActionSetAllegianceOfficerTitle(tLvl, string.Join(' ', parts, 4, parts.Length - 4)));
                        else
                            client.Session.SendAction(new GameActionListAllegianceOfficerTitles());
                    }
                    return true;
                case "lock":
                    client.Session.SendAction(new GameActionDoAllegianceLockAction(AllegianceLockAction.On));
                    return true;
                case "unlock":
                    client.Session.SendAction(new GameActionDoAllegianceLockAction(AllegianceLockAction.Off));
                    return true;
                case "approve":
                    if (!string.IsNullOrWhiteSpace(rest))
                        client.Session.SendAction(new GameActionSetAllegianceApprovedVassal(rest));
                    return true;
                case "boot":
                    if (!string.IsNullOrWhiteSpace(rest))
                        client.Session.SendAction(new GameActionAllegianceChatBoot(rest, string.Empty));
                    return true;
                case "gag":
                    if (!string.IsNullOrWhiteSpace(rest))
                        client.Session.SendAction(new GameActionAllegianceChatGag(rest, true));
                    return true;
                case "ungag":
                    if (!string.IsNullOrWhiteSpace(rest))
                        client.Session.SendAction(new GameActionAllegianceChatGag(rest, false));
                    return true;
                case "chat":
                    if (!string.IsNullOrWhiteSpace(rest))
                        client.Chat.Submit("@a " + rest);
                    return true;
                default:
                    controller.AddChatMessage("Usage: /allegiance <info|name|hometown|ban|unban|officer|lock|unlock|approve|boot|gag|ungag|chat>", ChatManager.GetChannelColor(ChatMessageType.System), ChatMessageType.System);
                    return true;
            }
        }

        private bool HandleMotdSlashCommand(HudController controller, string trimmed, string[] parts)
        {
            if (client == null || client.Session.State != ClientSessionState.InWorld)
                return true;

            if (parts.Length < 2)
            {
                client.Session.SendAction(new GameActionQueryMotd());
                return true;
            }

            var sub = parts[1].ToLowerInvariant();
            if (sub == "clear")
            {
                client.Session.SendAction(new GameActionClearMotd());
                return true;
            }

            var firstSpace = trimmed.IndexOf(' ');
            var body = firstSpace >= 0 ? trimmed.Substring(firstSpace + 1).Trim() : string.Empty;
            if (sub == "set" && parts.Length >= 3)
                body = string.Join(' ', parts, 2, parts.Length - 2);
            if (!string.IsNullOrWhiteSpace(body))
                client.Session.SendAction(new GameActionSetMotd(body));
            else
                client.Session.SendAction(new GameActionQueryMotd());
            return true;
        }

        private bool HandleFriendsSlashCommand(HudController controller, string[] parts)
        {
            if (client == null || client.Session.State != ClientSessionState.InWorld)
                return true;

            if (parts.Length < 2 || parts[1].Equals("list", StringComparison.OrdinalIgnoreCase))
            {
                var friends = client.Social.GetFriends();
                if (friends.Length == 0)
                    controller.AddChatMessage("Your friends list is empty.", ChatManager.GetChannelColor(ChatMessageType.Broadcast), ChatMessageType.Broadcast);
                else
                {
                    var names = new List<string>(friends.Length);
                    for (var i = 0; i < friends.Length; i++)
                        names.Add(friends[i].IsOnline && !friends[i].AppearsOffline ? $"{friends[i].Name} (online)" : friends[i].Name);
                    controller.AddChatMessage("Friends: " + string.Join(", ", names), ChatManager.GetChannelColor(ChatMessageType.Broadcast), ChatMessageType.Broadcast);
                }
                return true;
            }

            var sub = parts[1].ToLowerInvariant();
            var target = parts.Length >= 3 ? string.Join(' ', parts, 2, parts.Length - 2) : string.Empty;
            switch (sub)
            {
                case "add":
                    if (!string.IsNullOrWhiteSpace(target))
                        client.AddFriend(target);
                    else
                        controller.AddChatMessage("Usage: /friends add <name>", ChatManager.GetChannelColor(ChatMessageType.System), ChatMessageType.System);
                    return true;
                case "remove":
                case "rem":
                    if (!string.IsNullOrWhiteSpace(target))
                    {
                        var found = Array.Find(client.Social.GetFriends(), f => string.Equals(f.Name, target, StringComparison.OrdinalIgnoreCase));
                        if (found.Id != 0)
                            client.RemoveFriend(found.Id);
                        else
                            controller.AddChatMessage($"{target} is not on your friends list.", ChatManager.GetChannelColor(ChatMessageType.System), ChatMessageType.System);
                    }
                    else
                        controller.AddChatMessage("Usage: /friends remove <name>", ChatManager.GetChannelColor(ChatMessageType.System), ChatMessageType.System);
                    return true;
                case "clear":
                case "remove_all":
                    client.Session.SendAction(new GameActionRemoveAllFriends());
                    return true;
                default:
                    controller.AddChatMessage("Usage: /friends <list|add|remove|clear> [name]", ChatManager.GetChannelColor(ChatMessageType.System), ChatMessageType.System);
                    return true;
            }
        }

        private bool HandleSquelchSlashCommand(HudController controller, string[] parts, bool squelch)
        {
            if (client == null || client.Session.State != ClientSessionState.InWorld)
                return true;

            if (parts.Length < 2)
            {
                var list = client.Social.GetSquelchedCharacters();
                if (list.Length == 0)
                    controller.AddChatMessage("You are not squelching anyone.", ChatManager.GetChannelColor(ChatMessageType.Broadcast), ChatMessageType.Broadcast);
                else
                {
                    var names = new List<string>(list.Length);
                    for (var i = 0; i < list.Length; i++)
                        names.Add(list[i].Info.Name);
                    controller.AddChatMessage("Squelched: " + string.Join(", ", names), ChatManager.GetChannelColor(ChatMessageType.Broadcast), ChatMessageType.Broadcast);
                }
                return true;
            }

            var accountScope = parts[1].Equals("-account", StringComparison.OrdinalIgnoreCase);
            var startIdx = accountScope ? 2 : 1;
            if (parts.Length <= startIdx)
            {
                controller.AddChatMessage("Usage: /squelch [-account] <name> | /unsquelch [-account] <name>", ChatManager.GetChannelColor(ChatMessageType.System), ChatMessageType.System);
                return true;
            }

            var name = string.Join(' ', parts, startIdx, parts.Length - startIdx);
            if (accountScope)
                client.SetAccountSquelch(squelch, name);
            else
            {
                uint charId = 0;
                var existing = Array.Find(client.Social.GetSquelchedCharacters(), s => string.Equals(s.Info.Name, name, StringComparison.OrdinalIgnoreCase));
                if (existing.CharacterId != 0)
                    charId = existing.CharacterId;
                else if (FindObjectByName(name) is KnownObject obj)
                    charId = obj.Id;
                client.SetCharacterSquelch(squelch, charId, name);
            }
            return true;
        }

        private bool HandleTitleSlashCommand(HudController controller, string[] parts)
        {
            if (client == null || client.Session.State != ClientSessionState.InWorld)
                return true;

            var titles = hud?.CharacterSheet.Titles;
            if (parts.Length < 2 || parts[1].Equals("list", StringComparison.OrdinalIgnoreCase))
            {
                if (titles == null || titles.Count == 0)
                    controller.AddChatMessage("You have no titles.", ChatManager.GetChannelColor(ChatMessageType.Broadcast), ChatMessageType.Broadcast);
                else
                {
                    var labels = new List<string>(titles.Count);
                    for (var i = 0; i < titles.Count; i++)
                        labels.Add($"{titles[i].TitleId}: {titles[i].Name}");
                    controller.AddChatMessage("Titles: " + string.Join(", ", labels), ChatManager.GetChannelColor(ChatMessageType.Broadcast), ChatMessageType.Broadcast);
                }
                return true;
            }

            var query = string.Join(' ', parts, 1, parts.Length - 1);
            if (uint.TryParse(query, out var parsedId))
            {
                client.SetDisplayTitle(parsedId);
                return true;
            }

            if (titles != null)
            {
                for (var i = 0; i < titles.Count; i++)
                    if (string.Equals(titles[i].Name, query, StringComparison.OrdinalIgnoreCase))
                    {
                        client.SetDisplayTitle(titles[i].TitleId);
                        return true;
                    }
            }

            controller.AddChatMessage($"Unknown title '{query}'. Use /title list to see available titles.", ChatManager.GetChannelColor(ChatMessageType.System), ChatMessageType.System);
            return true;
        }

        private bool HandleEnduranceSlashCommand(HudController controller)
        {
            if (client == null)
                return true;

            var end = GetEffectiveAttribute(client.Character, PropertyAttribute.Endurance, 10);
            var vitals = ComputeVitals(client.Character, options.Features.ShowHungerTicks);
            controller.AddChatMessage(
                $"Endurance: {end} | Health: {vitals.Health}/{vitals.MaxHealth} | Stamina: {vitals.Stamina}/{vitals.MaxStamina}",
                ChatManager.GetChannelColor(ChatMessageType.Broadcast),
                ChatMessageType.Broadcast);
            return true;
        }

        private bool HandleHouseSlashCommand(HudController controller, string[] parts)
        {
            if (client == null || client.Session.State != ClientSessionState.InWorld)
                return true;

            var sub = parts.Length >= 2 ? parts[1].ToLowerInvariant() : "query";
            switch (sub)
            {
                case "query":
                    client.QueryHouse();
                    return true;
                case "recall":
                    client.TeleToHouse();
                    return true;
                case "mansion":
                case "mansion_recall":
                case "alleg_recall":
                    client.TeleToMansion();
                    return true;
                case "open":
                    client.SetOpenHouseStatus(true);
                    return true;
                case "close":
                    client.SetOpenHouseStatus(false);
                    return true;
                case "hooks":
                    if (parts.Length >= 3 && (parts[2].Equals("on", StringComparison.OrdinalIgnoreCase) || parts[2].Equals("off", StringComparison.OrdinalIgnoreCase)))
                        client.SetHouseHooksVisibility(parts[2].Equals("on", StringComparison.OrdinalIgnoreCase));
                    else
                        controller.AddChatMessage("Usage: /house hooks <on|off>", ChatManager.GetChannelColor(ChatMessageType.System), ChatMessageType.System);
                    return true;
                case "abandon":
                    controller.ShowLocalConfirmation("Are you sure you want to abandon your house?", accepted =>
                    {
                        if (!accepted)
                            return;
                        controller.ShowLocalConfirmation("Abandoning your house is permanent and forfeits all rent paid. Abandon house?", confirmed =>
                        {
                            if (confirmed)
                                client?.AbandonHouse();
                        });
                    });
                    return true;
                case "boot_all":
                    client.BootAllHouseGuests();
                    return true;
                case "boot":
                    if (parts.Length >= 3 && parts[2].Equals("-all", StringComparison.OrdinalIgnoreCase))
                        client.BootAllHouseGuests();
                    else if (parts.Length >= 3)
                        client.BootHouseGuest(string.Join(' ', parts, 2, parts.Length - 2));
                    else
                        controller.AddChatMessage("Usage: /house boot <-all|player>", ChatManager.GetChannelColor(ChatMessageType.System), ChatMessageType.System);
                    return true;
                case "guest":
                    if (parts.Length >= 3)
                    {
                        var action = parts[2].ToLowerInvariant();
                        var target = parts.Length >= 4 ? string.Join(' ', parts, 3, parts.Length - 3) : string.Empty;
                        if (action == "add" && !string.IsNullOrWhiteSpace(target))
                            client.AddHouseGuest(target);
                        else if (action == "remove" && !string.IsNullOrWhiteSpace(target))
                            client.RemoveHouseGuest(target);
                        else if (action == "clear" || action == "remove_all")
                            client.RemoveAllHouseGuests();
                        else if (action == "add_allegiance")
                            client.ModifyAllegianceHouseGuestPermission(true);
                        else if (action == "remove_allegiance")
                            client.ModifyAllegianceHouseGuestPermission(false);
                        else if (action == "list")
                            client.RequestHouseGuestList();
                        else
                            controller.AddChatMessage("Usage: /house guest <add|remove|remove_all|add_allegiance|remove_allegiance|list> [player]", ChatManager.GetChannelColor(ChatMessageType.System), ChatMessageType.System);
                    }
                    else
                        client.RequestHouseGuestList();
                    return true;
                case "storage":
                    if (parts.Length >= 3)
                    {
                        var action = parts[2].ToLowerInvariant();
                        var target = parts.Length >= 4 ? string.Join(' ', parts, 3, parts.Length - 3) : string.Empty;
                        if (action == "add" && !string.IsNullOrWhiteSpace(target))
                            client.ChangeHouseStoragePermission(target, true);
                        else if (action == "remove" && !string.IsNullOrWhiteSpace(target))
                            client.ChangeHouseStoragePermission(target, false);
                        else if (action == "addall" || action == "add_all")
                            client.AddAllHouseStoragePermission();
                        else if (action == "removeall" || action == "remove_all")
                            client.RemoveAllHouseStoragePermission();
                        else if (action == "add_allegiance")
                            client.ModifyAllegianceHouseStoragePermission(true);
                        else if (action == "remove_allegiance")
                            client.ModifyAllegianceHouseStoragePermission(false);
                        else
                            controller.AddChatMessage("Usage: /house storage <add|remove|add_all|remove_all|add_allegiance|remove_allegiance> [player]", ChatManager.GetChannelColor(ChatMessageType.System), ChatMessageType.System);
                    }
                    else
                        controller.AddChatMessage("Usage: /house storage <add|remove|add_all|remove_all|add_allegiance|remove_allegiance> [player]", ChatManager.GetChannelColor(ChatMessageType.System), ChatMessageType.System);
                    return true;
                case "allegiance":
                    if (parts.Length >= 4)
                    {
                        var scope = parts[2].ToLowerInvariant();
                        var enable = parts[3].Equals("on", StringComparison.OrdinalIgnoreCase) || parts[3].Equals("add", StringComparison.OrdinalIgnoreCase);
                        if (scope == "guest")
                            client.ModifyAllegianceHouseGuestPermission(enable);
                        else if (scope == "storage")
                            client.ModifyAllegianceHouseStoragePermission(enable);
                        else
                            controller.AddChatMessage("Usage: /house allegiance <guest|storage> <on|off>", ChatManager.GetChannelColor(ChatMessageType.System), ChatMessageType.System);
                    }
                    else
                        controller.AddChatMessage("Usage: /house allegiance <guest|storage> <on|off>", ChatManager.GetChannelColor(ChatMessageType.System), ChatMessageType.System);
                    return true;
                case "available":
                    var houseType = parts.Length >= 3 ? parts[2].ToLowerInvariant() switch
                    {
                        "cottage" => HouseType.Cottage,
                        "villa" => HouseType.Villa,
                        "mansion" => HouseType.Mansion,
                        "apartment" => HouseType.Apartment,
                        _ => HouseType.Cottage
                    } : HouseType.Cottage;
                    client.ListAvailableHouses(houseType);
                    return true;
                default:
                    controller.AddChatMessage("Usage: /house <query|recall|mansion_recall|open|close|hooks|abandon|boot|guest|storage|available>", ChatManager.GetChannelColor(ChatMessageType.System), ChatMessageType.System);
                    return true;
            }
        }

        private static string FormatEnumLabel(string raw)
        {
            if (string.IsNullOrEmpty(raw))
                return string.Empty;
            var sb = new System.Text.StringBuilder(raw.Length + 4);
            for (var i = 0; i < raw.Length; i++)
            {
                var c = raw[i];
                if (i > 0 && char.IsUpper(c) && !char.IsUpper(raw[i - 1]))
                    sb.Append(' ');
                sb.Append(c);
            }
            return sb.ToString();
        }
    }
}
