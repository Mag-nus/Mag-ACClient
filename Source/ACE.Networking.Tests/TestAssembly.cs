using System;
using System.Text;

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ACE.Networking.Tests
{
    [TestClass]
    public static class TestAssembly
    {
        /// <summary>
        /// ACE's string helpers use code page 1252, which a host has to register, as ACE.Server does at startup.
        /// The client code under test doesn't need it.
        /// </summary>
        [AssemblyInitialize]
        public static void Initialize(TestContext context)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        }
    }
}
