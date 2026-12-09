using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;

namespace Shixu
{
    /// <summary>
    /// 主窗口协调器：负责视图导航、筛选状态、挂件/托盘宿主与到点轮询调度。
    /// 行视图构建交由 AgendaRowBuilder，内联快录交由 QuickCaptureController，导入导出交由 BackupController。
    /// </summary>
    public class Planner : Window
    {
        static readonly CultureInfo Zh = CultureInfo.GetCultureInfo("zh-CN");

        readonly Agenda agenda;
        readonly IReminderPolicyStore policyStore;
        readonly IDisplayPreferenceStore displayStore;
        readonly GlobalHotkeys hotkeys;
        readonly DesktopEmbed desktopEmbed;
        readonly AgendaRowBuilder rowBuilder;
        readonly QuickCaptureController quickCapture;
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

            this.rowBuilder = new AgendaRowBuilder(ToggleEntryCompleted, Edit, ToggleMemberCompleted, UndoCompletionRecord);
            this.quickCapture = new QuickCaptureController(
                Page,
                agenda,
                delegate { return selectedCategory; },
                delegate { return view; },
                delegate { return day; },
                Warn,
                delegate { Paint(); });

            WireNavigationAndTools();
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

        void WireNavigationAndTools()
        {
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
            Find<ComboBox>("SortModeFilter").SelectionChanged += delegate
            {
                if (updatingFilter) return;
                var sortBox = Find<ComboBox>("SortModeFilter");
                var nextMode = (EntrySortMode)Math.Max(0, sortBox.SelectedIndex);
                if (nextMode == displayPref.SortMode) return;
                displayPref.SortMode = nextMode;
                displayPref = displayPref.Normalize();
                try { displayStore.Save(displayPref); } catch { }
                if (desk != null) desk.ApplyPreference(displayPref);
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
            Find<Button>("Export").Click += delegate { BackupController.ExportDialog(this, agenda, Warn); };
            Find<Button>("Import").Click += delegate
            {
                if (BackupController.ImportDialog(this, agenda, Warn)) Paint();
            };
            Find<Button>("ReminderSettings").Click += delegate { OpenReminderSettings(); };
            Find<Button>("DisplaySettings").Click += delegate { OpenDisplaySettings(); };
            Find<Button>("Dismiss").Click += delegate { Find<Border>("Notice").Visibility = Visibility.Collapsed; };
        }

        void ToggleEntryCompleted(Entry e, bool completed)
        {
            try { agenda.Complete(e.Id, completed, DateTime.Now); }
            catch (Exception ex) { Warn(ex.Message); }
            Paint();
        }

        void ToggleMemberCompleted(Entry e, MemberProgress member)
        {
            try { agenda.CompleteMember(e.Id, member.MemberId, !member.Completed, DateTime.Now); }
            catch (Exception ex) { Warn(ex.Message); }
            Paint();
        }

        void UndoCompletionRecord(CompletionRecord record)
        {
            try { agenda.UndoCompletion(record.Id); }
            catch (Exception ex) { Warn(ex.Message); }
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
            var sortFilter = Find<ComboBox>("SortModeFilter");
            sortFilter.Visibility = timelineMode ? Visibility.Collapsed : Visibility.Visible;
            updatingFilter = true;
            try { sortFilter.SelectedIndex = (int)displayPref.SortMode; }
            finally { updatingFilter = false; }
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
            var shownEntries = displayPref.SortEntries(matchedEntries, sinkDoneInDay).ToList();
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
            foreach (var e in shownEntries) rows.Children.Add(rowBuilder.BuildEntryRow(e, daily));
            foreach (var h in shownHistory) rows.Children.Add(rowBuilder.BuildHistoryRow(h, daily));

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
            quickCapture.FocusInput();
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
            Find<ComboBox>("TimelineOpFilter").SelectionChanged += delegate { if (view == "timeline") Paint(false); };
            Find<ComboBox>("TimelineRangeFilter").SelectionChanged += delegate { if (view == "timeline") Paint(false); };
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
                rows.Children.Add(rowBuilder.BuildTimelineRow(ev));
            }

            Find<StackPanel>("Empty").Visibility = events.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            bool filtering = op.HasValue || fromDate.HasValue || !String.IsNullOrEmpty(selectedCategory) || !String.IsNullOrWhiteSpace(searchQuery);
            Find<TextBlock>("EmptyText").Text = filtering ? "当前筛选条件下没有时间轴记录" : "还没有时间轴操作记录";
            Find<Button>("EmptyAdd").Visibility = Visibility.Collapsed;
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
            else if (mods == ModifierKeys.Control && key == Key.N) { Edit(null); e.Handled = true; }
            else if (mods == ModifierKeys.None && key == Key.F6) { Pick("done", day); e.Handled = true; }
            else if (mods == ModifierKeys.None && key == Key.F7) { Pick("timeline", day); e.Handled = true; }
            else if (mods == ModifierKeys.None && key == Key.F8) { Pick("day", DateTime.Today); e.Handled = true; }
            else if (mods == ModifierKeys.Alt && key == Key.Z) { OpenDisplaySettings(); e.Handled = true; }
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
                        Toast.ShowReminder(item, policy, SnoozeFromToast, CompleteFromToast);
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
    }
}
