using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Shixu
{
    /// <summary>
    /// Windows 全局系统热键轻量封装（Win32 RegisterHotKey）：
    /// 支持 Ctrl+Alt+Q（呼出/隐藏主窗口）与 Ctrl+Alt+C（快速录入），冲突时优雅降级不阻塞启动。
    /// </summary>
    public sealed class GlobalHotkeys : IDisposable
    {
        const int WM_HOTKEY = 0x0312;
        const uint MOD_ALT = 0x0001;
        const uint MOD_CONTROL = 0x0002;
        const uint MOD_NOREPEAT = 0x4000;
        const uint VK_Q = 0x51;
        const uint VK_C = 0x43;

        const int IdToggleMain = 0x5301;
        const int IdQuickCapture = 0x5302;

        [DllImport("user32.dll", SetLastError = true)]
        static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll", SetLastError = true)]
        static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        readonly Window window;
        readonly Action onToggleMain;
        readonly Action onQuickCapture;
        readonly List<int> registeredIds = new List<int>();
        HwndSource source;
        IntPtr hwnd;

        public GlobalHotkeys(Window window, Action onToggleMain, Action onQuickCapture)
        {
            this.window = window;
            this.onToggleMain = onToggleMain;
            this.onQuickCapture = onQuickCapture;
        }

        public List<string> Apply(bool enabled)
        {
            UnregisterAll();
            var failed = new List<string>();
            if (!enabled || window == null) return failed;

            hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return failed;

            if (source == null)
            {
                source = HwndSource.FromHwnd(hwnd);
                if (source != null) source.AddHook(WndProc);
            }

            uint mods = MOD_CONTROL | MOD_ALT | MOD_NOREPEAT;
            if (RegisterHotKey(hwnd, IdToggleMain, mods, VK_Q)) registeredIds.Add(IdToggleMain);
            else failed.Add("Ctrl+Alt+Q");

            if (RegisterHotKey(hwnd, IdQuickCapture, mods, VK_C)) registeredIds.Add(IdQuickCapture);
            else failed.Add("Ctrl+Alt+C");

            return failed;
        }

        void UnregisterAll()
        {
            if (hwnd != IntPtr.Zero)
            {
                foreach (int id in registeredIds) UnregisterHotKey(hwnd, id);
            }
            registeredIds.Clear();
        }

        IntPtr WndProc(IntPtr h, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_HOTKEY)
            {
                int id = wParam.ToInt32();
                if (id == IdToggleMain)
                {
                    if (onToggleMain != null) onToggleMain();
                    handled = true;
                }
                else if (id == IdQuickCapture)
                {
                    if (onQuickCapture != null) onQuickCapture();
                    handled = true;
                }
            }
            return IntPtr.Zero;
        }

        public void Dispose()
        {
            UnregisterAll();
            if (source != null)
            {
                source.RemoveHook(WndProc);
                source = null;
            }
            hwnd = IntPtr.Zero;
        }
    }
}
