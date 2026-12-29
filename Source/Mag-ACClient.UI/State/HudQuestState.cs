using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

using Mag_ACClient.Core;

namespace Mag_ACClient.UI
{
    public readonly record struct HudContractEntry(
        uint ContractId,
        string Name,
        uint Stage,
        double TimeWhenDone,
        double TimeWhenRepeats,
        double ReceivedAtSeconds,
        string Description,
        string DescriptionProgress,
        string ContactName,
        string ContactLocationText,
        string AreaLocationText,
        bool HasTimerFlag,
        bool HasRepeatFlag);

    public sealed class HudContractsState
    {
        public List<HudContractEntry> Contracts { get; } = new List<HudContractEntry>();
        public uint SelectedContractId { get; set; }
        public int SortMode { get; set; }
        public bool SortDescending { get; set; }
        public double CurrentClockSeconds { get; set; }

        public static string FormatDeltaTime(double totalSeconds)
        {
            var secs = (long)Math.Max(0.0, Math.Floor(totalSeconds));
            var months = secs / 2592000L;
            secs %= 2592000L;
            var days = secs / 86400L;
            secs %= 86400L;
            var hours = secs / 3600L;
            secs %= 3600L;
            var minutes = secs / 60L;
            secs %= 60L;

            // retail: ClientUISystem::DeltaTimeToString, always with the seconds and a space after them
            var text = string.Empty;
            if (months > 0)
                text += $"{months}mo ";
            if (days > 0)
                text += $"{days}d ";
            if (hours > 0)
                text += $"{hours}h ";
            if (minutes > 0)
                text += $"{minutes}m ";
            return $"{text}{secs}s ";
        }

        public string FormatStatus(HudContractEntry entry)
        {
            if (entry.Stage == 1u)
                return "Available";
            if (entry.Stage == 2u)
                return "In Progress";
            if (entry.Stage == 3u)
            {
                if (entry.TimeWhenRepeats <= 0.0)
                    return entry.HasRepeatFlag ? "Available" : "Done";

                var elapsed = Math.Max(0.0, CurrentClockSeconds - entry.ReceivedAtSeconds);
                var remaining = entry.TimeWhenRepeats - elapsed;
                return remaining <= 0.0 ? "Available" : $"Done ({FormatDeltaTime(remaining)} to Repeat)";
            }
            if (entry.Stage >= 4u)
                return ContractState.FormatProgress(entry.DescriptionProgress, entry.Stage - 4u) ?? "In Progress";
            return "Unknown";
        }

        public string FormatTimer(HudContractEntry entry)
        {
            if (!entry.HasTimerFlag)
                return "None";
            if (entry.TimeWhenDone <= 0.0)
                return "Finished";

            var elapsed = Math.Max(0.0, CurrentClockSeconds - entry.ReceivedAtSeconds);
            var remaining = entry.TimeWhenDone - elapsed;
            return remaining <= 0.0 ? "Finished" : FormatDeltaTime(remaining);
        }

        // retail: gmContractsUI::RebuildContractListbox keeps the selected row's place in the list, not its contract
        public void Rebuild(Action change)
        {
            var row = GetSortedContracts().FindIndex(c => c.ContractId == SelectedContractId);
            change();
            var sorted = GetSortedContracts();
            SelectedContractId = row >= 0 && row < sorted.Count ? sorted[row].ContractId : 0u;
        }

