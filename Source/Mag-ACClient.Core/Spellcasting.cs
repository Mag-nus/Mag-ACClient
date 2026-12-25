using System;
using System.Threading;
using System.Threading.Tasks;

using ACE.Entity.Enum;
using ACE.Networking.Common.Messages.GameActions;
using Mag_ACClient.Core.Movement;
using Mag_ACClient.Core.Networking;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// Casts the character's spells, as the retail client does when its player casts one from the spell bar.
    /// It takes the dat files (<see cref="GameClientOptions.Physics"/>), which say what each spell is cast on and what it needs.
    /// A wand's own spell isn't here: that is a use of the wand.
    /// retail: ClientMagicSystem
    /// </summary>
    public sealed class Spellcasting
    {
        private readonly ClientSession session;
        private readonly Combat combat;
        private readonly ItemUse itemUse;
        private readonly CharacterWorld world;
        private readonly SpellRules rules;

        /// <param name="world">What moves the character, or null.</param>
        /// <param name="spells">The spells, or null without the dat files.</param>
        internal Spellcasting(ClientSession session, ObjectTable objects, CharacterState character, Combat combat, ItemUse itemUse, CharacterWorld world, SpellCatalog spells)
        {
            this.session = session;
            this.combat = combat;
            this.itemUse = itemUse;
            this.world = world;
            Spells = spells;
            rules = spells == null ? null : new SpellRules(spells, objects, character);
        }

        /// <summary>
        /// What the dat files say about the spells, or null for a client without them.
        /// </summary>
        public SpellCatalog Spells { get; }

        /// <summary>
        /// Casts a spell, and waits for the server to say the character is done with it.
        /// The answer has no error if the character got the spell off. Whether the target resisted it, or a bolt missed, is only in the chat.
        /// The character stops where it is first, unless it is the server that moves it.
        /// retail: ClientMagicSystem::CastSpell, ClientMagicSystem::FreeHandsAndCastSpell
        /// </summary>
        /// <param name="targetId">What to cast it on, or 0. A spell that takes no target, or only the caster, is cast whatever this is.</param>
        /// <param name="cancellationToken">Gives up waiting for the answer, which the retail client never does.</param>
        public Task<UseResult> CastAsync(uint spellId, uint targetId = 0, CancellationToken cancellationToken = default)
        {
            if (rules == null)
                return Task.FromResult(UseResult.Declined("The client has no dat files, and so doesn't know the spells."));

            // The retail client shows its spell bar only in magic mode.
            if (combat.Mode != CombatMode.Magic)
                return Task.FromResult(UseResult.Declined("The character isn't in magic mode."));

            var problem = rules.WhyNotCast(spellId, targetId, session.AccountName, out var castOn);
            if (problem != null)
                return Task.FromResult(UseResult.Declined(problem));

            world?.MaybeStopCompletely();

            return castOn != 0
                ? itemUse.CastAsync(new GameActionCastTargetedSpell(castOn, spellId), cancellationToken)
                : itemUse.CastAsync(new GameActionCastUntargetedSpell(spellId), cancellationToken);
        }
    }
}
