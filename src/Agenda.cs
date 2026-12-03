using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Serialization;

namespace Shixu
{
    public class Entry
    {
        public const string DefaultCategory = "默认";

        public string Id { get; set; }
        public string Title { get; set; }
        public string Category { get; set; }
        public DateTime At { get; set; }
        public DateTime BaseAt { get; set; }
        public bool Reminder { get; set; }
        public bool Completed { get; set; }
        public bool Notified { get; set; }
        public bool Unscheduled { get; set; }
        public RecurrenceRule Recurrence { get; set; }

        [XmlIgnore]
        public bool IsRecurring
        {
            get { return !Unscheduled && Recurrence != null && Recurrence.IsActive; }
        }

        [XmlIgnore]
        public bool HasOccurrenceOverride
        {
            get { return IsRecurring && BaseAt != DateTime.MinValue; }
        }

        [XmlIgnore]
        public string EffectiveCategory
        {
            get { return String.IsNullOrWhiteSpace(Category) ? DefaultCategory : Category.Trim(); }
        }

        public Entry Copy()
        {
            var copy = (Entry)MemberwiseClone();
            if (copy.Recurrence != null) copy.Recurrence = copy.Recurrence.Copy();
            return copy;
        }
    }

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

        public CompletionRecord Copy()
        {
            return (CompletionRecord)MemberwiseClone();
        }
    }

    public class AgendaBook
    {
        public int Version { get; set; }
        public List<Entry> Entries { get; set; }
        public List<CompletionRecord> Completions { get; set; }

        public AgendaBook()
        {
            Version = 3;
            Entries = new List<Entry>();
            Completions = new List<CompletionRecord>();
        }
    }

    public sealed class Agenda
    {
        readonly IAgendaStore store;
        List<Entry> items;
        List<CompletionRecord> completions;
        bool notificationsNeedSave;

        public IEnumerable<Entry> Items { get { return items.Select(e => e.Copy()); } }
        public IEnumerable<CompletionRecord> Completions { get { return completions.Select(c => c.Copy()); } }
        public bool HasPendingSave { get { return notificationsNeedSave; } }

        public IEnumerable<string> Categories
        {
            get
            {
                var set = new HashSet<string>(StringComparer.Ordinal);
                set.Add(Entry.DefaultCategory);
                foreach (var e in items) set.Add(e.EffectiveCategory);
                return set.OrderBy(c => c == Entry.DefaultCategory ? "" : c, StringComparer.Ordinal).ToList();
            }
        }

        public Agenda(string path) : this(new XmlAgendaStore(path)) { }

        public Agenda(IAgendaStore store)
        {
            if (store == null) throw new ArgumentNullException("store");
            this.store = store;
            var book = store.Load();
            if (book == null)
            {
                items = new List<Entry>();
                completions = new List<CompletionRecord>();
                return;
            }
            items = book.Entries;
            completions = book.Completions;
            ValidateLoadedData();
        }

        void ValidateLoadedData()
        {
            if (items == null || completions == null)
                throw new InvalidDataException("日程文件中存在无效记录。");
            if (items.Any(e => e == null || String.IsNullOrWhiteSpace(e.Id) || String.IsNullOrWhiteSpace(e.Title))
                || items.GroupBy(e => e.Id).Any(g => g.Count() > 1))
                throw new InvalidDataException("日程文件中存在无效记录。");
            foreach (var e in items)
            {
                e.Category = NormalizeCategory(e.Category, true);
                if (e.Unscheduled)
                {
                    e.Recurrence = null;
                    e.BaseAt = DateTime.MinValue;
                }
                else if (e.Recurrence != null)
                {
                    try
                    {
                        DateTime anchorSource = e.BaseAt != DateTime.MinValue ? e.BaseAt : e.At;
                        e.Recurrence = RecurrenceRule.Normalize(e.Recurrence, anchorSource);
                    }
                    catch (ArgumentException ex)
                    {
                        throw new InvalidDataException("日程文件中存在无效的重复规则：" + ex.Message, ex);
                    }
                    if (!e.IsRecurring) e.BaseAt = DateTime.MinValue;
                }
                else
                {
                    e.BaseAt = DateTime.MinValue;
                }
            }
            if (completions.Any(c => c == null || String.IsNullOrWhiteSpace(c.Id) || String.IsNullOrWhiteSpace(c.EntryId) || String.IsNullOrWhiteSpace(c.Title))
                || completions.GroupBy(c => c.Id).Any(g => g.Count() > 1))
                throw new InvalidDataException("日程文件中存在无效的完成记录。");
            foreach (var c in completions)
            {
                c.Category = NormalizeCategory(c.Category, true);
            }
        }

        static string NormalizeCategory(string category, bool lenient)
        {
            if (String.IsNullOrWhiteSpace(category)) return Entry.DefaultCategory;
            string trimmed = category.Trim();
            if (trimmed.Length > 40)
            {
                if (lenient) return trimmed.Substring(0, 40);
                throw new ArgumentException("分类名称不能超过 40 个字符。");
            }
            return trimmed;
        }

        void Commit(List<Entry> nextItems, List<CompletionRecord> nextCompletions)
        {
            var book = new AgendaBook { Version = 3, Entries = nextItems, Completions = nextCompletions };
            store.Save(book);
            items = nextItems;
            completions = nextCompletions;
            notificationsNeedSave = false;
        }

        static Entry FindEntry(List<Entry> list, string id)
        {
            var found = list.SingleOrDefault(x => x.Id == id);
            if (found == null) throw new KeyNotFoundException("未找到指定的日程条目。");
            return found;
        }

        public string Save(string id, string title, DateTime at, bool reminder, bool unscheduled = false, RecurrenceRule recurrence = null, string category = null)
        {
            if (String.IsNullOrWhiteSpace(title) || title.Trim().Length > 180)
                throw new ArgumentException("日程名称请输入 1 至 180 个字符。");
            var nextItems = Items.ToList();
            var nextCompletions = Completions.ToList();
            var e = id == null ? new Entry { Id = Guid.NewGuid().ToString("N"), Category = Entry.DefaultCategory } : FindEntry(nextItems, id);
            if (id == null) nextItems.Add(e);
            if (unscheduled)
            {
                at = DateTime.MinValue;
                reminder = false;
                recurrence = null;
            }
            var normalizedAt = DateTime.SpecifyKind(at, DateTimeKind.Unspecified);
            RecurrenceRule normalizedRule = null;
            if (!unscheduled && recurrence != null && recurrence.IsActive)
            {
                var candidate = recurrence.Copy();
                if (candidate.AnchorDay == 0 && id != null && e.Recurrence != null
                    && e.Recurrence.Frequency == candidate.Frequency
                    && String.Equals(e.Recurrence.NormalizedCalendar, candidate.NormalizedCalendar, StringComparison.OrdinalIgnoreCase)
                    && e.At.Date == normalizedAt.Date)
                {
                    candidate.AnchorDay = e.Recurrence.AnchorDay;
                }
                normalizedRule = RecurrenceRule.Normalize(candidate, normalizedAt);
            }
            if (e.At != normalizedAt || e.Reminder != reminder || e.Unscheduled != unscheduled)
                e.Notified = false;
            e.Unscheduled = unscheduled;
            e.Title = title.Trim();
            if (category != null) e.Category = NormalizeCategory(category, false);
            else if (String.IsNullOrWhiteSpace(e.Category)) e.Category = Entry.DefaultCategory;
            e.At = normalizedAt;
            e.BaseAt = DateTime.MinValue;
            e.Reminder = reminder;
            e.Recurrence = normalizedRule;
            if (e.IsRecurring) e.Completed = false;
            Commit(nextItems, nextCompletions);
            return e.Id;
        }

        public void RescheduleOccurrence(string id, DateTime newAt)
        {
            var nextItems = Items.ToList();
            var nextCompletions = Completions.ToList();
            var entry = FindEntry(nextItems, id);
            if (!entry.IsRecurring)
                throw new InvalidOperationException("仅周期事项支持单次实例改期。");
            var normalizedNewAt = DateTime.SpecifyKind(newAt, DateTimeKind.Unspecified);
            if (entry.BaseAt == DateTime.MinValue)
                entry.BaseAt = DateTime.SpecifyKind(entry.At, DateTimeKind.Unspecified);
            if (entry.At != normalizedNewAt)
                entry.Notified = false;
            entry.At = normalizedNewAt;
            Commit(nextItems, nextCompletions);
        }

        public void Complete(string id, bool completed, DateTime? completedAt = null)
        {
            var nextItems = Items.ToList();
            var nextCompletions = Completions.ToList();
            var entry = FindEntry(nextItems, id);
            if (!entry.IsRecurring)
            {
                entry.Completed = completed;
                Commit(nextItems, nextCompletions);
                return;
            }
            if (!completed) return;
            DateTime scheduledAt = entry.At;
            bool wasOverridden = entry.HasOccurrenceOverride;
            DateTime seriesSlot = wasOverridden ? entry.BaseAt : entry.At;
            DateTime nextAt = RecurrenceCalculator.AdvanceAfterCompletion(seriesSlot, entry.Recurrence, completedAt);
            DateTime recordedAt = DateTime.SpecifyKind(completedAt.HasValue ? completedAt.Value : DateTime.Now, DateTimeKind.Unspecified);
            nextCompletions.Add(new CompletionRecord
            {
                Id = Guid.NewGuid().ToString("N"),
                EntryId = entry.Id,
                Title = entry.Title,
                Category = entry.EffectiveCategory,
                ScheduledAt = scheduledAt,
                SeriesSlotAt = seriesSlot,
                WasOverridden = wasOverridden,
                CompletedAt = recordedAt,
                AdvancedToAt = nextAt,
                PreviousNotified = entry.Notified
            });
            entry.At = nextAt;
            entry.BaseAt = DateTime.MinValue;
            entry.Notified = false;
            entry.Completed = false;
            Commit(nextItems, nextCompletions);
        }

        public void UndoCompletion(string completionId)
        {
            var nextItems = Items.ToList();
            var nextCompletions = Completions.ToList();
            var record = nextCompletions.SingleOrDefault(c => c.Id == completionId);
            if (record == null) throw new KeyNotFoundException("未找到指定的完成记录。");
            bool isLatestForEntry = nextCompletions.Last(c => c.EntryId == record.EntryId).Id == record.Id;
            nextCompletions.Remove(record);
            var entry = nextItems.SingleOrDefault(e => e.Id == record.EntryId);
            if (entry != null && entry.IsRecurring && isLatestForEntry && entry.At == record.AdvancedToAt)
            {
                entry.At = DateTime.SpecifyKind(record.ScheduledAt, DateTimeKind.Unspecified);
                entry.BaseAt = record.WasOverridden && record.SeriesSlotAt != DateTime.MinValue
                    ? DateTime.SpecifyKind(record.SeriesSlotAt, DateTimeKind.Unspecified)
                    : DateTime.MinValue;
                entry.Notified = record.PreviousNotified;
                entry.Completed = false;
            }
            Commit(nextItems, nextCompletions);
        }

        public void Delete(string id)
        {
            var nextItems = Items.ToList();
            var nextCompletions = Completions.ToList();
            var entry = FindEntry(nextItems, id);
            nextItems.Remove(entry);
            Commit(nextItems, nextCompletions);
        }

        public void Capture(IEnumerable<string> titles, string category = null)
        {
            var nextItems = Items.ToList();
            var nextCompletions = Completions.ToList();
            string resolvedCategory = NormalizeCategory(category, false);
            foreach (string title in titles)
            {
                if (String.IsNullOrWhiteSpace(title) || title.Trim().Length > 180)
                    throw new ArgumentException("每项待办请输入 1 至 180 个字符。");
                nextItems.Add(new Entry
                {
                    Id = Guid.NewGuid().ToString("N"),
                    Title = title.Trim(),
                    Category = resolvedCategory,
                    Unscheduled = true
                });
            }
            if (nextItems.Count > items.Count) Commit(nextItems, nextCompletions);
        }

        public IEnumerable<Entry> Search(string keyword, string category = null)
        {
            string query = keyword == null ? "" : keyword.Trim();
            string cat = String.IsNullOrWhiteSpace(category) ? null : category.Trim();
            return items.Where(e =>
                (cat == null || String.Equals(e.EffectiveCategory, cat, StringComparison.Ordinal)) &&
                (query.Length == 0
                    || e.Title.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0
                    || e.EffectiveCategory.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0))
                .Select(e => e.Copy())
                .ToList();
        }

        public void DeliverDue(DateTime now, Action<IReadOnlyList<Entry>> show)
        {
            var due = items.Where(e => IsDue(e, now)).OrderBy(e => e.At).ToList();
            if (due.Count > 0)
            {
                show(due.Select(e => e.Copy()).ToList().AsReadOnly());
                foreach (var e in due) e.Notified = true;
                // Keep displayed reminders acknowledged in memory if persistence fails.
                notificationsNeedSave = true;
            }
            if (notificationsNeedSave) Commit(items, completions);
        }

        static bool IsDue(Entry e, DateTime now)
        {
            return !e.Unscheduled && !e.Completed && e.Reminder && !e.Notified && e.At <= now;
        }
    }
}
