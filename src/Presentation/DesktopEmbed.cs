using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Shixu
{
    /// <summary>
    /// Windows 桌面底层嵌入与窗口锁定控制器：
    /// 启用「嵌入桌面」时，将窗口固定在所有普通应用窗口下方（HWND_BOTTOM），
    /// 并附加 WS_EX_TOOLWINDOW 免疫 Win+D 最小化；支持实时切换回普通窗口，无头环境下安全空转。
    /// </summary>
    public sealed class DesktopEmbed : IDisposable
    {
        const int GWL_EXSTYLE = -20;
        const int WS_EX_TOOLWINDOW = 0x00000080;
        const int WS_EX_APPWINDOW = 0x00040000;
        const int WM_WINDOWPOSCHANGING = 0x0046;
        const int WM_SYSCOMMAND = 0x0112;
        const int SC_MINIMIZE = 0xF020;
        const int SC_MOVE = 0xF010;

        static readonly IntPtr HWND_BOTTOM = new IntPtr(1);
        static readonly IntPtr HWND_NOTOPMOST = new IntPtr(-2);
        const uint SWP_NOSIZE = 0x0001;
        const uint SWP_NOMOVE = 0x0002;
        const uint SWP_NOZORDER = 0x0004;
        const uint SWP_NOACTIVATE = 0x0010;
        const uint SWP_FRAMECHANGED = 0x0020;

        [StructLayout(LayoutKind.Sequential)]
        struct WINDOWPOS
        {
            public IntPtr hwnd;
            public IntPtr hwndInsertAfter;
            public int x;
            public int y;
            public int cx;
            public int cy;
            public uint flags;
        }

        [DllImport("user32.dll", SetLastError = true)]
        static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", SetLastError = true)]
        static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

        [DllImport("user32.dll", SetLastError = true)]
        static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        readonly Window window;
        HwndSource source;
        IntPtr hwnd;
        bool embedded;
        bool locked;
        bool savedExStyle;
        int originalExStyle;

        public bool IsEmbedded { get { return embedded; } }
        public bool IsLocked { get { return locked; } }

        public DesktopEmbed(Window window)
        {
            this.window = window;
        }

        public void Apply(bool embedOnDesktop, bool lockPosition)
        {
            embedded = embedOnDesktop;
            locked = lockPosition;
            if (window == null) return;

            if (embedded && window.Topmost) window.Topmost = false;
            window.ShowInTaskbar = !embedded;

            hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;

            if (source == null)
            {
                source = HwndSource.FromHwnd(hwnd);
                if (source != null) source.AddHook(WndProc);
            }

            if (!savedExStyle)
            {
                originalExStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
                savedExStyle = true;
            }

            if (embedded)
            {
                int nextStyle = (originalExStyle | WS_EX_TOOLWINDOW) & ~WS_EX_APPWINDOW;
                SetWindowLong(hwnd, GWL_EXSTYLE, nextStyle);
                SetWindowPos(hwnd, HWND_BOTTOM, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_FRAMECHANGED);
            }
            else
            {
                SetWindowLong(hwnd, GWL_EXSTYLE, originalExStyle);
                SetWindowPos(hwnd, HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_FRAMECHANGED);
            }
        }

        IntPtr WndProc(IntPtr h, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_WINDOWPOSCHANGING && embedded && lParam != IntPtr.Zero)
            {
                var pos = (WINDOWPOS)Marshal.PtrToStructure(lParam, typeof(WINDOWPOS));
                pos.hwndInsertAfter = HWND_BOTTOM;
                pos.flags &= ~SWP_NOZORDER;
                Marshal.StructureToPtr(pos, lParam, true);
            }
            else if (msg == WM_SYSCOMMAND)
            {
                int cmd = wParam.ToInt32() & 0xFFF0;
                if (embedded && cmd == SC_MINIMIZE)
                {
                    handled = true;
                }
                else if (locked && cmd == SC_MOVE)
                {
                    handled = true;
                }
            }
            return IntPtr.Zero;
        }

        public void Dispose()
        {
            embedded = false;
            locked = false;
            if (source != null)
            {
                source.RemoveHook(WndProc);
                source = null;
            }
            hwnd = IntPtr.Zero;
        }
    }
}
