using System;
using System.IO;
using System.Numerics;

using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.Structures;

namespace Mag_ACClient.Core.Tests.Helpers
{
    /// <summary>
    /// Builds the server's messages, laid out as ACE.Server's message classes write them.
    /// They are written by hand and not by the library's definitions, which the client reads them with.
    /// </summary>
    internal static class TestMessages
    {
        public static byte[] CharacterList(string account, uint slotCount, params (uint Id, string Name)[] characters)
        {
            return Build(GameMessageOpcode.CharacterList, writer =>
            {
                writer.Write(0u);
                writer.Write(characters.Length);
                foreach (var character in characters)
                {
                    writer.Write(character.Id);
                    writer.WriteString16L(character.Name);
                    writer.Write(0u);
                }

                writer.Write(0u);
                writer.Write(slotCount);
                writer.WriteString16L(account);
                writer.Write(1u);
                writer.Write(1u);
            });
        }

        public static byte[] ServerName(string name, int connections, int maxConnections)
        {
            return Build(GameMessageOpcode.ServerName, writer =>
            {
                writer.Write(connections);
                writer.Write(maxConnections);
                writer.WriteString16L(name);
            });
        }

        /// <summary>
        /// The dat check, with the values ACE and the retail servers send.
        /// </summary>
        public static byte[] Interrogation()
        {
            return Build(GameMessageOpcode.DDD_Interrogation, writer =>
            {
                writer.Write(1u);
                writer.Write(1u);
                writer.Write(1u);
                writer.Write(2u);
                writer.Write(0u);
                writer.Write(1u);
            });
        }

        public static byte[] CharacterError(uint code)
        {
            return Build(GameMessageOpcode.CharacterError, writer => writer.Write(code));
        }

        public static byte[] Opcode(GameMessageOpcode opcode)
        {
            return Build(opcode, writer => { });
        }

        /// <summary>
        /// A character's description with nothing in it but what the character carries, and a new character's options.
        /// It is the character's first event.
        /// </summary>
        public static byte[] PlayerDescription(uint characterId, params (uint Id, ContainerType Kind)[] carried)
        {
            return PlayerDescription(characterId, 1, CharacterOptions1.Default, carried);
        }

        /// <summary>
        /// A character's description with these options, as ACE sends it again when they are changed.
        /// </summary>
        public static byte[] PlayerDescription(uint characterId, uint stamp, CharacterOptions1 options, params (uint Id, ContainerType Kind)[] carried)
        {
            return Build(GameMessageOpcode.GameEvent, writer =>
            {
                writer.Write(characterId);
                writer.Write(stamp);
                writer.Write((uint)GameEventType.PlayerDescription);

                // No properties, and a creature.
                writer.Write(0u);
                writer.Write((uint)WeenieType.Creature);

                // No attributes, skills, spells or enchantments.
                writer.Write(0u);
                writer.Write(1u);

                // The options without any of the parts that follow them, and one empty spell bar.
                writer.Write(0u);
                writer.Write((uint)options);
                writer.Write(0u);

                writer.Write(carried.Length);
                foreach (var entry in carried)
                {
                    writer.Write(entry.Id);
                    writer.Write((uint)entry.Kind);
                }

                // Nothing worn.
                writer.Write(0u);
            });
        }

        /// <summary>
        /// The list of what one of a character's packs holds.
        /// </summary>
        public static byte[] ViewContents(uint characterId, uint stamp, uint containerId, params uint[] items)
        {
            return Build(GameMessageOpcode.GameEvent, writer =>
            {
                writer.Write(characterId);
                writer.Write(stamp);
                writer.Write((uint)GameEventType.ViewContents);
                writer.Write(containerId);
                writer.Write(items.Length);
                foreach (var item in items)
                {
                    writer.Write(item);
                    writer.Write((uint)ContainerType.NonContainer);
                }
            });
        }

        /// <summary>
        /// The start of an object's creation: enough for a client to see which object it is.
        /// </summary>
        public static byte[] ObjectCreate(uint objectId)
        {
            return Build(GameMessageOpcode.ObjectCreate, writer => writer.Write(objectId));
        }

