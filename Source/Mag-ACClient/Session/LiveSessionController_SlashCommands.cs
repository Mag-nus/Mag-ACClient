using System;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Common.Messages.GameActions;
using ACE.Networking.Common.Messages.GameMessages;

using Mag_ACClient.Core;
using Mag_ACClient.Core.Networking;
using Mag_ACClient.Mods;
using Mag_ACClient.UI;

namespace Mag_ACClient
{
    public sealed partial class LiveSessionController
    {
        private const uint OnlyNonPlayerKillersCode = 0x507;
        private const uint OnlyPlayerKillersCode = 0x55F;
        private const uint OnlyPlayerKillerLiteCode = 0x560;
        private const uint NotOnFriendsListCode = 0x563;

        private int loadFileDepth;

        // retail: ClientCommunicationSystem's fillcomps: [clear | component type] [most to spend]
        private void HandleFillComps(string[] parts)
        {
            if (parts.Length > 3)
            {
                EnqueueFeedback("Please use @help fillcomps for proper usage.");
                return;
            }

            if (parts.Length == 1)
            {
                FillVendorComponents();
                return;
            }

            if (parts[1].Equals("clear", StringComparison.OrdinalIgnoreCase))
            {
                if (client == null)
                    return;
                foreach (var wcid in client.Character.GetDesiredComponents().Keys.ToList())
                    client.SetDesiredComponentLevel(wcid, 0);
                EnqueueFeedback("Component list cleared.");
                return;
            }

            uint? category = parts[1].ToLowerInvariant() switch
            {
                "scarab" or "scarabs" => 0u,
                "herb" or "herbs" => 1u,
                "powderedgem" or "powderedgems" or "powder" or "powders" => 2u,
                "alchemicalsubstance" or "alchemicalsubstances" or "potion" or "potions" => 3u,
                "talisman" or "talismans" => 4u,
                "taper" or "tapers" => 5u,
                "pea" or "peas" => 6u,
                _ => null
            };

            var max = 0;
            var amount = category == null ? parts[1] : parts.Length > 2 ? parts[2] : null;
            if (amount != null)
            {
                if (!int.TryParse(amount, out max))
                {
                    EnqueueFeedback("Invalid component type specified.");
                    return;
                }
                if (max <= 0)
                {
                    EnqueueFeedback("Please specify a value greater than 0.");
                    return;
                }
            }

            FillVendorComponents(category, max);
        }

