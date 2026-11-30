using System;
using System.Collections.Generic;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// How an object's look differs from its model as the dat files have it: the clothes and colors of a character, for one.
    /// retail: ObjDesc
    /// </summary>
    public sealed class ObjectAppearance
    {
        private const byte Version = 0x11;

        private ObjectAppearance()
        {
        }

        /// <summary>
        /// The palette the sub-palettes are applied to, or 0 if there are none.
        /// </summary>
        public uint PaletteId { get; private set; }

        public IReadOnlyList<SubPaletteChange> SubPalettes { get; private set; }

        public IReadOnlyList<TextureChange> TextureChanges { get; private set; }

        public IReadOnlyList<AnimPartChange> AnimPartChanges { get; private set; }

        /// <summary>
        /// retail: ObjDesc::UnPack
        /// </summary>
        internal static ObjectAppearance Read(ref MessageReader reader)
        {
            if (reader.ReadByte() != Version)
                reader.Fail();

            var subPalettes = new SubPaletteChange[reader.ReadByte()];
            var textureChanges = new TextureChange[reader.ReadByte()];
            var animPartChanges = new AnimPartChange[reader.ReadByte()];

            var appearance = new ObjectAppearance { SubPalettes = subPalettes, TextureChanges = textureChanges, AnimPartChanges = animPartChanges };

            if (subPalettes.Length > 0)
                appearance.PaletteId = reader.ReadPackedDataId(0x04000000);

            for (var i = 0; i < subPalettes.Length; i++)
            {
                var paletteId = reader.ReadPackedDataId(0x04000000);
                var offset = reader.ReadByte();
                var length = (int)reader.ReadByte();

                // retail: both are sent in units of 8 colors, and a length of 0 means the whole palette (Subpalette::UnPack).
                if (length == 0)
                    length = 256;

                subPalettes[i] = new SubPaletteChange(paletteId, offset * 8, length * 8);
            }

            for (var i = 0; i < textureChanges.Length; i++)
            {
                var partIndex = reader.ReadByte();
                var oldTextureId = reader.ReadPackedDataId(0x05000000);
                var newTextureId = reader.ReadPackedDataId(0x05000000);
                textureChanges[i] = new TextureChange(partIndex, oldTextureId, newTextureId);
            }

            for (var i = 0; i < animPartChanges.Length; i++)
            {
                var partIndex = reader.ReadByte();
                var partId = reader.ReadPackedDataId(0x01000000);
                animPartChanges[i] = new AnimPartChange(partIndex, partId);
            }

            reader.Align();
            return appearance;
        }
    }
}
