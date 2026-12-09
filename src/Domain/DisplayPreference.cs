using System;
using System.Collections.Generic;
using System.Linq;

namespace Shixu
{
    public enum CompletedDisplayMode
    {
        Strikethrough = 0,
        SinkBottom = 1,
        Hide = 2
    }

    public enum EntrySortMode
    {
        ByTime = 0,
        ByImportance = 1,
        ByTitle = 2
    }

    /// <summary>
    /// 显示与交互偏好域（纯表现与窗口交互策略，与业务条目及提醒投递策略严格解耦）：
    /// 控制完成态视觉呈现、一周起始日、主窗置顶、全局热键以及桌面浮窗透明度与位置持久化。
    /// </summary>
    public sealed class DisplayPreference
    {
        public const double DefaultDeskWidth = 360;
        public const double DefaultDeskHeight = 720;
        public const double MinDeskWidth = 300;
        public const double MaxDeskWidth = 560;
        public const double MinDeskHeight = 320;
        public const double MaxDeskHeight = 920;

        public CompletedDisplayMode CompletedEffect { get; set; }
        public EntrySortMode SortMode { get; set; }
        public bool WeekStartsOnSunday { get; set; }
        public bool MainTopmost { get; set; }
        public bool EmbedOnDesktop { get; set; }
        public bool LockMainWindow { get; set; }
        public bool MinimizeToTrayOnClose { get; set; }
        public bool EnableGlobalHotkeys { get; set; }
        public bool RecordEditsInTimeline { get; set; }
        public bool DeskPin { get; set; }
        public bool DeskAutoHideAtTop { get; set; }
        public double DeskTransparency { get; set; }
        public double MainTransparency { get; set; }
        public bool DeskHasPosition { get; set; }
        public double DeskLeft { get; set; }
        public double DeskTop { get; set; }
        public double DeskWidth { get; set; }
        public double DeskHeight { get; set; }
        public double MonthTransparency { get; set; }
        public double WeekTransparency { get; set; }
        public List<string> PinnedCategories { get; set; }

        public DisplayPreference()
        {
            CompletedEffect = CompletedDisplayMode.SinkBottom;
            SortMode = EntrySortMode.ByTime;
            WeekStartsOnSunday = false;
            MainTopmost = false;
            EmbedOnDesktop = false;
            LockMainWindow = false;
            MinimizeToTrayOnClose = true;
            EnableGlobalHotkeys = true;
            DeskPin = true;
            DeskAutoHideAtTop = true;
            DeskTransparency = 24;
            MainTransparency = 24;
            DeskHasPosition = false;
            DeskWidth = DefaultDeskWidth;
            DeskHeight = DefaultDeskHeight;
            MonthTransparency = 24;
            WeekTransparency = 24;
            PinnedCategories = new List<string>();
        }

        public static DisplayPreference CreateDefault()
        {
            return new DisplayPreference();
        }

        public DisplayPreference Copy()
        {
            var copy = (DisplayPreference)MemberwiseClone();
            copy.PinnedCategories = PinnedCategories == null
                ? new List<string>()
                : new List<string>(PinnedCategories);
            return copy;
        }

        public DisplayPreference Normalize()
        {
            var copy = Copy();
            if (!Enum.IsDefined(typeof(CompletedDisplayMode), copy.CompletedEffect))
                copy.CompletedEffect = CompletedDisplayMode.Strikethrough;
            if (!Enum.IsDefined(typeof(EntrySortMode), copy.SortMode))
                copy.SortMode = EntrySortMode.ByTime;
            if (Double.IsNaN(copy.DeskTransparency) || Double.IsInfinity(copy.DeskTransparency))
                copy.DeskTransparency = 24;
            if (copy.DeskTransparency < 0) copy.DeskTransparency = 0;
            if (copy.DeskTransparency > 65) copy.DeskTransparency = 65;
            if (Double.IsNaN(copy.MainTransparency) || Double.IsInfinity(copy.MainTransparency))
                copy.MainTransparency = 24;
            if (copy.MainTransparency < 0) copy.MainTransparency = 0;
            if (copy.MainTransparency > 65) copy.MainTransparency = 65;
            if (copy.PinnedCategories == null)
                copy.PinnedCategories = new List<string>();
            else
                copy.PinnedCategories = copy.PinnedCategories
                    .Where(c => !String.IsNullOrWhiteSpace(c))
                    .Select(c => c.Trim())
                    .Distinct(StringComparer.Ordinal)
                    .ToList();
            if (Double.IsNaN(copy.MonthTransparency) || Double.IsInfinity(copy.MonthTransparency))
                copy.MonthTransparency = 22;
            if (copy.MonthTransparency < 0) copy.MonthTransparency = 0;
            if (copy.MonthTransparency > 65) copy.MonthTransparency = 65;
            if (Double.IsNaN(copy.WeekTransparency) || Double.IsInfinity(copy.WeekTransparency))
                copy.WeekTransparency = 22;
            if (copy.WeekTransparency < 0) copy.WeekTransparency = 0;
            if (copy.WeekTransparency > 65) copy.WeekTransparency = 65;
            // 嵌入桌面与置顶互斥：优先尊重嵌入桌面
            if (copy.EmbedOnDesktop) copy.MainTopmost = false;
            // 防止旧版意外最大化写入全屏尺寸（如 2048x1056）导致桌面清单永久全屏：超限时自动自愈回 1:2.0 竖长比例。
            bool abnormalSize = Double.IsNaN(copy.DeskWidth) || Double.IsInfinity(copy.DeskWidth)
                || Double.IsNaN(copy.DeskHeight) || Double.IsInfinity(copy.DeskHeight)
                || copy.DeskWidth < MinDeskWidth || copy.DeskWidth > MaxDeskWidth
                || copy.DeskHeight < MinDeskHeight || copy.DeskHeight > MaxDeskHeight;
            if (abnormalSize)
            {
                copy.DeskWidth = DefaultDeskWidth;
                copy.DeskHeight = DefaultDeskHeight;
                copy.DeskHasPosition = false;
                copy.DeskLeft = 0;
                copy.DeskTop = 0;
            }
            if (Double.IsNaN(copy.DeskLeft) || Double.IsInfinity(copy.DeskLeft)
                || Double.IsNaN(copy.DeskTop) || Double.IsInfinity(copy.DeskTop))
            {
                copy.DeskHasPosition = false;
                copy.DeskLeft = 0;
                copy.DeskTop = 0;
            }
            return copy;
        }

