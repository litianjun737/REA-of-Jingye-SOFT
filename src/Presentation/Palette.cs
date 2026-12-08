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
        public static readonly Brush Clear = Brushes.Transparent;

        public static Brush Of(string value)
        {
            return (Brush)new BrushConverter().ConvertFromString(value);
        }
    }
}
