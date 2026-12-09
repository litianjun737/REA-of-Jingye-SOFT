using System;
using System.Windows.Media;

namespace Shixu
{
    /// <summary>
    /// 全局语义色板：
    /// 主窗口与桌面挂件统一采用「深邃冷蓝半透明玻璃」视觉体系，对话框沿用通透浅色卡片规范。
    /// </summary>
    public static class Palette
    {
        // Primary Translucent Cold-Navy Desktop Hub
        public static readonly Color HubSurfaceTop = Color.FromRgb(14, 34, 58);
        public static readonly Color HubSurfaceBottom = Color.FromRgb(9, 23, 42);
        public static readonly Brush HubBorder = Of("#80588BC2");
        public static readonly Brush HubDivider = Of("#386FA3D8");
        public static readonly Brush HubText = Of("#F2F7FC");
        public static readonly Brush HubTextMuted = Of("#8AA6C4");
        public static readonly Brush HubTextDone = Of("#7892AD");
        public static readonly Brush HubIcon = Of("#9BB6D3");
        public static readonly Brush HubIconActive = Of("#52B2FF");
        public static readonly Color HubTabBg = Color.FromRgb(17, 40, 68);
        public static readonly Color HubTabActiveBg = Color.FromRgb(19, 54, 94);
        public static readonly Brush HubTabBorder = Of("#665686B8");
        public static readonly Brush HubTabActiveBorder = Of("#52B2FF");
        public static readonly Brush HubAlertRed = Of("#FF4D4F");
        public static readonly Brush HubRowHover = Of("#3A2B5A8E");
        public static readonly Brush HubCheckBorder = Of("#8CA8C6");
        public static readonly Brush HubCheckDoneBorder = Of("#5B7795");
        public static readonly Brush HubTimeBadge = Of("#7AC5FF");
        public static readonly Brush HubTeamBg = Of("#2A3B6696");
        public static readonly Brush HubTeamFg = Of("#A8D4FA");
        public static readonly Brush HubTeamDoneBg = Of("#441D6CA8");
        public static readonly Brush HubTeamDoneFg = Of("#E4F4FF");

        // Light Dialogs & Settings Semantic Ink & Surfaces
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

        // Dark Material (Floating Widgets & Toast — harmonized with Cold-Navy Hub)
        public static readonly Brush ToastSurface = Of("#10243E");
        public static readonly Brush ToastText = Of("#F2F7FC");
        public static readonly Color DeskSurface = Color.FromRgb(14, 34, 58);
        public static readonly Brush DeskText = Of("#9BB6D3");
        public static readonly Brush WidgetCardBg = Of("#162E4D");
        public static readonly Brush WidgetBorder = Of("#35557A");
        public static readonly Brush WidgetAccent = Of("#4CA8F0");
        public static readonly Brush WidgetHoliday = Of("#FF6961");

        // Semantic Badges & Pills
        public static readonly Brush MemberDoneBg = Of("#E8F2FF");
        public static readonly Brush MemberDoneFg = Of("#0066D6");
        public static readonly Brush MemberTodoBg = Of("#F2F3F5");
        public static readonly Brush MemberTodoFg = Of("#48484A");
        public static readonly Brush ImportantFg = Of("#FFB84D");
        public static readonly Brush ImportantBg = Of("#33FF9F0A");
        public static readonly Brush CapsuleBg = Of("#2E3B6E9E");
        public static readonly Brush CapsuleFg = Of("#8FD2FF");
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
                case "coral": return Of("#FF5A52");
                case "amber": return Of("#FFA726");
                case "emerald": return Of("#3DD679");
                case "teal": return Of("#4CC9E0");
                case "indigo": return Of("#7B7EF8");
                case "violet": return Of("#C77DFF");
                default: return Clear;
            }
        }

        public static Brush TagSoftBg(string tag)
        {
            switch ((tag ?? "").Trim().ToLowerInvariant())
            {
                case "coral": return Of("#22FF5A52");
                case "amber": return Of("#22FFA726");
                case "emerald": return Of("#223DD679");
                case "teal": return Of("#224CC9E0");
                case "indigo": return Of("#227B7EF8");
                case "violet": return Of("#22C77DFF");
                default: return Clear;
            }
        }

        public static Brush TimelineOpBg(TimelineOperation op)
        {
            switch (op)
            {
                case TimelineOperation.Create: return Of("#283DD679");
                case TimelineOperation.Complete: return Of("#2852B2FF");
                case TimelineOperation.Edit: return Of("#28FFA726");
                case TimelineOperation.Delete: return Of("#28FF5A52");
                default: return Of("#288AA6C4");
            }
        }

        public static Brush TimelineOpFg(TimelineOperation op)
        {
            switch (op)
            {
                case TimelineOperation.Create: return Of("#5CE894");
                case TimelineOperation.Complete: return Of("#75C4FF");
                case TimelineOperation.Edit: return Of("#FFC266");
                case TimelineOperation.Delete: return Of("#FF7B75");
                default: return Of("#AFC6DE");
            }
        }

        public static Brush CreateHubSurfaceBrush(double transparencyPercent)
        {
            double clamped = transparencyPercent < 0 ? 0 : transparencyPercent > 65 ? 65 : transparencyPercent;
            double opacity = 1.0 - clamped / 100.0;
            var brush = new LinearGradientBrush(HubSurfaceTop, HubSurfaceBottom, 90);
            brush.Opacity = opacity;
            return brush;
        }

        public static Brush CreateHubTabBrush(bool active, double transparencyPercent)
        {
            double clamped = transparencyPercent < 0 ? 0 : transparencyPercent > 65 ? 65 : transparencyPercent;
            double opacity = active ? Math.Min(0.95, 1.0 - clamped / 100.0 + 0.14) : Math.Max(0.45, 1.0 - clamped / 100.0 - 0.04);
            return new SolidColorBrush(active ? HubTabActiveBg : HubTabBg) { Opacity = opacity };
        }

        public static Brush Of(string value)
        {
            return (Brush)new BrushConverter().ConvertFromString(value);
        }
    }
}
