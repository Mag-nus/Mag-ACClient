using System;

using ACE.Entity.Enum;

namespace Mag_ACClient.Core.Creation
{
    /// <summary>
    /// A skill as character creation shows it: what it costs this heritage, and how far it is trained.
    /// </summary>
    /// <param name="TrainedCost">The credits training takes.</param>
    /// <param name="SpecializedCost">The credits specializing takes in all, training included.</param>
    public readonly record struct CreationSkill(Skill Id, string Name, int TrainedCost, int SpecializedCost, SkillAdvancementClass Level);
}
