using System.Windows.Media;

namespace Shixu
{
    /// <summary>代码绘制的界面色板，与 XAML 视觉规范对齐，避免十六进制颜色散落在各窗口。</summary>
    public static class Palette
    {
        public static readonly Brush Ink = Of("#172D40");
        public static readonly Brush Muted = Of("#526D80");
        public static readonly Brush Done = Of("#54697B");
        public static readonly Brush Stamp = Of("#375971");
        public static readonly Brush Divider = Of("#DFE7EE");
        public static readonly Brush Accent = Of("#0B607E");
        public static readonly Brush NavActive = Of("#29485E");
        public static readonly Brush Weekday = Of("#50677B");
        public static readonly Brush WeekdayActive = Of("#DAF5FB");
        public static readonly Brush DayNumber = Of("#263B50");
        public static readonly Brush DayCell = Of("#E8EFF4");
        public static readonly Brush DayDot = Of("#3089A2");
        public static readonly Brush DayDotActive = Of("#79E5F0");
        public static readonly Brush ToastSurface = Of("#15384D");
        public static readonly Brush ToastText = Of("#F2FAFF");
        public static readonly Color DeskSurface = Color.FromRgb(23, 38, 54);
        public static readonly Brush DeskText = Of("#D3E8F5");
        public static readonly Brush MemberDoneBg = Of("#D8F1F5");
        public static readonly Brush MemberDoneFg = Of("#0B607E");
        public static readonly Brush MemberTodoBg = Of("#EEF3F7");
        public static readonly Brush MemberTodoFg = Of("#3E5669");
        public static readonly Brush ImportantFg = Of("#C85A17");
        public static readonly Brush ImportantBg = Of("#FFF1DF");
        public static readonly Brush CapsuleBg = Of("#DFF3F8");
        public static readonly Brush CapsuleFg = Of("#0B607E");
        public static readonly Brush DeskCapsuleBg = Of("#264A61");
        public static readonly Brush DeskCapsuleFg = Of("#9CECF5");
        public static readonly Brush Clear = Brushes.Transparent;

        public static readonly string[] ColorTagKeys = new[] { "", "coral", "amber", "emerald", "teal", "indigo", "violet" };

        public static string ColorTagLabel(string tag)
        {
            switch ((tag ?? "").Trim().ToLowerInvariant())
            {
                case "coral": return "珊瑚红";
                case "amber": return "琥珀橙";
                case "emerald": return "翡翠绿";
                case "teal": return "晴空青";
                case "indigo": return "深海蓝";
                case "violet": return "丁香紫";
                default: return "无色标";
            }
        }

        public static Brush TagAccent(string tag)
        {
            switch ((tag ?? "").Trim().ToLowerInvariant())
            {
                case "coral": return Of("#D95B5B");
                case "amber": return Of("#D98A2B");
                case "emerald": return Of("#2E9B6B");
                case "teal": return Of("#1B8EA6");
                case "indigo": return Of("#3D6AC2");
                case "violet": return Of("#8259C4");
                default: return Clear;
            }
        }

        public static Brush TagSoftBg(string tag)
        {
            switch ((tag ?? "").Trim().ToLowerInvariant())
            {
                case "coral": return Of("#FFF5F5");
                case "amber": return Of("#FFF9EF");
                case "emerald": return Of("#F1FBF6");
                case "teal": return Of("#F0FAFC");
                case "indigo": return Of("#F3F7FF");
                case "violet": return Of("#F8F4FF");
                default: return Clear;
            }
        }

        public static Brush TimelineOpBg(TimelineOperation op)
        {
            switch (op)
            {
                case TimelineOperation.Create: return Of("#E7F7F0");
                case TimelineOperation.Complete: return Of("#DFF3F8");
                case TimelineOperation.Edit: return Of("#FFF3E2");
                case TimelineOperation.Delete: return Of("#FDECEC");
                default: return Of("#EDF2F7");
            }
        }

        public static Brush TimelineOpFg(TimelineOperation op)
        {
            switch (op)
            {
                case TimelineOperation.Create: return Of("#1E7A53");
                case TimelineOperation.Complete: return Of("#0B607E");
                case TimelineOperation.Edit: return Of("#B56212");
                case TimelineOperation.Delete: return Of("#B83B3B");
                default: return Of("#466175");
            }
        }

        public static Brush Of(string value)
        {
            return (Brush)new BrushConverter().ConvertFromString(value);
        }
    }
}
