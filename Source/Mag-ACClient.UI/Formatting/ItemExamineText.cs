using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

using ACE.DatLoader;
using ACE.DatLoader.Entity;
using ACE.DatLoader.FileTypes;
using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.Structures;
using Mag_ACClient.Core;
using Mag_ACClient.Assets;

namespace Mag_ACClient.UI
{
    /// <summary>
    /// The body of an examined item's panel, block by block as retail builds it. retail: ItemExamineUI
    /// </summary>
    internal sealed class ItemExamineText
    {
        private const EquipMask HeldOrAmmo = EquipMask.MeleeWeapon | EquipMask.Shield | EquipMask.MissileWeapon | EquipMask.MissileAmmo | EquipMask.Held | EquipMask.TwoHanded;
        private const EquipMask Wearable = (EquipMask)0x8007FFFu;
        private const string AugmentationCostToken = "ID_Examine_Item_AugmentationCost";
        private static uint ExamineStringTableId => DatIds.UiStrings;

        private readonly AppraisalData data;
        private readonly GameEventIdentifyObjectResponse appraisal;
        private readonly List<AppraisalLine> lines = new();
        private readonly Dictionary<PropertyInt, int> ints = new();
        private readonly Dictionary<PropertyInt64, long> int64s = new();
        private readonly Dictionary<PropertyBool, bool> bools = new();
        private readonly Dictionary<PropertyFloat, double> floats = new();
        private readonly Dictionary<PropertyString, string> strings = new();
        private readonly Dictionary<PropertyDataId, uint> dataIds = new();

        private ItemExamineText(AppraisalData data, GameEventIdentifyObjectResponse appraisal)
        {
            this.data = data;
            this.appraisal = appraisal;
            foreach (var entry in appraisal.Ints ?? [])
                ints[entry.Property] = entry.Value;
            foreach (var entry in appraisal.Int64s ?? [])
                int64s[entry.Property] = entry.Value;
            foreach (var entry in appraisal.Bools ?? [])
                bools[entry.Property] = entry.Value;
            foreach (var entry in appraisal.Floats ?? [])
                floats[entry.Property] = entry.Value;
            foreach (var entry in appraisal.Strings ?? [])
                strings[entry.Property] = entry.Value;
            foreach (var entry in appraisal.DataIds ?? [])
                dataIds[entry.Property] = entry.Value;
        }

        // retail: ItemExamineUI::SetAppraiseInfo
        public static List<AppraisalLine> Build(AppraisalData data, GameEventIdentifyObjectResponse appraisal)
        {
            var text = new ItemExamineText(data, appraisal);
            text.Build();
            return text.lines;
        }

        private EquipMask ValidLocations => appraisal.Hook?.ValidLocations ?? data.Object?.ValidLocations ?? EquipMask.None;
        private AmmoType AmmoType => appraisal.Hook?.AmmoType ?? data.Object?.AmmoType ?? AmmoType.None;
        private ObjectDescriptionFlag ObjectFlags => data.Object?.ObjectFlags ?? 0;
        // A hook answers for the item on it.
        // retail: ACCWeenieObject::IsHook with IsHookedItemHealer or IsHookedItemLockpick
        private bool Healer => (ObjectFlags & ObjectDescriptionFlag.Healer) != 0 || appraisal.Hook?.Flags.HasFlag(HookFlags.IsHealer) == true;
        private bool Lockpick => (ObjectFlags & ObjectDescriptionFlag.Lockpick) != 0 || appraisal.Hook?.Flags.HasFlag(HookFlags.IsLockpick) == true;

        private void Build()
        {
            Add(ints.TryGetValue(PropertyInt.Value, out var value) ? $"Value: {AppraisalSystem.Commas(value)}" : "Value: ???");
            Add(ints.TryGetValue(PropertyInt.EncumbranceVal, out var burden) ? $"Burden: {AppraisalSystem.Commas(burden)}" : "Burden: Unknown");
            Tinkering();
            var hasSet = Set();
            if (Ratings() || hasSet)
                Add(string.Empty);
            WeaponAndArmor();
            DefenseModifiers();
            ArmorModifiers();
            ShortMagic();
            SpecialProperties();
            if (strings.TryGetValue(PropertyString.Use, out var use))
                Add(use, gap: true);
            LevelLimits();
            WieldRequirements();
            UsageLimits();
            ItemLevel();
            ActivationRequirements();
            CasterData();
            BoostValue();
            HealKit();
            Capacity();
            Lock();
            ManaStone();
            RemainingUses();
            Craftsman();
            if (bools.TryGetValue(PropertyBool.IsSellable, out var sellable) && !sellable)
                Add("This item cannot be sold.");
            Rare();
            MagicInfo();
            Description();
        }

        // retail: ItemExamineUI::AddItemInfo; a gap leaves an empty line before the text.
        private void Add(string text, AppraisalTone tone = AppraisalTone.Normal, bool gap = false)
        {
            if (lines.Count == 0 && text.Length == 0)
                return;
            if (gap && lines.Count > 0)
                lines.Add(new AppraisalLine(string.Empty));
            foreach (var line in text.Split('\n'))
                lines.Add(new AppraisalLine(line, tone));
        }

