using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Shixu
{
    /// <summary>日程簿导出（Markdown / JSON）与跨存储迁移服务。</summary>
    public static class AgendaTransfer
    {
        public static string ExportMarkdown(AgendaBook book)
        {
            if (book == null) throw new ArgumentNullException("book");
            var entries = book.Entries ?? new List<Entry>();
            var completions = book.Completions ?? new List<CompletionRecord>();
            var sb = new StringBuilder();
            sb.AppendLine("# 时序日程簿导出");
            sb.AppendLine();

            var groups = entries
                .GroupBy(e => e.EffectiveCategory)
                .OrderBy(g => g.Key == Entry.DefaultCategory ? "" : g.Key, StringComparer.Ordinal);

            foreach (var group in groups)
            {
                sb.AppendLine("## " + group.Key);
                sb.AppendLine();
                foreach (var e in group.OrderBy(x => x.Completed).ThenBy(x => x.Unscheduled).ThenBy(x => x.At).ThenBy(x => x.Title))
                {
                    var meta = new List<string>();
                    meta.Add(e.Unscheduled ? "未排期" : e.At.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));
                    if (e.IsRecurring)
                    {
                        string desc = e.Recurrence.Describe();
                        if (e.Recurrence.IsLunar)
                        {
                            string lunar = RecurrenceCalculator.FormatLunarDate(e.At);
                            if (!String.IsNullOrEmpty(lunar)) desc += " (" + lunar + ")";
                        }
                        meta.Add(desc);
                    }
                    if (e.Important) meta.Add("重要");
                    if (e.HasOccurrenceOverride) meta.Add("本次已改期");
                    if (e.IsTeamAssigned) meta.Add(e.Assignment.Describe());
                    if (e.Reminder) meta.Add(e.Notified ? "已提醒" : "到点提醒");
                    sb.AppendFormat("- [{0}] {1}  `{2}`", e.Completed ? "x" : " ", e.Title, String.Join(" · ", meta));
                    sb.AppendLine();
                }
                sb.AppendLine();
            }

            if (completions.Count > 0)
            {
                sb.AppendLine("## 周期完成历史");
                sb.AppendLine();
                foreach (var c in completions.OrderByDescending(x => x.CompletedAt).ThenByDescending(x => x.ScheduledAt))
                {
                    string by = String.IsNullOrWhiteSpace(c.CompletedBy) ? "" : " · 完成人 " + c.CompletedBy;
                    sb.AppendFormat("- [x] {0}  `计划 {1} · 完成于 {2}{3}`",
                        c.Title,
                        c.ScheduledAt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
                        c.CompletedAt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
                        by);
                    sb.AppendLine();
                }
                sb.AppendLine();
            }

            var timelineEvents = book.Timeline ?? new List<TimelineEvent>();
            if (timelineEvents.Count > 0)
            {
                sb.AppendLine("## 本地事件时间轴");
                sb.AppendLine();
                foreach (var t in timelineEvents.OrderByDescending(x => x.OccurredAt))
                {
                    string detail = String.IsNullOrWhiteSpace(t.Detail) ? "" : " · " + t.Detail;
                    sb.AppendFormat("- `{0}` 【{1}】{2}  `{3}{4}`",
                        t.OccurredAt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                        TimelineEvent.OperationLabel(t.Operation),
                        t.Title,
                        String.IsNullOrWhiteSpace(t.Category) ? Entry.DefaultCategory : t.Category,
                        detail);
                    sb.AppendLine();
                }
                sb.AppendLine();
            }
            return sb.ToString();
        }

        public static string ExportJson(AgendaBook book)
        {
            if (book == null) throw new ArgumentNullException("book");
            var entries = book.Entries ?? new List<Entry>();
            var completions = book.Completions ?? new List<CompletionRecord>();
            var sb = new StringBuilder();
            sb.AppendLine("{");
            sb.AppendLine("  \"version\": " + book.Version + ",");
            sb.AppendLine("  \"entries\": [");
            for (int i = 0; i < entries.Count; i++)
            {
                var e = entries[i];
                sb.AppendLine("    {");
                sb.AppendLine("      \"id\": " + JsonString(e.Id) + ",");
                sb.AppendLine("      \"title\": " + JsonString(e.Title) + ",");
                sb.AppendLine("      \"category\": " + JsonString(e.EffectiveCategory) + ",");
                sb.AppendLine("      \"at\": " + (e.Unscheduled ? "null" : JsonString(FormatIso(e.At))) + ",");
                sb.AppendLine("      \"baseAt\": " + (e.BaseAt == DateTime.MinValue ? "null" : JsonString(FormatIso(e.BaseAt))) + ",");
                sb.AppendLine("      \"reminder\": " + JsonBool(e.Reminder) + ",");
                sb.AppendLine("      \"important\": " + JsonBool(e.Important) + ",");
                sb.AppendLine("      \"colorTag\": " + JsonString(e.ColorTag ?? "") + ",");
                sb.AppendLine("      \"completed\": " + JsonBool(e.Completed) + ",");
                sb.AppendLine("      \"notified\": " + JsonBool(e.Notified) + ",");
                sb.AppendLine("      \"unscheduled\": " + JsonBool(e.Unscheduled) + ",");
                if (e.IsRecurring)
                {
                    sb.AppendLine("      \"recurrence\": {");
                    sb.AppendLine("        \"frequency\": " + JsonString(e.Recurrence.Frequency.ToString()) + ",");
                    sb.AppendLine("        \"interval\": " + e.Recurrence.NormalizedInterval + ",");
                    sb.AppendLine("        \"anchorDay\": " + e.Recurrence.AnchorDay + ",");
                    sb.AppendLine("        \"calendar\": " + JsonString(e.Recurrence.NormalizedCalendar));
                    sb.AppendLine("      },");
                }
                else
                {
                    sb.AppendLine("      \"recurrence\": null,");
                }
                if (e.IsTeamAssigned)
                {
                    sb.AppendLine("      \"assignment\": {");
                    sb.AppendLine("        \"mode\": " + JsonString(e.Assignment.Mode.ToString()) + ",");
                    sb.AppendLine("        \"members\": [");
                    for (int m = 0; m < e.Assignment.Members.Count; m++)
                    {
                        var mp = e.Assignment.Members[m];
                        sb.Append("          { \"memberId\": " + JsonString(mp.MemberId)
                            + ", \"completed\": " + JsonBool(mp.Completed)
                            + ", \"completedAt\": " + (mp.CompletedAt == DateTime.MinValue ? "null" : JsonString(FormatIso(mp.CompletedAt)))
                            + " }");
                        sb.AppendLine(m + 1 < e.Assignment.Members.Count ? "," : "");
                    }
                    sb.AppendLine("        ]");
                    sb.AppendLine("      }");
                }
                else
                {
                    sb.AppendLine("      \"assignment\": null");
                }
                sb.Append("    }");
                sb.AppendLine(i + 1 < entries.Count ? "," : "");
            }
            sb.AppendLine("  ],");
            sb.AppendLine("  \"completions\": [");
            for (int i = 0; i < completions.Count; i++)
            {
                var c = completions[i];
                sb.AppendLine("    {");
                sb.AppendLine("      \"id\": " + JsonString(c.Id) + ",");
                sb.AppendLine("      \"entryId\": " + JsonString(c.EntryId) + ",");
                sb.AppendLine("      \"title\": " + JsonString(c.Title) + ",");
                sb.AppendLine("      \"category\": " + JsonString(String.IsNullOrWhiteSpace(c.Category) ? Entry.DefaultCategory : c.Category) + ",");
                sb.AppendLine("      \"scheduledAt\": " + JsonString(FormatIso(c.ScheduledAt)) + ",");
                sb.AppendLine("      \"seriesSlotAt\": " + (c.SeriesSlotAt == DateTime.MinValue ? "null" : JsonString(FormatIso(c.SeriesSlotAt))) + ",");
                sb.AppendLine("      \"wasOverridden\": " + JsonBool(c.WasOverridden) + ",");
                sb.AppendLine("      \"completedAt\": " + JsonString(FormatIso(c.CompletedAt)) + ",");
                sb.AppendLine("      \"advancedToAt\": " + JsonString(FormatIso(c.AdvancedToAt)) + ",");
                sb.AppendLine("      \"previousNotified\": " + JsonBool(c.PreviousNotified) + ",");
                sb.AppendLine("      \"completedBy\": " + (String.IsNullOrWhiteSpace(c.CompletedBy) ? "null" : JsonString(c.CompletedBy)));
                sb.Append("    }");
                sb.AppendLine(i + 1 < completions.Count ? "," : "");
            }
            sb.AppendLine("  ],");
            var timelineEvents = book.Timeline ?? new List<TimelineEvent>();
            sb.AppendLine("  \"timeline\": [");
            for (int i = 0; i < timelineEvents.Count; i++)
            {
                var t = timelineEvents[i];
                sb.AppendLine("    {");
                sb.AppendLine("      \"id\": " + JsonString(t.Id) + ",");
                sb.AppendLine("      \"entryId\": " + JsonString(t.EntryId ?? "") + ",");
                sb.AppendLine("      \"operation\": " + JsonString(t.Operation.ToString()) + ",");
                sb.AppendLine("      \"title\": " + JsonString(t.Title) + ",");
                sb.AppendLine("      \"category\": " + JsonString(String.IsNullOrWhiteSpace(t.Category) ? Entry.DefaultCategory : t.Category) + ",");
                sb.AppendLine("      \"occurredAt\": " + JsonString(FormatIso(t.OccurredAt)) + ",");
                sb.AppendLine("      \"detail\": " + JsonString(t.Detail ?? ""));
                sb.Append("    }");
                sb.AppendLine(i + 1 < timelineEvents.Count ? "," : "");
            }
            sb.AppendLine("  ]");
            sb.AppendLine("}");
            return sb.ToString();
        }

        public static int Migrate(IAgendaStore source, IAgendaStore target)
        {
            if (source == null) throw new ArgumentNullException("source");
            if (target == null) throw new ArgumentNullException("target");
            var srcAgenda = new Agenda(source);
            var dstAgenda = new Agenda(target);
            return dstAgenda.MergeFrom(srcAgenda.ExportSnapshot());
        }

        static string FormatIso(DateTime dt)
        {
            return dt.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);
        }

        static string JsonBool(bool value)
        {
            return value ? "true" : "false";
        }

        static string JsonString(string value)
        {
            if (value == null) return "null";
            var sb = new StringBuilder(value.Length + 2);
            sb.Append('"');
            foreach (char ch in value)
            {
                switch (ch)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (ch < 0x20) sb.AppendFormat(CultureInfo.InvariantCulture, "\\u{0:x4}", (int)ch);
                        else sb.Append(ch);
                        break;
                }
            }
            sb.Append('"');
            return sb.ToString();
        }
    }
}
