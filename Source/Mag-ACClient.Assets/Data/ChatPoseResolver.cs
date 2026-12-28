using System;
using System.Collections.Generic;
using System.Text;

using ACE.DatLoader;
using ACE.DatLoader.FileTypes;
using ACE.Entity.Enum;

namespace Mag_ACClient.Assets
{
    public readonly record struct ResolvedChatPose(
        string Keyword,
        string CommandName,
        MotionCommand Motion,
        string MyEmote,
        string OtherEmote);

    /// <summary>
    /// Resolves retail speech-triggered and keybound emotes through <see cref="ChatPoseTable"/> (0x0E000007)
    /// and maps every retail emote command string (plus Ready/Sit/Sleep/Crouch) to its <see cref="MotionCommand"/>.
    /// </summary>
    public static class ChatPoseResolver
    {
        private static readonly Dictionary<string, MotionCommand> CommandAliases = new Dictionary<string, MotionCommand>(StringComparer.OrdinalIgnoreCase)
        {
            ["ready"] = MotionCommand.Ready,
            ["stand"] = MotionCommand.Ready,
            ["sit"] = MotionCommand.Sitting,
            ["sitting"] = MotionCommand.Sitting,
            ["sitstate"] = MotionCommand.SitState,
            ["sitcrosslegged"] = MotionCommand.SitCrossleggedState,
            ["sitcrossleggedstate"] = MotionCommand.SitCrossleggedState,
            ["sitback"] = MotionCommand.SitBackState,
            ["sitbackstate"] = MotionCommand.SitBackState,
            ["sleep"] = MotionCommand.Sleeping,
            ["sleeping"] = MotionCommand.Sleeping,
            ["crouch"] = MotionCommand.Crouch,
            ["bow"] = MotionCommand.BowDeep,
            ["bowdeep"] = MotionCommand.BowDeep,
            ["eat"] = MotionCommand.MimeEat,
            ["drink"] = MotionCommand.MimeDrink,
            ["yawn"] = MotionCommand.YawnStretch,
            ["stretch"] = MotionCommand.YawnStretch,
            ["warm hands"] = MotionCommand.WarmHands,
            ["scratch head"] = MotionCommand.ScratchHead,
            ["shake head"] = MotionCommand.ShakeHead,
            ["smack head"] = MotionCommand.SmackHead,
            ["clap"] = MotionCommand.ClapHands,
            ["wave high"] = MotionCommand.WaveHigh,
            ["wave low"] = MotionCommand.WaveLow,
            ["shake fist"] = MotionCommand.ShakeFist,
            ["blow kiss"] = MotionCommand.BlowKiss,
            ["hearty laugh"] = MotionCommand.HeartyLaugh,
            ["tap foot"] = MotionCommand.TapFoot,
            ["cross arms"] = MotionCommand.CrossArmsState,
            ["crossarms"] = MotionCommand.CrossArmsState,
            ["lean"] = MotionCommand.LeanState,
            ["snow angel"] = MotionCommand.SnowAngelState,
            ["snowangel"] = MotionCommand.SnowAngelState,
            ["curtsey"] = MotionCommand.CurtseyState,
            ["curtsy"] = MotionCommand.CurtseyState,
            ["afk"] = MotionCommand.AFKState,
            ["meditate"] = MotionCommand.MeditateState,
            ["talktothehand"] = MotionCommand.TalktotheHandState,
            ["drudgedance"] = MotionCommand.DrudgeDance,
            ["possum"] = MotionCommand.PossumState,
            ["read"] = MotionCommand.ReadState,
            ["thinker"] = MotionCommand.ThinkerState,
            ["haveaseat"] = MotionCommand.HaveASeat,
            ["atease"] = MotionCommand.AtEaseState,
            ["pointleft"] = MotionCommand.PointLeft,
            ["pointright"] = MotionCommand.PointRight,
            ["pointdown"] = MotionCommand.PointDown,
            ["nudgeleft"] = MotionCommand.NudgeLeft,
            ["nudgeright"] = MotionCommand.NudgeRight,
            ["scanhorizon"] = MotionCommand.ScanHorizon,
            ["knock"] = MotionCommand.Knock,

            // The last client's names for three commands that ACE's enum names otherwise or leaves out.
            ["CombatEat"] = (MotionCommand)0x10000110,
            ["CombatDrink"] = (MotionCommand)0x10000111,
            ["AITelegraphCast"] = MotionCommand.WoahDuplicate2
        };

