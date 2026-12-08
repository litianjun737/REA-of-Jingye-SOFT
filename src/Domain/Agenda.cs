using System;
using System.Collections.Generic;
using System.Linq;

namespace Shixu
{
    /// <summary>
    /// 日程领域服务：管理条目生命周期、周期推进与跳过、单次覆写、团队指派聚合、
    /// 完成历史撤回、分类搜索与到点投递。只依赖 IAgendaStore，不接触文件或界面。
    /// </summary>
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
            AgendaValidator.ValidateAndNormalize(items, completions);
        }

        void Commit(List<Entry> nextItems, List<CompletionRecord> nextCompletions)
        {
            var book = new AgendaBook
            {
                Version = AgendaBook.CurrentVersion,
                Entries = nextItems,
                Completions = nextCompletions
            };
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

        public AgendaBook ExportSnapshot()
        {
            return new AgendaBook
            {
                Version = AgendaBook.CurrentVersion,
                Entries = Items.ToList(),
                Completions = Completions.ToList()
            };
        }

        public int MergeFrom(AgendaBook incoming)
        {
            if (incoming == null) throw new ArgumentNullException("incoming");
            var incomingEntries = incoming.Entries == null
                ? new List<Entry>()
                : incoming.Entries.Select(e => e == null ? null : e.Copy()).ToList();
            var incomingCompletions = incoming.Completions == null
                ? new List<CompletionRecord>()
                : incoming.Completions.Select(c => c == null ? null : c.Copy()).ToList();
            AgendaValidator.ValidateAndNormalize(incomingEntries, incomingCompletions);

            var nextItems = Items.ToList();
            var nextCompletions = Completions.ToList();
            var existingEntryIds = new HashSet<string>(nextItems.Select(e => e.Id), StringComparer.Ordinal);
            var existingCompIds = new HashSet<string>(nextCompletions.Select(c => c.Id), StringComparer.Ordinal);
            int added = 0;

            foreach (var e in incomingEntries)
            {
                if (existingEntryIds.Add(e.Id))
                {
                    nextItems.Add(e);
                    added++;
                }
            }
            foreach (var c in incomingCompletions)
            {
                if (existingCompIds.Add(c.Id))
                {
                    nextCompletions.Add(c);
                    added++;
                }
            }
            if (added > 0) Commit(nextItems, nextCompletions);
            return added;
        }

        public string Save(
            string id,
            string title,
            DateTime at,
            bool reminder,
            bool unscheduled = false,
            RecurrenceRule recurrence = null,
            string category = null,
            bool? important = null,
            string colorTag = null)
        {
            return SaveInternal(id, title, at, reminder, unscheduled, recurrence, category, false, TeamCompletionMode.Single, null, important, colorTag);
        }

        /// <summary>单次原子保存条目与团队指派，避免拆成两次落盘导致中间态。</summary>
        public string SaveWithAssignment(
            string id,
            string title,
            DateTime at,
            bool reminder,
            bool unscheduled,
            RecurrenceRule recurrence,
            string category,
            TeamCompletionMode teamMode,
            IEnumerable<string> teamMembers,
            bool? important = null,
            string colorTag = null)
        {
            return SaveInternal(id, title, at, reminder, unscheduled, recurrence, category, true, teamMode, teamMembers, important, colorTag);
        }

        string SaveInternal(
            string id,
            string title,
            DateTime at,
            bool reminder,
            bool unscheduled,
            RecurrenceRule recurrence,
            string category,
            bool applyAssignment,
            TeamCompletionMode teamMode,
            IEnumerable<string> teamMembers,
            bool? important,
            string colorTag)
        {
            if (String.IsNullOrWhiteSpace(title) || title.Trim().Length > 180)
                throw new ArgumentException("日程名称请输入 1 至 180 个字符。");

            var nextItems = Items.ToList();
            var nextCompletions = Completions.ToList();
            var e = id == null
                ? new Entry { Id = Guid.NewGuid().ToString("N"), Category = Entry.DefaultCategory }
                : FindEntry(nextItems, id);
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

            if (applyAssignment)
            {
                e.Assignment = TeamAssignment.Normalize(teamMode, teamMembers, e.Assignment);
            }

            if (e.At != normalizedAt || e.Reminder != reminder || e.Unscheduled != unscheduled)
            {
                e.Notified = false;
                e.LastRemindedAt = DateTime.MinValue;
            }

            e.Unscheduled = unscheduled;
            e.Title = title.Trim();
            if (category != null) e.Category = AgendaValidator.NormalizeCategory(category, false);
            else if (String.IsNullOrWhiteSpace(e.Category)) e.Category = Entry.DefaultCategory;
            e.At = normalizedAt;
            e.BaseAt = DateTime.MinValue;
            e.Reminder = reminder;
            if (important.HasValue) e.Important = important.Value;
            if (!e.Important) e.LastRemindedAt = DateTime.MinValue;
            if (colorTag != null) e.ColorTag = AgendaValidator.NormalizeColorTag(colorTag);
            else if (e.ColorTag == null) e.ColorTag = "";
            e.Recurrence = normalizedRule;

            if (e.IsRecurring)
            {
                e.Completed = false;
            }
            else if (applyAssignment && e.IsTeamAssigned)
            {
                e.Completed = e.Assignment.IsSatisfied();
            }

            Commit(nextItems, nextCompletions);
            return e.Id;
        }

        public void SetAssignment(string id, TeamCompletionMode mode, IEnumerable<string> members)
        {
            var nextItems = Items.ToList();
            var nextCompletions = Completions.ToList();
            var entry = FindEntry(nextItems, id);
            entry.Assignment = TeamAssignment.Normalize(mode, members, entry.Assignment);
            if (!entry.IsRecurring && entry.IsTeamAssigned)
            {
                entry.Completed = entry.Assignment.IsSatisfied();
            }
            Commit(nextItems, nextCompletions);
        }

        public void CompleteMember(string id, string memberId, bool completed, DateTime? completedAt = null)
        {
            if (String.IsNullOrWhiteSpace(memberId))
                throw new ArgumentException("成员标识不能为空。");
            var nextItems = Items.ToList();
            var nextCompletions = Completions.ToList();
            var entry = FindEntry(nextItems, id);
            if (!entry.IsTeamAssigned)
                throw new InvalidOperationException("该条目未设置团队指派。");

            string targetId = memberId.Trim();
            var member = entry.Assignment.Members.SingleOrDefault(m => String.Equals(m.MemberId, targetId, StringComparison.Ordinal));
            if (member == null)
                throw new KeyNotFoundException("未找到指定的指派成员：" + targetId);

            DateTime recordedAt = DateTime.SpecifyKind(completedAt.HasValue ? completedAt.Value : DateTime.Now, DateTimeKind.Unspecified);
            member.Completed = completed;
            member.CompletedAt = completed ? recordedAt : DateTime.MinValue;

            if (!entry.IsRecurring)
            {
                entry.Completed = entry.Assignment.IsSatisfied();
                Commit(nextItems, nextCompletions);
                return;
            }

            if (entry.Assignment.IsSatisfied())
            {
                string completedBy = String.Join("、", entry.Assignment.Members.Where(m => m.Completed).Select(m => m.MemberId));
                AdvanceRecurringEntry(entry, nextCompletions, completedAt, completedBy);
                entry.Assignment.ResetProgress();
            }
            Commit(nextItems, nextCompletions);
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
            {
                entry.Notified = false;
                entry.LastRemindedAt = DateTime.MinValue;
            }
            entry.At = normalizedNewAt;
            Commit(nextItems, nextCompletions);
        }

        /// <summary>
        /// 延时提醒（Snooze）：推迟当前提醒时刻并重新武装提醒。
        /// 对周期条目保留原 BaseAt 锚点，确保完成或跳过本期后仍回到原周期规律。
        /// </summary>
        public DateTime Snooze(string id, TimeSpan delay, DateTime? asOf = null)
        {
            if (delay <= TimeSpan.Zero || delay > TimeSpan.FromDays(30))
                throw new ArgumentException("延时时长必须在 1 分钟至 30 天之间。");
            var nextItems = Items.ToList();
            var nextCompletions = Completions.ToList();
            var entry = FindEntry(nextItems, id);
            if (entry.Completed)
                throw new InvalidOperationException("已完成的条目不支持延时提醒。");

            DateTime baseNow = DateTime.SpecifyKind(asOf.HasValue ? asOf.Value : DateTime.Now, DateTimeKind.Unspecified);
            DateTime target = baseNow.Add(delay);
            if (entry.IsRecurring && entry.BaseAt == DateTime.MinValue)
                entry.BaseAt = DateTime.SpecifyKind(entry.At, DateTimeKind.Unspecified);

            entry.At = target;
            entry.Unscheduled = false;
            entry.Reminder = true;
            entry.Notified = false;
            entry.LastRemindedAt = DateTime.MinValue;
            Commit(nextItems, nextCompletions);
            return target;
        }

        /// <summary>跳过本期：推进到下一周期并清空单次覆写与团队当期进度，但不计入完成历史。</summary>
        public void SkipOccurrence(string id, DateTime? asOf = null)
        {
            var nextItems = Items.ToList();
            var nextCompletions = Completions.ToList();
            var entry = FindEntry(nextItems, id);
            if (!entry.IsRecurring)
                throw new InvalidOperationException("仅周期事项支持跳过本期。");

            DateTime seriesSlot = entry.HasOccurrenceOverride ? entry.BaseAt : entry.At;
            entry.At = RecurrenceCalculator.AdvanceAfterCompletion(seriesSlot, entry.Recurrence, asOf);
            entry.BaseAt = DateTime.MinValue;
            entry.Notified = false;
            entry.LastRemindedAt = DateTime.MinValue;
            entry.Completed = false;
            if (entry.IsTeamAssigned) entry.Assignment.ResetProgress();
            Commit(nextItems, nextCompletions);
        }

        static void AdvanceRecurringEntry(Entry entry, List<CompletionRecord> nextCompletions, DateTime? completedAt, string completedBy)
        {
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
                PreviousNotified = entry.Notified,
                CompletedBy = completedBy
            });

            entry.At = nextAt;
            entry.BaseAt = DateTime.MinValue;
            entry.Notified = false;
            entry.LastRemindedAt = DateTime.MinValue;
            entry.Completed = false;
        }

        public void Complete(string id, bool completed, DateTime? completedAt = null)
        {
            var nextItems = Items.ToList();
            var nextCompletions = Completions.ToList();
            var entry = FindEntry(nextItems, id);

            if (!entry.IsRecurring)
            {
                entry.Completed = completed;
                if (!completed) entry.LastRemindedAt = DateTime.MinValue;
                // 保持团队指派状态与条目完成态一致：取消完成重置全部成员；整体完成补齐成员进度。
                if (entry.IsTeamAssigned)
                {
                    if (!completed)
                    {
                        entry.Assignment.ResetProgress();
                    }
                    else if (!entry.Assignment.IsSatisfied())
                    {
                        DateTime recordedAt = completedAt.HasValue ? completedAt.Value : DateTime.Now;
                        entry.Assignment.MarkAllCompleted(recordedAt);
                    }
                }
                Commit(nextItems, nextCompletions);
                return;
            }

            if (!completed) return;
            AdvanceRecurringEntry(entry, nextCompletions, completedAt, null);
            if (entry.IsTeamAssigned) entry.Assignment.ResetProgress();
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
            string resolvedCategory = AgendaValidator.NormalizeCategory(category, false);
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
                    || e.EffectiveCategory.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0
                    || (e.IsTeamAssigned && e.Assignment.Members.Any(m => m.MemberId.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0))))
                .Select(e => e.Copy())
                .ToList();
        }

        public void DeliverDue(DateTime now, Action<IReadOnlyList<Entry>> show)
        {
            DeliverDue(now, null, show, false);
        }

        /// <summary>
        /// 策略化到点投递：支持节假日免打扰、启动补发开关、重要事项间隔追提醒，
        /// 并严格维持 At-least-once（先展示成功，再落盘确认，写盘失败下次仅重试落盘不重弹）。
        /// </summary>
        public void DeliverDue(DateTime now, ReminderPolicy policy, Action<IReadOnlyList<Entry>> show, bool isStartup = false)
        {
            DateTime normalizedNow = DateTime.SpecifyKind(now, DateTimeKind.Unspecified);

            if (policy != null && policy.HolidayDoNotDisturb && HolidayCalendar.IsHoliday(normalizedNow))
            {
                if (notificationsNeedSave) Commit(items, completions);
                return;
            }

            if (isStartup && policy != null && !policy.StartupCatchup)
            {
                var missed = items.Where(e => e.IsDue(normalizedNow)).ToList();
                if (missed.Count > 0)
                {
                    foreach (var e in missed)
                    {
                        e.Notified = true;
                        e.LastRemindedAt = normalizedNow;
                    }
                    notificationsNeedSave = true;
                }
                if (notificationsNeedSave) Commit(items, completions);
                return;
            }

            int repeatMinutes = policy != null ? policy.ImportantRepeatMinutes : 0;
            var due = items
                .Where(e => e.IsDue(normalizedNow) || e.IsFollowUpDue(normalizedNow, repeatMinutes))
                .OrderBy(e => e.At)
                .ToList();
            if (due.Count > 0)
            {
                show(due.Select(e => e.Copy()).ToList().AsReadOnly());
                foreach (var e in due)
                {
                    e.Notified = true;
                    e.LastRemindedAt = normalizedNow;
                }
                // 弹窗成功后内存记账；若落盘失败，下次调用只重试保存不重复弹窗。
                notificationsNeedSave = true;
            }
            if (notificationsNeedSave) Commit(items, completions);
        }
    }
}