        /// <summary>
        /// A whole object create with a place in the world and the nine sequences, numbered up from <paramref name="firstSequence"/>.
        /// </summary>
        public static byte[] ObjectCreate(uint objectId, uint cell, Vector3 origin, Quaternion orientation, ushort firstSequence)
        {
            var s = firstSequence;
            var sequences = new ObjectSequences(s, (ushort)(s + 1), (ushort)(s + 2), (ushort)(s + 3), (ushort)(s + 4), (ushort)(s + 5), (ushort)(s + 6), (ushort)(s + 7), (ushort)(s + 8));

            return ObjectCreate(objectId, cell, origin, orientation, sequences);
        }

        /// <summary>
        /// A whole object create with a place in the world, or with no place if <paramref name="cell"/> is 0.
        /// </summary>
        public static byte[] ObjectCreate(uint objectId, uint cell, Vector3 origin, Quaternion orientation, ObjectSequences sequences, string name = "Tester",
            ItemType type = ItemType.Creature, ObjectDescriptionFlag flags = ObjectDescriptionFlag.Player)
        {
            return Build(GameMessageOpcode.ObjectCreate, writer =>
            {
                writer.Write(objectId);
                writer.Write(new byte[] { 0x11, 0, 0, 0 });

                writer.Write((uint)(cell == 0 ? PhysicsDescriptionFlag.None : PhysicsDescriptionFlag.Position));
                writer.Write(0u);

                if (cell != 0)
                {
                    writer.Write(cell);
                    writer.Write(origin.X);
                    writer.Write(origin.Y);
                    writer.Write(origin.Z);
                    writer.Write(orientation.W);
                    writer.Write(orientation.X);
                    writer.Write(orientation.Y);
                    writer.Write(orientation.Z);
                }

                writer.Write(sequences.Position);
                writer.Write(sequences.Movement);
                writer.Write(sequences.State);
                writer.Write(sequences.Vector);
                writer.Write(sequences.Teleport);
                writer.Write(sequences.ServerControl);
                writer.Write(sequences.ForcePosition);
                writer.Write(sequences.Appearance);
                writer.Write(sequences.Instance);
                writer.Align();

                // A player says how many items and packs it holds, as the server does.
                var isPlayer = (flags & ObjectDescriptionFlag.Player) != 0;
                writer.Write((uint)(isPlayer ? WeenieHeaderFlag.ItemsCapacity | WeenieHeaderFlag.ContainersCapacity : 0));
                writer.WriteString16L(name);
                writer.WritePackedDword(1);
                writer.WritePackedDwordOfKnownType(0x06000001, 0x06000000);
                writer.Write((uint)type);
                writer.Write((uint)flags);
                writer.Align();

                if (isPlayer)
                {
                    writer.Write((byte)102);
                    writer.Write((byte)7);
                    writer.Align();
                }
            });
        }

        /// <summary>
        /// Something said aloud near the character.
        /// </summary>
        public static byte[] Speech(string text, string senderName, uint senderId, ChatMessageType type = ChatMessageType.Speech)
        {
            return Build(GameMessageOpcode.HearSpeech, writer =>
            {
                writer.WriteString16L(text);
                writer.WriteString16L(senderName);
                writer.Write(senderId);
                writer.Write((uint)type);
            });
        }

        /// <summary>
        /// The server's word to an attacker that its blow landed.
        /// </summary>
        public static byte[] BlowLanded(uint characterId, uint stamp, string defenderName, uint damage)
        {
            return CharacterEvent(characterId, stamp, GameEventType.AttackerNotification, writer =>
            {
                writer.WriteString16L(defenderName);
                writer.Write((uint)DamageType.Bludgeon);
                writer.Write(0.25);
                writer.Write(damage);
                writer.Write(0u);
                writer.Write(0ul);
            });
        }

        /// <summary>
        /// The server's word to an attacker that its blow was evaded.
        /// </summary>
        public static byte[] BlowEvaded(uint characterId, uint stamp, string defenderName)
        {
            return CharacterEvent(characterId, stamp, GameEventType.EvasionAttackerNotification, writer => writer.WriteString16L(defenderName));
        }

        /// <summary>
        /// One of the server's yes-or-no questions.
        /// </summary>
        public static byte[] ConfirmationRequest(uint characterId, uint stamp, ConfirmationType type, uint contextId, string text)
        {
            return CharacterEvent(characterId, stamp, GameEventType.CharacterConfirmationRequest, writer =>
            {
                writer.Write((uint)type);
                writer.Write(contextId);
                writer.WriteString16L(text);
            });
        }

