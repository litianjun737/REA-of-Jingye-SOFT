using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Serialization;

namespace Shixu
{
    public class Entry
    {
        public string Id { get; set; }
        public string Title { get; set; }
        public DateTime At { get; set; }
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
        public DateTime ScheduledAt { get; set; }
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
            Version = 2;
            Entries = new List<Entry>();
            Completions = new List<CompletionRecord>();
        }
    }

    public sealed class Agenda
    {
        readonly string path;
        readonly XmlSerializer legacySerializer = new XmlSerializer(typeof(List<Entry>));
        readonly XmlSerializer bookSerializer = new XmlSerializer(typeof(AgendaBook));
        List<Entry> items;
        List<CompletionRecord> completions;
        bool notificationsNeedSave;

        public IEnumerable<Entry> Items { get { return items.Select(e => e.Copy()); } }
        public IEnumerable<CompletionRecord> Completions { get { return completions.Select(c => c.Copy()); } }
        public bool HasPendingSave { get { return notificationsNeedSave; } }

        public Agenda(string path)
        {
            this.path = path;
            try
            {
                using (var stream = File.OpenRead(path))
                using (var reader = XmlReader.Create(stream))
                {
                    reader.MoveToContent();
                    if (reader.LocalName == "ArrayOfEntry")
                    {
                        items = (List<Entry>)legacySerializer.Deserialize(reader);
                        completions = new List<CompletionRecord>();
                    }
                    else if (reader.LocalName == "AgendaBook")
                    {
                        var book = (AgendaBook)bookSerializer.Deserialize(reader);
                        if (book == null) throw new InvalidDataException("日程文件内容为空。");
                        items = book.Entries ?? new List<Entry>();
                        completions = book.Completions ?? new List<CompletionRecord>();
                    }
                    else
                    {
                        throw new InvalidDataException("无法识别的日程文件格式。");
                    }
                }
                ValidateLoadedData();
            }
            catch (FileNotFoundException)
            {
                items = new List<Entry>();
                completions = new List<CompletionRecord>();
            }
            catch (DirectoryNotFoundException)
            {
                items = new List<Entry>();
                completions = new List<CompletionRecord>();
            }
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
                if (e.Unscheduled)
                {
                    e.Recurrence = null;
                }
                else if (e.Recurrence != null)
                {
                    try { e.Recurrence = RecurrenceRule.Normalize(e.Recurrence, e.At); }
                    catch (ArgumentException ex) { throw new InvalidDataException("日程文件中存在无效的重复规则：" + ex.Message, ex); }
                }
            }
            if (completions.Any(c => c == null || String.IsNullOrWhiteSpace(c.Id) || String.IsNullOrWhiteSpace(c.EntryId) || String.IsNullOrWhiteSpace(c.Title))
                || completions.GroupBy(c => c.Id).Any(g => g.Count() > 1))
                throw new InvalidDataException("日程文件中存在无效的完成记录。");
        }

        void Commit(List<Entry> nextItems, List<CompletionRecord> nextCompletions)
        {
            var dir = Path.GetDirectoryName(path);
            if (!String.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            var book = new AgendaBook { Version = 2, Entries = nextItems, Completions = nextCompletions };
            try
            {
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    bookSerializer.Serialize(stream, book);
                    stream.Flush(true);
                }
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
                items = nextItems;
                completions = nextCompletions;
                notificationsNeedSave = false;
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        static Entry FindEntry(List<Entry> list, string id)
        {
            var found = list.SingleOrDefault(x => x.Id == id);
            if (found == null) throw new KeyNotFoundException("未找到指定的日程条目。");
            return found;
        }

        public string Save(string id, string title, DateTime at, bool reminder, bool unscheduled = false, RecurrenceRule recurrence = null)
        {
            if (String.IsNullOrWhiteSpace(title) || title.Trim().Length > 180)
                throw new ArgumentException("日程名称请输入 1 至 180 个字符。");
            var nextItems = Items.ToList();
            var nextCompletions = Completions.ToList();
            var e = id == null ? new Entry { Id = Guid.NewGuid().ToString("N") } : FindEntry(nextItems, id);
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
                    && e.Recurrence.Frequency == candidate.Frequency && e.At.Date == normalizedAt.Date)
                {
                    candidate.AnchorDay = e.Recurrence.AnchorDay;
                }
                normalizedRule = RecurrenceRule.Normalize(candidate, normalizedAt);
            }
            if (e.At != normalizedAt || e.Reminder != reminder || e.Unscheduled != unscheduled)
                e.Notified = false;
            e.Unscheduled = unscheduled;
            e.Title = title.Trim();
            e.At = normalizedAt;
            e.Reminder = reminder;
            e.Recurrence = normalizedRule;
            if (e.IsRecurring) e.Completed = false;
            Commit(nextItems, nextCompletions);
            return e.Id;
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
            DateTime nextAt = RecurrenceCalculator.AdvanceAfterCompletion(scheduledAt, entry.Recurrence, completedAt);
            DateTime recordedAt = DateTime.SpecifyKind(completedAt.HasValue ? completedAt.Value : DateTime.Now, DateTimeKind.Unspecified);
            nextCompletions.Add(new CompletionRecord
            {
                Id = Guid.NewGuid().ToString("N"),
                EntryId = entry.Id,
                Title = entry.Title,
                ScheduledAt = scheduledAt,
                CompletedAt = recordedAt,
                AdvancedToAt = nextAt,
                PreviousNotified = entry.Notified
            });
            entry.At = nextAt;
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
                entry.Notified = record.PreviousNotified;
                entry.Completed = false;
            }
            Commit(nextItems, nextCompletions);
        }

        public void Capture(IEnumerable<string> titles)
        {
            var nextItems = Items.ToList();
            var nextCompletions = Completions.ToList();
            foreach (string title in titles)
            {
                if (String.IsNullOrWhiteSpace(title) || title.Trim().Length > 180)
                    throw new ArgumentException("每项待办请输入 1 至 180 个字符。");
                nextItems.Add(new Entry { Id = Guid.NewGuid().ToString("N"), Title = title.Trim(), Unscheduled = true });
            }
            if (nextItems.Count > items.Count) Commit(nextItems, nextCompletions);
        }

        public void DeliverDue(DateTime now, Action<IReadOnlyList<Entry>> show)
        {
            var due = items.Where(e => IsDue(e, now)).OrderBy(e => e.At).ToList();
            if (due.Count > 0)
            {
                show(due.Select(e => e.Copy()).ToList().AsReadOnly());
                foreach (var e in due) e.Notified = true;
                // Keep displayed reminders acknowledged in memory if the XML write fails.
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
