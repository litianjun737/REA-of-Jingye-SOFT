using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Shixu
{
    /// <summary>领域数据完整性与规范化校验，供加载与合并共用。</summary>
    public static class AgendaValidator
    {
        static readonly HashSet<string> AllowedColorTags = new HashSet<string>(
            new[] { "", "coral", "amber", "emerald", "teal", "indigo", "violet" },
            StringComparer.OrdinalIgnoreCase);

        public static string NormalizeColorTag(string colorTag)
        {
            if (String.IsNullOrWhiteSpace(colorTag)) return "";
            string trimmed = colorTag.Trim().ToLowerInvariant();
            return AllowedColorTags.Contains(trimmed) ? trimmed : "";
        }

        public static string NormalizeCategory(string category, bool lenient)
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

        public static void ValidateAndNormalize(List<Entry> entryList, List<CompletionRecord> completionList, List<TimelineEvent> timelineList = null)
        {
            if (entryList == null || completionList == null)
                throw new InvalidDataException("日程文件中存在无效记录。");
            if (entryList.Any(e => e == null || String.IsNullOrWhiteSpace(e.Id) || String.IsNullOrWhiteSpace(e.Title))
                || entryList.GroupBy(e => e.Id).Any(g => g.Count() > 1))
                throw new InvalidDataException("日程文件中存在无效记录。");

            foreach (var e in entryList)
            {
                e.Category = NormalizeCategory(e.Category, true);
                e.ColorTag = NormalizeColorTag(e.ColorTag);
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

                if (e.Assignment != null)
                {
                    if (e.Assignment.Mode == TeamCompletionMode.Single || e.Assignment.Members == null || e.Assignment.Members.Count == 0)
                    {
                        e.Assignment = null;
                    }
                    else
                    {
                        try
                        {
                            e.Assignment = TeamAssignment.Normalize(
                                e.Assignment.Mode,
                                e.Assignment.Members.Where(m => m != null).Select(m => m.MemberId),
                                e.Assignment);
                        }
                        catch (ArgumentException ex)
                        {
                            throw new InvalidDataException("日程文件中存在无效的团队指派：" + ex.Message, ex);
                        }
                    }
                }
            }

            if (completionList.Any(c => c == null || String.IsNullOrWhiteSpace(c.Id) || String.IsNullOrWhiteSpace(c.EntryId) || String.IsNullOrWhiteSpace(c.Title))
                || completionList.GroupBy(c => c.Id).Any(g => g.Count() > 1))
                throw new InvalidDataException("日程文件中存在无效的完成记录。");

            foreach (var c in completionList)
            {
                c.Category = NormalizeCategory(c.Category, true);
            }

            if (timelineList != null)
            {
                if (timelineList.Any(t => t == null || String.IsNullOrWhiteSpace(t.Id) || String.IsNullOrWhiteSpace(t.Title))
                    || timelineList.GroupBy(t => t.Id).Any(g => g.Count() > 1))
                    throw new InvalidDataException("日程文件中存在无效的时间轴记录。");
                foreach (var t in timelineList)
                {
                    t.Category = NormalizeCategory(t.Category, true);
                    if (!Enum.IsDefined(typeof(TimelineOperation), t.Operation))
                        t.Operation = TimelineOperation.Create;
                    if (t.Detail == null) t.Detail = "";
                }
            }
        }
    }
}
