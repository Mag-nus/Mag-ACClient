using System;
using System.IO;
using System.Numerics;
using System.Text;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Client.Messages;
using ACE.Networking.Common;
using ACE.Networking.Common.GameEvent;
using ACE.Networking.Common.GameMessages;

namespace ACE.Networking.Tests
{
    /// <summary>
    /// The readers of the world-entry messages, on messages built here.
    /// They cover what the retail captures don't: rarely used layouts, messages that are cut short, and counts no message could hold.
    /// The packed IDs and strings are written by ACE's own <see cref="Extensions"/>.
    /// </summary>
    [TestClass]
    public class WorldMessageTests
    {
        private const uint Player = 0x50000001;
        private const uint Sword = 0x80000123;

        [TestMethod]
        public void ObjectCreate_ReadsEveryPart()
        {
            var message = BuildObjectCreate();

            Assert.IsTrue(ObjectCreate.TryParse(message, out var created, out var length));
            Assert.AreEqual(message.Length, length);
            Assert.AreEqual(Sword, created.ObjectId);

            var appearance = created.Appearance;
            Assert.AreEqual(0x0400007Eu, appearance.PaletteId);
            Assert.AreEqual(new SubPaletteChange(0x04001234, 24, 64), appearance.SubPalettes[0]);
            Assert.AreEqual(new SubPaletteChange(0x04012345, 0, 2048), appearance.SubPalettes[1], "A length of 0 is the whole palette.");
            Assert.AreEqual(new TextureChange(3, 0x05000010, 0x05023456), appearance.TextureChanges[0]);
            Assert.AreEqual(new AnimPartChange(9, 0x01000ABC), appearance.AnimPartChanges[0]);

            var physics = created.Physics;
            Assert.AreEqual(PhysicsState.Gravity | PhysicsState.ReportCollisions, physics.State);
            CollectionAssert.AreEqual(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 }, physics.Movement.ToArray());
            Assert.IsTrue(physics.IsMovementAutonomous);
            Assert.AreEqual(new WorldPosition(0xA9B40019, new Vector3(84.5f, 7.25f, 94.005f), new Quaternion(0, 0, 0.6f, 0.8f)), physics.Position);
            Assert.AreEqual(0x09000001u, physics.MotionTableId);
            Assert.AreEqual(0x20000002u, physics.SoundTableId);
            Assert.AreEqual(0x34000003u, physics.PhysicsScriptTableId);
            Assert.AreEqual(0x02000004u, physics.SetupId);
            Assert.AreEqual(Player, physics.ParentId);
            Assert.AreEqual(ParentLocation.RightHand, physics.ParentLocation);
            Assert.AreEqual(new ChildObject(0x80000200, ParentLocation.Shield), physics.Children[0]);
            Assert.AreEqual(1.5f, physics.Scale);
            Assert.AreEqual(0.25f, physics.Translucency);
            Assert.AreEqual(new Vector3(1, 2, 3), physics.Velocity);
            Assert.AreEqual(new Vector3(0, 0, 0.5f), physics.AngularVelocity);
            Assert.AreEqual(new ObjectSequences(1, 2, 3, 4, 5, 6, 7, 8, 9), physics.Sequences);

            // What wasn't sent has the retail client's defaults.
            Assert.AreEqual(0.95f, physics.Friction);
            Assert.AreEqual(0.05f, physics.Elasticity);
            Assert.AreEqual(Vector3.Zero, physics.Acceleration);

            var weenie = created.Weenie;
            Assert.AreEqual("Sword", weenie.Name);
            Assert.AreEqual("Swords", weenie.PluralName);
            Assert.AreEqual(0x12345u, weenie.ClassId);
            Assert.AreEqual(0x06001F2Eu, weenie.IconId);
            Assert.AreEqual(ItemType.MeleeWeapon, weenie.Type);
            Assert.AreEqual((byte)24, weenie.ItemsCapacity);
            Assert.AreEqual(AmmoType.Arrow, weenie.AmmoType);
            Assert.AreEqual(1500u, weenie.Value);
            Assert.AreEqual(CombatUse.Melee, weenie.CombatUse);
            Assert.AreEqual((ushort)7, weenie.StackSize);
            Assert.AreEqual(Player, weenie.WielderId);
            Assert.AreEqual(EquipMask.MeleeWeapon, weenie.CurrentLocation);
            Assert.AreEqual(RadarColor.Blue, weenie.RadarColor);
            Assert.AreEqual((ushort)450, weenie.Burden);
            Assert.AreEqual(0x06003355u, weenie.IconOverlayId);
            Assert.AreEqual(0x06003356u, weenie.IconUnderlayId);
            Assert.AreEqual(MaterialType.Steel, weenie.Material);
            Assert.AreEqual(0x8000002Cu, weenie.CooldownId);
            Assert.AreEqual(30.0, weenie.CooldownDuration);

