using System;

using ACE.Entity.Enum;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// Sorts objects into kinds, for lists and for scripts.
    /// The kinds are this client's own: the server sends flags and an item type, and no one word for what a thing is.
    /// </summary>
    public static class ObjectClasses
    {
        private static readonly string[] names =
        {
            "unknown", "player", "vendor", "npc", "monster", "portal", "lifestone", "door", "corpse", "container", "item",
        };

        public static ObjectClass Of(KnownObject known)
        {
            var flags = known.Weenie.ObjectFlags;
            var type = known.Weenie.Type;

            if ((flags & ObjectDescriptionFlag.Player) != 0)
                return ObjectClass.Player;

            if ((flags & ObjectDescriptionFlag.Vendor) != 0)
                return ObjectClass.Vendor;

            if ((type & ItemType.Creature) != 0)
                return (flags & ObjectDescriptionFlag.Attackable) != 0 ? ObjectClass.Monster : ObjectClass.Npc;

            if ((flags & ObjectDescriptionFlag.Portal) != 0 || (type & ItemType.Portal) != 0)
                return ObjectClass.Portal;

            if ((flags & ObjectDescriptionFlag.LifeStone) != 0 || (type & ItemType.LifeStone) != 0)
                return ObjectClass.Lifestone;

            if ((flags & ObjectDescriptionFlag.Door) != 0)
                return ObjectClass.Door;

            if ((flags & ObjectDescriptionFlag.Corpse) != 0)
                return ObjectClass.Corpse;

            if ((type & ItemType.Container) != 0)
                return ObjectClass.Container;

            return type == ItemType.None ? ObjectClass.Unknown : ObjectClass.Item;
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

        /// <summary>
        /// The kind's name as scripts and commands write it: one lowercase word.
        /// </summary>
        public static string GetName(ObjectClass objectClass)
        {
            return names[(int)objectClass];
        }

        public static bool TryParse(string name, out ObjectClass objectClass)
        {
            for (var i = 0; i < names.Length; i++)
            {
                if (string.Equals(names[i], name, StringComparison.OrdinalIgnoreCase))
                {
                    objectClass = (ObjectClass)i;
                    return true;
                }
            }

            objectClass = ObjectClass.Unknown;
            return false;
        }
    }
}