        private bool TryHandleLocalSlashCommand(HudController controller, string trimmed)
        {
            if (string.IsNullOrEmpty(trimmed) || (trimmed[0] != '@' && trimmed[0] != '/'))
                return false;

            var parts = trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var cmd = parts[0].Substring(1).ToLowerInvariant();
            switch (cmd)
            {
                case "fillcomps":
                    HandleFillComps(parts);
                    return true;

                case "lockui":
                    controller.SetLockUi(!controller.LockUi);
                    controller.AddScreenNotice(controller.LockUi ? "UI Locked" : "UI Unlocked");
                    return true;

                case "saveui":
                    return HandleSaveLoadUiSlashCommand(controller, parts, save: true, auto: false);

                case "loadui":
                    return HandleSaveLoadUiSlashCommand(controller, parts, save: false, auto: false);

                case "saveautoui":
                    return HandleSaveLoadUiSlashCommand(controller, parts, save: true, auto: true);

                case "loadautoui":
                    return HandleSaveLoadUiSlashCommand(controller, parts, save: false, auto: true);

                case "clear":
                    controller.ClearChat(parts.Length >= 2 && parts[1].Equals("all", StringComparison.OrdinalIgnoreCase));
                    return true;

                case "log":
                    return HandleLogSlashCommand(controller, trimmed, parts);

                case "framerate":
                    if (parts.Length > 1)
                        controller.AddChatMessage("Unexpected arguments to @framerate", null, (ChatMessageType)ChatManager.TransientNoticeChannel);
                    else
                        controller.ShowFramerateDisplay = !controller.ShowFramerateDisplay;
                    return true;

                case "version":
                    return HandleVersionSlashCommand(controller, parts);

                case "emotes":
                    controller.AddChatMessage(HelpTexts.EmoteList, ChatManager.GetChannelColor(ChatMessageType.Broadcast), ChatMessageType.Broadcast);
                    return true;

                case "help":
                case "?":
                    return HandleHelpSlashCommand(controller, parts);

                case "speaker":
                    controller.AddChatMessage("This command is no longer in use, please see @allegiance officer.", ChatManager.GetChannelColor(ChatMessageType.Broadcast), ChatMessageType.Broadcast);
                    return true;

                case "chat":
                    return HandleChatToggleSlashCommand(controller, parts);

                case "notell":
                    return HandleNoTellSlashCommand(controller, parts);

                case "messagetypes":
                case "message_types":
                case "msgtypes":
                case "msg_types":
                    controller.AddChatMessage(HelpTexts.MessageTypes, ChatManager.GetChannelColor(ChatMessageType.Broadcast), ChatMessageType.Broadcast);
                    return true;

                // retail: ClientCommunicationSystem::DoSay speaks as a plain line does, poses and all.
                case "say":
                case "s":
                    var said = string.Join(' ', parts, 1, parts.Length - 1);
                    if (client == null || client.Session.State != ClientSessionState.InWorld || !TryProcessSpeechPoses(controller, said, out var spoken))
                        return false;
                    if (spoken.Length > 0)
                        client.Chat.Say(spoken);
                    return true;

                case "loc":
                {
                    if (parts.Length > 1)
                    {
                        ShowNotice("Unexpected arguments to @loc");
                        return true;
                    }

                    var o = playerBody.Origin;
                    var q = playerBody.Orientation;
                    ShowInfo(string.Create(
                        CultureInfo.InvariantCulture,
                        $"Your location is: 0x{playerBody.CellId:X8} [{o.X:F6} {o.Y:F6} {o.Z:F6}] {q.W:F6} {q.X:F6} {q.Y:F6} {q.Z:F6}"));
                    return true;
                }

                case "day":
                    localDayOverride = !(localDayOverride ?? lastPersistentAtDay);
                    SaveCharacterOption2(CharacterOptions2.PersistentAtDay, localDayOverride.Value);
                    if (currentContext != null)
                        SyncLiveSky(currentContext, force: true);
                    ShowNotice(localDayOverride.Value ? "Let there be light!" : "Normality has been restored.");
                    return true;

                case "filter":
                    HandleFilterCommand(parts.AsSpan(1), squelch: true);
                    return true;

                case "unfilter":
                    HandleFilterCommand(parts.AsSpan(1), squelch: false);
                    return true;

                case "join":
                    return HandleJoinLeaveChatSlashCommand(controller, parts, join: true);

                case "leave":
                    return HandleJoinLeaveChatSlashCommand(controller, parts, join: false);

                case "index":
                    if (client != null && client.Session.State == ClientSessionState.InWorld)
                        client.Session.SendAction(new GameActionIndexChannels());
                    return true;

                case "clist":
                    return HandleChannelSlashCommand(controller, parts, ChannelSlashOp.List);

                case "on":
                    return HandleChannelSlashCommand(controller, parts, ChannelSlashOp.Add);

                case "off":
                    return HandleChannelSlashCommand(controller, parts, ChannelSlashOp.Remove);

                case "hslist":
                    HandleHouseListCommand(parts.AsSpan(1));
                    return true;

                case "render":
                    return HandleRenderSlashCommand(controller, parts);

                case "loadfile":
                    return HandleLoadFileSlashCommand(controller, trimmed, parts);

                case "house":
                case "hou":
                    HandleHouseCommand(parts.AsSpan(1));
                    return true;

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
                    HandleAllegianceCommand(parts.AsSpan(1));
                    return true;

                case "motd":
                    HandleMotdCommand(parts.AsSpan(1));
                    return true;

                case "friends":
                    return HandleFriendsSlashCommand(controller, parts);

                case "friends_add":
                    return HandleFriendsAddRemoveAlias(controller, parts, add: true);

                case "friends_remove":
                    return HandleFriendsAddRemoveAlias(controller, parts, add: false);

                case "squelch":
                    HandleSquelchCommand(parts.AsSpan(1), squelch: true);
                    return true;

                case "unsquelch":
                    HandleSquelchCommand(parts.AsSpan(1), squelch: false);
                    return true;

                case "title":
                    return HandleTitleSlashCommand(controller, parts);

                case "endurance":
                    return HandleEnduranceSlashCommand(controller);

                case "mods":
                case "mod":
                    return HandleModsSlashCommand(controller, parts);

                default:
                    return ModManager.TryDispatchCommand(cmd, parts, controller, client);
            }
        }