            var house = weenie.HouseRestrictions;
            Assert.AreEqual(1u, house.Flags);
            Assert.AreEqual(0x50000009u, house.MonarchId);
            Assert.AreEqual(1u, house.Guests[0x50000005]);

            Assert.AreEqual(0u, weenie.ContainerId);
            Assert.AreEqual(0.0f, weenie.Workmanship);
        }

        [TestMethod]
        public void ObjectCreate_WithNoMovementData_HasNoAutonomousFlag()
        {
            // retail: PhysicsDesc::UnPack reads the flag only after a movement that isn't empty.
            var message = TestMessages.Build(GameMessageOpcode.ObjectCreate, writer =>
            {
                writer.Write(Sword);
                writer.Write(new byte[] { 0x11, 0, 0, 0 });

                writer.Write((uint)(PhysicsDescriptionFlag.Movement | PhysicsDescriptionFlag.CSetup));
                writer.Write(0u);
                writer.Write(0u);
                writer.Write(0x02000004u);
                writer.Write(new byte[18]);
                writer.Align();

                writer.Write(0u);
                writer.WriteString16L("Rock");
                writer.WritePackedDword(1);
                writer.WritePackedDwordOfKnownType(0x06000001, 0x06000000);
                writer.Write((uint)ItemType.Misc);
                writer.Write(0u);
                writer.Align();
            });

            Assert.IsTrue(ObjectCreate.TryParse(message, out var created, out var length));
            Assert.AreEqual(message.Length, length);
            Assert.IsTrue(created.Physics.Movement.IsEmpty);
            Assert.AreEqual(0x02000004u, created.Physics.SetupId);
            Assert.AreEqual("Rock", created.Weenie.Name);
        }

        [TestMethod]
        public void ObjectCreate_WithAnotherAppearanceVersion_IsRefused()
        {
            var message = BuildObjectCreate();
            message[8] = 0x12;

            Assert.IsFalse(ObjectCreate.TryParse(message, out var created));
            Assert.IsNull(created);
        }

        [TestMethod]
        public void PositionUpdate_LeavesOutThePartsThatAreZero()
        {
            var message = TestMessages.Build(GameMessageOpcode.UpdatePosition, writer =>
            {
                writer.Write(Sword);
                writer.Write((uint)(UpdatePositionFlag.ZeroQx | UpdatePositionFlag.ZeroQy | UpdatePositionFlag.Contact | UpdatePositionFlag.Velocity));
                writer.Write(0xA9B40019u);
                writer.Write(84.5f);
                writer.Write(7.25f);
                writer.Write(94.005f);
                writer.Write(0.8f);
                writer.Write(0.6f);
                writer.Write(1.0f);
                writer.Write(2.0f);
                writer.Write(3.0f);
                writer.Write((ushort)10);
                writer.Write((ushort)20);
                writer.Write((ushort)30);
                writer.Write((ushort)40);
            });

            Assert.IsTrue(PositionUpdate.TryParse(message, out var update, out var length));
            Assert.AreEqual(message.Length, length);
            Assert.AreEqual(Sword, update.ObjectId);
            Assert.AreEqual(new WorldPosition(0xA9B40019, new Vector3(84.5f, 7.25f, 94.005f), new Quaternion(0, 0, 0.6f, 0.8f)), update.Position);
            Assert.AreEqual(new Vector3(1, 2, 3), update.Velocity);
            Assert.IsTrue(update.IsGrounded);
            Assert.AreEqual(0u, update.PlacementId);
            Assert.AreEqual((ushort)10, update.InstanceSequence);
            Assert.AreEqual((ushort)20, update.PositionSequence);
            Assert.AreEqual((ushort)30, update.TeleportSequence);
            Assert.AreEqual((ushort)40, update.ForcePositionSequence);
        }

        [TestMethod]
        public void PlayerCreate_And_ObjectDelete_Read()
        {
            var create = TestMessages.Build(GameMessageOpcode.PlayerCreate, writer => writer.Write(Player));
            Assert.IsTrue(PlayerCreate.TryParse(create, out var player));
            Assert.AreEqual(Player, player.ObjectId);

            var delete = TestMessages.Build(GameMessageOpcode.ObjectDelete, writer =>
            {
                writer.Write(Sword);
                writer.Write((ushort)12);
                writer.Align();
            });

            Assert.IsTrue(ObjectDelete.TryParse(delete, out var deleted));
            Assert.AreEqual(new ObjectDelete(Sword, 12), deleted);

            // One message isn't taken for another.
            Assert.IsFalse(PlayerCreate.TryParse(delete, out _));
            Assert.IsFalse(ObjectDelete.TryParse(create, out _));
        }

