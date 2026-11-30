using System;

using ACE.Networking.Common.GameMessages;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// An object the client is to forget.
    /// </summary>
    /// <param name="InstanceSequence">Which creation of the object is meant, so a delete that arrives late doesn't remove a newer one.</param>
    public readonly record struct ObjectDelete(uint ObjectId, ushort InstanceSequence)
    {
        /// <summary>
        /// Reads a whole message, opcode included.
        /// </summary>
        public static bool TryParse(ReadOnlySpan<byte> message, out ObjectDelete deleted)
        {
            var reader = new MessageReader(message);
            if (reader.ReadUInt32() != (uint)GameMessageOpcode.ObjectDelete)
                reader.Fail();

            var objectId = reader.ReadUInt32();
            deleted = new ObjectDelete(objectId, reader.ReadUInt16());
            return !reader.Failed;
        }
    }
}
