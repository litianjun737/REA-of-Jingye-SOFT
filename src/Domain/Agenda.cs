using System;
using System.Collections.Generic;
using System.Linq;

namespace Shixu
{
    /// <summary>
    /// 日程领域：系列展开、投递策略与编辑动作。
    /// 只管规则，不接触文件、界面或时间以外的运行环境。
    /// </summary>
    public sealed class Agenda
    {
        public const int HorizonDays = 7;
        public const int BackfillDays = 30;
        const int MaxPeriods = 400;

        readonly IAgendaStore store;
        List<Entry> items;
        bool notificationsNeedSave;

        public Agenda(string path) : this(new XmlAgendaStore(path)) { }

        public Agenda(IAgendaStore store)
        {
            if (store == null) throw new ArgumentNullException("store");
            this.store = store;
            items = store.Load() ?? new List<Entry>();
        }

        public IEnumerable<Entry> Items
        {
            get { return items.Select(e => e.Copy()); }
        }

        void Commit(List<Entry> next)
        {
            store.Save(next);
            items = next;
            notificationsNeedSave = false;
        }

        /// <summary>按系列补齐到 today+HorizonDays 的当期实例，已存在的期直接跳过。</summary>
        public void EnsureOccurrences(DateTime now)
        {
            var today = now.Date;
            var horizon = today.AddDays(HorizonDays);
            var floor = today.AddDays(-BackfillDays);
            var next = items.Select(e => e.Copy()).ToList();
            bool changed = false;
            foreach (var series in next.Where(e => e.IsSeries).GroupBy(e => e.SeriesId).ToList())
            {
                var first = series.OrderBy(e => e.Slot).First();
                var anchor = series.OrderByDescending(e => e.Slot).First();
                // 规则以最近一期为准：清空最近一期的重复即停用整个系列。
                if (!Recurrence.IsRepeat(anchor.Repeat)) continue;
                var start = first.Slot == DateTime.MinValue ? first.At.Date : first.Slot.Date;
                var known = new HashSet<DateTime>(series.Select(e => e.Slot.Date));
                for (int index = 1; index < MaxPeriods; index++)
                {
                    var slot = Recurrence.SlotAt(start, anchor.Repeat, index);
                    if (slot == DateTime.MinValue || slot > horizon) break;
                    if (known.Contains(slot)) continue;
                    if (slot < floor) continue;
                    next.Add(Entry.NextOf(anchor, slot));
                    known.Add(slot);
                    changed = true;
                }
            }
            if (changed) Commit(next);
        }

        public string Save(string id, string title, DateTime at, bool reminder, bool unscheduled = false, string repeat = null)
        {
            if (String.IsNullOrWhiteSpace(title)) throw new ArgumentException("请输入日程名称。");
            var rule = Recurrence.IsRepeat(repeat) ? repeat : null;
            var next = items.Select(x => x.Copy()).ToList();
            Entry e;
            if (id == null)
            {
                e = new Entry { Id = Guid.NewGuid().ToString("N") };
                next.Add(e);
                if (!unscheduled && rule != null)
                {
                    e.SeriesId = Guid.NewGuid().ToString("N");
                    e.Repeat = rule;
                    e.Slot = at.Date;
                }
            }
            else
            {
                e = next.Single(x => x.Id == id);
                if (e.SeriesId == null && !e.Unscheduled && rule != null)
                {
                    // 单条日程改为周期事项，从本条起建立系列。
                    e.SeriesId = Guid.NewGuid().ToString("N");
                    e.Slot = e.At.Date;
                    e.Repeat = rule;
                }
                else if (e.SeriesId != null && repeat != null && rule != e.Repeat)
                {
                    // 只把规则变更推给本期及以后未完成的实例，已完成与过期记录保持原样。
                    foreach (var sibling in next.Where(x => x.SeriesId == e.SeriesId && !x.Completed && x.Slot.Date >= e.Slot.Date))
                        sibling.Repeat = rule;
                }
            }
            if (unscheduled) { at = DateTime.MinValue; reminder = false; e.Repeat = null; e.SeriesId = null; }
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
            var next = items.Select(e => e.Copy()).ToList();
            next.Single(e => e.Id == id).Completed = completed;
            Commit(next);
        }

