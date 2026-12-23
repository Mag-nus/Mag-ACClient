using System;
using System.Threading;
using System.Threading.Tasks;

using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameActions;
using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.GameMessages;
using Mag_ACClient.Core.Networking;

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
    public sealed partial class Combat
    {
        private static readonly TaskCreationOptions async = TaskCreationOptions.RunContinuationsAsynchronously;

        // The places a weapon is held: melee, missile, held and two-handed. retail: CInvSlotModule's weaponReadySlot
        private const EquipMask WeaponSlot = (EquipMask)0x3500000;

        private readonly ClientSession session;
        private readonly ObjectTable objects;
        private readonly CharacterState character;
        private readonly TimeProvider timeProvider;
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
        private long commenceCount;
        private long doneCount;

        internal Combat(ClientSession session, ObjectTable objects, CharacterState character, TimeProvider timeProvider)
        {
            this.session = session;
            this.objects = objects;
            this.character = character;
            this.timeProvider = timeProvider;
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
        /// Whether an attack is currently auto-repeating.
        /// </summary>
        public bool IsRepeating
        {
            get
            {
                lock (gate)
                    return repeating;
            }
        }

        /// <summary>
        /// Retail ClientCombatSystem::ObjectIsAttackable (0x56B340): requires Creature type; allows FreePkStatus on
        /// either party; players require mutual PK or PKLite; non-players require Attackable and no owner whose pet they are.
        /// </summary>
        public static bool IsObjectAttackable(KnownObject target, uint playerId, ObjectDescriptionFlag playerFlags)
        {
            if (target == null || target.Id == 0 || target.Id == playerId)
                return false;

            if ((target.Weenie.Type & ItemType.Creature) == 0)
                return false;

            var targetFlags = target.Weenie.ObjectFlags;
            if ((playerFlags & ObjectDescriptionFlag.FreePkStatus) != 0 || (targetFlags & ObjectDescriptionFlag.FreePkStatus) != 0)
                return true;

            if ((targetFlags & ObjectDescriptionFlag.Player) != 0)
                return ((playerFlags & ObjectDescriptionFlag.PlayerKiller) != 0 && (targetFlags & ObjectDescriptionFlag.PlayerKiller) != 0)
                    || ((playerFlags & ObjectDescriptionFlag.PkLiteStatus) != 0 && (targetFlags & ObjectDescriptionFlag.PkLiteStatus) != 0);

            return (target.Weenie.PetOwnerId ?? 0) == 0 && (targetFlags & ObjectDescriptionFlag.Attackable) != 0;
        }

        public bool IsAttackable(uint targetId)
        {
            if (!objects.TryGet(targetId, out var target))
                return false;

            var playerFlags = objects.Player?.Weenie.ObjectFlags ?? ObjectDescriptionFlag.None;
            return IsObjectAttackable(target, objects.PlayerId, playerFlags);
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
                    return IsBusy;
            }
        }

        private bool IsBusy => pending != null || awaitingDone || repeating;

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
        /// Increments on each server CombatCommenceAttack (0x01B8) event.
        /// </summary>
        public long CommenceCount => Volatile.Read(ref commenceCount);

        /// <summary>
        /// Increments on each server AttackDone (0x01A7) event.
        /// </summary>
        public long DoneCount => Volatile.Read(ref doneCount);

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

            session.SendAction(new GameActionQueryHealth(objectId));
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
        /// Toggles between peace mode and the default combat mode for what the character wields.
        /// retail: ClientCombatSystem::ToggleCombatMode (`~` key and toolbar stance button)
        /// </summary>
        public string ToggleMode() => ToggleMode(waitsUntilReady: false);

        private string ToggleMode(bool waitsUntilReady)
        {
            if (Mode != CombatMode.NonCombat)
                return SetMode(CombatMode.NonCombat, waitsUntilReady);

            var target = GetDefaultMode();
            if (target == CombatMode.NonCombat)
            {
                string heldName = null;
                foreach (var item in objects.GetWielded(objects.PlayerId))
                    if ((item.WieldLocation & EquipMask.Held) != 0)
                        heldName = item.Name;
                return heldName != null
                    ? $"You can't enter combat mode while wielding the {heldName}"
                    : "You can't enter combat mode right now";
            }

            return SetMode(target, waitsUntilReady);
        }

        /// <summary>
        /// Changes the character's combat mode, and tells the server.
        /// Returns null, or what the retail client tells its player when it won't.
        /// The retail client also puts the change off while its character is still moving into place.
        /// This client sends at once, but for <see cref="RequestToggleMode"/>.
        /// retail: ClientCombatSystem::SetCombatMode
        /// </summary>
        public string SetMode(CombatMode newMode) => SetMode(newMode, waitsUntilReady: false);

        private string SetMode(CombatMode newMode, bool waitsUntilReady)
        {
            if (newMode != CombatMode.NonCombat && newMode != CombatMode.Melee && newMode != CombatMode.Missile && newMode != CombatMode.Magic)
                throw new ArgumentOutOfRangeException(nameof(newMode));

            var waits = waitsUntilReady && !IsReady(considerAttackingReady: false);

            lock (gate)
            {
                if (newMode == mode)
                    return null;

                if (!IsCompatible(newMode, out var weapon))
                    return $"You can't enter {Describe(newMode)} mode while wielding the {weapon}";

                if (session.IsTeleporting)
                    return "You can't enter combat mode while in portal space";

                if (waits)
                {
                    pendingMode = newMode;
                    return null;
                }

                repeating = false;
                ChangeMode(newMode);
            }

            session.SendAction(new GameActionChangeCombatMode(newMode));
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

                // retail: ClientCombatSystem::ObjectIsAttackable
                if (!IsAttackable(targetId))
                    return Task.FromResult(new AttackResult(AttackOutcome.Declined, WeenieError.None, 0, 0, "You must select a valid combat target before attacking"));

                // retail: an attack asked for while one is out waits for the answer. Here the caller is told, and asks again if it still wants to.
                if (IsBusy)
                    return Task.FromResult(new AttackResult(AttackOutcome.Busy, WeenieError.None, 0, 0, null));

                request = pending = new TaskCompletionSource<AttackResult>(async);
                awaitingDone = true;
                repeating = repeats;
                hits = 0;
                evaded = 0;
            }

            session.SendAction(new GameActionTargetedMeleeAttack(targetId, height, power));
            return request.Task;
        }

        /// <summary>
        /// Fires a targeted missile attack with full busy/auto-repeat tracking matching melee attacks.
        /// retail: ClientCombatSystem::ExecuteAttack -> GameActionTargetedMissileAttack (0x000A)
        /// </summary>
        public Task<AttackResult> FireMissileAsync(uint targetId, AttackHeight height = AttackHeight.Medium, float accuracyLevel = 0.5f)
        {
            if (!(accuracyLevel >= 0 && accuracyLevel <= 1))
                throw new ArgumentOutOfRangeException(nameof(accuracyLevel));

            TaskCompletionSource<AttackResult> request;
            var repeats = RepeatsAttacks;

            lock (gate)
            {
                if (mode != CombatMode.Missile)
                    return Task.FromResult(new AttackResult(AttackOutcome.Declined, WeenieError.None, 0, 0, "The character isn't in missile mode."));

                if (!IsAttackable(targetId))
                    return Task.FromResult(new AttackResult(AttackOutcome.Declined, WeenieError.None, 0, 0, "You must select a valid combat target before attacking"));

                if (IsBusy)
                    return Task.FromResult(new AttackResult(AttackOutcome.Busy, WeenieError.None, 0, 0, null));

                request = pending = new TaskCompletionSource<AttackResult>(async);
                awaitingDone = true;
                repeating = repeats;
                hits = 0;
                evaded = 0;
            }

            session.SendAction(new GameActionTargetedMissileAttack(targetId, height, accuracyLevel));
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
                if (!awaitingDone && !requestInProgress && !attackCommenced && !repeating)
                    return;

                repeating = false;

                if (buildInProgress && powerBarMode == PowerBarMode.Combat)
                    HidePowerBar();
            }

            session.SendAction(new GameActionCancelAttack());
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
                attackCommenced = false;
                repeating = false;
                ForgetAttackRequest();
            }

            request?.TrySetResult(new AttackResult(AttackOutcome.Done, WeenieError.None, landed + missed, landed, null));
        }

        /// <summary>
        /// Takes the server's word on attacks and on the character's mode.
        /// </summary>
        internal void Process(ArrivedMessage message)
        {
            // retail: ClientCombatSystem::OnQualityChanged takes the server's mode without sending anything back.
            if (message.Opcode == (uint)GameMessageOpcode.PrivateUpdatePropertyInt)
            {
                if (message.TryRead(out GameMessagePrivateUpdatePropertyInt update) && update.Property == PropertyInt.CombatMode)
                {
                    var told = (CombatMode)update.Value;

                    lock (gate)
                    {
                        if (told == CombatMode.NonCombat || told == CombatMode.Melee || told == CombatMode.Missile || told == CombatMode.Magic)
                            ChangeMode(told);
                    }
                }

                return;
            }

            switch (message.EventType())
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

                case GameEventType.CombatCommenceAttack:
                    lock (gate)
                    {
                        awaitingDone = true;
                        ShowCommencedAttack();
                    }
                    Interlocked.Increment(ref commenceCount);
                    break;

                case GameEventType.AttackDone:
                    if (message.TryReadEvent(out GameEventAttackDone done))
                        OnAttackDone(done.Error);

                    break;

                // retail: ClientCommunicationSystem::HandleFailureEvent
                case GameEventType.WeenieError:
                    if (message.TryReadEvent(out GameEventWeenieError failure) && failure.Error is WeenieError.MotionFailure or WeenieError.ActionCancelled
                        or WeenieError.YouAreTooTiredToDoThat or WeenieError.NoMtableData or WeenieError.YouAreTooFatiguedToAttack && IsRepeatAttackInProgress)
                        CancelAttack();

                    break;

                case GameEventType.UpdateHealth:
                    if (message.TryReadEvent(out GameEventUpdateHealth health))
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
                pendingMode = null;
                usesAdvancedMode = false;
                requestedHeight = AttackHeight.Medium;
                requestedPower = 0f;
                desiredPower = 0.5f;
                selectedId = 0;
                selectedHealth = null;
                kills = 0;
                commenceCount = 0;
                doneCount = 0;
            }
        }

        /// <summary>
        /// retail: ClientCombatSystem::HandleAttackDoneEvent
        /// </summary>
        private void OnAttackDone(WeenieError error)
        {
            Interlocked.Increment(ref doneCount);
            TaskCompletionSource<AttackResult> request;
            bool cancel;
            int landed;
            int missed;
            var repeats = RepeatsAttacks;
            bool isRequested;

            lock (gate)
            {
                awaitingDone = false;
                attackCommenced = false;
                isRequested = pending == null;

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
                session.SendAction(new GameActionCancelAttack());

            ContinueAttackRequest(isRequested);
            request?.TrySetResult(new AttackResult(AttackOutcome.Done, error, landed + missed, landed, null));
        }

        /// <summary>
        /// Sends a CastTargetedSpell (0x004A) or CastUntargetedSpell (0x0048) game action.
        /// </summary>
        public void CastSpell(uint spellId, uint targetId = 0)
        {
            if (targetId != 0)
                session.SendAction(new GameActionCastTargetedSpell(targetId, spellId));
            else
                session.SendAction(new GameActionCastUntargetedSpell(spellId));
        }

        /// <summary>
        /// The caller holds the gate.
        /// </summary>
        private void ChangeMode(CombatMode newMode)
        {
            if (newMode == mode)
                return;

            mode = newMode;
            // As in the retail client, the option counts from the next change of mode.
            usesAdvancedMode = character.HasOption(CharacterOptions1.AdvancedCombatUI);

            // The key that is held no longer attacks, so letting go of it wouldn't end the request.
            if (!IsAttackMode(newMode))
                ForgetAttackRequest();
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
