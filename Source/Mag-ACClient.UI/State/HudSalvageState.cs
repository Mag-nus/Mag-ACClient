using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

using ACE.DatLoader;
using ACE.DatLoader.Entity;
using ACE.DatLoader.FileTypes;
using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using Mag_ACClient.Assets;

namespace Mag_ACClient.UI
{
    public readonly record struct HudSalvageResultEntry(string MaterialName, double Workmanship, uint Units);

    public sealed class HudSalvageState
    {
        public bool IsOpen { get; private set; }
        public uint ToolId { get; private set; }
        public string ToolName { get; private set; } = "Ust";
        public List<HudItemEntry> Items { get; } = new List<HudItemEntry>();
        public int ScrollOffset { get; set; }

        public bool CanSalvage => IsOpen && ToolId != 0 && Items.Count > 0;

        public void Open(uint toolId, string toolName = "Ust")
        {
            IsOpen = toolId != 0;
            ToolId = toolId;
            ToolName = string.IsNullOrWhiteSpace(toolName) ? "Ust" : toolName;
            Items.Clear();
            ScrollOffset = 0;
        }

        public void Close()
        {
            IsOpen = false;
            ToolId = 0;
            Items.Clear();
            ScrollOffset = 0;
        }

        public bool AddItem(HudItemEntry item)
        {
            if (!IsOpen || item == null || item.ObjectId == 0)
                return false;

            for (var i = 0; i < Items.Count; i++)
                if (Items[i].ObjectId == item.ObjectId)
                    return false;

            Items.Add(item);
            return true;
        }

        public bool RemoveItem(uint objectId)
        {
            for (var i = 0; i < Items.Count; i++)
                if (Items[i].ObjectId == objectId)
                {
                    Items.RemoveAt(i);
                    if (ScrollOffset > 0 && ScrollOffset >= Items.Count)
                        ScrollOffset = Math.Max(0, Items.Count - 1);
                    return true;
                }
            return false;
        }

        public void ClearItems()
        {
            Items.Clear();
            ScrollOffset = 0;
        }

        public bool Contains(uint objectId)
        {
            for (var i = 0; i < Items.Count; i++)
                if (Items[i].ObjectId == objectId)
                    return true;
            return false;
        }

        public string FormatHeaderText() => Items.Count == 0
            ? "Drag items into the window to salvage."
            : $"Ready to salvage {Items.Count} {(Items.Count == 1 ? "item" : "items")}. Right-click an item to remove it.";

        /// <summary>
        /// Formats retail chat lines for a GameEventSalvageOperationsResult (0x02B4).
        /// </summary>
        public static List<string> FormatResultMessages(
            string skillName,
            IReadOnlyList<HudSalvageResultEntry> results,
            IReadOnlyList<string> notSalvageableNames,
            int augmentationBonus)
        {
            var lines = new List<string>();
            if (results != null && results.Count > 0)
            {
                var parts = new List<string>(results.Count);
                for (var i = 0; i < results.Count; i++)
                {
                    var r = results[i];
                    parts.Add($"{r.Units.ToString(CultureInfo.InvariantCulture)} {r.MaterialName} (ws {r.Workmanship.ToString("F2", CultureInfo.InvariantCulture)})");
                }
                var joined = parts.Count == 1
                    ? parts[0]
                    : string.Join(", ", parts.GetRange(0, parts.Count - 1)) + " and " + parts[^1];
                var skill = string.IsNullOrWhiteSpace(skillName) ? "Salvaging" : skillName;
                var summary = $"You obtain {joined} using your knowledge of {skill}.";
                if (augmentationBonus > 0)
                    summary += $" Your augmentation has given you a return bonus of {augmentationBonus.ToString(CultureInfo.InvariantCulture)}%!";
                lines.Add(summary);
            }
            else if (notSalvageableNames == null || notSalvageableNames.Count == 0)
                lines.Add("Salvaging Failed!");

            if (notSalvageableNames != null && notSalvageableNames.Count > 0)
                lines.Add($"The following were not suitable for salvaging: {string.Join(", ", notSalvageableNames)}.");

            return lines;
        }
    }
}