        /// <summary>跳过某一期：不提示、不计入完成，但保留该期的位置，下一期照常生成。</summary>
        public void Skip(string id, bool skipped)
        {
            var next = items.Select(x => x.Copy()).ToList();
            var e = next.Single(x => x.Id == id);
            e.Skipped = skipped;
            if (skipped) e.Completed = false;
            Commit(next);
        }

        /// <summary>中断系列：删除本期及以后未完成的期，并清除同系列残留规则。</summary>
        public void StopSeries(string id)
        {
            var next = items.Select(x => x.Copy()).ToList();
            var e = next.Single(x => x.Id == id);
            if (e.SeriesId == null) return;
            string series = e.SeriesId;
            next.RemoveAll(x => x.SeriesId == series && x.Slot.Date >= e.Slot.Date && !x.Completed);
            foreach (var x in next.Where(x => x.SeriesId == series)) x.Repeat = null;
            Commit(next);
        }

        /// <summary>此后所有：改写本期及以后未完成期的标题、时刻与规则，已完成的记录保持原样。</summary>
        public void SaveSeriesFuture(string id, string title, DateTime at, bool reminder, string repeat)
        {
            if (String.IsNullOrWhiteSpace(title)) throw new ArgumentException("请输入日程名称。");
            var next = items.Select(x => x.Copy()).ToList();
            var e = next.Single(x => x.Id == id);
            if (e.SeriesId == null) { Save(id, title, at, reminder, false, repeat); return; }
            var rule = Recurrence.IsRepeat(repeat) ? repeat : null;
            foreach (var x in next.Where(x => x.SeriesId == e.SeriesId && x.Slot.Date >= e.Slot.Date && !x.Completed && !x.Skipped))
            {
                x.Title = title.Trim();
                x.Reminder = reminder;
                x.Repeat = rule;
                var clock = DateTime.SpecifyKind(x.Slot.Date + at.TimeOfDay, DateTimeKind.Unspecified);
                if (x.At != clock) { x.At = clock; x.Notified = false; }
            }
            Commit(next);
        }

        public void Capture(IEnumerable<string> titles)
        {
            var next = items.Select(e => e.Copy()).ToList();
            foreach (string title in titles)
            {
                if (String.IsNullOrWhiteSpace(title) || title.Trim().Length > 180)
                    throw new ArgumentException("每项待办请输入 1 至 180 个字符。");
                next.Add(new Entry { Id = Guid.NewGuid().ToString("N"), Title = title.Trim(), Unscheduled = true, Slot = DateTime.MinValue });
            }
            if (next.Count > items.Count) Commit(next);
        }

        public void DeliverDue(DateTime now, Action<IReadOnlyList<Entry>> show)
        {
            var due = items.Where(e => e.IsDue(now)).OrderBy(e => e.At).ToList();
            if (due.Count > 0)
            {
                var delivered = new List<Entry>();
                var missed = new List<Entry>();
                foreach (var group in due.GroupBy(e => e.SeriesId ?? e.Id))
                {
                    var ordered = group.OrderByDescending(e => e.At).ToList();
                    delivered.Add(ordered[0]);
                    missed.AddRange(ordered.Skip(1));
                }
                delivered = delivered.OrderBy(e => e.At).ToList();
                show(delivered.Select(e => e.Copy()).ToList().AsReadOnly());
                // 同一系列跨过多个周期时只提示最近一期，更早的漏期记账但不打扰。
                foreach (var e in missed) e.Notified = true;
                foreach (var e in delivered) e.Notified = true;
                // 提示已展示：即使落盘失败，运行中也只在内存记账，重试由下次调用完成。
                notificationsNeedSave = true;
            }
            if (notificationsNeedSave) Commit(items);
        }
    }
}
