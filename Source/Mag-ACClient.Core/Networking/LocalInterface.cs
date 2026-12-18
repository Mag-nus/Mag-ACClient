using System;
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace Mag_ACClient.Core.Networking
{
    /// <summary>
    /// Picks the local address a client's socket uses, as the retail client's Net.BindInterface preference does.
    /// The preference names a network, and the client uses the first of the machine's addresses that is on it.
    /// retail: ParseInterfaceString, ClientNet::InitAddresses
    /// </summary>
    public static class LocalInterface
    {
        /// <summary>
        /// Reads a network as the preference gives it: an address, a slash, and a mask that is either dotted or a count of bits.
        /// "10.1.0.0/255.255.0.0" and "10.1.0.0/16" are the same network.
        /// </summary>
        public static bool TryParse(string setting, out IPAddress network, out IPAddress mask)
        {
            network = null;
            mask = null;

            if (string.IsNullOrWhiteSpace(setting))
                return false;

            var slash = setting.IndexOf('/');
            if (slash < 0 || !TryParseIPv4(setting.AsSpan(0, slash).Trim(), out network))
                return false;

            var maskText = setting.AsSpan(slash + 1).Trim();
            if (maskText.Contains('.'))
                return TryParseIPv4(maskText, out mask);

            if (!int.TryParse(maskText, out var bits) || bits < 0 || bits > 32)
                return false;

            var value = bits == 0 ? 0u : uint.MaxValue << (32 - bits);
            mask = new IPAddress(new[] { (byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value });
            return true;
        }

        /// <summary>
        /// The first of the addresses that is on the network the setting names.
        /// Null if none is, or if the setting can't be read: the retail client then leaves the choice to the system.
        /// </summary>
        public static IPAddress Find(string setting, IEnumerable<IPAddress> addresses)
        {
            if (!TryParse(setting, out var network, out var mask))
                return null;

            Span<byte> wanted = stackalloc byte[4];
            Span<byte> masked = stackalloc byte[4];
            Span<byte> candidate = stackalloc byte[4];
            network.TryWriteBytes(wanted, out _);
            mask.TryWriteBytes(masked, out _);

            foreach (var address in addresses)
            {
                if (address.AddressFamily != AddressFamily.InterNetwork || !address.TryWriteBytes(candidate, out _))
                    continue;

                // retail: the address under the mask has to be the network as it was written, so "10.1.2.3/16" matches nothing.
                var matches = true;
                for (var i = 0; i < 4; i++)
                    matches &= (candidate[i] & masked[i]) == wanted[i];

                if (matches)
                    return address;
            }

            return null;
        }

        /// <summary>
        /// The IPv4 addresses of this machine's interfaces that are up.
        /// </summary>
        public static List<IPAddress> GetAddresses()
        {
            var addresses = new List<IPAddress>();

            foreach (var networkInterface in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (networkInterface.OperationalStatus != OperationalStatus.Up)
                    continue;

                foreach (var unicast in networkInterface.GetIPProperties().UnicastAddresses)
                {
                    if (unicast.Address.AddressFamily == AddressFamily.InterNetwork)
                        addresses.Add(unicast.Address);
                }
            }

            return addresses;
        }

        private static bool TryParseIPv4(ReadOnlySpan<char> text, out IPAddress address)
        {
            // IPAddress.TryParse also takes forms such as "10.1" and "0x0A010000", which the retail client doesn't.
            address = null;
            return text.Count('.') == 3 && IPAddress.TryParse(text, out address) && address.AddressFamily == AddressFamily.InterNetwork;
        }
    }
}