        /// <summary>按一周起始日偏好计算目标日期所在周的首日。</summary>
        public DateTime WeekStartOf(DateTime date)
        {
            var d = date.Date;
            int offset = WeekStartsOnSunday ? (int)d.DayOfWeek : (((int)d.DayOfWeek + 6) % 7);
            return d.AddDays(-offset);
        }

        public static string DescribeCompletedEffect(CompletedDisplayMode mode)
        {
            switch (mode)
            {
                case CompletedDisplayMode.SinkBottom: return "划线并沉底";
                case CompletedDisplayMode.Hide: return "列表中隐藏";
                default: return "保留划线";
            }
        }

        public static string DescribeSortMode(EntrySortMode mode)
        {
            switch (mode)
            {
                case EntrySortMode.ByImportance: return "按重要度";
                case EntrySortMode.ByTitle: return "按标题";
                default: return "按时间";
            }
        }

        /// <summary>主窗口与桌面浮窗共用的确定性排序规则，消除重复排序逻辑。</summary>
        public IEnumerable<Entry> SortEntries(IEnumerable<Entry> entries, bool sinkCompleted)
        {
            if (entries == null) return new Entry[0];
            if (SortMode == EntrySortMode.ByImportance)
            {
                return sinkCompleted
                    ? entries.OrderBy(e => e.Completed).ThenBy(e => !e.Important).ThenBy(e => e.Unscheduled).ThenBy(e => e.At).ThenBy(e => e.Title, StringComparer.OrdinalIgnoreCase)
                    : entries.OrderBy(e => !e.Important).ThenBy(e => e.Unscheduled).ThenBy(e => e.At).ThenBy(e => e.Title, StringComparer.OrdinalIgnoreCase);
            }
            if (SortMode == EntrySortMode.ByTitle)
            {
                return sinkCompleted
                    ? entries.OrderBy(e => e.Completed).ThenBy(e => e.Title, StringComparer.OrdinalIgnoreCase).ThenBy(e => e.Unscheduled).ThenBy(e => e.At)
                    : entries.OrderBy(e => e.Title, StringComparer.OrdinalIgnoreCase).ThenBy(e => e.Unscheduled).ThenBy(e => e.At);
            }
            return sinkCompleted
                ? entries.OrderBy(e => e.Completed).ThenBy(e => e.Unscheduled).ThenBy(e => e.At).ThenBy(e => e.Title, StringComparer.OrdinalIgnoreCase)
                : entries.OrderBy(e => e.Unscheduled).ThenBy(e => e.At).ThenBy(e => e.Title, StringComparer.OrdinalIgnoreCase);
        }
    }

    public interface IDisplayPreferenceStore
    {
        DisplayPreference Load();
        void Save(DisplayPreference preference);
    }

    public sealed class InMemoryDisplayPreferenceStore : IDisplayPreferenceStore
    {
        DisplayPreference current;

        public InMemoryDisplayPreferenceStore(DisplayPreference initial = null)
        {
            current = (initial ?? DisplayPreference.CreateDefault()).Normalize();
        }

        public DisplayPreference Load()
        {
            return current.Copy();
        }

        public void Save(DisplayPreference preference)
        {
            if (preference == null) throw new ArgumentNullException("preference");
            current = preference.Normalize();
        }
    }
}
