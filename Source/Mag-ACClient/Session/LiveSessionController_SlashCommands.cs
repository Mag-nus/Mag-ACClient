using System;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Common.Messages.GameActions;

using Mag_ACClient.Core;
using Mag_ACClient.Core.Networking;
using Mag_ACClient.Mods;
using Mag_ACClient.UI;

namespace Mag_ACClient
{
    public sealed partial class LiveSessionController
    {
        private const string RetailEmotesList =
            "Standard Emotes:\n" +
            "Note: These commands should be bound on either side by asterisks. (Example: *wave*)\n" +
            "ShakeFist; Beckon; BeSeeingYou; BlowKiss; BowDeep; ClapHands; Cry; Laugh; Nod; Point; Shrug; Wave; Akimbo; HeartyLaugh; Salute; TapFoot; WaveHigh; WaveLow; Yawn; Stretch; Cringe; Kneel; Plead; Shiver; Shoo; Slouch; Spit; Surrender; Woah; Winded; YMCA; Eat; Drink; Teapot; Pray; Mock; Cheer; Helper; Warm Hands; Scratch Head; Shake Head";

        private const string RetailSquelchChannelList =
            "Squelch channels are as follows:\n  Speech, Tell, Combat, Magic, Emote, Appraisal, Spellcasting, Allegiance, Fellowship, Combat_Enemy, Combat_Self, Recall, Craft, Salvaging";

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
                case "logoff":
                case "logout":
                    BeginLogoff(currentContext);
                    return true;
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
                    controller.AddChatMessage(RetailEmotesList, ChatManager.GetChannelColor(ChatMessageType.Broadcast), ChatMessageType.Broadcast);
                    return true;

                case "ready":
                case "stand":
                    TryPerformChatPose(controller, "ready");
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
                    controller.AddChatMessage(RetailSquelchChannelList, ChatManager.GetChannelColor(ChatMessageType.Broadcast), ChatMessageType.Broadcast);
                    return true;

                case "loc":
                {
                    var o = playerBody.Origin;
                    var q = playerBody.Orientation;
                    controller.AddChatMessage(
                        string.Create(
                            CultureInfo.InvariantCulture,
                            $"Your location is: 0x{playerBody.CellId:X8} [{o.X:F6} {o.Y:F6} {o.Z:F6}] {q.W:F6} {q.X:F6} {q.Y:F6} {q.Z:F6}"),
                        ChatManager.GetChannelColor(ChatMessageType.Broadcast),
                        ChatMessageType.Broadcast);
                    return true;
                }

                case "day":
                    localDayOverride = !(localDayOverride ?? lastPersistentAtDay);
                    SaveCharacterOption2(CharacterOptions2.PersistentAtDay, localDayOverride.Value);
                    if (currentContext != null)
                        SyncLiveSky(currentContext, force: true);
                    controller.AddScreenNotice(localDayOverride.Value ? "Persistent Daytime Lighting: ON" : "Persistent Daytime Lighting: OFF");
                    return true;

                case "timestamps":
                    controller.Chat.ShowTimestamps = !controller.Chat.ShowTimestamps;
                    SaveCharacterOption2(CharacterOptions2.TimeStamp, controller.Chat.ShowTimestamps);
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

                case "chatfont":
                    if (parts.Length >= 2)
                    {
                        var mode = parts[1].ToLowerInvariant() switch
                        {
                            "small" or "0" => 0,
                            "normal" or "default" or "1" => 1,
                            "large" or "2" => 2,
                            _ => -1
                        };
                        if (mode >= 0)
                        {
                            controller.ChatFontSize = mode;
                            if (preferences != null)
                                preferences.ChatFontSize = mode;
                            SaveCurrentPreferences();
                            controller.AddChatMessage($"Chat font size set to {(mode == 0 ? "Small" : mode == 2 ? "Large" : "Normal")}.", ChatManager.GetChannelColor(ChatMessageType.System), ChatMessageType.System);
                            return true;
                        }
                    }
                    controller.AddChatMessage("Usage: @chatfont <small|normal|large>", ChatManager.GetChannelColor(ChatMessageType.System), ChatMessageType.System);
                    return true;

