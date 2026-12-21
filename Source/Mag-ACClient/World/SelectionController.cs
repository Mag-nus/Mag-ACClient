using System;
using System.Collections.Generic;
using System.Numerics;

using ACE.Entity.Enum;
using Mag_ACClient.Core;
using Mag_ACClient.Render;

namespace Mag_ACClient
{
    public enum SelectionKind
    {
        CompassItem,
        Item,
        Monster,
        Player,
        UnopenedCorpse
    }

    /// <summary>
    /// Implements retail CPlayerSystem::SelectNext (0x560710), scoring candidates by 2D_dist + 1.2 * |dz| within 75 m outdoor / 25 m indoor radar radius.
    /// </summary>
    public static class SelectionController
    {
        public const float OutdoorRadarRadius = 75f;
        public const float IndoorRadarRadius = 25f;

        private const ObjectDescriptionFlag CompassSpecialFlags = ObjectDescriptionFlag.LifeStone | ObjectDescriptionFlag.Portal | ObjectDescriptionFlag.BindStone;

        public static uint ExecuteAction(
            SelectionKeyAction action,
            IEnumerable<KnownObject> allObjects,
            uint playerId,
            Vector3 playerOrigin,
            bool playerIndoor,
            bool combatStance,
            uint currentSelectionId,
            uint previousSelectionId,
            Func<KnownObject, Vector3> getOrigin,
            HashSet<uint> openedCorpses = null,
            ObjectDescriptionFlag playerFlags = ObjectDescriptionFlag.None,
            Func<uint, bool> isFellow = null)
        {
            if (action == SelectionKeyAction.PreviousSelection)
                return previousSelectionId;

            var (kind, backward, fromEnds, skipOwn) = action switch
            {
                SelectionKeyAction.ClosestCompassItem => (SelectionKind.CompassItem, true, true, false),
                SelectionKeyAction.NextCompassItem => (SelectionKind.CompassItem, false, false, false),
                SelectionKeyAction.PreviousCompassItem => (SelectionKind.CompassItem, true, false, false),
                SelectionKeyAction.ClosestItem => (SelectionKind.Item, true, true, true),
                SelectionKeyAction.NextItem => (SelectionKind.Item, false, false, false),
                SelectionKeyAction.PreviousItem => (SelectionKind.Item, true, false, false),
                SelectionKeyAction.ClosestMonster => (SelectionKind.Monster, true, true, false),
                SelectionKeyAction.NextMonster => (SelectionKind.Monster, false, false, false),
                SelectionKeyAction.PreviousMonster => (SelectionKind.Monster, true, false, false),
                SelectionKeyAction.ClosestPlayer => (SelectionKind.Player, true, true, false),
                SelectionKeyAction.NextPlayer => (SelectionKind.Player, false, false, false),
                SelectionKeyAction.PreviousPlayer => (SelectionKind.Player, true, false, false),
                SelectionKeyAction.ClosestUnopenedCorpse => (SelectionKind.UnopenedCorpse, true, true, false),
                SelectionKeyAction.NextUnopenedCorpse => (SelectionKind.UnopenedCorpse, false, false, false),
                SelectionKeyAction.UseClosestUnopenedCorpse => (SelectionKind.UnopenedCorpse, true, true, false),
                SelectionKeyAction.UseNextUnopenedCorpse => (SelectionKind.UnopenedCorpse, false, false, false),
                _ => (SelectionKind.CompassItem, true, true, false)
            };

            var found = SelectNext(backward, fromEnds, kind, skipOwn, allObjects, playerId, playerOrigin, playerIndoor, combatStance, currentSelectionId, previousSelectionId, getOrigin, openedCorpses, playerFlags, isFellow);
            if (found == 0 && !fromEnds)
                // Wrap around: Next wraps to closest (backward=true, fromEnds=true); Previous wraps to farthest (backward=false, fromEnds=true).
                found = SelectNext(!backward, true, kind, skipOwn, allObjects, playerId, playerOrigin, playerIndoor, combatStance, currentSelectionId, previousSelectionId, getOrigin, openedCorpses, playerFlags, isFellow);

            return found;
        }

        public static uint SelectNext(
            bool backward,
            bool fromEnds,
            SelectionKind kind,
            bool skipOwn,
            IEnumerable<KnownObject> allObjects,
            uint playerId,
            Vector3 playerOrigin,
            bool playerIndoor,
            bool combatStance,
            uint currentSelectionId,
            uint previousSelectionId,
            Func<KnownObject, Vector3> getOrigin,
            HashSet<uint> openedCorpses = null,
            ObjectDescriptionFlag playerFlags = ObjectDescriptionFlag.None,
            Func<uint, bool> isFellow = null)
        {
            var maxRange = playerIndoor ? IndoorRadarRadius : OutdoorRadarRadius;
            var maxRangeSq = maxRange * maxRange;

            var candidates = new List<(uint Id, float Score)>();
            KnownObject refObj = null;
            var refId = currentSelectionId != 0 ? currentSelectionId : previousSelectionId;

            foreach (var obj in allObjects)
            {
                if (obj.Id == refId)
                    refObj = obj;

                if (!IsCandidate(obj, kind, skipOwn, playerId, playerOrigin, maxRangeSq, combatStance, getOrigin, openedCorpses, playerFlags, isFellow, out var score))
                    continue;

                candidates.Add((obj.Id, score));
            }

            if (candidates.Count == 0)
                return 0;

            candidates.Sort((a, b) =>
            {
                var cmp = a.Score.CompareTo(b.Score);
                return cmp != 0 ? cmp : a.Id.CompareTo(b.Id);
            });

            if (fromEnds)
                return backward ? candidates[0].Id : candidates[candidates.Count - 1].Id;

            if (refObj == null || !refObj.Position.IsInWorld || refObj.ContainerId != 0)
                return backward ? candidates[0].Id : candidates[candidates.Count - 1].Id;

            var refScore = ComputeScore(playerOrigin, getOrigin(refObj));
            if (!backward)
            {
                // Next: first candidate strictly farther than reference point.
                for (var i = 0; i < candidates.Count; i++)
                    if (CompareOrder(candidates[i].Score, candidates[i].Id, refScore, refObj.Id) > 0)
                        return candidates[i].Id;
                return 0;
            }

            // Previous: nearest candidate strictly closer than reference point.
            for (var i = candidates.Count - 1; i >= 0; i--)
                if (CompareOrder(candidates[i].Score, candidates[i].Id, refScore, refObj.Id) < 0)
                    return candidates[i].Id;

            return 0;
        }

