using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Shixu
{
    /// <summary>
    /// 右下角提醒提示：支持纯文本一次性提示与带「延时（Snooze）/ 直接完成」动作的交互提醒卡片。
    /// 普通提醒遵循策略自动关闭；重要事项常驻等待用户显式处理。不直接持有日程簿，通过回调写回领域层。
    /// </summary>
    public static class Toast
    {
        static readonly List<Window> Active = new List<Window>();

        public static void Show(string message)
        {
            var work = SystemParameters.WorkArea;
            var text = new TextBlock
            {
                Text = message,
                FontSize = 16,
                Foreground = Palette.ToastText,
                TextWrapping = TextWrapping.Wrap,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            int slot = Active.Count;
            double top = Math.Max(work.Top + 16, work.Bottom - 98 - slot * 92);
            var toast = new Window
            {
                Width = 310,
                Height = 82,
                ShowActivated = false,
                ShowInTaskbar = false,
                Topmost = true,
                WindowStyle = WindowStyle.None,
                ResizeMode = ResizeMode.NoResize,
                Left = work.Right - 326,
                Top = top,
                Background = Palette.ToastSurface,
                Content = new Border { Padding = new Thickness(18, 12, 18, 12), Child = text }
            };
            var expiry = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
            expiry.Tick += delegate { expiry.Stop(); toast.Close(); };
            toast.Closed += delegate { expiry.Stop(); Active.Remove(toast); };
            Active.Add(toast);
            toast.Show();
            expiry.Start();
        }

        /// <summary>构建可交互提醒卡片内容（也供无头验收与离屏截图复用）。</summary>
        public static Border BuildReminderCard(
            Entry entry,
            ReminderPolicy policy,
            Action<string, int> onSnooze,
            Action<string> onComplete,
            Action onClose)
        {
            var resolvedPolicy = (policy ?? ReminderPolicy.CreateDefault()).Normalize();
            bool important = entry != null && entry.Important;

            var accentBrush = important ? Palette.Of("#FF9F0A") : Palette.WidgetAccent;
            var stack = new StackPanel();

            var header = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 6) };
            var closeBtn = new Button
            {
                Name = "ToastClose",
                Content = "×",
                Foreground = Palette.DeskText,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(6, 0, 2, 0),
                FontSize = 15,
                VerticalAlignment = VerticalAlignment.Center
            };
            AutomationProperties.SetName(closeBtn, "关闭提醒");
            closeBtn.Click += delegate { if (onClose != null) onClose(); };
            DockPanel.SetDock(closeBtn, Dock.Right);
            header.Children.Add(closeBtn);

            var badge = new TextBlock
            {
                Text = important ? "★ 重要提醒 · 常驻等待处理" : "⏰ 日程提醒",
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = important ? Palette.Of("#FFD29B") : Palette.DayDotActive,
                VerticalAlignment = VerticalAlignment.Center
            };
            header.Children.Add(badge);
            stack.Children.Add(header);

            var titleBlock = new TextBlock
            {
                Text = entry != null ? entry.Title : "",
                FontSize = 16,
                FontWeight = FontWeights.SemiBold,
                Foreground = Palette.ToastText,
                TextWrapping = TextWrapping.Wrap,
                MaxHeight = 46,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            stack.Children.Add(titleBlock);

            var metaText = entry != null ? Labels.DeskMeta(entry) : "";
            stack.Children.Add(new TextBlock
            {
                Text = metaText,
                FontSize = 12,
                Foreground = Palette.DeskText,
                Margin = new Thickness(0, 3, 0, 10),
                TextTrimming = TextTrimming.CharacterEllipsis
            });

            var actions = new WrapPanel();
            foreach (int minutes in resolvedPolicy.SnoozePresetsMinutes)
            {
                int currentMinutes = minutes;
                var snoozeBtn = new Button
                {
                    Content = "延时" + ReminderPolicy.FormatMinutesLabel(currentMinutes),
                    Tag = currentMinutes,
                    FontSize = 12,
                    Foreground = Palette.ToastText,
                    Background = Palette.Of("#2A2F3A"),
                    BorderBrush = Palette.Of("#3F4656"),
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(9, 4, 9, 4),
                    Margin = new Thickness(0, 0, 6, 4)
                };
                AutomationProperties.SetName(snoozeBtn, "延时 " + ReminderPolicy.FormatMinutesLabel(currentMinutes));
                snoozeBtn.Click += delegate
                {
                    if (onSnooze != null && entry != null) onSnooze(entry.Id, currentMinutes);
                    if (onClose != null) onClose();
                };
                actions.Children.Add(snoozeBtn);
            }

            var completeBtn = new Button
            {
                Content = entry != null && entry.IsRecurring ? "✓ 完成本期" : "✓ 完成",
                Tag = "complete",
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = Brushes.White,
                Background = Palette.Accent,
                BorderBrush = Palette.DayDotActive,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 4, 10, 4),
                Margin = new Thickness(0, 0, 0, 4)
            };
            AutomationProperties.SetName(completeBtn, "立即完成 " + (entry != null ? entry.Title : ""));
            completeBtn.Click += delegate
            {
                if (onComplete != null && entry != null) onComplete(entry.Id);
                if (onClose != null) onClose();
            };
            actions.Children.Add(completeBtn);
            stack.Children.Add(actions);

            return new Border
            {
                Background = Palette.ToastSurface,
                BorderBrush = accentBrush,
                BorderThickness = new Thickness(3, 1, 1, 1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(15, 12, 15, 11),
                Child = stack
            };
        }

        public static void ShowReminder(
            Entry entry,
            ReminderPolicy policy,
            Action<string, int> onSnooze,
            Action<string> onComplete)
        {
            if (entry == null) return;
            var resolvedPolicy = (policy ?? ReminderPolicy.CreateDefault()).Normalize();
            var work = SystemParameters.WorkArea;
            int slot = Active.Count;
            double cardHeight = 148;
            double top = Math.Max(work.Top + 16, work.Bottom - (cardHeight + 16) - slot * (cardHeight + 12));

            Window toast = null;
            Action closeSelf = delegate { if (toast != null) toast.Close(); };
            var card = BuildReminderCard(entry, resolvedPolicy, onSnooze, onComplete, closeSelf);

            toast = new Window
            {
                Width = 348,
                SizeToContent = SizeToContent.Height,
                ShowActivated = false,
                ShowInTaskbar = false,
                Topmost = true,
                WindowStyle = WindowStyle.None,
                AllowsTransparency = true,
                Background = Brushes.Transparent,
                ResizeMode = ResizeMode.NoResize,
                Left = work.Right - 364,
                Top = top,
                Content = card
            };

            DispatcherTimer expiry = null;
            if (!entry.Important && resolvedPolicy.AutoCloseNormal)
            {
                expiry = new DispatcherTimer { Interval = TimeSpan.FromSeconds(resolvedPolicy.NormalAutoCloseSeconds) };
                expiry.Tick += delegate { expiry.Stop(); toast.Close(); };
            }
            toast.Closed += delegate
            {
                if (expiry != null) expiry.Stop();
                Active.Remove(toast);
            };
            Active.Add(toast);
            toast.Show();
            if (expiry != null) expiry.Start();
        }
    }
}