        private enum ChannelSlashOp
        {
            List,
            Add,
            Remove
        }

        private bool HandleSaveLoadUiSlashCommand(HudController controller, string[] parts, bool save, bool auto)
        {
            if (auto)
            {
                if (parts.Length > 1)
                {
                    controller.AddChatMessage(
                        save ? "Please use @help saveautoui for proper usage." : "Please use @help loadautoui for proper usage.",
                        null, (ChatMessageType)ChatManager.TransientNoticeChannel);
                    return true;
                }
            }
            else if (parts.Length > 2)
            {
                controller.AddChatMessage(
                    save ? "Please use @help saveui for proper usage." : "Please use @help loadui for proper usage.",
                    null, (ChatMessageType)ChatManager.TransientNoticeChannel);
                return true;
            }

            var name = auto ? "#auto" : (parts.Length == 2 ? parts[1] : string.Empty);
            if (!auto && name.Length > 16)
            {
                controller.AddChatMessage("The file name must be 16 characters or less.", null, (ChatMessageType)ChatManager.TransientNoticeChannel);
                return true;
            }

            var worldName = client?.Session.Server?.Name;
            if (string.IsNullOrWhiteSpace(worldName))
                worldName = "Dereth";
            var charName = !string.IsNullOrWhiteSpace(controller.CharacterName) ? controller.CharacterName : "Character";
            var (vw, vh) = currentContext?.ViewportSize ?? (1280, 720);
            var path = HudController.ResolveScreenLayoutPath(options.PreferencesPath, name, worldName, charName, vw, vh);

            if (save)
            {
                try
                {
                    ClientPaths.WriteAllTextAtomic(path, controller.FormatScreenLayout());
                    controller.AddChatMessage($"UI layout saved to {Path.GetFileName(path)}.", ChatManager.GetChannelColor(ChatMessageType.Broadcast), ChatMessageType.Broadcast);
                }
                catch (Exception ex)
                {
                    controller.AddChatMessage($"Failed to save UI layout: {ex.Message}", null, (ChatMessageType)ChatManager.TransientNoticeChannel);
                }
            }
            else
            {
                if (!File.Exists(path))
                {
                    controller.AddChatMessage($"Cannot open UI layout file {Path.GetFileName(path)}.", null, (ChatMessageType)ChatManager.TransientNoticeChannel);
                    return true;
                }

                try
                {
                    var count = controller.ApplyScreenLayout(File.ReadAllText(path));
                    controller.AddChatMessage($"Loaded UI layout from {Path.GetFileName(path)} ({count} panels).", ChatManager.GetChannelColor(ChatMessageType.Broadcast), ChatMessageType.Broadcast);
                }
                catch (Exception ex)
                {
                    controller.AddChatMessage($"Failed to load UI layout: {ex.Message}", null, (ChatMessageType)ChatManager.TransientNoticeChannel);
                }
            }
            return true;
        }

        // retail: ClientCommunicationSystem::CloseLogFile, which also runs when the log is switched.
        private static bool CloseChatLog(HudController controller)
        {
            var name = controller.Chat.LogFileName;
            if (!controller.Chat.StopLogging())
                return false;

            controller.AddChatMessage($"Chat log {name} closed.", ChatManager.GetChannelColor(ChatMessageType.Broadcast), ChatMessageType.Broadcast);
            return true;
        }

        private bool HandleLogSlashCommand(HudController controller, string trimmed, string[] parts)
        {
            var firstSpace = trimmed.IndexOf(' ');
            var arg = firstSpace >= 0 ? trimmed.Substring(firstSpace + 1).Trim() : string.Empty;
            if (string.IsNullOrWhiteSpace(arg))
            {
                if (CloseChatLog(controller))
                    controller.AddChatMessage("Chat output now directed only to the screen.", ChatManager.GetChannelColor(ChatMessageType.Broadcast), ChatMessageType.Broadcast);
                else
                    controller.AddChatMessage("Please specify a file to append chat messages to.", ChatManager.GetChannelColor(ChatMessageType.Broadcast), ChatMessageType.Broadcast);
                return true;
            }

            if (string.IsNullOrEmpty(Path.GetExtension(arg)))
                arg += ".txt";

            var path = Path.IsPathRooted(arg)
                ? arg
                : Path.Combine(Path.GetDirectoryName(options.PreferencesPath) ?? Environment.CurrentDirectory, arg);

            CloseChatLog(controller);
            if (controller.Chat.StartLogging(path))
                controller.AddChatMessage($"Copying chat to {arg}.  Run command again with no arguments to turn off logging.", ChatManager.GetChannelColor(ChatMessageType.Broadcast), ChatMessageType.Broadcast);
            else
                controller.AddChatMessage($"Failed to redirect to file {arg}!", ChatManager.GetChannelColor(ChatMessageType.Broadcast), ChatMessageType.Broadcast);
            return true;
        }