        [TestMethod]
        public void Distance_CrossesLandblocks()
        {
            var a = new WorldPosition(0xA9B40019, new Vector3(10, 20, 5), Quaternion.Identity);
            var b = new WorldPosition(0xA9B4001A, new Vector3(13, 24, 5), Quaternion.Identity);
            Assert.AreEqual(5.0f, a.DistanceTo(b), 0.001f);
            Assert.IsTrue(a.IsInWorld);
            Assert.IsFalse(new WorldPosition(0, Vector3.Zero, Quaternion.Identity).IsInWorld);

            // One landblock east and one north: 192 metres each way.
            var c = new WorldPosition(0xAAB50001, new Vector3(10, 20, 5), Quaternion.Identity);
            Assert.AreEqual(192.0f * MathF.Sqrt(2), a.DistanceTo(c), 0.01f);
            Assert.AreEqual(a.DistanceTo(c), c.DistanceTo(a), 0.001f);
        }

        [TestMethod]
        public void SequenceNumbers_WrapAround()
        {
            Assert.IsTrue(ObjectSequences.IsNewer(7, 8));
            Assert.IsFalse(ObjectSequences.IsNewer(7, 7));
            Assert.IsFalse(ObjectSequences.IsNewer(8, 7));

            // The number after 0xFFFF is 0, and half the range back is older, not newer.
            Assert.IsTrue(ObjectSequences.IsNewer(0xFFFF, 0));
            Assert.IsFalse(ObjectSequences.IsNewer(0, 0xFFFF));
            Assert.IsTrue(ObjectSequences.IsNewer(0xFFFE, 2));
            Assert.IsFalse(ObjectSequences.IsNewer(2, 0x9000));
        }

        [TestMethod]
        public void ContainerContents_Read()
        {
            var message = TestMessages.Build(GameMessageOpcode.GameEvent, writer =>
            {
                writer.Write(Player);
                writer.Write(5u);
                writer.Write((uint)GameEventType.ViewContents);
                writer.Write(0x80000300u);
                writer.Write(2u);
                writer.Write(Sword);
                writer.Write((uint)ContainerType.NonContainer);
                writer.Write(0x80000301u);
                writer.Write((uint)ContainerType.Foci);
            });

            Assert.IsTrue(ContainerContents.TryParse(message, out var contents, out var length));
            Assert.AreEqual(message.Length, length);
            Assert.AreEqual(0x80000300u, contents.ContainerId);
            Assert.AreEqual(new InventoryEntry(Sword, ContainerType.NonContainer), contents.Items[0]);
            Assert.AreEqual(new InventoryEntry(0x80000301, ContainerType.Foci), contents.Items[1]);

            // Another event, or a list cut short, is refused.
            Assert.IsFalse(ContainerContents.TryParse(TestMessages.GameEvent(Player, 5), out _));
            Assert.IsFalse(ContainerContents.TryParse(message.AsSpan(0, message.Length - 1), out _));
        }