        private static AppraisalTone Tone(bool changed, bool raised) =>
            !changed ? AppraisalTone.Normal : raised ? AppraisalTone.ModHigh : AppraisalTone.ModLow;

        private AppraisalTone Tone(ArmorMask mask) =>
            appraisal.ArmorEnchantments is { } e ? Tone((e.Highlights & mask) != 0, (e.Colors & mask) != 0) : AppraisalTone.Normal;

        private AppraisalTone Tone(WeaponMask mask) =>
            appraisal.WeaponEnchantments is { } e ? Tone((e.Highlights & mask) != 0, (e.Colors & mask) != 0) : AppraisalTone.Normal;

        private AppraisalTone Tone(ResistMask mask) =>
            appraisal.ResistEnchantments is { } e ? Tone((e.Highlights & mask) != 0, (e.Colors & mask) != 0) : AppraisalTone.Normal;

        private void Tinkering()
        {
            if (ints.TryGetValue(PropertyInt.NumTimesTinkered, out var tinkers))
                Add($"This item has been tinkered {tinkers} time{(tinkers > 1 ? "s" : string.Empty)}.");
            if (strings.TryGetValue(PropertyString.TinkerName, out var tinker))
                Add($"Last tinkered by {tinker}.");
            if (strings.TryGetValue(PropertyString.ImbuerName, out var imbuer))
                Add($"Imbued by {imbuer}.");
            if (ints.TryGetValue(PropertyInt.ItemWorkmanship, out var workmanship))
            {
                if (ints.TryGetValue(PropertyInt.NumItemsInMaterial, out var count) && count > 0)
                {
                    var average = (double)workmanship / count;
                    Add(string.Create(CultureInfo.InvariantCulture, $"Workmanship: {AppraisalSystem.WorkmanshipAdjective((int)(average + 0.5))} ({average:0.00})\n\nSalvaged from {count} items."));
                }
                else
                    Add($"Workmanship: {AppraisalSystem.WorkmanshipAdjective(workmanship)} ({workmanship})");
            }
            Add(string.Empty);
        }

        private bool Set()
        {
            if (!ints.TryGetValue(PropertyInt.EquipmentSetId, out var id) || AppraisalSystem.EquipmentSetName(id) is not { } name)
                return false;
            Add($"Set: {name}");
            return true;
        }

        private bool Ratings()
        {
            var ratings = new[]
            {
                (PropertyInt.GearDamage, "Dam"), (PropertyInt.GearDamageResist, "Dam Resist"), (PropertyInt.GearCrit, "Crit"),
                (PropertyInt.GearCritDamage, "Crit Dam"), (PropertyInt.GearCritResist, "Crit Resist"), (PropertyInt.GearCritDamageResist, "Crit Dam Resist"),
                (PropertyInt.GearOverpower, "Overpower%"), (PropertyInt.GearOverpowerResist, "Overpower Reduction%"), (PropertyInt.GearPKDamageRating, "PK Dam"),
                (PropertyInt.GearPKDamageResistRating, "PK Dam Resist"), (PropertyInt.GearHealingBoost, "Heal Boost"), (PropertyInt.GearNetherResist, "Nether Resist"),
                (PropertyInt.GearLifeResist, "Life Resist")
            }.Where(r => ints.GetValueOrDefault(r.Item1) > 0).Select(r => $"{r.Item2} {ints[r.Item1]}").ToList();
            if (ratings.Count > 0)
                Add("Ratings: " + string.Join(", ", ratings) + ".");
            var vitality = ints.GetValueOrDefault(PropertyInt.GearMaxHealth);
            if (vitality > 0)
                Add($"This item adds {vitality} Vitality.");
            if (ratings.Count == 0 && vitality <= 0)
                return false;
            Add(string.Empty);
            return true;
        }

        // retail: ItemExamineUI::Appraisal_ShowWeaponAndArmorData
        private void WeaponAndArmor()
        {
            var locations = ValidLocations;
            if ((locations & HeldOrAmmo) == 0)
            {
                if ((locations & Wearable) != 0 && AppraisalSystem.Coverage(data.Object?.Priority ?? 0) is { } coverage)
                    Add(coverage);
                return;
            }

            if ((locations & EquipMask.Shield) != 0)
                ShieldLevels();

            var launcher = (locations & EquipMask.MissileWeapon) != 0;
            var ammo = AmmoType;
            if (appraisal.Weapon is { } weapon)
                Weapon(weapon, locations, launcher, launcher && ammo != AmmoType.None);

            var kind = ammo switch { AmmoType.Arrow => 0, AmmoType.Bolt => 1, AmmoType.Atlatl => 2, _ => -1 };
            if (kind < 0)
                return;
            if (launcher)
                Add($"Uses {new[] { "arrows", "quarrels", "atlatl darts" }[kind]} as ammunition.");
            else if ((locations & EquipMask.MissileAmmo) != 0)
                Add($"Used as ammunition by {new[] { "bows", "crossbows", "atlatls" }[kind]}.");
        }

