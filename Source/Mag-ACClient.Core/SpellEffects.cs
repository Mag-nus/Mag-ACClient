using System;
using System.Collections.Generic;
using System.Threading;

using ACE.DatLoader.Entity;
using ACE.Entity.Enum;
using ACE.Networking.Common.Messages.GameMessages;

using Mag_ACClient.Core.Networking;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// What the character's spells did, and what they left on whom.
    /// The server says it only in a line of text, which the retail client shows in its chat window and makes nothing of. For an enchantment, and for
    /// a spell that heals or drains, the line comes before the answer to the cast: in 1,874 of 1,901 such casts in the retail captures, and by ACE.
    /// </summary>
    internal sealed class SpellEffects
    {
        /// <summary>
        /// A spell the character casts.
        /// </summary>
        internal sealed class Cast
        {
            public SpellBase Spell;
            public uint TargetId;
            public string TargetName;
            public CastOutcome Outcome;
            public bool IsOver;
        }

        private readonly record struct Effect(SpellCategory Category, uint Power, TimeSpan EndsAt);

        private readonly SpellCatalog spells;
        private readonly TimeProvider timeProvider;
        private readonly long startTimestamp;
        private readonly Lock gate = new Lock();

        // Enchantments by whom or what they were cast on.
        private readonly Dictionary<uint, List<Effect>> effects = new Dictionary<uint, List<Effect>>();

        // The cast that the server's lines are about. It stays when the cast is over: a bolt lands later.
        private Cast current;

        public SpellEffects(SpellCatalog spells, TimeProvider timeProvider)
        {
            this.spells = spells;
            this.timeProvider = timeProvider;
            startTimestamp = timeProvider.GetTimestamp();
        }

        private TimeSpan Now => timeProvider.GetElapsedTime(startTimestamp);

        /// <summary>
        /// Begins a cast. One that is asked for during another is refused, and what the server says is still about the other.
        /// </summary>
        public Cast Begin(SpellBase spell, uint targetId, string targetName)
        {
            var cast = new Cast { Spell = spell, TargetId = targetId, TargetName = targetName };

            lock (gate)
            {
                if (current == null || current.IsOver)
                    current = cast;
            }

            return cast;
        }

        /// <summary>
        /// Ends a cast, and returns what it is known to have done.
        /// </summary>
        public CastOutcome End(Cast cast)
        {
            lock (gate)
            {
                cast.IsOver = true;
                return cast.Outcome;
            }
        }

        public void Process(ArrivedMessage message)
        {
            if (!message.TryRead(out GameMessageServerMessage said) || said.Type != ChatMessageType.Magic || said.Text == null)
                return;

            lock (gate)
            {
                if (current == null)
                    return;

                var outcome = Read(said.Text, current.Spell.Name, current.TargetName, out var stronger);

                // One cast on somebody's armor has a line for each piece. It did something if any of them says so.
                if (outcome == CastOutcome.Unknown || current.Outcome == CastOutcome.Landed && outcome != CastOutcome.Landed)
                    return;

                current.Outcome = outcome;

                if (outcome == CastOutcome.Landed)
                    Remember(current.TargetId, current.Spell);
                else if (outcome == CastOutcome.Surpassed && spells.TryGet(spells.Find(stronger, Array.Empty<uint>()), out var surpassing))
                    Remember(current.TargetId, surpassing);
            }
        }

        /// <summary>
        /// For how many more seconds something has what a spell does, from a spell of the character's that is as strong or stronger, or 0.
        /// One that surpassed the character's is taken to have been cast just then, so it may end sooner.
        /// The character's augmentation for longer spells isn't counted, so its own may last longer.
        /// </summary>
        public double GetTimeLeft(SpellBase spell, uint targetId)
        {
            lock (gate)
            {
                var longest = TimeSpan.Zero;

                if (effects.TryGetValue(targetId, out var onTarget))
                {
                    foreach (var effect in onTarget)
                    {
                        if (effect.Category == spell.Category && effect.Power >= spell.Power && effect.EndsAt - Now > longest)
                            longest = effect.EndsAt - Now;
                    }
                }

                return longest.TotalSeconds;
            }
        }

        /// <summary>
        /// Forgets what belongs to a world session that is over.
        /// </summary>
        public void Reset()
        {
            lock (gate)
            {
                current = null;
                effects.Clear();
            }
        }

        /// <summary>
        /// What a line of the server's says of a spell the character cast. The wordings are the ones in the retail captures, which ACE uses too.
        /// </summary>
        /// <param name="stronger">The name of the spell that surpasses it.</param>
        internal static CastOutcome Read(string text, string spellName, string targetName, out string stronger)
        {
            const string BySurpassing = ", but it is surpassed by ";

            stronger = null;

            if (targetName != null && text == $"{targetName} resists your spell")
                return CastOutcome.Resisted;

            // "You cast Strength Self VI on yourself, refreshing Strength Self VI", "You cast Heal Self I and restore 9 points of your health."
            if (text.StartsWith($"You cast {spellName} ", StringComparison.Ordinal))
            {
                var at = text.IndexOf(BySurpassing, StringComparison.Ordinal);
                if (at < 0)
                    return CastOutcome.Landed;

                stronger = text.Substring(at + BySurpassing.Length);
                return CastOutcome.Surpassed;
            }

            // "With Heal Other I you restore 9 points of health to Bob."
            if (text.StartsWith($"With {spellName} you ", StringComparison.Ordinal))
                return CastOutcome.Landed;

            // "Critical hit! You burn Drudge for 31 points with Flame Bolt I.", "You gain 52 points of health due to casting Drain Health Other I on
            // Drudge"
            var isTheCharacters = text.StartsWith("You ", StringComparison.Ordinal) || text.Contains("! You ", StringComparison.Ordinal);
            var isTheSpell = text.Contains($" with {spellName}.", StringComparison.Ordinal) || text.Contains($" due to casting {spellName} on ", StringComparison.Ordinal);

            return isTheCharacters && isTheSpell ? CastOutcome.Landed : CastOutcome.Unknown;
        }

        /// <remarks>Called with the lock held.</remarks>
        private void Remember(uint targetId, SpellBase spell)
        {
            if (targetId == 0 || !(spell.Duration > 0))
                return;

            var now = Now;

            // What was cast on creatures that are long gone.
            var over = new List<uint>();

            foreach (var (id, onTarget) in effects)
            {
                onTarget.RemoveAll(effect => effect.EndsAt <= now || id == targetId && effect.Category == spell.Category && effect.Power <= spell.Power);
                if (onTarget.Count == 0)
                    over.Add(id);
            }

            foreach (var id in over)
                effects.Remove(id);

            if (!effects.TryGetValue(targetId, out var spellsOnIt))
                effects[targetId] = spellsOnIt = new List<Effect>();

            spellsOnIt.Add(new Effect(spell.Category, spell.Power, now + TimeSpan.FromSeconds(spell.Duration)));
        }
    }
}
