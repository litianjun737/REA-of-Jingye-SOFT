using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Shixu
{
    public class Planner : Window
    {
        readonly Agenda agenda;
        public readonly Grid Page;
        DateTime day = DateTime.Today;
        string view = "day";
        string selectedCategory = "";
        string searchQuery = "";
        bool updatingFilter;
        static readonly CultureInfo Zh = CultureInfo.GetCultureInfo("zh-CN");
        static readonly List<Window> ActiveToasts = new List<Window>();
        readonly DispatcherTimer timer = new DispatcherTimer();
        DeskList desk;
        DateTime lastDay = DateTime.Today;
        public static Grid Layout(string name)
        {
            using (var stream = typeof(Planner).Assembly.GetManifestResourceStream(name))
                return (Grid)XamlReader.Load(stream);
        }
        T Find<T>(string name) where T : FrameworkElement { return (T)Page.FindName(name); }
        static Brush Color(string value) { return (Brush)new BrushConverter().ConvertFromString(value); }
        static TextBlock Text(string content, double size, string color)
        {
            return new TextBlock { Text = content, FontSize = size, Foreground = Color(color), VerticalAlignment = VerticalAlignment.Center };
        }
        public Planner(Agenda agenda)
        {
            this.agenda = agenda;
            Title = "时序 · 本地日程簿";
            Width = 960; Height = 665; MinWidth = 770; MinHeight = 510;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Language = XmlLanguage.GetLanguage("zh-CN");
            Page = Layout("Main.xaml"); Content = Page;
            Find<Button>("DayView").Click += delegate { Pick("day", day); };
            Find<Button>("PendingView").Click += delegate { Pick("pending", day); };
            Find<Button>("DoneView").Click += delegate { Pick("done", day); };
            Find<Button>("Prev").Click += delegate { MoveWeek(-7); };
            Find<Button>("Next").Click += delegate { MoveWeek(7); };
            Find<Button>("Today").Click += delegate { Pick("day", DateTime.Today); };
            Find<Button>("Add").Click += delegate { Edit(null); };
            Find<Button>("EmptyAdd").Click += delegate { Edit(null); };
            Find<ComboBox>("CategoryFilter").SelectionChanged += delegate
            {
                if (updatingFilter) return;
                var filter = Find<ComboBox>("CategoryFilter");
                selectedCategory = filter.SelectedIndex <= 0 ? "" : Convert.ToString(filter.SelectedItem);
                Paint(false);
            };
            Find<TextBox>("SearchInput").TextChanged += delegate
            {
                searchQuery = Find<TextBox>("SearchInput").Text ?? "";
                Paint(false);
            };
            Find<Button>("Float").Click += delegate
            {
                if (desk == null)
                {
                    desk = new DeskList(agenda, delegate { Paint(false); });
                    desk.Closed += delegate { desk = null; };
                    desk.Show();
                }
                else desk.Activate();
            };
            Find<Button>("Capture").Click += delegate
            {
                var capture = new CaptureDialog(agenda) { Owner = this };
                if (capture.ShowDialog() == true) Pick("pending", day);
            };
            Find<Button>("Export").Click += delegate { ExportBackup(); };
            Find<Button>("Dismiss").Click += delegate { Find<Border>("Notice").Visibility = Visibility.Collapsed; };
            timer.Interval = TimeSpan.FromSeconds(1);
            timer.Tick += delegate { CheckDue(); };
            Loaded += delegate { CheckDue(); timer.Start(); };
            Closed += delegate { timer.Stop(); if (desk != null) desk.Close(); };
            Paint();
        }
        void MoveWeek(int days)
        {
            if ((day - DateTime.MinValue).TotalDays < 14 && days < 0) return;
            if ((DateTime.MaxValue - day).TotalDays < 14 && days > 0) return;
            Pick("day", day.AddDays(days));
        }
        void Pick(string nextView, DateTime nextDay) { view = nextView; day = nextDay.Date; Paint(); }
        void SyncCategoryFilter()
        {
            var filter = Find<ComboBox>("CategoryFilter");
            var categories = agenda.Categories.ToList();
            updatingFilter = true;
            try
            {
                filter.Items.Clear();
                filter.Items.Add("全部分类");
                foreach (var c in categories) filter.Items.Add(c);
                if (String.IsNullOrEmpty(selectedCategory) || !categories.Contains(selectedCategory))
                {
                    selectedCategory = "";
                    filter.SelectedIndex = 0;
                }
                else
                {
                    filter.SelectedItem = selectedCategory;
                }
            }
            finally { updatingFilter = false; }
        }
        void Paint() { Paint(true); }
        void Paint(bool syncDesk)
        {
            SyncCategoryFilter();
            bool daily = view == "day";
            Find<TextBlock>("Heading").Text = daily ? day.ToString("M月d日 dddd", Zh) : view == "pending" ? "全部待办" : "已完成";
            Find<TextBlock>("MonthLabel").Text = daily ? day.ToString("yyyy 年 MM 月", Zh) : "我的日程簿";
            Find<StackPanel>("WeekPanel").Visibility = daily ? Visibility.Visible : Visibility.Collapsed;
            Find<Button>("DayView").Background = Color(daily ? "#29485E" : "Transparent");
            Find<Button>("PendingView").Background = Color(view == "pending" ? "#29485E" : "Transparent");
            Find<Button>("DoneView").Background = Color(view == "done" ? "#29485E" : "Transparent");
            string activeCat = String.IsNullOrEmpty(selectedCategory) ? null : selectedCategory;
            string query = searchQuery.Trim();
            var all = agenda.Search(query, activeCat).ToList();
            var history = agenda.Completions.Where(c =>
                (activeCat == null || String.Equals(c.Category, activeCat, StringComparison.Ordinal)) &&
                (query.Length == 0
                    || c.Title.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0
                    || (c.Category != null && c.Category.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)))
                .ToList();
            if (daily)
            {
                var start = day.AddDays(-(((int)day.DayOfWeek + 6) % 7));
                var week = Find<UniformGrid>("Week"); week.Children.Clear();
                DateTime end = start > DateTime.MaxValue.AddDays(-6) ? DateTime.MaxValue.Date : start.AddDays(6);
                Find<TextBlock>("RangeLabel").Text = start.ToString("M.d") + "  —  " + end.ToString("M.d");
                for (var i = 0; i < 7 && i <= (end - start).Days; i++)
                {
                    var date = start.AddDays(i);
                    bool active = date == day;
                    bool hasItems = all.Any(e => !e.Unscheduled && e.At.Date == date)
                        || history.Any(c => c.ScheduledAt.Date == date);
                    var stack = new StackPanel();
                    var weekday = Text(date == DateTime.Today ? "今天" : date.ToString("ddd", Zh), 12, active ? "#DAF5FB" : "#50677B");
                    var num = Text(date.Day.ToString("00"), 22, active ? "White" : "#263B50");
                    weekday.HorizontalAlignment = num.HorizontalAlignment = HorizontalAlignment.Center;
                    stack.Children.Add(weekday); stack.Children.Add(num);
                    stack.Children.Add(new Border
                    {
                        Height = 3,
                        Width = 12,
                        CornerRadius = new CornerRadius(2),
                        Margin = new Thickness(0, 3, 0, 0),
                        Background = Color(hasItems ? (active ? "#79E5F0" : "#3089A2") : "Transparent")
                    });
                    var choose = new Button { Content = stack, Background = Color(active ? "#0B607E" : "#E8EFF4"), Padding = new Thickness(3, 7, 3, 5), Margin = new Thickness(0, 0, 4, 0) };
                    AutomationProperties.SetName(choose, date.ToString("D", Zh));
                    choose.Click += delegate { Pick("day", date); };
                    week.Children.Add(choose);
                }
            }
            var shown = all.Where(e => daily ? !e.Unscheduled && e.At.Date == day : e.Completed == (view == "done"))
                .OrderBy(e => e.Unscheduled).ThenBy(e => e.At).ThenBy(e => e.Title).ToList();
            var shownHistory = daily
                ? history.Where(c => c.ScheduledAt.Date == day).OrderBy(c => c.ScheduledAt).ThenByDescending(c => c.CompletedAt).ToList()
                : view == "done"
                    ? history.OrderByDescending(c => c.CompletedAt).ThenByDescending(c => c.ScheduledAt).ToList()
                    : new List<CompletionRecord>();
            int totalCount = shown.Count + shownHistory.Count;
            int doneCount = shown.Count(e => e.Completed) + shownHistory.Count;
            Find<TextBlock>("ListTitle").Text = daily ? "当日安排" : view == "pending" ? "待办日程" : "完成记录";
            Find<TextBlock>("Count").Text = daily
                ? String.Format("{0} 项  ·  已完成 {1} 项", totalCount, doneCount)
                : totalCount + " 项";
            var rows = Find<StackPanel>("Rows"); rows.Children.Clear();
            foreach (var e in shown) rows.Children.Add(Row(e, daily));
            foreach (var record in shownHistory) rows.Children.Add(HistoryRow(record, daily));
            Find<StackPanel>("Empty").Visibility = totalCount == 0 ? Visibility.Visible : Visibility.Collapsed;
            Find<TextBlock>("EmptyText").Text = query.Length > 0 || activeCat != null
                ? "当前筛选条件下没有日程"
                : daily ? "这一天还没有安排" : view == "done" ? "还没有完成记录" : "没有待办日程";
            Find<Button>("EmptyAdd").Visibility = view == "done" ? Visibility.Collapsed : Visibility.Visible;
            if (syncDesk && desk != null) desk.Refresh();
        }
        static string FormatStatus(Entry e)
        {
            var parts = new List<string>();
            if (e.EffectiveCategory != Entry.DefaultCategory) parts.Add(e.EffectiveCategory);
            if (e.IsRecurring)
            {
                string desc = e.Recurrence.Describe();
                if (e.Recurrence.IsLunar)
                {
                    string lunar = RecurrenceCalculator.FormatLunarDate(e.At);
                    if (!String.IsNullOrEmpty(lunar)) desc += " (" + lunar + ")";
                }
                parts.Add(desc);
            }
            if (e.HasOccurrenceOverride) parts.Add("本次已改期");
            if (e.IsTeamAssigned) parts.Add(e.Assignment.Describe());
            parts.Add(e.Completed ? "已完成" : !e.Reminder ? "无提醒" : e.Notified ? "已提醒" : "到点提醒");
            return String.Join("  ·  ", parts);
        }
        FrameworkElement Row(Entry e, bool daily)
        {
            var outer = new StackPanel();
            var grid = new Grid { Margin = new Thickness(0, 5, 0, e.IsTeamAssigned ? 2 : 5) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(daily ? 70 : 105) });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            var check = new CheckBox { IsChecked = e.Completed, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(5, 0, 14, 0), Tag = e.Id };
            string actionLabel = e.Completed ? "恢复待办 " : e.IsRecurring ? "完成本期 " : "标记完成 ";
            AutomationProperties.SetName(check, actionLabel + e.Title);
            check.ToolTip = e.Completed ? "恢复待办" : e.IsRecurring ? "完成本期并推进到下期" : "标记完成";
            check.Click += delegate
            {
                try { agenda.Complete(e.Id, check.IsChecked == true, DateTime.Now); }
                catch (Exception ex) { Warn(ex.Message); }
                Paint();
            };
            grid.Children.Add(check);
            var stamp = Text(e.Unscheduled ? "未排期" : e.At.ToString(daily ? "HH:mm" : "MM/dd HH:mm"), daily ? 18 : 14, "#375971");
            stamp.FontFamily = new FontFamily("Consolas, Microsoft YaHei UI");
            Grid.SetColumn(stamp, 1); grid.Children.Add(stamp);
            var details = new StackPanel();
            var title = Text(e.Title, 16, e.Completed ? "#54697B" : "#172D40");
            if (e.Completed) title.TextDecorations = TextDecorations.Strikethrough;
            title.TextTrimming = TextTrimming.CharacterEllipsis; details.Children.Add(title);
            details.Children.Add(Text(FormatStatus(e), 12, "#526D80"));
            var edit = new Button { Content = details, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(8, 5, 8, 5), ToolTip = "编辑日程" };
            edit.Click += delegate { Edit(e); }; AutomationProperties.SetName(edit, "编辑 " + e.Title);
            Grid.SetColumn(edit, 2); grid.Children.Add(edit);
            outer.Children.Add(grid);
            if (e.IsTeamAssigned)
            {
                var pills = new WrapPanel { Margin = new Thickness(daily ? 105 : 140, 0, 8, 7) };
                foreach (var member in e.Assignment.Members)
                {
                    var currentMember = member;
                    var pill = new Button
                    {
                        Content = (currentMember.Completed ? "✓ " : "○ ") + currentMember.MemberId,
                        FontSize = 12,
                        Padding = new Thickness(8, 2, 8, 2),
                        Margin = new Thickness(0, 0, 6, 4),
                        Background = Color(currentMember.Completed ? "#D8F1F5" : "#EEF3F7"),
                        Foreground = Color(currentMember.Completed ? "#0B607E" : "#3E5669"),
                        ToolTip = currentMember.Completed ? "点击取消该成员完成" : "点击标记该成员完成"
                    };
                    AutomationProperties.SetName(pill, "成员状态 " + currentMember.MemberId);
                    pill.Click += delegate
                    {
                        try { agenda.CompleteMember(e.Id, currentMember.MemberId, !currentMember.Completed, DateTime.Now); }
                        catch (Exception ex) { Warn(ex.Message); }
                        Paint();
                    };
                    pills.Children.Add(pill);
                }
                outer.Children.Add(pills);
            }
            return new Border { Child = outer, BorderBrush = Color("#DFE7EE"), BorderThickness = new Thickness(0, 0, 0, 1) };
        }
        FrameworkElement HistoryRow(CompletionRecord record, bool daily)
        {
            var grid = new Grid { Margin = new Thickness(0, 5, 0, 5) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(daily ? 70 : 105) });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            var check = new CheckBox { IsChecked = true, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(5, 0, 14, 0), Tag = record.Id };
            AutomationProperties.SetName(check, "撤回完成 " + record.Title);
            check.ToolTip = "撤回本期完成记录";
            check.Click += delegate
            {
                try { agenda.UndoCompletion(record.Id); }
                catch (Exception ex) { Warn(ex.Message); }
                Paint();
            };
            grid.Children.Add(check);
            var stamp = Text(record.ScheduledAt.ToString(daily ? "HH:mm" : "MM/dd HH:mm"), daily ? 18 : 14, "#54697B");
            stamp.FontFamily = new FontFamily("Consolas, Microsoft YaHei UI");
            Grid.SetColumn(stamp, 1); grid.Children.Add(stamp);
            var details = new StackPanel { Margin = new Thickness(8, 5, 8, 5) };
            var title = Text(record.Title, 16, "#54697B");
            title.TextDecorations = TextDecorations.Strikethrough;
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            details.Children.Add(title);
            string meta = "周期已完成  ·  完成于 " + record.CompletedAt.ToString("MM/dd HH:mm");
            if (!String.IsNullOrWhiteSpace(record.CompletedBy)) meta += "  ·  " + record.CompletedBy;
            if (!String.IsNullOrWhiteSpace(record.Category) && record.Category != Entry.DefaultCategory)
                meta = record.Category + "  ·  " + meta;
            details.Children.Add(Text(meta, 12, "#526D80"));
            Grid.SetColumn(details, 2); grid.Children.Add(details);
            return new Border { Child = grid, BorderBrush = Color("#DFE7EE"), BorderThickness = new Thickness(0, 0, 0, 1) };
        }
        void ExportBackup()
        {
            var dlg = new SaveFileDialog
            {
                Title = "导出时序日程簿",
                FileName = "shixu-backup-" + DateTime.Now.ToString("yyyyMMdd"),
                Filter = "Markdown 清单 (*.md)|*.md|JSON 数据 (*.json)|*.json|XML 完整备份 (*.xml)|*.xml"
            };
            if (dlg.ShowDialog(this) != true) return;
            try
            {
                var snapshot = agenda.ExportSnapshot();
                string ext = (Path.GetExtension(dlg.FileName) ?? "").ToLowerInvariant();
                if (ext == ".xml")
                    new XmlAgendaStore(dlg.FileName).Save(snapshot);
                else if (ext == ".json")
                    File.WriteAllText(dlg.FileName, AgendaTransfer.ExportJson(snapshot), new UTF8Encoding(false));
                else
                    File.WriteAllText(dlg.FileName, AgendaTransfer.ExportMarkdown(snapshot), new UTF8Encoding(false));
                Warn("已导出至 " + dlg.FileName);
            }
            catch (Exception ex) { Warn("导出失败：" + ex.Message); }
        }
        void Warn(string message)
        {
            Find<TextBlock>("NoticeText").Text = message;
            Find<Border>("Notice").Visibility = Visibility.Visible;
        }
        void CheckDue()
        {
            if (lastDay != DateTime.Today)
            {
                if (day == lastDay) day = DateTime.Today;
                lastDay = DateTime.Today; Paint();
            }
            string shown = null;
            bool hadPendingSave = agenda.HasPendingSave;
            try
            {
                agenda.DeliverDue(DateTime.Now, due =>
                {
                    string message = "日程提醒  ·  " + String.Join("、", due.Select(e => e.Title));
                    Toast(message);
                    shown = message;
                });
                if (shown != null)
                {
                    Warn(shown);
                    Paint();
                    System.Media.SystemSounds.Asterisk.Play();
                }
                else if (hadPendingSave)
                {
                    Find<Border>("Notice").Visibility = Visibility.Collapsed;
                    Paint();
                }
            }
            catch (Exception ex)
            {
                if (shown != null)
                {
                    Paint();
                    System.Media.SystemSounds.Asterisk.Play();
                }
                string details = "提醒处理失败：" + ex.Message;
                Warn(shown == null ? details : shown + "  ·  " + details);
            }
        }
        static void Toast(string message)
        {
            var work = SystemParameters.WorkArea;
            var text = Text(message, 16, "#F2FAFF"); text.TextWrapping = TextWrapping.Wrap; text.TextTrimming = TextTrimming.CharacterEllipsis;
            double top = Math.Max(work.Top + 16, work.Bottom - 98 - ActiveToasts.Count * 92);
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
                Background = Color("#15384D"),
                Content = new Border { Padding = new Thickness(18, 12, 18, 12), Child = text }
            };
            ActiveToasts.Add(toast);
            var expiry = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
            expiry.Tick += delegate { expiry.Stop(); toast.Close(); };
            toast.Closed += delegate { expiry.Stop(); ActiveToasts.Remove(toast); };
            toast.Show(); expiry.Start();
        }
        void Edit(Entry existing)
        {
            var editor = Layout("Editor.xaml");
            editor.Resources.MergedDictionaries.Add(Page.Resources);
            var dlg = new Window
            {
                Title = existing == null ? "新建日程" : "编辑日程",
                Owner = this,
                Content = editor,
                Width = 420,
                SizeToContent = SizeToContent.Height,
                ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Language = Language
            };
            ((TextBlock)editor.FindName("FormHeading")).Text = dlg.Title;
            var name = (TextBox)editor.FindName("TitleInput");
            var categoryBox = (ComboBox)editor.FindName("CategoryInput");
            var date = (DatePicker)editor.FindName("DateInput");
            var time = (TextBox)editor.FindName("TimeInput");
            var remind = (CheckBox)editor.FindName("RemindInput");
            var error = (TextBlock)editor.FindName("ErrorText");
            var schedule = (CheckBox)editor.FindName("ScheduleInput");
            var fields = (Grid)editor.FindName("ScheduleFields");
            var repeatFields = (Grid)editor.FindName("RepeatFields");
            var repeat = (ComboBox)editor.FindName("RepeatInput");
            var calendarBox = (ComboBox)editor.FindName("CalendarInput");
            var intervalBox = (TextBox)editor.FindName("IntervalInput");
            var teamFields = (Grid)editor.FindName("TeamFields");
            var teamMode = (ComboBox)editor.FindName("TeamModeInput");
            var teamMembers = (TextBox)editor.FindName("TeamMembersInput");
            var occurrenceOnly = (CheckBox)editor.FindName("OccurrenceOnlyInput");
            var deleteButton = (Button)editor.FindName("DeleteButton");

            Action syncEnabled = delegate
            {
                bool onlyOnce = occurrenceOnly.Visibility == Visibility.Visible && occurrenceOnly.IsChecked == true;
                bool scheduled = onlyOnce || schedule.IsChecked == true;
                name.IsEnabled = categoryBox.IsEnabled = schedule.IsEnabled = !onlyOnce;
                fields.IsEnabled = scheduled;
                remind.IsEnabled = !onlyOnce && scheduled;
                repeatFields.IsEnabled = !onlyOnce && scheduled;
                teamFields.IsEnabled = !onlyOnce;
                teamMembers.IsEnabled = !onlyOnce && teamMode.SelectedIndex > 0;
                bool isMonthlyOrYearly = repeat.SelectedIndex == (int)RecurrenceFrequency.Monthly
                    || repeat.SelectedIndex == (int)RecurrenceFrequency.Yearly;
                calendarBox.IsEnabled = !onlyOnce && scheduled && isMonthlyOrYearly;
                if (!isMonthlyOrYearly) calendarBox.SelectedIndex = 0;
                intervalBox.IsEnabled = !onlyOnce && scheduled && repeat.SelectedIndex > 0;
            };

            schedule.IsChecked = existing == null || !existing.Unscheduled;
            repeat.SelectedIndex = existing != null && existing.IsRecurring ? (int)existing.Recurrence.Frequency : 0;
            calendarBox.SelectedIndex = existing != null && existing.IsRecurring && existing.Recurrence.IsLunar ? 1 : 0;
            intervalBox.Text = existing != null && existing.IsRecurring ? existing.Recurrence.NormalizedInterval.ToString(CultureInfo.InvariantCulture) : "1";
            teamMode.SelectedIndex = existing != null && existing.IsTeamAssigned ? (int)existing.Assignment.Mode : 0;
            teamMembers.Text = existing != null && existing.IsTeamAssigned
                ? String.Join("、", existing.Assignment.Members.Select(m => m.MemberId))
                : "";
            categoryBox.Text = existing != null ? existing.EffectiveCategory : (String.IsNullOrEmpty(selectedCategory) ? Entry.DefaultCategory : selectedCategory);
            if (existing != null && existing.IsRecurring) occurrenceOnly.Visibility = Visibility.Visible;
            if (existing != null) deleteButton.Visibility = Visibility.Visible;
            syncEnabled();
            schedule.Click += delegate { syncEnabled(); };
            repeat.SelectionChanged += delegate { syncEnabled(); };
            teamMode.SelectionChanged += delegate { syncEnabled(); };
            occurrenceOnly.Click += delegate { syncEnabled(); };

            var at = existing != null && !existing.Unscheduled ? existing.At : (view == "day" ? day : DateTime.Today).Add(DateTime.Now.AddMinutes(10).TimeOfDay);
            if ((existing == null || existing.Unscheduled) && at.Date == DateTime.Today && at < DateTime.Now) at = at.AddDays(1);
            name.Text = existing != null ? existing.Title : ""; date.SelectedDate = at.Date; time.Text = at.ToString("HH:mm");
            remind.IsChecked = existing == null || existing.Reminder;
            DateTime saved = at;
            bool deleted = false;

            deleteButton.Click += delegate
            {
                try
                {
                    agenda.Delete(existing.Id);
                    deleted = true;
                    dlg.DialogResult = true;
                }
                catch (Exception ex) { error.Text = ex.Message; }
            };

            ((Button)editor.FindName("SaveButton")).Click += delegate
            {
                DateTime clock = at;
                bool onlyOnce = occurrenceOnly.Visibility == Visibility.Visible && occurrenceOnly.IsChecked == true;
                bool scheduled = onlyOnce || schedule.IsChecked == true;
                if (scheduled && (!DateTime.TryParseExact(time.Text.Trim(), new[] { "H:mm", "HH:mm" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out clock) || !date.SelectedDate.HasValue))
                { error.Text = "请选择日期，并按 09:30 的格式输入时间。"; return; }
                try
                {
                    saved = (date.SelectedDate ?? DateTime.Today).Date.Add(clock.TimeOfDay);
                    if (onlyOnce)
                    {
                        agenda.RescheduleOccurrence(existing.Id, saved);
                        dlg.DialogResult = true;
                        return;
                    }
                    RecurrenceRule rule = null;
                    if (scheduled && repeat.SelectedIndex > 0)
                    {
                        int interval;
                        if (!Int32.TryParse(intervalBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out interval) || interval < 1 || interval > 366)
                        { error.Text = "重复间隔请输入 1 至 366 之间的整数。"; return; }
                        rule = new RecurrenceRule
                        {
                            Frequency = (RecurrenceFrequency)repeat.SelectedIndex,
                            Interval = interval,
                            Calendar = calendarBox.SelectedIndex == 1 ? "Lunar" : "Gregorian"
                        };
                    }
                    var mode = (TeamCompletionMode)teamMode.SelectedIndex;
                    var parsedMembers = TeamAssignment.ParseMemberList(teamMembers.Text);
                    if (mode != TeamCompletionMode.Single)
                        TeamAssignment.Normalize(mode, parsedMembers, existing == null ? null : existing.Assignment);
                    string savedId = agenda.Save(existing == null ? null : existing.Id, name.Text, saved, remind.IsChecked == true, !scheduled, rule, categoryBox.Text);
                    if (mode != TeamCompletionMode.Single || (existing != null && existing.IsTeamAssigned))
                        agenda.SetAssignment(savedId, mode, parsedMembers);
                    dlg.DialogResult = true;
                }
                catch (Exception ex) { error.Text = ex.Message; }
            };
            dlg.Loaded += delegate { name.Focus(); };
            if (dlg.ShowDialog() == true)
            {
                if (deleted) Paint();
                else Pick((occurrenceOnly.IsChecked == true || schedule.IsChecked == true) ? "day" : existing != null && existing.Completed ? "done" : "pending", saved);
            }
        }
    }
}