        /// <summary>
        /// An item with no place in the world: in a container or on a wielder, and a stack if <paramref name="maxStackSize"/> isn't 0.
        /// </summary>
        /// <param name="validLocations">Where on a character it may go, which with <paramref name="combatUse"/> and <paramref name="priority"/> is
        /// what a client goes by to wield or wear it.</param>
        public static byte[] ItemCreate(uint objectId, string name, uint containerId, uint wielderId = 0, EquipMask location = EquipMask.None,
            ushort stackSize = 0, ushort maxStackSize = 0, uint value = 0, ushort instance = 1, EquipMask validLocations = EquipMask.None,
            CombatUse combatUse = CombatUse.None, CoverageMask priority = 0, ItemType type = ItemType.Misc, Usable usable = Usable.Undef,
            ItemType targetType = ItemType.None, uint classId = 1, AmmoType ammoType = AmmoType.None, ushort spellId = 0)
        {
            return Build(GameMessageOpcode.ObjectCreate, writer =>
            {
                writer.Write(objectId);
                writer.Write(new byte[] { 0x11, 0, 0, 0 });

                // No physics but the nine sequences, of which the last is the instance.
                writer.Write(0u);
                writer.Write(0u);
                writer.Write(new byte[16]);
                writer.Write(instance);
                writer.Align();

                var flags = WeenieHeaderFlag.Value | WeenieHeaderFlag.Container;
                if (maxStackSize != 0)
                    flags |= WeenieHeaderFlag.StackSize | WeenieHeaderFlag.MaxStackSize;

                if (wielderId != 0)
                    flags |= WeenieHeaderFlag.Wielder | WeenieHeaderFlag.CurrentlyWieldedLocation;

                if (combatUse != CombatUse.None)
                    flags |= WeenieHeaderFlag.CombatUse;

                if (ammoType != AmmoType.None)
                    flags |= WeenieHeaderFlag.AmmoType;

                if (usable != Usable.Undef)
                    flags |= WeenieHeaderFlag.Usable;

                if (targetType != ItemType.None)
                    flags |= WeenieHeaderFlag.TargetType;

                if (validLocations != EquipMask.None)
                    flags |= WeenieHeaderFlag.ValidLocations;

                if (priority != 0)
                    flags |= WeenieHeaderFlag.Priority;

                if (spellId != 0)
                    flags |= WeenieHeaderFlag.Spell;

                writer.Write((uint)flags);
                writer.WriteString16L(name);
                writer.WritePackedDword(classId);
                writer.WritePackedDwordOfKnownType(0x06000001, 0x06000000);
                writer.Write((uint)type);
                writer.Write(0u);

                if (ammoType != AmmoType.None)
                    writer.Write((ushort)ammoType);

                writer.Write(value);

                if (usable != Usable.Undef)
                    writer.Write((uint)usable);

                if (targetType != ItemType.None)
                    writer.Write((uint)targetType);

                if (combatUse != CombatUse.None)
                    writer.Write((byte)combatUse);

                if (maxStackSize != 0)
                {
                    writer.Write(stackSize);
                    writer.Write(maxStackSize);
                }

                writer.Write(containerId);

                if (wielderId != 0)
                    writer.Write(wielderId);

                if (validLocations != EquipMask.None)
                    writer.Write((uint)validLocations);

                if (wielderId != 0)
                    writer.Write((uint)location);

                if (priority != 0)
                    writer.Write((uint)priority);

                if (spellId != 0)
                    writer.Write(spellId);

                writer.Align();
            });
        }

        /// <summary>
        /// The server's word that an item is now in a container.
        /// </summary>
        public static byte[] ItemPutInContainer(uint characterId, uint stamp, uint itemId, uint containerId, ContainerType kind = ContainerType.NonContainer)
        {
            return Build(GameMessageOpcode.GameEvent, writer =>
            {
                writer.Write(characterId);
                writer.Write(stamp);
                writer.Write((uint)GameEventType.InventoryPutObjInContainer);
                writer.Write(itemId);
                writer.Write(containerId);
                writer.Write(0u);
                writer.Write((uint)kind);
            });
        }

