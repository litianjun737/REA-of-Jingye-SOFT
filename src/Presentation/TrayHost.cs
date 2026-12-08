using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Shixu
{
    /// <summary>
    /// Windows 系统托盘常驻宿主（基于系统自带 System.Windows.Forms.NotifyIcon，零外部依赖）：
    /// 提供单/双击呼出主窗、挂件快捷入口、嵌入桌面切换与彻底退出。
    /// </summary>
    public sealed class TrayHost : IDisposable
    {
        [DllImport("user32.dll", SetLastError = true)]
        static extern bool DestroyIcon(IntPtr hIcon);

        readonly NotifyIcon icon;
        readonly Icon appIcon;
        readonly IntPtr iconHandle;
        readonly ToolStripMenuItem embedItem;
        bool disposed;

        public TrayHost(
            Action onToggleMain,
            Action onQuickCapture,
            Action onOpenDesk,
            Action onOpenMonth,
            Action onOpenWeek,
            Func<bool> onToggleEmbed,
            Action onExit,
            bool initialEmbedded)
        {
            iconHandle = CreateTrayIconHandle();
            appIcon = Icon.FromHandle(iconHandle);

            var menu = new ContextMenuStrip();
            menu.Items.Add("显示 / 隐藏主窗口", null, delegate { if (onToggleMain != null) onToggleMain(); });
            menu.Items.Add("快速录入待办 (Ctrl+Alt+C)", null, delegate { if (onQuickCapture != null) onQuickCapture(); });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("桌面清单", null, delegate { if (onOpenDesk != null) onOpenDesk(); });
            menu.Items.Add("透明月历", null, delegate { if (onOpenMonth != null) onOpenMonth(); });
            menu.Items.Add("桌面周挂件", null, delegate { if (onOpenWeek != null) onOpenWeek(); });
            menu.Items.Add(new ToolStripSeparator());
            embedItem = new ToolStripMenuItem("主面板嵌入桌面") { Checked = initialEmbedded };
            embedItem.Click += delegate
            {
                if (onToggleEmbed != null) embedItem.Checked = onToggleEmbed();
            };
            menu.Items.Add(embedItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("退出时序", null, delegate { if (onExit != null) onExit(); });

            icon = new NotifyIcon
            {
                Icon = appIcon,
                Text = "时序 · 本地日程簿",
                ContextMenuStrip = menu,
                Visible = true
            };
            icon.MouseClick += delegate(object sender, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left && onToggleMain != null) onToggleMain();
            };
        }

        public void SyncEmbedChecked(bool embedded)
        {
            if (!disposed && embedItem != null) embedItem.Checked = embedded;
        }

        static IntPtr CreateTrayIconHandle()
        {
            using (var bmp = new Bitmap(32, 32))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                using (var bg = new SolidBrush(Color.FromArgb(0, 122, 255)))
                using (var path = RoundedRect(new Rectangle(2, 2, 28, 28), 8))
                {
                    g.FillPath(bg, path);
                }
                using (var pen = new Pen(Color.White, 2.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                {
                    g.DrawLine(pen, 8, 10, 24, 10);
                    g.DrawLine(pen, 8, 16, 20, 16);
                    g.DrawLine(pen, 8, 22, 15, 22);
                }
                return bmp.GetHicon();
            }
        }

        static GraphicsPath RoundedRect(Rectangle bounds, int radius)
        {
            int d = radius * 2;
            var path = new GraphicsPath();
            path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
            path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
            path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
            path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            try
            {
                icon.Visible = false;
                icon.Dispose();
                appIcon.Dispose();
                if (iconHandle != IntPtr.Zero) DestroyIcon(iconHandle);
            }
            catch { }
        }
    }
}
