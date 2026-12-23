using System;
using System.Collections.Generic;
using System.Text;

using ACE.Entity.Enum;

namespace Mag_ACClient.UI
{
    /// <summary>
    /// Retail End-of-Retail combat notification and Vitae panel text formatting.
    /// </summary>
    public static class CombatMessageFormatter
    {
        private const int NotificationDamageTypeBuffer = 0x40;
        private const uint StringTableId = 0x23000001;

        private static readonly (DamageType Mask, string Name)[] DamageTypeNames =
        {
            (DamageType.Slash, "Slashing"),
            (DamageType.Pierce, "Piercing"),
            (DamageType.Bludgeon, "Bludgeoning"),
            (DamageType.Cold, "Cold"),
            (DamageType.Fire, "Fire"),
            (DamageType.Acid, "Acid"),
            (DamageType.Electric, "Electrical"),
            (DamageType.Nether, "Nether"),
            (DamageType.Base, "Prismatic")
        };

        public static string FormatAttackerNotification(
            string defenderName,
            DamageType damageType,
            double percent,
            uint damage,
            bool criticalHit,
            AttackConditions conditions)
        {
            var (verb, _) = GetHitVerbs(damageType, percent);
            var sb = new StringBuilder();
            if (criticalHit)
                sb.Append("Critical hit!  ");
            if ((conditions & AttackConditions.Overpower) != 0)
                sb.Append("Overpower! ");
            if ((conditions & AttackConditions.SneakAttack) != 0)
                sb.Append("Sneak Attack! ");
            if ((conditions & AttackConditions.Recklessness) != 0)
                sb.Append("Recklessness! ");

            var typeWord = GetNotificationDamageWord(damageType);
            sb.Append($"You {verb} {defenderName} for {damage} point{(damage == 1 ? string.Empty : "s")} of {typeWord}damage!");
            if ((conditions & AttackConditions.CriticalProtectionAugmentation) != 0)
                sb.Append(" Your target's Critical Protection augmentation allows them to avoid your critical hit!");
            return sb.ToString();
        }

        public static string FormatDefenderNotification(
            string attackerName,
            DamageType damageType,
            double percent,
            uint damage,
            uint bodyPart,
            bool criticalHit,
            AttackConditions conditions)
        {
            var (_, verbs) = GetHitVerbs(damageType, percent);
            var sb = new StringBuilder();
            if (criticalHit)
                sb.Append("Critical hit! ");
            if ((conditions & AttackConditions.Overpower) != 0)
                sb.Append("Overpower! ");
            if ((conditions & AttackConditions.SneakAttack) != 0)
                sb.Append("Sneak Attack! ");
            if ((conditions & AttackConditions.Recklessness) != 0)
                sb.Append("Reckless! ");

            var typeWord = GetNotificationDamageWord(damageType);
            var part = FormatBodyPart(bodyPart);
            var target = string.IsNullOrEmpty(part) ? " you" : $" your {part}";
            sb.Append($"{attackerName} {verbs}{target} for {damage} point{(damage == 1 ? string.Empty : "s")} of {typeWord}damage!");
            if ((conditions & AttackConditions.CriticalProtectionAugmentation) != 0)
                sb.Append(" Your Critical Protection augmentation allows you to avoid a critical hit!");
            return sb.ToString();
        }

        public static string FormatEvasionAttacker(string defenderName) => $"{defenderName} evaded your attack.";

        public static string FormatEvasionDefender(string attackerName) => $"You evaded {attackerName}!";

