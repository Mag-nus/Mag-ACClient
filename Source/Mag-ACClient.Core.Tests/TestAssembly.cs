using System;
using System.Text;

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Mag_ACClient.Core.Tests
{
    [TestClass]
    public static class TestAssembly
    {
        /// <summary>
        /// ACE's string writer, which the message builders use, needs code page 1252.
        /// </summary>
        [AssemblyInitialize]
        public static void Initialize(TestContext context)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        }
    }
}
