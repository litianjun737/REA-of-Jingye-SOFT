using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace Shixu
{
    /// <summary>
    /// 防止无边框桌面挂件拖到屏幕顶端时被 Windows Aero Snap 强制最大化，
    /// 并提供不触发 Aero Snap 最大化虚框的 DPI 感知丝滑拖动。
    /// </summary>
    public sealed class WindowSnapGuard : IDisposable
    {
        const int WM_SYSCOMMAND = 0x0112;
        const int SC_MAXIMIZE = 0xF030;
        const int WM_NCLBUTTONDBLCLK = 0x00A3;

        [StructLayout(LayoutKind.Sequential)]
        struct POINT
        {
            public int X;
            public int Y;
        }

        [DllImport("user32.dll")]
        static extern bool GetCursorPos(out POINT lpPoint);

        static readonly DependencyPropertyDescriptor StateDesc =
            DependencyPropertyDescriptor.FromProperty(Window.WindowStateProperty, typeof(Window));

        readonly Window window;
        HwndSource source;

        public WindowSnapGuard(Window window)
        {
            this.window = window;
            if (window == null) return;
            window.SourceInitialized += OnSourceInitialized;
            window.StateChanged += OnStateChanged;
            if (StateDesc != null) StateDesc.AddValueChanged(window, OnStateChanged);
        }

        /// <summary>
        /// 用鼠标捕获拖动替代 Win32 DragMove：拖到屏幕最顶端不会触发 Aero Snap 全屏预览或最大化，
        /// 完整保留挂件长宽比，支持高 DPI 精确跟手。
        /// </summary>
        public static void EnableSmoothDrag(Window window, FrameworkElement grip, Action onDragStart = null, Action onDragEnd = null)
        {
            if (window == null || grip == null) return;
            bool dragging = false;
            Point startCursorDip = new Point();
            double startLeft = 0;
            double startTop = 0;

            grip.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
            {
                if (e.ChangedButton != MouseButton.Left) return;
                if (onDragStart != null) onDragStart();
                startCursorDip = GetCursorDip(window);
                startLeft = window.Left;
                startTop = window.Top;
                dragging = true;
                grip.CaptureMouse();
                e.Handled = true;
            };

            grip.MouseMove += delegate(object sender, MouseEventArgs e)
            {
                if (!dragging) return;
                if (e.LeftButton != MouseButtonState.Pressed)
                {
                    dragging = false;
                    if (grip.IsMouseCaptured) grip.ReleaseMouseCapture();
                    if (onDragEnd != null) onDragEnd();
                    return;
                }
                Point cur = GetCursorDip(window);
                var area = SystemParameters.WorkArea;
                double nextLeft = startLeft + (cur.X - startCursorDip.X);
                double nextTop = startTop + (cur.Y - startCursorDip.Y);
                if (nextTop < area.Top) nextTop = area.Top;
                window.Left = nextLeft;
                window.Top = nextTop;
            };

            grip.MouseLeftButtonUp += delegate(object sender, MouseButtonEventArgs e)
            {
                if (!dragging) return;
                dragging = false;
                if (grip.IsMouseCaptured) grip.ReleaseMouseCapture();
                if (onDragEnd != null) onDragEnd();
                e.Handled = true;
            };

            grip.LostMouseCapture += delegate
            {
                if (!dragging) return;
                dragging = false;
                if (onDragEnd != null) onDragEnd();
            };
        }

        static Point GetCursorDip(Visual visual)
        {
            POINT pt;
            GetCursorPos(out pt);
            var src = PresentationSource.FromVisual(visual);
            if (src != null && src.CompositionTarget != null)
            {
                Matrix m = src.CompositionTarget.TransformFromDevice;
                return m.Transform(new Point(pt.X, pt.Y));
            }
            return new Point(pt.X, pt.Y);
        }

        void OnSourceInitialized(object sender, EventArgs e)
        {
            Attach();
        }

        public void Attach()
        {
            if (window == null || source != null) return;
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;
            source = HwndSource.FromHwnd(hwnd);
            if (source != null) source.AddHook(WndProc);
        }

        void OnStateChanged(object sender, EventArgs e)
        {
            if (window != null && window.WindowState == WindowState.Maximized)
            {
                window.WindowState = WindowState.Normal;
            }
        }

        IntPtr WndProc(IntPtr h, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_SYSCOMMAND && (wParam.ToInt32() & 0xFFF0) == SC_MAXIMIZE)
            {
                handled = true;
            }
            else if (msg == WM_NCLBUTTONDBLCLK)
            {
                handled = true;
            }
            return IntPtr.Zero;
        }

        public void Dispose()
        {
            if (window != null)
            {
                window.SourceInitialized -= OnSourceInitialized;
                window.StateChanged -= OnStateChanged;
                if (StateDesc != null) StateDesc.RemoveValueChanged(window, OnStateChanged);
            }
            if (source != null)
            {
                source.RemoveHook(WndProc);
                source = null;
            }
        }
    }
}
