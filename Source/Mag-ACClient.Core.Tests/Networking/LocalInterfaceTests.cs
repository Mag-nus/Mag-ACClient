using System;
using System.Net;
using System.Net.Sockets;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Mag_ACClient.Core.Networking;

namespace Mag_ACClient.Core.Tests.Networking
{
    /// <summary>
    /// The retail client's choice of a local address, from its Net.BindInterface preference.
    /// </summary>
    [TestClass]
    public class LocalInterfaceTests
    {
        private static readonly IPAddress[] addresses =
        {
            IPAddress.Loopback,
            IPAddress.IPv6Loopback,
            IPAddress.Parse("192.168.1.20"),
            IPAddress.Parse("10.1.7.4"),
            IPAddress.Parse("10.1.9.9"),
        };

        [TestMethod]
        public void TheMask_IsDottedOrACountOfBits()
        {
            Assert.IsTrue(LocalInterface.TryParse("10.1.0.0/255.255.0.0", out var network, out var mask));
            Assert.AreEqual(IPAddress.Parse("10.1.0.0"), network);
            Assert.AreEqual(IPAddress.Parse("255.255.0.0"), mask);

            Assert.IsTrue(LocalInterface.TryParse(" 10.1.0.0 / 16 ", out network, out mask));
            Assert.AreEqual(IPAddress.Parse("10.1.0.0"), network);
            Assert.AreEqual(IPAddress.Parse("255.255.0.0"), mask);

            Assert.IsTrue(LocalInterface.TryParse("0.0.0.0/0", out _, out mask));
            Assert.AreEqual(IPAddress.Any, mask);

            Assert.IsTrue(LocalInterface.TryParse("10.1.7.4/32", out _, out mask));
            Assert.AreEqual(IPAddress.Broadcast, mask);
        }

        [TestMethod]
        public void WhatIsntANetwork_IsRefused()
        {
            foreach (var setting in new[] { null, "", "10.1.0.0", "10.1.0.0/", "10.1.0.0/33", "10.1.0.0/-1", "10.1/16", "ten/16", "::1/64", "10.1.0.0/255.255" })
                Assert.IsFalse(LocalInterface.TryParse(setting, out _, out _), setting);
        }

        [TestMethod]
        public void TheFirstAddressOnTheNetwork_IsTheOne()
        {
            Assert.AreEqual(IPAddress.Parse("10.1.7.4"), LocalInterface.Find("10.1.0.0/16", addresses));
            Assert.AreEqual(IPAddress.Parse("10.1.9.9"), LocalInterface.Find("10.1.9.0/255.255.255.0", addresses));
            Assert.AreEqual(IPAddress.Parse("192.168.1.20"), LocalInterface.Find("192.168.1.20/32", addresses));
            Assert.AreEqual(IPAddress.Loopback, LocalInterface.Find("0.0.0.0/0", addresses));

            // No address is on it, the network is written with bits its mask hides, and the setting can't be read.
            Assert.IsNull(LocalInterface.Find("172.16.0.0/12", addresses));
            Assert.IsNull(LocalInterface.Find("10.1.7.4/16", addresses));
            Assert.IsNull(LocalInterface.Find("eth0", addresses));
        }

        [TestMethod]
        public void ThisMachinesAddresses_AreIPv4()
        {
            // Which is all the retail client uses.
            foreach (var address in LocalInterface.GetAddresses())
                Assert.AreEqual(AddressFamily.InterNetwork, address.AddressFamily);
        }
    }
}
