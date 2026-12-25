using System;
using System.Collections.Generic;
using System.IO.Enumeration;
using System.Linq;

using ACE.Entity;

namespace Mag_ACClient.Core.Routes
{
    /// <summary>
    /// Where a journey is to end.
    /// </summary>
    public sealed class RouteGoal
    {
        private RouteGoal(string name, IReadOnlyList<WorldPosition> places, bool isHeightKnown)
        {
            Name = name;
            Places = places;
            IsHeightKnown = isHeightKnown;
        }

        /// <summary>
        /// The names of the towns and the other places that <see cref="TryFind"/> knows besides the portals', the longest for one that has several.
        /// </summary>
        public static IEnumerable<string> PlaceNames => PortalList.Places
            .GroupBy(place => place.Position, place => place.Name)
            .Select(names => names.MaxBy(name => name.Length))
            .Order(StringComparer.Ordinal);

        /// <summary>
        /// The name of the place, or null for one that was given by where it is.
        /// </summary>
        public string Name { get; }

        /// <summary>
        /// Where it is. There are several when portals of one name lead to different places, and the journey ends at the one that is reached first.
        /// </summary>
        public IReadOnlyList<WorldPosition> Places { get; }

        /// <summary>
        /// Whether the places say how high they are.
        /// </summary>
        public bool IsHeightKnown { get; }

        public static RouteGoal At(WorldPosition place, bool isHeightKnown)
        {
            return new RouteGoal(null, new[] { place }, isHeightKnown);
        }

        /// <summary>
        /// Finds a town by its name, or else where the portals with a name lead: "Facility Hub" is where the "Facility Hub Portal" goes.
        /// Case, spaces and punctuation don't matter, and * stands for anything.
        /// </summary>
        public static bool TryFind(string name, out RouteGoal goal)
        {
            goal = null;
            var wanted = Simplify(name);

            if (wanted.Trim('*').Length == 0)
                return false;

            foreach (var (placeName, position) in PortalList.Places)
            {
                if (FileSystemName.MatchesSimpleExpression(wanted, Simplify(placeName)))
                {
                    goal = new RouteGoal(placeName, new[] { position }, true);
                    return true;
                }
            }

            var led = PortalList.Portals.Where(portal => IsNamed(portal, wanted)).ToList();
            if (led.Count == 0)
                return false;

            goal = new RouteGoal(led[0].Name, led.Select(portal => portal.Destination).Distinct().ToList(), true);
            return true;
        }

        private static bool IsNamed(MappedPortal portal, string wanted)
        {
            var name = Simplify(portal.Name);

            foreach (var before in new[] { "destroyedportalto", "portalto" })
            {
                if (name.StartsWith(before, StringComparison.Ordinal))
                    name = name[before.Length..];
            }

            return FileSystemName.MatchesSimpleExpression(wanted, name) || FileSystemName.MatchesSimpleExpression(wanted, Simplify(portal.Name))
                || name.EndsWith("portal", StringComparison.Ordinal) && FileSystemName.MatchesSimpleExpression(wanted, name.AsSpan(0, name.Length - "portal".Length));
        }

        private static string Simplify(string name)
        {
            return string.Concat((name ?? string.Empty).Where(letter => char.IsLetterOrDigit(letter) || letter == '*')).ToLowerInvariant();
        }
    }
}
