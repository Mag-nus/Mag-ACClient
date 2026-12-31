using System;
using System.Collections.Generic;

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
        /// Resolves a single pose keyword through <see cref="ChatPoseTable"/>. The keyword is taken as typed, spaces and all.
        /// retail: ChatPoseTable::InqChatPoseCommand
        /// </summary>
        public static bool TryResolvePose(ChatPoseTable table, string keyword, out ResolvedChatPose pose)
        {
            pose = default;
            if (table == null || string.IsNullOrEmpty(keyword))
                return false;

            string cmdName = null;
            foreach (var kv in table.ChatPoseHash)
                if (string.Equals(kv.Key, keyword, StringComparison.OrdinalIgnoreCase))
                {
                    cmdName = kv.Value;
                    break;
                }

            // The command finds its emote by exact spelling, and without one there is no pose.
            if (string.IsNullOrEmpty(cmdName) || !table.ChatEmoteHash.TryGetValue(cmdName, out var emote))
                return false;

            pose = new ResolvedChatPose(keyword, cmdName, ResolveMotionCommand(cmdName), emote.MyEmote ?? string.Empty, emote.OtherEmote ?? string.Empty);
            return true;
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
        /// Takes the <c>*...*</c> and <c>&lt;...&gt;</c> poses out of a spoken line, and returns them with the trimmed rest.
        /// retail: ClientCommunicationSystem::PublicChat
        /// </summary>
        public static (string RemainingSpeech, List<ResolvedChatPose> Poses) ExtractSpeechPoses(ChatPoseTable table, string input)
        {
            var poses = new List<ResolvedChatPose>();
            if (string.IsNullOrEmpty(input))
                return (string.Empty, poses);

            var speech = input;
            var from = 0;
            do
            {
                // The asterisks don't move the search on, only the angle brackets do: without any, one *...* span is looked at.
                TakePose(table, ref speech, from, '*', '*', poses);
                from = TakePose(table, ref speech, Math.Min(from, speech.Length), '<', '>', poses);
            }
            while (from < speech.Length);

            return (speech.Trim(), poses);
        }

        // Looks at the first span from a place on, and returns where the search for the next one starts.
        // retail: ClientCommunicationSystem::RemoveTextBetween
        private static int TakePose(ChatPoseTable table, ref string speech, int from, char first, char second, List<ResolvedChatPose> poses)
        {
            var open = speech.IndexOf(first, from);
            var close = open < 0 ? -1 : speech.IndexOf(second, open + 1);
            if (close < 0)
                return speech.Length;

            if (!TryResolvePose(table, speech.Substring(open + 1, close - open - 1), out var pose))
                return close;

            poses.Add(pose);

            // retail: ClientCommunicationSystem::Pose leaves the words in when it has no motion for them
            if (pose.Motion == MotionCommand.Invalid)
                return close;

            speech = speech.Remove(open, close - open + 1);
            return Math.Max(open - 1, 0);
        }
    }
}
