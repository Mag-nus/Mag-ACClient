using System;
using System.Buffers.Binary;
using System.Threading;
using System.Threading.Tasks;

using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Client;
using ACE.Networking.Client.Messages;
using ACE.Networking.Common.GameAction;
using ACE.Networking.Common.GameEvent;
using ACE.Networking.Common.GameMessages;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// The character's combat mode and its melee attacks.
    /// The client changes its own mode at once and tells the server, without waiting to be told it may.
    /// One attack is out at a time: the server reports each blow as it lands or is evaded, and says when the attack is over.
    /// A character set to repeat its attacks is kept attacking by the server, which reports each blow, and the attack is over when the server
    /// reports an error or the client cancels.
    /// Missile and magic attacks aren't here yet.
    /// retail: ClientCombatSystem
    /// </summary>
    public sealed class Combat
    {
        private static readonly TaskCreationOptions async = TaskCreationOptions.RunContinuationsAsynchronously;

        // The places a weapon is held: melee, missile, held and two-handed. retail: CInvSlotModule's weaponReadySlot
        private const EquipMask WeaponSlot = (EquipMask)0x3500000;

        private readonly ClientSession session;
        private readonly ObjectTable objects;
        private readonly CharacterState character;
        private readonly Lock gate = new Lock();

        private CombatMode mode = CombatMode.NonCombat;
        private TaskCompletionSource<AttackResult> pending;
        private bool awaitingDone;
        private bool repeating;
        private int hits;
        private int evaded;
        private uint selectedId;
        private float? selectedHealth;
        private int kills;

        internal Combat(ClientSession session, ObjectTable objects, CharacterState character)
        {
            this.session = session;
            this.objects = objects;
            this.character = character;
        }

        /// <summary>
        /// The mode the character is in: what the client last set, or the server last said.
        /// </summary>
        public CombatMode Mode
        {
            get
            {
                lock (gate)
                    return mode;
            }
        }

        /// <summary>
        /// Whether the character's options have it repeat its attacks, which decides when an attack is over.
        /// Like the retail client, this reads the option each time it matters, so a change made during an attack counts when the server next
        /// says a blow is done.
        /// retail: PlayerModule::AutoRepeatAttack
        /// </summary>
        public bool RepeatsAttacks => character.HasOption(CharacterOptions1.AutoRepeatAttack);

        /// <summary>
        /// Whether an attack is waiting for the server to say it is over, so that another wouldn't be sent.
        /// </summary>
        public bool IsAttackPending
        {
            get
            {
                lock (gate)
                    return pending != null;
            }
        }

        /// <summary>
        /// Whether an attack has been sent that the server hasn't yet said is done, which is when the retail client moves and uses no item.
        /// For a character that repeats its attacks that is only until the first blow is over, though the attack goes on.
        /// retail: ACCWeenieObject::attackInProgress
        /// </summary>
        public bool IsAttackInProgress
        {
            get
            {
                lock (gate)
                    return awaitingDone;
            }
        }

        /// <summary>
        /// How many blows the server has reported on in the attack that is out, landed or evaded: a sign that the attack is going on.
        /// </summary>
        public int BlowsSoFar
        {
            get
            {
                lock (gate)
                    return hits + evaded;
            }
        }

        /// <summary>
        /// How many times the server has told the character that it killed something, since it entered the world.
        /// A weapon that strikes several creatures at once can kill ones the character wasn't attacking.
        /// retail: ClientCombatSystem::HandleVictimNotificationEvent, for the killer's notification
        /// </summary>
        public int Kills => Volatile.Read(ref kills);

        /// <summary>
        /// The creature the client last asked the server to keep it told about, or 0.
        /// </summary>
        public uint SelectedId
        {
            get
            {
                lock (gate)
                    return selectedId;
            }
        }

        /// <summary>
        /// The part of its health the selected creature has left, from 0 to 1, or null if the server hasn't said since it was selected.
        /// </summary>
        public float? SelectedHealth
        {
            get
            {
                lock (gate)
                    return selectedHealth;
            }
        }

        /// <summary>
        /// Selects a creature, as the retail client's player does by clicking on one: the server is asked for its health, and goes on sending it
        /// as it changes. Selecting nothing, with 0, tells the server to stop.
        /// retail: gmToolbarUI::HandleSelectionChanged
        /// </summary>
        public void Select(uint objectId)
        {
            lock (gate)
            {
                if (objectId == selectedId)
                    return;

                selectedId = objectId;
                selectedHealth = null;
            }

            session.SendGameAction(GameActionType.QueryHealth, CombatMessages.QueryHealth(objectId));
        }

        /// <summary>
        /// The mode the retail client goes into when its player toggles combat on, which depends on what the character wields.
        /// It is <see cref="CombatMode.NonCombat"/> when the thing held is no weapon.
        /// retail: ClientCombatSystem::GetDefaultCombatMode
        /// </summary>
        public CombatMode GetDefaultMode()
        {
            KnownObject held = null;

            foreach (var item in objects.GetWielded(objects.PlayerId))
            {
                // Melee, missile and two-handed weapons come before anything merely held.
                if ((item.WieldLocation & (EquipMask)0x2500000) != 0)
                    return item.Weenie.CombatUse == CombatUse.Missile ? CombatMode.Missile : CombatMode.Melee;

                if ((item.WieldLocation & EquipMask.Held) != 0)
                    held = item;
            }

            if (held == null)
                return CombatMode.Melee;

            return (held.Weenie.Type & ItemType.Caster) != 0 ? CombatMode.Magic : CombatMode.NonCombat;
        }

        /// <summary>
        /// Changes the character's combat mode, and tells the server.
        /// Returns null, or what the retail client tells its player when it won't.
        /// The retail client also puts the change off while its character is still moving into place.
        /// This client doesn't animate, and sends at once.
        /// retail: ClientCombatSystem::SetCombatMode
        /// </summary>
        public string SetMode(CombatMode newMode)
        {
            if (newMode != CombatMode.NonCombat && newMode != CombatMode.Melee && newMode != CombatMode.Missile && newMode != CombatMode.Magic)
                throw new ArgumentOutOfRangeException(nameof(newMode));

            lock (gate)
            {
                if (newMode == mode)
                    return null;

                if (!IsCompatible(newMode, out var weapon))
                    return $"You can't enter {Describe(newMode)} mode while wielding the {weapon}";

                if (session.IsTeleporting)
                    return "You can't enter combat mode while in portal space";

                mode = newMode;
            }

            session.SendGameAction(GameActionType.ChangeCombatMode, CombatMessages.ChangeCombatMode(newMode));
            return null;
        }

        /// <summary>
        /// Attacks a creature with what the character wields, in melee mode.
        /// The task is done when the attack is over: for a character that repeats its attacks, when the server ends it with an error or it is
        /// cancelled; for one that doesn't, after the one blow.
        /// retail: ClientCombatSystem::ExecuteAttack
        /// </summary>
        /// <param name="power">How far the power bar is let fill, from 0 to 1. The retail client's is set to half until its player moves it.</param>
        public Task<AttackResult> AttackAsync(uint targetId, AttackHeight height = AttackHeight.Medium, float power = 0.5f)
        {
            if (!(power >= 0 && power <= 1))
                throw new ArgumentOutOfRangeException(nameof(power));

            TaskCompletionSource<AttackResult> request;
            var repeats = RepeatsAttacks;

            lock (gate)
            {
                // retail: the attack keys do nothing outside melee and missile mode.
                if (mode != CombatMode.Melee)
                    return Task.FromResult(new AttackResult(AttackOutcome.Declined, WeenieError.None, 0, 0, "The character isn't in melee mode."));

                // retail: ClientCombatSystem::StartAttackRequest, for a target that isn't a creature
                if (!objects.TryGet(targetId, out var target) || (target.Weenie.Type & ItemType.Creature) == 0)
                    return Task.FromResult(new AttackResult(AttackOutcome.Declined, WeenieError.None, 0, 0, "You must select a valid combat target before attacking"));

                // retail: an attack asked for while one is out waits for the answer. Here the caller is told, and asks again if it still wants to.
                if (pending != null)
                    return Task.FromResult(new AttackResult(AttackOutcome.Busy, WeenieError.None, 0, 0, null));

                request = pending = new TaskCompletionSource<AttackResult>(async);
                awaitingDone = true;
                repeating = repeats;
                hits = 0;
                evaded = 0;
            }

            session.SendGameAction(GameActionType.TargetedMeleeAttack, CombatMessages.TargetedMeleeAttack(targetId, height, power));
            return request.Task;
        }

        /// <summary>
        /// Tells the server to stop the character's attack, as the retail client does when its player moves off or presses Escape.
        /// The attack that is out is over when the server next says so.
        /// retail: ClientCombatSystem::AbortAutomaticAttack
        /// </summary>
        public void CancelAttack()
        {
            lock (gate)
            {
                if (pending == null && !repeating)
                    return;

                repeating = false;
            }

            session.SendGameAction(GameActionType.CancelAttack);
        }

        /// <summary>
        /// Gives up on the attack that is out without waiting for the server, which is for a server that never says it is over.
        /// </summary>
        public void AbandonAttack()
        {
            TaskCompletionSource<AttackResult> request;
            int landed;
            int missed;

            lock (gate)
            {
                request = pending;
                landed = hits;
                missed = evaded;
                pending = null;
                awaitingDone = false;
                repeating = false;
            }

            request?.TrySetResult(new AttackResult(AttackOutcome.Done, WeenieError.None, landed + missed, landed, null));
        }

        /// <summary>
        /// Takes the server's word on attacks and on the character's mode.
        /// </summary>
        internal void Process(InboundMessage message)
        {
            var data = message.Data.Span;

            // retail: ClientCombatSystem::OnQualityChanged takes the server's mode without sending anything back.
            if (message.Opcode == (uint)GameMessageOpcode.PrivateUpdatePropertyInt)
            {
                if (PropertyUpdate.TryParse(data, out var update) && !update.IsRemoval && update.Property == (uint)PropertyInt.CombatMode)
                {
                    var told = (CombatMode)update.Integer;

                    lock (gate)
                    {
                        if (told == CombatMode.NonCombat || told == CombatMode.Melee || told == CombatMode.Missile || told == CombatMode.Magic)
                            mode = told;
                    }
                }

                return;
            }

            if (message.Opcode != (uint)GameMessageOpcode.GameEvent || data.Length < 16)
                return;

            switch ((GameEventType)BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(12)))
            {
                // Each blow of the character's is reported as one of these two. They are counted, and not read: the text is for the player.
                // The server's word that a blow begins isn't a count of blows: ACE sends it only for the blows after the first.
                // retail: ClientCombatSystem::HandleAttackerNotificationEvent, HandleEvasionAttackerNotificationEvent
                case GameEventType.AttackerNotification:
                    lock (gate)
                    {
                        if (pending != null)
                            hits++;
                    }

                    break;

                case GameEventType.KillerNotification:
                    Interlocked.Increment(ref kills);
                    break;

                case GameEventType.EvasionAttackerNotification:
                    lock (gate)
                    {
                        if (pending != null)
                            evaded++;
                    }

                    break;

                case GameEventType.AttackDone:
                    if (AttackDone.TryParse(data, out var done))
                        OnAttackDone(done.Error);

                    break;

                case GameEventType.UpdateHealth:
                    if (HealthUpdate.TryParse(data, out var health))
                    {
                        lock (gate)
                        {
                            if (health.ObjectId == selectedId)
                                selectedHealth = health.Health;
                        }
                    }

                    break;
            }
        }

        /// <summary>
        /// Ends what belongs to a stay in the world that is over.
        /// </summary>
        internal void Reset()
        {
            AbandonAttack();

            lock (gate)
            {
                mode = CombatMode.NonCombat;
                selectedId = 0;
                selectedHealth = null;
                kills = 0;
            }
        }

        /// <summary>
        /// retail: ClientCombatSystem::HandleAttackDoneEvent
        /// </summary>
        private void OnAttackDone(WeenieError error)
        {
            TaskCompletionSource<AttackResult> request;
            bool cancel;
            int landed;
            int missed;
            var repeats = RepeatsAttacks;

            lock (gate)
            {
                awaitingDone = false;

                // An error ends a repeating attack, and the retail client then tells the server to stop.
                cancel = error != WeenieError.None && repeating;

                // A character whose option was turned off during the attack isn't kept attacking, and nothing is sent for that.
                if (cancel || !repeats)
                    repeating = false;

                // Without an error a repeating attack goes on: the server begins the next blow by itself.
                landed = hits;
                missed = evaded;

                if (repeating || pending == null)
                {
                    request = null;
                }
                else
                {
                    request = pending;
                    pending = null;
                }
            }

            if (cancel)
                session.SendGameAction(GameActionType.CancelAttack);

            request?.TrySetResult(new AttackResult(AttackOutcome.Done, error, landed + missed, landed, null));
        }

        /// <summary>
        /// Sends a CastTargetedSpell (0x004A) or CastUntargetedSpell (0x0048) game action.
        /// </summary>
        public void CastSpell(uint spellId, uint targetId = 0)
        {
            if (targetId != 0)
            {
                Span<byte> payload = stackalloc byte[8];
                BinaryPrimitives.WriteUInt32LittleEndian(payload.Slice(0, 4), targetId);
                BinaryPrimitives.WriteUInt32LittleEndian(payload.Slice(4, 4), spellId);
                session.SendGameAction(GameActionType.CastTargetedSpell, payload);
            }
            else
            {
                Span<byte> payload = stackalloc byte[4];
                BinaryPrimitives.WriteUInt32LittleEndian(payload, spellId);
                session.SendGameAction(GameActionType.CastUntargetedSpell, payload);
            }
        }

        /// <summary>
        /// Sends a TargetedMissileAttack (0x000A) game action with attack height and accuracy bar level (0..1).
        /// </summary>
        public void FireMissile(uint targetId, AttackHeight height = AttackHeight.Medium, float accuracyLevel = 1.0f)
        {
            Span<byte> payload = stackalloc byte[12];
            BinaryPrimitives.WriteUInt32LittleEndian(payload.Slice(0, 4), targetId);
            BinaryPrimitives.WriteUInt32LittleEndian(payload.Slice(4, 4), (uint)height);
            BinaryPrimitives.WriteSingleLittleEndian(payload.Slice(8, 4), Math.Clamp(accuracyLevel, 0f, 1f));
            session.SendGameAction(GameActionType.TargetedMissileAttack, payload);
        }

        /// <summary>
        /// Whether the retail client lets its player into a mode with what the character wields.
        /// retail: ClientCombatSystem::CompatibleCombatMode
        /// </summary>
        private bool IsCompatible(CombatMode wanted, out string weapon)
        {
            EquipMask worn = 0;
            weapon = null;

            foreach (var item in objects.GetWielded(objects.PlayerId))
            {
                worn |= item.WieldLocation;

                if ((item.WieldLocation & WeaponSlot) != 0)
                    weapon = item.Name;
            }

            switch (wanted)
            {
                case CombatMode.Missile:
                    return (worn & EquipMask.MissileWeapon) != 0;

                case CombatMode.Magic:
                    return (worn & EquipMask.Held) != 0;

                case CombatMode.Melee:
                    return (worn & (EquipMask.MeleeWeapon | EquipMask.TwoHanded)) != 0 || (worn & WeaponSlot) == 0;

                default:
                    return true;
            }
        }

        private static string Describe(CombatMode combatMode)
        {
            switch (combatMode)
            {
                case CombatMode.Melee:
                    return "melee";

                case CombatMode.Missile:
                    return "missile";

                case CombatMode.Magic:
                    return "magic";

                default:
                    return "peace";
            }
        }
    }
}