        [TestMethod]
        public void PlayerDescription_ReadsEveryPart()
        {
            var message = BuildPlayerDescription(CharacterOptionDataFlag.SpellLists8, placementCount: 2);

            Assert.IsTrue(PlayerDescription.TryParse(message, out var description, out var length));
            Assert.AreEqual(message.Length, length);

            Assert.AreEqual(Player, description.ObjectId);
            Assert.AreEqual(WeenieType.Creature, description.WeenieType);
            Assert.AreEqual(126, description.Ints[PropertyInt.Level]);
            Assert.AreEqual(191226310247L, description.Int64s[PropertyInt64.TotalExperience]);
            Assert.IsTrue(description.Bools[PropertyBool.IsAdmin]);
            Assert.AreEqual(1.5, description.Floats[PropertyFloat.GlobalXpMod]);
            Assert.AreEqual("Tester", description.Strings[PropertyString.Name]);
            Assert.AreEqual(0x09000001u, description.DataIds[PropertyDataId.MotionTable]);
            Assert.AreEqual(0x50000002u, description.InstanceIds[PropertyInstanceId.Monarch]);
            Assert.AreEqual(new WorldPosition(0xA9B40019, new Vector3(1, 2, 3), new Quaternion(0, 0, 0, 1)), description.Positions[PositionType.Sanctuary]);

            // Only the attributes the server marks as sent are there.
            Assert.IsTrue(description.HasHealth);
            Assert.AreEqual(new AttributeState(10, 100, 5000), description.Strength.Value);
            Assert.IsFalse(description.Endurance.HasValue);
            Assert.AreEqual(new VitalState(20, 0, 9000, 150), description.Health.Value);
            Assert.IsFalse(description.Mana.HasValue);

            Assert.AreEqual(new SkillState(77, SkillAdvancementClass.Specialized, 123456, 10, 0, 4.5), description.Skills[Skill.MeleeDefense]);

            // One spell in the current layout and one in the older, longer one.
            Assert.AreEqual(0.0f, description.Spells[1]);
            Assert.AreEqual(0.5f, description.Spells[2]);

            var enchantments = description.Enchantments;
            Assert.AreEqual(1, enchantments.Multiplicative.Count);
            Assert.AreEqual(0, enchantments.Additive.Count);
            Assert.AreEqual(1, enchantments.Cooldowns.Count);
            Assert.AreEqual((ushort)2053, enchantments.Multiplicative[0].SpellId);
            Assert.AreEqual((ushort)3, enchantments.Multiplicative[0].Layer);
            Assert.AreEqual(-12.5, enchantments.Multiplicative[0].StartTime);
            Assert.AreEqual(1800.0, enchantments.Multiplicative[0].Duration);
            Assert.AreEqual(1.2f, enchantments.Multiplicative[0].StatModValue);
            Assert.AreEqual((EquipmentSet)14, enchantments.Multiplicative[0].SpellSet);
            Assert.AreEqual((EquipmentSet)0, enchantments.Cooldowns[0].SpellSet);
            Assert.AreEqual((ushort)666, enchantments.Vitae.SpellId);

            var options = description.Options;
            Assert.AreEqual((CharacterOptions1)0x50C4A54A, options.Options1);
            Assert.AreEqual((CharacterOptions2)0x00948700, options.Options2);
            Assert.AreEqual(new Shortcut(4, Sword, 0), options.Shortcuts[0]);
            Assert.AreEqual(8, options.SpellBars.Count);
            CollectionAssert.AreEqual(new uint[] { 100, 101, 102 }, (uint[])options.SpellBars[0]);
            CollectionAssert.AreEqual(new uint[] { 107 }, (uint[])options.SpellBars[7]);
            Assert.AreEqual(25, options.DesiredComponents[0x2A8]);
            Assert.AreEqual(0x1234u, options.SpellbookFilters);
            Assert.AreEqual("%H:%M", options.TimestampFormat, "The format among the extra settings replaces the one sent on its own.");

            // The options end where the padding begins.
            var gameplayOptions = options.GameplayOptions.ToArray();
            CollectionAssert.AreEqual(BuildGameplayOptions(2), gameplayOptions);
            Assert.AreNotEqual(0, gameplayOptions.Length % 4, "The test is meant to need padding.");

            Assert.AreEqual(new InventoryEntry(Sword, ContainerType.NonContainer), description.Inventory[0]);
            Assert.AreEqual(new InventoryEntry(0x80000300, ContainerType.Container), description.Inventory[1]);
            Assert.AreEqual(new EquippedEntry(0x80000400, EquipMask.ChestArmor, CoverageMask.OuterwearChest), description.Equipped[0]);
        }

        [TestMethod]
        [DataRow((CharacterOptionDataFlag)0, 1)]
        [DataRow(CharacterOptionDataFlag.MultiSpellList, 5)]
        [DataRow(CharacterOptionDataFlag.ExtendedMultiSpellLists, 7)]
        [DataRow(CharacterOptionDataFlag.SpellLists8, 8)]
        public void PlayerDescription_ReadsAsManySpellBarsAsTheFlagsSay(CharacterOptionDataFlag flag, int bars)
        {
            var message = BuildPlayerDescription(flag, placementCount: 0);

            Assert.IsTrue(PlayerDescription.TryParse(message, out var description, out var length));
            Assert.AreEqual(message.Length, length);
            Assert.AreEqual(bars, description.Options.SpellBars.Count);
            Assert.AreEqual(2, description.Inventory.Count);
        }

        [TestMethod]
        public void PlayerDescription_WithManyWindowPlacements_ReadsTheLongerCount()
        {
            // 200 placements take a count of two bytes in the table that holds them.
            var message = BuildPlayerDescription(CharacterOptionDataFlag.SpellLists8, placementCount: 200);

            Assert.IsTrue(PlayerDescription.TryParse(message, out var description, out var length));
            Assert.AreEqual(message.Length, length);
            CollectionAssert.AreEqual(BuildGameplayOptions(200), description.Options.GameplayOptions.ToArray());
            Assert.AreEqual(1, description.Equipped.Count);
        }

        [TestMethod]
        public void PlayerDescription_WithAnOptionThisReaderDoesntKnow_IsRefused()
        {
            var message = BuildPlayerDescription(CharacterOptionDataFlag.SpellLists8, placementCount: 2);

            // The first property in the gameplay options, by its name, which follows the key.
            var options = BuildGameplayOptions(2);
            var start = message.AsSpan().IndexOf(options);
            Assert.IsTrue(start > 0);
            message[start + 4 + 2 + 4] = 0x55;

            Assert.IsFalse(PlayerDescription.TryParse(message, out var description));
            Assert.IsNull(description);
        }

