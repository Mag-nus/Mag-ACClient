using System;
using System.Collections.Generic;

using ACE.DatLoader;
using ACE.Entity.Enum;
using Mag_ACClient.Assets;

namespace Mag_ACClient.UI
{
    public sealed class HudItemEntry
    {
        public uint ObjectId { get; init; }
        public string Name { get; init; } = string.Empty;
        public string PluralName { get; set; }

        /// <summary>
        /// The name, plural when the stack holds more than one.
        /// </summary>
        public string AppropriateName => StackCount > 1 ? PluralName ?? Name : Name;
        public ItemIconSpec Icon { get; init; }
        public int StackCount { get; set; } = 1;
        public int MaxStackSize { get; init; }
        public uint WeenieClassId { get; init; }
        public int Burden { get; init; }
        public int Value { get; init; }
        public EquipMask EquipSlot { get; init; }
        public EquipMask ValidLocations { get; init; }
        public uint Priority { get; init; }
        public bool IsContainer { get; init; }
        public int ItemsCapacity { get; init; }
        public int ContainersCapacity { get; init; }
        public int ItemCount { get; init; }
        public float StructureFraction { get; init; } = 1f;
        public float? ManaFraction { get; init; }
        public uint ContainerId { get; init; }
        public int SlotIndex { get; init; }
        public uint SpellId { get; init; }
        public bool Selected { get; set; }

        public float? CapacityFraction => IsContainer && ItemsCapacity > 0
            ? Math.Clamp(ItemCount / (float)ItemsCapacity, 0f, 1f)
            : null;
    }

    public sealed class HudShortcutEntry
    {
        public int SlotIndex { get; init; }
        public uint ObjectId { get; init; }
        public string Name { get; init; } = string.Empty;
        public ItemIconSpec Icon { get; init; }
        public int StackCount { get; init; } = 1;
        public float? CapacityFraction { get; init; }
        public float StructureFraction { get; init; } = 1f;
    }

    public sealed class HudGroundContainerState
    {
        public uint RootContainerId { get; set; }
        public HudItemEntry RootContainer { get; set; }
        public uint ActiveContainerId { get; set; }
        public List<HudItemEntry> SubContainers { get; } = new List<HudItemEntry>();
        public List<HudItemEntry> Items { get; } = new List<HudItemEntry>();
        public bool IsOpen => RootContainerId != 0;

        public void Clear()
        {
            RootContainerId = 0;
            RootContainer = null;
            ActiveContainerId = 0;
            SubContainers.Clear();
            Items.Clear();
        }
    }

    public enum HudItemDragSource
    {
        InventoryGrid = 0,
        SidePack = 1,
        Paperdoll = 2,
        GroundContainer = 3,
        GroundSubPack = 4,
        ToolbarShortcut = 5,
        World = 6,
        VendorSell = 7,
        Salvage = 8,
        Slumlord = 9
    }

    public readonly record struct HudItemDragPayload(
        HudItemEntry Item,
        HudItemDragSource Source,
        uint SourceContainerId,
        int SourceSlotIndex,
        EquipMask SourceEquipMask,
        int SplitAmount);

    public enum HudTargetCursorMode
    {
        ItemUse = 0,
        UseObject = 1,
        ExamineObject = 2
    }

    public readonly record struct HudUseTargetState(
        uint SourceObjectId,
        HudTargetCursorMode Mode = HudTargetCursorMode.ItemUse);
}