        /// <summary>
        /// The server's word that the character now wears or wields an item.
        /// </summary>
        public static byte[] ItemWielded(uint characterId, uint stamp, uint itemId, EquipMask location)
        {
            return Build(GameMessageOpcode.GameEvent, writer =>
            {
                writer.Write(characterId);
                writer.Write(stamp);
                writer.Write((uint)GameEventType.WieldObject);
                writer.Write(itemId);
                writer.Write((uint)location);
            });
        }

        /// <summary>
        /// The server's word that an item is now out in the world.
        /// </summary>
        public static byte[] ItemPutInWorld(uint characterId, uint stamp, uint itemId)
        {
            return Build(GameMessageOpcode.GameEvent, writer =>
            {
                writer.Write(characterId);
                writer.Write(stamp);
                writer.Write((uint)GameEventType.InventoryPutObjectIn3D);
                writer.Write(itemId);
            });
        }

        public static byte[] ItemRemoved(uint itemId)
        {
            return Build(GameMessageOpcode.InventoryRemoveObject, writer => writer.Write(itemId));
        }

        public static byte[] Pickup(uint objectId, ushort instance, ushort position)
        {
            return Build(GameMessageOpcode.PickupEvent, writer =>
            {
                writer.Write(objectId);
                writer.Write(instance);
                writer.Write(position);
            });
        }

        public static byte[] StackSize(byte sequence, uint itemId, uint amount, uint value)
        {
            return Build(GameMessageOpcode.SetStackSize, writer =>
            {
                writer.Write(sequence);
                writer.Write(itemId);
                writer.Write(amount);
                writer.Write(value);
            });
        }

        /// <summary>
        /// What an object is now doing: its whole state, with a stance and a forward command and nothing else.
        /// </summary>
        /// <param name="stance">The low 16 bits of the stance.</param>
        /// <param name="forwardCommand">The low 16 bits of the command.</param>
        public static byte[] Motion(uint objectId, ushort instance, ushort movement, ushort serverControl, ushort stance, ushort forwardCommand,
            bool isAutonomous = false)
        {
            return Build(GameMessageOpcode.Motion, writer =>
            {
                writer.Write(objectId);
                writer.Write(instance);
                writer.Write(movement);
                writer.Write(serverControl);
                writer.Write((byte)(isAutonomous ? 1 : 0));
                writer.Align();

                // The kind of motion, the stance, then the state: which parts follow, the stance again unless it is the peaceful one, and the
                // forward command.
                var isPeaceful = stance == 0x3D;
                writer.Write((ushort)0);
                writer.Write(stance);
                writer.Write(isPeaceful ? 0x2u : 0x3u);

                if (!isPeaceful)
                    writer.Write(stance);

                writer.Write(forwardCommand);
                writer.Align();
            });
        }

        public static byte[] State(uint objectId, PhysicsState state, ushort instance, ushort sequence)
        {
            return Build(GameMessageOpcode.SetState, writer =>
            {
                writer.Write(objectId);
                writer.Write((uint)state);
                writer.Write(instance);
                writer.Write(sequence);
            });
        }

        public static byte[] Parent(uint parentId, uint childId, ParentLocation location, ushort parentInstance, ushort childPosition)
        {
            return Build(GameMessageOpcode.ParentEvent, writer =>
            {
                writer.Write(parentId);
                writer.Write(childId);
                writer.Write((uint)location);
                writer.Write(1u);
                writer.Write(parentInstance);
                writer.Write(childPosition);
            });
        }

        /// <summary>
        /// A new look for an object: a palette, with one part of it replaced by another's.
        /// </summary>
        public static byte[] Appearance(uint objectId, uint paletteId, ushort instance, ushort sequence)
        {
            return Build(GameMessageOpcode.ObjDescEvent, writer =>
            {
                // One change of palette, and none of texture or of model.
                writer.Write(objectId);
                writer.Write(new byte[] { 0x11, 1, 0, 0 });
                writer.WritePackedDwordOfKnownType(paletteId, 0x04000000);

                // The other palette, then where in the first its colors go and how many of them, in eights.
                writer.WritePackedDwordOfKnownType(0x04000BEF, 0x04000000);
                writer.Write((byte)3);
                writer.Write((byte)2);
                writer.Align();
                writer.Write(instance);
                writer.Write(sequence);
            });
        }