        private bool HandleVersionSlashCommand(HudController controller, string[] parts)
        {
            if (parts.Length > 1)
            {
                controller.AddChatMessage("Unexpected arguments to @version", null, (ChatMessageType)ChatManager.TransientNoticeChannel);
                return true;
            }

            if (client?.Session.Characters is { UseTurbineChat: true })
                ShowInfo("Using Turbine Chat.");
            ShowInfo($"Client version {(!string.IsNullOrWhiteSpace(options.ClientVersion) ? options.ClientVersion : "1802")}");
            return true;
        }

        // retail: ClientCommunicationSystem::DoHelp
        private static bool HandleHelpSlashCommand(HudController controller, string[] parts)
        {
            string text;
            if (parts.Length < 2)
                text = HelpTexts.Overview;
            else
            {
                // /mods and /render are ours.
                text = parts[1].TrimStart('@', '/').ToLowerInvariant() switch
                {
                    "mods" => "usage: @mods [list|info <id>]",
                    "render" => "usage: @render <option> <value> - radius # (5..25) or fov # (10..160).",
                    var topic => HelpTexts.TryGet(topic, out var retail) ? retail : null
                };
            }

            if (text == null)
            {
                controller.AddChatMessage("Unknown command", null, (ChatMessageType)ChatManager.TransientNoticeChannel);
                return true;
            }

            var color = ChatManager.GetChannelColor(ChatMessageType.Broadcast);
            controller.AddChatMessage(HelpTexts.Header, color, ChatMessageType.Broadcast);
            controller.AddChatMessage(text, color, ChatMessageType.Broadcast);
            return true;
        }

        private bool HandleChatToggleSlashCommand(HudController controller, string[] parts)
        {
            if (parts.Length != 2)
            {
                controller.AddChatMessage("Please specify if you want chat text on or off.", null, (ChatMessageType)ChatManager.TransientNoticeChannel);
                return true;
            }

            if (parts[1].Equals("on", StringComparison.OrdinalIgnoreCase))
                client?.Session.SendAction(new GameActionModifyGlobalSquelch(false, ChatMessageType.Speech));
            else if (parts[1].Equals("off", StringComparison.OrdinalIgnoreCase))
                client?.Session.SendAction(new GameActionModifyGlobalSquelch(true, ChatMessageType.Speech));
            else
                controller.AddChatMessage("Please specify on or off.", null, (ChatMessageType)ChatManager.TransientNoticeChannel);
            return true;
        }

        private bool HandleNoTellSlashCommand(HudController controller, string[] parts)
        {
            if (parts.Length != 2)
            {
                controller.AddChatMessage("Please specify if you want tells on or off.", null, (ChatMessageType)ChatManager.TransientNoticeChannel);
                return true;
            }

            var squelch = !parts[1].Equals("off", StringComparison.OrdinalIgnoreCase);
            client?.Session.SendAction(new GameActionModifyGlobalSquelch(squelch, ChatMessageType.Tell));
            return true;
        }

        private bool HandleJoinLeaveChatSlashCommand(HudController controller, string[] parts, bool join)
        {
            if (client == null || client.Session.State != ClientSessionState.InWorld)
                return true;

            var room = parts.Length >= 2 ? parts[1].Trim().ToLowerInvariant() : string.Empty;
            var opt1 = client.Character.Options1;
            var opt2 = client.Character.Options2;
            switch (room)
            {
                case "allegiance":
                    opt1 = join ? (opt1 | CharacterOptions1.HearAllegianceChat) : (opt1 & ~CharacterOptions1.HearAllegianceChat);
                    break;
                case "general":
                    opt2 = join ? (opt2 | CharacterOptions2.HearGeneralChat) : (opt2 & ~CharacterOptions2.HearGeneralChat);
                    break;
                case "trade":
                    opt2 = join ? (opt2 | CharacterOptions2.HearTradeChat) : (opt2 & ~CharacterOptions2.HearTradeChat);
                    break;
                case "lfg":
                    opt2 = join ? (opt2 | CharacterOptions2.HearLFGChat) : (opt2 & ~CharacterOptions2.HearLFGChat);
                    break;
                case "roleplay":
                    opt2 = join ? (opt2 | CharacterOptions2.HearRoleplayChat) : (opt2 & ~CharacterOptions2.HearRoleplayChat);
                    break;
                case "society":
                case "soc":
                    opt2 = join ? (opt2 | CharacterOptions2.HearSocietyChat) : (opt2 & ~CharacterOptions2.HearSocietyChat);
                    break;
                default:
                    ShowNotValid();
                    return true;
            }

            client.SaveCharacterOptions(opt1, opt2);
            return true;
        }

