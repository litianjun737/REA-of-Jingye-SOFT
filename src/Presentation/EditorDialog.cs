using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;

namespace Shixu
{
    /// <summary>
    /// 新建或编辑日程对话框：支持分类、公历/农历周期、单次改期覆写、跳过本期、团队指派与删除。
    /// 只收集输入并原子调用 Agenda，将结果回报给调用方，不直接操作主窗口状态。
    /// </summary>
    public sealed class EditorDialog
    {
        readonly Window window;

        public bool Deleted { get; private set; }
        public bool Skipped { get; private set; }
        public bool SavedScheduled { get; private set; }
        public DateTime SavedAt { get; private set; }

        public EditorDialog(
            Agenda agenda,
            Entry existing,
            DateTime basis,
            DateTime now,
            string defaultCategory,
            ResourceDictionary resources)
        {
            var page = Layouts.Load("Editor.xaml");
            if (resources != null) page.Resources.MergedDictionaries.Add(resources);
            window = new Window
            {
                Title = existing == null ? "新建日程" : "编辑日程",
                Content = page,
                Width = 440,
                SizeToContent = SizeToContent.Height,
                ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Language = XmlLanguage.GetLanguage("zh-CN")
            };
            ((TextBlock)page.FindName("FormHeading")).Text = window.Title;

            var name = (TextBox)page.FindName("TitleInput");
            var categoryBox = (ComboBox)page.FindName("CategoryInput");
            var schedule = (CheckBox)page.FindName("ScheduleInput");
            var fields = (Grid)page.FindName("ScheduleFields");
            var date = (DatePicker)page.FindName("DateInput");
            var time = (TextBox)page.FindName("TimeInput");
            var repeatFields = (Grid)page.FindName("RepeatFields");
            var repeat = (ComboBox)page.FindName("RepeatInput");
            var calendarBox = (ComboBox)page.FindName("CalendarInput");
            var intervalBox = (TextBox)page.FindName("IntervalInput");
            var teamFields = (Grid)page.FindName("TeamFields");
            var teamMode = (ComboBox)page.FindName("TeamModeInput");
            var teamMembers = (TextBox)page.FindName("TeamMembersInput");
            var occurrenceOnly = (CheckBox)page.FindName("OccurrenceOnlyInput");
            var remind = (CheckBox)page.FindName("RemindInput");
            var important = (CheckBox)page.FindName("ImportantInput");
            var colorTagBox = (ComboBox)page.FindName("ColorTagInput");
            var error = (TextBlock)page.FindName("ErrorText");
            var deleteButton = (Button)page.FindName("DeleteButton");
            var skipButton = (Button)page.FindName("SkipButton");

            PopulateCategories(categoryBox, agenda);

            Action syncEnabled = delegate
            {
                bool onlyOnce = occurrenceOnly.Visibility == Visibility.Visible && occurrenceOnly.IsChecked == true;
                bool scheduled = onlyOnce || schedule.IsChecked == true;
                name.IsEnabled = !onlyOnce;
                categoryBox.IsEnabled = !onlyOnce;
                schedule.IsEnabled = !onlyOnce;
                fields.IsEnabled = scheduled;
                remind.IsEnabled = scheduled && !onlyOnce;
                important.IsEnabled = !onlyOnce;
                colorTagBox.IsEnabled = !onlyOnce;
                repeatFields.IsEnabled = scheduled && !onlyOnce;
                int freq = repeat.SelectedIndex;
                bool canLunar = freq == (int)RecurrenceFrequency.Monthly || freq == (int)RecurrenceFrequency.Yearly;
                calendarBox.IsEnabled = scheduled && !onlyOnce && canLunar;
                if (!canLunar && calendarBox.SelectedIndex != 0) calendarBox.SelectedIndex = 0;
                intervalBox.IsEnabled = scheduled && !onlyOnce && freq > 0;
                teamFields.IsEnabled = !onlyOnce;
                teamMembers.IsEnabled = !onlyOnce && teamMode.SelectedIndex > 0;
            };

            schedule.IsChecked = existing == null || !existing.Unscheduled;
            repeat.SelectedIndex = existing != null && existing.IsRecurring ? (int)existing.Recurrence.Frequency : 0;
            calendarBox.SelectedIndex = existing != null && existing.IsRecurring && existing.Recurrence.IsLunar ? 1 : 0;
            intervalBox.Text = existing != null && existing.IsRecurring
                ? existing.Recurrence.NormalizedInterval.ToString(CultureInfo.InvariantCulture)
                : "1";
            teamMode.SelectedIndex = existing != null && existing.IsTeamAssigned ? (int)existing.Assignment.Mode : 0;
            teamMembers.Text = existing != null && existing.IsTeamAssigned
                ? String.Join("、", existing.Assignment.Members.Select(m => m.MemberId))
                : "";
            categoryBox.Text = existing != null
                ? existing.EffectiveCategory
                : (String.IsNullOrWhiteSpace(defaultCategory) ? Entry.DefaultCategory : defaultCategory);

            if (existing != null && existing.IsRecurring)
            {
                occurrenceOnly.Visibility = Visibility.Visible;
                skipButton.Visibility = Visibility.Visible;
            }
            if (existing != null) deleteButton.Visibility = Visibility.Visible;

            syncEnabled();
            schedule.Click += delegate { syncEnabled(); };
            repeat.SelectionChanged += delegate { syncEnabled(); };
            teamMode.SelectionChanged += delegate { syncEnabled(); };
            occurrenceOnly.Click += delegate { syncEnabled(); };

            var at = existing != null && !existing.Unscheduled
                ? existing.At
                : basis.Date.Add(now.AddMinutes(10).TimeOfDay);
            if ((existing == null || existing.Unscheduled) && at.Date == now.Date && at < now)
                at = at.AddDays(1);

            name.Text = existing != null ? existing.Title : "";
            date.SelectedDate = at.Date;
            time.Text = at.ToString("HH:mm");
            remind.IsChecked = existing == null || existing.Reminder;
            important.IsChecked = existing != null && existing.Important;
            string currentTag = existing != null ? AgendaValidator.NormalizeColorTag(existing.ColorTag) : "";
            colorTagBox.SelectedIndex = Math.Max(0, Array.IndexOf(Palette.ColorTagKeys, currentTag));

            deleteButton.Click += delegate
            {
                try
                {
                    agenda.Delete(existing.Id);
                    Deleted = true;
                    window.DialogResult = true;
                }
                catch (Exception ex) { error.Text = ex.Message; }
            };

            skipButton.Click += delegate
            {
                try
                {
                    agenda.SkipOccurrence(existing.Id, DateTime.Now);
                    Skipped = true;
                    window.DialogResult = true;
                }
                catch (Exception ex) { error.Text = ex.Message; }
            };

            ((Button)page.FindName("SaveButton")).Click += delegate
            {
                DateTime clock = at;
                bool onlyOnce = occurrenceOnly.Visibility == Visibility.Visible && occurrenceOnly.IsChecked == true;
                bool scheduled = onlyOnce || schedule.IsChecked == true;
                if (scheduled && (!DateTime.TryParseExact(time.Text.Trim(), new[] { "H:mm", "HH:mm" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out clock)
                    || !date.SelectedDate.HasValue))
                {
                    error.Text = "请选择日期，并按 09:30 的格式输入时间。";
                    return;
                }
                try
                {
                    DateTime saved = (date.SelectedDate ?? DateTime.Today).Date.Add(clock.TimeOfDay);
                    if (onlyOnce)
                    {
                        agenda.RescheduleOccurrence(existing.Id, saved);
                        SavedAt = saved;
                        SavedScheduled = true;
                        window.DialogResult = true;
                        return;
                    }

                    RecurrenceRule rule = null;
                    if (scheduled && repeat.SelectedIndex > 0)
                    {
                        int interval;
                        if (!Int32.TryParse(intervalBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out interval) || interval < 1 || interval > 366)
                        {
                            error.Text = "重复间隔请输入 1 至 366 之间的整数。";
                            return;
                        }
                        rule = new RecurrenceRule
                        {
                            Frequency = (RecurrenceFrequency)repeat.SelectedIndex,
                            Interval = interval,
                            Calendar = calendarBox.SelectedIndex == 1 ? "Lunar" : "Gregorian"
                        };
                    }

                    var mode = (TeamCompletionMode)teamMode.SelectedIndex;
                    var parsedMembers = TeamAssignment.ParseMemberList(teamMembers.Text);
                    var selectedColorItem = colorTagBox.SelectedItem as ComboBoxItem;
                    string chosenTag = selectedColorItem != null ? Convert.ToString(selectedColorItem.Tag) : "";
                    agenda.SaveWithAssignment(
                        existing == null ? null : existing.Id,
                        name.Text,
                        saved,
                        remind.IsChecked == true,
                        !scheduled,
                        rule,
                        categoryBox.Text,
                        mode,
                        parsedMembers,
                        important.IsChecked == true,
                        chosenTag);

                    SavedAt = saved;
                    SavedScheduled = scheduled;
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

        static void PopulateCategories(ComboBox categoryBox, Agenda agenda)
        {
            var known = categoryBox.Items.OfType<ComboBoxItem>().Select(i => Convert.ToString(i.Content)).ToList();
            foreach (var cat in agenda.Categories)
            {
                if (!known.Contains(cat))
                {
                    categoryBox.Items.Add(new ComboBoxItem { Content = cat });
                    known.Add(cat);
                }
            }
        }
    }
}