        /// <summary>
        /// A character's description with nothing in it but the spells it knows and the enchantments on it.
        /// It is the character's first event.
        /// </summary>
        /// <param name="writeEnchantments">Writes the enchantments: which lists there are, then each list.</param>
        public static byte[] PlayerDescriptionWithMagic(uint characterId, uint[] spells, Action<BinaryWriter> writeEnchantments)
        {
            return Build(GameMessageOpcode.GameEvent, writer =>
            {
                writer.Write(characterId);
                writer.Write(1u);
                writer.Write((uint)GameEventType.PlayerDescription);

                // No properties, and a creature.
                writer.Write(0u);
                writer.Write((uint)WeenieType.Creature);

                // Spells and enchantments, and no attributes.
                writer.Write(0x0100u | 0x0200u);
                writer.Write(1u);

                writer.Write((ushort)spells.Length);
                writer.Write((ushort)64);
                foreach (var spell in spells)
                {
                    writer.Write(spell);
                    writer.Write(2f);
                }

                writeEnchantments(writer);

                // No options, and one empty spell bar.
                writer.Write(0u);
                writer.Write(0u);
                writer.Write(0u);

                // Nothing carried, and nothing worn.
                writer.Write(0u);
                writer.Write(0u);
            });
        }

        /// <summary>
        /// One of the character's game events, with what follows its type written by the caller.
        /// </summary>
        public static byte[] CharacterEvent(uint characterId, uint stamp, GameEventType type, Action<BinaryWriter> write = null)
        {
            return Build(GameMessageOpcode.GameEvent, writer =>
            {
                writer.Write(characterId);
                writer.Write(stamp);
                writer.Write((uint)type);
                write?.Invoke(writer);
            });
        }

        /// <summary>
        /// An enchantment as it is laid out in a message: 60 bytes.
        /// </summary>
        /// <param name="start">When it began, in seconds from now.</param>
        /// <param name="key">Which of the values of its kind it changes.</param>
        public static void WriteEnchantment(BinaryWriter writer, ushort spellId, ushort layer, EnchantmentTypeFlags type, double duration = 1800, float value = 10,
            double start = 0, uint power = 100, ushort category = 1, uint key = 1)
        {
            writer.Write(spellId);
            writer.Write(layer);
            writer.Write(category);
            writer.Write((ushort)0);
            writer.Write(power);
            writer.Write(start);
            writer.Write(duration);
            writer.Write(0x50000001u);
            writer.Write(0f);
            writer.Write(0f);
            writer.Write(0.0);
            writer.Write((uint)type);
            writer.Write(key);
            writer.Write(value);
        }

        /// <summary>
        /// An update of one property of the player's own character.
        /// </summary>
        /// <param name="opcode">Which update, which also says what the value is.</param>
        public static byte[] PrivateUpdate(uint opcode, byte sequence, uint property, Action<BinaryWriter> value = null)
        {
            return Build((GameMessageOpcode)opcode, writer =>
            {
                writer.Write(sequence);
                writer.Write(property);
                value?.Invoke(writer);
            });
        }

        /// <summary>
        /// An update of one property of an object.
        /// </summary>
        /// <param name="opcode">Which update, which also says what the value is.</param>
        public static byte[] PublicUpdate(uint opcode, byte sequence, uint objectId, uint property, Action<BinaryWriter> value = null)
        {
            return Build((GameMessageOpcode)opcode, writer =>
            {
                writer.Write(sequence);
                writer.Write(objectId);
                writer.Write(property);
                value?.Invoke(writer);
            });
        }

