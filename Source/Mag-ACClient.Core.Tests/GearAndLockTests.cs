using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Common;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.GameMessages;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Core.Scripting;
using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests
{
    /// <summary>
    /// A weapon in each hand, outfits, and keys and lockpicks, against the network tests' scripted server.
    /// </summary>
    [TestClass]
    public class GearAndLockTests
    {
        private const uint Character = TestWorld.Character;
        private const uint Chest = 0x70000060;
        private const uint Olthoi = 0x70000061;

        private const uint IronKey = 0x80000030;
        private const uint SecondIronKey = 0x80000031;
        private const uint BrassKey = 0x80000032;
        private const uint Lockpick = 0x80000033;
        private const uint RareKey = 0x80000034;

        private const uint Sword = 0x80000040;
        private const uint Dagger = 0x80000041;
        private const uint Bow = 0x80000042;
        private const uint Shield = 0x80000043;
        private const uint Cap = 0x80000044;
        private const uint Helm = 0x80000045;

        private static readonly TimeSpan timeout = TestWorld.Timeout;

        private string directory;
        private uint stamp;

        [TestInitialize]
        public void MakeADirectory()
        {
            directory = Path.Combine(Path.GetTempPath(), "Mag-ACClient.Core.Tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            stamp = 1;
        }

        [TestCleanup]
        public void RemoveTheDirectory()
        {
            Directory.Delete(directory, true);
        }

        [TestMethod]
        public async Task AScript_UnlocksAChest()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);
                await BeNearAChestAsync(server);

                // The lockpick comes first in the pack.
                await CarryKeyAsync(server, Lockpick, "Superb Lockpick", 513);
                await CarryKeyAsync(server, RareKey, "Shimmering Skeleton Key", 30, ObjectDescriptionFlag.VolatileRare);
                await CarryKeyAsync(server, IronKey, "Iron Key", 500);
                await CarryKeyAsync(server, SecondIronKey, "Iron Key", 500);
                await CarryKeyAsync(server, BrassKey, "Brass Key", 501);
                await WorldScript.WaitForAsync(() => client.Objects.Contains(BrassKey) && client.Objects.Contains(Olthoi), "the keys and the chest");

                var log = new NamedLog();
                var script = Start(client, log, "unlock.lua", @"
                    command_delay(0)
                    print(unlock('Chest'))
                    print(unlock('Chest'))
                    print(unlock('Chest', { with = 'Shimmering*' }))
                    print(unlock('Chest', { with = 'Superb Lockpick', tries = 2 }))
                    print(unlock('Chest', { with = 'Iron Key' }))
                    print(unlock('Chest', { with = 'Gold Key' }))
                    print(unlock('Door'))
                    print(unlock(world.nearest('monster')))
                    print(pcall(unlock, 'Chest', { tries = 0 }))");

                // Each kind of key is tried once: the server knows which fits. The rare one, which would be used up, is left alone.
                await AnswerAppraisalAsync(server, isLocked: true);
                await AnswerUseAsync(server, BrassKey, WeenieError.KeyDoesntFitThisLock);
                await AnswerUseAsync(server, IronKey, WeenieError.KeyDoesntFitThisLock);

                // The lockpick fails, which is no error, and then it opens the lock. A retail server says so right after its answer.
                await AnswerUseAsync(server, Lockpick, WeenieError.None, before: RecordingSender.Write(new GameMessageSound(Chest, Sound.PicklockFail, 1)));
                await AnswerUseAsync(server, Lockpick, WeenieError.None, after: Unlocked(1));

                // A chest that isn't locked needs no key.
                await AnswerAppraisalAsync(server, isLocked: false);

                // The rare key, when it is asked for. The server may say that the lock is open before it answers.
                await AnswerAppraisalAsync(server, isLocked: true);
                await AnswerUseAsync(server, RareKey, WeenieError.None, before: Unlocked(2));

                // A lockpick that fails twice, and a server that says nothing of the failure but with a line of text.
                await AnswerAppraisalAsync(server, isLocked: true);
                await AnswerUseAsync(server, Lockpick, WeenieError.None);
                await AnswerUseAsync(server, Lockpick, WeenieError.None);

                await AnswerAppraisalAsync(server, isLocked: true);
                await AnswerUseAsync(server, IronKey, WeenieError.KeyDoesntFitThisLock);

                await script.Completion.WaitAsync(timeout);
                Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);

                var printed = Printed(log);
                Assert.AreEqual(string.Join("\n",
                    "true",
                    "true",
                    "true",
                    "false\tThe lock didn't open",
                    "false\tKeyDoesntFitThisLock",
                    "false\tnothing in the pack is called 'Gold Key'",
                    "false\tno door or chest nearby is called 'Door'",
                    "false\tThe Olthoi Soldier isn't a door or a chest"), string.Join("\n", printed.Take(8)));
                StringAssert.Contains(printed[8], "tries as a whole number from 1");

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task WithoutAKey_OrTheSkill_AScriptIsToldWhy()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);
                await BeNearAChestAsync(server);
                await WorldScript.WaitForAsync(() => client.Objects.Contains(Olthoi), "the chest");

                var unlocking = client.Locks.UnlockAsync(Chest);
                await AnswerAppraisalAsync(server, isLocked: true);
                Assert.AreEqual(UseResult.Declined("The Chest is locked, and the character has no key or lockpick"), await unlocking.WaitAsync(timeout));

                await CarryKeyAsync(server, IronKey, "Iron Key", 500);
                await CarryKeyAsync(server, Lockpick, "Superb Lockpick", 513);
                await WorldScript.WaitForAsync(() => client.Objects.Contains(Lockpick), "the lockpick");

                // The key doesn't fit, and the character can't pick locks.
                unlocking = client.Locks.UnlockAsync(Chest);
                await AnswerAppraisalAsync(server, isLocked: true);
                await AnswerUseAsync(server, IronKey, WeenieError.KeyDoesntFitThisLock);
                await AnswerUseAsync(server, Lockpick, WeenieError.YouArentTrainedInLockpicking);
                Assert.AreEqual(WeenieError.YouArentTrainedInLockpicking, (await unlocking.WaitAsync(timeout)).Error);

                // Out of reach, the next key would do no better.
                unlocking = client.Locks.UnlockAsync(Chest);
                await AnswerAppraisalAsync(server, isLocked: true);
                await AnswerUseAsync(server, IronKey, WeenieError.ActionCancelled);
                Assert.AreEqual(WeenieError.ActionCancelled, (await unlocking.WaitAsync(timeout)).Error);

                // Somebody else has unlocked it meanwhile.
                unlocking = client.Locks.UnlockAsync(Chest);
                await AnswerAppraisalAsync(server, isLocked: true);
                await AnswerUseAsync(server, IronKey, WeenieError.LockAlreadyUnlocked);
                Assert.IsTrue((await unlocking.WaitAsync(timeout)).Succeeded);

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task AScript_HoldsAWeaponInEachHand()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);
                await TestWorld.GiveRoomAsync(server, client);
                await CarryGearAsync(server, client);

                var log = new NamedLog();
                var script = Start(client, log, "hands.lua", @"
                    command_delay(0)
                    local sword, dagger = inventory.find('Iron Sword'), inventory.find('Dagger')
                    print(inventory.equip('Dagger', { hand = 'left' }))
                    print(inventory.equip(dagger, { hand = 'left' }))
                    print(inventory.equip(dagger, { hand = 'right' }))
                    print(inventory.equip(sword, { hand = 'left' }))
                    print(inventory.equip('Yumi', { hand = 'left' }))
                    print(inventory.equip('Kite Shield', { hand = 'right' }))
                    print(inventory.equip('Kite Shield', { hand = 'left' }))
                    print(pcall(inventory.equip, 'Yumi', { hand = 'both' }))");

                // The sword is in the right hand from the start. The place of the shield is free, and the retail client asks for it.
                await ExpectWieldAsync(server, Dagger, EquipMask.Shield);

                // To the other hand: the sword goes to the pack first, and the dagger straight from one hand to the other.
                await ExpectPackAsync(server, Sword);
                await ExpectWieldAsync(server, Dagger, EquipMask.MeleeWeapon);
                await ExpectWieldAsync(server, Sword, EquipMask.Shield);

                // The shield goes where the sword is.
                await ExpectPackAsync(server, Sword);
                await ExpectWieldAsync(server, Shield, EquipMask.Shield);

                await script.Completion.WaitAsync(timeout);
                Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);

                var printed = Printed(log);
                Assert.AreEqual(string.Join("\n",
                    "true",
                    "false\tThe Dagger is already being worn",
                    "true",
                    "true",
                    "false\tThe Yumi can't be held in the left hand",
                    "false\tThe Kite Shield can't be held in the right hand",
                    "true"), string.Join("\n", printed.Take(7)));
                StringAssert.Contains(printed[7], "hand as \"left\" or \"right\"");

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task AScript_ChangesOutfits()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);
                await TestWorld.GiveRoomAsync(server, client);
                await CarryGearAsync(server, client);
                await server.SendAsync(TestMessages.ItemWielded(Character, ++stamp, Dagger, EquipMask.Shield));
                await WorldScript.WaitForAsync(() => client.Objects.TryGet(Dagger, out var dagger) && dagger.WielderId == Character, "the dagger in the left hand");

                var log = new NamedLog();
                var script = Start(client, log, "outfit.lua", @"
                    command_delay(0)
                    local melee = inventory.outfit()
                    for _, item in ipairs(melee) do print(item.name, item.hand) end
                    print(inventory.wear({ 'Yumi', 'Steel Helm' }))
                    print(inventory.wear({ 'Yumi', 'Steel Helm' }))
                    print(inventory.wear(melee))
                    print(inventory.wear({ { name = 'Iron Sword', hand = 'left' }, { name = 'Dagger' }, 'Leather Cap', 'Tiara' }))
                    print(inventory.wear({ 'Iron Sword', 'Leather Cap', 'Steel Helm' }))
                    print(pcall(inventory.wear, 'Yumi'))
                    print(pcall(inventory.wear, { 'Yumi', true }))");

                // Everything else comes off first, and then the bow and the helm go on.
                await ExpectPackAsync(server, Sword, Cap, Dagger);
                await ExpectWieldAsync(server, Bow, EquipMask.MissileWeapon);
                await ExpectWieldAsync(server, Helm, EquipMask.HeadWear);

                // With it all on there is nothing to do. Then back, with the left hand last.
                await ExpectPackAsync(server, Bow, Helm);
                await ExpectWieldAsync(server, (Sword, EquipMask.MeleeWeapon), (Cap, EquipMask.HeadWear));
                await ExpectWieldAsync(server, Dagger, EquipMask.Shield);

                // The two weapons change places, and what stays on is left alone.
                await ExpectPackAsync(server, Sword, Dagger);
                await ExpectWieldAsync(server, Dagger, EquipMask.MeleeWeapon);
                await ExpectWieldAsync(server, Sword, EquipMask.Shield);

                // Two things for one place: the first is on, and the retail client won't have the second over it.
                await ExpectPackAsync(server, Sword, Dagger);
                await ExpectWieldAsync(server, Sword, EquipMask.MeleeWeapon);

                await script.Completion.WaitAsync(timeout);
                Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);

                var printed = Printed(log);
                CollectionAssert.AreEquivalent(new[] { "Iron Sword\tnil", "Leather Cap\tnil", "Dagger\tleft" }, printed.Take(3).ToArray());
                Assert.AreEqual(string.Join("\n",
                    "true",
                    "true",
                    "true",
                    "false\tTiara: the character carries nothing of that name",
                    "false\tSteel Helm: You must remove your Leather Cap to wear that"), string.Join("\n", printed.Skip(3).Take(5)));
                StringAssert.Contains(printed[8], "a list of what to wear");
                StringAssert.Contains(printed[9], "number 2 isn't one");

                await client.DisposeAsync();
            }
        }

        private static async Task BeNearAChestAsync(ScriptedServer server)
        {
            var sequences = new ObjectSequences(1, 1, 1, 1, 1, 1, 1, 1, 1);
            var chest = TestWorld.Describe(Chest, "Chest", new Vector3(3, 1, 1), ObjectDescriptionFlag.Stuck, instance: 1);
            chest = chest with { Weenie = chest.Weenie with { Type = ItemType.Container, ItemsCapacity = 24, Usable = Usable.Remote } };

            await server.SendAsync(RecordingSender.Write(chest), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(TestMessages.ObjectCreate(Olthoi, TestWorld.Here, new Vector3(2, 1, 1), Quaternion.Identity, sequences, "Olthoi Soldier",
                ItemType.Creature, ObjectDescriptionFlag.Attackable), GameMessageGroup.SmartboxQueue);
        }

        private static Task CarryKeyAsync(ScriptedServer server, uint id, string name, uint classId, ObjectDescriptionFlag flags = ObjectDescriptionFlag.None)
        {
            return server.SendAsync(TestWorld.Carried(id, new WeenieDescription
            {
                Name = name,
                ClassId = classId,
                Type = ItemType.Key,
                ObjectFlags = flags,
                Usable = Usable.SourceContainedTargetRemote,
                TargetType = ItemType.LockableMagicTarget,
            }), GameMessageGroup.SmartboxQueue);
        }

        /// <summary>
        /// A sword in the right hand and a cap on the head; a dagger, a bow, a shield and a helm in the pack.
        /// </summary>
        private static async Task CarryGearAsync(ScriptedServer server, GameClient client)
        {
            await server.SendAsync(TestMessages.ItemCreate(Sword, "Iron Sword", 0, Character, EquipMask.MeleeWeapon, validLocations: EquipMask.MeleeWeapon,
                combatUse: CombatUse.Melee, classId: 350), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(TestMessages.ItemCreate(Cap, "Leather Cap", 0, Character, EquipMask.HeadWear, validLocations: EquipMask.HeadWear,
                priority: CoverageMask.Head, classId: 351), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(TestMessages.ItemCreate(Dagger, "Dagger", Character, validLocations: EquipMask.MeleeWeapon, combatUse: CombatUse.Melee,
                classId: 352), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(TestMessages.ItemCreate(Bow, "Yumi", Character, validLocations: EquipMask.MissileWeapon, combatUse: CombatUse.Missile,
                ammoType: AmmoType.Arrow, classId: 353), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(TestMessages.ItemCreate(Shield, "Kite Shield", Character, validLocations: EquipMask.Shield, combatUse: CombatUse.Shield,
                classId: 354), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(TestMessages.ItemCreate(Helm, "Steel Helm", Character, validLocations: EquipMask.HeadWear, priority: CoverageMask.Head,
                classId: 355), GameMessageGroup.SmartboxQueue);
            await WorldScript.WaitForAsync(() => client.Objects.Contains(Helm), "the gear");
        }

        private static byte[] Unlocked(byte sequence)
        {
            return TestMessages.PublicUpdate((uint)GameMessageOpcode.PublicUpdatePropertyBool, sequence, Chest, (uint)PropertyBool.Locked, writer => writer.Write(0u));
        }

        private async Task AnswerAppraisalAsync(ScriptedServer server, bool isLocked)
        {
            Assert.AreEqual(Hex(Chest), TestWorld.Arguments(await server.ReceiveActionAsync(GameActionType.IdentifyObject).WaitAsync(timeout)));

            var appraisal = new GameEventIdentifyObjectResponse { ObjectId = Chest, Success = true, Bools = new[] { new BoolPropertyValue(PropertyBool.Locked, isLocked) } };
            await server.SendAsync(RecordingSender.WriteEvent(Character, ++stamp, appraisal));
        }

        private async Task AnswerUseAsync(ScriptedServer server, uint toolId, WeenieError error, byte[] before = null, byte[] after = null)
        {
            Assert.AreEqual(Hex(toolId) + Hex(Chest), TestWorld.Arguments(await server.ReceiveActionAsync(GameActionType.UseWithTarget).WaitAsync(timeout)));

            if (before != null)
                await server.SendAsync(before, GameMessageGroup.SmartboxQueue);

            await server.SendAsync(TestMessages.CharacterEvent(Character, ++stamp, GameEventType.UseDone, writer => writer.Write((uint)error)));

            if (after != null)
            {
                await Task.Delay(100);
                await server.SendAsync(after, GameMessageGroup.SmartboxQueue);
            }
        }

        /// <summary>
        /// The client puts these in the pack, in any order, each once the server has moved the one before.
        /// </summary>
        private async Task ExpectPackAsync(ScriptedServer server, params uint[] items)
        {
            var left = items.ToList();

            while (left.Count > 0)
            {
                var arguments = TestWorld.Arguments(await server.ReceiveActionAsync(GameActionType.PutItemInContainer).WaitAsync(timeout));
                var item = left.Find(id => arguments == Hex(id) + Hex(Character) + "00000000");
                Assert.AreNotEqual(0u, item, $"Put away {arguments}, and not one of {string.Join(", ", left.Select(Hex))}");

                left.Remove(item);
                await server.SendAsync(TestMessages.ItemPutInContainer(Character, ++stamp, item, Character));
            }
        }

        private async Task ExpectWieldAsync(ScriptedServer server, uint item, EquipMask location)
        {
            Assert.AreEqual(Hex(item) + Hex((uint)location), TestWorld.Arguments(await server.ReceiveActionAsync(GameActionType.GetAndWieldItem).WaitAsync(timeout)));
            await server.SendAsync(TestMessages.ItemWielded(Character, ++stamp, item, location));
        }

        /// <summary>
        /// The client puts these on, in any order.
        /// </summary>
        private async Task ExpectWieldAsync(ScriptedServer server, params (uint Id, EquipMask Location)[] items)
        {
            var left = items.ToList();

            while (left.Count > 0)
            {
                var arguments = TestWorld.Arguments(await server.ReceiveActionAsync(GameActionType.GetAndWieldItem).WaitAsync(timeout));
                var item = left.Find(one => arguments == Hex(one.Id) + Hex((uint)one.Location));
                Assert.AreNotEqual(0u, item.Id, $"Put on {arguments}");

                left.Remove(item);
                await server.SendAsync(TestMessages.ItemWielded(Character, ++stamp, item.Id, item.Location));
            }
        }

        private static string Hex(uint value)
        {
            return Convert.ToHexString(BitConverter.GetBytes(value));
        }

        /// <summary>
        /// What the script printed.
        /// </summary>
        private static string[] Printed(NamedLog log)
        {
            const string prefix = "[script] Information: ";
            return log.Entries.Where(entry => !entry.StartsWith(prefix + "Script ")).Select(entry => entry.Substring(prefix.Length)).ToArray();
        }

        /// <summary>
        /// Starts a script, and gives it the server's messages as whoever runs a script does.
        /// </summary>
        private Script Start(GameClient client, NamedLog log, string name, string source)
        {
            var path = Path.Combine(directory, name);
            File.WriteAllText(path, source);

            var script = new Script(client, path, log.Create("script"));

            _ = Task.Run(async () =>
            {
                await foreach (var message in client.Messages.ReadAllAsync())
                    script.OnMessage(message);
            });

            script.Start();
            return script;
        }
    }
}
