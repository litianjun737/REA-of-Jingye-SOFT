using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;

namespace Shixu
{
    /// <summary>
    /// 提醒与投递策略设置弹窗：管理启动补发、普通提醒自动关闭、重要事项追提醒、节假日免打扰与延时预设。
    /// 只读写 IReminderPolicyStore，不接触日程条目存储。
    /// </summary>
    public sealed class ReminderSettingsDialog
    {
        readonly Window window;
        public ReminderPolicy SavedPolicy { get; private set; }

        public ReminderSettingsDialog(
            IReminderPolicyStore policyStore,
            ResourceDictionary resources)
        {
            if (policyStore == null) throw new ArgumentNullException("policyStore");
            var current = policyStore.Load();
            var page = Layouts.Load("ReminderSettings.xaml");
            if (resources != null) page.Resources.MergedDictionaries.Add(resources);

            window = new Window
            {
                Title = "提醒与投递策略",
                Content = page,
                Width = 540,
                SizeToContent = SizeToContent.Height,
                ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Language = XmlLanguage.GetLanguage("zh-CN")
            };

            var startupCatchup = (CheckBox)page.FindName("StartupCatchupInput");
            var autoClose = (CheckBox)page.FindName("AutoCloseNormalInput");
            var autoCloseSec = (TextBox)page.FindName("AutoCloseSecondsInput");
            var holidayDnd = (CheckBox)page.FindName("HolidayDndInput");
            var importantInterval = (TextBox)page.FindName("ImportantIntervalInput");
            var snoozePresets = (TextBox)page.FindName("SnoozePresetsInput");
            var error = (TextBlock)page.FindName("PolicyErrorText");

            startupCatchup.IsChecked = current.StartupCatchup;
            autoClose.IsChecked = current.AutoCloseNormal;
            autoCloseSec.Text = current.NormalAutoCloseSeconds.ToString(CultureInfo.InvariantCulture);
            holidayDnd.IsChecked = current.HolidayDoNotDisturb;
            importantInterval.Text = current.ImportantRepeatMinutes.ToString(CultureInfo.InvariantCulture);
            snoozePresets.Text = String.Join(", ", current.SnoozePresetsMinutes.Select(m => m.ToString(CultureInfo.InvariantCulture)));

            Action syncEnabled = delegate
            {
                autoCloseSec.IsEnabled = autoClose.IsChecked == true;
            };
            syncEnabled();
            autoClose.Click += delegate { syncEnabled(); };

            ((Button)page.FindName("SavePolicyButton")).Click += delegate
            {
                int closeSeconds = current.NormalAutoCloseSeconds;
                if (autoClose.IsChecked == true)
                {
                    if (!Int32.TryParse(autoCloseSec.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out closeSeconds)
                        || closeSeconds < 5 || closeSeconds > 3600)
                    {
                        error.Text = "普通提醒自动关闭秒数请输入 5 至 3600 之间的整数。";
                        return;
                    }
                }
                int repeatMin;
                if (!Int32.TryParse(importantInterval.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out repeatMin)
                    || repeatMin < 0 || repeatMin > 1440)
                {
                    error.Text = "重要事项追提醒间隔请输入 0 至 1440 分钟之间的整数。";
                    return;
                }
                try
                {
                    var presets = ReminderPolicy.ParseSnoozePresets(snoozePresets.Text);
                    var next = new ReminderPolicy
                    {
                        StartupCatchup = startupCatchup.IsChecked == true,
                        AutoCloseNormal = autoClose.IsChecked == true,
                        NormalAutoCloseSeconds = closeSeconds,
                        ImportantRepeatMinutes = repeatMin,
                        HolidayDoNotDisturb = holidayDnd.IsChecked == true,
                        SnoozePresetsMinutes = presets
                    }.Normalize();
                    policyStore.Save(next);
                    SavedPolicy = next;
                    window.DialogResult = true;
                }
                catch (Exception ex) { error.Text = ex.Message; }
            };
        }

        public bool ShowDialog(Window owner)
        {
            window.Owner = owner;
            return window.ShowDialog() == true;
        }
    }
}