        private void ShieldLevels()
        {
            if (!ints.TryGetValue(PropertyInt.ArmorLevel, out var level))
            {
                Add("Shield Level: Unknown");
                return;
            }
            Add($"Base Shield Level: {level}", Tone(ArmorMask.ArmorLevel));
            var skill = data.ShieldAdvancement < SkillAdvancementClass.Specialized ? data.ShieldSkill / 2 : data.ShieldSkill;
            Add($"Effective Shield Level : {Math.Min(skill, level)} (with Shield skill)");
        }

        private void Weapon(WeaponProfile weapon, EquipMask locations, bool launcher, bool launcherWithAmmo)
        {
            if (AppraisalSystem.WeaponSkillName(weapon.Skill) is { } skill)
            {
                var type = ints.GetValueOrDefault(PropertyInt.WeaponType) switch
                {
                    1 => " (Unarmed Weapon)", 2 => " (Sword)", 3 => " (Axe)", 4 => " (Mace)", 5 => " (Spear)",
                    6 => " (Dagger)", 7 => " (Staff)", 8 => " (Bow)", 9 => " (Crossbow)", 10 => " (Thrown)", _ => string.Empty
                };
                Add($"Skill: {skill}{type}");
            }

            var label = launcherWithAmmo ? "Damage Bonus: " : "Damage: ";
            var damage = (int)weapon.Damage;
            if (damage <= -1)
                Add(label + "Unknown");
            else
            {
                var types = launcherWithAmmo ? string.Empty
                    : weapon.DamageType == DamageType.Undef ? ", unknown type" : ", " + AppraisalSystem.DamageTypeName(weapon.DamageType);
                var minimum = (1.0 - weapon.DamageVariance) * damage;
                var range = damage - minimum > 0.0002
                    ? $"{minimum.ToString(minimum >= 10.0 ? "G4" : "G3", CultureInfo.InvariantCulture)} - {damage}"
                    : damage.ToString(CultureInfo.InvariantCulture);
                var tone = Tone(WeaponMask.Damage);
                Add(label + range + types, tone != AppraisalTone.Normal ? tone : Tone(WeaponMask.DamageVariance));
            }

            var elemental = ints.GetValueOrDefault(PropertyInt.ElementalDamageBonus);
            if (elemental > 0)
                Add($"Elemental Damage Bonus: {elemental}, {AppraisalSystem.DamageTypeName(weapon.DamageType)}.");

            if (launcherWithAmmo)
            {
                if (appraisal.Success)
                    Add($"Damage Modifier: {AppraisalSystem.Modifier(weapon.DamageModifier)}.", Tone(WeaponMask.DamageMod));
                else
                    Add("Damage Modifier: Unknown");
            }

            if ((locations & (EquipMask.MeleeWeapon | EquipMask.MissileWeapon | EquipMask.TwoHanded)) != 0)
            {
                var time = (int)weapon.Time;
                if (time <= -1)
                {
                    Add("Speed:  Unknown");
                    if (launcher)
                        Add("Range:  Unknown");
                }
                else
                {
                    Add($"Speed: {AppraisalSystem.WeaponTimeName(time)} ({time})", Tone(WeaponMask.Speed));
                    if (launcher)
                    {
                        var yards = Math.Min(85.0, weapon.MaxVelocity * weapon.MaxVelocity * 0.1020408163265306 * 1.094);
                        var shown = yards >= 10.0 ? (int)yards - (int)yards % 5 : (int)Math.Ceiling(yards);
                        Add($"Range: {shown} yds.{(weapon.MaxVelocityEstimated != 0 ? " (based on STRENGTH 100)" : string.Empty)}");
                    }
                }
            }

            if (weapon.Offense != 1.0 && !launcherWithAmmo)
                Add($"Bonus to Attack Skill: {AppraisalSystem.Modifier(weapon.Offense)}.", Tone(WeaponMask.AttackSkill));
        }

        private void DefenseModifiers()
        {
            if (floats.TryGetValue(PropertyFloat.WeaponDefense, out var melee) && melee != 1.0)
                Add($"Bonus to Melee Defense: {AppraisalSystem.SmallModifier(melee)}.", Tone(WeaponMask.MeleeDefense));
            if (floats.TryGetValue(PropertyFloat.WeaponMissileDefense, out var missile) && missile != 1.0)
                Add($"Bonus to Missile Defense: {AppraisalSystem.SmallModifier(missile)}.");
            if (floats.TryGetValue(PropertyFloat.WeaponMagicDefense, out var magic) && magic != 1.0)
                Add($"Bonus to Magic Defense: {AppraisalSystem.SmallModifier(magic)}.");
        }

        private void ArmorModifiers()
        {
            if (appraisal.Armor is not { } armor || !ints.TryGetValue(PropertyInt.ArmorLevel, out var level) || level <= 0)
                return;

            Add($"\nArmor Level: {AppraisalSystem.Commas(level)}", Tone(ArmorMask.ArmorLevel));
            foreach (var (name, vulnerability, modifier, mask) in new[]
            {
                ("Slashing", "Your armor will rend and slash you if hit.", armor.Slashing, ArmorMask.SlashingProtection),
                ("Piercing", "Your armor will cave in and pierce you if hit.", armor.Piercing, ArmorMask.PiercingProtection),
                ("Bludgeoning", "Your armor will shatter and bruise you if hit.", armor.Bludgeoning, ArmorMask.BludgeoningProtection),
                ("Fire", "Your armor is flammable.", armor.Fire, ArmorMask.FireProtection),
                ("Cold", "Your armor is unnaturally cold.", armor.Cold, ArmorMask.ColdProtection),
                ("Acid", "Your armor itches and burns your skin.", armor.Acid, ArmorMask.AcidProtection),
                ("Electric", "Your armor is extremely conductive.", armor.Lightning, ArmorMask.LightningProtection),
                ("Nether", "Your armor is infused with shadow.", armor.Nether, (ArmorMask)0x100)
            })
                Add(AppraisalSystem.DamageResistance(name, vulnerability, level, modifier), Tone(mask));
        }

