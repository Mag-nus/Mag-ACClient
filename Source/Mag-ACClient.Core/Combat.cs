using System;
using System.Threading;
using System.Threading.Tasks;

using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameActions;
using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.GameMessages;

using Mag_ACClient.Core.Movement;
using Mag_ACClient.Core.Networking;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// The character's combat mode, and its melee and missile attacks.
    /// The client changes its own mode at once and tells the server, without waiting to be told it may.
    /// One attack is out at a time: the server reports each blow as it lands or is evaded, and says when the attack is over.
    /// A character set to repeat its attacks is kept attacking by the server, which reports each blow, and the attack is over when the server
    /// reports an error or the client cancels.
    /// Spells are cast by <see cref="Spellcasting"/>.
    /// retail: ClientCombatSystem
    /// </summary>
    public sealed partial class Combat
    {
        private static readonly TaskCreationOptions async = TaskCreationOptions.RunContinuationsAsynchronously;

        // The retail client looks at each frame whether its character is ready to shoot.
        private static readonly TimeSpan readinessPoll = TimeSpan.FromMilliseconds(25);

        // A draw or a reload takes a second or two. The retail client waits as long as its player holds the key.
        private static readonly TimeSpan mostUntilReady = TimeSpan.FromSeconds(10);

        // How long a change of mode waits for the character to be ready for it, and for the server to show the character's new stance.
        private static readonly TimeSpan mostUntilInPosition = TimeSpan.FromSeconds(3);
        private static readonly TimeSpan mostUntilShown = TimeSpan.FromSeconds(1);

        // In the retail captures 99% of missiles were reported within 1.9 seconds of their launch.
        private static readonly TimeSpan mostInFlight = TimeSpan.FromSeconds(3);

        private const string OutOfAmmunition = "You are out of ammunition!";
        private const string NoTarget = "You must select a valid combat target before attacking";
        private const string OutOfReach = "The target is out of reach";

        private readonly ClientSession session;
        private readonly ObjectTable objects;
        private readonly CharacterState character;
        private readonly CharacterWorld world;
        private readonly TimeProvider timeProvider;

        // The world calls this class with its own lock held, so the world is never called with this one held.
        private readonly Lock gate = new Lock();

        private CombatMode mode = CombatMode.NonCombat;

        // When a change of mode was sent that the server hasn't shown the character's stance for yet.
        private long? stanceAwaitedSince;

        private Attack pending;
        private bool awaitingDone;
        private bool repeating;
        private uint selectedId;
        private float? selectedHealth;
        private float? selectedMana;
        private int kills;
        private long commenceCount;
        private long doneCount;

        /// <param name="world">The world the character moves in, or null without the dat files.</param>
        internal Combat(ClientSession session, ObjectTable objects, CharacterState character, CharacterWorld world, TimeProvider timeProvider)
        {
            this.session = session;
            this.objects = objects;
            this.character = character;
            this.world = world;
            this.timeProvider = timeProvider;
        }

        /// <summary>
        /// What the server reports of a blow or a missile.
        /// </summary>
        private enum Report
        {
            Landed,
            Evaded,
            HitSomethingElse,
        }

        /// <summary>
        /// An attack somebody waits for. All but the request is read and written with the lock held.
        /// </summary>
        private sealed class Attack
        {
            public readonly TaskCompletionSource<AttackResult> Request = new TaskCompletionSource<AttackResult>(async);

            public bool IsMissile;

            // The creature the character doesn't go to, or 0 if it does.
            public uint HeldAgainst;

            // The server would have had to move the character.
            public bool IsOutOfReach;

            public bool IsCancelled;

            // An attack is sent once the bar has filled.
            public bool IsSent;

            // What the server ended it with, while a missile is still on its way.
            public WeenieError? DoneWith;

            // Why the server is about to end it.
            public WeenieError Reason;

            public int Shots;
            public int Hits;
            public int Evaded;
            public int Misses;

            public bool HasMissileInFlight => IsMissile && Shots > Hits + Evaded + Misses;

            public void Finish()
            {
                var error = DoneWith ?? WeenieError.None;
                if (Reason != WeenieError.None && (error == WeenieError.None || error == WeenieError.ActionCancelled))
                    error = Reason;

                Request.TrySetResult(new AttackResult(AttackOutcome.Done, error, Hits + Evaded, Hits, Misses, IsOutOfReach ? OutOfReach : null)
                {
                    IsCancelled = IsCancelled,
                });
            }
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
        /// Whether a character with these flags may attack something other than itself.
        /// </summary>
        public static bool IsObjectAttackable(KnownObject target, uint playerId, ObjectDescriptionFlag playerFlags) =>
            target != null && target.Id != 0 && target.Id != playerId && CombatRules.IsAttackable(target, playerFlags);

        public bool IsAttackable(uint targetId) => CombatRules.IsAttackable(objects, targetId);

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
        /// Whether an attack has been asked for that hasn't been sent, as its power bar is still filling.
        /// </summary>
        public bool IsAttackCharging
        {
            get
            {
                lock (gate)
                    return pending != null && !pending.IsSent || requestInProgress && buildInProgress;
            }
        }

        /// <summary>
        /// Whether the server has said that a blow began, and not yet that it is done. The retail client shows its busy cursor then,
        /// and moves and uses no item.
        /// An attack asked for with <see cref="AttackAsync"/>, by a script or a mod, counts already from when it is sent.
        /// retail: ACCWeenieObject::attackInProgress
        /// </summary>
        public bool IsAttackInProgress
        {
            get
            {
                lock (gate)
                    return attackCommenced || awaitingDone && pending != null;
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
                    return pending == null ? 0 : pending.Hits + pending.Evaded;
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
        /// Raised with the object that has been selected, or 0 when none is any more. No lock of this class is held.
        /// </summary>
        internal event Action<uint> SelectionChanged;

        /// <summary>
        /// The object that is selected, or 0.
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
        /// Whether a creature is too far off to be struck from where the character stands.
        /// It is false when that isn't known, as without the dat files.
        /// </summary>
        public bool IsOutOfReach(uint targetId)
        {
            return world?.GetGapTo(targetId) > CombatRules.MeleeReach;
        }

        /// <summary>
        /// The part of its mana the selected item has left, from 0 to 1, or null if the server hasn't said, as for one that holds none.
        /// </summary>
        public float? SelectedMana
        {
            get
            {
                lock (gate)
                    return selectedMana;
            }
        }

        /// <summary>
        /// Selects an object, as the retail client's player does by clicking on one.
        /// The server is asked for the health of a player, a pet or something the character may attack, and goes on sending it as it changes.
        /// Of an item that the character carries it is asked for the mana.
        /// Selecting something else, or nothing with 0, tells the server to stop, if it had answered.
        /// retail: ACCWeenieObject::SetSelectedObject, gmToolbarUI::HandleSelectionChanged
        /// </summary>
        public void Select(uint objectId)
        {
            bool hadHealth;
            bool hadMana;

            lock (gate)
            {
                if (objectId == selectedId)
                    return;

                hadHealth = selectedHealth != null;
                hadMana = selectedMana != null;
                selectedId = objectId;
                selectedHealth = null;
                selectedMana = null;
            }

            if (hadHealth)
                session.QueueAction(new GameActionQueryHealth(0));

            if (hadMana)
                session.QueueAction(new GameActionQueryItemMana(0));

            // The retail client shows how many there are of a stack, and asks nothing.
            if (objectId != 0 && objects.TryGet(objectId, out var known) && known.StackSize <= 1)
            {
                if ((known.Weenie.ObjectFlags & ObjectDescriptionFlag.Player) != 0 || (known.Weenie.PetOwnerId ?? 0) != 0 || CombatRules.IsAttackable(objects, objectId))
                    session.QueueAction(new GameActionQueryHealth(objectId));
                else if (objects.IsOwnedByPlayer(objectId))
                    session.QueueAction(new GameActionQueryItemMana(objectId));
            }

            session.FlushQueued();
            SelectionChanged?.Invoke(objectId);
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
                        heldName = item.AppropriateName;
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
        /// This client sends at once, but for <see cref="RequestToggleMode"/>. <see cref="SetModeAsync"/> waits until the character is ready.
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

                // With nothing wielded the retail client does nothing and says nothing. Whoever asks here is told.
                if (!IsCompatible(newMode, out var weapon))
                    return $"You can't enter {Describe(newMode)} mode " + (weapon == null ? "with no weapon for it" : $"while wielding the {weapon}");

                if (session.IsTeleporting)
                    return "You can't enter combat mode while in portal space";

                if (waits)
                {
                    pendingMode = newMode;
                    return null;
                }

                repeating = false;
                ChangeMode(newMode);
                stanceAwaitedSince = timeProvider.GetTimestamp();
            }

            session.SendAction(new GameActionChangeCombatMode(newMode));
            return null;
        }

        /// <summary>
        /// Changes the character's combat mode once it stands ready: after another change, a cast or a shot it first moves into its stance.
        /// ACE puts a change that comes sooner off, and breaks off a spell that has been begun meanwhile.
        /// Returns null, or what the retail client tells its player when it won't.
        /// retail: ClientCombatSystem::SetCombatMode, PlayerInReadyPosition, UseTime
        /// </summary>
        public async Task<string> SetModeAsync(CombatMode newMode, CancellationToken cancellationToken = default)
        {
            var began = timeProvider.GetTimestamp();

            while (Mode != newMode && !IsInPosition() && timeProvider.GetElapsedTime(began) < mostUntilInPosition)
                await Task.Delay(readinessPoll, timeProvider, cancellationToken).ConfigureAwait(false);

            return SetMode(newMode);
        }

        /// <summary>
        /// Waits until the server has shown the character in the stance of its mode, which it does at once when nothing holds the change up.
        /// </summary>
        internal async Task WhenStanceIsShownAsync(CancellationToken cancellationToken)
        {
            while (IsStanceAwaited())
                await Task.Delay(readinessPoll, timeProvider, cancellationToken).ConfigureAwait(false);
        }

        private bool IsInPosition()
        {
            return !IsStanceAwaited() && (world == null || !world.Read(body => body.MotionsPending()));
        }

        private bool IsStanceAwaited()
        {
            lock (gate)
                return stanceAwaitedSince is long since && timeProvider.GetElapsedTime(since) < mostUntilShown;
        }

        private void NoteStance(ArrivedMessage message)
        {
            lock (gate)
            {
                if (stanceAwaitedSince == null)
                    return;
            }

            if (!message.TryRead(out GameMessageMovementEvent moved) || moved.ObjectId != objects.PlayerId)
                return;

            lock (gate)
            {
                if ((moved.Movement.CurrentStyle == MotionStance.NonCombat) == (mode == CombatMode.NonCombat))
                    stanceAwaitedSince = null;
            }
        }

        /// <summary>
        /// Attacks a creature with what the character wields, in melee or missile mode.
        /// The task is done when the attack is over: for a character that repeats its attacks, when the server ends it with an error or it is
        /// cancelled; for one that doesn't, after the one blow or shot.
        /// The character stops first, and the attack is sent once the power bar has filled.
        /// For a missile attack the bar begins to fill only when the character stands ready to shoot.
        /// retail: ClientCombatSystem::StartAttackRequest, ClientCombatSystem::UseTime, ClientCombatSystem::ExecuteAttack
        /// </summary>
        /// <param name="power">
        /// How far the power bar is let fill, from 0 to 1, which is the accuracy of a missile attack. A full bar takes a second.
        /// The retail client's is set to half until its player moves it.
        /// </param>
        /// <param name="chases">
        /// Whether the character goes to its target in melee: the server runs it to one out of reach, and each blow draws it up to the target.
        /// Otherwise it stays where it is and only turns, which is this client's own: the retail client's character always goes.
        /// </param>
        public Task<AttackResult> AttackAsync(uint targetId, AttackHeight height = AttackHeight.Medium, float power = 0.5f, bool chases = false)
        {
            if (!(power >= 0 && power <= 1))
                throw new ArgumentOutOfRangeException(nameof(power));

            if (WhyNotAttack(targetId, out var attackMode) is AttackResult refusal)
                return Task.FromResult(refusal);

            var heldAgainst = chases || attackMode == CombatMode.Missile ? 0 : targetId;
            if (heldAgainst != 0 && IsOutOfReach(targetId))
                return Task.FromResult(AttackResult.Declined(OutOfReach));

            world?.MaybeStopCompletely();

            Attack attack;

            lock (gate)
            {
                // retail: an attack asked for while one is out waits for the answer. Here the caller is told, and asks again if it still wants to.
                if (IsBusy)
                    return Task.FromResult(new AttackResult(AttackOutcome.Busy, WeenieError.None, 0, 0, 0, null));

                attack = pending = new Attack { IsMissile = attackMode == CombatMode.Missile, HeldAgainst = heldAgainst };
            }

            world?.HoldAgainst(heldAgainst);

            _ = SendWhenChargedAsync(attack, targetId, height, power);
            return attack.Request.Task;
        }

        /// <summary>
        /// Tells the server to stop the character's attack, as the retail client does when its player moves off or presses Escape.
        /// The attack that is out is over when the server next says so, and one that hasn't been sent yet is over at once.
        /// retail: ClientCombatSystem::AbortAutomaticAttack
        /// </summary>
        public void CancelAttack()
        {
            Attack unsent = null;

            lock (gate)
            {
                if (pending != null && !pending.IsSent)
                {
                    unsent = pending;
                    pending = null;
                }
                else if (!awaitingDone && !requestInProgress && !attackCommenced && !repeating)
                    return;

                repeating = false;

                if (pending != null)
                    pending.IsCancelled = true;

                if (buildInProgress && powerBarMode == PowerBarMode.Combat)
                    HidePowerBar();
            }

            session.SendAction(new GameActionCancelAttack());
            unsent?.Request.TrySetResult(AttackResult.Declined("The attack was cancelled before it was sent.") with { IsCancelled = true });
        }

        /// <summary>
        /// Gives up on the attack that is out without waiting for the server, which is for a server that never says it is over.
        /// </summary>
        public void AbandonAttack()
        {
            Attack given;

            lock (gate)
            {
                given = pending;
                pending = null;
                awaitingDone = false;
                attackCommenced = false;
                repeating = false;
                ForgetAttackRequest();
            }

            given?.Finish();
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

            // What is gone can't be selected.
            if (message.Opcode == (uint)GameMessageOpcode.ObjectDelete)
            {
                if (SelectedId is not 0 and var selected && !objects.Contains(selected))
                    Select(0);

                return;
            }

            if (message.Opcode == (uint)GameMessageOpcode.MovementEvent || message.Opcode == (uint)GameMessageOpcode.ServerMessage)
            {
                NoteStance(message);
                HoldGround(message);
                FollowMissile(message);
                return;
            }

            switch (message.EventType())
            {
                // Each blow of the character's is reported as one of these three. They are counted, and not read: the text is for the player.
                // A blow that kills is reported only as the kill.
                // The server's word that a blow begins isn't a count of blows: ACE sends it only for the blows after the first.
                // retail: ClientCombatSystem::HandleAttackerNotificationEvent, HandleEvasionAttackerNotificationEvent
                case GameEventType.AttackerNotification:
                    OnReport(Report.Landed);
                    break;

                case GameEventType.KillerNotification:
                    Interlocked.Increment(ref kills);
                    OnReport(Report.Landed);
                    break;

                case GameEventType.EvasionAttackerNotification:
                    OnReport(Report.Evaded);
                    break;

                case GameEventType.WeenieError:
                    if (!message.TryReadEvent(out GameEventWeenieError told))
                        break;

                    if (told.Error is WeenieError.YouAreOutOfAmmunition or WeenieError.MissileOutOfRange)
                        OnReason(told.Error);
                    // retail: ClientCommunicationSystem::HandleFailureEvent
                    else if (told.Error is WeenieError.MotionFailure or WeenieError.ActionCancelled or WeenieError.YouAreTooTiredToDoThat
                        or WeenieError.NoMtableData or WeenieError.YouAreTooFatiguedToAttack && IsRepeatAttackInProgress)
                        CancelAttack();

                    break;

                // ACE says it with this instead of the error.
                case GameEventType.CommunicationTransientString:
                    if (message.TryReadEvent(out GameEventCommunicationTransientString said) && said.Text == OutOfAmmunition)
                        OnReason(WeenieError.YouAreOutOfAmmunition);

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

                case GameEventType.QueryItemManaResponse:
                    if (message.TryReadEvent(out GameEventQueryItemManaResponse mana))
                        OnItemMana(mana);

                    break;
            }
        }

        /// <summary>
        /// retail: gmToolbarUI::RecvNotice_UpdateItemMana
        /// </summary>
        private void OnItemMana(in GameEventQueryItemManaResponse answer)
        {
            lock (gate)
            {
                if (answer.ObjectId != selectedId)
                    return;

                if (answer.Success)
                    selectedMana = answer.Mana;
            }

            if (!answer.Success)
                session.SendAction(new GameActionQueryItemMana(0));
        }

        /// <summary>
        /// Ends what belongs to a stay in the world that is over.
        /// </summary>
        internal void Reset()
        {
            lock (gate)
                stanceAwaitedSince = null;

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
                selectedMana = null;
                kills = 0;
                commenceCount = 0;
                doneCount = 0;
            }
        }

        /// <summary>
        /// Why the retail client wouldn't begin an attack, or null.
        /// </summary>
        private AttackResult? WhyNotAttack(uint targetId, out CombatMode attackMode)
        {
            lock (gate)
            {
                attackMode = mode;

                // retail: the attack keys do nothing outside melee and missile mode.
                if (mode != CombatMode.Melee && mode != CombatMode.Missile)
                    return AttackResult.Declined("The character isn't in melee or missile mode.");

                if (!CombatRules.IsAttackable(objects, targetId))
                    return AttackResult.Declined(NoTarget);

                // Without ammunition the retail client's character is never ready to shoot, and nothing is sent.
                if (mode == CombatMode.Missile && CombatRules.IsOutOfAmmunition(objects))
                    return AttackResult.Declined(OutOfAmmunition);

                return IsBusy ? new AttackResult(AttackOutcome.Busy, WeenieError.None, 0, 0, 0, null) : null;
            }
        }

        /// <summary>
        /// Waits until the power bar has filled, and sends the attack.
        /// </summary>
        private async Task SendWhenChargedAsync(Attack attack, uint targetId, AttackHeight height, float power)
        {
            try
            {
                var problem = await (attack.IsMissile ? ChargeShotAsync(attack, power) : ChargeBlowAsync(attack, power)).ConfigureAwait(false);
                if (problem != null)
                {
                    Drop(attack, problem);
                    return;
                }

                // The target may have died meanwhile, and then the retail client has none to attack.
                if (!CombatRules.IsAttackable(objects, targetId))
                {
                    Drop(attack, NoTarget);
                    return;
                }

                if (attack.HeldAgainst != 0 && IsOutOfReach(targetId))
                {
                    Drop(attack, OutOfReach);
                    return;
                }

                var repeats = RepeatsAttacks;

                lock (gate)
                {
                    if (pending != attack)
                        return;

                    attack.IsSent = true;
                    attack.Reason = WeenieError.None;
                    awaitingDone = true;
                    repeating = repeats;
                }

                if (attack.IsMissile)
                    session.SendAction(new GameActionTargetedMissileAttack(targetId, height, power));
                else
                    session.SendAction(new GameActionTargetedMeleeAttack(targetId, height, power));
            }
            catch (Exception exception)
            {
                // Nobody waits for this method: whoever waits for the attack is told.
                lock (gate)
                {
                    if (pending == attack)
                    {
                        pending = null;
                        awaitingDone = false;
                        repeating = false;
                    }
                }

                attack.Request.TrySetException(exception);
            }
        }

        /// <summary>
        /// Fills the bar for a blow. The retail client takes a character in melee mode to be ready whatever it does, so the bar fills at once.
        /// Returns why the attack isn't to be sent after all, or null.
        /// retail: ClientCombatSystem::PlayerInReadyPosition
        /// </summary>
        private async Task<string> ChargeBlowAsync(Attack attack, float power)
        {
            await Task.Delay(CombatRules.GetBarFillTime(GetMotion().Stance) * power, timeProvider).ConfigureAwait(false);
            return WhyNotSend(attack);
        }

        /// <summary>
        /// Waits until the character is ready to shoot, and then until the bar has filled.
        /// Returns why the attack isn't to be sent after all, or null.
        /// </summary>
        private async Task<string> ChargeShotAsync(Attack attack, float accuracy)
        {
            var began = timeProvider.GetTimestamp();
            long? readySince = null;

            while (true)
            {
                var (stance, forward) = GetMotion();

                if (CombatRules.IsReadyToShoot(stance, forward))
                {
                    readySince ??= timeProvider.GetTimestamp();

                    if (timeProvider.GetElapsedTime(readySince.Value) >= CombatRules.GetBarFillTime(stance) * accuracy)
                        return WhyNotSend(attack);
                }
                else if (readySince != null)
                {
                    // The bar starts over. retail: ClientCombatSystem::UseTime
                    readySince = null;

                    if (RepeatsAttacks && IsWaitingToBeSent(attack))
                        session.SendAction(new GameActionCancelAttack());
                }

                if (WhyNotSend(attack) is string problem)
                    return problem;

                if (timeProvider.GetElapsedTime(began) >= mostUntilReady)
                    return "The character didn't get ready to shoot.";

                await Task.Delay(readinessPoll, timeProvider).ConfigureAwait(false);
            }
        }

        /// <summary>
        /// The character's stance and what it is doing.
        /// </summary>
        private (MotionStance Stance, MotionCommand Forward) GetMotion()
        {
            if (world != null)
            {
                return world.Read(body => body.InqInterpretedMotionState() is { } state
                    ? ((MotionStance)state.CurrentStyle, (MotionCommand)state.ForwardCommand)
                    : (MotionStance.Invalid, MotionCommand.Invalid));
            }

            // Without the dat files there is only what the server last said.
            return objects.Player?.Motion is { } motion
                ? (motion.CurrentStyle, motion.State.ForwardCommand ?? MotionCommand.Ready)
                : (MotionStance.Invalid, MotionCommand.Invalid);
        }

        private bool IsWaitingToBeSent(Attack attack)
        {
            lock (gate)
                return pending == attack && !attack.IsSent;
        }

        /// <summary>
        /// Why an attack that waits for its bar isn't to be sent, or null.
        /// </summary>
        private string WhyNotSend(Attack attack)
        {
            lock (gate)
            {
                // It was cancelled, and whoever waits for it has been told.
                if (pending != attack)
                    return "The attack was cancelled before it was sent.";

                if (attack.Reason == WeenieError.YouAreOutOfAmmunition)
                    return OutOfAmmunition;

                var needed = attack.IsMissile ? CombatMode.Missile : CombatMode.Melee;
                return mode == needed ? null : $"The character isn't in {Describe(needed)} mode.";
            }
        }

        /// <summary>
        /// Ends an attack that hasn't been sent.
        /// </summary>
        private void Drop(Attack attack, string problem)
        {
            lock (gate)
            {
                if (pending == attack)
                    pending = null;
            }

            attack.Request.TrySetResult(AttackResult.Declined(problem));
        }

        /// <summary>
        /// Stops a character that is to stay where it is when the server sets it off to its target, and calls the attack off.
        /// The server does that with a target that has moved off, or that it finds to be out of sight.
        /// </summary>
        private void HoldGround(ArrivedMessage message)
        {
            Attack attack;

            lock (gate)
            {
                attack = pending;

                if (attack == null || attack.HeldAgainst == 0 || !attack.IsSent)
                    return;
            }

            if (!message.TryRead(out GameMessageMovementEvent moved) || moved.ObjectId != objects.PlayerId
                || moved.Movement.Type != MovementType.MoveToObject || moved.Movement.TargetId != attack.HeldAgainst)
                return;

            lock (gate)
                attack.IsOutOfReach = true;

            // Taking the character back from the server cancels the attack too, as it does when a player moves off.
            world?.StopCompletely();

            bool isCancelled;
            lock (gate)
                isCancelled = attack.IsCancelled;

            if (!isCancelled)
                CancelAttack();
        }

        /// <summary>
        /// Counts the character's shots, and those of its missiles that hit something in the way.
        /// </summary>
        private void FollowMissile(ArrivedMessage message)
        {
            lock (gate)
            {
                if (pending == null || !pending.IsMissile || !pending.IsSent)
                    return;
            }

            if (message.Opcode == (uint)GameMessageOpcode.ServerMessage)
            {
                if (message.TryRead(out GameMessageServerMessage line) && line.Text == "Your missile attack hit the environment.")
                    OnReport(Report.HitSomethingElse);

                return;
            }

            // The character aims anew for each shot.
            if (!message.TryRead(out GameMessageMovementEvent moved) || moved.ObjectId != objects.PlayerId
                || !(moved.Movement.State.ForwardCommand is >= MotionCommand.AimLevel and <= MotionCommand.AimLow90))
                return;

            lock (gate)
            {
                if (pending != null)
                {
                    pending.Shots++;
                    pending.Reason = WeenieError.None;
                }
            }
        }

        private void OnReason(WeenieError reason)
        {
            lock (gate)
            {
                if (pending != null && pending.IsMissile)
                    pending.Reason = reason;
            }
        }

        private void OnReport(Report report)
        {
            Attack over = null;

            lock (gate)
            {
                if (pending == null || !pending.IsSent)
                    return;

                switch (report)
                {
                    case Report.Landed:
                        pending.Hits++;
                        break;

                    case Report.Evaded:
                        pending.Evaded++;
                        break;

                    case Report.HitSomethingElse:
                        pending.Misses++;
                        break;
                }

                if (pending.DoneWith != null && !pending.HasMissileInFlight)
                {
                    over = pending;
                    pending = null;
                }
            }

            over?.Finish();
        }

        /// <summary>
        /// retail: ClientCombatSystem::HandleAttackDoneEvent
        /// </summary>
        private void OnAttackDone(WeenieError error)
        {
            Interlocked.Increment(ref doneCount);
            Attack over = null;
            Attack inFlight = null;
            bool cancel;
            var repeats = RepeatsAttacks;
            bool isRequested;

            lock (gate)
            {
                awaitingDone = false;
                attackCommenced = false;
                isRequested = pending == null;

                // An error ends a repeating attack, and the retail client then tells the server to stop.
                cancel = repeating && error != WeenieError.None;

                // A character whose option was turned off during the attack isn't kept attacking, and nothing is sent for that.
                if (cancel || !repeats)
                    repeating = false;

                // Without an error a repeating attack goes on: the server begins the next blow by itself. Out of combat no blow follows,
                // so the script's attack is over, though nothing is sent and the repeating stays on as in the retail client.
                if ((!repeating || !IsAttackMode(mode)) && pending != null && pending.IsSent && pending.DoneWith == null)
                {
                    pending.DoneWith = error;

                    if (pending.HasMissileInFlight)
                    {
                        inFlight = pending;
                    }
                    else
                    {
                        over = pending;
                        pending = null;
                    }
                }
            }

            if (cancel)
                session.SendAction(new GameActionCancelAttack());

            ContinueAttackRequest(isRequested);
            over?.Finish();

            if (inFlight != null)
                _ = FinishAfterFlightAsync(inFlight);
        }

        /// <summary>
        /// Ends an attack whose last missile the server never reports on.
        /// </summary>
        private async Task FinishAfterFlightAsync(Attack attack)
        {
            await Task.Delay(mostInFlight, timeProvider).ConfigureAwait(false);

            lock (gate)
            {
                if (pending != attack)
                    return;

                pending = null;
            }

            attack.Finish();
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

                if ((item.WieldLocation & WieldRules.WeaponSlot) != 0)
                    weapon = item.Name;
            }

            switch (wanted)
            {
                case CombatMode.Missile:
                    return (worn & EquipMask.MissileWeapon) != 0;

                case CombatMode.Magic:
                    return (worn & EquipMask.Held) != 0;

                case CombatMode.Melee:
                    return (worn & (EquipMask.MeleeWeapon | EquipMask.TwoHanded)) != 0 || (worn & WieldRules.WeaponSlot) == 0;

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
