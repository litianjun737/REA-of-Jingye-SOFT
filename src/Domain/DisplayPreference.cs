using System;

namespace Shixu
{
    public enum CompletedDisplayMode
    {
        Strikethrough = 0,
        SinkBottom = 1,
        Hide = 2
    }

    /// <summary>
    /// 显示与交互偏好域（纯表现与窗口交互策略，与业务条目及提醒投递策略严格解耦）：
    /// 控制完成态视觉呈现、一周起始日、主窗置顶、全局热键以及桌面浮窗透明度与位置持久化。
    /// </summary>
    public sealed class DisplayPreference
    {
        public CompletedDisplayMode CompletedEffect { get; set; }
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
        public bool DeskHasPosition { get; set; }
        public double DeskLeft { get; set; }
        public double DeskTop { get; set; }
        public double DeskWidth { get; set; }
        public double DeskHeight { get; set; }
        public double MonthTransparency { get; set; }
        public double WeekTransparency { get; set; }

        public DisplayPreference()
        {
            CompletedEffect = CompletedDisplayMode.Strikethrough;
            WeekStartsOnSunday = false;
            MainTopmost = false;
            EmbedOnDesktop = false;
            LockMainWindow = false;
            MinimizeToTrayOnClose = true;
            EnableGlobalHotkeys = true;
            DeskPin = true;
            DeskAutoHideAtTop = true;
            DeskTransparency = 18;
            DeskHasPosition = false;
            DeskWidth = 340;
            DeskHeight = 460;
            MonthTransparency = 22;
            WeekTransparency = 22;
        }

        public static DisplayPreference CreateDefault()
        {
            return new DisplayPreference();
        }

        public DisplayPreference Copy()
        {
            return (DisplayPreference)MemberwiseClone();
        }

        public DisplayPreference Normalize()
        {
            var copy = Copy();
            if (!Enum.IsDefined(typeof(CompletedDisplayMode), copy.CompletedEffect))
                copy.CompletedEffect = CompletedDisplayMode.Strikethrough;
            if (Double.IsNaN(copy.DeskTransparency) || Double.IsInfinity(copy.DeskTransparency))
                copy.DeskTransparency = 18;
            if (copy.DeskTransparency < 0) copy.DeskTransparency = 0;
            if (copy.DeskTransparency > 65) copy.DeskTransparency = 65;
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
            if (Double.IsNaN(copy.DeskWidth) || copy.DeskWidth < 300) copy.DeskWidth = 340;
            if (Double.IsNaN(copy.DeskHeight) || copy.DeskHeight < 215) copy.DeskHeight = 460;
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
