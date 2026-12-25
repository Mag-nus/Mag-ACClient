using System;
using System.Collections.Generic;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// Finds objects by where they are and what they are called, for scripts and commands.
    /// Names are matched as Mag-Tools matches them: the whole name first, whatever its case, and then, if asked, any name that has the text in it.
    /// A name with a * in it is a pattern, in which each * stands for any run of characters: "Relic*", "*Boots*".
    /// </summary>
    public static class ObjectSearch
    {
        // In meters. A server shows what is on the land around the character's own and one further, which ends well within this.
        private const float FurthestNearby = 1000;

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
        /// What a teleport has left behind stays known for a while, as in the retail client, and isn't in it.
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

                float? distance = hasPlace ? WorldGeometry.GetDistance(player.Position, known.Position) : null;

                if (!(distance > FurthestNearby))
                    nearby.Add((known, distance));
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
                if (IsNamed(known, name))
                    return known;

                if (close == null && IsNamedLike(known, name, partial))
                    close = known;
            }

            return close;
        }

        /// <summary>
        /// Whether the object's whole name is the text, whatever its case. Its name with the material in front counts, and without.
        /// </summary>
        public static bool IsNamed(KnownObject known, string name)
        {
            return string.Equals(known.Name, name, StringComparison.OrdinalIgnoreCase) || string.Equals(known.Weenie.Name, name, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Whether the object's name fits a pattern, or, if a part will do, has the text in it.
        /// </summary>
        public static bool IsNamedLike(KnownObject known, string name, bool partial)
        {
            if (known.Weenie.Name is not string plain)
                return false;

            if (name.Contains('*'))
                return FitsPattern(known.Name, name) || FitsPattern(plain, name);

            return partial && (known.Name.Contains(name, StringComparison.OrdinalIgnoreCase) || plain.Contains(name, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// Whether text fits a pattern in which each * stands for any run of characters, none included. Case doesn't count.
        /// </summary>
        public static bool FitsPattern(string text, string pattern)
        {
            var t = 0;
            var p = 0;
            var star = -1;
            var afterStar = 0;

            while (t < text.Length)
            {
                if (p < pattern.Length && pattern[p] == '*')
                {
                    // Try the star as nothing first, and come back here to let it take one more character each time the rest doesn't fit.
                    star = p++;
                    afterStar = t;
                }
                else if (p < pattern.Length && char.ToUpperInvariant(pattern[p]) == char.ToUpperInvariant(text[t]))
                {
                    p++;
                    t++;
                }
                else if (star >= 0)
                {
                    p = star + 1;
                    t = ++afterStar;
                }
                else
                {
                    return false;
                }
            }

            while (p < pattern.Length && pattern[p] == '*')
                p++;

            return p == pattern.Length;
        }

        private static int ByName(KnownObject a, KnownObject b)
        {
            var byName = string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            return byName != 0 ? byName : a.Id.CompareTo(b.Id);
        }
    }
}