        private void ShortMagic()
        {
            if (appraisal.Spells is not { Count: > 0 } spells)
                return;
            if (!appraisal.Success)
            {
                Add("Spells: unknown.", gap: true);
                return;
            }
            var names = spells.Where(s => (s & 0x80000000u) == 0).Select(s => Spell(s)?.Name).Where(n => n != null).ToList();
            if (names.Count > 0)
                Add("Spells: " + string.Join(", ", names), gap: true);
        }

        private static SpellBase Spell(uint id) =>
            DatManager.PortalDat?.SpellTable?.Spells.TryGetValue(id & 0x7FFFFFFFu, out var spell) == true ? spell : null;

        // retail: ItemExamineUI::Appraisal_ShowSpecialProperties
        private void SpecialProperties()
        {
            Add(string.Empty);

            if (ints.TryGetValue(PropertyInt.Unique, out var unique))
                Add($"\nYou can only carry {AppraisalSystem.Commas(unique)} of these items.");
            if (floats.TryGetValue(PropertyFloat.CooldownDuration, out var cooldown))
            {
                Add($"Cooldown When Used: {AppraisalSystem.DeltaTime((long)cooldown)}");
                if (ints.ContainsKey(PropertyInt.SharedCooldown))
                {
                    if (data.CooldownRemaining is { } remaining)
                        Add($"Cooldown Remaining: {AppraisalSystem.DeltaTime((long)remaining)}");
                    Add(string.Empty);
                }
            }
            if (ints.TryGetValue(PropertyInt.Cleaving, out var cleave) && cleave > 1)
            {
                Add($"Cleave: {cleave} enemies in front arc.");
                Add(string.Empty);
            }

            var properties = new List<string>();
            if (ints.TryGetValue(PropertyInt.SlayerCreatureType, out var slayer) && AppraisalSystem.CreatureName(slayer) is { } creature)
                properties.Add(slayer == 31 ? "Bael'Zharon's Hate" : creature + " slayer");
            if ((ints.GetValueOrDefault(PropertyInt.AttackType) & 0x79E0) != 0)
                properties.Add("Multi-Strike");

            var imbues = (uint)(ints.GetValueOrDefault(PropertyInt.ImbuedEffect) | ints.GetValueOrDefault(PropertyInt.ImbuedEffect2)
                | ints.GetValueOrDefault(PropertyInt.ImbuedEffect3) | ints.GetValueOrDefault(PropertyInt.ImbuedEffect4)
                | ints.GetValueOrDefault(PropertyInt.ImbuedEffect5));
            foreach (var (bit, name) in new[]
            {
                (0x1u, "Critical Strike"), (0x2u, "Crippling Blow"), (0x4u, "Armor Rending"), (0x8u, "Slash Rending"), (0x10u, "Pierce Rending"),
                (0x20u, "Bludgeon Rending"), (0x40u, "Acid Rending"), (0x4000u, "Nether Rending"), (0x80u, "Cold Rending"), (0x100u, "Lightning Rending"),
                (0x200u, "Fire Rending"), (0x400u, "+1 Melee Defense"), (0x800u, "+1 Missile Defense"), (0x1000u, "+1 Magic Defense"), (0x80000000u, "Phantasmal")
            })
            {
                if ((imbues & bit) != 0)
                    properties.Add(name);
            }

            if (floats.ContainsKey(PropertyFloat.AbsorbMagicDamage))
                properties.Add("Magic Absorbing");
            if (ints.GetValueOrDefault(PropertyInt.ResistMagic) >= 9999)
                properties.Add("Unenchantable");
            if (ints.GetValueOrDefault(PropertyInt.Attuned) is 1 or 2)
                properties.Add("Attuned");
            if (ints.TryGetValue(PropertyInt.Bonded, out var bonded) && AppraisalSystem.BondedName(bonded) is { } bond)
                properties.Add(bond);
            if (bools.GetValueOrDefault(PropertyBool.Retained))
                properties.Add("Retained");
            if (floats.ContainsKey(PropertyFloat.CriticalMultiplier))
                properties.Add("Crushing Blow");
            if (floats.ContainsKey(PropertyFloat.CriticalFrequency))
                properties.Add("Biting Strike");
            if (floats.ContainsKey(PropertyFloat.IgnoreArmor))
                properties.Add("Armor Cleaving");
            if (floats.ContainsKey(PropertyFloat.ResistanceModifier) && ints.TryGetValue(PropertyInt.ResistanceModifierType, out var cleaved))
                properties.Add($"Resistance Cleaving: {AppraisalSystem.DamageTypeName((DamageType)cleaved)}");
            if (dataIds.ContainsKey(PropertyDataId.ProcSpell))
                properties.Add("Cast on Strike");
            if (bools.GetValueOrDefault(PropertyBool.Ivoryable))
                properties.Add("Ivoryable");
            if (bools.GetValueOrDefault(PropertyBool.Dyable))
                properties.Add("Dyeable");

            var added = properties.Count > 0 || imbues != 0;
            if (properties.Count > 0)
                Add("Properties: " + string.Join(", ", properties));
            if (imbues != 0)
                Add("This item cannot be further imbued.");
            if (bools.GetValueOrDefault(PropertyBool.AutowieldLeft))
            {
                Add("This item is tethered to the left side.");
                added = true;
            }
            if (added)
                Add(string.Empty);
        }