        private bool HandleChannelSlashCommand(HudController controller, string[] parts, ChannelSlashOp op)
        {
            if (parts.Length != 2)
            {
                controller.AddChatMessage("Please specify the channel name.", null, (ChatMessageType)ChatManager.TransientNoticeChannel);
                return true;
            }

            var channel = ParseRetailChannel(parts[1]);
            if (channel == Channel.Undef)
            {
                controller.AddChatMessage("Invalid channel name.", null, (ChatMessageType)ChatManager.TransientNoticeChannel);
                return true;
            }

            if (client != null && client.Session.State == ClientSessionState.InWorld)
            {
                switch (op)
                {
                    case ChannelSlashOp.List:
                        client.Session.SendAction(new GameActionListChannels(channel));
                        break;
                    case ChannelSlashOp.Add:
                        client.Session.SendAction(new GameActionAddChannel(channel));
                        break;
                    case ChannelSlashOp.Remove:
                        client.Session.SendAction(new GameActionRemoveChannel(channel));
                        break;
                }
            }
            return true;
        }

        private bool HandleRenderSlashCommand(HudController controller, string[] parts)
        {
            const string Usage = "Usage:\n@render <option> <value>\n  radius #        : set landscape radius (between 5 and 25)\n  fov #           : set field of view (between 10 and 160)";
            if (parts.Length < 2 || parts[1].Equals("usage", StringComparison.OrdinalIgnoreCase))
            {
                controller.AddChatMessage(Usage, ChatManager.GetChannelColor(ChatMessageType.Broadcast), ChatMessageType.Broadcast);
                return true;
            }

            if (parts[1].Equals("radius", StringComparison.OrdinalIgnoreCase))
            {
                if (parts.Length < 3)
                {
                    controller.AddChatMessage("Must specify a radius", null, (ChatMessageType)ChatManager.TransientNoticeChannel);
                    return true;
                }

                if (!int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var radius) || radius < 5 || radius > 25)
                {
                    controller.AddChatMessage("Radius must be between 5 and 25", null, (ChatMessageType)ChatManager.TransientNoticeChannel);
                    return true;
                }

                if (preferences != null)
                {
                    preferences.LandscapeDrawDistance = radius;
                    currentContext?.ApplyPreferences(preferences);
                    SaveCurrentPreferences();
                }
                controller.AddChatMessage("Landscape radius set", null, (ChatMessageType)ChatManager.TransientNoticeChannel);
                return true;
            }

            if (parts[1].Equals("fov", StringComparison.OrdinalIgnoreCase))
            {
                if (parts.Length < 3)
                {
                    controller.AddChatMessage("Must specify a field of view", null, (ChatMessageType)ChatManager.TransientNoticeChannel);
                    return true;
                }

                if (!int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var fov) || fov < 10 || fov > 160)
                {
                    controller.AddChatMessage("Field of view must be between 10 and 160", null, (ChatMessageType)ChatManager.TransientNoticeChannel);
                    return true;
                }

                if (preferences != null)
                {
                    preferences.FieldOfView = fov;
                    currentContext?.ApplyPreferences(preferences);
                    SaveCurrentPreferences();
                }
                controller.AddChatMessage("Field of view set", null, (ChatMessageType)ChatManager.TransientNoticeChannel);
                return true;
            }

