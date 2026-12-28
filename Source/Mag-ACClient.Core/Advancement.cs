using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using ACE.DatLoader.FileTypes;
using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Common.Messages.GameActions;
using ACE.Networking.Common.Messages.GameMessages;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Core.Networking;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// Spends the character's experience and skill credits, as the retail client's panels for attributes and skills do.
    /// The client works out what each point costs, and the server checks it.
    /// retail: gmAttributeUI, gmSkillUI
    /// </summary>
    public sealed class Advancement
    {
        // The retail client has a button for one point and a button for ten, and nothing else.
        private const int ManyPoints = 10;

        private const string NoFiles = "Raising and training need the dat files";

        private readonly ClientSession session;
        private readonly CharacterState character;
        private readonly XpTable experience;
        private readonly SkillTable skills;
        private readonly Lock gate = new Lock();

        // What waits for the server to change a stat, with null for a change and otherwise what the server said instead. Null when nothing was asked.
        private TaskCompletionSource<string> pending;
        private Stat asked;
        private Func<bool> isDone;
        private Func<bool> isUnchanged;

        /// <param name="experience">What each point and each level costs, or null for a client without the dat files.</param>
        /// <param name="skills">What each skill costs and how it is worked out, or null for a client without the dat files.</param>
        internal Advancement(ClientSession session, CharacterState character, XpTable experience, SkillTable skills)
        {
            this.session = session;
            this.character = character;
            this.experience = experience;
            this.skills = skills;
        }

        /// <summary>
        /// The experience the character has yet to spend.
        /// </summary>
        public long UnspentExperience => character.GetInt64(PropertyInt64.AvailableExperience) ?? 0;

        /// <summary>
        /// The skill credits the character has yet to spend.
        /// </summary>
        public int SkillCredits => character.GetInt(PropertyInt.AvailableSkillCredits) ?? 0;

        /// <summary>
        /// How much more experience the character needs for its next level, or null at the last one and without the dat files.
        /// retail: gmStatManagementUI::UpdateExperience
        /// </summary>
        public long? ExperienceToNextLevel
        {
            get
            {
                var next = (character.GetInt(PropertyInt.Level) ?? 0) + 1;
                if (experience == null || next >= experience.CharacterLevelXPList.Count)
                    return null;

                return (long)experience.CharacterLevelXPList[next] - (character.GetInt64(PropertyInt64.TotalExperience) ?? 0);
            }
        }

        /// <summary>
        /// An attribute, a vital at its most or a skill, without the enchantments on the character and with them.
        /// Null without the dat files, and for a stat the character hasn't got.
        /// </summary>
        public (int Base, int Current)? GetValue(Stat stat)
        {
            var enchantments = character.GetEnchantments();

            if (stat.Attribute != PropertyAttribute.Undef && character.GetAttribute(stat.Attribute) is AttributeState attribute)
                return ((int)(attribute.Initial + attribute.Ranks), EnchantmentRules.GetAttribute(character, stat.Attribute, enchantments));

            if (stat.Skill != Skill.None && skills != null)
                return (SkillRules.GetSkill(character, skills, stat.Skill, null), SkillRules.GetSkill(character, skills, stat.Skill, enchantments));

            return null;
        }

        /// <summary>
        /// Whether the game has a skill: the server still describes the ones that were retired. Without the dat files, every skill passes.
        /// </summary>
        public bool IsInGame(Skill skill)
        {
            return skills == null || skills.SkillBaseHash.ContainsKey((uint)skill);
        }

        /// <summary>
        /// The skill credits it takes to train a skill, or null for one that can't be trained and without the dat files.
        /// </summary>
        public int? GetTrainingCost(Skill skill)
        {
            return skills != null && skills.SkillBaseHash.TryGetValue((uint)skill, out var skillBase) && skillBase.TrainedCost > 0 ? skillBase.TrainedCost : null;
        }

        /// <summary>
        /// The experience it takes to raise a stat by some points, or null when it can't be raised by as many and without the dat files.
        /// retail: gmAttributeUI::GetCostToRaise, gmAttributeUI::GetCostToRaise10, gmSkillUI::GetCostToRaise, gmSkillUI::GetCostToRaise10
        /// </summary>
        public long? GetCost(Stat stat, int points = 1)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(points, 1);

            if (!TryRead(stat, out var ranks, out var spent, out var costs) || ranks + points >= costs.Count)
                return null;

            return (long)costs[(int)ranks + points] - spent;
        }

        /// <summary>
        /// Raises a stat by some points, ten at a time while there are as many and then one at a time, and waits for the server to do it.
        /// All that is left of a stat, when that is under ten, is asked for at once.
        /// It asks for none of them unless the character has the experience for all.
        /// ACE says nothing at all when it won't raise a skill, so there should be an end to the wait.
        /// </summary>
        /// <param name="cancellationToken">Gives up waiting for the server.</param>
        public async Task<UseResult> RaiseAsync(Stat stat, int points = 1, CancellationToken cancellationToken = default)
        {
            var problem = WhyNotRaised(stat, points);
            if (problem != null)
                return UseResult.Declined(problem);

            while (points > 0)
            {
                // retail: the ten button asks for what is left in one when that is under ten
                var toTheEnd = points < ManyPoints && TryRead(stat, out var ranks, out _, out var costs) && ranks + points == costs.Count - 1;
                var step = points >= ManyPoints ? ManyPoints : toTheEnd ? points : 1;

                // The server may have changed something since the last step.
                problem = WhyNotRaised(stat, step);
                if (problem != null)
                    return UseResult.Declined(problem);

                var cost = (uint)GetCost(stat, step).GetValueOrDefault();
                TryRead(stat, out _, out var before, out _);
                bool IsRaised() => TryRead(stat, out _, out var spent, out _) && spent != before;

                var result = await SendAsync(stat, () => SendRaise(stat, cost), IsRaised, () => !IsRaised(), cancellationToken).ConfigureAwait(false);

                if (!result.Succeeded)
                    return result;

                points -= step;
            }

            return UseResult.Done;
        }

        /// <summary>
        /// Trains a skill, and waits for the server to do it.
        /// retail: gmSkillUI::TrainSkill
        /// </summary>
        /// <param name="cancellationToken">Gives up waiting for the server.</param>
        public Task<UseResult> TrainAsync(Skill skill, CancellationToken cancellationToken = default)
        {
            var problem = WhyNotTrained(skill);
            if (problem != null)
                return Task.FromResult(UseResult.Declined(problem));

            var cost = GetTrainingCost(skill).GetValueOrDefault();
            var credits = SkillCredits;

            // Retail's server sends the credits before the skill, and ACE after it.
            return SendAsync(new Stat(skill), () => session.SendAction(new GameActionTrainSkill(skill, cost)), () => IsTrained(skill) && SkillCredits != credits,
                () => !IsTrained(skill), cancellationToken);
        }

        /// <summary>
        /// Why the retail client wouldn't let its player raise a stat, or null if it would. It only grays its button out, so the words are this client's.
        /// For a vital it lets the player ask for ten points with the experience for one, and the server refuses. This client doesn't ask.
        /// retail: gmAttributeUI::DisplaySelectionFooter_Attribute, gmAttributeUI::DisplaySelectionFooter_Vital, gmSkillUI::DisplaySelectionFooter_Trained
        /// </summary>
        internal string WhyNotRaised(Stat stat, int points)
        {
            if (experience == null)
                return NoFiles;

            if (stat.Skill != Skill.None && !IsTrained(stat.Skill))
                return $"{stat} isn't trained";

            if (!TryRead(stat, out var ranks, out _, out var costs))
                return $"The client doesn't know the character's {stat}";

            var left = Math.Max(0, costs.Count - 1 - (int)ranks);
            if (left == 0)
                return $"{stat} is as high as it goes";

            if (points > left)
                return $"{stat} can only be raised by {left} more";

            var cost = GetCost(stat, points).GetValueOrDefault();
            return cost > UnspentExperience ? $"That takes {cost} experience, and the character has {UnspentExperience} to spend" : null;
        }

        /// <summary>
        /// Why the retail client wouldn't let its player train a skill, or null if it would.
        /// retail: gmSkillUI::DisplaySelectionFooter_Untrained
        /// </summary>
        internal string WhyNotTrained(Skill skill)
        {
            if (skills == null)
                return NoFiles;

            if (IsTrained(skill))
                return $"{skill.ToSentence()} is trained already";

            if (character.GetSkill(skill) == null || GetTrainingCost(skill) is not int cost)
                return $"{skill.ToSentence()} can't be trained";

            return cost > SkillCredits ? $"That takes {cost} skill credits, and the character has {SkillCredits} to spend" : null;
        }

        /// <summary>
        /// Looks whether a message says what became of the last request. The character's state takes each message first.
        /// </summary>
        internal void Process(ArrivedMessage message)
        {
            lock (gate)
            {
                if (pending == null)
                    return;

                if (PropertyUpdate.TryRead(message, out var update))
                {
                    if (isDone())
                        pending.TrySetResult(null);

                    // Retail's server refuses by sending the stat again as it was.
                    else if (IsAbout(update, asked) && isUnchanged())
                        pending.TrySetResult($"The server didn't raise {asked}");
                }

                // ACE says so in words, or for a skill not at all.
                else if (message.TryRead(out GameMessageServerMessage said)
                    && (said.Text.StartsWith("Your attempt to raise ", StringComparison.Ordinal) || said.Text.StartsWith("Failed to train ", StringComparison.Ordinal)))
                    pending.TrySetResult(said.Text);
            }
        }

        /// <summary>
        /// Forgets what belongs to a world session that is over.
        /// </summary>
        internal void Reset()
        {
            lock (gate)
            {
                pending?.TrySetCanceled();
                Forget();
            }
        }

        private void Forget()
        {
            pending = null;
            isDone = null;
            isUnchanged = null;
        }

        /// <summary>
        /// Whether an update is about one of the character's stats.
        /// </summary>
        private bool IsAbout(PropertyUpdate update, Stat stat)
        {
            if (!update.IsPrivate && update.ObjectId != session.CharacterId)
                return false;

            switch (update.Kind)
            {
                case PropertyUpdateKind.Attribute:
                    return update.Property == (uint)stat.Attribute;
                case PropertyUpdateKind.Vital:
                    return update.Property == (uint)stat.Vital;
                case PropertyUpdateKind.Skill:
                case PropertyUpdateKind.SkillAdvancementClass:
                    return update.Property == (uint)stat.Skill;
                default:
                    return false;
            }
        }

        private bool IsTrained(Skill skill)
        {
            return character.GetSkill(skill)?.Advancement >= SkillAdvancementClass.Trained;
        }

        /// <summary>
        /// How far a stat has been raised, what was spent on it, and what each point of it costs from the first on.
        /// </summary>
        private bool TryRead(Stat stat, out uint ranks, out uint spent, out List<uint> costs)
        {
            ranks = 0;
            spent = 0;
            costs = null;

            if (experience == null)
                return false;

            if (stat.Attribute != PropertyAttribute.Undef)
            {
                if (character.GetAttribute(stat.Attribute) is not AttributeState attribute)
                    return false;

                (ranks, spent, costs) = (attribute.Ranks, attribute.ExperienceSpent, experience.AttributeXpList);
                return true;
            }

            if (stat.Vital != PropertyAttribute2nd.Undef)
            {
                if (GetVital(stat.Vital) is not VitalState vital)
                    return false;

                (ranks, spent, costs) = (vital.Ranks, vital.ExperienceSpent, experience.VitalXpList);
                return true;
            }

            if (character.GetSkill(stat.Skill) is not SkillState skill || skill.Advancement < SkillAdvancementClass.Trained)
                return false;

            costs = skill.Advancement == SkillAdvancementClass.Specialized ? experience.SpecializedSkillXpList : experience.TrainedSkillXpList;
            (ranks, spent) = (skill.Ranks, skill.ExperienceSpent);
            return true;
        }

        private VitalState? GetVital(PropertyAttribute2nd vital)
        {
            switch (vital)
            {
                case PropertyAttribute2nd.MaxHealth:
                    return character.Health;
                case PropertyAttribute2nd.MaxStamina:
                    return character.Stamina;
                case PropertyAttribute2nd.MaxMana:
                    return character.Mana;
                default:
                    return null;
            }
        }

        private void SendRaise(Stat stat, uint cost)
        {
            if (stat.Attribute != PropertyAttribute.Undef)
                session.SendAction(new GameActionRaiseAttribute(stat.Attribute, cost));
            else if (stat.Vital != PropertyAttribute2nd.Undef)
                session.SendAction(new GameActionRaiseVital(stat.Vital, cost));
            else
                session.SendAction(new GameActionRaiseSkill(stat.Skill, cost));
        }

        /// <param name="done">Whether the character is as was asked.</param>
        /// <param name="unchanged">Whether the stat is as it was, which refuses the request when the server has just sent it.</param>
        private async Task<UseResult> SendAsync(Stat stat, Action send, Func<bool> done, Func<bool> unchanged, CancellationToken cancellationToken)
        {
            var waiting = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);

            lock (gate)
            {
                // retail: gmStatManagementUI::m_bAwaitingRaise
                if (pending != null)
                    return UseResult.Declined("The server hasn't answered the last raise yet");

                pending = waiting;
                asked = stat;
                isDone = done;
                isUnchanged = unchanged;
            }

            try
            {
                send();
                var refusal = await waiting.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
                return refusal == null ? UseResult.Done : UseResult.Refused(refusal);
            }
            finally
            {
                lock (gate)
                {
                    if (ReferenceEquals(pending, waiting))
                        Forget();
                }
            }
        }
    }
}
