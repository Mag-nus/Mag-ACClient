using System;

using Mag_ACClient.Core;
using Mag_ACClient.Rendering;

namespace Mag_ACClient.World
{
    /// <summary>
    /// The world view's colors, which are this client's own: the view shows where the ground and the objects are, in plain shapes.
    /// </summary>
    internal static class WorldPalette
    {
        public static readonly Color Sky = Color.Rgb(0x7E96AA);
        public static readonly Color Ground = Color.Rgb(0x5E7A5A);
        public static readonly Color Slope = Color.Rgb(0x7C766B);
        public static readonly Color Water = Color.Rgb(0x2F6480);

        public static readonly Color Self = Color.Rgb(0x52B9BA);
        public static readonly Color Label = Color.Rgb(0xF2F4F7);
        public static readonly Color LabelShadow = new Color(0, 0, 0, 170);

        public static Color Of(ObjectClass kind)
        {
            switch (kind)
            {
                case ObjectClass.Player: return Color.Rgb(0xE9E2C0);
                case ObjectClass.Vendor:
                case ObjectClass.Npc: return Color.Rgb(0x8FC98A);
                case ObjectClass.Monster: return Color.Rgb(0xC9634F);
                case ObjectClass.Portal: return Color.Rgb(0xA583D6);
                case ObjectClass.Lifestone: return Color.Rgb(0x6DA8E0);
                case ObjectClass.Door: return Color.Rgb(0x9A7B55);
                case ObjectClass.Corpse: return Color.Rgb(0x6B6B6B);
                default: return Color.Rgb(0xB9B9B0);
            }
        }
    }
}