            controller.AddChatMessage(Usage, ChatManager.GetChannelColor(ChatMessageType.Broadcast), ChatMessageType.Broadcast);
            return true;
        }

        private bool HandleLoadFileSlashCommand(HudController controller, string trimmed, string[] parts)
        {
            var firstSpace = trimmed.IndexOf(' ');
            var fileName = firstSpace >= 0 ? trimmed.Substring(firstSpace + 1).Trim() : string.Empty;
            if (string.IsNullOrWhiteSpace(fileName))
            {
                controller.AddChatMessage("You must provide a file name.", null, (ChatMessageType)ChatManager.TransientNoticeChannel);
                return true;
            }

            if (loadFileDepth >= 4)
            {
                controller.AddChatMessage("Maximum @loadfile nesting depth exceeded.", null, (ChatMessageType)ChatManager.TransientNoticeChannel);
                return true;
            }

            var path = Path.IsPathRooted(fileName)
                ? fileName
                : Path.Combine(Path.GetDirectoryName(options.PreferencesPath) ?? Environment.CurrentDirectory, fileName);
            if (!File.Exists(path) && File.Exists(fileName))
                path = fileName;

            if (!File.Exists(path))
            {
                controller.AddChatMessage($"Cannot open file {fileName}", null, (ChatMessageType)ChatManager.TransientNoticeChannel);
                return true;
            }

            loadFileDepth++;
            try
            {
                var dateStamp = DateTime.Now.ToString("yyyy-MM-dd-ddd", CultureInfo.InvariantCulture);
                foreach (var rawLine in File.ReadLines(path))
                {
                    var line = rawLine.Replace("\r", string.Empty).Replace("%DATE%", dateStamp);
                    if (string.IsNullOrWhiteSpace(line))
                        continue;

                    controller.AddChatMessage(line, ChatManager.GetChannelColor(ChatMessageType.Broadcast), ChatMessageType.Broadcast);
                    controller.ChatSubmitted?.Invoke(line);
                }
            }
            catch (IOException)
            {
                controller.AddChatMessage($"Cannot open file {fileName}", null, (ChatMessageType)ChatManager.TransientNoticeChannel);
            }
            finally
            {
                loadFileDepth--;
            }
            return true;
        }

        private bool HandleFriendsAddRemoveAlias(HudController controller, string[] parts, bool add)
        {
            var forwarded = new List<string>(parts);
            forwarded[0] = "/friends";
            forwarded.Insert(1, add ? "add" : "remove");
            return HandleFriendsSlashCommand(controller, forwarded.ToArray());
        }

        private static bool TryParseRetailMessageType(string name, out ChatMessageType type)
        {
            ChatMessageType? parsed = name.Trim().ToLowerInvariant() switch
            {
                "default" => ChatMessageType.Broadcast,
                "all" => ChatMessageType.AllChannels,
                "speech" => ChatMessageType.Speech,
                "tell" => ChatMessageType.Tell,
                "speech_direct_send" => ChatMessageType.OutgoingTell,
                "system" => ChatMessageType.System,
                "combat" => ChatMessageType.Combat,
                "magic" => ChatMessageType.Magic,
                "channel" => ChatMessageType.Channel,
                "channel_send" => ChatMessageType.ChannelSend,
                "social" => ChatMessageType.Social,
                "social_send" => ChatMessageType.SocialSend,
                "emote" => ChatMessageType.Emote,
                "advancement" => ChatMessageType.Advancement,
                "abuse" => ChatMessageType.Abuse,
                "help" => ChatMessageType.Help,
                "appraisal" or "assessment" => ChatMessageType.Appraisal,
                "spellcasting" => ChatMessageType.Spellcasting,
                "allegiance" => ChatMessageType.Allegiance,
                "fellowship" => ChatMessageType.Fellowship,
                "world_broadcast" => ChatMessageType.WorldBroadcast,
                "combat_enemy" => ChatMessageType.CombatEnemy,
                "combat_self" => ChatMessageType.CombatSelf,
                "recall" => ChatMessageType.Recall,
                "craft" => ChatMessageType.Craft,
                "salvaging" => ChatMessageType.Salvaging,
                "admin_tell" => ChatMessageType.AdminTell,
                _ => null
            };
            if (parsed.HasValue)
            {
                type = parsed.Value;
                return true;
            }
            type = ChatMessageType.Broadcast;
            return false;
        }

        private static Channel ParseRetailChannel(string name) => name.Trim().ToLowerInvariant() switch
        {
            "allegiance" or "a" or "ab" => Channel.AllegianceBroadcast,
            "co-vassals" or "covassals" or "covassal" or "c" => Channel.CoVassals,
            "monarch" or "m" => Channel.Monarch,
            "patron" or "p" => Channel.Patron,
            "vassals" or "vassal" or "v" => Channel.Vassals,
            "fellowship" or "fellows" or "fellow" or "f" or "group" or "g" or "party" => Channel.Fellow,
            "av" or "av1" or "advocate" or "advocate1" => Channel.Advocate1,
            "av2" or "advocate2" => Channel.Advocate2,
            "av3" or "advocate3" => Channel.Advocate3,
            "abuse" => Channel.Abuse,
            "ad" or "admin" => Channel.Admin,
            "au" or "audit" => Channel.Audit,
            "help" => Channel.Help,
            "sent" or "sentinel" => Channel.Sentinel,
            "celestialhand" or "celhan" => Channel.SocietyCelHanBroadcast,
            "eldrytchweb" or "eldweb" => Channel.SocietyEldWebBroadcast,
            "radiantblood" or "radblo" => Channel.SocietyRadBloBroadcast,
            "olthoi" or "ol" => Channel.Olthoi,
            _ => Channel.Undef
        };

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
                        var safeBanner = ModManager.SafeModeActive ? " [SAFE MODE]" : string.Empty;
                        controller.AddChatMessage($"Loaded mods ({ModManager.Mods.Count}){safeBanner}:", sysColor, ChatMessageType.System);
                        for (var i = 0; i < ModManager.Mods.Count; i++)
                        {
                            var m = ModManager.Mods[i];
                            var detail = string.IsNullOrWhiteSpace(m.StatusDetail) ? string.Empty : $" - {m.StatusDetail}";
                            var faults = m.FaultGuard.TotalFaultCount > 0 ? $" faults={m.FaultGuard.TotalFaultCount}" : string.Empty;
                            controller.AddChatMessage($"  {m.Manifest.DisplayName} ({m.Manifest.EffectiveId}) v{m.Manifest.Version} [{m.Manifest.Category}/{m.Status}]{faults}{detail}", sysColor, ChatMessageType.System);
                        }
                    }
                    return true;

                case "reload":
                    if (parts.Length >= 3)
                    {
                        var name = string.Join(' ', parts, 2, parts.Length - 2);
                        var ok = ModManager.ReloadMod(name);
                        controller.AddChatMessage(ok ? $"Reloaded mod '{name}'." : $"Failed to reload mod '{name}'.", sysColor, ChatMessageType.System);
                        return true;
                    }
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
                        controller.AddChatMessage(ok ? $"Disabled mod '{name}'." : $"Failed to disable mod '{name}'.", sysColor, ChatMessageType.System);
                        return true;
                    }
                    break;

                case "faults":
                    if (parts.Length >= 3)
                    {
                        var name = string.Join(' ', parts, 2, parts.Length - 2);
                        var faults = ModManager.Host.GetFaults(name);
                        if (faults.Count == 0)
                            controller.AddChatMessage($"No faults recorded for '{name}'.", sysColor, ChatMessageType.System);
                        else
                        {
                            controller.AddChatMessage($"Faults for '{name}' ({faults.Count}):", sysColor, ChatMessageType.System);
                            for (var i = 0; i < faults.Count; i++)
                                controller.AddChatMessage($"  [{faults[i].TimestampUtc:HH:mm:ss}] {faults[i].Source}: {faults[i].Message}", sysColor, ChatMessageType.System);
                        }
                        return true;
                    }
                    break;
            }

            controller.AddChatMessage("Usage: @mods [list | reload [name] | enable <name> | disable <name> | faults <name>]", sysColor, ChatMessageType.System);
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
            if (client == null)
                return true;

            if (parts.Length < 2)
            {
                ShowNotice("Please specify a valid consent command.");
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
                        ShowNotice("Please specify a person to remove from your consent list.");
                        return true;
                    }
                    client.Session.SendAction(new GameActionRemoveFromPlayerConsentList(string.Join(' ', parts, 2, parts.Length - 2)));
                    return true;
                default:
                    ShowNotice("Please specify a valid consent command.");
                    return true;
            }
        }

        private bool HandlePermitSlashCommand(HudController controller, string[] parts)
        {
            if (client == null || parts.Length < 2)
            {
                ShowNotice("Please specify a valid permit command.");
                return true;
            }

            var sub = parts[1].ToLowerInvariant();
            if (sub != "add" && sub != "remove")
            {
                ShowNotice("Please specify a valid permit command.");
                return true;
            }

            if (parts.Length < 3)
            {
                ShowNotice("Please specify a person for the permit command.");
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

            if (IsPlayerCurrentlyPk() || IsPlayerCurrentlyPkLite())
            {
                ShowFailure(OnlyNonPlayerKillersCode);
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
                if (IsPlayerCurrentlyPkLite())
                    client?.Session.SendAction(new GameActionTeleToPklArena());
                else
                    ShowFailure(OnlyPlayerKillerLiteCode);
            }
            else if (IsPlayerCurrentlyPk())
                client?.Session.SendAction(new GameActionTeleToPkArena());
            else
                ShowFailure(OnlyPlayerKillersCode);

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
                    // retail: with no one to reach the line is not sent at all, never spoken aloud
                    if (controller.SpeakTargetId != 0)
                        client.Chat.Tell(controller.SpeakTargetId, text);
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
                    commandLine = "@crp " + text;
                    break;
                case HudChatTalkFocus.Society:
                    commandLine = "@soc " + text;
                    break;
                case HudChatTalkFocus.Olthoi:
                    commandLine = "@o " + text;
                    break;
                default:
                    return false;
            }

            ShowChatResult(client.Chat.Submit(commandLine));
            return true;
        }

        // retail: ClientCommunicationSystem::DoFriends, DoFriendsAdd, DoFriendsRemove
        private bool HandleFriendsSlashCommand(HudController controller, string[] parts)
        {
            if (client == null || client.Session.State != ClientSessionState.InWorld)
                return true;

            var sub = parts.Length >= 2 ? parts[1].ToLowerInvariant() : string.Empty;
            var target = parts.Length >= 3 ? JoinName(parts.AsSpan(2)) : string.Empty;
            switch (sub)
            {
                case "":
                case "online":
                    ShowFriends(onlineOnly: sub.Length > 0);
                    break;
                case "old":
                    client.Session.Send(new GameMessageFriendsOld(0, string.Empty));
                    break;
                case "add":
                    if (target.Length == 0)
                        ShowNotice("You must specify the name of the friend you wish to add.");
                    else
                        client.AddFriend(target);
                    break;
                case "remove":
                    if (target.Length == 0)
                        ShowNotice("You must specify the name of the friend you wish to remove.");
                    else if (target.Equals("-all", StringComparison.OrdinalIgnoreCase))
                        client.Session.SendAction(new GameActionRemoveAllFriends());
                    else
                    {
                        var found = Array.Find(client.Social.GetFriends(), f => string.Equals(f.Name, target, StringComparison.OrdinalIgnoreCase));
                        if (found.Id != 0)
                            client.RemoveFriend(found.Id);
                        else
                            ShowFailure(NotOnFriendsListCode);
                    }
                    break;
                default:
                    ShowNotice("Invalid friends command specified.");
                    break;
            }
            return true;
        }

        // retail: gmFriendsUI::RecvNotice_ChatCommand_DisplayFriends
        private void ShowFriends(bool onlineOnly)
        {
            var friends = client.Social.GetFriends();
            if (friends.Length == 0)
            {
                ShowInfo("Your friends list is empty!");
                return;
            }

            ShowInfo("Your friends:");
            var anyShown = false;
            foreach (var friend in friends)
            {
                var online = friend.IsOnline && !friend.AppearsOffline;
                if (!online && onlineOnly)
                    continue;

                ShowInfo($"  {friend.Name}{(online ? " (Online)" : string.Empty)}");
                anyShown = true;
            }

            if (!anyShown)
                ShowInfo("  You have no friends that are online.");
        }

        private bool HandleTitleSlashCommand(HudController controller, string[] parts)
        {
            // retail: ClientCommunicationSystem::DoTitle
            var title = string.Join(' ', parts, 1, parts.Length - 1);
            if (controller.ActiveChatWindowIndex <= 0)
                ShowInfo("This command must be issued from a popup chat window.");
            else if (title.Length == 0)
                ShowInfo("You must provide a new title for the window.");
            else if (title.Length >= 99)
                ShowInfo("Window title length cannot exceed 100 characters.");
            else
                controller.SetFloatingChatWindowTitle(controller.ActiveChatWindowIndex, title);
            return true;
        }

        private bool HandleEnduranceSlashCommand(HudController controller)
        {
            if (client == null)
                return true;

            controller.AddChatMessage(
                HelpTexts.Endurance,
                ChatManager.GetChannelColor(ChatMessageType.Broadcast),
                ChatMessageType.Broadcast);
            return true;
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
