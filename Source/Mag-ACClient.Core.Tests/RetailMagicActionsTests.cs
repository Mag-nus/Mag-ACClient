using System;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using ACE.Networking.Common;
using ACE.Networking.Common.Messages;
using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests
{
    [TestClass]
    public class RetailMagicActionsTests
    {
        private const uint Character = TestWorld.Character;
        private static readonly TimeSpan Timeout = TestWorld.Timeout;

        [TestMethod]
        public async Task Magic_SpellBarsFiltersComponentsAndCasting_MatchRetailProtocol()
        {
            using var server = new ScriptedServer();
            var client = TestWorld.NewClient(server);
            await TestWorld.EnterAsync(server, client);

            // Teach two spells via server MagicUpdateSpell events.
            await server.SendAsync(TestMessages.CharacterEvent(Character, 2, GameEventType.MagicUpdateSpell, w => w.Write(101u)));
            await server.SendAsync(TestMessages.CharacterEvent(Character, 3, GameEventType.MagicUpdateSpell, w => w.Write(202u)));
            await WaitForAsync(() => client.Character.KnowsSpell(101u) && client.Character.KnowsSpell(202u));

            // AddSpellFavorite (0x01E3) sends 0-based position & bar and updates local CharacterState.
            client.AddSpellFavorite(101u, 0, 2);
            var add1 = await server.ReceiveActionAsync(GameActionType.AddSpellFavorite).WaitAsync(Timeout);
            Assert.AreEqual(101u, BitConverter.ToUInt32(add1.Data, 12));
            Assert.AreEqual(0u, BitConverter.ToUInt32(add1.Data, 16));
            Assert.AreEqual(2u, BitConverter.ToUInt32(add1.Data, 20));
            CollectionAssert.AreEqual(new[] { 101u }, client.Character.GetSpellBar(2));

            client.AddSpellFavorite(202u, 0, 2);
            await server.ReceiveActionAsync(GameActionType.AddSpellFavorite).WaitAsync(Timeout);
            CollectionAssert.AreEqual(new[] { 202u, 101u }, client.Character.GetSpellBar(2));

            // Reordering a spell already on bar 2 sends RemoveSpellFavorite (0x01E4) before AddSpellFavorite (0x01E3).
            client.AddSpellFavorite(101u, 0, 2);
            var reorderRem = await server.ReceiveActionAsync(GameActionType.RemoveSpellFavorite).WaitAsync(Timeout);
            Assert.AreEqual(101u, BitConverter.ToUInt32(reorderRem.Data, 12));
            Assert.AreEqual(2u, BitConverter.ToUInt32(reorderRem.Data, 16));
            var reorderAdd = await server.ReceiveActionAsync(GameActionType.AddSpellFavorite).WaitAsync(Timeout);
            Assert.AreEqual(101u, BitConverter.ToUInt32(reorderAdd.Data, 12));
            Assert.AreEqual(0u, BitConverter.ToUInt32(reorderAdd.Data, 16));
            CollectionAssert.AreEqual(new[] { 101u, 202u }, client.Character.GetSpellBar(2));

            // RemoveSpellFavorite (0x01E4) removes from that bar.
            client.RemoveSpellFavorite(202u, 2);
            var remFav = await server.ReceiveActionAsync(GameActionType.RemoveSpellFavorite).WaitAsync(Timeout);
            Assert.AreEqual(202u, BitConverter.ToUInt32(remFav.Data, 12));
            Assert.AreEqual(2u, BitConverter.ToUInt32(remFav.Data, 16));
            CollectionAssert.AreEqual(new[] { 101u }, client.Character.GetSpellBar(2));

            // RemoveSpell (0x01A8) sends RemoveSpellC2S; server MagicRemoveSpell clears the spell from bars too.
            client.RemoveSpell(101u);
            var remSpell = await server.ReceiveActionAsync(GameActionType.RemoveSpellC2S).WaitAsync(Timeout);
            Assert.AreEqual(101u, BitConverter.ToUInt32(remSpell.Data, 12));
            await server.SendAsync(TestMessages.CharacterEvent(Character, 4, GameEventType.MagicRemoveSpell, w => w.Write(101u)));
            await WaitForAsync(() => !client.Character.KnowsSpell(101u));
            Assert.AreEqual(0, client.Character.GetSpellBar(2).Length);

            // SetSpellbookFilter (0x0286) updates local SpellbookFilters.
            var mask = SpellBookFilterOptions.War | SpellBookFilterOptions.Level7 | SpellBookFilterOptions.Void;
            client.SetSpellbookFilter(mask);
            var filterAct = await server.ReceiveActionAsync(GameActionType.SpellbookFilter).WaitAsync(Timeout);
            Assert.AreEqual((uint)mask, BitConverter.ToUInt32(filterAct.Data, 12));
            Assert.AreEqual(mask, client.Character.SpellbookFilters);

            // SetDesiredComponentLevel (0x0224) clamps to retail max 5000.
            client.SetDesiredComponentLevel(776u, 9999u);
            var compAct = await server.ReceiveActionAsync(GameActionType.SetDesiredComponentLevel).WaitAsync(Timeout);
            Assert.AreEqual(776u, BitConverter.ToUInt32(compAct.Data, 12));
            Assert.AreEqual(5000u, BitConverter.ToUInt32(compAct.Data, 16));
            Assert.AreEqual(5000u, client.Character.GetDesiredComponentLevel(776u));

            // CastUntargetedSpellAsync (0x0048) and CastTargetedSpellAsync (0x004A) share the Item_UseDone queue.
            var untargeted = client.ItemUse.CastUntargetedSpellAsync(202u);
            var castUntargeted = await server.ReceiveActionAsync(GameActionType.CastUntargetedSpell).WaitAsync(Timeout);
            Assert.AreEqual(202u, BitConverter.ToUInt32(castUntargeted.Data, 12));
            Assert.IsTrue(client.ItemUse.IsBusy);
            await server.SendAsync(TestMessages.CharacterEvent(Character, 5, GameEventType.UseDone, w => w.Write(0u)));
            var untargetedRes = await untargeted.WaitAsync(Timeout);
            Assert.IsTrue(untargetedRes.Succeeded);
            Assert.IsFalse(client.ItemUse.IsBusy);

            var targeted = client.ItemUse.CastTargetedSpellAsync(Character, 202u);
            var castTargeted = await server.ReceiveActionAsync(GameActionType.CastTargetedSpell).WaitAsync(Timeout);
            Assert.AreEqual(Character, BitConverter.ToUInt32(castTargeted.Data, 12));
            Assert.AreEqual(202u, BitConverter.ToUInt32(castTargeted.Data, 16));
            await server.SendAsync(TestMessages.CharacterEvent(Character, 6, GameEventType.UseDone, w => w.Write(0u)));
            var targetedRes = await targeted.WaitAsync(Timeout);
            Assert.IsTrue(targetedRes.Succeeded);

            // Timed enchantments record receipt timestamps.
            await server.SendAsync(TestMessages.CharacterEvent(Character, 7, GameEventType.MagicUpdateEnchantment,
                w => TestMessages.WriteEnchantment(w, 202, 1, EnchantmentTypeFlags.Additive | EnchantmentTypeFlags.Beneficial, duration: 180.0)));
            await WaitForAsync(() => client.Character.GetTimedEnchantments().Length == 1);
            var timed = client.Character.GetTimedEnchantments();
            Assert.AreEqual(202, timed[0].Enchantment.SpellId);
            Assert.IsTrue(timed[0].ReceivedAt >= 0.0 && timed[0].ReceivedAt <= client.ElapsedSeconds);

            await client.DisposeAsync();
        }

        private static async Task WaitForAsync(Func<bool> predicate)
        {
            var deadline = DateTime.UtcNow + Timeout;
            while (!predicate())
            {
                if (DateTime.UtcNow >= deadline)
                    Assert.Fail("Timed out waiting for magic state.");
                await Task.Delay(10);
            }
        }
    }
}