        private void LevelLimits()
        {
            var minimum = ints.GetValueOrDefault(PropertyInt.MinLevel);
            var maximum = ints.GetValueOrDefault(PropertyInt.MaxLevel);
            var limit = minimum <= 0 ? (maximum <= 0 ? null : $"Level {maximum} or below.")
                : maximum <= 0 ? $"Level {minimum} or greater."
                : minimum == maximum ? $"Level {minimum}."
                : $"Levels {minimum} to {maximum}.";
            if (limit != null)
                Add("Restricted to characters of " + limit, gap: true);
            if (strings.TryGetValue(PropertyString.AppraisalPortalDestination, out var destination))
                Add($"Destination: {destination}", gap: true);
        }

        private void WieldRequirements()
        {
            if (bools.GetValueOrDefault(PropertyBool.AppraisalHasAllowedWielder))
                Add($"Wield requires {strings.GetValueOrDefault(PropertyString.CraftsmanName) ?? "the original owner"}");
            var account = ints.GetValueOrDefault(PropertyInt.AccountRequirements);
            if (account != 0)
                Add(account == 1 ? "Use requires Throne of Destiny." : string.Empty);
            if (ints.TryGetValue(PropertyInt.HeritageSpecificArmor, out var heritage) && AppraisalSystem.HeritageName(heritage) is { } heritageName)
                Add($"Wield requires {heritageName}");

            var slots = new[]
            {
                (PropertyInt.WieldRequirements, PropertyInt.WieldSkillType, PropertyInt.WieldDifficulty),
                (PropertyInt.WieldRequirements2, PropertyInt.WieldSkillType2, PropertyInt.WieldDifficulty2),
                (PropertyInt.WieldRequirements3, PropertyInt.WieldSkillType3, PropertyInt.WieldDifficulty3),
                (PropertyInt.WieldRequirements4, PropertyInt.WieldSkillType4, PropertyInt.WieldDifficulty4)
            };
            for (var i = 0; i < slots.Length; i++)
            {
                if (!ints.TryGetValue(slots[i].Item1, out var requirement) || !ints.TryGetValue(slots[i].Item2, out var type)
                    || !ints.TryGetValue(slots[i].Item3, out var difficulty))
                    continue;

                var prefix = requirement is 2 or 4 or 6 ? "base " : string.Empty;
                var text = requirement switch
                {
                    1 or 2 => $"{prefix}{AppraisalSystem.InqSkillName(type)} {difficulty}",
                    3 or 4 => $"{prefix}{AppraisalSystem.AttributeName(type)} {difficulty}",
                    5 or 6 => $"{prefix}{AppraisalSystem.VitalName(type)} {difficulty}",
                    7 => $"level {difficulty}",
                    8 => $"{Trained(difficulty, i)} {AppraisalSystem.InqSkillName(type)}",
                    9 or 10 => $"{Standing(type)} {difficulty}",
                    11 => $"{AppraisalSystem.CreatureName(difficulty)} type",
                    12 => $"{AppraisalSystem.HeritageName(difficulty)} race",
                    _ => null
                };
                if (text == null)
                    return;
                Add($"Wield requires {text}");
            }
        }

        // Retail capitalises the word in the fourth slot only.
        private static string Trained(int advancement, int slot)
        {
            var word = advancement == (int)SkillAdvancementClass.Specialized ? "specialized" : "trained";
            return slot == 3 ? char.ToUpperInvariant(word[0]) + word[1..] : word;
        }

        private static string Standing(int property) => property switch
        {
            287 => "Standing with the Celestial Hand",
            288 => "Standing with the Eldrytch Web",
            289 => "Standing with the Radiant Blood",
            _ => "unknown quality"
        };

        private void UsageLimits()
        {
            var first = true;
            void Limit(string text)
            {
                if (first)
                    Add(string.Empty);
                first = false;
                Add(text);
            }

            var level = ints.GetValueOrDefault(PropertyInt.UseRequiresLevel);
            if (level > 0)
                Limit($"Use requires level {level}.");
            var skill = ints.GetValueOrDefault(PropertyInt.UseRequiresSkill);
            var skillLevel = ints.GetValueOrDefault(PropertyInt.UseRequiresSkillLevel);
            if (skill != 0 && skillLevel != 0)
                Limit($"Use requires {AppraisalSystem.SkillName(skill)} of at least {skillLevel}.");
            var specialized = ints.GetValueOrDefault(PropertyInt.UseRequiresSkillSpec);
            if (specialized != 0)
                Limit($"Use requires specialized {AppraisalSystem.SkillName(specialized)}.");
        }

