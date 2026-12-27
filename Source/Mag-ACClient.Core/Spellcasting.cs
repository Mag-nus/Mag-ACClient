using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using ACE.DatLoader.Entity;
using ACE.DatLoader.FileTypes;
using ACE.Entity.Enum;
using ACE.Networking.Common.Messages.GameActions;

using Mag_ACClient.Core.Movement;
using Mag_ACClient.Core.Networking;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// Casts the character's spells, as the retail client does when its player casts one from the spell bar.
    /// The character's own spells take the dat files (<see cref="GameClientOptions.Physics"/>), which say what each is cast on and what it needs.
    /// retail: ClientMagicSystem
    /// </summary>
    public sealed class Spellcasting
    {
        /// <summary>
        /// The words of a cast that is declined for want of a component.
        /// </summary>
        public const string MissingComponents = "You do not have all of this spell's components";

        private const string NoDatFiles = "The client has no dat files, and so doesn't know the spells.";

        private readonly ClientSession session;
        private readonly ObjectTable objects;
        private readonly CharacterState character;
        private readonly Combat combat;
        private readonly ItemUse itemUse;
        private readonly CharacterWorld world;
        private readonly SpellRules rules;
        private readonly SpellEffects effects;

        /// <param name="world">What moves the character, or null.</param>
        /// <param name="spells">The spells, or null without the dat files, and likewise the skills.</param>
        internal Spellcasting(ClientSession session, ObjectTable objects, CharacterState character, Combat combat, ItemUse itemUse, CharacterWorld world, SpellCatalog spells,
            SkillTable skills, TimeProvider timeProvider)
        {
            this.session = session;
            this.objects = objects;
            this.character = character;
            this.combat = combat;
            this.itemUse = itemUse;
            this.world = world;
            Spells = spells;
            rules = spells == null ? null : new SpellRules(spells, skills, objects, character);
            effects = spells == null ? null : new SpellEffects(spells, timeProvider);
        }

        /// <summary>
        /// Raised when the character has got a spell off, with the spell and what it was cast on. A handler mustn't wait.
        /// </summary>
        internal event Action<uint, uint> CameOff;

        /// <summary>
        /// What the dat files say about the spells, or null for a client without them.
        /// </summary>
        public SpellCatalog Spells { get; }

        /// <summary>
        /// The strongest spell of a kind that the character can cast now: one it knows, has the mana and the components for and is good enough at.
        /// </summary>
        /// <param name="spellId">Any spell of that kind.</param>
        /// <param name="leastChance">How likely it has to be to come off, from 0 to 1.</param>
        /// <param name="mana">The most mana it may cost, or null for what the character has now.</param>
        /// <param name="problem">Why there is none.</param>
        /// <returns>The spell, or 0.</returns>
        public uint FindBest(uint spellId, double leastChance, double? mana, out string problem)
        {
            if (rules == null)
            {
                problem = NoDatFiles;
                return 0;
            }

            return rules.FindBest(spellId, leastChance, mana ?? character.Mana?.Current ?? 0, session.AccountName, out problem);
        }

        /// <summary>
        /// Why the retail client wouldn't cast a spell that needs no target, or null, whatever mode the character is in.
        /// </summary>
        internal string WhyNotCast(uint spellId)
        {
            return rules == null ? NoDatFiles : rules.WhyNotCast(spellId, 0, session.AccountName, out _);
        }

        /// <summary>
        /// Why the character couldn't cast a spell that needs no target now, or null: it has to know it, and to have the mana and the components for it.
        /// </summary>
        /// <param name="leastChance">How likely it has to be to come off, from 0 to 1.</param>
        internal string WhyNotReady(uint spellId, double leastChance)
        {
            var problem = WhyNotCast(spellId);
            TryGetSpell(spellId, out var spell);

            if (problem == null && rules.GetChance(spell) < leastChance)
                problem = $"The character isn't good enough for {spell.Name}.";

            if (problem == null && spell.BaseMana > (character.Mana?.Current ?? 0))
                problem = $"The character hasn't enough mana for {spell.Name}.";

            return problem;
        }

        /// <summary>
        /// How likely the character is to get a spell off, from 0 to 1, or null for one that isn't in the dat files.
        /// </summary>
        public double? GetChance(uint spellId)
        {
            return TryGetSpell(spellId, out var spell) ? rules.GetChance(spell) : null;
        }

        /// <summary>
        /// How far the character can cast a spell, in meters, or null for one that isn't in the dat files.
        /// </summary>
        public double? GetRange(uint spellId)
        {
            return TryGetSpell(spellId, out var spell) ? rules.GetRange(spell) : null;
        }

        /// <summary>
        /// The components the character needs for one cast of a spell. It is empty for a character that needs none.
        /// </summary>
        public List<SpellComponent> GetComponents(uint spellId)
        {
            return rules == null ? new List<SpellComponent>() : rules.GetComponents(spellId, session.AccountName);
        }

        /// <summary>
        /// The components of one cast of a spell in their order, one for each that the spell takes, whether or not the character needs any.
        /// </summary>
        public List<(uint ClassId, string Name)> GetFormula(uint spellId)
        {
            return TryGetSpell(spellId, out var spell)
                ? Spells.GetComponents(spellId, session.AccountName, rules.HasFocus(spell.School))
                : new List<(uint, string)>();
        }

        /// <summary>
        /// How many the character has of each spell component, by the class of the item. <see cref="SpellCatalog.ComponentNames"/> has their names.
        /// </summary>
        public Dictionary<uint, int> CountComponents()
        {
            return rules == null ? new Dictionary<uint, int>() : rules.CountCarried();
        }

        /// <summary>
        /// For how many more seconds something has what a spell does, from the spell itself or from one of its kind that is as strong or stronger.
        /// It is 0 when it hasn't, and infinite for what doesn't end.
        /// The server lists only what is on the character itself. For anything else, and for the character's armor, this is what the character has
        /// cast.
        /// </summary>
        public double GetTimeLeft(uint spellId, uint targetId)
        {
            var longest = 0.0;
            TryGetSpell(spellId, out var spell);

            if (targetId == session.CharacterId)
            {
                foreach (var enchantment in character.GetEnchantmentsInEffect())
                {
                    if (enchantment.SpellId == spellId || spell != null && enchantment.SpellCategory == spell.Category && enchantment.PowerLevel >= spell.Power)
                        longest = Math.Max(longest, character.GetTimeLeft(enchantment) ?? double.PositiveInfinity);
                }
            }

            return spell != null && objects.Contains(targetId) ? Math.Max(longest, effects.GetTimeLeft(spell, targetId)) : longest;
        }

        private bool TryGetSpell(uint spellId, out SpellBase spell)
        {
            spell = null;
            return Spells != null && Spells.TryGet(spellId, out spell);
        }

        /// <summary>
        /// Casts a spell, and waits for the server to say the character is done with it.
        /// The answer has no error if the character got the spell off. Whether the target resisted it, or a bolt missed, is only in the chat.
        /// The character stops where it is first, unless it is the server that moves it.
        /// retail: ClientMagicSystem::CastSpell, ClientMagicSystem::FreeHandsAndCastSpell
        /// </summary>
        /// <param name="targetId">What to cast it on, or 0. A spell that takes no target, or only the caster, is cast whatever this is.</param>
        /// <param name="cancellationToken">Gives up waiting for the answer, which the retail client never does.</param>
        public Task<CastResult> CastAsync(uint spellId, uint targetId = 0, CancellationToken cancellationToken = default)
        {
            return CastAsync(spellId, targetId, true, null, cancellationToken);
        }

        /// <summary>
        /// As <see cref="CastAsync(uint, uint, CancellationToken)"/>, for a client with a player at it.
        /// </summary>
        /// <param name="waitsForStance">With false the cast is sent at once, as the retail client does, whether or not the stance is shown yet.</param>
        /// <param name="aimed">Called before the cast is sent, for a spell that is cast on what was selected, or null. retail: "Casting %hs"</param>
        public async Task<CastResult> CastAsync(uint spellId, uint targetId, bool waitsForStance, Action aimed, CancellationToken cancellationToken = default)
        {
            if (rules == null)
                return Declined(NoDatFiles);

            // The retail client shows its spell bar only in magic mode.
            if (combat.Mode != CombatMode.Magic)
                return Declined("The character isn't in magic mode.");

            var problem = rules.WhyNotCast(spellId, targetId, session.AccountName, out var castOn);
            if (problem != null)
                return Declined(problem);

            if (waitsForStance)
                await combat.WhenStanceIsShownAsync(cancellationToken).ConfigureAwait(false);

            world?.MaybeStopCompletely();

            if (castOn != 0 && TryGetSpell(spellId, out var spell) && !((SpellFlags)spell.Bitfield).HasFlag(SpellFlags.SelfTargeted))
                aimed?.Invoke();

            return await WatchAsync(spellId, castOn, () => castOn != 0
                ? itemUse.CastAsync(new GameActionCastTargetedSpell(castOn, spellId), cancellationToken)
                : itemUse.CastAsync(new GameActionCastUntargetedSpell(spellId), cancellationToken)).ConfigureAwait(false);
        }

        /// <summary>
        /// The wand or other caster in the character's hand, if it has a spell of its own, or null.
        /// The number of the spell is in its description, <see cref="KnownObject.Weenie"/>.
        /// retail: gmSpellcastingUI::UpdateEndowmentIcon
        /// </summary>
        public KnownObject GetHeldCaster()
        {
            foreach (var item in objects.GetWielded(objects.PlayerId))
            {
                if ((item.WieldLocation & EquipMask.Held) != 0 && UseRules.CastsSpell(item))
                    return item;
            }

            return null;
        }

        /// <summary>
        /// Casts the spell that is in the wand or other caster in the character's hand, and waits for the server to say the character is done.
        /// The answer is as for a spell of the character's own. A character that moves isn't stopped for it.
        /// retail: gmSpellcastingUI::Cast, ItemHolder::UseObject
        /// </summary>
        /// <param name="targetId">What to cast it on. With 0 it is the character itself, for a spell that can be.</param>
        /// <param name="cancellationToken">Gives up waiting for the answer, which the retail client never does.</param>
        public async Task<CastResult> CastHeldAsync(uint targetId = 0, CancellationToken cancellationToken = default)
        {
            if (combat.Mode != CombatMode.Magic)
                return Declined("The character isn't in magic mode.");

            var caster = GetHeldCaster();
            if (caster == null)
                return Declined("The character holds nothing that has a spell in it.");

            // The retail client's player selects the character for this.
            if (targetId == 0 && UseRules.CanBeUsedOnSelf(caster))
                targetId = session.CharacterId;

            await combat.WhenStanceIsShownAsync(cancellationToken).ConfigureAwait(false);
            return await WatchAsync(caster.Weenie.SpellId ?? 0, targetId, () => itemUse.CastFromAsync(caster, targetId, cancellationToken)).ConfigureAwait(false);
        }

        /// <summary>
        /// Takes what the server says a spell did.
        /// </summary>
        internal void Process(ArrivedMessage message)
        {
            effects?.Process(message);
        }

        /// <summary>
        /// Forgets what belongs to a world session that is over.
        /// </summary>
        internal void Reset()
        {
            effects?.Reset();
        }

        /// <summary>
        /// Casts, and notes what the server says of the spell meanwhile. It says it by the spell's name, which takes the dat files.
        /// </summary>
        private async Task<CastResult> WatchAsync(uint spellId, uint targetId, Func<Task<UseResult>> cast)
        {
            if (!TryGetSpell(spellId, out var spell))
                return new CastResult(await cast().ConfigureAwait(false), CastOutcome.Unknown);

            var watched = effects.Begin(spell, targetId, objects.TryGet(targetId, out var target) ? target.Name : null);

            try
            {
                var result = new CastResult(await cast().ConfigureAwait(false), effects.End(watched));

                if (result.Succeeded)
                    CameOff?.Invoke(spellId, targetId);

                return result;
            }
            finally
            {
                effects.End(watched);
            }
        }

        private static CastResult Declined(string message)
        {
            return new CastResult(UseResult.Declined(message), CastOutcome.Unknown);
        }
    }
}
