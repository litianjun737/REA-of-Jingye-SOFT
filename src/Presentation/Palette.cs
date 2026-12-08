using System.Windows.Media;

namespace Shixu
{
    /// <summary>
    /// 全局语义色板（遵循 Apple macOS Human Interface Guidelines 语义色彩体系）：
    /// 主窗口采用通透浅灰白与 System Blue (#007AFF)，桌面悬浮挂件与提醒卡统一采用深色磨砂基色 (#1C1E24)。
    /// </summary>
    public static class Palette
    {
        // Apple macOS Light Semantic Ink & Surfaces
        public static readonly Brush Ink = Of("#1D1D1F");
        public static readonly Brush Muted = Of("#6E6E73");
        public static readonly Brush Done = Of("#8E8E93");
        public static readonly Brush Stamp = Of("#3A3A3C");
        public static readonly Brush Divider = Of("#E5E7EB");
        public static readonly Brush Accent = Of("#007AFF");
        public static readonly Brush AccentSoft = Of("#E8F2FF");
        public static readonly Brush NavActive = Of("#E2EEFF");
        public static readonly Brush NavActiveText = Of("#0066D6");
        public static readonly Brush NavText = Of("#3A3A3C");
        public static readonly Brush Weekday = Of("#6E6E73");
        public static readonly Brush WeekdayActive = Of("#DCEEFF");
        public static readonly Brush DayNumber = Of("#1D1D1F");
        public static readonly Brush DayCell = Of("#F1F3F6");
        public static readonly Brush DayDot = Of("#007AFF");
        public static readonly Brush DayDotActive = Of("#64D2FF");

        // Apple macOS Dark Material (Widgets & Toast)
        public static readonly Brush ToastSurface = Of("#1C1E24");
        public static readonly Brush ToastText = Of("#F5F5F7");
        public static readonly Color DeskSurface = Color.FromRgb(28, 30, 36);
        public static readonly Brush DeskText = Of("#AEAEB2");
        public static readonly Brush WidgetCardBg = Of("#262A33");
        public static readonly Brush WidgetBorder = Of("#383D4A");
        public static readonly Brush WidgetAccent = Of("#0A84FF");
        public static readonly Brush WidgetHoliday = Of("#FF6961");

        // Semantic Badges & Pills
        public static readonly Brush MemberDoneBg = Of("#E8F2FF");
        public static readonly Brush MemberDoneFg = Of("#0066D6");
        public static readonly Brush MemberTodoBg = Of("#F2F3F5");
        public static readonly Brush MemberTodoFg = Of("#48484A");
        public static readonly Brush ImportantFg = Of("#C96A00");
        public static readonly Brush ImportantBg = Of("#FFF3E0");
        public static readonly Brush CapsuleBg = Of("#E8F2FF");
        public static readonly Brush CapsuleFg = Of("#0066D6");
        public static readonly Brush DeskCapsuleBg = Of("#263A52");
        public static readonly Brush DeskCapsuleFg = Of("#64D2FF");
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
                case "coral": return Of("#FF3B30");
                case "amber": return Of("#FF9500");
                case "emerald": return Of("#34C759");
                case "teal": return Of("#30B0C7");
                case "indigo": return Of("#5856D6");
                case "violet": return Of("#AF52DE");
                default: return Clear;
            }
        }

        public static Brush TagSoftBg(string tag)
        {
            switch ((tag ?? "").Trim().ToLowerInvariant())
            {
                case "coral": return Of("#FFF2F1");
                case "amber": return Of("#FFF7EB");
                case "emerald": return Of("#EEFAF1");
                case "teal": return Of("#EEF9FB");
                case "indigo": return Of("#F1F1FC");
                case "violet": return Of("#F8F1FC");
                default: return Clear;
            }
        }

        public static Brush TimelineOpBg(TimelineOperation op)
        {
            switch (op)
            {
                case TimelineOperation.Create: return Of("#EAF8EE");
                case TimelineOperation.Complete: return Of("#E8F2FF");
                case TimelineOperation.Edit: return Of("#FFF4E5");
                case TimelineOperation.Delete: return Of("#FFECEB");
                default: return Of("#F1F3F6");
            }
        }

        public static Brush TimelineOpFg(TimelineOperation op)
        {
            switch (op)
            {
                case TimelineOperation.Create: return Of("#1B8A39");
                case TimelineOperation.Complete: return Of("#0066D6");
                case TimelineOperation.Edit: return Of("#C96A00");
                case TimelineOperation.Delete: return Of("#D70015");
                default: return Of("#48484A");
            }
        }

        public static Brush Of(string value)
        {
            return (Brush)new BrushConverter().ConvertFromString(value);
        }
    }
}
