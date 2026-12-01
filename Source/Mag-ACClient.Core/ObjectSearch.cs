using System;
using System.Collections.Generic;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// Finds objects by where they are and what they are called, for scripts and commands.
    /// Names are matched as Mag-Tools matches them: the whole name first, whatever its case, and then, if asked, any name that has the text in it.
    /// </summary>
    public static class ObjectSearch
    {
        /// <summary>
        /// What the character has on it: what is in its pack and its side packs, and what it wields.
        /// They are in order of name.
        /// </summary>
        public static List<KnownObject> GetCarried(ObjectTable objects)
        {
            var carried = GetPacked(objects);
            carried.AddRange(GetWielded(objects));
            carried.Sort(ByName);
            return carried;
        }

        /// <summary>
        /// What is in the character's pack and its side packs, in order of name.
        /// </summary>
        public static List<KnownObject> GetPacked(ObjectTable objects)
        {
            var packed = new List<KnownObject>();
            var playerId = objects.PlayerId;
            if (playerId == 0)
                return packed;

            foreach (var item in objects.GetContents(playerId))
            {
                packed.Add(item);
                packed.AddRange(objects.GetContents(item.Id));
            }

            packed.Sort(ByName);
            return packed;
        }

        /// <summary>
        /// What the character wields and wears, in order of name.
        /// </summary>
        public static List<KnownObject> GetWielded(ObjectTable objects)
        {
            var playerId = objects.PlayerId;
            var wielded = playerId == 0 ? new List<KnownObject>() : objects.GetWielded(playerId);
            wielded.Sort(ByName);
            return wielded;
        }

        /// <summary>
        /// What is out in the world around the character, nearest first: everything with a place of its own, and not the character.
        /// The distance is null while the character's own place isn't known.
        /// </summary>
        public static List<(KnownObject Object, float? Distance)> GetNearby(ObjectTable objects)
        {
            var nearby = new List<(KnownObject Object, float? Distance)>();
            var playerId = objects.PlayerId;
            var player = objects.Player;
            var hasPlace = player != null && player.Position.IsInWorld;

            foreach (var known in objects.ToArray())
            {
                if (known.Id == playerId || !known.Position.IsInWorld || known.ParentId != 0 || known.ContainerId != 0 || known.WielderId != 0)
                    continue;

                nearby.Add((known, hasPlace ? WorldGeometry.GetDistance(player.Position, known.Position) : null));
            }

            nearby.Sort((a, b) =>
            {
                var byDistance = (a.Distance ?? float.MaxValue).CompareTo(b.Distance ?? float.MaxValue);
                return byDistance != 0 ? byDistance : ByName(a.Object, b.Object);
            });

            return nearby;
        }

        /// <summary>
        /// The first of the objects with the name, or null.
        /// </summary>
        /// <param name="partial">Whether a name that only has the text in it will do, when no name is the text.</param>
        public static KnownObject Find(IEnumerable<KnownObject> among, string name, bool partial)
        {
            KnownObject close = null;

            foreach (var known in among)
            {
                if (string.Equals(known.Name, name, StringComparison.OrdinalIgnoreCase))
                    return known;

                if (partial && close == null && known.Name != null && known.Name.Contains(name, StringComparison.OrdinalIgnoreCase))
                    close = known;
            }

            return close;
        }

        private static int ByName(KnownObject a, KnownObject b)
        {
            var byName = string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            return byName != 0 ? byName : a.Id.CompareTo(b.Id);
        }
    }
}
