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
    /// The character's own spells take the dat files (<see cref="GameClientOptions.Physics"/>), which say what each is cast on and what it needs.
    /// retail: ClientMagicSystem
    /// </summary>
    public sealed class Spellcasting
    {
        private readonly ClientSession session;
        private readonly ObjectTable objects;
        private readonly Combat combat;
        private readonly ItemUse itemUse;
        private readonly CharacterWorld world;
        private readonly SpellRules rules;

        /// <param name="world">What moves the character, or null.</param>
        /// <param name="spells">The spells, or null without the dat files.</param>
        internal Spellcasting(ClientSession session, ObjectTable objects, CharacterState character, Combat combat, ItemUse itemUse, CharacterWorld world, SpellCatalog spells)
        {
            this.session = session;
            this.objects = objects;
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
        public Task<UseResult> CastHeldAsync(uint targetId = 0, CancellationToken cancellationToken = default)
        {
            if (combat.Mode != CombatMode.Magic)
                return Task.FromResult(UseResult.Declined("The character isn't in magic mode."));

            var caster = GetHeldCaster();
            if (caster == null)
                return Task.FromResult(UseResult.Declined("The character holds nothing that has a spell in it."));

            // The retail client's player selects the character for this.
            if (targetId == 0 && UseRules.CanBeUsedOnSelf(caster))
                targetId = session.CharacterId;

            return itemUse.CastFromAsync(caster, targetId, cancellationToken);
        }
    }
}