        public static float ComputeScore(Vector3 playerOrigin, Vector3 targetOrigin)
        {
            var dx = targetOrigin.X - playerOrigin.X;
            var dy = targetOrigin.Y - playerOrigin.Y;
            var dz = MathF.Abs(targetOrigin.Z - playerOrigin.Z);
            return MathF.Sqrt(dx * dx + dy * dy) + 1.2f * dz;
        }

        public static bool IsWithinSelectionRange(Vector3 playerOrigin, Vector3 targetOrigin, bool playerIndoor)
        {
            var dx = targetOrigin.X - playerOrigin.X;
            var dy = targetOrigin.Y - playerOrigin.Y;
            var limit = playerIndoor ? IndoorRadarRadius : OutdoorRadarRadius;
            return dx * dx + dy * dy <= limit * limit;
        }

        private static int CompareOrder(float scoreA, uint idA, float scoreB, uint idB)
        {
            var cmp = scoreA.CompareTo(scoreB);
            return cmp != 0 ? cmp : idA.CompareTo(idB);
        }

        private static bool IsShowableOnRadar(KnownObject obj)
        {
            var rb = obj.Weenie.RadarBehavior ?? RadarBehavior.Undefined;
            return rb == RadarBehavior.ShowMovement || rb == RadarBehavior.ShowAttacking || rb == RadarBehavior.ShowAlways;
        }

        private static bool IsCandidate(
            KnownObject obj,
            SelectionKind kind,
            bool skipOwn,
            uint playerId,
            Vector3 playerOrigin,
            float maxRangeSq,
            bool combatStance,
            Func<KnownObject, Vector3> getOrigin,
            HashSet<uint> openedCorpses,
            ObjectDescriptionFlag playerFlags,
            Func<uint, bool> isFellow,
            out float score)
        {
            score = 0f;
            if (obj.Id == playerId || !obj.Position.IsInWorld || obj.ContainerId != 0)
                return false;
            if (obj.Weenie.ObjectFlags.HasFlag(ObjectDescriptionFlag.UiHidden) || obj.State.HasFlag(PhysicsState.Hidden) || obj.State.HasFlag(PhysicsState.Cloaked))
                return false;
            if (skipOwn && obj.WielderId == playerId)
                return false;

            var flags = obj.Weenie.ObjectFlags;
            var isSpecial = (flags & CompassSpecialFlags) != 0;
            var onRadar = IsShowableOnRadar(obj);
            var isVendor = flags.HasFlag(ObjectDescriptionFlag.Vendor);
            // Retail ClientCombatSystem::ObjectIsAttackable (0x56B340): FreePkStatus overrides, non-PK players are not attackable.
            var isCreature = (obj.Weenie.Type & ItemType.Creature) != 0;
            var isPlayer = flags.HasFlag(ObjectDescriptionFlag.Player);
            var fellowMember = isFellow != null && isFellow(obj.Id);
            var freePk = isCreature && (playerFlags.HasFlag(ObjectDescriptionFlag.FreePkStatus) || flags.HasFlag(ObjectDescriptionFlag.FreePkStatus));
            var mutuallyPk = (playerFlags.HasFlag(ObjectDescriptionFlag.PlayerKiller) && flags.HasFlag(ObjectDescriptionFlag.PlayerKiller))
                || (playerFlags.HasFlag(ObjectDescriptionFlag.PkLiteStatus) && flags.HasFlag(ObjectDescriptionFlag.PkLiteStatus));
            var isAttackable = freePk || (isCreature && flags.HasFlag(ObjectDescriptionFlag.Attackable) && (!isPlayer || mutuallyPk));

            var passesKind = kind switch
            {
                SelectionKind.Item => obj.WielderId == 0 && (!onRadar || isSpecial),
                SelectionKind.CompassItem => (isSpecial || onRadar)
                    && (!combatStance || (isAttackable && !isVendor && !fellowMember && !obj.State.HasFlag(PhysicsState.ReportCollisionsAsEnvironment))),
                SelectionKind.Monster => isAttackable && !isVendor && !fellowMember && onRadar,
                SelectionKind.Player => flags.HasFlag(ObjectDescriptionFlag.Player) && onRadar,
                SelectionKind.UnopenedCorpse => flags.HasFlag(ObjectDescriptionFlag.Corpse) && (openedCorpses == null || !openedCorpses.Contains(obj.Id)),
                _ => false
            };

            if (!passesKind)
                return false;

            var pos = getOrigin(obj);
            var dx = pos.X - playerOrigin.X;
            var dy = pos.Y - playerOrigin.Y;
            if (dx * dx + dy * dy > maxRangeSq)
                return false;

            score = MathF.Sqrt(dx * dx + dy * dy) + 1.2f * MathF.Abs(pos.Z - playerOrigin.Z);
            return true;
        }
    }
}