        private void ItemLevel()
        {
            var baseXp = int64s.GetValueOrDefault(PropertyInt64.ItemBaseXp);
            var maximum = ints.GetValueOrDefault(PropertyInt.ItemMaxLevel);
            var scheme = (ItemXpStyle)ints.GetValueOrDefault(PropertyInt.ItemXpStyle);
            if (baseXp > 0 && maximum > 0 && scheme > 0)
            {
                var xp = int64s.GetValueOrDefault(PropertyInt64.ItemTotalXp);
                var level = TotalXpToLevel(xp, baseXp, maximum, scheme);
                var next = LevelToTotalXp(Math.Min(level + 1, maximum), baseXp, scheme);
                Add($"Item Level: {level} / {maximum}");
                Add($"Item XP: {AppraisalSystem.Commas(xp)} / {AppraisalSystem.Commas(next)}");
                Add(string.Empty);
            }
            if (ints.GetValueOrDefault(PropertyInt.CloakWeaveProc) == 2)
            {
                Add("This cloak has a chance to reduce an incoming attack by 200 damage.");
                Add(string.Empty);
            }
        }

        // retail: ExperienceSystem::ItemTotalXPToLevel
        private static int TotalXpToLevel(long xp, long baseXp, int maximum, ItemXpStyle scheme)
        {
            var level = 0;
            if (scheme == ItemXpStyle.Fixed)
                level = (int)Math.Min(xp / baseXp, maximum);
            else if (scheme is ItemXpStyle.ScalesWithLevel or ItemXpStyle.FixedPlusBase)
            {
                for (var cost = baseXp; level < maximum && xp >= cost; level++)
                {
                    xp -= cost;
                    cost = scheme == ItemXpStyle.ScalesWithLevel ? cost * 2 : cost + baseXp;
                }
            }
            return level;
        }

        // retail: ExperienceSystem::ItemLevelToTotalXP
        private static long LevelToTotalXp(int level, long baseXp, ItemXpStyle scheme) => scheme switch
        {
            ItemXpStyle.Fixed => level * baseXp,
            ItemXpStyle.ScalesWithLevel => ((1L << level) - 1) * baseXp,
            ItemXpStyle.FixedPlusBase => baseXp * level * (level + 1) / 2,
            _ => 0
        };

        private void ActivationRequirements()
        {
            if (!appraisal.Success)
                return;

            var requirements = new List<string>();
            var arcane = ints.GetValueOrDefault(PropertyInt.ItemDifficulty);
            if (arcane > 0)
                requirements.Add($"Arcane Lore: {arcane}");
            var rank = ints.GetValueOrDefault(PropertyInt.ItemAllegianceRankLimit);
            if (rank >= 1)
                requirements.Add($"Allegiance Rank: {rank}");
            if (ints.GetValueOrDefault(PropertyInt.HeritageGroup) is var heritage && heritage != 0 && AppraisalSystem.HeritageName(heritage) is { } heritageName)
                requirements.Add(heritageName);
            var skillLevel = ints.GetValueOrDefault(PropertyInt.ItemSkillLevelLimit);
            if (skillLevel > 0 && ints.TryGetValue(PropertyInt.AppraisalItemSkill, out var skill) && AppraisalSystem.InqSkillName(skill) is { } skillName)
                requirements.Add($"{skillName}: {skillLevel}");
            var attributeLevel = ints.GetValueOrDefault(PropertyInt.ItemAttributeLevelLimit);
            if (attributeLevel > 0 && ints.TryGetValue(PropertyInt.ItemAttributeLimit, out var attribute) && AppraisalSystem.AttributeName(attribute) is { Length: > 0 } attributeName)
                requirements.Add($"{attributeName}: {attributeLevel}");
            var vitalLevel = ints.GetValueOrDefault(PropertyInt.ItemAttribute2ndLevelLimit);
            if (vitalLevel > 0 && ints.TryGetValue(PropertyInt.ItemAttribute2ndLimit, out var vital) && AppraisalSystem.VitalName(vital) is { Length: > 0 } vitalName)
                requirements.Add($"{vitalName}: {vitalLevel}");
            if (requirements.Count > 0)
                Add("Activation requires " + string.Join(", ", requirements));

            if (bools.GetValueOrDefault(PropertyBool.AppraisalHasAllowedActivator))
                Add($"This item can only be activated by {strings.GetValueOrDefault(PropertyString.CraftsmanName) ?? "the original owner"}.");
        }

        private void CasterData()
        {
            if (floats.TryGetValue(PropertyFloat.ManaConversionMod, out var conversion))
                Add($"Bonus to Mana Conversion: {AppraisalSystem.Modifier(conversion + 1.0)}.", Tone(ResistMask.ManaConversionMod), gap: true);
            if (floats.TryGetValue(PropertyFloat.ElementalDamageMod, out var elemental) && ints.TryGetValue(PropertyInt.DamageType, out var type))
            {
                var tone = Tone(ResistMask.ElementalDamageMod);
                // The PK share of the bonus in 11.6096.
                var versusPlayers = (elemental - 1.0) * 0.5 + 1.0;
                Add($"Damage bonus for {AppraisalSystem.DamageTypeName((DamageType)type)} spells:", tone, gap: true);
                Add($" vs. Monsters: {AppraisalSystem.SmallModifier(elemental)}.", tone);
                Add($" vs. Players: {AppraisalSystem.SmallModifier(versusPlayers)}.", tone);
            }
        }

