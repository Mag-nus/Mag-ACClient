using System;
using System.Collections.Generic;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Common;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameMessages;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Core.Networking;
using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests
{
    /// <summary>
    /// What the dat files say about the spells, and what the client checks before it casts one, by the retail client's rules.
    /// </summary>
    [TestClass]
    public class SpellRulesTests
    {
        private const uint Player = 0x50000001;
        private const uint Creature = 0x70000050;
        private const uint Item = 0x80000020;
        private const string Account = "testaccount";

        // Spells, by their numbers in the dat file.
        private const uint StrengthSelf = 2;
        private const uint FlameBolt = 27;
        private const uint PortalTie = 47;
        private const uint Impenetrability = 51;
        private const uint HaloOfFrost = 1787;
        private const uint EvaporateAllMagic = 1847;

        // Classes of items: scarabs, chorizite, tapers, and the focus of war magic.
        private const uint LeadScarab = 691;
        private const uint CopperScarab = 686;
        private const uint DiamondScarab = 7299;
        private const uint Chorizite = 7581;
        private const uint PrismaticTaper = 20631;
        private const uint WarFocus = 15271;

        private readonly ObjectTable objects = new ObjectTable(ObjectTracking.All);
        private readonly CharacterState character = new CharacterState();
        private SpellCatalog spells;
        private SpellRules rules;
        private uint nextId = 0x80000100;

        [TestInitialize]
        public void EnterWorld()
        {
            spells = DatFiles.Physics.Spells;
            rules = new SpellRules(spells, DatFiles.Physics.Skills, objects, character);

            objects.Reset(Player);
            character.Reset(Player);
            Describe(Player, "Tester", ItemType.Creature, ObjectDescriptionFlag.Player | ObjectDescriptionFlag.Attackable);
        }

        [TestMethod]
        public void ASpellIsFoundByName_TheOneTheCharacterKnowsFirst()
        {
            Assert.AreEqual(FlameBolt, spells.Find("flame bolt i", Array.Empty<uint>()));
            Assert.AreEqual(4936u, spells.Find("Flame Bolt I", new uint[] { 4936 }));

            Assert.AreEqual(4936u, spells.Find("Flame B*", new uint[] { 4936 }));
            Assert.AreEqual(0u, spells.Find("Flame B", new uint[] { 4936 }));
            Assert.AreEqual(0u, spells.Find("Flaming Boot", Array.Empty<uint>()));
        }

        [TestMethod]
        [DataRow(FlameBolt, ItemType.Creature)]
        [DataRow(Impenetrability, ItemType.ItemEnchantableTarget)]
        [DataRow(PortalTie, ItemType.PortalMagicTarget)]
        [DataRow(HaloOfFrost, ItemType.None)]
        public void TheLastComponent_SaysWhatASpellIsCastOn(uint spellId, ItemType expected)
        {
            Assert.IsTrue(spells.TryGet(spellId, out var spell));
            Assert.AreEqual(expected, SpellCatalog.GetTargetType(spell));
        }

        [TestMethod]
        public void AFocus_TakesTheScarabsAndPrismaticTapers()
        {
            CollectionAssert.AreEqual(new[] { LeadScarab, PrismaticTaper }, spells.GetComponentClasses(FlameBolt, Account, hasFocus: true));
            CollectionAssert.AreEqual(new[] { CopperScarab, PrismaticTaper, PrismaticTaper, PrismaticTaper }, spells.GetComponentClasses(PortalTie, Account, hasFocus: true));
            CollectionAssert.AreEqual(new[] { DiamondScarab, DiamondScarab, PrismaticTaper, PrismaticTaper, PrismaticTaper },
                spells.GetComponentClasses(HaloOfFrost, Account, hasFocus: true));

            // Chorizite is needed beside them.
            CollectionAssert.AreEqual(new[] { LeadScarab, DiamondScarab, Chorizite, PrismaticTaper, PrismaticTaper, PrismaticTaper },
                spells.GetComponentClasses(EvaporateAllMagic, Account, hasFocus: true));
        }

        [TestMethod]
        public void WithoutAFocus_TheAccountsNameDecidesTheTapers()
        {
            var own = spells.GetComponentClasses(PortalTie, Account, hasFocus: false);
            Assert.AreEqual(7, own.Count);

            // Whatever its case.
            CollectionAssert.AreEqual(own, spells.GetComponentClasses(PortalTie, "TestAccount", hasFocus: false));

            // There are twelve tapers, so two accounts can have the same.
            var formulas = new HashSet<string>();
            for (var i = 0; i < 20; i++)
                formulas.Add(string.Join(",", spells.GetComponentClasses(PortalTie, $"account{i}", hasFocus: false)));

            Assert.IsTrue(formulas.Count > 1);
        }

        /// <summary>
        /// On a test server a character may know any spell there is.
        /// </summary>
        [TestMethod]
        public void EverySpellsComponents_CanBeWorkedOut()
        {
            var table = DatFiles.Physics.Data.PortalDat.SpellTable.Spells;
            Assert.IsTrue(table.Count > 6000);

            foreach (var spellId in table.Keys)
            {
                CollectionAssert.DoesNotContain(spells.GetComponentClasses(spellId, Account, hasFocus: true), 0u, $"Spell {spellId}");
                CollectionAssert.DoesNotContain(spells.GetComponentClasses(spellId, Account, hasFocus: false), 0u, $"Spell {spellId}");
            }
        }

        [TestMethod]
        public void ComponentsAreNeeded_AsTheFocusOrTheAugmentationHasIt()
        {
            const string missing = "You do not have all of this spell's components";
            Describe(Creature, "Olthoi", ItemType.Creature, ObjectDescriptionFlag.Attackable);
            Learn(FlameBolt);

            // Without a focus, the spell's own five: a scarab, a herb, a powder, a potion and a talisman.
            var own = spells.GetComponentClasses(FlameBolt, Account, hasFocus: false);
            for (var i = 0; i < own.Count; i++)
            {
                Assert.AreEqual(missing, WhyNot(FlameBolt, Creature), $"With {i} of {own.Count}");
                Carry(own[i]);
            }

            Assert.IsNull(WhyNot(FlameBolt, Creature));

            // With the focus, a taper.
            Carry(WarFocus);
            Assert.AreEqual(missing, WhyNot(FlameBolt, Creature));
            Carry(PrismaticTaper);
            Assert.IsNull(WhyNot(FlameBolt, Creature));
        }

        [TestMethod]
        public void AnAugmentation_StandsInForTheFocus()
        {
            Describe(Creature, "Olthoi", ItemType.Creature, ObjectDescriptionFlag.Attackable);
            Learn(FlameBolt);

            Carry(LeadScarab);
            Carry(PrismaticTaper);
            Assert.IsNotNull(WhyNot(FlameBolt, Creature));

            // Another school's is no help.
            SetInt(1, PropertyInt.AugmentationInfusedLifeMagic, 1);
            Assert.IsNotNull(WhyNot(FlameBolt, Creature));

            SetInt(1, PropertyInt.AugmentationInfusedWarMagic, 1);
            Assert.IsNull(WhyNot(FlameBolt, Creature));
        }

        [TestMethod]
        public void NoComponentsAreNeeded_WhenTheCharacterIsExcused()
        {
            Learn(StrengthSelf);
            Assert.IsNotNull(WhyNot(StrengthSelf, 0));

            Excuse();
            Assert.IsNull(WhyNot(StrengthSelf, 0));
        }

        [TestMethod]
        public void TheTarget_HasToFitTheSpell()
        {
            Learn(FlameBolt, Impenetrability, StrengthSelf, HaloOfFrost, PortalTie);
            Excuse();

            Describe(Creature, "Olthoi", ItemType.Creature, ObjectDescriptionFlag.Attackable);
            Describe(Creature + 1, "Town Crier", ItemType.Creature, ObjectDescriptionFlag.Stuck);
            Describe(Creature + 2, "Bob", ItemType.Creature, ObjectDescriptionFlag.Player);
            Describe(Creature + 3, "Wisp", ItemType.Creature, ObjectDescriptionFlag.Attackable, petOwnerId: Player);
            Describe(Creature + 4, "Portal", ItemType.Portal, ObjectDescriptionFlag.Attackable);
            Describe(Item, "Shield", ItemType.Armor, ObjectDescriptionFlag.Attackable);
            Describe(Item + 1, "Arrow", ItemType.MissileWeapon, ObjectDescriptionFlag.Attackable, stackSize: 20);
            Describe(Item + 2, "Quarrel", ItemType.MissileWeapon, ObjectDescriptionFlag.Attackable, stackSize: 1);

            Assert.IsNull(WhyNot(FlameBolt, Creature));
            Assert.IsNull(WhyNot(FlameBolt, Creature + 2));
            Assert.AreEqual("This spell cannot be cast on Town Crier", WhyNot(FlameBolt, Creature + 1));
            Assert.AreEqual("This spell cannot be cast on Wisp", WhyNot(FlameBolt, Creature + 3));
            Assert.AreEqual("This spell cannot be cast on Shield", WhyNot(FlameBolt, Item));
            Assert.AreEqual("You cannot cast this spell upon yourself", WhyNot(FlameBolt, Player));
            Assert.AreEqual("You must select a suitable target before casting this spell", WhyNot(FlameBolt, 0));
            Assert.AreEqual("The client doesn't know of the target.", WhyNot(FlameBolt, 0x70000099));

            Assert.IsNull(WhyNot(PortalTie, Creature + 4));
            Assert.AreEqual("This spell cannot be cast on Olthoi", WhyNot(PortalTie, Creature));

            // A spell for armor goes on the item, or on whoever has it on, the character too.
            Assert.IsNull(WhyNot(Impenetrability, Item));
            Assert.IsNull(WhyNot(Impenetrability, Player));
            Assert.IsNull(WhyNot(Impenetrability, Creature + 2));
            Assert.AreEqual("Cannot cast spell on a stack of items.", WhyNot(Impenetrability, Item + 1));
            Assert.IsNull(WhyNot(Impenetrability, Item + 2));

            // Whatever is selected, a spell for oneself is cast on oneself, and one with no target on nobody.
            Assert.IsNull(rules.WhyNotCast(StrengthSelf, Creature, Account, out var castOn));
            Assert.AreEqual(Player, castOn);
            Assert.IsNull(rules.WhyNotCast(HaloOfFrost, Creature, Account, out castOn));
            Assert.AreEqual(0u, castOn);
            Assert.IsNull(rules.WhyNotCast(FlameBolt, Creature, Account, out castOn));
            Assert.AreEqual(Creature, castOn);
        }

        [TestMethod]
        public void OnlyASpellTheCharacterKnows_IsCast()
        {
            Learn(FlameBolt);
            Excuse();

            Assert.AreEqual("The character doesn't know Strength Self I.", WhyNot(StrengthSelf, 0));
            Assert.AreEqual("There is no spell 999999.", WhyNot(999999, 0));
        }

        private string WhyNot(uint spellId, uint targetId)
        {
            return rules.WhyNotCast(spellId, targetId, Account, out _);
        }

        /// <summary>
        /// Describes the character, with the spells it knows. Nothing else is taken in before that.
        /// </summary>
        private void Learn(params uint[] known)
        {
            character.Process(new ArrivedMessage(GameMessageGroup.UIQueue, TestMessages.PlayerDescriptionWithMagic(Player, known, writer => writer.Write(0u))));
        }

        /// <summary>
        /// Has the character need no components.
        /// </summary>
        private void Excuse()
        {
            character.Process(new ArrivedMessage(GameMessageGroup.UIQueue, TestMessages.PrivateUpdate((uint)GameMessageOpcode.PrivateUpdatePropertyBool, 1,
                (uint)PropertyBool.SpellComponentsRequired, writer => writer.Write(0u))));
        }

        private void SetInt(byte sequence, PropertyInt property, int value)
        {
            character.Process(new ArrivedMessage(GameMessageGroup.UIQueue, TestMessages.PrivateUpdate((uint)GameMessageOpcode.PrivateUpdatePropertyInt, sequence, (uint)property,
                writer => writer.Write(value))));
        }

        private void Carry(uint classId)
        {
            objects.Process(new ArrivedMessage(GameMessageGroup.SmartboxQueue, TestMessages.ItemCreate(nextId++, $"Class {classId}", Player, classId: classId)), 0);
        }

        private void Describe(uint id, string name, ItemType type, ObjectDescriptionFlag flags, ushort? stackSize = null, uint? petOwnerId = null)
        {
            var created = new GameMessageObjectCreate
            {
                ObjectId = id,
                Physics = new PhysicsDescription { Sequences = new ObjectSequences(1, 1, 1, 1, 1, 1, 1, 1, 1) },
                Weenie = new WeenieDescription { Name = name, Type = type, ObjectFlags = flags, StackSize = stackSize, PetOwnerId = petOwnerId },
            };

            objects.Process(new ArrivedMessage(GameMessageGroup.SmartboxQueue, RecordingSender.Write(created)), 0);
        }
    }
}
