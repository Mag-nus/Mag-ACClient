using System;
using System.Threading;
using System.Threading.Tasks;

using ACE.Entity.Enum;

using Mag_ACClient.Core.Networking;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// Has the character crouch, sit or lie down, and rest that way until it has recovered.
    /// Health and stamina come back faster the lower it is, and it is hit more easily. ACE: Creature.GetStanceMod, Player.GetDefenseStanceMod<para />
    /// The retail client leaves that to its player. What is sent is what it sends when its player does this.
    /// </summary>
    public sealed class Resting
    {
        private static readonly TimeSpan interval = TimeSpan.FromSeconds(0.25);

        // How long the server may take to put the weapon away.
        private static readonly TimeSpan putAwayTimeout = TimeSpan.FromSeconds(5);

        private readonly Motion motion;
        private readonly Combat combat;
        private readonly IdlePeace idlePeace;
        private readonly CharacterState character;
        private readonly MaximumVitals maximum;
        private readonly TimeProvider timeProvider;

        private int resting;
        private int attacks;

        internal Resting(Motion motion, Combat combat, IdlePeace idlePeace, CharacterState character, MaximumVitals maximum, TimeProvider timeProvider)
        {
            this.motion = motion;
            this.combat = combat;
            this.idlePeace = idlePeace;
            this.character = character;
            this.maximum = maximum;
            this.timeProvider = timeProvider;
        }

        /// <summary>
        /// Has the character crouch, sit down, lie down or get up.
        /// The retail client refuses all but the last in a combat mode, so the weapon is put away first. The next attack or spell draws it again.
        /// </summary>
        /// <param name="posture">As <see cref="Motion.TakePosture"/> takes it.</param>
        /// <returns>Null, or why not.</returns>
        public async Task<string> TakePostureAsync(MotionCommand posture, CancellationToken cancellationToken = default)
        {
            if (motion.Posture == posture)
                return null;

            if (posture != MotionCommand.Ready)
            {
                var refusal = idlePeace.PutAway();
                if (refusal != null)
                    return refusal;

                var start = timeProvider.GetTimestamp();

                while (!motion.IsAtPeace)
                {
                    if (timeProvider.GetElapsedTime(start) >= putAwayTimeout)
                        return "timed out";

                    await Task.Delay(TimeSpan.FromMilliseconds(50), timeProvider, cancellationToken).ConfigureAwait(false);
                }
            }

            if (motion.TakePosture(posture, out var error))
                return null;

            return error == WeenieError.None ? "the character isn't in the world" : error.ToString();
        }

        /// <summary>
        /// Has the character rest until it has recovered, and get up then, or as soon as it is attacked.
        /// It doesn't lie down at all when it has nothing to recover from.
        /// </summary>
        /// <param name="health">The part of its most health to rest for, from 0 to 1. 0 when that doesn't matter.</param>
        /// <param name="stamina">The same of its stamina.</param>
        /// <param name="mana">The same of its mana.</param>
        /// <returns>Null, or why it hasn't recovered.</returns>
        public async Task<string> RestAsync(double health, double stamina, double mana, MotionCommand posture, TimeSpan timeout, CancellationToken cancellationToken = default)
        {
            bool HasRecovered()
            {
                return Has(character.Health?.Current, maximum.Health, health) && Has(character.Stamina?.Current, maximum.Stamina, stamina)
                    && Has(character.Mana?.Current, maximum.Mana, mana);
            }

            if (HasRecovered())
                return null;

            Interlocked.Increment(ref resting);
            var attacksBefore = Volatile.Read(ref attacks);

            try
            {
                var refusal = await TakePostureAsync(posture, cancellationToken).ConfigureAwait(false);
                if (refusal != null)
                    return refusal;

                var start = timeProvider.GetTimestamp();

                while (!HasRecovered())
                {
                    if (character.Health?.Current == 0)
                        return "the character died";

                    if (Volatile.Read(ref attacks) != attacksBefore)
                        return "the character was attacked";

                    if (motion.Posture != posture)
                        return motion.Posture == null ? "the character isn't in the world" : "the character got up";

                    if (timeProvider.GetElapsedTime(start) >= timeout)
                        return "timed out";

                    await Task.Delay(interval, timeProvider, cancellationToken).ConfigureAwait(false);
                }

                return null;
            }
            finally
            {
                Interlocked.Decrement(ref resting);

                // On its way into a combat mode the server gets it up.
                if (motion.Posture == posture && combat.Mode == CombatMode.NonCombat)
                    motion.TakePosture(MotionCommand.Ready, out _);
            }
        }

        /// <summary>
        /// Takes note of attacks on the character while it rests.
        /// </summary>
        internal void Process(ArrivedMessage message)
        {
            if (Volatile.Read(ref resting) != 0 && HitTaken.IsAttack(message))
                Interlocked.Increment(ref attacks);
        }

        // A vital that isn't known hasn't recovered.
        private static bool Has(uint? current, uint? most, double part)
        {
            return part <= 0 || most > 0 && current >= Math.Floor(most.Value * part);
        }
    }
}
