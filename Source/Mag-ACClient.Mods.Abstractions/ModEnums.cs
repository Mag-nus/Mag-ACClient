namespace Mag_ACClient.Mods
{
    public enum ModCategory
    {
        Utility,
        Server,
        Library,
        CoreUI
    }

    public enum ModStatus
    {
        Unloaded,
        Inactive,
        Active,
        RestartRequired,
        MissingDependency,
        VersionMismatch,
        Conflict,
        LoadFailure,
        NameConflict,
        Faulted
    }

    public enum ClientPhase
    {
        Pregame,
        EnteringWorld,
        InWorld,
        LoggingOut
    }

    public enum ModStorageScope
    {
        Global,
        Server,
        Account,
        Character,
        Custom
    }

    public enum ModProfileScope
    {
        Global,
        Server,
        Character
    }

    public enum ModAttackHeight
    {
        High = 1,
        Medium = 2,
        Low = 3
    }

    public enum ModMovementCommand
    {
        Forward,
        Backward,
        TurnLeft,
        TurnRight,
        StrafeLeft,
        StrafeRight
    }

    public enum ModChatChannel
    {
        Say,
        Tell,
        Fellowship,
        Allegiance,
        General,
        Trade,
        Lfg,
        Roleplay
    }

    public enum ModObjectClass
    {
        Unknown,
        Player,
        Vendor,
        Npc,
        Monster,
        Portal,
        Lifestone,
        Door,
        Corpse,
        Container,
        MeleeWeapon,
        MissileWeapon,
        WandStaffOrb,
        Armor,
        Clothing,
        Jewelry,
        Scroll,
        SpellComponent,
        Salvage,
        Gem,
        ManaStone,
        HealingKit,
        TradeNote,
        Food,
        Key,
        Lockpick,
        CraftTool,
        Book,
        Ammo,
        Money,
        Item
    }
}