                case "filter":
                    return HandleFilterSlashCommand(controller, parts, squelch: true);

                case "unfilter":
                    return HandleFilterSlashCommand(controller, parts, squelch: false);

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
                    return HandleHsListSlashCommand(controller, parts);

                case "render":
                    return HandleRenderSlashCommand(controller, parts);

                case "loadfile":
                    return HandleLoadFileSlashCommand(controller, trimmed, parts);

                case "house":
                case "hou":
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

                case "friends_add":
                    return HandleFriendsAddRemoveAlias(controller, parts, add: true);

                case "friends_remove":
                    return HandleFriendsAddRemoveAlias(controller, parts, add: false);

                case "squelch":
                    return HandleSquelchSlashCommand(controller, parts, squelch: true);

                case "unsquelch":
                    return HandleSquelchSlashCommand(controller, parts, squelch: false);

                case "title":
                    return HandleTitleSlashCommand(controller, parts);

                case "mr":
                    return HandleRoleReplySlashCommand(controller, parts, isMonarch: true);

                case "pr":
                    return HandleRoleReplySlashCommand(controller, parts, isMonarch: false);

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

        private bool HandleLogSlashCommand(HudController controller, string trimmed, string[] parts)
        {
            var firstSpace = trimmed.IndexOf(' ');
            var arg = firstSpace >= 0 ? trimmed.Substring(firstSpace + 1).Trim() : string.Empty;
            if (string.IsNullOrWhiteSpace(arg))
            {
                if (controller.Chat.StopLogging())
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

            var bcast = ChatManager.GetChannelColor(ChatMessageType.Broadcast);
            controller.AddChatMessage("Using Turbine Chat.", bcast, ChatMessageType.Broadcast);
            var version = !string.IsNullOrWhiteSpace(options.ClientVersion) ? options.ClientVersion : "1802";
            controller.AddChatMessage($"Client version {version} (Mag-ACClient)", bcast, ChatMessageType.Broadcast);
            return true;
        }

        private static bool HandleHelpSlashCommand(HudController controller, string[] parts)
        {
            var bcast = ChatManager.GetChannelColor(ChatMessageType.Broadcast);
            controller.AddChatMessage("Note: You may substitute a forward slash (/) for the at symbol (@).", bcast, ChatMessageType.Broadcast);
            if (parts.Length < 2)
            {
                controller.AddChatMessage(
                    "Commands: say, tell, reply, retell, emote, afk, age, birth, loc, day, die, corpse, consent, permit, lifestone, marketplace, hor, hom, alh, house, hslist, allegiance, motd, friends, squelch, unsquelch, filter, unfilter, messagetypes, chat, notell, join, leave, index, clist, on, off, title, endurance, fillcomps, pklite, pkarena, pklarena, clear, log, lockui, saveui, loadui, saveautoui, loadautoui, framerate, render, version, emotes, loadfile, timestamps, tab, mods, logoff.\nFor more information, type @help <command>.",
                    bcast, ChatMessageType.Broadcast);
                return true;
            }

            var topic = parts[1].TrimStart('@', '/').ToLowerInvariant();
            var help = topic switch
            {
                "saveui" => "usage: @saveui [filename] - Saves your current UI layout to UI-Default.txt or <filename>.txt (16 chars max).",
                "loadui" => "usage: @loadui [filename] - Loads a saved UI layout from UI-Default.txt or <filename>.txt (16 chars max).",
                "saveautoui" => "usage: @saveautoui - Saves your current UI layout to UI-<World>-<Character>-<W>-<H>.txt.",
                "loadautoui" => "usage: @loadautoui - Loads your character/resolution-specific UI layout file.",
                "clear" => "usage: @clear [all] - Clears the active chat tab, or all chat tabs with 'all'.",
                "log" => "usage: @log [filename] - Appends chat output to a text file; run with no arguments to stop logging.",
                "framerate" => "usage: @framerate - Toggles the framerate overlay display.",
                "render" => "usage: @render <option> <value> - radius # (5..25) or fov # (10..160).",
                "filter" => "usage: @filter -<MessageType> (global server filter) or @filter <0-4> <ChannelName> (local tab toggle). Run with no arguments to list filtered types.",
                "unfilter" => "usage: @unfilter -<MessageType> - Removes a global message type filter.",
                "messagetypes" or "message_types" or "msgtypes" or "msg_types" => RetailSquelchChannelList,
                "chat" => "usage: @chat <on|off> - Enables or disables nearby spoken chat.",
                "notell" => "usage: @notell <on|off> - Enables or disables incoming tells.",
                "join" => "usage: @join <Allegiance|General|Trade|LFG|Roleplay|Society> - Joins a Turbine chat channel.",
                "leave" => "usage: @leave <Allegiance|General|Trade|LFG|Roleplay|Society> - Leaves a Turbine chat channel.",
                "hslist" => "usage: @hslist <apartment|cottage|villa|mansion> - Lists available houses of the given type.",
                "loadfile" => "usage: @loadfile <filename> - Executes each line of a text file as chat input (substituting %DATE%).",
                "emotes" => "usage: @emotes - Lists standard text-triggered emotes.",
                "version" => "usage: @version - Displays client version information.",
                "house" or "hou" => "usage: @house <query|recall|mansion_recall|open|close|hooks|abandon|boot|guest|storage|available>",
                "friends" or "friends_add" or "friends_remove" => "usage: @friends <list|add|remove|clear> [name], @friends_add <name>, @friends_remove <-all|name>",
                "squelch" or "unsquelch" => "usage: @squelch [-account] <name> | @unsquelch [-account] <name>",
                "lockui" => "usage: @lockui - Toggles UI panel lock.",
                "day" => "usage: @day - Toggles persistent daytime lighting.",
                "loc" => "usage: @loc - Displays your current Dereth coordinates and cell.",
                "mods" => "usage: @mods [list|info <id>]",
                _ => null
            };
            if (help != null)
                controller.AddChatMessage(help, bcast, ChatMessageType.Broadcast);
            else
                controller.AddChatMessage("Unknown command", null, (ChatMessageType)ChatManager.TransientNoticeChannel);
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

        private bool HandleFilterSlashCommand(HudController controller, string[] parts, bool squelch)
        {
            // Preserve local tab shortcut: @filter <0-4> <ChannelName>.
            if (squelch && parts.Length >= 3 && int.TryParse(parts[1], out var fTab) && Enum.TryParse<ChatMessageType>(parts[2], ignoreCase: true, out var chType) && fTab >= 0 && fTab < ChatManager.TabCount)
            {
                var enabled = controller.Chat.ToggleTabChannel(fTab, chType);
                controller.AddChatMessage(
                    $"Tab {fTab} ({controller.Chat.Tabs[fTab].Name}): {chType} {(enabled ? "ON" : "OFF")}.",
                    ChatManager.GetChannelColor(ChatMessageType.System),
                    ChatMessageType.System);
                return true;
            }

            if (parts.Length < 2)
            {
                var global = client?.Social.GetGlobalSquelch();
                if (!global.HasValue || global.Value.Filters == null || global.Value.Filters.Count == 0)
                    controller.AddChatMessage("You are not globally filtering any message types.", ChatManager.GetChannelColor(ChatMessageType.Broadcast), ChatMessageType.Broadcast);
                else
                {
                    var names = new List<string>(global.Value.Filters.Count);
                    for (var i = 0; i < global.Value.Filters.Count; i++)
                        names.Add(((ChatMessageType)global.Value.Filters[i]).ToString());
                    controller.AddChatMessage("Filtered message types: " + string.Join(", ", names), ChatManager.GetChannelColor(ChatMessageType.Broadcast), ChatMessageType.Broadcast);
                }
                return true;
            }

            if (!parts[1].StartsWith('-'))
            {
                controller.AddChatMessage("You must specify a valid message type prefixed by a dash.", null, (ChatMessageType)ChatManager.TransientNoticeChannel);
                return true;
            }

            if (parts.Length != 2 || !TryParseRetailMessageType(parts[1].Substring(1), out var ltt))
            {
                controller.AddChatMessage("Incorrect usage, use @help for proper arguements.", null, (ChatMessageType)ChatManager.TransientNoticeChannel);
                return true;
            }

            if (client != null && client.Session.State == ClientSessionState.InWorld)
                client.Session.SendAction(new GameActionModifyGlobalSquelch(squelch, ltt));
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
                    opt2 = join ? (opt2 | CharacterOptions2.HearSocietyChat) : (opt2 & ~CharacterOptions2.HearSocietyChat);
                    break;
                default:
                    controller.AddChatMessage("Usage: @join/@leave <Allegiance|General|Trade|LFG|Roleplay|Society>", null, (ChatMessageType)ChatManager.TransientNoticeChannel);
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

        private bool HandleHsListSlashCommand(HudController controller, string[] parts)
        {
            if (parts.Length < 2)
            {
                controller.AddChatMessage("Please see @help hslist for more information on how to use this command", null, (ChatMessageType)ChatManager.TransientNoticeChannel);
                return true;
            }

            var houseType = parts[1].ToLowerInvariant() switch
            {
                "cottage" => HouseType.Cottage,
                "villa" => HouseType.Villa,
                "mansion" => HouseType.Mansion,
                "apartment" => HouseType.Apartment,
                _ => HouseType.Undef
            };
            if (houseType == HouseType.Undef)
            {
                controller.AddChatMessage("Please see @help hslist for more information on how to use this command", null, (ChatMessageType)ChatManager.TransientNoticeChannel);
                return true;
            }

            if (client != null && client.Session.State == ClientSessionState.InWorld)
                client.ListAvailableHouses(houseType);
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
            if (parts.Length < 2)
            {
                controller.AddChatMessage(
                    add ? "You must specify the name of the friend you wish to add." : "You must specify the name of the friend you wish to remove.",
                    null, (ChatMessageType)ChatManager.TransientNoticeChannel);
                return true;
            }

            if (!add && parts[1].Equals("-all", StringComparison.OrdinalIgnoreCase))
            {
                if (client != null && client.Session.State == ClientSessionState.InWorld)
                    client.Session.SendAction(new GameActionRemoveAllFriends());
                return true;
            }

            var forwarded = new string[parts.Length + 1];
            forwarded[0] = "/friends";
            forwarded[1] = add ? "add" : "remove";
            Array.Copy(parts, 1, forwarded, 2, parts.Length - 1);
            return HandleFriendsSlashCommand(controller, forwarded);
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
                case "ho":
                    client.Session.SendAction(new GameActionRecallAllegianceHometown());
                    return true;
                case "house":
                    client.Chat.Submit("@hom");
                    return true;
                case "motd":
                    return HandleMotdSlashCommand(controller, rest, parts.Length > 2 ? parts[1..] : new[] { "motd" });
                case "broadcast":
                case "br":
                    if (!string.IsNullOrWhiteSpace(rest))
                        client.Chat.Submit("@ab " + rest);
                    return true;
                case "ch":
                    if (!string.IsNullOrWhiteSpace(rest))
                        client.Chat.Submit("@a " + rest);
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
                case "title":
                    if (sub == "title")
                    {
                        if (parts.Length >= 3 && parts[2].Equals("clear", StringComparison.OrdinalIgnoreCase))
                            client.Session.SendAction(new GameActionClearAllegianceOfficerTitles());
                        else if (parts.Length >= 4 && uint.TryParse(parts[2], out var titleLvl))
                            client.Session.SendAction(new GameActionSetAllegianceOfficerTitle(titleLvl, string.Join(' ', parts, 3, parts.Length - 3)));
                        else
                            client.Session.SendAction(new GameActionListAllegianceOfficerTitles());
                        return true;
                    }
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
                    if (parts.Length >= 3)
                    {
                        var lockSub = parts[2].ToLowerInvariant();
                        var lockArg = parts.Length >= 4 ? string.Join(' ', parts, 3, parts.Length - 3) : string.Empty;
                        switch (lockSub)
                        {
                            case "on":
                                client.Session.SendAction(new GameActionDoAllegianceLockAction(AllegianceLockAction.On));
                                return true;
                            case "off":
                                client.Session.SendAction(new GameActionDoAllegianceLockAction(AllegianceLockAction.Off));
                                return true;
                            case "toggle":
                                client.Session.SendAction(new GameActionDoAllegianceLockAction(AllegianceLockAction.Toggle));
                                return true;
                            case "check":
                                client.Session.SendAction(new GameActionDoAllegianceLockAction(AllegianceLockAction.Check));
                                return true;
                            case "bypass":
                                if (lockArg.Equals("clear", StringComparison.OrdinalIgnoreCase))
                                    client.Session.SendAction(new GameActionDoAllegianceLockAction(AllegianceLockAction.ClearApproved));
                                else if (string.IsNullOrWhiteSpace(lockArg) || lockArg.Equals("check", StringComparison.OrdinalIgnoreCase))
                                    client.Session.SendAction(new GameActionDoAllegianceLockAction(AllegianceLockAction.CheckApproved));
                                else
                                    client.Session.SendAction(new GameActionSetAllegianceApprovedVassal(lockArg));
                                return true;
                        }
                    }
                    client.Session.SendAction(new GameActionDoAllegianceLockAction(AllegianceLockAction.Toggle));
                    return true;
                case "boot":
                    if (parts.Length >= 3)
                    {
                        var accountBoot = parts[2].Equals("-account", StringComparison.OrdinalIgnoreCase);
                        var bootName = accountBoot
                            ? (parts.Length >= 4 ? string.Join(' ', parts, 3, parts.Length - 3) : string.Empty)
                            : rest;
                        if (!string.IsNullOrWhiteSpace(bootName))
                            client.Session.SendAction(new GameActionBreakAllegianceBoot(bootName, accountBoot));
                    }
                    return true;
                case "chat":
                    if (parts.Length >= 3)
                    {
                        var chatSub = parts[2].ToLowerInvariant();
                        var chatArg = parts.Length >= 4 ? string.Join(' ', parts, 3, parts.Length - 3) : string.Empty;
                        switch (chatSub)
                        {
                            case "on":
                                client.Session.SendAction(new GameActionModifyGlobalSquelch(false, ChatMessageType.Allegiance));
                                return true;
                            case "off":
                                client.Session.SendAction(new GameActionModifyGlobalSquelch(true, ChatMessageType.Allegiance));
                                return true;
                            case "kick":
                                if (!string.IsNullOrWhiteSpace(chatArg))
                                    client.Session.SendAction(new GameActionAllegianceChatBoot(chatArg, string.Empty));
                                return true;
                            case "gag":
                                if (!string.IsNullOrWhiteSpace(chatArg))
                                    client.Session.SendAction(new GameActionAllegianceChatGag(chatArg, true));
                                return true;
                            case "ungag":
                                if (!string.IsNullOrWhiteSpace(chatArg))
                                    client.Session.SendAction(new GameActionAllegianceChatGag(chatArg, false));
                                return true;
                        }
                    }
                    controller.AddChatMessage("Usage: /allegiance chat <on|off|kick|gag|ungag> [name]", ChatManager.GetChannelColor(ChatMessageType.System), ChatMessageType.System);
                    return true;
                default:
                    controller.AddChatMessage("Usage: /allegiance <info|name|hometown|house|motd|broadcast|ban|unban|officer|title|lock|boot|chat>", ChatManager.GetChannelColor(ChatMessageType.System), ChatMessageType.System);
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

            var accountScope = false;
            var filterType = ChatMessageType.AllChannels;
            var startIdx = 1;
            while (startIdx < parts.Length && parts[startIdx].StartsWith("-", StringComparison.Ordinal))
            {
                var flag = parts[startIdx].Substring(1);
                if (flag.Equals("account", StringComparison.OrdinalIgnoreCase))
                    accountScope = true;
                else if (TryParseSquelchMessageType(flag, out var parsedType))
                    filterType = parsedType;
                else
                {
                    controller.AddChatMessage($"Unknown squelch filter '-{flag}'.", ChatManager.GetChannelColor(ChatMessageType.System), ChatMessageType.System);
                    return true;
                }
                startIdx++;
            }

            if (parts.Length <= startIdx)
            {
                controller.AddChatMessage("Usage: /squelch [-account | -<type>] <name> | /unsquelch [-account | -<type>] <name>", ChatManager.GetChannelColor(ChatMessageType.System), ChatMessageType.System);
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
                client.SetCharacterSquelch(squelch, charId, name, filterType);
            }
            return true;
        }

        private static bool TryParseSquelchMessageType(string token, out ChatMessageType type)
        {
            switch (token.ToLowerInvariant())
            {
                case "all":
                case "default":
                    type = ChatMessageType.AllChannels;
                    return true;
                case "speech":
                case "say":
                    type = ChatMessageType.Speech;
                    return true;
                case "tell":
                case "tells":
                    type = ChatMessageType.Tell;
                    return true;
                case "combat":
                    type = ChatMessageType.Combat;
                    return true;
                case "magic":
                    type = ChatMessageType.Magic;
                    return true;
                case "emote":
                case "emotes":
                    type = ChatMessageType.Emote;
                    return true;
                case "broadcast":
                    type = ChatMessageType.Broadcast;
                    return true;
                case "allegiance":
                    type = ChatMessageType.Allegiance;
                    return true;
                case "fellowship":
                    type = ChatMessageType.Fellowship;
                    return true;
                case "general":
                    type = (ChatMessageType)27;
                    return true;
                case "trade":
                    type = (ChatMessageType)28;
                    return true;
                case "lfg":
                    type = (ChatMessageType)29;
                    return true;
                case "roleplay":
                    type = (ChatMessageType)30;
                    return true;
                case "society":
                    type = (ChatMessageType)32;
                    return true;
                default:
                    if (Enum.TryParse(token, ignoreCase: true, out ChatMessageType enumVal))
                    {
                        type = enumVal;
                        return true;
                    }
                    type = ChatMessageType.AllChannels;
                    return false;
            }
        }

        private bool HandleRoleReplySlashCommand(HudController controller, string[] parts, bool isMonarch)
        {
            if (client == null || client.Session.State != ClientSessionState.InWorld)
                return true;

            var target = isMonarch ? controller.Chat.LastMonarchSender : controller.Chat.LastPatronSender;
            if (string.IsNullOrWhiteSpace(target))
            {
                var role = isMonarch ? "monarch" : "patron";
                controller.AddChatMessage($"No {role} has sent you a message yet.", ChatManager.GetChannelColor(ChatMessageType.System), ChatMessageType.System);
                return true;
            }

            if (parts.Length < 2)
            {
                controller.Chat.BeginTell(target);
                controller.ChatFocused = true;
                return true;
            }

            var body = string.Join(' ', parts, 1, parts.Length - 1);
            var result = client.Chat.Submit($"@t {target}, {body}");
            if (!string.IsNullOrEmpty(result.Message))
                controller.AddChatMessage(result.Message, ChatManager.GetChannelColor(ChatMessageType.System), ChatMessageType.System);
            return true;
        }

        private bool HandleTitleSlashCommand(HudController controller, string[] parts)
        {
            // Retail CommunicationSystem::DoTitle sets a popup/floating chat window's title and rejects main chat.
            if (controller.ActiveChatWindowIndex <= 0)
            {
                controller.AddChatMessage("This command must be issued from a popup chat window.", ChatManager.GetChannelColor(ChatMessageType.System), ChatMessageType.System);
                return true;
            }

            var title = parts.Length >= 2 ? string.Join(' ', parts, 1, parts.Length - 1) : string.Empty;
            controller.SetFloatingChatWindowTitle(controller.ActiveChatWindowIndex, title);
            return true;
        }

        private bool HandleEnduranceSlashCommand(HudController controller)
        {
            if (client == null)
                return true;

            const string EnduranceHelpText =
                "The endurance attribute has a number of abilities tied to it.\n" +
                "First, some combination of strength and endurance (with endurance being more important) now allows one to regenerate hit points at a faster rate the higher one's endurance is.  This bonus is in addition to any regeneration spells one may have placed upon themselves.  This endurance regeneration bonus caps at around 110%.\n" +
                "Second, the higher a player's Endurance, the less stamina one uses while attacking.  This benefit is tied to Endurance only, and it caps out at around 50% less stamina used per attack.  The minimum stamina used per attack remains one.\n" +
                "Third, the higher a player's Endurance, the more likely they are not to use a point of stamina to successfully evade a missile or melee attack.  A player is required to have Melee Defense for melee attacks or Missile Defense for missile attacks trained or specialized in order for this specific ability to work.  This benefit is tied to Endurance only, and it caps out at around a 75% chance to avoid losing a point of stamina per successful evasion.\n" +
                "Fourth, some combination of strength and endurance (the two are roughly of equivalent importance) now allows one to partially resist drain and harm attacks, up to a maximum of roughly 50%.\n" +
                "Fifth, some combination of strength and endurance (the two are roughly of equivalent importance) now allows one to have a level of \"natural resistances\" to the 7 damage types, the same as a certain level of life protections.  This caps out at a 50% resistance (the equivalent to level 5 life prots) to these damage types.  This resistance is not additive to life protections: higher level life protections will overwrite these natural resistances, although life vulns will take these natural resistances into account, if the player does not have a higher level life protection cast upon him.\n" +
                "The natural resistances, drain resistances, and regeneration rate info are now visible on the Character Information Panel, in what was once the Burden panel.  This panel now displays the above three Endurance benefits, the burden info, as well as information about your age, birth date, and number of deaths.\n" +
                "The 5 categories for the endurance benefits are, in order from lowest benefit to highest: Poor, Mediocre, Hardy, Resilient, and Indomitable, with each range of benefits divided up equally amongst the 5 (e.g. Poor describes having anywhere from 1-10% resistance against drain health attacks, etc.).";
            controller.AddChatMessage(
                EnduranceHelpText,
                ChatManager.GetChannelColor(ChatMessageType.Broadcast),
                ChatMessageType.Broadcast);
            return true;
        }

        private bool HandleHouseSlashCommand(HudController controller, string[] parts)
        {
            if (client == null || client.Session.State != ClientSessionState.InWorld)
                return true;

            if (parts.Length < 2)
            {
                controller.AddChatMessage(
                    "Please see @help House for more information on how to use this command",
                    ChatManager.GetChannelColor((ChatMessageType)ChatManager.TransientNoticeChannel),
                    (ChatMessageType)ChatManager.TransientNoticeChannel);
                return true;
            }

            var sub = parts[1].ToLowerInvariant();
            switch (sub)
            {
                case "query":
                    client.QueryHouse();
                    return true;
                case "recall":
                case "re":
                    client.TeleToHouse();
                    return true;
                case "mansion":
                case "mansion_recall":
                case "alleg_recall":
                case "ma":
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
                case "remove_all":
                    client.BootAllHouseGuests();
                    return true;
                case "boot":
                case "remove":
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
