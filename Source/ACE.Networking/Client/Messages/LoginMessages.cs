using System;

using ACE.Networking.Common.GameAction;
using ACE.Networking.Common.GameMessages;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// The messages a client sends between connecting and standing in the world.
    /// Each method writes one whole message and returns its length.
    /// </summary>
    internal static class LoginMessages
    {
        /// <summary>
        /// The client's language: English.
        /// retail: DBCache::GetLocalLanguage
        /// </summary>
        private const uint English = 1;

        /// <summary>
        /// Room for the longest message here: the dat check's answer is 80 bytes, and the others carry at most an account name.
        /// </summary>
        public const int MaxLength = 300;

        /// <summary>
        /// Writes a message that is nothing but its opcode.
        /// </summary>
        public static int WriteOpcode(Span<byte> destination, GameMessageOpcode opcode)
        {
            var writer = new MessageWriter(destination);
            writer.WriteUInt32((uint)opcode);
            return writer.Length;
        }

        /// <summary>
        /// Answers the server's dat check with the iterations the client holds: for each file, every one from 1 up to its count.
        /// Retail lists the portal, language and cell files, in that order, as captures show.
        /// retail: CLCache::OnServerInterrogation
        /// </summary>
        public static int WriteInterrogationResponse(Span<byte> destination, DatIterations iterations)
        {
            var writer = new MessageWriter(destination);
            writer.WriteUInt32((uint)GameMessageOpcode.DDD_InterrogationResponse);
            writer.WriteUInt32(English);

            writer.WriteInt32(3);
            WriteIterationList(ref writer, fileType: 0, fileId: 1, iterations.Portal);
            WriteIterationList(ref writer, fileType: 1, fileId: 3, iterations.Language);
            WriteIterationList(ref writer, fileType: 1, fileId: 2, iterations.Cell);

            // The list of iterations without keys is empty, and the flags are zero.
            writer.WriteInt32(0);
            writer.WriteUInt32(0);
            return writer.Length;
        }

        /// <summary>
        /// Asks to enter the world as a character.
        /// It follows the server's go-ahead to the enter-world request.
        /// </summary>
        /// <param name="accountName">The account's name as the character list gave it.</param>
        public static int WriteEnterWorld(Span<byte> destination, uint characterId, string accountName)
        {
            var writer = new MessageWriter(destination);
            writer.WriteUInt32((uint)GameMessageOpcode.CharacterEnterWorld);
            writer.WriteUInt32(characterId);
            writer.WriteString16(accountName);
            return writer.Length;
        }

        /// <summary>
        /// Asks the server to take the character out of the world, back to character selection.
        /// retail: Proto_UI::LogOffCharacter
        /// </summary>
        public static int WriteLogOff(Span<byte> destination, uint characterId)
        {
            var writer = new MessageWriter(destination);
            writer.WriteUInt32((uint)GameMessageOpcode.CharacterLogOff);
            writer.WriteUInt32(characterId);
            return writer.Length;
        }

        /// <summary>
        /// Asks the server to delete a character, named by its place in the character list, counting from 0.
        /// retail: Proto_UI::SendDeleteCharacter
        /// </summary>
        /// <param name="accountName">The account's name as the character list gave it.</param>
        public static int WriteDeleteCharacter(Span<byte> destination, string accountName, uint slot)
        {
            var writer = new MessageWriter(destination);
            writer.WriteUInt32((uint)GameMessageOpcode.CharacterDelete);
            writer.WriteString16(accountName);
            writer.WriteUInt32(slot);
            return writer.Length;
        }

        /// <summary>
        /// Wraps a game action: the opcode, the action's number in this world session, the action, and its arguments.
        /// retail: Proto_UI::SendToWeenie
        /// </summary>
        public static int WriteGameAction(Span<byte> destination, uint sequence, GameActionType action, ReadOnlySpan<byte> arguments)
        {
            var writer = new MessageWriter(destination);
            writer.WriteUInt32((uint)GameMessageOpcode.GameAction);
            writer.WriteUInt32(sequence);
            writer.WriteUInt32((uint)action);
            writer.WriteBytes(arguments);
            return writer.Length;
        }

        /// <summary>
        /// One file's entry: its type and ID, how many iterations, then the set of them.
        /// A run of consecutive numbers is written as its length, negated, then its first number.
        /// retail: CMostlyConsecutiveIntSet
        /// </summary>
        private static void WriteIterationList(ref MessageWriter writer, int fileType, int fileId, int iterations)
        {
            writer.WriteInt32(fileType);
            writer.WriteInt32(fileId);
            writer.WriteInt32(iterations);

            if (iterations > 0)
            {
                writer.WriteInt32(-iterations);
                writer.WriteInt32(1);
            }
        }
    }
}
