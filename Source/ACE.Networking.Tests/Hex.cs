using System;

namespace ACE.Networking.Tests
{
    internal static class Hex
    {
        public static byte[] ToBytes(string hex)
        {
            return Convert.FromHexString(hex);
        }
    }
}