        public static (string SelfVerb, string EnemyVerb) GetHitVerbs(DamageType damageType, double percent)
        {
            if (percent < 0.0)
                return ("hit", "hits");

            var bucket = percent <= 0.10 ? 0 : percent <= 0.25 ? 1 : percent <= 0.50 ? 2 : 3;
            return damageType switch
            {
                DamageType.Slash => bucket switch
                {
                    0 => ("scratch", "scratches"),
                    1 => ("cut", "cuts"),
                    2 => ("slash", "slashes"),
                    _ => ("mangle", "mangles")
                },
                DamageType.Pierce => bucket switch
                {
                    0 => ("nick", "nicks"),
                    1 => ("stab", "stabs"),
                    2 => ("impale", "impales"),
                    _ => ("gore", "gores")
                },
                DamageType.Bludgeon => bucket switch
                {
                    0 => ("graze", "grazes"),
                    1 => ("bash", "bashes"),
                    2 => ("smash", "smashes"),
                    _ => ("crush", "crushes")
                },
                DamageType.Cold => bucket switch
                {
                    0 => ("numb", "numbs"),
                    1 => ("chill", "chills"),
                    2 => ("frost", "frosts"),
                    _ => ("freeze", "freezes")
                },
                DamageType.Fire => bucket switch
                {
                    0 => ("singe", "singes"),
                    1 => ("scorch", "scorches"),
                    2 => ("burn", "burns"),
                    _ => ("incinerate", "incinerates")
                },
                DamageType.Acid => bucket switch
                {
                    0 => ("blister", "blisters"),
                    1 => ("sear", "sears"),
                    2 => ("corrode", "corrodes"),
                    _ => ("dissolve", "dissolves")
                },
                DamageType.Electric => bucket switch
                {
                    0 => ("spark", "sparks"),
                    1 => ("shock", "shocks"),
                    2 => ("jolt", "jolts"),
                    _ => ("blast", "blasts")
                },
                DamageType.Health => bucket switch
                {
                    0 => ("drain", "drains"),
                    1 => ("exhaust", "exhausts"),
                    2 => ("siphon", "siphons"),
                    _ => ("deplete", "depletes")
                },
                DamageType.Nether => bucket switch
                {
                    0 => ("scar", "scars"),
                    1 => ("twist", "twists"),
                    2 => ("wither", "withers"),
                    _ => ("eradicate", "eradicates")
                },
                _ => ("hit", "hits")
            };
        }

        public static string GetNotificationDamageWord(DamageType damageType)
        {
            var parts = new List<string>(4);
            foreach (var (mask, name) in DamageTypeNames)
                if ((damageType & mask) != 0)
                    parts.Add(name);

            if (parts.Count == 0)
                return string.Empty;

            var joined = string.Join("/", parts);
            if (joined.Length + 1 > NotificationDamageTypeBuffer)
                return string.Empty;

            return joined.ToLowerInvariant() + " ";
        }

        public static string FormatBodyPart(uint bodyPart)
        {
            var raw = bodyPart switch
            {
                0xFFFFFFFFu => "UNDEFINED",
                0u => "HEAD",
                1u => "CHEST",
                2u => "ABDOMEN",
                3u => "UPPER_ARM",
                4u => "LOWER_ARM",
                5u => "HAND",
                6u => "UPPER_LEG",
                7u => "LOWER_LEG",
                8u => "FOOT",
                9u => "HORN",
                10u => "FRONT_LEG",
                12u => "FRONT_FOOT",
                13u => "REAR_LEG",
                15u => "REAR_FOOT",
                16u => "TORSO",
                17u => "TAIL",
                18u => "ARM",
                19u => "LEG",
                20u => "CLAW",
                21u => "WINGS",
                22u => "BREATH",
                23u => "TENTACLE",
                24u => "UPPER_TENTACLE",
                25u => "LOWER_TENTACLE",
                26u => "CLOAK",
                27u => "NUM",
                _ => "Unknown"
            };
            return raw.ToLowerInvariant().Replace('_', ' ');
        }