        [TestMethod]
        public void PlayerDescription_WithAPartPlayersDontHave_IsRefused()
        {
            var message = BuildPlayerDescription(CharacterOptionDataFlag.SpellLists8, placementCount: 0, extraPart: 0x04);
            Assert.IsFalse(PlayerDescription.TryParse(message, out _));
        }

        [TestMethod]
        public void MessagesCutShort_AreRefused()
        {
            var create = BuildObjectCreate();
            var description = BuildPlayerDescription(CharacterOptionDataFlag.SpellLists8, placementCount: 2);

            // The last 3 bytes of an object create can be padding, which a message may end without.
            for (var length = 0; length < create.Length - 3; length++)
                Assert.IsFalse(ObjectCreate.TryParse(create.AsSpan(0, length), out _), $"An object create cut to {length} bytes was accepted.");

            for (var length = 0; length < description.Length; length++)
                Assert.IsFalse(PlayerDescription.TryParse(description.AsSpan(0, length), out _), $"A description cut to {length} bytes was accepted.");
        }

        [TestMethod]
        public void DamagedMessages_AreReadOrRefused_WithoutFailing()
        {
            var create = BuildObjectCreate();
            var description = BuildPlayerDescription(CharacterOptionDataFlag.SpellLists8, placementCount: 2);
            var random = new Random(20261201);

            // Any byte can be wrong, counts and lengths among them, and no read may throw or run away.
            for (var i = 0; i < 20000; i++)
            {
                var message = (byte[])(i % 2 == 0 ? create : description).Clone();
                var changes = random.Next(1, 4);
                for (var j = 0; j < changes; j++)
                    message[random.Next(4, message.Length)] = (byte)random.Next(256);

                if (i % 2 == 0)
                    ObjectCreate.TryParse(message, out _);
                else
                    PlayerDescription.TryParse(message, out _);
            }
        }

        [TestMethod]
        public void ACountNoMessageCouldHold_IsRefused()
        {
            // An inventory of four billion entries, in a message that ends there.
            var description = BuildPlayerDescription(CharacterOptionDataFlag.SpellLists8, placementCount: 0);
            var message = description.AsSpan(0, description.Length - (4 + 16 + 4 + 12)).ToArray();
            Array.Resize(ref message, message.Length + 4);
            BitConverter.TryWriteBytes(message.AsSpan(message.Length - 4), 0xFFFFFFFFu);

            Assert.IsFalse(PlayerDescription.TryParse(message, out _));
        }

        [TestMethod]
        public void Reader_ReadsThePackedFormats()
        {
            var bytes = Build(writer =>
            {
                // A string with a 32-bit length, as retail writes one of 65,535 characters or more.
                writer.Write((ushort)0xFFFF);
                writer.Write(5);
                writer.Write(Encoding.ASCII.GetBytes("Hello"));
                writer.Write(new byte[1]);

                // A string that was packed with its terminator.
                writer.Write((ushort)3);
                writer.Write(new byte[] { (byte)'H', (byte)'i', 0 });
                writer.Write(new byte[3]);

                // Counts of 1, 2 and 4 bytes.
                writer.Write((byte)0x7F);
                writer.Write(new byte[] { 0x81, 0x02 });
                writer.Write(new byte[] { 0xC0, 0x01, 0x03, 0x02 });
            });

            var reader = new MessageReader(bytes);
            Assert.AreEqual("Hello", reader.ReadString16());
            Assert.AreEqual("Hi", reader.ReadString16());
            Assert.AreEqual(20, reader.Position);
            Assert.AreEqual(0x7Fu, reader.ReadCompressedUInt32());
            Assert.AreEqual(0x102u, reader.ReadCompressedUInt32());
            Assert.AreEqual(0x10203u, reader.ReadCompressedUInt32());
            Assert.IsFalse(reader.Failed);

            // Past the end, every read gives zero and the reader stays failed.
            Assert.AreEqual(0u, reader.ReadUInt32());
            Assert.IsTrue(reader.Failed);
            Assert.IsNull(reader.ReadString16());
        }

