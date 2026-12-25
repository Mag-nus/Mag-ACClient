using System;
using System.Threading;
using System.Threading.Tasks;

using ACE.Entity.Enum;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.GameMessages;

using Mag_ACClient.Core.Networking;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// Puts the character's weapon away when nothing has gone on for a while, and has it drawn again for the next attack or spell.
    /// Health and stamina come back faster in peace mode. ACE: Creature.GetStanceMod<para />
    /// The retail client leaves that to its player. What is sent is what it sends when its player changes the mode.
    /// </summary>
    public sealed class IdlePeace
    {
        private static readonly TimeSpan interval = TimeSpan.FromSeconds(0.5);

        // An attack made before the weapon is drawn is refused by the server.
        private static readonly TimeSpan drawTime = TimeSpan.FromSeconds(2);

        private readonly Combat combat;
        private readonly ItemUse itemUse;
        private readonly TimeProvider timeProvider;
        private readonly Lock gate = new Lock();

        private TimeSpan? after;
        private ITimer timer;
        private long lastActive;
        private CombatMode lastMode;
        private CombatMode putAway;
        private bool isDrawing;

        internal IdlePeace(Combat combat, ItemUse itemUse, TimeProvider timeProvider)
        {
            this.combat = combat;
            this.itemUse = itemUse;
            this.timeProvider = timeProvider;
        }

        /// <summary>
        /// How long the character is to have neither attacked, cast nor been attacked before it goes into peace mode, or null to leave its mode
        /// alone.
        /// It is null for each character that enters the world.
        /// </summary>
        public TimeSpan? After
        {
            get
            {
                lock (gate)
                    return after;
            }
            set
            {
                lock (gate)
                {
                    after = value;
                    lastActive = timeProvider.GetTimestamp();
                    timer?.Dispose();
                    timer = value == null ? null : timeProvider.CreateTimer(Check, null, interval, interval);

                    if (value == null)
                        putAway = default;
                }
            }
        }

        /// <summary>
        /// Goes back into the mode the character was in before it was put at peace here, and waits until its weapon is drawn.
        /// It does nothing when the character is in any other mode by now, or went into peace mode for another reason.
        /// </summary>
        /// <returns>Null, or why the retail client won't change the mode.</returns>
        public async Task<string> TakeUpAsync(CancellationToken cancellationToken = default)
        {
            CombatMode wanted;

            lock (gate)
            {
                lastActive = timeProvider.GetTimestamp();
                wanted = putAway;
                putAway = default;
            }

            if (wanted == default || combat.Mode != CombatMode.NonCombat)
                return null;

            var refusal = combat.SetMode(wanted);
            if (refusal != null)
                return refusal;

            // A missile attack waits by itself until the character is ready to shoot.
            if (wanted == CombatMode.Missile)
                return null;

            // Drawing it isn't idling, however short a time that is.
            lock (gate)
                isDrawing = true;

            try
            {
                await Task.Delay(drawTime, timeProvider, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                lock (gate)
                {
                    isDrawing = false;
                    lastActive = timeProvider.GetTimestamp();
                }
            }

            return null;
        }

        /// <summary>
        /// Somebody has chosen the character's mode, and it isn't to be changed back.
        /// </summary>
        public void Forget()
        {
            lock (gate)
                putAway = default;
        }

        /// <summary>
        /// Takes note of attacks on the character.
        /// </summary>
        internal void Process(ArrivedMessage message)
        {
            if (After == null)
                return;

            if (message.EventType() == GameEventType.EvasionDefenderNotification || HitTaken.TryRead(message, out _) || IsResisted(message))
            {
                lock (gate)
                    lastActive = timeProvider.GetTimestamp();
            }
        }

        internal void Reset()
        {
            After = null;
        }

        // "You resist the spell cast by Drudge Sneaker"
        private static bool IsResisted(ArrivedMessage message)
        {
            return message.Opcode == (uint)GameMessageOpcode.ServerMessage && message.TryRead(out GameMessageServerMessage line)
                && line.Text != null && line.Text.StartsWith("You resist the spell cast by ", StringComparison.Ordinal);
        }

        private void Check(object state)
        {
            var mode = combat.Mode;
            var isBusy = combat.IsAttackPending || combat.IsAttackInProgress || itemUse.IsCastPending;

            lock (gate)
            {
                if (after == null)
                    return;

                if (isBusy || isDrawing || mode != lastMode)
                    lastActive = timeProvider.GetTimestamp();

                lastMode = mode;

                if (mode == CombatMode.NonCombat || timeProvider.GetElapsedTime(lastActive) < after)
                    return;

                putAway = mode;
            }

            try
            {
                combat.SetMode(CombatMode.NonCombat);
            }
            catch (InvalidOperationException)
            {
                // The connection closed first.
            }
        }
    }
}
