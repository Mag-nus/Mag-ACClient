using System;
using System.Buffers.Binary;
using System.Text;

using ACE.Networking.Common.Enum;

namespace ACE.Networking.Client.Protocol
{
    /// <summary>
    /// The login header: the client version, then the account and password.
    /// retail: CLogonHeader::CreateFromData, NetAuthenticator::StreamPack
    /// </summary>
    internal static class LoginRequest
    {
        /// <summary>
        /// retail: ClientNet::SendLoginRequest
        /// </summary>
        public const string ClientVersion = "1802";

        /// <summary>
        /// Longest account or password this accepts, in bytes.
        /// Together they must still fit one packet, which <see cref="Write"/> checks.
        /// </summary>
        public const int MaxCredentialLength = 255;

        // Latin-1 matches Windows-1252, which retail uses, for everything but 0x80-0x9F, and needs no code page provider.
        private static readonly Encoding encoding = Encoding.Latin1;

        /// <summary>
        /// Writes the header and returns its length.
        /// </summary>
        /// <exception cref="ArgumentException">The account and password don't fit in one packet.</exception>
        public static int Write(Span<byte> destination, string account, string password, uint timestamp, string clientVersion = ClientVersion)
        {
            var version = string.IsNullOrEmpty(clientVersion) ? ClientVersion : clientVersion;
            var accountLength = encoding.GetByteCount(account);
            var passwordLength = encoding.GetByteCount(password);

            if (accountLength > MaxCredentialLength || passwordLength > MaxCredentialLength)
                throw new ArgumentException($"The account and password can each be at most {MaxCredentialLength} bytes.");

            var passwordPrefix = passwordLength < 0x80 ? 1 : 2;

            // Auth type, auth flags, timestamp, account, an empty buffer, then the password buffer.
            var authSize = 12 + String16Size(accountLength) + 4 + 4 + passwordPrefix + passwordLength;
            var total = String16Size(version.Length) + 4 + authSize;

            if (total > destination.Length)
                throw new ArgumentException("The account and password are too long to fit in a login request.");

            destination.Slice(0, total).Clear();

            var offset = WriteString16(destination, version);

            BinaryPrimitives.WriteUInt32LittleEndian(destination.Slice(offset), (uint)authSize);
            BinaryPrimitives.WriteUInt32LittleEndian(destination.Slice(offset + 4), (uint)NetAuthType.AccountPassword);
            BinaryPrimitives.WriteUInt32LittleEndian(destination.Slice(offset + 8), 0); // auth flags
            BinaryPrimitives.WriteUInt32LittleEndian(destination.Slice(offset + 12), timestamp);
            offset += 16;

            offset += WriteString16(destination.Slice(offset), account);

            // An empty buffer.
            // Retail captures have these 4 zero bytes here, and ACE reads them as an empty "log in as" account.
            offset += 4;

            BinaryPrimitives.WriteUInt32LittleEndian(destination.Slice(offset), (uint)(passwordPrefix + passwordLength));
            offset += 4;

            // The string's own length, packed into 1 byte, or 2 with the high bit set.
            if (passwordPrefix == 1)
                destination[offset++] = (byte)passwordLength;
            else
            {
                destination[offset++] = (byte)(0x80 | (passwordLength >> 8));
                destination[offset++] = (byte)passwordLength;
            }

            offset += encoding.GetBytes(password, destination.Slice(offset));

            return offset;
        }

        /// <summary>
        /// Writes a 16-bit length, then the characters, padded so the whole field is a multiple of 4 bytes.
        /// </summary>
        private static int WriteString16(Span<byte> destination, string value)
        {
            var length = encoding.GetBytes(value, destination.Slice(2));
            BinaryPrimitives.WriteUInt16LittleEndian(destination, (ushort)length);
            return String16Size(length);
        }

        private static int String16Size(int length)
        {
            return (2 + length + 3) & ~3;
        }
    }
}
