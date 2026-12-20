using System;

using ACE.Entity.Enum;

namespace Mag_ACClient.UI
{
    public enum HudPanelTab
    {
        Inventory = 0,
        Paperdoll = 1,
        Spellbook = 2,
        Vendor = 3,
        Trade = 4,
        Map = 5,
        Journal = 6,
        Options = 7,
        Social = 8,
        Vitae = 9,
        Buffs = 10,
        Debuffs = 11,
        Book = 12,
        CharacterInfo = 13
    }

    public enum HudPowerBarMode
    {
        None = 0,
        Combat = 1,
        AdvancedCombat = 2,
        Jump = 3
    }

    public readonly record struct HudVitals(
        int Health,
        int MaxHealth,
        int Stamina,
        int MaxStamina,
        int Mana,
        int MaxMana,
        float HealthFoodPool = 0f,
        float StaminaFoodPool = 0f,
        float ManaFoodPool = 0f);

    public enum RadarBlipShape
    {
        Point = 1,
        Hollow = 2,
        X = 3,
        Cross = 4,
        Triangle = 5,
        InvertedTriangle = 6
    }

    public readonly record struct RadarBlip(
        float DeltaX,
        float DeltaY,
        UiColor Color,
        uint ObjectId = 0,
        string Name = null,
        float DeltaZ = 0f,
        RadarBlipShape Shape = RadarBlipShape.Cross,
        bool Selected = false);

    public readonly record struct HudConfirmationRequest(
        ConfirmationType Type,
        uint ContextId,
        string Text,
        bool IsLocal = false,
        Action<bool> LocalCallback = null);

    public sealed class HudScreenNotice
    {
        public string Text { get; init; }
        public UiColor Color { get; init; }
        public double RemainingSeconds { get; set; }
        public double TotalSeconds { get; init; }
    }
}
