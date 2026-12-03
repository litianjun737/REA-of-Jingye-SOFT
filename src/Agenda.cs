using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
        public Entry Copy() { return (Entry)MemberwiseClone(); }
    }

    public sealed class Agenda
    {
        readonly string path;
        readonly XmlSerializer serializer = new XmlSerializer(typeof(List<Entry>));
        List<Entry> items;
        bool notificationsNeedSave;
        public IEnumerable<Entry> Items { get { return items.Select(e => e.Copy()); } }

        public Agenda(string path)
        {
            this.path = path;
            try
            {
                using (var stream = File.OpenRead(path))
                    items = (List<Entry>)serializer.Deserialize(stream);
                if (items.Any(e => e == null || String.IsNullOrWhiteSpace(e.Id) || String.IsNullOrWhiteSpace(e.Title))
                    || items.GroupBy(e => e.Id).Any(g => g.Count() > 1))
                    throw new InvalidDataException("日程文件中存在无效记录。");
            }
            catch (FileNotFoundException) { items = new List<Entry>(); }
            catch (DirectoryNotFoundException) { items = new List<Entry>(); }
        }

        void Commit(List<Entry> next)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    serializer.Serialize(stream, next);
                    stream.Flush(true);
                }
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
                items = next;
                notificationsNeedSave = false;
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        public string Save(string id, string title, DateTime at, bool reminder, bool unscheduled = false)
        {
            if (String.IsNullOrWhiteSpace(title)) throw new ArgumentException("请输入日程名称。");
            var next = Items.ToList();
            var e = id == null ? new Entry { Id = Guid.NewGuid().ToString("N") } : next.Single(x => x.Id == id);
            if (id == null) next.Add(e);
            if (unscheduled) { at = DateTime.MinValue; reminder = false; }
            if (e.At != at || e.Reminder != reminder) e.Notified = false;
            e.Unscheduled = unscheduled;
            e.Title = title.Trim();
            e.At = DateTime.SpecifyKind(at, DateTimeKind.Unspecified);
            e.Reminder = reminder;
            Commit(next);
            return e.Id;
        }

        public void Complete(string id, bool completed)
        {
            var next = Items.ToList();
            next.Single(e => e.Id == id).Completed = completed;
            Commit(next);
        }

        public void Capture(IEnumerable<string> titles)
        {
            var next = Items.ToList();
            foreach (string title in titles)
            {
                if (String.IsNullOrWhiteSpace(title) || title.Trim().Length > 180)
                    throw new ArgumentException("每项待办请输入 1 至 180 个字符。");
                next.Add(new Entry {Id=Guid.NewGuid().ToString("N"), Title=title.Trim(), Unscheduled=true});
            }
            if (next.Count > items.Count) Commit(next);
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
            if (notificationsNeedSave) Commit(items);
        }
        static bool IsDue(Entry e, DateTime now)
        {
            return !e.Unscheduled && !e.Completed && e.Reminder && !e.Notified && e.At <= now;
        }
    }
}