        private void BoostValue()
        {
            if (Healer || !ints.TryGetValue(PropertyInt.BoostValue, out var amount)
                || !ints.TryGetValue(PropertyInt.BoosterEnum, out var vital))
                return;
            var (name, verb) = vital switch
            {
                2 => ("Health", "used"),
                4 => ("Stamina", "consumed"),
                6 => ("Mana", "used"),
                _ => (null, null)
            };
            if (name != null)
                Add($"{(amount < 0 ? "Depletes" : "Restores")} {Math.Abs(amount)} {name} when {verb}.", gap: true);
        }

        private void HealKit()
        {
            if (!Healer)
                return;
            if (ints.TryGetValue(PropertyInt.BoostValue, out var bonus))
                Add($"Bonus to Healing Skill: {bonus}", gap: true);
            if (floats.TryGetValue(PropertyFloat.HealkitMod, out var restoration))
                Add($"Restoration Bonus: {(int)(restoration * 100.0)}%");
        }

        private void Capacity()
        {
            // An occupied hook shows neither its own room nor pages.
            if (appraisal.Hook != null)
                return;

            // retail reads the capacity bytes as signed: 255 is -1, no limit, and gets no line
            var items = (sbyte)(data.Object?.ItemsCapacity ?? 0);
            var containers = (sbyte)(data.Object?.ContainersCapacity ?? 0);
            var capacity = items > 0 ? (containers > 0 ? $"{items} items and {containers} containers" : $"{items} items")
                : containers > 0 ? $"{containers} containers" : null;
            if (capacity != null)
                Add($"Can hold up to {capacity}.", gap: true);
            if (ints.TryGetValue(PropertyInt.AppraisalMaxPages, out var maximum) && ints.TryGetValue(PropertyInt.AppraisalPages, out var pages))
                Add($"{pages} of {maximum} pages full.", gap: true);
        }

        private void Lock()
        {
            if (KnownObject.IsHook(data.Object))
                return;

            var hasResistance = ints.TryGetValue(PropertyInt.ResistLockpick, out var resistance);
            if (bools.TryGetValue(PropertyBool.Locked, out var locked))
            {
                if (!locked)
                {
                    Add("Unlocked", gap: true);
                    return;
                }
                Add("Locked", gap: true);
                if (!hasResistance)
                    Add("You can't tell how hard the lock is to pick.", gap: true);
                else if (ints.TryGetValue(PropertyInt.AppraisalLockpickSuccessPercent, out var percent)
                    && AppraisalSystem.LockpickDifficulty(percent) is { } difficulty)
                    Add($"The lock looks {difficulty} to pick (Resistance {resistance}).", gap: true);
            }
            else if (hasResistance && resistance != 0)
                Add($"Bonus to Lockpick Skill: {(resistance > 0 ? "+" : string.Empty)}{resistance}", gap: true);
        }

        // Only for an item without spells; a caster's mana is in the magic block.
        private void ManaStone()
        {
            if (appraisal.Spells is { Count: > 0 })
                return;
            if (ints.TryGetValue(PropertyInt.ItemCurMana, out var mana))
                Add($"Stored Mana: {mana}");
            if (floats.TryGetValue(PropertyFloat.ItemEfficiency, out var efficiency))
                Add($"Efficiency: {(int)(efficiency * 100.0)}%");
            if (floats.TryGetValue(PropertyFloat.ManaStoneDestroyChance, out var destruction))
                Add($"Chance of Destruction: {(int)(destruction * 100.0)}%");
        }

        private void RemainingUses()
        {
            if (ints.TryGetValue(PropertyInt.NumKeys, out var keys))
                Add($"Contains {keys} key{(keys == 1 ? string.Empty : "s")}.");
            if (bools.GetValueOrDefault(PropertyBool.UnlimitedUse))
                Add("Number of uses remaining:  Unlimited");
            else if (ints.TryGetValue(PropertyInt.Structure, out var uses))
                Add($"Number of uses remaining: {uses}");
            else if (!appraisal.Success && (Healer || Lockpick))
                Add("Number of uses remaining:  Unknown", gap: true);
        }

        private void Craftsman()
        {
            if (!bools.GetValueOrDefault(PropertyBool.AppraisalHasAllowedWielder) && !bools.GetValueOrDefault(PropertyBool.AppraisalHasAllowedActivator)
                && strings.TryGetValue(PropertyString.CraftsmanName, out var craftsman))
                Add($"Created by {craftsman}.");
        }

        private void Rare()
        {
            if (bools.GetValueOrDefault(PropertyBool.RareUsesTimer))
                Add("This rare item has a timer restriction of 3 minutes. You will not be able to use another rare item with a timer within 3 minutes of using this one.", gap: true);
            if (ints.TryGetValue(PropertyInt.RareId, out var rare))
                Add($"Rare #{rare}", gap: true);
        }

