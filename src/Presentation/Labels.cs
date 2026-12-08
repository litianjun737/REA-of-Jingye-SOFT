using System;
using System.Collections.Generic;

namespace Shixu
{
    /// <summary>主窗口与桌面浮窗共用的状态/周期/团队/历史文案规则，集中一处消除重复逻辑。</summary>
    public static class Labels
    {
        public static string RecurrenceTag(Entry e)
        {
            if (e == null || !e.IsRecurring) return "";
            string desc = e.Recurrence.Describe();
            if (e.Recurrence.IsLunar)
            {
                string lunar = RecurrenceCalculator.FormatLunarDate(e.At);
                if (!String.IsNullOrEmpty(lunar)) desc += " (" + lunar + ")";
            }
            return desc;
        }

        public static string Status(Entry e)
        {
            var parts = new List<string>();
            if (e.Important) parts.Add("★ 重要");
            if (e.EffectiveCategory != Entry.DefaultCategory) parts.Add(e.EffectiveCategory);
            string recur = RecurrenceTag(e);
            if (!String.IsNullOrEmpty(recur)) parts.Add(recur);
            if (e.HasOccurrenceOverride) parts.Add("本次已改期");
            if (e.IsTeamAssigned) parts.Add(e.Assignment.Describe());
            parts.Add(e.Completed ? "已完成" : !e.Reminder ? "无提醒" : e.Notified ? "已提醒" : "到点提醒");
            return String.Join("  ·  ", parts);
        }

        public static string DeskMeta(Entry e)
        {
            var parts = new List<string>();
            if (e.Important) parts.Add("★ 重要");
            if (e.EffectiveCategory != Entry.DefaultCategory) parts.Add(e.EffectiveCategory);
            parts.Add(e.Unscheduled ? "未排期" : e.At.ToString("M月d日  HH:mm"));
            string recur = RecurrenceTag(e);
            if (!String.IsNullOrEmpty(recur)) parts.Add(recur);
            if (e.HasOccurrenceOverride) parts.Add("已改期");
            if (e.IsTeamAssigned) parts.Add(e.Assignment.Describe());
            return String.Join("  ·  ", parts);
        }

        public static string ReminderSummary(Entry e, DateTime now)
        {
            if (e == null) return "";
            var lines = new List<string>();
            lines.Add(e.Unscheduled ? "排期：未排期" : "时间：" + NaturalTimeParser.FormatCapsule(e.At, now) + "（" + e.At.ToString("yyyy-MM-dd HH:mm") + "）");
            lines.Add("重要事项：" + (e.Important ? "重要" : "普通"));
            lines.Add("重复提醒：" + (e.IsRecurring ? RecurrenceTag(e) : "不重复"));
            if (!String.IsNullOrEmpty(e.ColorTag)) lines.Add("色标：" + Palette.ColorTagLabel(e.ColorTag));
            lines.Add("分类：" + e.EffectiveCategory);
            return String.Join("\n", lines);
        }

        public static string HistoryMeta(CompletionRecord record)
        {
            var parts = new List<string>();
            if (!String.IsNullOrWhiteSpace(record.Category) && record.Category != Entry.DefaultCategory)
                parts.Add(record.Category);
            parts.Add("周期已完成");
            parts.Add("完成于 " + record.CompletedAt.ToString("MM/dd HH:mm"));
            if (!String.IsNullOrWhiteSpace(record.CompletedBy))
                parts.Add(record.CompletedBy);
            return String.Join("  ·  ", parts);
        }

        public static string ActionPrefix(Entry e)
        {
            return e.Completed ? "恢复待办 " : e.IsRecurring ? "完成本期 " : "标记完成 ";
        }
    }
}
