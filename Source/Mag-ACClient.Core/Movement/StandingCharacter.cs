using System;
using System.Threading;
using System.Threading.Tasks;

using ACE.Entity;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameActions;
using ACE.Networking.Common.Messages.GameMessages;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Core.Networking;

namespace Mag_ACClient.Core.Movement
{
    /// <summary>
    /// A character that stands where the server puts it, for a client without the dat files that physics needs.
    /// It sends what a retail client sends of a character that isn't moved: its movement state when its object arrives, a position once it stands on
    /// the ground, and both again when the server puts it somewhere else.
    /// </summary>
    internal sealed class StandingCharacter : ICharacterMovement
    {
        private readonly ClientSession session;
        private readonly TimeProvider timeProvider;
        private readonly TimeSpan positionReportDelay;
        private readonly Lock gate = new Lock();

        private uint characterId;

        // Where the server last put the character, and the sequences the client's own reports carry back.
        private WorldPosition position;
        private ObjectSequences sequences;

        // Where the client last told the server the character is, and whether it has yet said the character stands on the ground.
        private WorldPosition reportedPosition;
        private bool isGrounded;

        private bool movementStateSent;
        private bool inWorld;

        // Counts world sessions, so that a report scheduled in one isn't sent in the next.
        private int worldSession;

        public StandingCharacter(ClientSession session, TimeProvider timeProvider, TimeSpan positionReportDelay)
        {
            this.session = session;
            this.timeProvider = timeProvider;
            this.positionReportDelay = positionReportDelay;
        }

        public void EnterWorld(uint newCharacterId)
        {
            lock (gate)
            {
                characterId = newCharacterId;
                position = default;
                sequences = default;
                reportedPosition = default;
                isGrounded = false;
                movementStateSent = false;
                inWorld = false;
                worldSession++;
            }
        }

        public void CompleteEntry()
        {
            lock (gate)
                inWorld = true;
        }

        public void LeaveWorld()
        {
            lock (gate)
            {
                characterId = 0;
                inWorld = false;
                worldSession++;
            }
        }

        public void Dispose()
        {
            LeaveWorld();
        }

        public bool Process(ArrivedMessage message)
        {
            lock (gate)
            {
                if (characterId == 0 || message.FirstField() != characterId)
                    return false;

                switch ((GameMessageOpcode)message.Opcode)
                {
                    case GameMessageOpcode.ObjectCreate:
                        if (!movementStateSent && message.TryRead(out GameMessageObjectCreate self) && self.Physics.Position is WorldPosition start)
                            OnCreated(start, self.Physics.Sequences);

                        return false;

                    case GameMessageOpcode.Motion:
                        if (message.TryRead(out GameMessageMovementEvent motion))
                            OnMotion(motion.InstanceSequence, motion.MovementSequence, motion.ServerControlSequence);

                        return false;

                    case GameMessageOpcode.UpdatePosition:
                        return message.TryRead(out GameMessageUpdatePosition update) && OnPosition(update);

                    case GameMessageOpcode.PositionAndMovement:
                        if (!message.TryRead(out GameMessagePositionAndMovement posAndMove))
                            return false;

                        var teleported = OnPosition(posAndMove.Position);
                        OnMotion(posAndMove.Position.InstanceSequence, posAndMove.MovementSequence, posAndMove.ServerControlSequence);
                        return teleported;

                    default:
                        return false;
                }
            }
        }

        /// <summary>
        /// Reports the character's movement state once its own object has arrived: standing still, where the server put it.
        /// retail: CommandInterpreter::SendMovementEvent
        /// </summary>
        private void OnCreated(WorldPosition start, ObjectSequences startSequences)
        {
            movementStateSent = true;
            position = start;
            sequences = startSequences;

            SendMovementState();
            _ = ReportPositionLaterAsync(worldSession);
        }

        /// <summary>
        /// Takes the sequences of a motion the server gives the character, which the client's own reports carry back.
        /// The motion itself isn't followed.
        /// retail: CPhysics::SetObjectMovement
        /// </summary>
        private void OnMotion(ushort instanceSequence, ushort movementSequence, ushort serverControlSequence)
        {
            if (instanceSequence != sequences.Instance || !ObjectSequences.IsNewer(sequences.Movement, movementSequence))
                return;

            sequences = sequences with { Movement = movementSequence };

            if (!ObjectSequences.IsNewer(serverControlSequence, sequences.ServerControl))
                sequences = sequences with { ServerControl = serverControlSequence };
        }

        /// <summary>
        /// Takes a position update for the character, which moves it only if the server forces a position or teleports it.
        /// </summary>
        private bool OnPosition(in GameMessageUpdatePosition update)
        {
            // retail: SmartBox::UnpackPositionEvent
            if (update.InstanceSequence != sequences.Instance)
                return false;

            var change = OwnPositionRules.Apply(ref position, ref sequences, update);

            if (!inWorld)
                return change == OwnPositionChange.Teleported;

            switch (change)
            {
                // The client says where the character now is, as it does whenever that isn't where it last said.
                // retail: SmartBox::BlipPlayer, CommandInterpreter::ShouldSendPositionEvent
                case OwnPositionChange.Forced:
                    if (position != reportedPosition)
                        SendPosition();

                    return false;

                // The retail client at once sends its movement state, and its position since that has changed.
                // retail: SmartBox::TeleportPlayer, CommandInterpreter::PlayerTeleported, CommandInterpreter::ShouldSendPositionEvent
                case OwnPositionChange.Teleported:
                    SendMovementState();

                    if (position != reportedPosition)
                        SendPosition();

                    return true;

                default:
                    return false;
            }
        }

        /// <summary>
        /// Reports the character's position, standing on the ground, some time after its movement state.
        /// It stands in for the moment the retail client's physics first finds ground under the character.
        /// The character doesn't move after that, so, like a retail client standing still, the client sends no more reports.
        /// retail: CommandInterpreter::ShouldSendPositionEvent, CommandInterpreter::SendPositionEvent
        /// </summary>
        private async Task ReportPositionLaterAsync(int scheduledIn)
        {
            await Task.Delay(positionReportDelay, timeProvider).ConfigureAwait(false);

            try
            {
                lock (gate)
                {
                    if (scheduledIn != worldSession)
                        return;

                    isGrounded = true;
                    SendPosition();
                }

                session.FlushQueued();
            }
            catch (InvalidOperationException)
            {
                // The connection closed while the report was waiting.
            }
        }

        /// <summary>
        /// Only what differs from standing still is sent of the motion, so here it is empty.
        /// </summary>
        private void SendMovementState()
        {
            session.QueueAction(new GameActionMoveToState(default, position, sequences.Instance, sequences.ServerControl, sequences.Teleport,
                sequences.ForcePosition, isGrounded, StandingLongJump: false));
        }

        private void SendPosition()
        {
            reportedPosition = position;

            session.QueueAction(new GameActionAutonomousPosition(position, sequences.Instance, sequences.ServerControl, sequences.Teleport,
                sequences.ForcePosition, isGrounded));
        }
    }
}