        private static byte[] BuildObjectCreate()
        {
            return TestMessages.Build(GameMessageOpcode.ObjectCreate, writer =>
            {
                writer.Write(Sword);

                // Appearance: IDs in both their short and long forms.
                writer.Write(new byte[] { 0x11, 2, 1, 1 });
                writer.WritePackedDwordOfKnownType(0x0400007E, 0x04000000);
                writer.WritePackedDwordOfKnownType(0x04001234, 0x04000000);
                writer.Write(new byte[] { 3, 8 });
                writer.WritePackedDwordOfKnownType(0x04012345, 0x04000000);
                writer.Write(new byte[] { 0, 0 });
                writer.Write((byte)3);
                writer.WritePackedDwordOfKnownType(0x05000010, 0x05000000);
                writer.WritePackedDwordOfKnownType(0x05023456, 0x05000000);
                writer.Write((byte)9);
                writer.WritePackedDwordOfKnownType(0x01000ABC, 0x01000000);
                writer.Align();

                var flags = PhysicsDescriptionFlag.Movement | PhysicsDescriptionFlag.Position | PhysicsDescriptionFlag.MTable | PhysicsDescriptionFlag.STable |
                    PhysicsDescriptionFlag.PeTable | PhysicsDescriptionFlag.CSetup | PhysicsDescriptionFlag.Parent | PhysicsDescriptionFlag.Children |
                    PhysicsDescriptionFlag.ObjScale | PhysicsDescriptionFlag.Translucency | PhysicsDescriptionFlag.Velocity | PhysicsDescriptionFlag.Omega;

                writer.Write((uint)flags);
                writer.Write((uint)(PhysicsState.Gravity | PhysicsState.ReportCollisions));
                writer.Write(8u);
                writer.Write(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 });
                writer.Write(1u);
                WritePosition(writer, 0xA9B40019, new Vector3(84.5f, 7.25f, 94.005f), 0.8f, 0, 0, 0.6f);
                writer.Write(0x09000001u);
                writer.Write(0x20000002u);
                writer.Write(0x34000003u);
                writer.Write(0x02000004u);
                writer.Write(Player);
                writer.Write((uint)ParentLocation.RightHand);
                writer.Write(1u);
                writer.Write(0x80000200u);
                writer.Write((uint)ParentLocation.Shield);
                writer.Write(1.5f);
                writer.Write(0.25f);
                writer.Write(1.0f);
                writer.Write(2.0f);
                writer.Write(3.0f);
                writer.Write(0.0f);
                writer.Write(0.0f);
                writer.Write(0.5f);
                for (ushort i = 1; i <= 9; i++)
                    writer.Write(i);
                writer.Align();

                var header = WeenieHeaderFlag.PluralName | WeenieHeaderFlag.ItemsCapacity | WeenieHeaderFlag.AmmoType | WeenieHeaderFlag.Value | WeenieHeaderFlag.CombatUse |
                    WeenieHeaderFlag.StackSize | WeenieHeaderFlag.Wielder | WeenieHeaderFlag.CurrentlyWieldedLocation | WeenieHeaderFlag.RadarBlipColor | WeenieHeaderFlag.Burden |
                    WeenieHeaderFlag.HouseRestrictions | WeenieHeaderFlag.IconOverlay | WeenieHeaderFlag.MaterialType;

                writer.Write((uint)header);
                writer.WriteString16L("Sword");
                writer.WritePackedDword(0x12345);
                writer.WritePackedDwordOfKnownType(0x06001F2E, 0x06000000);
                writer.Write((uint)ItemType.MeleeWeapon);
                writer.Write((uint)ObjectDescriptionFlag.IncludesSecondHeader);
                writer.Align();
                writer.Write((uint)(WeenieHeaderFlag2.IconUnderlay | WeenieHeaderFlag2.Cooldown | WeenieHeaderFlag2.CooldownDuration));
                writer.WriteString16L("Swords");
                writer.Write((byte)24);
                writer.Write((ushort)AmmoType.Arrow);
                writer.Write(1500u);
                writer.Write((byte)CombatUse.Melee);
                writer.Write((ushort)7);
                writer.Write(Player);
                writer.Write((uint)EquipMask.MeleeWeapon);
                writer.Write((byte)RadarColor.Blue);
                writer.Write((ushort)450);

                // House restrictions: open, a monarch and one guest.
                writer.Write(0x10000002u);
                writer.Write(1u);
                writer.Write(0x50000009u);
                writer.Write((ushort)1);
                writer.Write((ushort)768);
                writer.Write(0x50000005u);
                writer.Write(1u);

                writer.WritePackedDwordOfKnownType(0x06003355, 0x06000000);
                writer.WritePackedDwordOfKnownType(0x06003356, 0x06000000);
                writer.Write((uint)MaterialType.Steel);
                writer.Write(0x8000002Cu);
                writer.Write(30.0);
                writer.Align();
            });
        }

        /// <param name="spellBars">The flag that says how many spell bars follow the first.</param>
        /// <param name="placementCount">How many window placements the gameplay options hold, or 0 to leave the options out.</param>
        /// <param name="extraPart">A part of a creature's description to claim besides the ones a player has.</param>
        private static byte[] BuildPlayerDescription(CharacterOptionDataFlag spellBars, int placementCount, uint extraPart = 0)
        {
            return TestMessages.Build(GameMessageOpcode.GameEvent, writer =>
            {
                writer.Write(Player);
                writer.Write(1u);
                writer.Write((uint)GameEventType.PlayerDescription);

                // Every table of properties, with one entry each.
                writer.Write(0xFFu);
                writer.Write((uint)WeenieType.Creature);
                WriteTableHeader(writer, 1);
                writer.Write((uint)PropertyInt.Level);
                writer.Write(126);
                WriteTableHeader(writer, 1);
                writer.Write((uint)PropertyInt64.TotalExperience);
                writer.Write(191226310247L);
                WriteTableHeader(writer, 1);
                writer.Write((uint)PropertyBool.IsAdmin);
                writer.Write(1u);
                WriteTableHeader(writer, 1);
                writer.Write((uint)PropertyFloat.GlobalXpMod);
                writer.Write(1.5);
                WriteTableHeader(writer, 1);
                writer.Write((uint)PropertyString.Name);
                writer.WriteString16L("Tester");
                WriteTableHeader(writer, 1);
                writer.Write((uint)PropertyDataId.MotionTable);
                writer.Write(0x09000001u);
                WriteTableHeader(writer, 1);
                writer.Write((uint)PropertyInstanceId.Monarch);
                writer.Write(0x50000002u);
                WriteTableHeader(writer, 1);
                writer.Write((uint)PositionType.Sanctuary);
                WritePosition(writer, 0xA9B40019, new Vector3(1, 2, 3), 1, 0, 0, 0);

                // Attributes, skills, spells and enchantments.
                writer.Write(0x303u | extraPart);
                writer.Write(1u);

                writer.Write((uint)(AttributeCache.Strength | AttributeCache.Health));
                writer.Write(10u);
                writer.Write(100u);
                writer.Write(5000u);
                writer.Write(20u);
                writer.Write(0u);
                writer.Write(9000u);
                writer.Write(150u);

                WriteTableHeader(writer, 1);
                writer.Write((uint)Skill.MeleeDefense);
                writer.Write((ushort)77);
                writer.Write((ushort)1);
                writer.Write((uint)SkillAdvancementClass.Specialized);
                writer.Write(123456u);
                writer.Write(10u);
                writer.Write(0u);
                writer.Write(4.5);

                WriteTableHeader(writer, 2);
                writer.Write(1u);
                writer.Write(2.0f);
                writer.Write(2u);
                writer.Write(1.0f);
                writer.Write(0u);
                writer.Write(0.5f);

                writer.Write((uint)(EnchantmentMask.Multiplicative | EnchantmentMask.Cooldown | EnchantmentMask.Vitae));
                writer.Write(1u);
                WriteEnchantment(writer, 2053, 3, 1.2f, spellSet: 14);
                writer.Write(1u);
                WriteEnchantment(writer, 0x8001, 1, 0, spellSet: null);
                WriteEnchantment(writer, 666, 0, 0.95f, spellSet: null);

                // Options.
                var flags = spellBars | CharacterOptionDataFlag.Shortcut | CharacterOptionDataFlag.DesiredComps | CharacterOptionDataFlag.SpellbookFilters |
                    CharacterOptionDataFlag.TimestampFormat | CharacterOptionDataFlag.GenericQualitiesData;

                if (placementCount > 0)
                    flags |= CharacterOptionDataFlag.GameplayOptions;

                var bars = 1;
                if (spellBars == CharacterOptionDataFlag.MultiSpellList)
                    bars = 5;
                else if (spellBars == CharacterOptionDataFlag.ExtendedMultiSpellLists)
                    bars = 7;
                else if (spellBars == CharacterOptionDataFlag.SpellLists8)
                    bars = 8;

                writer.Write((uint)flags);
                writer.Write(0x50C4A54Au);
                writer.Write(1u);
                writer.Write(4u);
                writer.Write(Sword);
                writer.Write(0u);

                for (var bar = 0; bar < bars; bar++)
                {
                    var spells = bar == 0 ? 3 : 1;
                    writer.Write(spells);
                    for (var spell = 0; spell < spells; spell++)
                        writer.Write((uint)(100 + bar + spell));
                }

                WriteTableHeader(writer, 1);
                writer.Write(0x2A8u);
                writer.Write(25);
                writer.Write(0x1234u);
                writer.WriteString16L("%I:%M");

                // The extra settings, with every table: the last holds the timestamp format the retail client goes by.
                writer.Write(0xFu);
                WriteTableHeader(writer, 1);
                writer.Write(7u);
                writer.Write(8);
                WriteTableHeader(writer, 1);
                writer.Write(7u);
                writer.Write(1);
                WriteTableHeader(writer, 1);
                writer.Write(7u);
                writer.Write(2.5);
                WriteTableHeader(writer, 2);
                writer.Write(9u);
                writer.WriteString16L("other");
                writer.Write(1u);
                writer.WriteString16L("%H:%M");

                if (placementCount > 0)
                    writer.Write(BuildGameplayOptions(placementCount));

                writer.Align();

                writer.Write(2u);
                writer.Write(Sword);
                writer.Write((uint)ContainerType.NonContainer);
                writer.Write(0x80000300u);
                writer.Write((uint)ContainerType.Container);

                writer.Write(1u);
                writer.Write(0x80000400u);
                writer.Write((uint)EquipMask.ChestArmor);
                writer.Write((uint)CoverageMask.OuterwearChest);
            });
        }

        /// <summary>
        /// Gameplay options laid out as the retail client's archives are: a table whose entries repeat each property's name as their key.
        /// It holds a chat filter, an array of window placements, and a table of that many more placements, so that its count can need two bytes.
        /// Its length isn't a multiple of 4.
        /// </summary>
        private static byte[] BuildGameplayOptions(int placementCount)
        {
            return Build(writer =>
            {
                writer.Write(2u);
                writer.Write((byte)1);
                writer.Write((byte)3);

                // A 64-bit set of chat filters.
                writer.Write(0x1000007Fu);
                writer.Write(0x1000007Fu);
                writer.Write(0x83912021UL);

                // An array of placements: each a table of its own.
                writer.Write(0x1000008Cu);
                writer.Write(0x1000008Cu);
                writer.Write(2u);
                for (var i = 0; i < 2; i++)
                {
                    writer.Write(0x1000008Bu);
                    WritePlacement(writer, literalTitle: i == 0);
                }

                // A placement that holds many more, which no retail client writes, to make a long count.
                writer.Write(0x1000008Bu);
                writer.Write(0x1000008Bu);
                writer.Write((byte)1);
                if (placementCount < 0x80)
                    writer.Write((byte)placementCount);
                else
                    writer.Write(new byte[] { (byte)(0x80 | (placementCount >> 8)), (byte)placementCount });

                for (var i = 0; i < placementCount; i++)
                {
                    writer.Write(0x10000086u);
                    writer.Write(0x10000086u);
                    writer.Write(i);
                }
            });
        }

        private static void WritePlacement(BinaryWriter writer, bool literalTitle)
        {
            writer.Write((byte)1);
            writer.Write((byte)4);

            writer.Write(0x10000086u);
            writer.Write(0x10000086u);
            writer.Write(640);

            writer.Write(0x10000080u);
            writer.Write(0x10000080u);
            writer.Write(0.75f);

            writer.Write(0x1000008Au);
            writer.Write(0x1000008Au);
            writer.Write((byte)1);

            // A title: the text itself, or a string in the dat files, then three empty strings and no values.
            writer.Write(0x1000008Du);
            writer.Write(0x1000008Du);
            if (literalTitle)
            {
                writer.Write((byte)1);
                writer.Write((byte)4);
                writer.Write(Encoding.Unicode.GetBytes("Chat"));
            }
            else
            {
                writer.Write((byte)0);
                writer.Write(0x0AB12345u);
                writer.Write(0x23000001u);
            }

            writer.Write(new byte[] { 1, 0, 0, 0 });
            writer.Write(new byte[] { 1, 0 });
        }

        private static void WriteEnchantment(BinaryWriter writer, ushort spellId, ushort layer, float value, uint? spellSet)
        {
            writer.Write(spellId);
            writer.Write(layer);
            writer.Write((ushort)SpellCategory.ArmorValueRaising);
            writer.Write((ushort)(spellSet.HasValue ? 1 : 0));
            writer.Write(250u);
            writer.Write(-12.5);
            writer.Write(1800.0);
            writer.Write(Player);
            writer.Write(0.0f);
            writer.Write(0.0f);
            writer.Write(0.0);
            writer.Write((uint)(EnchantmentTypeFlags.Int | EnchantmentTypeFlags.Multiplicative));
            writer.Write(28u);
            writer.Write(value);

            if (spellSet.HasValue)
                writer.Write(spellSet.Value);
        }

        private static void WritePosition(BinaryWriter writer, uint cell, Vector3 origin, float w, float x, float y, float z)
        {
            writer.Write(cell);
            writer.Write(origin.X);
            writer.Write(origin.Y);
            writer.Write(origin.Z);
            writer.Write(w);
            writer.Write(x);
            writer.Write(y);
            writer.Write(z);
        }

        private static void WriteTableHeader(BinaryWriter writer, ushort count)
        {
            writer.Write(count);
            writer.Write((ushort)64);
        }

        private static byte[] Build(Action<BinaryWriter> write)
        {
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream))
            {
                write(writer);
                writer.Flush();
                return stream.ToArray();
            }
        }
    }
}