        /// <summary>
        /// Computes retail Vitae penalty percent (0..40) and remaining XP to burn 1% off, then formats VitaePanel text.
        /// retail: VitaePanel::Update, vitae_cp_pool_threshold
        /// </summary>
        public static (int PenaltyPercent, long ExperienceNeeded, string Text) FormatVitaePanel(
            float vitaeMultiplier,
            int deathLevel,
            int characterLevel,
            long vitaeCpPool)
        {
            var clamped = Math.Clamp(vitaeMultiplier, 0f, 1f);
            var penaltyPct = Math.Max(0, 100 - (int)Math.Round(clamped * 100f));
            if (penaltyPct < 1)
                return (0, 0, UiElement.ResolveStringTableText(StringTableId, 0x0142DDEC, "Your Vitae, or life force, is at full strength."));

            var level = (uint)Math.Max(1, deathLevel > 0 ? deathLevel : characterLevel);
            var threshold = (long)((Math.Pow(level, 2.5) * 2.5 + 20.0) * Math.Pow(clamped, 5.0) + 0.5);
            var needed = Math.Max(0L, threshold - vitaeCpPool);
            var neededText = needed.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
            // retail: gmVitaeUI, ID_Vitae_Text_Vitae, _Skills and _Experience
            var text = UiElement.FormatStringTableText(StringTableId, 0x045D7665, penaltyPct.ToString(), $"Due to your recent death, you have temporarily lost {penaltyPct}% of your Vitae, or life force.\n\n") +
                UiElement.FormatStringTableText(StringTableId, 0x05A64473, penaltyPct.ToString(), $"This means that your health, stamina, mana, and skills are temporarily reduced by {penaltyPct}%. A reduction of less than 15% will not hinder you much, but beware losing much more than that.\n\n") +
                UiElement.FormatStringTableText(StringTableId, 0x0DCD8C35, neededText, $"You will regain 1% of your Vitae once you earn {neededText} more experience.");
            return (penaltyPct, needed, text);
        }

        /// <summary>
        /// Maps a server <see cref="WeenieError"/> to its retail chat feedback text (retail: ClientCommunicationSystem::HandleFailureEvent).
        /// </summary>
        public static string FormatWeenieError(WeenieError error)
        {
            if (error == WeenieError.None)
                return null;

            return error switch
            {
                WeenieError.YoureTooBusy => "You're too busy!",
                WeenieError.YouCantJumpWhileInTheAir => "You can't jump while in the air",
                WeenieError.YouCantDoThatWhileInTheAir => "You can't do that while in the air!",
                WeenieError.ThatIsNotAValidCommand => "That is not a valid command.",
                WeenieError.Frozen => "The item is under someone else's control!",
                WeenieError.Stuck => "You cannot pick that up!",
                WeenieError.YouAreTooEncumbered => "You are too encumbered to carry that!",
                WeenieError.ActionCancelled => "Action cancelled!",
                WeenieError.Dead => "You can't do that... you're dead!",
                WeenieError.TheContainerIsClosed => "The container is closed!",
                WeenieError.YouAreTooFatiguedToAttack => "You are too fatigued to attack!",
                WeenieError.YourAttackMisfired => "Your missile attack misfired!",
                WeenieError.YouveAttemptedAnImpossibleSpellPath => "You've attempted an impossible spell path!",
                WeenieError.MagicInvalidSpellType => null,
                WeenieError.ITeleported => null,
                WeenieError.YouDontKnowThatSpell => "You don't know that spell!",
                WeenieError.IncorrectTargetType => "Incorrect target type",
                WeenieError.YouDontHaveAllTheComponents => "You don't have all the components for this spell.",
                WeenieError.YouDontHaveEnoughManaToCast => "You don't have enough Mana to cast this spell.",
                WeenieError.YourSpellFizzled => "Your spell fizzled.",
                WeenieError.YourSpellTargetIsMissing => "Your spell's target is missing!",
                WeenieError.YourProjectileSpellMislaunched => "Your projectile spell mislaunched!",
                WeenieError.MagicTargetOutOfRange => null,
                WeenieError.MissileOutOfRange => "Out of Range!",
                WeenieError.YourSpellCannotBeCastOutside => "Your spell cannot be cast outside",
                WeenieError.YourSpellCannotBeCastInside => "Your spell cannot be cast inside",
                WeenieError.YouAreUnpreparedToCastASpell => "You are unprepared to cast a spell",
                WeenieError.TargetNotAcquired => null,
                WeenieError.CurrentlyAttacking => null,
                WeenieError.YouCannotUseThatItem => "You cannot use that item!",
                WeenieError.YouMustBeInPeaceModeToTrade => "You must be at rest in peace mode to do trade skills.",
                WeenieError.YourHandsMustBeFree => "Your hands must be free.",
                WeenieError.YouCannotMergeDifferentStacks => "You cannot merge different stacks!",
                WeenieError.YouCannotMergeEnchantedItems => "You cannot merge enchanted items!",
                WeenieError.YouHaveBeenInPKBattleTooRecently => "You have been involved in a player killer battle too recently to do that!",
                _ => SplitCamelCase(error.ToString())
            };
        }