        /// <summary>
        /// Maps a retail command string (from <c>ChatPoseTable.ChatPoseHash</c> or a keybind/slash command) to its <see cref="MotionCommand"/>.
        /// </summary>
        public static MotionCommand ResolveMotionCommand(string commandName)
        {
            if (string.IsNullOrWhiteSpace(commandName))
                return MotionCommand.Invalid;

            var trimmed = commandName.Trim();
            if (Enum.TryParse<MotionCommand>(trimmed, ignoreCase: true, out var exact) && exact != MotionCommand.Invalid)
                return exact;

            if (CommandAliases.TryGetValue(trimmed, out var alias))
                return alias;

            var compact = trimmed.Replace(" ", string.Empty).Replace("_", string.Empty);
            if (Enum.TryParse<MotionCommand>(compact, ignoreCase: true, out var compactExact) && compactExact != MotionCommand.Invalid)
                return compactExact;

            if (CommandAliases.TryGetValue(compact, out var compactAlias))
                return compactAlias;

            if (Enum.TryParse<MotionCommand>(compact + "State", ignoreCase: true, out var stateExact) && stateExact != MotionCommand.Invalid)
                return stateExact;

            return MotionCommand.Invalid;
        }

        /// <summary>
        /// Resolves a single pose keyword via <see cref="ChatPoseTable"/> (with fallback to direct emote <see cref="MotionCommand"/> names).
        /// </summary>
        public static bool TryResolvePose(ChatPoseTable table, string keyword, out ResolvedChatPose pose, bool motionNames = true)
        {
            pose = default;
            if (string.IsNullOrWhiteSpace(keyword))
                return false;

            var trimmed = keyword.Trim();
            if (table != null)
            {
                string cmdName = null;
                foreach (var kv in table.ChatPoseHash)
                    if (string.Equals(kv.Key, trimmed, StringComparison.OrdinalIgnoreCase))
                    {
                        cmdName = kv.Value;
                        break;
                    }

                if (!string.IsNullOrEmpty(cmdName))
                {
                    var motion = ResolveMotionCommand(cmdName);
                    string myEmote = null;
                    string otherEmote = null;
                    foreach (var kv in table.ChatEmoteHash)
                        if (string.Equals(kv.Key, cmdName, StringComparison.OrdinalIgnoreCase))
                        {
                            myEmote = kv.Value?.MyEmote;
                            otherEmote = kv.Value?.OtherEmote;
                            break;
                        }

                    if (motion != MotionCommand.Invalid || !string.IsNullOrEmpty(myEmote) || !string.IsNullOrEmpty(otherEmote))
                    {
                        pose = new ResolvedChatPose(trimmed, cmdName, motion, myEmote ?? string.Empty, otherEmote ?? string.Empty);
                        return true;
                    }
                }
            }

            // Bound emote keys name a motion; speech takes its poses from the table alone.
            var direct = motionNames ? ResolveMotionCommand(trimmed) : MotionCommand.Invalid;
            if (direct != MotionCommand.Invalid && IsEmoteOrPostureCommand(direct))
            {
                pose = new ResolvedChatPose(trimmed, direct.ToString(), direct, string.Empty, string.Empty);
                return true;
            }

            return false;
        }

        public static bool IsEmoteOrPostureCommand(MotionCommand cmd)
        {
            var raw = (uint)cmd;
            var hi = raw & 0xFF000000u;
            if (hi == 0x13000000u || hi == 0x12000000u || hi == 0x43000000u || hi == 0x42000000u)
                return true;

            return cmd is MotionCommand.Ready or MotionCommand.Crouch or MotionCommand.Sitting or MotionCommand.Sleeping;
        }

        /// <summary>
        /// Replaces retail <c>%p</c> possessive placeholders in <c>OtherEmote</c> using character gender (1 = male -> "his", else "her").
        /// </summary>
        public static string FormatOtherEmote(string otherEmote, int gender)
        {
            if (string.IsNullOrEmpty(otherEmote))
                return string.Empty;

            return otherEmote.Replace("%p", gender == 1 ? "his" : "her", StringComparison.Ordinal);
        }

        /// <summary>
        /// Implements retail <c>ClientCommunicationSystem::PublicChat</c> pose extraction: finds <c>*...*</c> and <c>&lt;...&gt;</c>
        /// spans that match <see cref="ChatPoseTable"/>, collects their poses, and returns the remaining spoken text trimmed.
        /// </summary>
        public static (string RemainingSpeech, List<ResolvedChatPose> Poses) ExtractSpeechPoses(ChatPoseTable table, string input)
        {
            var poses = new List<ResolvedChatPose>();
            if (string.IsNullOrEmpty(input))
                return (string.Empty, poses);

            var sb = new StringBuilder(input.Length);
            var i = 0;
            while (i < input.Length)
            {
                var c = input[i];
                if (c == '*' || c == '<')
                {
                    var closeChar = c == '*' ? '*' : '>';
                    var closeIdx = input.IndexOf(closeChar, i + 1);
                    if (closeIdx > i + 1)
                    {
                        var token = input.Substring(i + 1, closeIdx - i - 1);
                        if (TryResolvePose(table, token, out var pose, motionNames: false))
                        {
                            poses.Add(pose);
                            i = closeIdx + 1;
                            continue;
                        }
                    }
                }
                sb.Append(c);
                i++;
            }

            return (sb.ToString().Trim(), poses);
        }
    }
}
