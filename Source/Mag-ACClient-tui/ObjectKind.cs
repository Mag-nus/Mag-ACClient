using System;

using ACE.Entity.Enum;
using Mag_ACClient.Core;
using Mag_ACClient.Tui.Drawing;

namespace Mag_ACClient.Tui
{
    /// <summary>
    /// What kind of thing an object is, as the nearby list shows it: a letter, and a color.
    /// The kinds and their colors follow Holtburger's.
    /// </summary>
    internal static class ObjectKind
    {
        public static (char Symbol, Color Color) Of(KnownObject known)
        {
            var flags = known.Weenie.ObjectFlags;
            var type = known.Weenie.Type;

            if ((flags & ObjectDescriptionFlag.Player) != 0)
                return ('P', Color.Yellow);

            if ((flags & ObjectDescriptionFlag.Vendor) != 0)
                return ('V', Color.LightGreen);

            if ((type & ItemType.Creature) != 0)
                return (flags & ObjectDescriptionFlag.Attackable) != 0 ? ('M', Color.Red) : ('N', Color.LightGreen);

            if ((flags & ObjectDescriptionFlag.Portal) != 0 || (type & ItemType.Portal) != 0)
                return ('O', Color.LightMagenta);

            if ((flags & ObjectDescriptionFlag.LifeStone) != 0 || (type & ItemType.LifeStone) != 0)
                return ('L', Color.Blue);

            if ((flags & ObjectDescriptionFlag.Door) != 0)
                return ('D', Color.White);

            if ((flags & ObjectDescriptionFlag.Corpse) != 0 || (type & ItemType.Container) != 0)
                return ('C', Color.White);

            return type == ItemType.None ? ('?', Color.DarkGray) : ('I', Color.White);
        }

        /// <summary>
        /// Whether it is an item, as against a creature, a door or part of the scenery: something that might be picked up.
        /// </summary>
        public static bool IsItem(KnownObject known)
        {
            var flags = known.Weenie.ObjectFlags;
            const ObjectDescriptionFlag Fixed = ObjectDescriptionFlag.Player | ObjectDescriptionFlag.Vendor | ObjectDescriptionFlag.Portal | ObjectDescriptionFlag.LifeStone |
                ObjectDescriptionFlag.Door | ObjectDescriptionFlag.Corpse | ObjectDescriptionFlag.Stuck;

            return (flags & Fixed) == 0 && (known.Weenie.Type & (ItemType.Creature | ItemType.Portal | ItemType.LifeStone)) == 0 && known.Weenie.Type != ItemType.None;
        }
    }
}
