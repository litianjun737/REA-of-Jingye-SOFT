using System;
using System.Collections.Generic;

namespace Shixu
{
    /// <summary>不可变的周期完成历史快照，支持时间轴回溯与最近一期撤回。</summary>
    public class CompletionRecord
    {
        public string Id { get; set; }
        public string EntryId { get; set; }
        public string Title { get; set; }
        public string Category { get; set; }
        public DateTime ScheduledAt { get; set; }
        public DateTime SeriesSlotAt { get; set; }
        public bool WasOverridden { get; set; }
        public DateTime CompletedAt { get; set; }
        public DateTime AdvancedToAt { get; set; }
        public bool PreviousNotified { get; set; }
        public string CompletedBy { get; set; }

        public CompletionRecord Copy()
        {
            return (CompletionRecord)MemberwiseClone();
        }
    }

    /// <summary>日程簿持久化聚合根（v4 XML 格式）。</summary>
    public class AgendaBook
    {
        public const int CurrentVersion = 4;

        public int Version { get; set; }
        public List<Entry> Entries { get; set; }
        public List<CompletionRecord> Completions { get; set; }
        public List<TimelineEvent> Timeline { get; set; }

        public AgendaBook()
        {
            Version = CurrentVersion;
            Entries = new List<Entry>();
            Completions = new List<CompletionRecord>();
            Timeline = new List<TimelineEvent>();
        }
    }
}
