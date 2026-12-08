using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;

namespace Shixu
{
    /// <summary>
    /// 显示与交互偏好设置弹窗：管理完成态显示效果、一周起始日、主窗置顶、全局热键与桌面浮窗偏好。
    /// 只读写 IDisplayPreferenceStore，不触碰业务日程或提醒策略。
    /// </summary>
    public sealed class DisplaySettingsDialog
    {
        readonly Window window;
        bool resetDeskPosition;

        public DisplayPreference SavedPreference { get; private set; }

        public DisplaySettingsDialog(
            IDisplayPreferenceStore store,
            ResourceDictionary resources)
        {
            if (store == null) throw new ArgumentNullException("store");
            var current = store.Load();
            var page = Layouts.Load("DisplaySettings.xaml");
            if (resources != null) page.Resources.MergedDictionaries.Add(resources);

            window = new Window
            {
                Title = "显示与桌面驻留偏好",
                Content = page,
                Width = 560,
                SizeToContent = SizeToContent.Height,
                ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Language = XmlLanguage.GetLanguage("zh-CN")
            };

            var completedEffect = (ComboBox)page.FindName("CompletedEffectInput");
            var weekStart = (ComboBox)page.FindName("WeekStartInput");
            var embedDesktop = (CheckBox)page.FindName("EmbedDesktopInput");
            var mainTopmost = (CheckBox)page.FindName("MainTopmostInput");
            var lockWindow = (CheckBox)page.FindName("LockWindowInput");
            var deskAutoHide = (CheckBox)page.FindName("DeskAutoHideInput");
            var minimizeTray = (CheckBox)page.FindName("MinimizeTrayInput");
            var globalHotkeys = (CheckBox)page.FindName("GlobalHotkeysInput");
            var deskTrans = (Slider)page.FindName("DeskTransparencyInput");
            var deskTransLabel = (TextBlock)page.FindName("DeskTransparencyLabel");
            var status = (TextBlock)page.FindName("DisplayStatusText");

            completedEffect.SelectedIndex = (int)current.CompletedEffect;
            weekStart.SelectedIndex = current.WeekStartsOnSunday ? 1 : 0;
            embedDesktop.IsChecked = current.EmbedOnDesktop;
            mainTopmost.IsChecked = current.MainTopmost;
            lockWindow.IsChecked = current.LockMainWindow;
            deskAutoHide.IsChecked = current.DeskAutoHideAtTop;
            minimizeTray.IsChecked = current.MinimizeToTrayOnClose;
            globalHotkeys.IsChecked = current.EnableGlobalHotkeys;
            deskTrans.Value = current.DeskTransparency;
            deskTransLabel.Text = Math.Round(deskTrans.Value).ToString(CultureInfo.InvariantCulture) + "%";

            embedDesktop.Click += delegate
            {
                if (embedDesktop.IsChecked == true) mainTopmost.IsChecked = false;
            };
            mainTopmost.Click += delegate
            {
                if (mainTopmost.IsChecked == true) embedDesktop.IsChecked = false;
            };

            deskTrans.ValueChanged += delegate
            {
                deskTransLabel.Text = Math.Round(deskTrans.Value).ToString(CultureInfo.InvariantCulture) + "%";
            };

            ((Button)page.FindName("ResetDeskPositionButton")).Click += delegate
            {
                resetDeskPosition = true;
                status.Text = "保存后将重置桌面清单位置至屏幕右上角。";
            };

            ((Button)page.FindName("SaveDisplayButton")).Click += delegate
            {
                var latest = store.Load();
                latest.CompletedEffect = (CompletedDisplayMode)Math.Max(0, completedEffect.SelectedIndex);
                latest.WeekStartsOnSunday = weekStart.SelectedIndex == 1;
                latest.EmbedOnDesktop = embedDesktop.IsChecked == true;
                latest.MainTopmost = !latest.EmbedOnDesktop && mainTopmost.IsChecked == true;
                latest.LockMainWindow = lockWindow.IsChecked == true;
                latest.DeskAutoHideAtTop = deskAutoHide.IsChecked == true;
                latest.MinimizeToTrayOnClose = minimizeTray.IsChecked == true;
                latest.EnableGlobalHotkeys = globalHotkeys.IsChecked == true;
                latest.DeskTransparency = Math.Round(deskTrans.Value);
                if (resetDeskPosition)
                {
                    latest.DeskHasPosition = false;
                    latest.DeskLeft = 0;
                    latest.DeskTop = 0;
                }
                var normalized = latest.Normalize();
                store.Save(normalized);
                SavedPreference = normalized;
                window.DialogResult = true;
            };
        }

        public bool ShowDialog(Window owner)
        {
            window.Owner = owner;
            return window.ShowDialog() == true;
        }
    }
}
