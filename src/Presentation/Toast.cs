using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Shixu
{
    /// <summary>右下角一次性提示，十秒后自动关闭；不持有日程状态。</summary>
    public static class Toast
    {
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
                Top = work.Bottom - 98,
                Background = Palette.ToastSurface,
                Content = new Border { Padding = new Thickness(18, 12, 18, 12), Child = text }
            };
            var expiry = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
            expiry.Tick += delegate { expiry.Stop(); toast.Close(); };
            toast.Closed += delegate { expiry.Stop(); };
            toast.Show();
            expiry.Start();
        }
    }
}
