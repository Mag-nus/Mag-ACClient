using System;
using System.Collections.Generic;

using ACE.Networking.Common.GameEvent;
using ACE.Networking.Common.GameMessages;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// What a container holds.
    /// The server sends it for each of a character's side packs on entering the world, and for a container when it is opened.
    /// The objects themselves come in <see cref="ObjectCreate"/> messages.
    /// </summary>
    public sealed class ContainerContents
    {
        private ContainerContents()
        {
        }

        public uint ContainerId { get; private set; }

        public IReadOnlyList<InventoryEntry> Items { get; private set; }

        /// <summary>
        /// Reads a whole message: the game event's opcode, the character's ID, the event's stamp and type, and the contents.
        /// </summary>
        public static bool TryParse(ReadOnlySpan<byte> message, out ContainerContents contents)
        {
            return TryParse(message, out contents, out _);
        }

        /// <summary>
        /// retail: the ViewContents event, ClientUISystem::OnViewContents
        /// </summary>
        /// <param name="length">How much of the message was read.</param>
        internal static bool TryParse(ReadOnlySpan<byte> message, out ContainerContents contents, out int length)
        {
            var reader = new MessageReader(message);
            if (reader.ReadUInt32() != (uint)GameMessageOpcode.GameEvent)
                reader.Fail();

            // The character the event is for, and the stamp the session has already put the events in order by.
            reader.Skip(8);

            if (reader.ReadUInt32() != (uint)GameEventType.ViewContents)
                reader.Fail();

            contents = new ContainerContents { ContainerId = reader.ReadUInt32() };
            contents.Items = InventoryEntry.ReadList(ref reader);

            length = reader.Position;
            if (reader.Failed)
                contents = null;

            return !reader.Failed;
        }
    }
}