        /// <summary>
        /// Maps a server <see cref="WeenieErrorWithString"/> + parameter to its retail chat message.
        /// </summary>
        public static string FormatWeenieErrorWithString(WeenieErrorWithString error, string text)
        {
            var s = text ?? string.Empty;
            return error switch
            {
                WeenieErrorWithString._IsTooBusyToAcceptGifts => $"{s} is too busy to accept gifts right now.",
                WeenieErrorWithString._CannotCarryAnymore => $"{s} cannot carry anymore.",
                WeenieErrorWithString.YouFailToAffect_YouCannotAffectAnyone => $"You fail to affect {s} because you cannot affect anyone!",
                WeenieErrorWithString.YouFailToAffect_TheyCannotBeHarmed => $"You fail to affect {s} because they cannot be harmed!",
                WeenieErrorWithString.YouFailToAffect_WithBeneficialSpells => $"You fail to affect {s} because beneficial spells do not affect {s}!",
                WeenieErrorWithString.YouFailToAffect_YouAreNotPK => $"You fail to affect {s} because you are not a player killer!",
                WeenieErrorWithString.YouFailToAffect_TheyAreNotPK => $"You fail to affect {s} because {s} is not a player killer!",
                WeenieErrorWithString.YouFailToAffect_NotSamePKType => $"You fail to affect {s} because you are not the same sort of player killer as {s}!",
                WeenieErrorWithString.YouFailToAffect_AcrossHouseBoundary => $"You fail to affect {s} because you are acting across a house boundary!",
                WeenieErrorWithString._IsNotAcceptingGiftsRightNow => $"{s} is not accepting gifts right now.",
                WeenieErrorWithString._IsAlreadyOneOfYourFollowers => $"{s} is already one of your followers",
                WeenieErrorWithString._CannotHaveAnyMoreVassals => $"{s} cannot have any more Vassals",
                WeenieErrorWithString._DoesntKnowWhatToDoWithThat => $"{s} doesn't know what to do with that.",
                WeenieErrorWithString.YouMustBeAboveLevel_ToBuyHouse => $"You must be above level {s} to purchase this dwelling.",
                WeenieErrorWithString.YouMustBeAtOrBelowLevel_ToBuyHouse => $"You must be at or below level {s} to purchase this dwelling.",
                WeenieErrorWithString.YouMustBeAboveAllegianceRank_ToBuyHouse => $"You must be above allegiance rank {s} to purchase this dwelling.",
                WeenieErrorWithString.YouMustBeAtOrBelowAllegianceRank_ToBuyHouse => $"You must be at or below allegiance rank {s} to purchase this dwelling.",
                WeenieErrorWithString.The_WasNotSuitableForSalvaging => $"The {s} was not suitable for salvaging.",
                WeenieErrorWithString.The_ContainseTheWrongMaterial => $"The {s} contains the wrong material.",
                WeenieErrorWithString.YouMustBe_ToUseItemMagic => $"You must be {s} to use that item's magic.",
                WeenieErrorWithString.Your_IsTooLowToUseItemMagic => $"Your {s} is too low to use that item's magic.",
                WeenieErrorWithString.Only_MayUseItemMagic => $"Only {s} may use that item's magic.",
                WeenieErrorWithString.YouMustSpecialize_ToUseItemMagic => $"You must have {s} specialized to use that item's magic.",
                WeenieErrorWithString.AiRefuseItemDuringEmote => $"{s} is too busy to accept gifts right now.",
                WeenieErrorWithString._CannotAcceptStackedItems => $"{s} cannot accept stacked objects. Try giving one at a time.",
                WeenieErrorWithString.Your_SkillMustBeTrained => $"Your {s} skill must be trained, not untrained or specialized, in order to be altered in this way!",
                WeenieErrorWithString.NotEnoughSkillCreditsToSpecialize => $"You do not have enough skill credits to specialize your {s} skill.",
                WeenieErrorWithString.TooMuchXPToRecoverFromSkill => $"You have too many available experience points to be able to absorb the experience points from your {s} skill. Please spend some of your experience points and try again.",
                WeenieErrorWithString.Your_SkillIsAlreadyUntrained => $"Your {s} skill is already untrained!",
                WeenieErrorWithString.CannotLowerSkillWhileWieldingItem => $"You are currently wielding items which require a certain level of {s}. Your {s} skill cannot be lowered while you are wielding these items. Please remove these items and try again.",
                WeenieErrorWithString.YouHaveSucceededSpecializing_Skill => $"You have succeeded in specializing your {s} skill!",
                WeenieErrorWithString.YouHaveSucceededUnspecializing_Skill => $"You have succeeded in lowering your {s} skill from specialized to trained!",
                WeenieErrorWithString.YouHaveSucceededUntraining_Skill => $"You have succeeded in untraining your {s} skill!",
                WeenieErrorWithString.CannotUntrain_SkillButRecoveredXP => $"Although you cannot untrain your {s} skill, you have succeeded in recovering all the experience you had invested in it.",
                WeenieErrorWithString.TooManyCreditsInSpecializedSkills => $"You have too many credits invested in specialized skills already! Before you can specialize your {s} skill, you will need to unspecialize some other skill.",
                WeenieErrorWithString.ItemUnusableOnHook_CannotOpen => $"The {s} cannot be used while on a hook and only the owner may open the hook.",
                WeenieErrorWithString.ItemUnusableOnHook_CanOpen => $"The {s} cannot be used while on a hook, use the '@house hooks on' command to make the hook openable.",
                WeenieErrorWithString.ItemOnlyUsableOnHook => $"The {s} can only be used while on a hook.",
                WeenieErrorWithString._FailsToAffectYou_TheyCannotAffectAnyone => $"{s} fails to affect you because they cannot affect anyone!",
                WeenieErrorWithString._FailsToAffectYou_YouCannotBeHarmed => $"{s} fails to affect you because you cannot be harmed!",
                WeenieErrorWithString._FailsToAffectYou_TheyAreNotPK => $"{s} fails to affect you because {s} is not a player killer!",
                WeenieErrorWithString._FailsToAffectYou_YouAreNotPK => $"{s} fails to affect you because you are not a player killer!",
                WeenieErrorWithString._FailsToAffectYou_NotSamePKType => $"{s} fails to affect you because you are not the same sort of player killer as {s}!",
                WeenieErrorWithString._FailsToAffectYouAcrossHouseBoundary => $"{s} fails to affect you across a house boundary!",
                WeenieErrorWithString._IsAnInvalidTarget => $"{s} is an invalid target.",
                WeenieErrorWithString.YouAreInvalidTargetForSpellOf_ => $"You are an invalid target for the spell of {s}.",
                WeenieErrorWithString._IsAtFullHealth => $"{s} is already at full health!",
                WeenieErrorWithString._HasNoSpellTargets => $"{s} has no appropriate targets equipped for this spell.",
                WeenieErrorWithString.YouHaveNoTargetsForSpellOf_ => $"You have no appropriate targets equipped for {s}'s spell.",
                WeenieErrorWithString._IsNowOpenFellowship => $"{s} is now an open fellowship; anyone may recruit new members.",
                WeenieErrorWithString._IsNowClosedFellowship => $"{s} is now a closed fellowship.",
                WeenieErrorWithString._IsNowLeaderOfFellowship => $"{s} is now the leader of this fellowship.",
                WeenieErrorWithString.YouHavePassedFellowshipLeadershipTo_ => $"You have passed leadership of the fellowship to {s}.",
                WeenieErrorWithString.MaxNumberOf_Hooked => $"You may not hook any more {s} on your house.",
                WeenieErrorWithString.MaxNumberOf_HookedUntilOneIsRemoved => $"You now have the maximum number of {s} hooked.",
                WeenieErrorWithString.NoLongerMaxNumberOf_Hooked => $"You no longer have the maximum number of {s} hooked. You may hook additional {s}.",
                WeenieErrorWithString._IsNotCloseEnoughToYourLevel => $"{s} is not close enough to your level.",
                WeenieErrorWithString.LockedFellowshipCannotRecruit_ => $"This fellowship is locked; {s} cannot be recruited into the fellowship.",
                WeenieErrorWithString.YouHaveEnteredThe_Channel => $"You have entered the {s} channel.",
                WeenieErrorWithString.YouHaveLeftThe_Channel => $"You have left the {s} channel.",
                WeenieErrorWithString._WillNotReceiveMessage => $"{s} will not receive your message, please use urgent assistance to speak with an in-game representative.",
                WeenieErrorWithString.MessageBlocked_ => $"Message Blocked: {s}",
                WeenieErrorWithString._HasBeenAddedToHearList => $"{s} has been added to the list of people you can hear.",
                WeenieErrorWithString._HasBeenRemovedFromHearList => $"{s} has been removed from the list of people you can hear.",
                WeenieErrorWithString.FailToRemove_FromLoudList => $"You fail to remove {s} from your loud list.",
                WeenieErrorWithString.YouCannotOpenLockedFellowship => "The fellowship is locked; you cannot open locked fellowships.",
                WeenieErrorWithString.YouAreNowSnoopingOn_ => $"You are now snooping on {s}.",
                WeenieErrorWithString.YouAreNoLongerSnoopingOn_ => $"You are no longer snooping on {s}.",
                WeenieErrorWithString.YouFailToSnoopOn_ => $"You fail to snoop on {s}.",
                WeenieErrorWithString._AttemptedToSnoopOnYou => $"{s} attempted to snoop on you.",
                WeenieErrorWithString._IsAlreadyBeingSnoopedOn => $"{s} is already being snooped on, only one person may snoop on another at a time.",
                WeenieErrorWithString._IsInLimbo => $"{s} is in limbo and cannot receive your message.",
                WeenieErrorWithString.YouHaveBeenBootedFromAllegianceChat => $"You have been booted from your allegiance chat room. Use \"@allegiance chat on\" to rejoin. ({s}).",
                WeenieErrorWithString._HasBeenBootedFromAllegianceChat => $"{s} has been booted from the allegiance chat room.",
                WeenieErrorWithString.AccountOf_IsAlreadyBannedFromAllegiance => $"The account of {s} is already banned from the allegiance.",
                WeenieErrorWithString.AccountOf_IsNotBannedFromAllegiance => $"The account of {s} is not banned from the allegiance.",
                WeenieErrorWithString.AccountOf_WasNotUnbannedFromAllegiance => $"The account of {s} was not unbanned from the allegiance.",
                WeenieErrorWithString.AccountOf_IsBannedFromAllegiance => $"The account of {s} has been banned from the allegiance.",
                WeenieErrorWithString.AccountOf_IsUnbannedFromAllegiance => $"The account of {s} is no longer banned from the allegiance.",
                WeenieErrorWithString.ListOfBannedCharacters => $"Banned Characters: {s}",
                WeenieErrorWithString._IsBannedFromAllegiance => $"{s} is banned from the allegiance!",
                WeenieErrorWithString.YouAreBannedFromAllegiance => $"You are banned from {s}'s allegiance!",
                WeenieErrorWithString._IsNowAllegianceOfficer => $"{s} is now an allegiance officer.",
                WeenieErrorWithString.ErrorSetting_AsAllegianceOfficer => $"An unspecified error occurred while attempting to set {s} as an allegiance officer.",
                WeenieErrorWithString._IsNoLongerAllegianceOfficer => $"{s} is no longer an allegiance officer.",
                WeenieErrorWithString.ErrorRemoving_AsAllegianceOFficer => $"An unspecified error occurred while attempting to remove {s} as an allegiance officer.",
                WeenieErrorWithString.YouMustWait_BeforeCommunicating => $"You must wait {s} before communicating again!",
                WeenieErrorWithString.YourAllegianceOfficerStatusChanged => $"Your allegiance officer status has been modified. You now hold the position of: {s}.",
                WeenieErrorWithString._IsAlreadyAllegianceOfficerOfThatLevel => $"{s} is already an allegiance officer of that level.",
                WeenieErrorWithString.The_IsCurrentlyInUse => $"The {s} is currently in use.",
                WeenieErrorWithString.YouAreNotListeningTo_Channel => $"You are not listening to the {s} channel!",
                WeenieErrorWithString.YouSuccededAcquiringAugmentation => $"Congratulations! You have succeeded in acquiring the {s} augmentation.",
                WeenieErrorWithString.YouSucceededRecoveringXPFromSkill_AugmentationNotUntrainable => $"Although your augmentation will not allow you to untrain your {s} skill, you have succeeded in recovering all the experience you had invested in it.",
                WeenieErrorWithString._IsAlreadyOnYourFriendsList => $"{s} is already on your friends list!",
                WeenieErrorWithString.YouMayOnlyChangeAllegianceNameOnceEvery24Hours => $"You may only change your allegiance name once every 24 hours. You may change your allegiance name again in {s}.",
                WeenieErrorWithString._IsTheMonarchAndCannotBePromotedOrDemoted => $"{s} is the monarch and cannot be promoted or demoted.",
                WeenieErrorWithString.ThatLevelOfAllegianceOfficerIsNowKnownAs_ => $"That level of allegiance officer is now known as: {s}.",
                WeenieErrorWithString.YourAllegianceIsCurrently_ => $"Your allegiance is currently: {s}.",
                WeenieErrorWithString.YourAllegianceIsNow_ => $"Your allegiance is now: {s}.",
                WeenieErrorWithString.YouCannotAcceptAllegiance_YourAllegianceIsLocked => $"You may not accept the offer of allegiance from {s} because your allegiance is locked.",
                WeenieErrorWithString.YouCannotSwearAllegiance_AllegianceOf_IsLocked => $"You may not swear allegiance at this time because the allegiance of {s} is locked.",
                WeenieErrorWithString.YouHavePreApproved_ToJoinAllegiance => $"You have pre-approved {s} to join your allegiance.",
                WeenieErrorWithString._IsAlreadyMemberOfYourAllegiance => $"{s} is already a member of your allegiance!",
                WeenieErrorWithString._HasBeenPreApprovedToJoinYourAllegiance => $"{s} has been pre-approved to join your allegiance.",
                WeenieErrorWithString.YourAllegianceChatPrivilegesRemoved => $"Your allegiance chat privileges have been temporarily removed by {s}.",
                WeenieErrorWithString._IsTemporarilyGaggedInAllegianceChat => $"{s} is now temporarily unable to view or speak in allegiance chat.",
                WeenieErrorWithString.YourAllegianceChatPrivilegesRestoredBy_ => $"Your allegiance chat privileges have been restored by {s}.",
                WeenieErrorWithString.YouRestoreAllegianceChatPrivilegesTo_ => $"You have restored allegiance chat privileges to {s}.",
                WeenieErrorWithString._CowersFromYou => $"{s} cowers from you!",
                _ => string.IsNullOrEmpty(s) ? SplitCamelCase(error.ToString()) : s
            };
        }

        private static string SplitCamelCase(string raw)
        {
            if (string.IsNullOrEmpty(raw))
                return string.Empty;

            var sb = new StringBuilder(raw.Length + 8);
            for (var i = 0; i < raw.Length; i++)
            {
                var ch = raw[i];
                if (i > 0 && char.IsUpper(ch) && char.IsLower(raw[i - 1]))
                    sb.Append(' ');
                sb.Append(i == 0 ? ch : char.ToLowerInvariant(ch));
            }
            sb.Append('.');
            return sb.ToString();
        }
    }
}
