using System;
using System.Collections.Generic;
using System.Linq;

using ACE.Entity;
using ACE.Entity.Enum;
using ACE.Networking.Client;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameActions;
using ACE.Networking.Common.Messages.GameMessages;
using ACE.Networking.Common.Messages.Structures;
using ACE.Physics.Common;

using Mag_ACClient.Core.Movement;
using Mag_ACClient.Core.Networking;
using Mag_ACClient.Core.Tests.Helpers;

using SentRawState = ACE.Networking.Common.Messages.Structures.RawMotionState;

namespace Mag_ACClient.Core.Tests.Movement
{
    /// <summary>
    /// Plays a capture to the client's own world: what the retail server sent, at the times it came, and the keys that the retail client's reports say
    /// its player held.
    /// Where the character then is can be compared with where the retail client said it was.
    /// </summary>
    internal sealed class MovementReplay
    {
        private readonly ManualTimeProvider clock = new ManualTimeProvider();
        private readonly ObjectTable table = new ObjectTable(ObjectTracking.OwnCharacter);
        private readonly CharacterState character = new CharacterState();
        private readonly PhysicsMessageGate gate = new PhysicsMessageGate();
        private readonly CharacterWorld world;

        private SentRawState held;
        private GameActionMoveToState? arrival;
        private bool awaitsObject;
        private bool isInTheAir;
        private double startedAt = double.NaN;
        private double lastReport;

        public MovementReplay(ClientPhysics physics)
        {
            Queue = new RecordingQueue(Log);
            world = new CharacterWorld(Queue, physics, character, table, clock);
        }

        public ListLogger Log { get; } = new ListLogger();

        public RecordingQueue Queue { get; }

        /// <summary>
        /// For each report of the retail client's, where we had the character and where it had it, the report before having put ours right.
        /// </summary>
        public List<MovementReport> Reports { get; } = new List<MovementReport>();

        /// <summary>
        /// The times the character came into the world or was teleported, and how many of the movement states sent on it were just what the retail client
        /// sent, byte for byte.
        /// </summary>
        public int Arrivals { get; private set; }

        public int ArrivalsRebuilt { get; private set; }

        /// <summary>
        /// The ones that differ only in how a coordinate is rounded, by less than a centimeter.
        /// </summary>
        public int ArrivalsRounded { get; private set; }

        /// <summary>
        /// The ones in which the player held other keys than in the report before, which a capture doesn't say until the client's next report.
        /// </summary>
        public int ArrivalsWithOtherKeys { get; private set; }

        /// <summary>
        /// The jumps from where our character stood on the ground too, and how many of them left it as fast as the retail client's did.
        /// </summary>
        public int Jumps { get; private set; }

        public int JumpsAsFast { get; private set; }

        public void Play(string path)
        {
            var released = new List<InboundMessage>();

            foreach (var message in CaptureMessages.Read(path))
            {
                if (message.Data.Length < 4)
                    continue;

                if (double.IsNaN(startedAt))
                    startedAt = message.Time;

                clock.AdvanceTo(TimeSpan.FromSeconds(Math.Max(0, message.Time - startedAt)));

                if (!message.FromServer)
                {
                    OnClientMessage(message);
                    continue;
                }

                var inbound = message.ToInbound();
                released.Clear();

                if (gate.Process(inbound, released))
                    OnServerMessage(inbound, message.Time);

                foreach (var held in released)
                    OnServerMessage(held, message.Time);
            }
        }

        private void OnServerMessage(ArrivedMessage message, double time)
        {
            table.Process(message, time);
            character.Process(message);

            // The character has just come into the world, or been teleported.
            if (world.Process(message) || awaitsObject && Queue.Sent.Count > 0)
            {
                awaitsObject = false;
                arrival = Queue.Sent.OfType<GameActionMoveToState>().Last();
            }
        }

