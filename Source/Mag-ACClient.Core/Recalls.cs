using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using ACE.DatLoader.Entity;
using ACE.Entity;
using ACE.Entity.Enum;

using Mag_ACClient.Core.Networking;
using Mag_ACClient.Core.Routes;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// The ways the character has to recall itself, and where each leads.<para />
    /// The server tells the client where none of them leads. For the spells with a place of their own it is in <see cref="PortalList"/>. Where the
    /// character is tied to is known once it has cast the tie, or used the recall, during this stay in the world.
    /// </summary>
    public sealed class Recalls
    {
        private const string NoCaster = "The character has no wand or the like that it can cast with.";

        // A spell that is less likely to come off isn't counted on for a journey.
        private const double LeastChance = 0.5;

        private readonly ObjectTable objects;
        private readonly CharacterState character;
        private readonly Combat combat;
        private readonly Inventory inventory;
        private readonly ItemUse itemUse;
        private readonly Spellcasting spellcasting;
        private readonly Travel travel;
        private readonly Housing housing;

        private readonly Lock gate = new Lock();
        private readonly Dictionary<SpellId, WorldPosition> ties = new Dictionary<SpellId, WorldPosition>();

        internal Recalls(ObjectTable objects, CharacterState character, Combat combat, Inventory inventory, ItemUse itemUse, Spellcasting spellcasting, Travel travel,
            Housing housing)
        {
            this.objects = objects;
            this.character = character;
            this.combat = combat;
            this.inventory = inventory;
            this.itemUse = itemUse;
            this.spellcasting = spellcasting;
            this.travel = travel;
            this.housing = housing;

            spellcasting.CameOff += OnSpellCameOff;
        }

        /// <summary>
        /// All that the character has now: the commands that aren't refused to everyone without an allegiance or a fight, the spells it knows, and
        /// the items it carries, one of each name.
        /// </summary>
        public List<Recall> GetAll()
        {
            var recalls = new List<Recall>();

            if (RouteGoal.TryFind("Marketplace", out var marketplace))
                recalls.Add(ByCommand(RecallPlace.Marketplace, marketplace.Places[0]));

            recalls.Add(ByCommand(RecallPlace.Lifestone, travel.Lifestone));

            if (housing.Own is { } house)
                recalls.Add(ByCommand(RecallPlace.House, house.Position.IsInWorld ? house.Position : null));

            foreach (var spellId in character.GetSpells().Order())
            {
                if (IsRecall(spellId, out var spell))
                    recalls.Add(new Recall(spell.Name, null, spellId, 0, false, WhereTo(spellId)));
            }

            foreach (var item in ObjectSearch.GetCarried(objects).OrderBy(item => item.Name, StringComparer.Ordinal))
            {
                if (item.Weenie.SpellId is ushort spellId && IsRecall(spellId, out _) && !recalls.Exists(recall => recall.Name == item.Name))
                    recalls.Add(new Recall(item.Name, null, spellId, item.Id, (item.Weenie.Type & ItemType.Caster) == 0, WhereTo(spellId)));
            }

            return recalls;
        }

        /// <summary>
        /// Whether a recall is likely to work now, as far as the client can tell: for a spell, that the character has something to cast with, the
        /// mana and the components, and is good enough.
        /// </summary>
        public bool IsReady(Recall recall)
        {
            if (recall.Place != null || recall.ItemId != 0)
                return true;

            return spellcasting.WhyNotReady(recall.SpellId, LeastChance) == null && ObjectSearch.GetCarried(objects).Exists(IsCaster);
        }

        /// <summary>
        /// Recalls the character, and waits until it has arrived.
        /// For a spell it takes a wand or the like in its hand and goes into magic mode, and afterward it is as it was.
        /// The retail client's player would do each of these.
        /// </summary>
        /// <param name="cancellationToken">Gives up waiting, and leaves what the character wields as it is then. The server may still teleport it.</param>
        public async Task<UseResult> UseAsync(Recall recall, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(recall);

            if (recall.Place is RecallPlace place)
                return await travel.RecallAsync(place, cancellationToken).ConfigureAwait(false);

            var result = recall.IsUsedUp
                ? await travel.TeleportByAsync(token => itemUse.UseAsync(recall.ItemId, token), cancellationToken).ConfigureAwait(false)
                : await CastAsync(recall, cancellationToken).ConfigureAwait(false);

            if (result.Succeeded && (SpellId)recall.SpellId == SpellId.LifestoneSending1)
                travel.NoteLifestone();

            if (result.Succeeded && IsTied((SpellId)recall.SpellId) && travel.Position is WorldPosition here)
            {
                lock (gate)
                    ties[(SpellId)recall.SpellId] = here;
            }

            return result;
        }

        /// <summary>
        /// Forgets where the character is tied to, when its stay in the world is over.
        /// </summary>
        internal void Reset()
        {
            lock (gate)
                ties.Clear();
        }

        private async Task<UseResult> CastAsync(Recall recall, CancellationToken cancellationToken)
        {
            var mode = combat.Mode;
            var outfit = inventory.GetOutfit();

            // What can be told before it has changed its weapon.
            var problem = recall.ItemId == 0 ? spellcasting.WhyNotCast(recall.SpellId) : null;
            problem ??= await TakeInHandAsync(recall.ItemId, cancellationToken).ConfigureAwait(false)
                ?? await combat.SetModeAsync(CombatMode.Magic, cancellationToken).ConfigureAwait(false);

            var result = problem != null
                ? UseResult.Declined(problem)
                : await travel.TeleportByAsync(async token => (recall.ItemId != 0
                    ? await spellcasting.CastHeldAsync(0, token).ConfigureAwait(false)
                    : await spellcasting.CastAsync(recall.SpellId, 0, token).ConfigureAwait(false)).Answer, cancellationToken).ConfigureAwait(false);

            if (!outfit.SequenceEqual(inventory.GetOutfit()))
            {
                await combat.SetModeAsync(CombatMode.NonCombat, cancellationToken).ConfigureAwait(false);
                await inventory.WearAsync(outfit, cancellationToken).ConfigureAwait(false);
            }

            await combat.SetModeAsync(mode, cancellationToken).ConfigureAwait(false);
            return result;
        }

        /// <summary>
        /// Has the character hold an item to cast from, or with 0 anything that it can cast with. Returns null, or why it doesn't.
        /// </summary>
        private async Task<string> TakeInHandAsync(uint itemId, CancellationToken cancellationToken)
        {
            var casters = ObjectSearch.GetCarried(objects).Where(item => itemId == 0 ? IsCaster(item) : item.Id == itemId).ToList();
            var problem = NoCaster;

            if (casters.Exists(item => (item.WieldLocation & EquipMask.Held) != 0))
                return null;

            await combat.SetModeAsync(CombatMode.NonCombat, cancellationToken).ConfigureAwait(false);

            foreach (var caster in casters)
            {
                // What is in the way is put in the packs, and nothing else.
                var outfit = inventory.GetOutfit();
                outfit.Add(new OutfitItem(caster.Id, false));

                var problems = await inventory.WearAsync(outfit, cancellationToken).ConfigureAwait(false);
                if (problems.Count == 0)
                    return null;

                var why = problems[0].Result;
                var reason = why.Message ?? (why.Error != WeenieError.None ? why.Error.ToString() : why.Outcome.ToString());
                problem = $"The character can't wield the {caster.Name}: {reason}";
            }

            return problem;
        }

        private static Recall ByCommand(RecallPlace place, WorldPosition? position)
        {
            return new Recall(place.ToString(), place, 0, 0, false, position);
        }

        private static bool IsCaster(KnownObject item)
        {
            return (item.Weenie.Type & ItemType.Caster) != 0;
        }

        /// <summary>
        /// Whether a spell recalls the character by itself. Those that take a whole fellowship along are left alone.
        /// </summary>
        private bool IsRecall(uint spellId, out SpellBase spell)
        {
            spell = null;

            return spellcasting.Spells != null && spellcasting.Spells.TryGet(spellId, out spell) && spell.MetaSpellType != SpellType.FellowPortalSending
                && (PortalList.Recalls.ContainsKey(spellId) || IsTied((SpellId)spellId) || (SpellId)spellId is SpellId.LifestoneSending1 or SpellId.PortalRecall);
        }

        /// <summary>
        /// Whether a spell leads to where the character has tied it to.
        /// </summary>
        private static bool IsTied(SpellId spell)
        {
            return spell is SpellId.PortalTieRecall1 or SpellId.PortalTieRecall2 or SpellId.LifestoneRecall1;
        }

        /// <summary>
        /// Where a spell leads, or null. The last portal the character went through, which one of them leads to, isn't kept.
        /// </summary>
        private WorldPosition? WhereTo(uint spellId)
        {
            if (PortalList.Recalls.TryGetValue(spellId, out var place))
                return place;

            if ((SpellId)spellId == SpellId.LifestoneSending1)
                return travel.Lifestone;

            lock (gate)
                return ties.TryGetValue((SpellId)spellId, out var tied) ? tied : null;
        }

        /// <summary>
        /// Notes where a tie leads that the character has just made: to a lifestone, or to where a portal leads.
        /// </summary>
        private void OnSpellCameOff(uint spellId, uint targetId)
        {
            SpellId recall;

            switch ((SpellId)spellId)
            {
                case SpellId.PortalTie1:
                    recall = SpellId.PortalTieRecall1;
                    break;

                case SpellId.PortalTie2:
                    recall = SpellId.PortalTieRecall2;
                    break;

                case SpellId.LifestoneTie1:
                    recall = SpellId.LifestoneRecall1;
                    break;

                default:
                    return;
            }

            WorldPosition? leadsTo = null;

            if (objects.TryGet(targetId, out var target))
                leadsTo = recall == SpellId.LifestoneRecall1 ? target.Position : PortalList.FindAt(target)?.Destination;

            lock (gate)
            {
                if (leadsTo is WorldPosition place && place.IsInWorld)
                    ties[recall] = place;
                else
                    ties.Remove(recall);
            }
        }
    }
}
