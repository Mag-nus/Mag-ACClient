using System;
using System.Numerics;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameMessages;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Core.Movement;
using Mag_ACClient.Core.Networking;
using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests.Movement
{
    /// <summary>
    /// The retail client's rules for a position update about its own character.
    /// </summary>
    [TestClass]
    public class OwnPositionRulesTests
    {
        private const uint Here = 0xA9B40019;
        private const uint There = 0x00070143;

        private static readonly Quaternion facing = new Quaternion(0, 0, 0.6f, 0.8f);

        private WorldPosition position = new WorldPosition(Here, new Vector3(1, 2, 3), facing);
        private ObjectSequences sequences = new ObjectSequences(Position: 10, Movement: 0, State: 0, Vector: 0, Teleport: 4, ServerControl: 0, ForcePosition: 7,
            Appearance: 0, Instance: 1);

        [TestMethod]
        public void AnOrdinaryUpdate_DoesntMoveTheCharacter()
        {
            var before = position;

            Assert.AreEqual(OwnPositionChange.None, Apply(There, position: 11, teleport: 4, force: 7));
            Assert.AreEqual(before, position);
            Assert.AreEqual((ushort)11, sequences.Position);

            // An update that isn't newer, and one from before the last teleport.
            Assert.AreEqual(OwnPositionChange.None, Apply(There, position: 11, teleport: 5, force: 7));
            Assert.AreEqual(OwnPositionChange.None, Apply(There, position: 12, teleport: 3, force: 7));
            Assert.AreEqual(before, position);
            Assert.AreEqual((ushort)4, sequences.Teleport);
            Assert.AreEqual((ushort)11, sequences.Position);
        }

        [TestMethod]
        public void ANewerTeleportNumber_TeleportsTheCharacter()
        {
            Assert.AreEqual(OwnPositionChange.Teleported, Apply(There, position: 11, teleport: 5, force: 7));

            Assert.AreEqual(There, position.Cell);
            Assert.AreEqual(Quaternion.Identity, position.Frame.Orientation);
            Assert.AreEqual((ushort)5, sequences.Teleport);
            Assert.AreEqual((ushort)11, sequences.Position);

            // The numbers wrap.
            sequences = sequences with { Teleport = 0xFFFF, Position = 0xFFFF };
            Assert.AreEqual(OwnPositionChange.Teleported, Apply(Here, position: 0, teleport: 0, force: 7));
            Assert.AreEqual((ushort)0, sequences.Teleport);
        }

        [TestMethod]
        public void ANewerForcePositionNumber_PutsTheCharacterThere_FacingAsItWas()
        {
            // The position number doesn't have to be newer, and the teleport number is left alone even if the update's is newer.
            Assert.AreEqual(OwnPositionChange.Forced, Apply(There, position: 9, teleport: 5, force: 8));

            Assert.AreEqual(There, position.Cell);
            Assert.AreEqual(new Vector3(4, 5, 6), position.Frame.Origin);
            Assert.AreEqual(facing, position.Frame.Orientation);
            Assert.AreEqual((ushort)8, sequences.ForcePosition);
            Assert.AreEqual((ushort)4, sequences.Teleport);
            Assert.AreEqual((ushort)9, sequences.Position);

            // From before the last teleport, it only leaves its number behind.
            Assert.AreEqual(OwnPositionChange.None, Apply(Here, position: 20, teleport: 3, force: 9));
            Assert.AreEqual(There, position.Cell);
            Assert.AreEqual((ushort)9, sequences.ForcePosition);
        }

        private OwnPositionChange Apply(uint cell, ushort position, ushort teleport, ushort force)
        {
            var message = TestMessages.Build(GameMessageOpcode.UpdatePosition, writer =>
            {
                writer.Write(0x50000001u);
                writer.Write(0u);
                writer.Write(cell);
                writer.Write(4f);
                writer.Write(5f);
                writer.Write(6f);
                writer.Write(1.0f);
                writer.Write(0.0f);
                writer.Write(0.0f);
                writer.Write(0.0f);
                writer.Write((ushort)1);
                writer.Write(position);
                writer.Write(teleport);
                writer.Write(force);
            });

            Assert.IsTrue(WholeMessage.TryRead(message, out GameMessageUpdatePosition update));
            return OwnPositionRules.Apply(ref this.position, ref sequences, update);
        }
    }
}