        private void OnClientMessage(CapturedMessage message)
        {
            if ((GameMessageOpcode)message.Opcode == GameMessageOpcode.CharacterEnterWorld && message.ToInbound().TryRead(out GameMessageCharacterEnterWorld enter))
            {
                gate.Reset();
                table.Reset(enter.CharacterId);
                character.Reset(enter.CharacterId);
                world.EnterWorld(enter.CharacterId);
                Queue.Sent.Clear();
                held = default;
                arrival = null;
                awaitsObject = true;
                return;
            }

            if ((GameMessageOpcode)message.Opcode != GameMessageOpcode.GameAction || message.Data.Length < MessageHeader.GameActionSize)
                return;

            var reader = new MessageReader(message.Data.AsSpan(MessageHeader.GameActionSize));

            switch ((GameActionType)BitConverter.ToUInt32(message.Data, 8))
            {
                case GameActionType.MoveToState:
                    if (GameActionMoveToState.TryRead(ref reader, out var state))
                        OnState(message, state);
                    break;

                case GameActionType.AutonomousPosition:
                    if (GameActionAutonomousPosition.TryRead(ref reader, out var place))
                        Compare(message.Time, place.Position);
                    break;

                case GameActionType.Jump:
                    if (GameActionJump.TryRead(ref reader, out var jump))
                    {
                        Compare(message.Time, jump.Position);

                        var speed = world.Read(body =>
                        {
                            var stands = (body.TransientState & TransientStateFlags.OnWalkable) != 0;
                            body.GetMotionInterp().Jump(jump.Extent, 0);
                            return stands ? body.Velocity.Z : float.NaN;
                        });

                        if (!float.IsNaN(speed))
                        {
                            Jumps++;

                            if (Math.Abs(speed - jump.Velocity.Z) < 0.01f)
                                JumpsAsFast++;
                        }

                        isInTheAir = true;
                    }
                    break;
            }
        }

        private void OnState(CapturedMessage message, in GameActionMoveToState state)
        {
            // One from before the client was teleported may still have been on its way.
            if (arrival is GameActionMoveToState ours && ours.TeleportSequence == state.TeleportSequence)
            {
                arrival = null;
                Arrivals++;

                if (IsSame(message, ours))
                    ArrivalsRebuilt++;
                else if (ours.Position.Distance(state.Position) < 0.01f && IsSame(message, ours with { Position = state.Position }))
                    ArrivalsRounded++;
                else if (ours.Position.Distance(state.Position) < 0.01f && IsSame(message, ours with { Position = state.Position, State = state.State }))
                    ArrivalsWithOtherKeys++;
            }

            Compare(message.Time, state.Position);
            Press(state.State);
        }

        private static bool IsSame(CapturedMessage retail, in GameActionMoveToState ours)
        {
            return RecordingSender.WriteAction(1, ours).AsSpan(MessageHeader.GameActionSize).SequenceEqual(retail.Data.AsSpan(MessageHeader.GameActionSize));
        }

        /// <summary>
        /// Notes how far off we are, and puts our character where the retail client had it, so that what is measured is one step and not the sum of them.
        /// </summary>
        private void Compare(double time, WorldPosition retail)
        {
            var (ours, isOnGround) = world.Read(body => (body.Position, (body.TransientState & TransientStateFlags.OnWalkable) != 0));
            if (!ours.IsInWorld)
                return;

            var now = time - startedAt;
            Reports.Add(new MovementReport(now, now - lastReport, ours, retail, held.HasMovement, isInTheAir));
            lastReport = now;

            isInTheAir &= !isOnGround;

            if (ours != retail && !isInTheAir)
                world.Read(body => body.SetPositionSimple(retail, sliding: false));
        }

        /// <summary>
        /// Presses and lets go of the keys that take the character from the last state the retail client reported to this one.
        /// </summary>
        private void Press(SentRawState state)
        {
            world.Do(commands =>
            {
                var runs = state.CurrentHoldKey == HoldKey.Run;
                var ours = world.Read(body => body.InqRawMotionState()?.CurrentHoldKey == HoldKey.Run);

                if (runs != ours)
                    commands.SetHoldRun(!commands.HoldRun);

                Change(commands, held.ForwardCommand, held.ForwardSpeed, state.ForwardCommand, state.ForwardSpeed);
                Change(commands, held.SidestepCommand, held.SidestepSpeed, state.SidestepCommand, state.SidestepSpeed);
                Change(commands, held.TurnCommand, held.TurnSpeed, state.TurnCommand, state.TurnSpeed);
                return true;
            });

            held = state;
        }

        private static void Change(CharacterCommands commands, MotionCommand? before, float? speedBefore, MotionCommand? after, float? speedAfter)
        {
            if (before == after && speedBefore == speedAfter)
                return;

            if (before is MotionCommand old && old != after)
                commands.HandleKeyboardCommand((uint)old, false);

            if (after is MotionCommand pressed)
                commands.HandleKeyboardCommand((uint)pressed, true, speedAfter ?? 1.0f);
        }
    }
}
