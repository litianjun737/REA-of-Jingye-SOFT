using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Shixu
{
    /// <summary>右下角一次性提示，支持多条错位堆叠并在十秒后自动关闭；不持有日程状态。</summary>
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
    }
}
