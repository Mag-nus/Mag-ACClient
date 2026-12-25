using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity;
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
    /// The repo's scripts/hunting/hunt.lua, from its first spell to a looted corpse, and the functions it goes by: the kill event, the most
    /// health the character can have, and the time its enchantments have left.
    /// They take the dat files.
    /// </summary>
    [TestClass]
    public class HuntingScriptTests
    {
        private const uint Character = TestWorld.Character;
        private const uint Olthoi = 0x70000050;
        private const uint Corpse = 0x80000050;
        private const uint Coins = 0x80000060;
        private const uint Rock = 0x80000061;
        private const uint Kit = 0x80000070;
        private const uint Wand = 0x80000071;
        private const uint Sword = 0x80000072;
        private const uint Bow = 0x80000073;
        private const uint MoreArrows = 0x80000074;
        private const uint WornArrows = 0x80000075;
        private const uint Drudge = 0x70000051;
        private const uint Shopkeeper = 0x70000060;
        private const uint Portal = 0x70000080;
        private const uint StockedKit = 0x80000090;
        private const uint Gem = 0x80000062;
        private const uint Shell = 0x80000063;
        private const uint Ust = 0x80000076;

        private const ushort StrengthSelf = 2;

        private const ushort Ready = 0x03;
        private const ushort AimLevel = 0x1E;

        private static readonly TimeSpan timeout = TestWorld.Timeout;

        private string directory;
        private uint stamp = 2;

        [TestInitialize]
        public void MakeADirectory()
        {
            if (DatFiles.Physics == null)
                Assert.Inconclusive("The dat files weren't found.");

            directory = Directory.CreateTempSubdirectory("mag-acclient-").FullName;
        }

        [TestCleanup]
        public void RemoveTheDirectory()
        {
            if (directory != null)
                Directory.Delete(directory, true);
        }

        [TestMethod]
        [DataRow(true)]
        [DataRow(false)]
        public async Task Hunt_CastsHealsFightsAndLoots(bool namesAWeapon)
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server, DatFiles.Physics);
                await EnterAsync(server, client);
                await SetHealthAsync(server, client, 90);

                var source = File.ReadAllText(RepoScripts.Find("hunting/hunt.lua")).Replace("local SPELLS = {}", "local SPELLS = { 'Strength Self I' }").Replace("local DRAW_TIME = 2", "local DRAW_TIME = 0.1");
                var log = new NamedLog();
                Script script;

                if (namesAWeapon)
                {
                    script = Start(client, log, source.Replace("local WEAPON = nil", "local WEAPON = '*Sword*'"));
                    await server.ReceiveActionAsync(GameActionType.GetAndWieldItem).WaitAsync(timeout);
                    await server.SendAsync(TestMessages.ItemWielded(Character, stamp++, Sword, EquipMask.MeleeWeapon));
                }
                else
                {
                    await server.SendAsync(TestMessages.ItemWielded(Character, stamp++, Sword, EquipMask.MeleeWeapon));
                    await WorldScript.WaitForAsync(() => client.Objects.TryGet(Sword, out var sword) && sword.WielderId == Character, "the sword in the hand");
                    script = Start(client, log, source);
                }

                // The spell isn't on the character: it takes the wand in hand, casts, and takes up the sword again.
                Assert.AreEqual("72000080" + "01000050" + "00000000", await ReceiveAsync(server, GameActionType.PutItemInContainer));
                await server.SendAsync(TestMessages.ItemPutInContainer(Character, stamp++, Sword, Character));
                Assert.AreEqual("71000080" + "00000001", await ReceiveAsync(server, GameActionType.GetAndWieldItem));
                await server.SendAsync(TestMessages.ItemWielded(Character, stamp++, Wand, EquipMask.Held));

                Assert.AreEqual("01000050" + "02000000", await ReceiveAsync(server, GameActionType.CastTargetedSpell));
                await SendEventAsync(server, GameEventType.MagicUpdateEnchantment, writer => TestMessages.WriteEnchantment(writer, StrengthSelf, 1,
                    EnchantmentTypeFlags.Attribute | EnchantmentTypeFlags.Additive | EnchantmentTypeFlags.Beneficial, power: 1, category: (ushort)SpellCategory.StrengthRaising));
                await SendEventAsync(server, GameEventType.UseDone, writer => writer.Write(0u));

                await ReceiveAsync(server, GameActionType.PutItemInContainer);
                await server.SendAsync(TestMessages.ItemPutInContainer(Character, stamp++, Wand, Character));
                Assert.AreEqual("72000080" + "00001000", await ReceiveAsync(server, GameActionType.GetAndWieldItem));
                await server.SendAsync(TestMessages.ItemWielded(Character, stamp++, Sword, EquipMask.MeleeWeapon));

                // The spell has half an hour left, so it isn't cast again: the character fights.
                Assert.AreEqual("50000070", (await ReceiveAsync(server, GameActionType.TargetedMeleeAttack)).Substring(0, 8));
                await SendEventAsync(server, GameEventType.AttackDone, writer => writer.Write(0u));

                // It heals while the fight goes on.
                await SetHealthAsync(server, client, 30);
                Assert.AreEqual("70000080" + "01000050", await ReceiveAsync(server, GameActionType.UseWithTarget));
                await SetHealthAsync(server, client, 90);
                await SendEventAsync(server, GameEventType.UseDone, writer => writer.Write(0u));

                await SendEventAsync(server, GameEventType.UpdateHealth, writer =>
                {
                    writer.Write(Olthoi);
                    writer.Write(0f);
                });
                await SendEventAsync(server, GameEventType.KillerNotification, writer => writer.WriteString16L("You killed Olthoi Soldier!"));
                await SendEventAsync(server, GameEventType.AttackDone, writer => writer.Write((uint)WeenieError.ActionCancelled));

                // The corpse comes a while after the kill. Another's corpse, which is nearer, isn't looked into.
                await server.SendAsync(Around(Corpse + 1, "Corpse of Drudge", 0.5f), GameMessageGroup.SmartboxQueue);
                await server.SendAsync(Around(Corpse, "Corpse of Olthoi Soldier", 1.5f), GameMessageGroup.SmartboxQueue);
                Assert.AreEqual("50000080", await ReceiveAsync(server, GameActionType.Use));

                await server.SendAsync(TestMessages.ItemCreate(Coins, "Pyreal", Corpse, stackSize: 50, maxStackSize: 25000, classId: 273), GameMessageGroup.SmartboxQueue);
                await server.SendAsync(TestMessages.ItemCreate(Rock, "Rock", Corpse, value: 5), GameMessageGroup.SmartboxQueue);
                await server.SendAsync(TestMessages.ViewContents(Character, stamp++, Corpse, Rock, Coins));
                await SendEventAsync(server, GameEventType.UseDone, writer => writer.Write(0u));

                // The coins are wanted and the rock isn't.
                Assert.AreEqual("60000080" + "01000050" + "00000000", await ReceiveAsync(server, GameActionType.PutItemInContainer));
                await server.SendAsync(TestMessages.ItemPutInContainer(Character, stamp++, Coins, Character));
                Assert.AreEqual("50000080", await ReceiveAsync(server, GameActionType.Use));
                await SendEventAsync(server, GameEventType.CloseGroundContainer, writer => writer.Write(Corpse));
                await SendEventAsync(server, GameEventType.UseDone, writer => writer.Write(0u));

                await WorldScript.WaitForAsync(() => client.Container.OpenId == 0, "the corpse to close");
                Assert.AreEqual(ScriptStatus.Running, script.Status, script.Error);
                CollectionAssert.AreEqual(new[] { "cast Strength Self I", "healing, at 30 of 100", "You killed Olthoi Soldier!", "took 50 Pyreal" }, Printed(log),
                    string.Join("\n", log.Entries));

                // It dies, and logs out.
                await SendEventAsync(server, GameEventType.VictimNotification, writer => writer.WriteString16L("Olthoi Soldier got you!"));
                await script.Completion.WaitAsync(timeout);
                Assert.IsTrue(script.HasLoggedOut);

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public async Task Hunt_StaysWhereItIs_UnlessItChases_AndRestsInPeaceMode(bool chases)
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server, DatFiles.Physics);
                await EnterAsync(server, client);
                await SetHealthAsync(server, client, 90);
                await server.SendAsync(TestMessages.ItemWielded(Character, stamp++, Sword, EquipMask.MeleeWeapon));
                await server.SendAsync(RecordingSender.Write(TestWorld.Describe(Drudge, "Drudge", TestWorld.OnTheLand + Vector3.UnitX * 10, ObjectDescriptionFlag.Attackable, instance: 1)),
                    GameMessageGroup.SmartboxQueue);
                await WorldScript.WaitForAsync(() => client.Objects.Contains(Drudge) && client.Objects.TryGet(Sword, out var sword) && sword.WielderId == Character, "the drudge");

                var log = new NamedLog();
                var script = Start(client, log, File.ReadAllText(RepoScripts.Find("hunting/hunt.lua"))
                    .Replace("local MONSTERS = { \"*\" }", "local MONSTERS = { 'Drudge' }")
                    .Replace("local CHASE = false", chases ? "local CHASE = true" : "local CHASE = false")
                    .Replace("local PEACE_AFTER = 5", "local PEACE_AFTER = 1")
                    .Replace("local DRAW_TIME = 2", "local DRAW_TIME = 0.1"));

                var attack = server.ReceiveActionAsync(GameActionType.TargetedMeleeAttack);

                if (!chases)
                {
                    await Task.Delay(1500);
                    Assert.IsFalse(attack.IsCompleted);
                    Assert.AreEqual(CombatMode.NonCombat, client.Combat.Mode);

                    await server.SendAsync(TestMessages.PositionUpdate(Drudge, TestWorld.Here, TestWorld.OnTheLand + Vector3.UnitX * 3, instance: 1, position: 2, teleport: 2), GameMessageGroup.SmartboxQueue);
                }

                Assert.AreEqual("51000070", TestWorld.Arguments(await attack.WaitAsync(timeout)).Substring(0, 8));
                Assert.AreEqual(chases, client.Motion.Position.Value.Frame.Origin.X > TestWorld.OnTheLand.X + 5);

                await SendEventAsync(server, GameEventType.UpdateHealth, writer =>
                {
                    writer.Write(Drudge);
                    writer.Write(0f);
                });
                await SendEventAsync(server, GameEventType.AttackDone, writer => writer.Write((uint)WeenieError.ActionCancelled));
                Assert.AreEqual("01000000", await ReceiveAsync(server, GameActionType.ChangeCombatMode));

                Assert.AreEqual(ScriptStatus.Running, script.Status, script.Error);
                await script.DisposeAsync();
                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task Hunt_ShootsFromWhereItStands_AndPutsOnMoreArrows()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server, DatFiles.Physics);
                await EnterAsync(server, client);
                await SetHealthAsync(server, client, 90);

                await server.SendAsync(TestMessages.ItemCreate(Bow, "Yumi", 0, Character, EquipMask.MissileWeapon, validLocations: EquipMask.MissileWeapon,
                    combatUse: CombatUse.Missile, ammoType: AmmoType.Arrow), GameMessageGroup.SmartboxQueue);
                await server.SendAsync(TestMessages.ItemCreate(WornArrows, "Arrow", 0, Character, EquipMask.MissileAmmo, stackSize: 1, maxStackSize: 250,
                    validLocations: EquipMask.MissileAmmo, combatUse: CombatUse.Ammo, ammoType: AmmoType.Arrow), GameMessageGroup.SmartboxQueue);
                await server.SendAsync(TestMessages.ItemCreate(MoreArrows, "Arrow", Character, stackSize: 250, maxStackSize: 250,
                    validLocations: EquipMask.MissileAmmo, combatUse: CombatUse.Ammo, ammoType: AmmoType.Arrow), GameMessageGroup.SmartboxQueue);
                await server.SendAsync(TestMessages.ObjectCreate(Drudge, TestWorld.Here, TestWorld.OnTheLand + Vector3.UnitX * 10, Quaternion.Identity,
                    new ObjectSequences(1, 1, 1, 1, 1, 1, 1, 1, 1), "Drudge Prowler", ItemType.Creature, ObjectDescriptionFlag.Attackable), GameMessageGroup.SmartboxQueue);
                await WorldScript.WaitForAsync(() => client.Objects.Contains(Drudge), "the bow, the arrows and the drudge");

                var log = new NamedLog();
                var script = Start(client, log, File.ReadAllText(RepoScripts.Find("hunting/hunt.lua")).Replace("local MONSTERS = { \"*\" }", "local MONSTERS = { 'Drudge*' }").Replace("local DRAW_TIME = 2", "local DRAW_TIME = 0.1"));

                Assert.AreEqual("04000000", await ReceiveAsync(server, GameActionType.ChangeCombatMode));
                await MoveAsync(server, 5, Ready);
                Assert.AreEqual("51000070" + "02000000" + "0000003F", await ReceiveAsync(server, GameActionType.TargetedMissileAttack));
                Assert.IsTrue(client.Motion.Position.Value.Distance(new WorldPosition(TestWorld.Here, TestWorld.OnTheLand, Quaternion.Identity)) < 0.1f, "It walked.");

                // That was the last arrow of those it had on, as the retail server says it.
                await MoveAsync(server, 6, AimLevel);
                await server.SendAsync(TestMessages.ItemRemoved(WornArrows));
                await server.SendAsync(TestMessages.BlowLanded(Character, stamp++, "Drudge Prowler", 20));
                await SendEventAsync(server, GameEventType.WeenieError, writer => writer.Write((uint)WeenieError.YouAreOutOfAmmunition));
                await server.SendAsync(TestMessages.PrivateUpdate((uint)GameMessageOpcode.PrivateUpdatePropertyInt, (byte)stamp, (uint)PropertyInt.CombatMode, writer => writer.Write((int)CombatMode.NonCombat)));
                await MoveAsync(server, 7, Ready);
                await SendEventAsync(server, GameEventType.AttackDone, writer => writer.Write(0u));

                Assert.AreEqual("74000080" + "00008000", await ReceiveAsync(server, GameActionType.GetAndWieldItem));
                await server.SendAsync(TestMessages.ItemWielded(Character, stamp++, MoreArrows, EquipMask.MissileAmmo));
                Assert.AreEqual("04000000", await ReceiveAsync(server, GameActionType.ChangeCombatMode));
                Assert.AreEqual("51000070", (await ReceiveAsync(server, GameActionType.TargetedMissileAttack)).Substring(0, 8));

                await MoveAsync(server, 8, AimLevel);
                await SendEventAsync(server, GameEventType.UpdateHealth, writer =>
                {
                    writer.Write(Drudge);
                    writer.Write(0f);
                });
                await SendEventAsync(server, GameEventType.KillerNotification, writer => writer.WriteString16L("You killed Drudge Prowler!"));
                await SendEventAsync(server, GameEventType.AttackDone, writer => writer.Write((uint)WeenieError.ActionCancelled));

                // It leaves the dead one alone.
                await WorldScript.WaitForAsync(() => !client.Combat.IsAttackPending && Printed(log).Length > 0, "the attack to be over");
                await Task.Delay(500);
                Assert.IsFalse(client.Combat.IsAttackPending);
                Assert.AreEqual(ScriptStatus.Running, script.Status, script.Error);
                CollectionAssert.AreEqual(new[] { "You killed Drudge Prowler!" }, Printed(log), string.Join("\n", log.Entries));
                Assert.IsFalse(log.Entries.Any(entry => entry.Contains("Warning")), string.Join("\n", log.Entries));

                await script.DisposeAsync();
                await client.DisposeAsync();
            }
        }

        /// <summary>
        /// A mage weakens a monster once, attacks it with bolts until it is dead, and heals itself and gets mana between two spells.
        /// </summary>
        [TestMethod]
        public async Task Hunt_FightsWithSpells()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server, DatFiles.Physics);
                await EnterAsync(server, client);
                await SetHealthAsync(server, client, 90);

                var spells = client.Spellcasting.Spells;
                uint Spell(string name) => spells.Find(name, Array.Empty<uint>());
                string On(uint target, string name) => Hex(target) + Hex(Spell(name));

                foreach (var name in new[] { "Flame Bolt I", "Flame Bolt II", "Imperil Other I", "Heal Self I" })
                    await SendEventAsync(server, GameEventType.MagicUpdateSpell, writer => writer.Write(Spell(name)));

                byte sequence = 1;
                foreach (var skill in new[] { Skill.WarMagic, Skill.LifeMagic, Skill.CreatureEnchantment })
                    await server.SendAsync(RecordingSender.Write(new GameMessagePrivateUpdateSkill(sequence++, skill, 95, 1, SkillAdvancementClass.Trained, 0, 0, 0, 0)));

                // The foci of war and life magic, and iron scarabs.
                foreach (var classId in new uint[] { 15271, 15270, 689 })
                    await server.SendAsync(TestMessages.ItemCreate(0x80000200 + classId, $"Class {classId}", Character, stackSize: 5, maxStackSize: 100, classId: classId), GameMessageGroup.SmartboxQueue);

                await server.SendAsync(TestMessages.ItemCreate(0x80000300, "Prismatic Taper", Character, stackSize: 50, maxStackSize: 100, classId: 20631), GameMessageGroup.SmartboxQueue);
                await server.SendAsync(RecordingSender.Write(new GameMessagePrivateUpdateVital(1, PropertyAttribute2nd.MaxMana, 0, 100, 0, 100)));
                await WorldScript.WaitForAsync(() => client.Objects.Contains(0x80000300) && client.Character.Mana?.Current == 100, "the components and the mana");

                var log = new NamedLog();
                var script = Start(client, log, File.ReadAllText(RepoScripts.Find("hunting/hunt.lua"))
                    .Replace("local ATTACK_SPELLS = {}", "local ATTACK_SPELLS = { 'Frost Bolt', 'Flame Bolt' }")
                    .Replace("local WEAKEN_WITH = {}", "local WEAKEN_WITH = { 'Imperil Other' }")
                    .Replace("local HEAL_SPELL = nil", "local HEAL_SPELL = 'Heal Self'")
                    .Replace("local SPELLS = {}", "local SPELLS = { 'Strength Self' }")
                    .Replace("local DRAW_TIME = 2", "local DRAW_TIME = 0.1"));

                Assert.AreEqual("71000080" + "00000001", await ReceiveAsync(server, GameActionType.GetAndWieldItem));
                await server.SendAsync(TestMessages.ItemWielded(Character, stamp++, Wand, EquipMask.Held));

                Assert.AreEqual(On(Character, "Strength Self I"), await ReceiveAsync(server, GameActionType.CastTargetedSpell));
                await SendEventAsync(server, GameEventType.MagicUpdateEnchantment, writer => TestMessages.WriteEnchantment(writer, StrengthSelf, 1,
                    EnchantmentTypeFlags.Attribute | EnchantmentTypeFlags.Additive | EnchantmentTypeFlags.Beneficial, power: 1, category: (ushort)SpellCategory.StrengthRaising));
                await SayAsync(server, "You cast Strength Self I on yourself");

                // The first is resisted, and the second isn't.
                Assert.AreEqual(On(Olthoi, "Imperil Other I"), await ReceiveAsync(server, GameActionType.CastTargetedSpell));
                await SayAsync(server, "Olthoi Soldier resists your spell");
                Assert.AreEqual(On(Olthoi, "Imperil Other I"), await ReceiveAsync(server, GameActionType.CastTargetedSpell));
                await SayAsync(server, "You cast Imperil Other I on Olthoi Soldier");

                // It knows no frost bolt, and of the flame bolts it takes the stronger one.
                Assert.AreEqual(On(Olthoi, "Flame Bolt II"), await ReceiveAsync(server, GameActionType.CastTargetedSpell));
                await SetHealthAsync(server, client, 30);
                await SayAsync(server, "You burn Olthoi Soldier for 31 points with Flame Bolt II.");

                // It heals itself with a spell, and not with the kit.
                Assert.AreEqual(On(Character, "Heal Self I"), await ReceiveAsync(server, GameActionType.CastTargetedSpell));
                await SetHealthAsync(server, client, 90);
                await SayAsync(server, "You cast Heal Self I and restore 60 points of your health.");

                Assert.AreEqual(On(Olthoi, "Flame Bolt II"), await ReceiveAsync(server, GameActionType.CastTargetedSpell));
                await SendEventAsync(server, GameEventType.UpdateHealth, writer =>
                {
                    writer.Write(Olthoi);
                    writer.Write(0f);
                });
                await SendEventAsync(server, GameEventType.KillerNotification, writer => writer.WriteString16L("You killed Olthoi Soldier!"));
                await SayAsync(server, "You burn Olthoi Soldier for 31 points with Flame Bolt II.");

                // It leaves the dead one alone, and keeps the wand in its hand.
                await WorldScript.WaitForAsync(() => Printed(log).Length > 1, "the kill");
                await Task.Delay(500);
                Assert.AreEqual(ScriptStatus.Running, script.Status, script.Error);
                CollectionAssert.AreEqual(new[] { "cast Strength Self I", "You killed Olthoi Soldier!" }, Printed(log), string.Join("\n", log.Entries));
                Assert.IsFalse(log.Entries.Any(entry => entry.Contains("Warning")), string.Join("\n", log.Entries));
                Assert.AreEqual(CombatMode.Magic, client.Combat.Mode);

                await script.DisposeAsync();
                await client.DisposeAsync();
            }
        }

        /// <summary>
        /// Says what a spell did, and that the character is done with it.
        /// </summary>
        private async Task SayAsync(ScriptedServer server, string line)
        {
            await server.SendAsync(RecordingSender.Write(new GameMessageServerMessage(line, ChatMessageType.Magic)));
            await SendEventAsync(server, GameEventType.UseDone, writer => writer.Write(0u));
        }

        private static string Hex(uint value)
        {
            return Convert.ToHexString(BitConverter.GetBytes(value));
        }

        /// <summary>
        /// It has the things in a corpse examined where its rules need that, and salvages what it took for it: one material at a time.
        /// </summary>
        [TestMethod]
        public async Task Hunt_GoesByItsRules_AndSalvages()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server, DatFiles.Physics);
                await EnterAsync(server, client);
                await SetHealthAsync(server, client, 90);
                await server.SendAsync(TestWorld.Carried(Ust, new WeenieDescription { Name = "Ust", ClassId = 20646, Type = ItemType.TinkeringTool }), GameMessageGroup.SmartboxQueue);
                await WorldScript.WaitForAsync(() => client.Objects.TryGet(Ust, out _), "the salvaging tool");

                var log = new NamedLog();
                var script = Start(client, log, File.ReadAllText(RepoScripts.Find("hunting/hunt.lua"))
                    .Replace("local MONSTERS = { \"*\" }", "local MONSTERS = {}")
                    .Replace("local SALVAGE_AT = 10", "local SALVAGE_AT = 2")
                    .Replace("    -- { keep = true, type", "    { keep = true, type")
                    .Replace("    -- { salvage = true, material", "    { salvage = true, material"));
                await WorldScript.WaitForAsync(() => log.Entries.Any(entry => entry.Contains("Script hunt.lua started")), "the script");
                await Task.Delay(200);

                await SendEventAsync(server, GameEventType.KillerNotification, writer => writer.WriteString16L("You killed Olthoi Soldier!"));
                await server.SendAsync(Around(Corpse, "Corpse of Olthoi Soldier", 1.5f), GameMessageGroup.SmartboxQueue);
                await ReceiveAsync(server, GameActionType.Use);

                // A sword that isn't good enough to keep but is steel, a helm of iron, and one of poor workmanship.
                await PutInCorpseAsync(server, Rock, "Fine Sword", ItemType.MeleeWeapon, MaterialType.Steel, 8);
                await PutInCorpseAsync(server, Gem, "Iron Helm", ItemType.Armor, MaterialType.Iron, 7);
                await PutInCorpseAsync(server, Shell, "Poor Helm", ItemType.Armor, MaterialType.Iron, 2);
                await server.SendAsync(TestMessages.ViewContents(Character, stamp++, Corpse, Rock, Gem, Shell));
                await SendEventAsync(server, GameEventType.UseDone, writer => writer.Write(0u));

                Assert.AreEqual("61000080", await ReceiveAsync(server, GameActionType.IdentifyObject));
                await server.SendAsync(RecordingSender.WriteEvent(Character, stamp++, new GameEventIdentifyObjectResponse
                {
                    ObjectId = Rock,
                    Success = true,
                    Weapon = new WeaponProfile(DamageType.Slash, 30, Skill.HeavyWeapons, 40, 0.5, 1, 1, 1, 1, 0),
                }));

                foreach (var item in new[] { Rock, Gem })
                {
                    Assert.AreEqual(Convert.ToHexString(BitConverter.GetBytes(item)), (await ReceiveAsync(server, GameActionType.PutItemInContainer)).Substring(0, 8));
                    await server.SendAsync(TestMessages.ItemPutInContainer(Character, stamp++, item, Character));
                }

                await ReceiveAsync(server, GameActionType.Use);
                await SendEventAsync(server, GameEventType.CloseGroundContainer, writer => writer.Write(Corpse));
                await SendEventAsync(server, GameEventType.UseDone, writer => writer.Write(0u));

                // Two requests, each for one thing.
                foreach (var material in new[] { MaterialType.Steel, MaterialType.Iron })
                {
                    StringAssert.StartsWith(await ReceiveAsync(server, GameActionType.CreateTinkeringTool), "76000080" + "01000000");
                    await server.SendAsync(RecordingSender.WriteEvent(Character, stamp++, new GameEventSalvageOperationsResult(Skill.Salvaging, Array.Empty<uint>(),
                        new[] { new SalvageResult(material, 8, 5) }, 0)));
                    await SendEventAsync(server, GameEventType.UseDone, writer => writer.Write(0u));
                }

                await WorldScript.WaitForAsync(() => Printed(log).Length == 5, "the salvage");
                Assert.AreEqual(ScriptStatus.Running, script.Status, script.Error);
                CollectionAssert.AreEquivalent(new[] { "You killed Olthoi Soldier!", "took Fine Sword", "took Iron Helm", "salvaged 5 units of Steel", "salvaged 5 units of Iron" }, Printed(log),
                    string.Join("\n", log.Entries));

                await script.DisposeAsync();
                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task Hunt_SellsWhatItTook_AndRestocks_AndComesBack()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server, DatFiles.Physics);
                await EnterAsync(server, client);
                await SetHealthAsync(server, client, 90);
                await HaveMoneyAsync(server, client, 100);
                await PutAVendorAsync(server, client);

                var source = ReadScriptWithATrip("{ { name = 'Plain Healing Kit', keep = 4 } }").Replace("local SELL_AT = 20", "local SELL_AT = 2");
                var log = new NamedLog();
                var script = Start(client, log, source);
                await WorldScript.WaitForAsync(() => log.Entries.Any(entry => entry.Contains("Script hunt.lua started")), "the script");
                await Task.Delay(200);

                // Something it has a name for, and two things worth taking.
                await SendEventAsync(server, GameEventType.KillerNotification, writer => writer.WriteString16L("You killed Olthoi Soldier!"));
                await server.SendAsync(Around(Corpse, "Corpse of Olthoi Soldier", 1.5f), GameMessageGroup.SmartboxQueue);
                await ReceiveAsync(server, GameActionType.Use);
                await server.SendAsync(TestMessages.ItemCreate(Rock, "Small Mana Stone", Corpse, value: 3000), GameMessageGroup.SmartboxQueue);
                await server.SendAsync(TestMessages.ItemCreate(Gem, "Gem", Corpse, value: 2500, type: ItemType.Gem), GameMessageGroup.SmartboxQueue);
                await server.SendAsync(TestMessages.ItemCreate(Shell, "Shell", Corpse, value: 2600), GameMessageGroup.SmartboxQueue);
                await server.SendAsync(TestMessages.ViewContents(Character, stamp++, Corpse, Rock, Gem, Shell));
                await SendEventAsync(server, GameEventType.UseDone, writer => writer.Write(0u));

                foreach (var item in new[] { Rock, Gem, Shell })
                {
                    await ReceiveAsync(server, GameActionType.PutItemInContainer);
                    await server.SendAsync(TestMessages.ItemPutInContainer(Character, stamp++, item, Character));
                }

                await ReceiveAsync(server, GameActionType.Use);
                await SendEventAsync(server, GameEventType.CloseGroundContainer, writer => writer.Write(Corpse));
                await SendEventAsync(server, GameEventType.UseDone, writer => writer.Write(0u));

                // Two things to sell are what a trip takes. The vendor buys gems and nothing else.
                Assert.AreEqual("60000070", await ReceiveAsync(server, GameActionType.Use));
                Assert.IsTrue(client.Motion.Position.Value.Frame.Origin.X > TestWorld.OnTheLand.X + 9, "It isn't at the vendor.");
                await ShowShopAsync(server);
                await SendEventAsync(server, GameEventType.UseDone, writer => writer.Write(0u));

                Assert.AreEqual("60000070" + "01000000" + "01000000" + "62000080", await ReceiveAsync(server, GameActionType.Sell));
                await server.SendAsync(TestMessages.ItemRemoved(Gem));
                await HaveMoneyAsync(server, client, 1350);
                await ShowShopAsync(server);
                await SendEventAsync(server, GameEventType.UseDone, writer => writer.Write(0u));

                // It has one kit and is to have four, and there is money for two.
                Assert.AreEqual("60000070" + "01000000" + "02000000" + "90000080" + "00000000", await ReceiveAsync(server, GameActionType.Buy));
                await ShowShopAsync(server);
                await SendEventAsync(server, GameEventType.UseDone, writer => writer.Write(0u));

                await WorldScript.WaitForAsync(() => log.Has("[script] Information: back from the vendor"), "the character to come back");
                Assert.IsTrue(client.Motion.Position.Value.Distance(new WorldPosition(TestWorld.Here, TestWorld.OnTheLand, Quaternion.Identity)) <= 3);
                Assert.AreEqual(0u, client.Shop.VendorId);

                Assert.AreEqual(ScriptStatus.Running, script.Status, script.Error);
                CollectionAssert.AreEqual(new[]
                {
                    "You killed Olthoi Soldier!",
                    "took Small Mana Stone",
                    "took Gem",
                    "took Shell",
                    "going to a vendor",
                    "kept the Shell: That item cannot be sold here",
                    "sold 1 thing for 1250",
                    "bought 2 Plain Healing Kit",
                    "back from the vendor",
                }, Printed(log), string.Join("\n", log.Entries));

                await script.DisposeAsync();
                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task Hunt_GoesToTheVendor_WhenItHasNoneLeft()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server, DatFiles.Physics);
                await EnterAsync(server, client);
                await SetHealthAsync(server, client, 90);
                await PutAVendorAsync(server, client);

                var log = new NamedLog();
                var script = Start(client, log, ReadScriptWithATrip("{ { name = 'Arrow', keep = 100 } }"));

                // The server takes the character over on its way, as it does for a gesture. It sets off again.
                await WorldScript.WaitForAsync(() => client.Motion.IsMoving, "the character to set off");
                await server.SendAsync(RecordingSender.Write(new GameMessageMovementEvent(Character, 100, MovementSequence: 2, ServerControlSequence: 2, IsAutonomous: false,
                    new MovementData { CurrentStyle = MotionStance.NonCombat, State = new InterpretedMotionState { CurrentStyle = MotionStance.NonCombat } })), GameMessageGroup.SmartboxQueue);
                await WorldScript.WaitForAsync(() => !client.Motion.IsMoving, "the character to stand");

                Assert.AreEqual("60000070", await ReceiveAsync(server, GameActionType.Use));
                await ShowShopAsync(server);
                await SendEventAsync(server, GameEventType.UseDone, writer => writer.Write(0u));

                // It comes back without any, and doesn't set off again at once.
                await WorldScript.WaitForAsync(() => log.Has("[script] Information: back from the vendor"), "the character to come back");
                Assert.IsTrue(log.Has("[script] Warning: the Shopkeeper doesn't sell Arrow"), string.Join("\n", log.Entries));
                await Task.Delay(1500);
                CollectionAssert.AreEqual(new[] { "going to a vendor", "back from the vendor" }, Printed(log), string.Join("\n", log.Entries));

                await script.DisposeAsync();
                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task Hunt_GoesThroughAPortal_AndRecalls_AndComesBackFromADeath()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server, DatFiles.Physics, TimeSpan.FromMilliseconds(150));
                await EnterAsync(server, client);
                await SetHealthAsync(server, client, 90);
                await PutAVendorAsync(server, client);

                var portal = TestWorld.Describe(Portal, "Holtburg Portal", TestWorld.OnTheLand - Vector3.UnitX * 2, ObjectDescriptionFlag.Stuck | ObjectDescriptionFlag.Portal, instance: 1);
                await server.SendAsync(RecordingSender.Write(portal with { Weenie = portal.Weenie with { Type = ItemType.Portal, Usable = Usable.Remote } }), GameMessageGroup.SmartboxQueue);
                await WorldScript.WaitForAsync(() => client.Objects.Contains(Portal), "the portal");

                var source = ReadScriptWithATrip("{ { name = 'Arrow', keep = 100 } }")
                    .Replace("{ '42.08N, 33.64E' }", "{ { portal = 'Holtburg*' } }")
                    .Replace("local LOG_OUT_ON_DEATH = true", "local LOG_OUT_ON_DEATH = false")
                    .Replace("local WAY_FROM_LIFESTONE = nil", "local WAY_FROM_LIFESTONE = {}");

                // It can't go back through a portal by itself, and says so before it sets off.
                // Start isn't for it: it goes on reading the client's messages, and the next script wouldn't get them all.
                var path = Path.Combine(directory, "no-way-back.lua");
                File.WriteAllText(path, source);
                var refused = new Script(client, path);
                refused.Start();
                await refused.Completion.WaitAsync(timeout);
                Assert.AreEqual(ScriptStatus.Failed, refused.Status);
                StringAssert.Contains(refused.Error, "WAY_BACK has to say how to come back");

                var log = new NamedLog();
                var script = Start(client, log, source.Replace("local WAY_BACK = nil", "local WAY_BACK = { { recall = 'lifestone' } }"));

                Assert.AreEqual("80000070", await ReceiveAsync(server, GameActionType.Use));
                await TeleportAsync(server, 1, 8);
                await SendEventAsync(server, GameEventType.UseDone, writer => writer.Write(0u));

                Assert.AreEqual("60000070", await ReceiveAsync(server, GameActionType.Use));
                await ShowShopAsync(server);
                await SendEventAsync(server, GameEventType.UseDone, writer => writer.Write(0u));

                // The recall leaves it 6 m from where it was, and it walks the rest.
                await ReceiveAsync(server, GameActionType.TeleToLifestone);
                await TeleportAsync(server, 2, 6);
                await WorldScript.WaitForAsync(() => log.Has("[script] Information: back from the vendor"), "the character to come back");
                Assert.IsTrue(client.Motion.Position.Value.Distance(new WorldPosition(TestWorld.Here, TestWorld.OnTheLand, Quaternion.Identity)) <= 3);

                await SendEventAsync(server, GameEventType.VictimNotification, writer => writer.WriteString16L("Olthoi Soldier's attack stops you cold!"));
                await Task.Delay(300);
                await TeleportAsync(server, 3, 8);
                await WorldScript.WaitForAsync(() => log.Has("[script] Information: back at the hunt"), "the character to come back from its death");
                Assert.IsTrue(client.Motion.Position.Value.Distance(new WorldPosition(TestWorld.Here, TestWorld.OnTheLand, Quaternion.Identity)) <= 3);

                // Its own corpse is there. It takes what is on it, and closes it.
                await server.SendAsync(Around(Corpse, "Corpse of First", 5), GameMessageGroup.SmartboxQueue);
                Assert.AreEqual("50000080", await ReceiveAsync(server, GameActionType.Use));
                await server.SendAsync(TestMessages.ItemCreate(Corpse + 2, "Letter", Corpse), GameMessageGroup.SmartboxQueue);
                await SendEventAsync(server, GameEventType.ViewContents, writer =>
                {
                    writer.Write(Corpse);
                    writer.Write(1);
                    writer.Write(Corpse + 2);
                    writer.Write(0u);
                });
                await SendEventAsync(server, GameEventType.UseDone, writer => writer.Write(0u));
                Assert.AreEqual("5200008001000050" + "00000000", await ReceiveAsync(server, GameActionType.PutItemInContainer));
                await server.SendAsync(TestMessages.ItemPutInContainer(Character, stamp++, Corpse + 2, Character));
                Assert.AreEqual("50000080", await ReceiveAsync(server, GameActionType.Use));
                await SendEventAsync(server, GameEventType.CloseGroundContainer, writer => writer.Write(Corpse));
                await SendEventAsync(server, GameEventType.UseDone, writer => writer.Write(0u));
                await WorldScript.WaitForAsync(() => log.Has("[script] Information: took 1 thing from the corpse"), "the character to get its things back");

                Assert.AreEqual(ScriptStatus.Running, script.Status, script.Error);
                CollectionAssert.AreEqual(new[] { "going to a vendor", "back from the vendor", "going back to the hunt", "back at the hunt", "took 1 thing from the corpse" }, Printed(log), string.Join("\n", log.Entries));

                await script.DisposeAsync();
                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task AScript_SeesKillsVitalsAndEnchantments()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server, DatFiles.Physics);
                await EnterAsync(server, client);
                await SetHealthAsync(server, client, 90);

                const EnchantmentTypeFlags Raises = EnchantmentTypeFlags.Attribute | EnchantmentTypeFlags.Additive | EnchantmentTypeFlags.Beneficial;

                // Strength Self II, which began 100 s ago, and something worn that lowers the health for good.
                await SendEventAsync(server, GameEventType.MagicUpdateEnchantment,
                    writer => TestMessages.WriteEnchantment(writer, 1328, 1, Raises, start: -100, power: 50, category: (ushort)SpellCategory.StrengthRaising));
                await SendEventAsync(server, GameEventType.MagicUpdateEnchantment, writer => TestMessages.WriteEnchantment(writer, 60000, 1,
                    EnchantmentTypeFlags.SecondAtt | EnchantmentTypeFlags.Additive, duration: -1, value: -20, category: 999));
                await WorldScript.WaitForAsync(() => client.Character.GetEnchantments().Length == 2, "the enchantments");
                client.Combat.Select(Olthoi);

                var log = new NamedLog();
                var script = Start(client, log, @"
                    on('kill', function(kill) print(kill.text, kill.creature, kill.creature_id) end)
                    print(character.health(), character.max_health(), character.max_mana())
                    for _, one in ipairs(character.enchantments()) do
                        print(one.name, one.spell, one.power, one.beneficial, one.time_left and math.floor(one.time_left / 10))
                    end
                    print(math.floor(character.time_left('Strength Self I') / 10))
                    print(character.time_left('Endurance Self I'))
                    print(character.time_left('Incantation of Strength Self'))
                    print(character.time_left(60000) == math.huge)
                    print(character.time_left('Strengthen My Tea'))");

                // The first is what the character has selected, and the second something else that its blow swept up.
                await WorldScript.WaitForAsync(() => Printed(log).Length >= 8, "the script to print");
                await SendEventAsync(server, GameEventType.KillerNotification, writer => writer.WriteString16L("You killed Olthoi Soldier!"));
                await SendEventAsync(server, GameEventType.KillerNotification, writer => writer.WriteString16L("You killed Drudge!"));

                await WorldScript.WaitForAsync(() => Printed(log).Length >= 10, "the kills");
                await script.DisposeAsync();

                var printed = Printed(log);
                CollectionAssert.AreEqual(new[]
                {
                    "90\t80\tnil",
                    "nil\t60000\t100\tfalse\tnil",
                    "Strength Self II\t1328\t50\ttrue\t169",
                    "169",
                    "0",
                    "0",
                    "true",
                    "nil\tno spell is called 'Strengthen My Tea'",
                    "You killed Olthoi Soldier!\tOlthoi Soldier\t1879048272",
                    "You killed Drudge!\tnil\tnil",
                }, printed, string.Join("\n", printed));

                await client.DisposeAsync();
            }
        }

        /// <summary>
        /// Enters the world as a character that knows a spell and has what it takes to cast it, a wand, a sword and a healing kit in its pack,
        /// with an olthoi beside it.
        /// </summary>
        private async Task EnterAsync(ScriptedServer server, GameClient client)
        {
            await TestWorld.EnterAsync(server, client);
            await TestWorld.GiveRoomAsync(server, client, place: TestWorld.OnTheLand);
            await WorldScript.WaitForAsync(() => client.Motion.IsOnGround, "the character to stand");

            await SendEventAsync(server, GameEventType.MagicUpdateSpell, writer => writer.Write((uint)StrengthSelf));

            await server.SendAsync(TestMessages.ItemCreate(Kit, "Plain Healing Kit", Character, usable: Usable.SourceContainedTargetRemoteOrSelf, targetType: ItemType.Creature), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(TestMessages.ItemCreate(Wand, "Training Wand", Character, validLocations: EquipMask.Held, type: ItemType.Caster), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(TestMessages.ItemCreate(Sword, "Iron Sword", Character, validLocations: EquipMask.MeleeWeapon, combatUse: CombatUse.Melee), GameMessageGroup.SmartboxQueue);

            // The focus of creature magic, a lead scarab and a prismatic taper.
            var id = 0x80000100u;
            foreach (var classId in new uint[] { 15268, 691, 20631 })
                await server.SendAsync(TestMessages.ItemCreate(id++, $"Class {classId}", Character, classId: classId), GameMessageGroup.SmartboxQueue);

            var sequences = new ObjectSequences(1, 1, 1, 1, 1, 1, 1, 1, 1);
            await server.SendAsync(TestMessages.ObjectCreate(Olthoi, TestWorld.Here, TestWorld.OnTheLand + Vector3.UnitX * 1.5f, Quaternion.Identity, sequences, "Olthoi Soldier", ItemType.Creature,
                ObjectDescriptionFlag.Attackable), GameMessageGroup.SmartboxQueue);

            await WorldScript.WaitForAsync(() => client.Objects.Contains(Olthoi) && client.Character.KnowsSpell(StrengthSelf), "the items, the spell and the creature");
        }

        /// <summary>
        /// Gives the character so much health, of 100: its endurance hasn't been described and counts as 10, half of which adds to what was raised.
        /// </summary>
        private async Task SetHealthAsync(ScriptedServer server, GameClient client, uint health)
        {
            await server.SendAsync(TestMessages.PrivateUpdate((uint)GameMessageOpcode.PrivateUpdateVital, (byte)stamp, (uint)PropertyAttribute2nd.MaxHealth, writer =>
            {
                writer.Write(95u);
                writer.Write(0u);
                writer.Write(0u);
                writer.Write(health);
            }));

            await WorldScript.WaitForAsync(() => client.Character.Health?.Current == health, "the character's health");
        }

        /// <summary>
        /// Teleports the character to so many meters east of where it began, and waits until the client has said that it is there.
        /// </summary>
        private static async Task TeleportAsync(ScriptedServer server, ushort teleport, float distance)
        {
            teleport += 0x100;
            await server.SendAsync(TestMessages.PlayerTeleport(teleport), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(TestMessages.PositionUpdate(Character, TestWorld.Here, TestWorld.OnTheLand + Vector3.UnitX * distance, 100, teleport, teleport), GameMessageGroup.SmartboxQueue);
            await ReceiveAsync(server, GameActionType.LoginComplete);
        }

        private async Task HaveMoneyAsync(ScriptedServer server, GameClient client, int pyreals)
        {
            await server.SendAsync(TestMessages.PrivateUpdate((uint)GameMessageOpcode.PrivateUpdatePropertyInt, (byte)stamp, (uint)PropertyInt.CoinValue, writer => writer.Write(pyreals)));
            await WorldScript.WaitForAsync(() => client.Character.GetInt(PropertyInt.CoinValue) == pyreals, "the character's money");
        }

        /// <summary>
        /// A vendor stands 12 m to the east of the character. The way to it goes by a place 9.6 m to the east.
        /// </summary>
        private static async Task PutAVendorAsync(ScriptedServer server, GameClient client)
        {
            var vendor = TestWorld.Describe(Shopkeeper, "Shopkeeper", TestWorld.OnTheLand + Vector3.UnitX * 12, ObjectDescriptionFlag.Stuck | ObjectDescriptionFlag.Vendor, instance: 1);

            await server.SendAsync(RecordingSender.Write(vendor with { Weenie = vendor.Weenie with { UseRadius = 3, Usable = Usable.Remote } }), GameMessageGroup.SmartboxQueue);
            await WorldScript.WaitForAsync(() => client.Objects.Contains(Shopkeeper), "the vendor");
        }

        private static string ReadScriptWithATrip(string buy)
        {
            return File.ReadAllText(RepoScripts.Find("hunting/hunt.lua"))
                .Replace("local MONSTERS = { \"*\" }", "local MONSTERS = {}")
                .Replace("local VENDOR = nil", "local VENDOR = 'Shop*'")
                .Replace("local WAY_TO_VENDOR = {}", "local WAY_TO_VENDOR = { '42.08N, 33.64E' }")
                .Replace("local BUY = {}", "local BUY = " + buy);
        }

        /// <summary>
        /// The vendor shows what it has: healing kits at 600 each. It pays half of what a gem is worth.
        /// </summary>
        private Task ShowShopAsync(ScriptedServer server)
        {
            var profile = new VendorProfile(ItemType.Gem, 0, 100000, DealsMagic: true, BuyPrice: 0.5f, SellPrice: 1.5f, 0, 0, string.Empty);
            var kit = new WeenieDescription { Name = "Plain Healing Kit", ClassId = 1, IconId = 0x06000001, Type = ItemType.Misc, Value = 400 };

            return server.SendAsync(RecordingSender.WriteEvent(Character, stamp++, new GameEventApproachVendor(Shopkeeper, profile, new[] { new ItemProfile(-1, StockedKit, kit) })));
        }

        private static Task PutInCorpseAsync(ScriptedServer server, uint id, string name, ItemType type, MaterialType material, float workmanship)
        {
            return server.SendAsync(RecordingSender.Write(new GameMessageObjectCreate
            {
                ObjectId = id,
                Physics = new PhysicsDescription { Sequences = new ObjectSequences(1, 1, 1, 1, 1, 1, 1, 1, 1) },
                Weenie = new WeenieDescription { Name = name, ClassId = id & 0xFFFF, Type = type, ContainerId = Corpse, Material = material, Workmanship = workmanship },
            }), GameMessageGroup.SmartboxQueue);
        }

        private static byte[] Around(uint id, string name, float distance)
        {
            var corpse = TestWorld.Describe(id, name, TestWorld.OnTheLand + Vector3.UnitX * distance, ObjectDescriptionFlag.Stuck | ObjectDescriptionFlag.Openable | ObjectDescriptionFlag.Corpse, instance: 1);

            return RecordingSender.Write(corpse with
            {
                Weenie = corpse.Weenie with { Type = ItemType.Container, ItemsCapacity = 120, UseRadius = 2, Usable = Usable.Remote },
            });
        }

        private static async Task<string> ReceiveAsync(ScriptedServer server, GameActionType action)
        {
            return TestWorld.Arguments(await server.ReceiveActionAsync(action).WaitAsync(timeout));
        }

        /// <summary>
        /// Sends one of the character's events, the next in order.
        /// </summary>
        private Task SendEventAsync(ScriptedServer server, GameEventType type, Action<BinaryWriter> write)
        {
            return server.SendAsync(TestMessages.CharacterEvent(Character, stamp++, type, write));
        }

        /// <summary>
        /// The server has the character take up a motion, with its bow in hand.
        /// </summary>
        private static Task MoveAsync(ScriptedServer server, ushort sequence, ushort forwardCommand)
        {
            return server.SendAsync(TestMessages.Motion(Character, 100, sequence, sequence, 0x3F, forwardCommand), GameMessageGroup.SmartboxQueue);
        }

        /// <summary>
        /// Starts a script, and gives it the server's messages as whoever runs a script does.
        /// </summary>
        private Script Start(GameClient client, NamedLog log, string source)
        {
            var path = Path.Combine(directory, "hunt.lua");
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

        /// <summary>
        /// What a script printed, without what the engine logs when it starts and ends.
        /// </summary>
        private static string[] Printed(NamedLog log)
        {
            return log.Entries.Where(entry => entry.StartsWith("[script] Information: ") && !entry.Contains(": Script ")).Select(entry => entry.Replace("[script] Information: ", string.Empty)).ToArray();
        }
    }
}
