using System;

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Mag_ACClient.Core.Tests
{
    /// <summary>
    /// acclient's preferences file, as these clients read it.
    /// </summary>
    [TestClass]
    public class UserPreferencesTests
    {
        [TestMethod]
        public void APreference_IsNamedByItsSectionAndKey()
        {
            // As the retail client saves them: a preference named Net.UserSpecifiedPort is the key UserSpecifiedPort under [Net].
            var preferences = UserPreferences.Parse(new[]
            {
                "[Display]",
                "FullScreen=False",
                "Resolution=1920x1080",
                "",
                "[Net]",
                "UserSpecifiedPort=5000",
                "ComputeUniquePort=True",
                "BindInterface=10.1.0.0/16",
            });

            Assert.AreEqual(5000, preferences.UserSpecifiedPort);
            Assert.IsTrue(preferences.ComputeUniquePort);
            Assert.AreEqual("10.1.0.0/16", preferences.BindInterface);

            Assert.IsTrue(preferences.TryGetValue("Display.Resolution", out var resolution));
            Assert.AreEqual("1920x1080", resolution);
            Assert.IsTrue(preferences.TryGetValue("display.fullscreen", out _));
            Assert.IsFalse(preferences.TryGetValue("Resolution", out _));
            Assert.IsFalse(preferences.TryGetValue("Net.Resolution", out _));
        }

        [TestMethod]
        public void WhatIsntThere_HasItsDefault()
        {
            foreach (var preferences in new[] { UserPreferences.Empty, UserPreferences.Parse(new[] { "[Net]", "BindInterface=", "UserSpecifiedPort=many", "ComputeUniquePort=False" }) })
            {
                Assert.AreEqual(0, preferences.UserSpecifiedPort);
                Assert.IsFalse(preferences.ComputeUniquePort);
                Assert.IsNull(preferences.BindInterface);
            }

            Assert.AreEqual(0, UserPreferences.Parse(new[] { "[Net]", "UserSpecifiedPort=70000" }).UserSpecifiedPort);
        }

        [TestMethod]
        public void TheFile_IsReadLooselyAsWindowsReadsIt()
        {
            var preferences = UserPreferences.Parse(new[]
            {
                "UserSpecifiedPort=1",
                "; a comment",
                "  [ Net ]  ",
                "  UserSpecifiedPort = 5000  ",
                "not a pair",
                "=nothing",
                "ComputeUniquePort=1",
                "[Other]",
                "Path=C:\\Games\\a=b",
                "[Net]",
                "UserSpecifiedPort=5001",
            });

            // A key before any section belongs to none; spaces around names and values don't count; a key that comes twice has its last value.
            Assert.AreEqual(5001, preferences.UserSpecifiedPort);
            Assert.IsTrue(preferences.ComputeUniquePort);
            Assert.IsTrue(preferences.TryGetValue("Other.Path", out var path));
            Assert.AreEqual("C:\\Games\\a=b", path);
        }
    }
}
