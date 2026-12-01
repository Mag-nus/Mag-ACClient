using System;

using Mag_ACClient.Core;
using Mag_ACClient.Tui.Drawing;

namespace Mag_ACClient.Tui
{
    /// <summary>
    /// What kind of thing an object is, as the nearby list shows it: a letter, and a color.
    /// The kinds are Core's, and their colors follow Holtburger's.
    /// </summary>
    internal static class ObjectKind
    {
        public static (char Symbol, Color Color) Of(KnownObject known)
        {
            switch (ObjectClasses.Of(known))
            {
                case ObjectClass.Player:
                    return ('P', Color.Yellow);

                case ObjectClass.Vendor:
                    return ('V', Color.LightGreen);

                case ObjectClass.Monster:
                    return ('M', Color.Red);

                case ObjectClass.Npc:
                    return ('N', Color.LightGreen);

                case ObjectClass.Portal:
                    return ('O', Color.LightMagenta);

                case ObjectClass.Lifestone:
                    return ('L', Color.Blue);

                case ObjectClass.Door:
                    return ('D', Color.White);

                case ObjectClass.Corpse:
                case ObjectClass.Container:
                    return ('C', Color.White);

                case ObjectClass.Item:
                    return ('I', Color.White);

                default:
                    return ('?', Color.DarkGray);
            }
        }

        /// <summary>
        /// Whether it is an item, as against a creature, a door or part of the scenery: something that might be picked up.
        /// </summary>
        public static bool IsItem(KnownObject known)
        {
            return ObjectClasses.IsItem(known);
        }
    }
}