        /// <summary>
        /// A character's description with some properties, three attributes, health and a skill in it, and nothing carried.
        /// </summary>
        public static byte[] PlayerDescriptionWithValues(uint characterId, int level, uint strength, uint health, uint maxHealthRanks)
        {
            return Build(GameMessageOpcode.GameEvent, writer =>
            {
                writer.Write(characterId);
                writer.Write(1u);
                writer.Write((uint)GameEventType.PlayerDescription);

                // Integers and strings, and a creature.
                writer.Write(0x0001u | 0x0010u);
                writer.Write((uint)WeenieType.Creature);

                // A table is its count, a size the client ignores, and its entries.
                writer.Write((ushort)2);
                writer.Write((ushort)64);
                writer.Write((uint)PropertyInt.Level);
                writer.Write(level);
                writer.Write((uint)PropertyInt.CoinValue);
                writer.Write(1000);

                writer.Write((ushort)1);
                writer.Write((ushort)32);
                writer.Write((uint)PropertyString.Name);
                writer.WriteString16L("Tester");

                // Attributes and skills, and that health is there.
                writer.Write(0x0001u | 0x0002u);
                writer.Write(1u);

                // Strength, endurance and health.
                writer.Write(0x01u | 0x02u | 0x40u);
                writer.Write(5u);
                writer.Write(strength);
                writer.Write(500u);
                writer.Write(0u);
                writer.Write(100u);
                writer.Write(0u);
                writer.Write(maxHealthRanks);
                writer.Write(0u);
                writer.Write(700u);
                writer.Write(health);

                writer.Write((ushort)1);
                writer.Write((ushort)32);
                writer.Write((uint)Skill.Run);
                writer.Write(0x00010000u | 20u);
                writer.Write((uint)SkillAdvancementClass.Trained);
                writer.Write(9000u);
                writer.Write(5u);
                writer.Write(0u);
                writer.Write(0.0);

                // No options, and one empty spell bar.
                writer.Write(0u);
                writer.Write(0u);
                writer.Write(0u);

                // Nothing carried, and nothing worn.
                writer.Write(0u);
                writer.Write(0u);
            });
        }

        /// <summary>
        /// An object's new place, with every part of its facing sent.
        /// </summary>
        public static byte[] PositionUpdate(uint objectId, uint cell, Vector3 origin, ushort instance, ushort position, ushort teleport)
        {
            return Build(GameMessageOpcode.UpdatePosition, writer =>
            {
                writer.Write(objectId);
                writer.Write(0u);
                writer.Write(cell);
                writer.Write(origin.X);
                writer.Write(origin.Y);
                writer.Write(origin.Z);
                writer.Write(1.0f);
                writer.Write(0.0f);
                writer.Write(0.0f);
                writer.Write(0.0f);
                writer.Write(instance);
                writer.Write(position);
                writer.Write(teleport);
                writer.Write((ushort)0);
            });
        }

        public static byte[] ObjectDelete(uint objectId, ushort instance)
        {
            return Build(GameMessageOpcode.ObjectDelete, writer =>
            {
                writer.Write(objectId);
                writer.Write(instance);
                writer.Align();
            });
        }

        /// <summary>
        /// Tells the client that its character is about to be moved somewhere else.
        /// </summary>
        public static byte[] PlayerTeleport(ushort teleportSequence)
        {
            return Build(GameMessageOpcode.PlayerTeleport, writer =>
            {
                writer.Write(teleportSequence);
                writer.Align();
            });
        }

        /// <summary>
        /// The server's answer to a request to create a character: code 1 and the new character, or another code alone.
        /// </summary>
        public static byte[] CharacterCreateResponse(uint code, uint characterId = 0, string name = null)
        {
            return Build(GameMessageOpcode.CharacterCreateResponse, writer =>
            {
                writer.Write(code);
                if (code != 1)
                    return;

                writer.Write(characterId);
                writer.WriteString16L(name);
                writer.Write(0u);
            });
        }

        /// <summary>
        /// Tells the client which object is its own character.
        /// </summary>
        public static byte[] PlayerCreate(uint characterId)
        {
            return Build(GameMessageOpcode.PlayerCreate, writer => writer.Write(characterId));
        }

        /// <summary>
        /// A game event for an object, with the stamp the server numbers it by.
        /// </summary>
        public static byte[] GameEvent(uint objectId, uint stamp, uint eventType = 0x20, int padding = 0)
        {
            return Build(GameMessageOpcode.GameEvent, writer =>
            {
                writer.Write(objectId);
                writer.Write(stamp);
                writer.Write(eventType);
                writer.Write(new byte[padding]);
            });
        }

        public static byte[] Build(GameMessageOpcode opcode, Action<BinaryWriter> write)
        {
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write((uint)opcode);
                write(writer);
                writer.Flush();
                return stream.ToArray();
            }
        }
    }
}