        // retail: ItemExamineUI::Appraisal_ShowMagicInfo
        private void MagicInfo()
        {
            if (appraisal.Spells is not { Count: > 0 } spells)
                return;
            if (!appraisal.Success)
            {
                Add("Spells: unknown.", gap: true);
                return;
            }

            var descriptions = "Spell Descriptions:";
            var enchantments = "Enchantments:\n";
            bool hasSpell = false, hasEnchantment = false;
            foreach (var id in spells)
            {
                if (Spell(id) is not { } spell)
                    continue;
                var entry = $"\n~ {spell.Name}: {spell.Desc}";
                if ((id & 0x80000000u) != 0)
                {
                    enchantments += entry;
                    hasEnchantment = true;
                }
                else
                {
                    descriptions += entry;
                    hasSpell = true;
                }
            }

            if (hasSpell)
            {
                if (ints.TryGetValue(PropertyInt.ItemSpellcraft, out var spellcraft))
                    Add($"Spellcraft: {spellcraft}.");
                if (ints.TryGetValue(PropertyInt.ItemCurMana, out var mana) && ints.TryGetValue(PropertyInt.ItemMaxMana, out var maximum))
                    Add($"Mana: {mana} / {maximum}.");
                if (floats.TryGetValue(PropertyFloat.ManaRate, out var rate))
                    Add($"Mana Cost: 1 point per {(long)(Math.Abs(1.0 / rate) + 0.5)} seconds.");
                else if (ints.TryGetValue(PropertyInt.ItemManaCost, out var cost))
                    Add(cost <= 0 ? $"Mana Cost: {cost}." : $"Mana Cost: {cost}.\n(Can be reduced by the Mana Conversion skill)", gap: true);
                Add(descriptions, gap: true);
            }
            if (hasEnchantment)
                Add(enchantments, gap: true);
        }

        // retail: ItemExamineUI::Appraisal_ShowDescription
        private void Description()
        {
            Lifespan();

            if (strings.TryGetValue(PropertyString.LongDesc, out var description))
            {
                if (strings.TryGetValue(PropertyString.GearPlatingName, out var plating))
                    description = plating;
                if (ints.TryGetValue(PropertyInt.AppraisalLongDescDecoration, out var decoration))
                    description = Decorate(description, decoration);
                Add(string.Empty);
                Add(description);
            }
            else if (strings.TryGetValue(PropertyString.ShortDesc, out var shortDescription))
            {
                Add(string.Empty);
                Add(shortDescription);
            }

            if (ints.TryGetValue(PropertyInt.PortalBitmask, out var portal))
            {
                var limits = string.Empty;
                foreach (var (bit, limit) in new[]
                {
                    (2, "Player Killers may not use this portal."), (4, "Lite Player Killers may not use this portal."),
                    (8, "Non-Player Killers may not use this portal."), (0x20, "This portal cannot be recalled nor linked to."),
                    (0x10, "This portal cannot be summoned.")
                })
                {
                    if ((portal & bit) != 0)
                        limits += limit + "\n";
                }
                Add(string.Empty);
                Add(limits);
            }

            if (int64s.TryGetValue(PropertyInt64.AugmentationCost, out var augmentation))
            {
                var cost = UiElement.FormatStringTableText(ExamineStringTableId, SpellTable.ComputeHash(AugmentationCostToken),
                    augmentation.ToString("N0", CultureInfo.InvariantCulture), null);
                if (cost != null)
                    Add(cost.Trim('\n'));
            }
        }

        private void Lifespan()
        {
            if (!ints.ContainsKey(PropertyInt.Lifespan) || !ints.ContainsKey(PropertyInt.CreationTimestamp)
                || !ints.TryGetValue(PropertyInt.RemainingLifespan, out var seconds))
                return;
            if (seconds < 0)
            {
                Add("This item is in the act of disintegrating.");
                return;
            }

            var text = "This item expires in ";
            foreach (var (length, unit) in new[] { (31536000, "years"), (86400, "days"), (3600, "hours"), (60, "minutes") })
            {
                if (seconds <= length)
                    continue;
                text += $"{seconds / length} {unit}, ";
                seconds %= length;
            }
            Add(text + $"{seconds} seconds.");
        }

        private string Decorate(string description, int decoration)
        {
            var before = string.Empty;
            if ((decoration & 1) != 0 && ints.TryGetValue(PropertyInt.ItemWorkmanship, out var workmanship))
                before = AppraisalSystem.WorkmanshipAdjective(workmanship) + " ";
            if (ints.GetValueOrDefault(PropertyInt.MaterialType) is var material && material > 0 && AppraisalSystem.MaterialName(material) is { } name)
            {
                before += name + " ";
                description = description.Replace(name, string.Empty).Trim();
            }
            var after = string.Empty;
            if ((decoration & 4) != 0 && ints.TryGetValue(PropertyInt.GemCount, out var count) && ints.TryGetValue(PropertyInt.GemType, out var gem))
                after = $", set with {count} {AppraisalSystem.GemName(gem, count)}";
            return before + description + after;
        }
    }
}
