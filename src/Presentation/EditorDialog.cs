using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;

namespace Shixu
{
    /// <summary>
    /// 新建或编辑日程的对话框：只收集输入、调用 Agenda，并把结果回报给调用方。
    /// 不参与主窗口渲染，也不自行决定跳转到哪个视图。
    /// </summary>
    public sealed class EditorDialog
    {
        readonly Window window;

        public bool Stopped { get; private set; }
        public DateTime SavedAt { get; private set; }
        public bool SavedScheduled { get; private set; }

        public EditorDialog(Agenda agenda, Entry existing, DateTime basis, DateTime now, ResourceDictionary resources)
        {
            var page = Layouts.Load("Editor.xaml");
            page.Resources.MergedDictionaries.Add(resources);
            window = new Window
            {
                Title = existing == null ? "新建日程" : "编辑日程",
                Content = page,
                Width = 400,
                SizeToContent = SizeToContent.Height,
                ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Language = XmlLanguage.GetLanguage("zh-CN")
            };
            ((TextBlock)page.FindName("FormHeading")).Text = window.Title;

            var name = (TextBox)page.FindName("TitleInput");
            var date = (DatePicker)page.FindName("DateInput");
            var time = (TextBox)page.FindName("TimeInput");
            var remind = (CheckBox)page.FindName("RemindInput");
            var error = (TextBlock)page.FindName("ErrorText");
            var schedule = (CheckBox)page.FindName("ScheduleInput");
            var fields = (Grid)page.FindName("ScheduleFields");
            var repeat = (ComboBox)page.FindName("RepeatInput");
            var applyAll = (CheckBox)page.FindName("ApplyAll");
            var skip = (CheckBox)page.FindName("SkipInput");
            var stop = (Button)page.FindName("StopSeries");

            bool series = existing != null && existing.IsSeries;
            applyAll.Visibility = skip.Visibility = stop.Visibility = series ? Visibility.Visible : Visibility.Collapsed;
            if (existing != null) skip.IsChecked = existing.Skipped;

            schedule.IsChecked = existing == null || !existing.Unscheduled;
            fields.IsEnabled = remind.IsEnabled = repeat.IsEnabled = schedule.IsChecked == true;
            schedule.Click += delegate { fields.IsEnabled = remind.IsEnabled = repeat.IsEnabled = schedule.IsChecked == true; };

            var at = existing != null && !existing.Unscheduled ? existing.At : basis.Add(now.AddMinutes(10).TimeOfDay);
            if (existing == null && at.Date == now.Date && at < now) at = at.AddDays(1);

            name.Text = existing != null ? existing.Title : "";
            date.SelectedDate = at.Date;
            time.Text = at.ToString("HH:mm");
            remind.IsChecked = existing == null || existing.Reminder;
            repeat.SelectedIndex = RepeatIndex(existing);

            stop.Click += delegate
            {
                if (MessageBox.Show(window, "中断后，本期及以后未完成的重复会被删除，已完成的记录保留。", "中断重复",
                    MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK) return;
                try
                {
                    agenda.StopSeries(existing.Id);
                    Stopped = true;
                    window.Close();
                }
                catch (Exception ex) { error.Text = ex.Message; }
            };

            ((Button)page.FindName("SaveButton")).Click += delegate
            {
                DateTime clock = at;
                if (schedule.IsChecked == true
                    && (!DateTime.TryParseExact(time.Text.Trim(), new[] { "H:mm", "HH:mm" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out clock)
                        || !date.SelectedDate.HasValue))
                {
                    error.Text = "请选择日期，并按 09:30 的格式输入时间。";
                    return;
                }
                try
                {
                    DateTime saved = (date.SelectedDate ?? DateTime.Today).Date.Add(clock.TimeOfDay);
                    string rule = RuleOf(repeat);
                    if (series && applyAll.IsChecked == true)
                        agenda.SaveSeriesFuture(existing.Id, name.Text, saved, remind.IsChecked == true, rule);
                    else
                        agenda.Save(existing == null ? null : existing.Id, name.Text, saved, remind.IsChecked == true, schedule.IsChecked != true, rule);
                    if (existing != null && skip.IsChecked != existing.Skipped) agenda.Skip(existing.Id, skip.IsChecked == true);
                    SavedAt = saved;
                    SavedScheduled = schedule.IsChecked == true;
                    window.DialogResult = true;
                }
                catch (Exception ex) { error.Text = ex.Message; }
            };

            window.Loaded += delegate { name.Focus(); };
        }

        public bool ShowDialog(Window owner)
        {
            window.Owner = owner;
            return window.ShowDialog() == true;
        }

        static int RepeatIndex(Entry existing)
        {
            if (existing == null || existing.Repeat == null) return 0;
            if (existing.Repeat == Recurrence.Daily) return 1;
            if (existing.Repeat == Recurrence.Weekly) return 2;
            return 3;
        }

        static string RuleOf(ComboBox repeat)
        {
            var item = repeat.SelectedItem as ComboBoxItem;
            return item == null ? null : (string)item.Tag;
        }
    }
}
