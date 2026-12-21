using System;
using System.Threading.Tasks;

using ACE.Entity;
using ACE.Entity.Enum;
using ACE.Physics.Common;

namespace Mag_ACClient.Core.Movement
{
    /// <summary>
    /// Takes the character to an object, or keeps it near one, with the keys a player would hold: forward, and left or right to keep the object
    /// ahead.
    /// It goes straight at the object. Nothing finds a way around what is in between.<para />
    /// The retail client has nothing of the kind: its player steers, and so does a plugin, with these keys and with the turn that the client has for
    /// plugins (CommandInterpreter::TurnToHeading).
    /// So the server is told what it is told of a player who runs there.<para />
    /// It belongs to <see cref="CharacterWorld"/>, which calls it with its lock held.
    /// </summary>
    internal sealed class Pursuit
    {
        // How many degrees to one side the object may be before the character turns to it with a turn key, and when the key is let go again.
        // A frame of the key turns up to 7.6 degrees, so the two are further apart than that.
        private const float SteerFrom = 8f;
        private const float SteerUntil = 4f;

        // Further to one side than this, a character that is under way stops and turns on the spot, or it would circle an object that is near.
        private const float TurnOnTheSpotFrom = 60f;

        // Two that touch are as near as they get, whatever distance was asked for.
        private const double Touching = 0.1;

        // A follower that has come near sets off again when the object is this much further than the distance asked for.
        // Otherwise it would start and stop at every step the object takes.
        private const float FollowSlack = 1f;

        // A character that came no nearer by this much in this many seconds is held up.
        private const float Progress = 0.25f;
        private const double HeldUpAfter = 3.0;

        private readonly float within;
        private readonly double deadline;
        private readonly TaskCompletionSource<PursuitOutcome> completion =
            new TaskCompletionSource<PursuitOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);

        private bool goesForward;
        private MotionCommand turnKey;
        private bool turnsOnTheSpot;
        private bool isNear;
        private float nearest;
        private double nearestAt;

        /// <param name="within">How near the object the character is to come, in meters from the one's middle to the other's.</param>
        /// <param name="follows">Whether it goes on after the character has come near, for as long as the object is there.</param>
        /// <param name="deadline">The time of the world by which the character has to be there, or null for no limit.</param>
        public Pursuit(uint targetId, float within, bool follows, double? deadline)
        {
            TargetId = targetId;
            Follows = follows;
            this.within = within;
            this.deadline = deadline ?? double.PositiveInfinity;
        }

        public uint TargetId { get; }

        public bool Follows { get; }

        /// <summary>
        /// How it ended, once it has.
        /// </summary>
        public Task<PursuitOutcome> Completion => completion.Task;

        /// <summary>
        /// One frame of it: the keys are pressed or let go as the object now lies.
        /// </summary>
        /// <param name="target">The object's body, or null if the world no longer has it in a place of its own.</param>
        /// <returns>How it ended, or null while it goes on.</returns>
        public PursuitOutcome? Step(CharacterCommands commands, PhysicsObj target, double now)
        {
            if (target == null)
                return PursuitOutcome.NoObject;

            // retail: CommandInterpreter::LoseControlToServer. The server moves the character, and the keys count for nothing until one is pressed.
            if (commands.ControlledByServer)
                return PursuitOutcome.Interrupted;

            var player = commands.Player;
            var place = player.Position;
            var goal = target.Position;
            var distance = place.Distance(goal);
            var gap = WorldPosition.CylinderDistance(player.GetRadius(), player.GetHeight(), place, target.GetRadius(), target.GetHeight(), goal);

            if (distance <= within || gap <= Touching)
            {
                LetGo(commands);
                isNear = true;

                return Follows ? null : PursuitOutcome.Done;
            }

            if (isNear && distance <= within + FollowSlack)
                return null;

            isNear = false;

            if (now >= deadline)
                return PursuitOutcome.TimedOut;

            if (turnsOnTheSpot)
            {
                if (player.IsMovingTo())
                    return null;

                turnsOnTheSpot = false;
            }

            var heading = place.Heading(goal);
            var aside = ToOneSide(heading - place.Frame.GetHeading());

            if (Math.Abs(aside) > (goesForward ? TurnOnTheSpotFrom : SteerFrom))
            {
                LetGo(commands);
                commands.TurnToHeading(heading, run: true);
                turnsOnTheSpot = true;

                return null;
            }

            if (!goesForward)
            {
                commands.HandleKeyboardCommand((uint)MotionCommand.WalkForward, true);
                goesForward = true;
                nearest = distance;
                nearestAt = now;
            }

            Steer(commands, aside);

            if (distance < nearest - Progress)
            {
                nearest = distance;
                nearestAt = now;
            }
            else if (!Follows && now - nearestAt >= HeldUpAfter)
                return PursuitOutcome.Blocked;

            return null;
        }

        /// <summary>
        /// Ends it: the keys it holds are let go, and whoever waits for it is told how it went.
        /// </summary>
        public void End(CharacterCommands commands, PursuitOutcome outcome)
        {
            LetGo(commands);
            completion.TrySetResult(outcome);
        }

        /// <summary>
        /// Ends it with the keys left as they are: the character is gone, or is about to be stopped altogether.
        /// </summary>
        public void Abandon(PursuitOutcome outcome)
        {
            completion.TrySetResult(outcome);
        }

        /// <summary>
        /// Holds the turn key of the side the object is on, and lets it go once the object is ahead again.
        /// </summary>
        /// <param name="aside">How far to one side the object is, in degrees: to the right if positive.</param>
        private void Steer(CharacterCommands commands, float aside)
        {
            var wanted = turnKey;

            if (Math.Abs(aside) > SteerFrom)
                wanted = aside > 0 ? MotionCommand.TurnRight : MotionCommand.TurnLeft;
            else if (Math.Abs(aside) < SteerUntil || (aside > 0) != (turnKey == MotionCommand.TurnRight))
                wanted = MotionCommand.Invalid;

            if (wanted == turnKey)
                return;

            if (turnKey != MotionCommand.Invalid)
                commands.HandleKeyboardCommand((uint)turnKey, false);

            if (wanted != MotionCommand.Invalid)
                commands.HandleKeyboardCommand((uint)wanted, true);

            turnKey = wanted;
        }

        private void LetGo(CharacterCommands commands)
        {
            if (turnKey != MotionCommand.Invalid)
            {
                commands.HandleKeyboardCommand((uint)turnKey, false);
                turnKey = MotionCommand.Invalid;
            }

            if (goesForward)
            {
                commands.HandleKeyboardCommand((uint)MotionCommand.WalkForward, false);
                goesForward = false;
            }
        }

        /// <summary>
        /// A difference between two headings as a turn of half a circle at most: to the right if positive, to the left if negative.
        /// </summary>
        private static float ToOneSide(float degrees)
        {
            degrees %= 360f;

            if (degrees > 180f)
                return degrees - 360f;

            return degrees < -180f ? degrees + 360f : degrees;
        }
    }
}
