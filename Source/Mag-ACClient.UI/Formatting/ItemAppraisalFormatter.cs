using System;
using System.Collections.Generic;

using ACE.Entity.Enum;
using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.Structures;

namespace Mag_ACClient.UI
{
    public enum AppraisalTone
    {
        Normal = 0,
        ModHigh = 1,
        ModLow = 2,
        AssessFailed = 3
    }

    public enum AppraisalKind
    {
        Item = 0,
        Creature = 1,
        Spell = 2
    }

    public readonly record struct AppraisalLine(string Text, AppraisalTone Tone = AppraisalTone.Normal);

    public readonly record struct AppraisalStatRow(string Label, string Value, AppraisalTone Tone = AppraisalTone.Normal);

    public readonly record struct SpellComponentRequirement(string Name, uint IconId, uint WeenieClassId);

    /// <summary>
    /// Input model for retail item, creature/character, and spell examine formatting.
    /// </summary>
    public sealed class AppraisalData
    {
        public uint ObjectId { get; set; }
        public AppraisalKind Kind { get; set; }
        public string Name { get; set; }
        public string PluralName { get; set; }
        public int StackSize { get; set; } = 1;
        public bool AppraisalFailed { get; set; }

        /// <summary>The server's answer; null on the spell page.</summary>
        public GameEventIdentifyObjectResponse? Appraisal { get; set; }
        public WeenieDescription? Object { get; set; }
        public int ShieldSkill { get; set; }
        public SkillAdvancementClass ShieldAdvancement { get; set; }
        public double? CooldownRemaining { get; set; }

        public string Inscription { get; set; }
        public string ScribeName { get; set; }
        public bool IsInscribable { get; set; }
        public bool CanEditInscription { get; set; }
        public bool IsCreature { get; set; }
        public bool IsPlayer { get; set; }
        public bool IsCharacterPage { get; set; }
        public int? Level { get; set; }
        public string Species { get; set; }
        public string Heritage { get; set; }
        public string Profession { get; set; }
        public string PkStatusText { get; set; }
        public string AllegianceName { get; set; }
        public List<AppraisalStatRow> CreatureStats { get; } = new List<AppraisalStatRow>();
        public List<AppraisalStatRow> CreatureRows { get; } = new List<AppraisalStatRow>();
        public string SpellSchoolName { get; set; }
        public uint SpellLevel { get; set; }
        public uint SpellManaCost { get; set; }
        public uint SpellManaMod { get; set; }
        public string SpellDurationText { get; set; }
        public string SpellRangeText { get; set; }
        public List<SpellComponentRequirement> SpellComponents { get; } = new List<SpellComponentRequirement>();
        public bool IsPlayerKillerLite { get; set; }
        public string Description { get; set; }

        public AppraisalKind EffectiveKind => Kind != AppraisalKind.Item ? Kind : (IsCreature ? AppraisalKind.Creature : AppraisalKind.Item);

        // retail: gmExaminationUI::SetTitleText
        public string DisplayTitle => StackSize >= 2 && !string.IsNullOrEmpty(Name)
            ? $"{AppraisalSystem.Commas(StackSize)} {PluralName ?? Name}"
            : (Name ?? string.Empty);
    }

    /// <summary>
    /// The text and colours of the examine panel.
    /// </summary>
    public static class ItemAppraisalFormatter
    {
        public const int VoidMagicSkillId = 43;

        public static UiColor ToneColor(AppraisalTone tone) => tone switch
        {
            AppraisalTone.ModHigh => new UiColor(0, 255, 0, 255),
            AppraisalTone.ModLow => new UiColor(255, 0, 0, 255),
            AppraisalTone.AssessFailed => new UiColor(255, 255, 0, 255),
            _ => UiColor.White
        };

        public static string FormatSkillName(int skillId, string datName)
        {
            if (skillId == VoidMagicSkillId && string.IsNullOrEmpty(datName))
                return "Void Magic";

            return datName ?? string.Empty;
        }

        /// <summary>The body lines of an item's page; empty for the other pages.</summary>
        public static List<AppraisalLine> Format(AppraisalData data) =>
            data?.Appraisal is { } appraisal && data.EffectiveKind == AppraisalKind.Item
                ? ItemExamineText.Build(data, appraisal)
                : new List<AppraisalLine>();
    }
}