        public List<HudContractEntry> GetSortedContracts()
        {
            var sorted = new List<HudContractEntry>(Contracts);
            sorted.Sort((a, b) =>
            {
                // retail: ContractInfoSortStatus, two finished ones by the time left until they repeat
                var cmp = SortMode != 1 ? string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase)
                    : a.Stage == 3u && b.Stage == 3u ? (a.ReceivedAtSeconds + a.TimeWhenRepeats).CompareTo(b.ReceivedAtSeconds + b.TimeWhenRepeats)
                    : string.Compare(FormatStatus(a), FormatStatus(b), StringComparison.OrdinalIgnoreCase);
                if (cmp == 0)
                    cmp = string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
                return SortDescending ? -cmp : cmp;
            });
            return sorted;
        }
    }

    public sealed class HudJournalPage
    {
        public int PageNumber { get; set; }
        public string Label { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Notes { get; set; } = string.Empty;
        public int Days { get; set; }
        public int Hours { get; set; }
        public int Minutes { get; set; }
        public bool HasLocation { get; set; }
        public double LocX { get; set; }
        public double LocY { get; set; }
        public bool TimerRunning { get; set; }
        public double TimerEndUnixSeconds { get; set; }

        public string FormatTimerStatus(double nowUnixSeconds)
        {
            if (!TimerRunning)
                return "None";
            var remaining = TimerEndUnixSeconds - nowUnixSeconds;
            return remaining <= 0.0 ? "Ready" : HudContractsState.FormatDeltaTime(remaining);
        }
    }

    public sealed class HudJournalState
    {
        public List<HudJournalPage> Pages { get; } = new List<HudJournalPage> { new HudJournalPage { PageNumber = 1 } };
        public int CurrentPageIndex { get; set; }
        public int SelectedListPageNumber { get; set; }
        public string SearchQuery { get; set; } = string.Empty;
        public string AppliedSearchFilter { get; set; } = string.Empty;
        public int SortColumn { get; set; }
        public bool SortDescending { get; set; }
        public string FilePath { get; set; }
        public bool Dirty { get; set; }
        // retail: gmJournalUI::GotoPage writes the timer boxes, which a journal with no file has empty until a page is turned
        public bool TimerBoxesWritten { get; set; }

        public HudJournalPage CurrentPage
        {
            get
            {
                if (Pages.Count == 0)
                    Pages.Add(new HudJournalPage { PageNumber = 1 });
                CurrentPageIndex = Math.Clamp(CurrentPageIndex, 0, Pages.Count - 1);
                return Pages[CurrentPageIndex];
            }
        }

        public HudJournalPage AddNewPage()
        {
            var page = new HudJournalPage { PageNumber = Pages.Count + 1 };
            Pages.Add(page);
            CurrentPageIndex = Pages.Count - 1;
            TimerBoxesWritten = true;
            Dirty = true;
            return page;
        }

        public bool DeletePageByNumber(int pageNumber)
        {
            var idx = Pages.FindIndex(p => p.PageNumber == pageNumber);
            if (idx < 0)
                return false;

            Pages.RemoveAt(idx);
            if (Pages.Count == 0)
                Pages.Add(new HudJournalPage { PageNumber = 1 });
            for (var i = 0; i < Pages.Count; i++)
                Pages[i].PageNumber = i + 1;
            CurrentPageIndex = 0;
            TimerBoxesWritten = true;
            AppliedSearchFilter = string.Empty;
            SelectedListPageNumber = 0;
            Dirty = true;
            return true;
        }

        public List<HudJournalPage> GetFilteredSortedPages(double nowUnixSeconds)
        {
            var result = new List<HudJournalPage>(Pages.Count);
            var q = AppliedSearchFilter;
            for (var i = 0; i < Pages.Count; i++)
            {
                var p = Pages[i];
                if (!string.IsNullOrEmpty(q)
                    && p.Title.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0
                    && p.Label.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0
                    && p.Notes.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0)
                    continue;
                result.Add(p);
            }

            result.Sort((a, b) =>
            {
                int cmp;
                if (SortColumn == 2)
                {
                    if (a.TimerRunning != b.TimerRunning)
                        cmp = a.TimerRunning ? -1 : 1;
                    else if (a.TimerRunning)
                        cmp = a.TimerEndUnixSeconds.CompareTo(b.TimerEndUnixSeconds);
                    else
                        cmp = a.PageNumber.CompareTo(b.PageNumber);
                }
                else
                {
                    cmp = SortColumn switch
                    {
                        1 => string.Compare(a.Title, b.Title, StringComparison.OrdinalIgnoreCase),
                        3 => string.Compare(a.Label, b.Label, StringComparison.OrdinalIgnoreCase),
                        _ => a.PageNumber.CompareTo(b.PageNumber)
                    };
                }
                if (cmp == 0)
                    cmp = a.PageNumber.CompareTo(b.PageNumber);
                return SortDescending ? -cmp : cmp;
            });
            return result;
        }

        public void LoadFromFile(string path)
        {
            FilePath = path;
            Pages.Clear();
            if (!string.IsNullOrEmpty(path) && File.Exists(path))
            {
                HudJournalPage cur = null;
                foreach (var rawLine in File.ReadAllLines(path))
                {
                    if (rawLine.StartsWith("<NEWP>", StringComparison.Ordinal))
                    {
                        cur = new HudJournalPage { PageNumber = Pages.Count + 1 };
                        Pages.Add(cur);
                        continue;
                    }
                    if (cur == null || rawLine.Length < 6)
                        continue;

                    var tag = rawLine.Substring(0, 6);
                    var val = rawLine.Substring(6);
                    if (val.Length > 0 && val[0] == ' ')
                        val = val.Substring(1);
                    switch (tag)
                    {
                        case "<LABE>": cur.Label = val; break;
                        case "<TITL>": cur.Title = val; break;
                        case "<NOTE>": cur.Notes = val.Replace('\t', '\n'); break;
                        case "<DAYS>": if (int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out var d)) cur.Days = Math.Clamp(d, 0, 99); break;
                        case "<HOUR>": if (int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out var h)) cur.Hours = Math.Clamp(h, 0, 99); break;
                        case "<MINU>": if (int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out var m)) cur.Minutes = Math.Clamp(m, 0, 99); break;
                        case "<LOC?>": cur.HasLocation = string.Equals(val.Trim(), "TRUE", StringComparison.OrdinalIgnoreCase); break;
                        case "<LOCX>": if (double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out var lx)) cur.LocX = lx; break;
                        case "<LOCY>": if (double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out var ly)) cur.LocY = ly; break;
                        case "<TIM?>": cur.TimerRunning = string.Equals(val.Trim(), "TRUE", StringComparison.OrdinalIgnoreCase); break;
                        case "<TIME>": if (double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out var ts)) cur.TimerEndUnixSeconds = ts; break;
                    }
                }
            }

            TimerBoxesWritten = Pages.Count > 0;
            if (Pages.Count == 0)
                Pages.Add(new HudJournalPage { PageNumber = 1 });
            CurrentPageIndex = 0;
            Dirty = false;
        }

        public void SaveToFile()
        {
            if (string.IsNullOrEmpty(FilePath))
                return;

            var lines = new List<string>(Pages.Count * 13);
            for (var i = 0; i < Pages.Count; i++)
            {
                var p = Pages[i];
                if (i > 0)
                    lines.Add(string.Empty);
                lines.Add("<NEWP>");
                lines.Add($"<LABE> {p.Label}");
                lines.Add($"<TITL> {p.Title}");
                lines.Add($"<NOTE> {p.Notes.Replace("\r", string.Empty).Replace('\n', '\t')}");
                lines.Add(string.Create(CultureInfo.InvariantCulture, $"<DAYS> {p.Days}"));
                lines.Add(string.Create(CultureInfo.InvariantCulture, $"<HOUR> {p.Hours}"));
                lines.Add(string.Create(CultureInfo.InvariantCulture, $"<MINU> {p.Minutes}"));
                lines.Add(p.HasLocation ? "<LOC?> TRUE" : "<LOC?> FALSE");
                lines.Add(string.Create(CultureInfo.InvariantCulture, $"<LOCX> {p.LocX:F6}"));
                lines.Add(string.Create(CultureInfo.InvariantCulture, $"<LOCY> {p.LocY:F6}"));
                lines.Add(p.TimerRunning ? "<TIM?> TRUE" : "<TIM?> FALSE");
                lines.Add(string.Create(CultureInfo.InvariantCulture, $"<TIME> {p.TimerEndUnixSeconds:F6}"));
            }
            ClientPaths.WriteAllTextAtomic(FilePath, string.Join(Environment.NewLine, lines) + Environment.NewLine);
            Dirty = false;
        }
    }
}
