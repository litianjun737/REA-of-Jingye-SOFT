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
        List<TimelineEvent> timeline;
        bool notificationsNeedSave;

        public IEnumerable<Entry> Items { get { return items.Select(e => e.Copy()); } }
        public IEnumerable<CompletionRecord> Completions { get { return completions.Select(c => c.Copy()); } }
        public IEnumerable<TimelineEvent> Timeline { get { return timeline.Select(t => t.Copy()); } }
        public bool HasPendingSave { get { return notificationsNeedSave; } }
        /// <summary>审计隐私开关：是否将「修改」操作记录到时间轴（默认关闭，对齐竞品 M12 实测）。</summary>
        public bool RecordEditsInTimeline { get; set; }

        public IEnumerable<string> Categories
        {
            get
            {
                var set = new HashSet<string>(StringComparer.Ordinal);
                set.Add(Entry.DefaultCategory);
                foreach (var e in items) set.Add(e.EffectiveCategory);
                foreach (var c in completions) if (!String.IsNullOrWhiteSpace(c.Category)) set.Add(c.Category);
                foreach (var t in timeline) if (!String.IsNullOrWhiteSpace(t.Category)) set.Add(t.Category);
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
                timeline = new List<TimelineEvent>();
                return;
            }
            items = book.Entries;
            completions = book.Completions;
            timeline = book.Timeline ?? new List<TimelineEvent>();
            AgendaValidator.ValidateAndNormalize(items, completions, timeline);
        }

        void Commit(List<Entry> nextItems, List<CompletionRecord> nextCompletions, List<TimelineEvent> nextTimeline = null)
        {
            var resolvedTimeline = nextTimeline ?? timeline;
            var book = new AgendaBook
            {
                Version = AgendaBook.CurrentVersion,
                Entries = nextItems,
                Completions = nextCompletions,
                Timeline = resolvedTimeline
            };
            store.Save(book);
            items = nextItems;
            completions = nextCompletions;
            timeline = resolvedTimeline;
            notificationsNeedSave = false;
        }

        static void AppendTimeline(List<TimelineEvent> target, Entry entry, TimelineOperation op, string detail, DateTime? occurredAt = null)
        {
            if (target == null || entry == null) return;
            DateTime at = DateTime.SpecifyKind(occurredAt.HasValue ? occurredAt.Value : DateTime.Now, DateTimeKind.Unspecified);
            target.Add(new TimelineEvent
            {
                Id = Guid.NewGuid().ToString("N"),
                EntryId = entry.Id,
                Operation = op,
                Title = entry.Title,
                Category = entry.EffectiveCategory,
                OccurredAt = at,
                Detail = detail ?? ""
            });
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
                Completions = Completions.ToList(),
                Timeline = Timeline.ToList()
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
            var incomingTimeline = incoming.Timeline == null
                ? new List<TimelineEvent>()
                : incoming.Timeline.Select(t => t == null ? null : t.Copy()).ToList();
            AgendaValidator.ValidateAndNormalize(incomingEntries, incomingCompletions, incomingTimeline);

            var nextItems = Items.ToList();
            var nextCompletions = Completions.ToList();
            var nextTimeline = Timeline.ToList();
            var existingEntryIds = new HashSet<string>(nextItems.Select(e => e.Id), StringComparer.Ordinal);
            var existingCompIds = new HashSet<string>(nextCompletions.Select(c => c.Id), StringComparer.Ordinal);
            var existingTimelineIds = new HashSet<string>(nextTimeline.Select(t => t.Id), StringComparer.Ordinal);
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
            foreach (var t in incomingTimeline)
            {
                if (existingTimelineIds.Add(t.Id))
                {
                    nextTimeline.Add(t);
                    added++;
                }
            }
            if (added > 0) Commit(nextItems, nextCompletions, nextTimeline);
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
            var nextTimeline = Timeline.ToList();
            bool isNew = id == null;
            var e = isNew
                ? new Entry { Id = Guid.NewGuid().ToString("N"), Category = Entry.DefaultCategory }
                : FindEntry(nextItems, id);
            if (isNew) nextItems.Add(e);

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

            if (isNew)
            {
                string detail = e.Unscheduled ? "未排期" : "计划 " + e.At.ToString("MM/dd HH:mm");
                AppendTimeline(nextTimeline, e, TimelineOperation.Create, detail);
            }
            else if (RecordEditsInTimeline)
            {
                string detail = e.Unscheduled ? "更新为未排期" : "计划 " + e.At.ToString("MM/dd HH:mm");
                AppendTimeline(nextTimeline, e, TimelineOperation.Edit, detail);
            }

            Commit(nextItems, nextCompletions, nextTimeline);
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
            var nextTimeline = Timeline.ToList();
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
                bool wasDone = entry.Completed;
                entry.Completed = entry.Assignment.IsSatisfied();
                if (!wasDone && entry.Completed)
                {
                    AppendTimeline(nextTimeline, entry, TimelineOperation.Complete, "完成人 " + targetId, recordedAt);
                }
                Commit(nextItems, nextCompletions, nextTimeline);
                return;
            }

            if (entry.Assignment.IsSatisfied())
            {
                string completedBy = String.Join("、", entry.Assignment.Members.Where(m => m.Completed).Select(m => m.MemberId));
                AdvanceRecurringEntry(entry, nextCompletions, completedAt, completedBy);
                AppendTimeline(nextTimeline, entry, TimelineOperation.Complete, "周期完成 · " + completedBy, recordedAt);
                entry.Assignment.ResetProgress();
            }
            Commit(nextItems, nextCompletions, nextTimeline);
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
            var nextTimeline = Timeline.ToList();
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
            AppendTimeline(nextTimeline, entry, TimelineOperation.Snooze, "延时至 " + target.ToString("MM/dd HH:mm"), baseNow);
            Commit(nextItems, nextCompletions, nextTimeline);
            return target;
        }

        /// <summary>跳过本期：推进到下一周期并清空单次覆写与团队当期进度，但不计入完成历史。</summary>
        public void SkipOccurrence(string id, DateTime? asOf = null)
        {
            var nextItems = Items.ToList();
            var nextCompletions = Completions.ToList();
            var nextTimeline = Timeline.ToList();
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
            AppendTimeline(nextTimeline, entry, TimelineOperation.Skip, "推进至 " + entry.At.ToString("MM/dd HH:mm"), asOf);
            Commit(nextItems, nextCompletions, nextTimeline);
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
            var nextTimeline = Timeline.ToList();
            var entry = FindEntry(nextItems, id);

            if (!entry.IsRecurring)
            {
                bool wasDone = entry.Completed;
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
                if (!wasDone && completed)
                {
                    string detail = entry.Unscheduled ? "单次完成" : "计划 " + entry.At.ToString("MM/dd HH:mm");
                    AppendTimeline(nextTimeline, entry, TimelineOperation.Complete, detail, completedAt);
                }
                Commit(nextItems, nextCompletions, nextTimeline);
                return;
            }

            if (!completed) return;
            DateTime scheduledSlot = entry.At;
            AdvanceRecurringEntry(entry, nextCompletions, completedAt, null);
            AppendTimeline(nextTimeline, entry, TimelineOperation.Complete, "周期本期 " + scheduledSlot.ToString("MM/dd HH:mm"), completedAt);
            if (entry.IsTeamAssigned) entry.Assignment.ResetProgress();
            Commit(nextItems, nextCompletions, nextTimeline);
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
            var nextTimeline = Timeline.ToList();
            var entry = FindEntry(nextItems, id);
            nextItems.Remove(entry);
            AppendTimeline(nextTimeline, entry, TimelineOperation.Delete, entry.Unscheduled ? "未排期条目" : "原计划 " + entry.At.ToString("MM/dd HH:mm"));
            Commit(nextItems, nextCompletions, nextTimeline);
        }

        public void Capture(IEnumerable<string> titles, string category = null)
        {
            var nextItems = Items.ToList();
            var nextCompletions = Completions.ToList();
            var nextTimeline = Timeline.ToList();
            string resolvedCategory = AgendaValidator.NormalizeCategory(category, false);
            foreach (string title in titles)
            {
                if (String.IsNullOrWhiteSpace(title) || title.Trim().Length > 180)
                    throw new ArgumentException("每项待办请输入 1 至 180 个字符。");
                var created = new Entry
                {
                    Id = Guid.NewGuid().ToString("N"),
                    Title = title.Trim(),
                    Category = resolvedCategory,
                    Unscheduled = true
                };
                nextItems.Add(created);
                AppendTimeline(nextTimeline, created, TimelineOperation.Create, "文本提取 · 未排期");
            }
            if (nextItems.Count > items.Count) Commit(nextItems, nextCompletions, nextTimeline);
        }

        /// <summary>按操作类型、分类、关键词与日期段查询时间轴（按发生时间倒序）。</summary>
        public List<TimelineEvent> QueryTimeline(
            TimelineOperation? operation = null,
            string category = null,
            string keyword = null,
            DateTime? fromDate = null,
            DateTime? toDate = null)
        {
            string cat = String.IsNullOrWhiteSpace(category) ? null : category.Trim();
            string q = keyword == null ? "" : keyword.Trim();
            DateTime? minAt = fromDate.HasValue ? fromDate.Value.Date : (DateTime?)null;
            DateTime? maxExclusive = toDate.HasValue ? toDate.Value.Date.AddDays(1) : (DateTime?)null;

            return timeline
                .Where(t =>
                    (!operation.HasValue || t.Operation == operation.Value)
                    && (cat == null || String.Equals(t.Category, cat, StringComparison.Ordinal))
                    && (q.Length == 0
                        || (t.Title != null && t.Title.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
                        || (t.Category != null && t.Category.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
                        || (t.Detail != null && t.Detail.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0))
                    && (!minAt.HasValue || t.OccurredAt >= minAt.Value)
                    && (!maxExclusive.HasValue || t.OccurredAt < maxExclusive.Value))
                .OrderByDescending(t => t.OccurredAt)
                .ThenByDescending(t => t.Id, StringComparer.Ordinal)
                .Select(t => t.Copy())
                .ToList();
        }

        /// <summary>
        /// 清理审计时间轴日志（支持全部或早于指定日期）：
        /// 严格不触碰活跃条目及支撑周期撤回的 CompletionRecord。
        /// </summary>
        public int ClearTimeline(DateTime? beforeDate = null)
        {
            var nextTimeline = beforeDate.HasValue
                ? Timeline.Where(t => t.OccurredAt >= beforeDate.Value.Date).ToList()
                : new List<TimelineEvent>();
            int removed = timeline.Count - nextTimeline.Count;
            if (removed > 0) Commit(Items.ToList(), Completions.ToList(), nextTimeline);
            return removed;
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
