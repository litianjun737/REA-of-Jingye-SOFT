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
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Shixu
{
    /// <summary>
    /// 主窗口：负责视图切换、分类与搜索筛选、周导航、团队成员胶囊与到点轮询。
    /// 编辑交由 EditorDialog，提示交由 Toast，文案与色板集中于 Labels/Palette。
    /// </summary>
    public class Planner : Window
    {
        static readonly CultureInfo Zh = CultureInfo.GetCultureInfo("zh-CN");

        readonly Agenda agenda;
        readonly IReminderPolicyStore policyStore;
        readonly IDisplayPreferenceStore displayStore;
        readonly GlobalHotkeys hotkeys;
        readonly DesktopEmbed desktopEmbed;
        readonly DispatcherTimer timer = new DispatcherTimer();
        public readonly Grid Page;
        ReminderPolicy policy;
        DisplayPreference displayPref;
        DateTime day = DateTime.Today;
        string view = "day";
        string selectedCategory = "";
        string searchQuery = "";
        bool updatingFilter;
        DeskList desk;
        MonthCalendarWidget monthWidget;
        WeekBarWidget weekWidget;
        TrayHost tray;
        bool exitingApp;
        DateTime lastDay = DateTime.Today;
        DateTime? quickManualAt;
        bool quickTimeDismissed;
        string quickLastMatchedPhrase = "";
        bool quickImportant;
        string quickColorTag = "";

        T Find<T>(string name) where T : FrameworkElement { return (T)Page.FindName(name); }

        static TextBlock Text(string content, double size, Brush color)
        {
            return new TextBlock { Text = content, FontSize = size, Foreground = color, VerticalAlignment = VerticalAlignment.Center };
        }

        public Planner(Agenda agenda, IReminderPolicyStore policyStore = null, IDisplayPreferenceStore displayStore = null)
        {
            this.agenda = agenda;
            this.policyStore = policyStore ?? new InMemoryReminderPolicyStore();
            this.displayStore = displayStore ?? new InMemoryDisplayPreferenceStore();
            this.policy = this.policyStore.Load();
            this.displayPref = this.displayStore.Load();
            this.agenda.RecordEditsInTimeline = this.displayPref.RecordEditsInTimeline;
            this.hotkeys = new GlobalHotkeys(this, ToggleMainWindow, FocusQuickCapture);
            this.desktopEmbed = new DesktopEmbed(this);
            Title = "时序 · 本地日程簿";
            Width = 1000; Height = 720; MinWidth = 800; MinHeight = 560;
            Topmost = !displayPref.EmbedOnDesktop && displayPref.MainTopmost;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Language = XmlLanguage.GetLanguage("zh-CN");
            Page = Layouts.Load("Main.xaml");
            Content = Page;

            Find<Button>("DayView").Click += delegate { Pick("day", day); };
            Find<Button>("PendingView").Click += delegate { Pick("pending", day); };
            Find<Button>("DoneView").Click += delegate { Pick("done", day); };
            Find<Button>("TimelineView").Click += delegate { Pick("timeline", day); };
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
            Find<Button>("Float").Click += delegate { OpenDeskWidget(); };
            Find<Button>("MonthWidget").Click += delegate { OpenMonthWidget(); };
            Find<Button>("WeekWidget").Click += delegate { OpenWeekWidget(); };
            Find<Button>("EmbedToggleButton").Click += delegate { ToggleEmbedDesktop(); };
            Find<Button>("Capture").Click += delegate
            {
                var capture = new CaptureDialog(agenda, selectedCategory) { Owner = this };
                if (capture.ShowDialog() == true) Pick("pending", day);
            };
            Find<Button>("Export").Click += delegate { ExportBackup(); };
            Find<Button>("ReminderSettings").Click += delegate { OpenReminderSettings(); };
            Find<Button>("DisplaySettings").Click += delegate { OpenDisplaySettings(); };
            Find<Button>("Dismiss").Click += delegate { Find<Border>("Notice").Visibility = Visibility.Collapsed; };

            WireQuickCapture();
            WireTimelineControls();
            PreviewKeyDown += OnWindowShortcut;
            SyncEmbedButton();

            timer.Interval = TimeSpan.FromSeconds(1);
            timer.Tick += delegate { CheckDue(false); };
            Loaded += delegate
            {
                ApplyGlobalHotkeys();
                desktopEmbed.Apply(displayPref.EmbedOnDesktop, displayPref.LockMainWindow);
                EnsureTrayHost();
                CheckDue(true);
                timer.Start();
            };
            Closing += delegate(object sender, System.ComponentModel.CancelEventArgs e)
            {
                if (tray != null && !exitingApp && displayPref.MinimizeToTrayOnClose)
                {
                    e.Cancel = true;
                    Hide();
                }
            };
            Closed += delegate
            {
                timer.Stop();
                hotkeys.Dispose();
                desktopEmbed.Dispose();
                if (tray != null) { tray.Dispose(); tray = null; }
                if (desk != null) desk.Close();
                if (monthWidget != null) monthWidget.Close();
                if (weekWidget != null) weekWidget.Close();
            };
            Paint();
        }

        void MoveWeek(int days)
        {
            if ((day - DateTime.MinValue).TotalDays < 14 && days < 0) return;
            if ((DateTime.MaxValue - day).TotalDays < 14 && days > 0) return;
            Pick("day", day.AddDays(days));
        }

        void Pick(string nextView, DateTime nextDay)
        {
            view = nextView;
            day = nextDay.Date;
            Paint();
        }

        void SyncCategoryFilter()
        {
            var filter = Find<ComboBox>("CategoryFilter");
            var categories = agenda.Categories.ToList();
            updatingFilter = true;
            try
            {
                filter.Items.Clear();
                filter.Items.Add("全部分类");
                foreach (var cat in categories) filter.Items.Add(cat);
                int idx = String.IsNullOrEmpty(selectedCategory) ? 0 : categories.IndexOf(selectedCategory) + 1;
                if (idx < 0) { selectedCategory = ""; idx = 0; }
                filter.SelectedIndex = idx;
            }
            finally { updatingFilter = false; }
        }

        bool MatchesCategory(string category)
        {
            if (String.IsNullOrEmpty(selectedCategory)) return true;
            string effective = String.IsNullOrWhiteSpace(category) ? Entry.DefaultCategory : category.Trim();
            return String.Equals(effective, selectedCategory, StringComparison.Ordinal);
        }

        bool MatchesQuery(string title, string category, TeamAssignment assignment)
        {
            string q = searchQuery.Trim();
            if (q.Length == 0) return true;
            if (title != null && title.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (category != null && category.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (assignment != null && assignment.IsActive && assignment.Members.Any(m => m.MemberId.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0))
                return true;
            return false;
        }

        void Paint(bool syncDesk = true)
        {
            SyncCategoryFilter();
            bool daily = view == "day";
            bool timelineMode = view == "timeline";
            Find<TextBlock>("Heading").Text = daily ? day.ToString("M月d日 dddd", Zh)
                : view == "pending" ? "全部待办"
                : timelineMode ? "事件时间轴" : "已完成";
            Find<TextBlock>("MonthLabel").Text = daily ? day.ToString("yyyy 年 MM 月", Zh)
                : timelineMode ? "本地操作审计 · 不影响周期撤回" : "我的日程簿";
            Find<StackPanel>("WeekPanel").Visibility = daily ? Visibility.Visible : Visibility.Collapsed;
            Find<Border>("QuickBar").Visibility = (view == "done" || timelineMode) ? Visibility.Collapsed : Visibility.Visible;
            Find<Border>("TimelineFilterBar").Visibility = timelineMode ? Visibility.Visible : Visibility.Collapsed;
            StyleNavButton("DayView", daily);
            StyleNavButton("PendingView", view == "pending");
            StyleNavButton("DoneView", view == "done");
            StyleNavButton("TimelineView", timelineMode);

            if (timelineMode)
            {
                PaintTimeline();
                if (syncDesk) RefreshWidgets();
                return;
            }

            var all = agenda.Items.ToList();
            var allCompletions = agenda.Completions.ToList();
            if (daily) PaintWeek(all, allCompletions);

            var filteredEntries = all.Where(e => MatchesCategory(e.EffectiveCategory) && MatchesQuery(e.Title, e.EffectiveCategory, e.Assignment)).ToList();
            bool hideDoneInDay = daily && displayPref.CompletedEffect == CompletedDisplayMode.Hide;
            bool sinkDoneInDay = daily && displayPref.CompletedEffect == CompletedDisplayMode.SinkBottom;
            var matchedEntries = filteredEntries
                .Where(e => daily ? (!e.Unscheduled && e.At.Date == day && (!hideDoneInDay || !e.Completed)) : e.Completed == (view == "done"));
            var shownEntries = (sinkDoneInDay
                ? matchedEntries.OrderBy(e => e.Completed).ThenBy(e => e.Unscheduled).ThenBy(e => e.At).ThenBy(e => e.Title)
                : matchedEntries.OrderBy(e => e.Unscheduled).ThenBy(e => e.At).ThenBy(e => e.Title)).ToList();
            var shownHistory = (view == "pending" || hideDoneInDay)
                ? new List<CompletionRecord>()
                : allCompletions
                    .Where(c => MatchesCategory(c.Category) && MatchesQuery(c.Title, c.Category, null)
                        && (!daily || c.ScheduledAt.Date == day))
                    .OrderByDescending(c => c.CompletedAt).ThenByDescending(c => c.ScheduledAt).ToList();

            int totalCount = shownEntries.Count + shownHistory.Count;
            int doneCount = shownEntries.Count(e => e.Completed) + shownHistory.Count;

            Find<TextBlock>("ListTitle").Text = daily ? "当日安排" : view == "pending" ? "待办日程" : "完成记录";
            Find<TextBlock>("Count").Text = daily
                ? String.Format("{0} 项  ·  已完成 {1} 项", totalCount, doneCount)
                : totalCount + " 项";

            var rows = Find<StackPanel>("Rows");
            rows.Children.Clear();
            foreach (var e in shownEntries) rows.Children.Add(Row(e, daily));
            foreach (var h in shownHistory) rows.Children.Add(HistoryRow(h, daily));

            Find<StackPanel>("Empty").Visibility = totalCount == 0 ? Visibility.Visible : Visibility.Collapsed;
            bool filtering = !String.IsNullOrEmpty(selectedCategory) || !String.IsNullOrWhiteSpace(searchQuery);
            Find<TextBlock>("EmptyText").Text = filtering
                ? "当前筛选条件下没有日程"
                : daily ? "这一天还没有安排" : view == "done" ? "还没有完成记录" : "没有待办日程";
            Find<Button>("EmptyAdd").Visibility = view == "done" ? Visibility.Collapsed : Visibility.Visible;
            if (syncDesk) RefreshWidgets();
        }

        void PaintWeek(List<Entry> all, List<CompletionRecord> allCompletions)
        {
            var start = displayPref.WeekStartOf(day);
            var week = Find<UniformGrid>("Week");
            week.Children.Clear();
            DateTime end = start > DateTime.MaxValue.AddDays(-6) ? DateTime.MaxValue.Date : start.AddDays(6);
            Find<TextBlock>("RangeLabel").Text = start.ToString("M.d") + "  —  " + end.ToString("M.d");

            for (var i = 0; i < 7 && i <= (end - start).Days; i++)
            {
                var date = start.AddDays(i);
                bool active = date == day;
                bool hasItems = all.Any(e => !e.Unscheduled && e.At.Date == date && MatchesCategory(e.EffectiveCategory))
                    || allCompletions.Any(c => c.ScheduledAt.Date == date && MatchesCategory(c.Category));
                var stack = new StackPanel();
                var weekday = Text(date == DateTime.Today ? "今天" : date.ToString("ddd", Zh), 12, active ? Palette.WeekdayActive : Palette.Weekday);
                var num = Text(date.Day.ToString("00"), 22, active ? Brushes.White : Palette.DayNumber);
                weekday.HorizontalAlignment = num.HorizontalAlignment = HorizontalAlignment.Center;
                stack.Children.Add(weekday);
                stack.Children.Add(num);
                stack.Children.Add(new Border
                {
                    Height = 3, Width = 12, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 3, 0, 0),
                    Background = hasItems ? (active ? Palette.DayDotActive : Palette.DayDot) : Palette.Clear
                });
                var choose = new Button
                {
                    Content = stack,
                    Background = active ? Palette.Accent : Palette.DayCell,
                    Padding = new Thickness(3, 7, 3, 5),
                    Margin = new Thickness(0, 0, 4, 0)
                };
                AutomationProperties.SetName(choose, date.ToString("D", Zh));
                choose.Click += delegate { Pick("day", date); };
                week.Children.Add(choose);
            }
        }

        FrameworkElement Row(Entry e, bool daily)
        {
            var outer = new StackPanel();
            var grid = new Grid { Margin = new Thickness(0, 5, 0, e.IsTeamAssigned ? 2 : 5) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(daily ? 70 : 105) });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            bool hasColor = !String.IsNullOrEmpty(e.ColorTag) && !e.Completed;
            var bar = new Border
            {
                Width = 4,
                CornerRadius = new CornerRadius(2),
                Margin = new Thickness(0, 3, 6, 3),
                Background = hasColor ? Palette.TagAccent(e.ColorTag) : Palette.Clear
            };
            grid.Children.Add(bar);

            var check = new CheckBox { IsChecked = e.Completed, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 12, 0), Tag = e.Id };
            AutomationProperties.SetName(check, Labels.ActionPrefix(e) + e.Title);
            check.ToolTip = e.Completed ? "恢复待办" : e.IsRecurring ? "完成本期并推进到下期" : "标记完成";
            check.Click += delegate
            {
                try { agenda.Complete(e.Id, check.IsChecked == true, DateTime.Now); }
                catch (Exception ex) { Warn(ex.Message); }
                Paint();
            };
            Grid.SetColumn(check, 1);
            grid.Children.Add(check);

            var stamp = Text(e.Unscheduled ? "未排期" : e.At.ToString(daily ? "HH:mm" : "MM/dd HH:mm"), daily ? 15 : 13, Palette.Stamp);
            stamp.FontFamily = new FontFamily("Cascadia Mono, Consolas, Microsoft YaHei UI");
            Grid.SetColumn(stamp, 2);
            grid.Children.Add(stamp);

            var details = new StackPanel();
            var titleRow = new StackPanel { Orientation = Orientation.Horizontal };
            if (e.Important)
            {
                var star = new Border
                {
                    Background = Palette.ImportantBg,
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(5, 1, 5, 1),
                    Margin = new Thickness(0, 0, 6, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = Text("★", 12, Palette.ImportantFg)
                };
                titleRow.Children.Add(star);
            }
            var title = Text(e.Title, 16, e.Completed ? Palette.Done : Palette.Ink);
            if (e.Completed) title.TextDecorations = TextDecorations.Strikethrough;
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            titleRow.Children.Add(title);
            details.Children.Add(titleRow);
            details.Children.Add(Text(Labels.Status(e), 12, Palette.Muted));

            var edit = new Button { Content = details, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(8, 5, 8, 5), ToolTip = "编辑日程" };
            edit.Click += delegate { Edit(e); };
            AutomationProperties.SetName(edit, "编辑 " + e.Title);
            Grid.SetColumn(edit, 3);
            grid.Children.Add(edit);

            if (!e.Unscheduled && e.Reminder && !e.Completed)
            {
                var bell = new Button
                {
                    Content = "⏰",
                    FontSize = 14,
                    Foreground = e.Important ? Palette.ImportantFg : Palette.Accent,
                    Padding = new Thickness(8, 4, 8, 4),
                    VerticalAlignment = VerticalAlignment.Center,
                    ToolTip = Labels.ReminderSummary(e, DateTime.Now)
                };
                AutomationProperties.SetName(bell, "提醒速览 " + e.Title);
                bell.Click += delegate { Edit(e); };
                Grid.SetColumn(bell, 4);
                grid.Children.Add(bell);
            }
            outer.Children.Add(grid);

            if (e.IsTeamAssigned)
            {
                var pills = new WrapPanel { Margin = new Thickness(daily ? 110 : 145, 0, 8, 7) };
                foreach (var member in e.Assignment.Members)
                {
                    var currentMember = member;
                    var pill = new Button
                    {
                        Content = (currentMember.Completed ? "✓ " : "○ ") + currentMember.MemberId,
                        FontSize = 12,
                        Padding = new Thickness(8, 2, 8, 2),
                        Margin = new Thickness(0, 0, 6, 4),
                        Background = currentMember.Completed ? Palette.MemberDoneBg : Palette.MemberTodoBg,
                        Foreground = currentMember.Completed ? Palette.MemberDoneFg : Palette.MemberTodoFg,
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
            return new Border
            {
                Child = outer,
                Background = hasColor ? Palette.TagSoftBg(e.ColorTag) : Palette.Clear,
                CornerRadius = hasColor ? new CornerRadius(6) : new CornerRadius(0),
                BorderBrush = Palette.Divider,
                BorderThickness = new Thickness(0, 0, 0, 1)
            };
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

            var stamp = Text(record.ScheduledAt.ToString(daily ? "HH:mm" : "MM/dd HH:mm"), daily ? 18 : 14, Palette.Done);
            stamp.FontFamily = new FontFamily("Consolas, Microsoft YaHei UI");
            Grid.SetColumn(stamp, 1);
            grid.Children.Add(stamp);

            var details = new StackPanel { Margin = new Thickness(8, 5, 8, 5) };
            var title = Text(record.Title, 16, Palette.Done);
            title.TextDecorations = TextDecorations.Strikethrough;
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            details.Children.Add(title);
            details.Children.Add(Text(Labels.HistoryMeta(record), 12, Palette.Muted));
            Grid.SetColumn(details, 2);
            grid.Children.Add(details);
            return new Border { Child = grid, BorderBrush = Palette.Divider, BorderThickness = new Thickness(0, 0, 0, 1) };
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

        void OpenReminderSettings()
        {
            var dialog = new ReminderSettingsDialog(policyStore, Page.Resources);
            if (!dialog.ShowDialog(this)) return;
            policy = dialog.SavedPolicy;
            string dnd = policy.HolidayDoNotDisturb ? "节假日免打扰已开启" : "节假日免打扰关闭";
            Warn("已更新提醒策略：" + dnd + " · 重要追提醒 "
                + (policy.ImportantRepeatMinutes > 0 ? policy.ImportantRepeatMinutes + " 分钟" : "关闭"));
        }

        void OpenDisplaySettings()
        {
            var dialog = new DisplaySettingsDialog(displayStore, Page.Resources);
            if (!dialog.ShowDialog(this)) return;
            ApplyDisplayPreference(dialog.SavedPreference);
            Warn("已更新显示偏好：" + DisplayPreference.DescribeCompletedEffect(displayPref.CompletedEffect)
                + " · " + (displayPref.WeekStartsOnSunday ? "周日" : "周一") + "起算");
        }

        public void ApplyDisplayPreference(DisplayPreference next)
        {
            displayPref = (next ?? DisplayPreference.CreateDefault()).Normalize();
            agenda.RecordEditsInTimeline = displayPref.RecordEditsInTimeline;
            Topmost = !displayPref.EmbedOnDesktop && displayPref.MainTopmost;
            desktopEmbed.Apply(displayPref.EmbedOnDesktop, displayPref.LockMainWindow);
            if (tray != null) tray.SyncEmbedChecked(displayPref.EmbedOnDesktop);
            SyncEmbedButton();
            ApplyGlobalHotkeys();
            Paint(false);
            if (desk != null) desk.ApplyPreference(displayPref);
            if (monthWidget != null) monthWidget.Refresh();
            if (weekWidget != null) weekWidget.Refresh();
        }

        void StyleNavButton(string buttonName, bool active)
        {
            var btn = Find<Button>(buttonName);
            btn.Background = active ? Palette.NavActive : Palette.Clear;
            btn.Foreground = active ? Palette.NavActiveText : Palette.NavText;
            btn.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
        }

        void RefreshWidgets()
        {
            if (desk != null) desk.Refresh();
            if (monthWidget != null) monthWidget.Refresh();
            if (weekWidget != null) weekWidget.Refresh();
        }

        void OpenDeskWidget()
        {
            if (desk == null)
            {
                desk = new DeskList(agenda, delegate { Paint(false); }, displayStore);
                desk.Closed += delegate { desk = null; };
                desk.Show();
            }
            else desk.Activate();
        }

        void OpenMonthWidget()
        {
            if (monthWidget == null)
            {
                monthWidget = new MonthCalendarWidget(agenda, displayStore, SelectDayFromWidget, day);
                monthWidget.Closed += delegate { monthWidget = null; };
                monthWidget.Show();
            }
            else monthWidget.Activate();
        }

        void OpenWeekWidget()
        {
            if (weekWidget == null)
            {
                weekWidget = new WeekBarWidget(agenda, displayStore, SelectDayFromWidget, day);
                weekWidget.Closed += delegate { weekWidget = null; };
                weekWidget.Show();
            }
            else weekWidget.Activate();
        }

        void SelectDayFromWidget(DateTime selected)
        {
            if (!IsVisible) Show();
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Pick("day", selected);
            if (!displayPref.EmbedOnDesktop) Activate();
        }

        public bool ToggleEmbedDesktop()
        {
            var next = displayStore.Load();
            next.EmbedOnDesktop = !displayPref.EmbedOnDesktop;
            if (next.EmbedOnDesktop) next.MainTopmost = false;
            next = next.Normalize();
            displayStore.Save(next);
            ApplyDisplayPreference(next);
            Warn(next.EmbedOnDesktop
                ? "已开启「主面板嵌入桌面」（常驻桌面底层，免疫 Win+D 最小化；可在左下角或托盘右键随时取消）"
                : "已退出桌面嵌入模式，恢复为普通窗口");
            return next.EmbedOnDesktop;
        }

        void SyncEmbedButton()
        {
            var btn = Find<Button>("EmbedToggleButton");
            if (displayPref.EmbedOnDesktop)
            {
                btn.Content = "📌  嵌入桌面模式：开";
                btn.Background = Palette.NavActive;
                btn.Foreground = Palette.NavActiveText;
                btn.FontWeight = FontWeights.SemiBold;
            }
            else
            {
                btn.Content = "📌  嵌入桌面模式：关";
                btn.Background = Palette.Of("#E8ECF1");
                btn.Foreground = Palette.Of("#48484A");
                btn.FontWeight = FontWeights.Normal;
            }
        }

        void EnsureTrayHost()
        {
            if (tray != null) return;
            var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero) return;
            tray = new TrayHost(
                ToggleMainWindow,
                FocusQuickCapture,
                OpenDeskWidget,
                OpenMonthWidget,
                OpenWeekWidget,
                ToggleEmbedDesktop,
                ExitApplication,
                displayPref.EmbedOnDesktop);
        }

        void ExitApplication()
        {
            exitingApp = true;
            Close();
        }

        void ApplyGlobalHotkeys()
        {
            var failed = hotkeys.Apply(displayPref.EnableGlobalHotkeys);
            if (failed.Count > 0)
                Warn("全局热键冲突（已被其他程序占用）：" + String.Join("、", failed));
        }

        void ToggleMainWindow()
        {
            if (WindowState == WindowState.Minimized || !IsVisible)
            {
                Show();
                WindowState = WindowState.Normal;
                Activate();
            }
            else if (IsActive)
            {
                WindowState = WindowState.Minimized;
            }
            else
            {
                Activate();
            }
        }

        void FocusQuickCapture()
        {
            if (!IsVisible) Show();
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
            if (view == "done" || view == "timeline") Pick("pending", day);
            Find<TextBox>("QuickInput").Focus();
        }

        void WireTimelineControls()
        {
            var recordEdits = Find<CheckBox>("TimelineRecordEditsCheck");
            recordEdits.IsChecked = displayPref.RecordEditsInTimeline;
            recordEdits.Click += delegate
            {
                bool enabled = recordEdits.IsChecked == true;
                agenda.RecordEditsInTimeline = enabled;
                displayPref.RecordEditsInTimeline = enabled;
                try { displayStore.Save(displayPref); } catch { }
                Warn(enabled ? "已开启「记录修改操作」至时间轴" : "已关闭「记录修改操作」（仅记录新增/完成/删除/跳过/延时）");
            };
            Find<ComboBox>("TimelineOpFilter").SelectionChanged += delegate
            {
                if (view == "timeline") Paint(false);
            };
            Find<ComboBox>("TimelineRangeFilter").SelectionChanged += delegate
            {
                if (view == "timeline") Paint(false);
            };
            Find<Button>("TimelineClearButton").Click += delegate
            {
                try
                {
                    int removed = agenda.ClearTimeline();
                    Warn(removed > 0
                        ? "已清理 " + removed + " 条时间轴审计日志（活跃条目与周期完成记录不受影响）"
                        : "当前没有可清理的时间轴日志");
                    Paint(false);
                }
                catch (Exception ex) { Warn("清理失败：" + ex.Message); }
            };
        }

        void PaintTimeline()
        {
            var opBox = Find<ComboBox>("TimelineOpFilter");
            var rangeBox = Find<ComboBox>("TimelineRangeFilter");
            TimelineOperation? op = opBox.SelectedIndex > 0 ? (TimelineOperation?)(opBox.SelectedIndex - 1) : null;
            DateTime? fromDate = null;
            DateTime? toDate = null;
            if (rangeBox.SelectedIndex == 1) { fromDate = DateTime.Today; toDate = DateTime.Today; }
            else if (rangeBox.SelectedIndex == 2) { fromDate = DateTime.Today.AddDays(-6); toDate = DateTime.Today; }
            else if (rangeBox.SelectedIndex == 3) { fromDate = DateTime.Today.AddDays(-29); toDate = DateTime.Today; }

            var events = agenda.QueryTimeline(op, selectedCategory, searchQuery, fromDate, toDate);
            Find<TextBlock>("ListTitle").Text = "时间轴记录";
            Find<TextBlock>("Count").Text = events.Count + " 条";

            var rows = Find<StackPanel>("Rows");
            rows.Children.Clear();
            string lastMonth = null;
            foreach (var ev in events)
            {
                string monthKey = ev.OccurredAt.ToString("yyyy 年 MM 月", Zh);
                if (monthKey != lastMonth)
                {
                    lastMonth = monthKey;
                    rows.Children.Add(new TextBlock
                    {
                        Text = monthKey,
                        FontSize = 12,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = Palette.Accent,
                        Margin = new Thickness(4, rows.Children.Count == 0 ? 8 : 14, 0, 4)
                    });
                }
                rows.Children.Add(TimelineRow(ev));
            }

            Find<StackPanel>("Empty").Visibility = events.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            bool filtering = op.HasValue || fromDate.HasValue || !String.IsNullOrEmpty(selectedCategory) || !String.IsNullOrWhiteSpace(searchQuery);
            Find<TextBlock>("EmptyText").Text = filtering ? "当前筛选条件下没有时间轴记录" : "还没有时间轴操作记录";
            Find<Button>("EmptyAdd").Visibility = Visibility.Collapsed;
        }

        FrameworkElement TimelineRow(TimelineEvent ev)
        {
            var grid = new Grid { Margin = new Thickness(2, 6, 4, 6) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(116) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition());

            var dot = new Border
            {
                Width = 8,
                Height = 8,
                CornerRadius = new CornerRadius(4),
                Background = Palette.TimelineOpFg(ev.Operation),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(2, 0, 10, 0)
            };
            grid.Children.Add(dot);

            var stamp = Text(ev.OccurredAt.ToString("MM/dd HH:mm:ss"), 12, Palette.Stamp);
            stamp.FontFamily = new FontFamily("Consolas, Microsoft YaHei UI");
            Grid.SetColumn(stamp, 1);
            grid.Children.Add(stamp);

            var badge = new Border
            {
                Background = Palette.TimelineOpBg(ev.Operation),
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(7, 2, 7, 2),
                Margin = new Thickness(0, 0, 10, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = Text(TimelineEvent.OperationLabel(ev.Operation), 12, Palette.TimelineOpFg(ev.Operation))
            };
            Grid.SetColumn(badge, 2);
            grid.Children.Add(badge);

            var details = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var title = Text(ev.Title, 14, Palette.Ink);
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            details.Children.Add(title);

            string cat = String.IsNullOrWhiteSpace(ev.Category) ? Entry.DefaultCategory : ev.Category;
            string meta = String.IsNullOrWhiteSpace(ev.Detail) ? cat : cat + "  ·  " + ev.Detail;
            details.Children.Add(Text(meta, 12, Palette.Muted));
            Grid.SetColumn(details, 3);
            grid.Children.Add(details);

            return new Border { Child = grid, BorderBrush = Palette.Divider, BorderThickness = new Thickness(0, 0, 0, 1) };
        }

        void OnWindowShortcut(object sender, KeyEventArgs e)
        {
            var mods = Keyboard.Modifiers;
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if ((mods == ModifierKeys.Control && key == Key.F) || (mods == ModifierKeys.Alt && key == Key.C))
            {
                Find<TextBox>("SearchInput").Focus();
                e.Handled = true;
            }
            else if (mods == ModifierKeys.Control && key == Key.N)
            {
                Edit(null);
                e.Handled = true;
            }
            else if (mods == ModifierKeys.None && key == Key.F6)
            {
                Pick("done", day);
                e.Handled = true;
            }
            else if (mods == ModifierKeys.None && key == Key.F7)
            {
                Pick("timeline", day);
                e.Handled = true;
            }
            else if (mods == ModifierKeys.None && key == Key.F8)
            {
                Pick("day", DateTime.Today);
                e.Handled = true;
            }
            else if (mods == ModifierKeys.Alt && key == Key.Z)
            {
                OpenDisplaySettings();
                e.Handled = true;
            }
        }

        void SnoozeFromToast(string entryId, int minutes)
        {
            try
            {
                DateTime target = agenda.Snooze(entryId, TimeSpan.FromMinutes(minutes), DateTime.Now);
                Warn("已延时 " + ReminderPolicy.FormatMinutesLabel(minutes) + "，将于 " + target.ToString("HH:mm") + " 再次提醒");
                Paint();
            }
            catch (Exception ex) { Warn("延时失败：" + ex.Message); }
        }

        void CompleteFromToast(string entryId)
        {
            try
            {
                agenda.Complete(entryId, true, DateTime.Now);
                Paint();
            }
            catch (Exception ex) { Warn("标记完成失败：" + ex.Message); }
        }

        void CheckDue(bool isStartup = false)
        {
            string shown = null;
            bool hadPendingSave = agenda.HasPendingSave;
            try
            {
                if (lastDay != DateTime.Today)
                {
                    if (day == lastDay) day = DateTime.Today;
                    lastDay = DateTime.Today;
                    Paint();
                }
                agenda.DeliverDue(DateTime.Now, policy, due =>
                {
                    foreach (var item in due)
                    {
                        Toast.ShowReminder(item, policy, SnoozeFromToast, CompleteFromToast);
                    }
                    shown = "日程提醒  ·  " + String.Join("、", due.Select(e => e.Title));
                }, isStartup);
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
                string details = "提醒处理失败：" + ex.Message;
                Warn(shown == null ? details : shown + "  ·  " + details);
            }
        }

        void Edit(Entry existing)
        {
            var basis = view == "day" ? day : DateTime.Today;
            var dialog = new EditorDialog(agenda, existing, basis, DateTime.Now, selectedCategory, Page.Resources);
            if (!dialog.ShowDialog(this)) return;
            if (dialog.Deleted || dialog.Skipped)
                Paint();
            else
                Pick(dialog.SavedScheduled ? "day" : existing != null && existing.Completed ? "done" : "pending", dialog.SavedAt);
        }

        void WireQuickCapture()
        {
            var input = Find<TextBox>("QuickInput");
            input.TextChanged += delegate
            {
                Find<TextBlock>("QuickPlaceholder").Visibility = String.IsNullOrEmpty(input.Text) ? Visibility.Visible : Visibility.Collapsed;
                UpdateQuickPreview();
            };
            input.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key == Key.Enter)
                {
                    SubmitQuickCapture();
                    e.Handled = true;
                }
            };
            Find<Button>("QuickAddButton").Click += delegate { SubmitQuickCapture(); };
            Find<Button>("QuickClearTime").Click += delegate
            {
                quickManualAt = null;
                quickTimeDismissed = true;
                UpdateQuickPreview();
            };
            Find<Button>("QuickPanelToggle").Click += delegate
            {
                var panel = Find<Border>("QuickPanel");
                panel.Visibility = panel.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
            };
            Find<Button>("QuickImportantToggle").Click += delegate
            {
                quickImportant = !quickImportant;
                SyncQuickControls();
            };
            Find<Button>("QuickDayToday").Click += delegate { ApplyQuickDate(DateTime.Today); };
            Find<Button>("QuickDayTomorrow").Click += delegate { ApplyQuickDate(DateTime.Today.AddDays(1)); };
            Find<Button>("QuickDayAfter").Click += delegate { ApplyQuickDate(DateTime.Today.AddDays(2)); };
            Find<Button>("QuickDayNextMon").Click += delegate
            {
                int daysToMon = (8 - (int)DateTime.Today.DayOfWeek) % 7;
                if (daysToMon == 0) daysToMon = 7;
                ApplyQuickDate(DateTime.Today.AddDays(daysToMon));
            };
            Find<Button>("QuickTime08").Click += delegate { ApplyQuickClock(8, 0); };
            Find<Button>("QuickTime12").Click += delegate { ApplyQuickClock(12, 0); };
            Find<Button>("QuickTime18").Click += delegate { ApplyQuickClock(18, 0); };
            Find<Button>("QuickTime21").Click += delegate { ApplyQuickClock(21, 0); };
            Find<Button>("QuickResetPreset").Click += delegate
            {
                quickManualAt = null;
                quickTimeDismissed = true;
                quickColorTag = "";
                quickImportant = false;
                UpdateQuickPreview();
            };

            BuildColorSwatches();
            SyncQuickControls();
        }

        void BuildColorSwatches()
        {
            var host = Find<StackPanel>("QuickColorSwatches");
            host.Children.Clear();
            foreach (var key in Palette.ColorTagKeys)
            {
                var currentKey = key;
                var dot = new Border
                {
                    Width = 14,
                    Height = 14,
                    CornerRadius = new CornerRadius(7),
                    Background = String.IsNullOrEmpty(currentKey) ? Brushes.White : Palette.TagAccent(currentKey),
                    BorderBrush = Palette.Muted,
                    BorderThickness = new Thickness(String.IsNullOrEmpty(currentKey) ? 1.5 : 0)
                };
                var btn = new Button
                {
                    Content = dot,
                    Tag = currentKey,
                    Padding = new Thickness(3),
                    Margin = new Thickness(0, 0, 5, 0),
                    ToolTip = Palette.ColorTagLabel(currentKey)
                };
                AutomationProperties.SetName(btn, "选择色标 " + Palette.ColorTagLabel(currentKey));
                btn.Click += delegate
                {
                    quickColorTag = currentKey;
                    UpdateQuickPreview();
                };
                host.Children.Add(btn);
            }
        }

        void ApplyQuickDate(DateTime targetDate)
        {
            var current = ResolveQuickTargetAt(NaturalTimeParser.Parse(Find<TextBox>("QuickInput").Text, DateTime.Now));
            TimeSpan clock = current.HasValue ? current.Value.TimeOfDay : new TimeSpan(9, 0, 0);
            quickManualAt = targetDate.Date.Add(clock);
            quickTimeDismissed = false;
            UpdateQuickPreview();
        }

        void ApplyQuickClock(int hour, int minute)
        {
            var current = ResolveQuickTargetAt(NaturalTimeParser.Parse(Find<TextBox>("QuickInput").Text, DateTime.Now));
            DateTime baseDate = current.HasValue ? current.Value.Date : (view == "day" ? day : DateTime.Today);
            quickManualAt = baseDate.AddHours(hour).AddMinutes(minute);
            quickTimeDismissed = false;
            UpdateQuickPreview();
        }

        DateTime? ResolveQuickTargetAt(NaturalTimeParser.ParsedTodo parsed)
        {
            if (quickManualAt.HasValue) return quickManualAt.Value;
            if (!quickTimeDismissed && parsed != null && parsed.HasTime) return parsed.At;
            return null;
        }

        void UpdateQuickPreview()
        {
            var now = DateTime.Now;
            var parsed = NaturalTimeParser.Parse(Find<TextBox>("QuickInput").Text, now);
            if (!String.Equals(parsed.MatchedPhrase, quickLastMatchedPhrase, StringComparison.Ordinal))
            {
                quickLastMatchedPhrase = parsed.MatchedPhrase;
                if (!String.IsNullOrEmpty(parsed.MatchedPhrase)) quickTimeDismissed = false;
            }

            DateTime? target = ResolveQuickTargetAt(parsed);
            var capsuleBar = Find<WrapPanel>("QuickCapsuleBar");
            var capsuleText = Find<TextBlock>("QuickCapsuleText");
            var clearBtn = Find<Button>("QuickClearTime");
            var colorBadge = Find<Border>("QuickColorBadge");
            var colorBadgeText = Find<TextBlock>("QuickColorBadgeText");

            if (target.HasValue)
            {
                string source = quickManualAt.HasValue ? "提醒 " : "智能识别 ";
                capsuleText.Text = "⏰ " + source + NaturalTimeParser.FormatCapsule(target.Value, now);
                capsuleText.Visibility = Visibility.Visible;
                clearBtn.Visibility = Visibility.Visible;
                ((Border)capsuleBar.Children[0]).Visibility = Visibility.Visible;
            }
            else
            {
                ((Border)capsuleBar.Children[0]).Visibility = Visibility.Collapsed;
            }

            if (!String.IsNullOrEmpty(quickColorTag))
            {
                colorBadge.Background = Palette.TagSoftBg(quickColorTag);
                colorBadge.BorderBrush = Palette.TagAccent(quickColorTag);
                colorBadge.BorderThickness = new Thickness(1);
                colorBadgeText.Text = "● " + Palette.ColorTagLabel(quickColorTag);
                colorBadgeText.Foreground = Palette.TagAccent(quickColorTag);
                colorBadge.Visibility = Visibility.Visible;
            }
            else
            {
                colorBadge.Visibility = Visibility.Collapsed;
            }

            capsuleBar.Visibility = (target.HasValue || !String.IsNullOrEmpty(quickColorTag)) ? Visibility.Visible : Visibility.Collapsed;
            SyncQuickControls(parsed.SuggestedImportant);
        }

        void SyncQuickControls(bool suggestedImportant = false)
        {
            bool effectiveImp = quickImportant || suggestedImportant;
            var impBtn = Find<Button>("QuickImportantToggle");
            impBtn.Content = effectiveImp ? "★" : "☆";
            impBtn.Foreground = effectiveImp ? Palette.ImportantFg : Palette.Muted;
            impBtn.Background = effectiveImp ? Palette.ImportantBg : Palette.Clear;

            var swatches = Find<StackPanel>("QuickColorSwatches");
            foreach (var child in swatches.Children.OfType<Button>())
            {
                bool active = String.Equals(Convert.ToString(child.Tag), quickColorTag, StringComparison.OrdinalIgnoreCase);
                child.BorderBrush = active ? Palette.Accent : Palette.Clear;
                child.Background = active ? Palette.CapsuleBg : Palette.Clear;
            }
        }

        void SubmitQuickCapture()
        {
            var input = Find<TextBox>("QuickInput");
            var raw = (input.Text ?? "").Trim();
            if (raw.Length == 0) return;

            var now = DateTime.Now;
            var parsed = NaturalTimeParser.Parse(raw, now);
            DateTime? target = ResolveQuickTargetAt(parsed);
            bool scheduled = target.HasValue;
            string title = scheduled && !quickManualAt.HasValue ? parsed.Title : (parsed.SuggestedImportant ? parsed.Title : raw);
            if (String.IsNullOrWhiteSpace(title)) title = raw;
            bool important = quickImportant || parsed.SuggestedImportant;
            string category = String.IsNullOrEmpty(selectedCategory) ? Entry.DefaultCategory : selectedCategory;

            try
            {
                agenda.Save(
                    null,
                    title,
                    scheduled ? target.Value : DateTime.MinValue,
                    scheduled,
                    !scheduled,
                    null,
                    category,
                    important,
                    quickColorTag);

                input.Text = "";
                quickManualAt = null;
                quickTimeDismissed = false;
                quickLastMatchedPhrase = "";
                quickImportant = false;
                quickColorTag = "";
                Find<Border>("QuickPanel").Visibility = Visibility.Collapsed;
                UpdateQuickPreview();

                if (scheduled && view == "day" && target.Value.Date != day)
                {
                    Warn("已添加「" + title + "」至 " + NaturalTimeParser.FormatCapsule(target.Value, now));
                }
                else if (!scheduled && view == "day")
                {
                    Warn("已添加未排期待办「" + title + "」（可在全部待办或桌面清单查看）");
                }
                Paint();
                input.Focus();
            }
            catch (Exception ex) { Warn(ex.Message); }
        }
    }
}
