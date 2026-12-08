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
    /// <summary>
    /// 主窗口：负责视图切换、分类与搜索筛选、周导航、团队成员胶囊与到点轮询。
    /// 编辑交由 EditorDialog，提示交由 Toast，文案与色板集中于 Labels/Palette。
    /// </summary>
    public class Planner : Window
    {
        static readonly CultureInfo Zh = CultureInfo.GetCultureInfo("zh-CN");

        readonly Agenda agenda;
        readonly DispatcherTimer timer = new DispatcherTimer();
        public readonly Grid Page;
        DateTime day = DateTime.Today;
        string view = "day";
        string selectedCategory = "";
        string searchQuery = "";
        bool updatingFilter;
        DeskList desk;
        DateTime lastDay = DateTime.Today;

        T Find<T>(string name) where T : FrameworkElement { return (T)Page.FindName(name); }

        static TextBlock Text(string content, double size, Brush color)
        {
            return new TextBlock { Text = content, FontSize = size, Foreground = color, VerticalAlignment = VerticalAlignment.Center };
        }

        public Planner(Agenda agenda)
        {
            this.agenda = agenda;
            Title = "时序 · 本地日程簿";
            Width = 960; Height = 665; MinWidth = 770; MinHeight = 510;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Language = XmlLanguage.GetLanguage("zh-CN");
            Page = Layouts.Load("Main.xaml");
            Content = Page;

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
                var capture = new CaptureDialog(agenda, selectedCategory) { Owner = this };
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
            Find<TextBlock>("Heading").Text = daily ? day.ToString("M月d日 dddd", Zh) : view == "pending" ? "全部待办" : "已完成";
            Find<TextBlock>("MonthLabel").Text = daily ? day.ToString("yyyy 年 MM 月", Zh) : "我的日程簿";
            Find<StackPanel>("WeekPanel").Visibility = daily ? Visibility.Visible : Visibility.Collapsed;
            Find<Button>("DayView").Background = daily ? Palette.NavActive : Palette.Clear;
            Find<Button>("PendingView").Background = view == "pending" ? Palette.NavActive : Palette.Clear;
            Find<Button>("DoneView").Background = view == "done" ? Palette.NavActive : Palette.Clear;

            var all = agenda.Items.ToList();
            var allCompletions = agenda.Completions.ToList();
            if (daily) PaintWeek(all, allCompletions);

            var filteredEntries = all.Where(e => MatchesCategory(e.EffectiveCategory) && MatchesQuery(e.Title, e.EffectiveCategory, e.Assignment)).ToList();
            var shownEntries = filteredEntries
                .Where(e => daily ? !e.Unscheduled && e.At.Date == day : e.Completed == (view == "done"))
                .OrderBy(e => e.Unscheduled).ThenBy(e => e.At).ThenBy(e => e.Title).ToList();
            var shownHistory = view == "pending"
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
            if (syncDesk && desk != null) desk.Refresh();
        }

        void PaintWeek(List<Entry> all, List<CompletionRecord> allCompletions)
        {
            var start = day.AddDays(-(((int)day.DayOfWeek + 6) % 7));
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
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(daily ? 70 : 105) });
            grid.ColumnDefinitions.Add(new ColumnDefinition());

            var check = new CheckBox { IsChecked = e.Completed, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(5, 0, 14, 0), Tag = e.Id };
            AutomationProperties.SetName(check, Labels.ActionPrefix(e) + e.Title);
            check.ToolTip = e.Completed ? "恢复待办" : e.IsRecurring ? "完成本期并推进到下期" : "标记完成";
            check.Click += delegate
            {
                try { agenda.Complete(e.Id, check.IsChecked == true, DateTime.Now); }
                catch (Exception ex) { Warn(ex.Message); }
                Paint();
            };
            grid.Children.Add(check);

            var stamp = Text(e.Unscheduled ? "未排期" : e.At.ToString(daily ? "HH:mm" : "MM/dd HH:mm"), daily ? 18 : 14, Palette.Stamp);
            stamp.FontFamily = new FontFamily("Consolas, Microsoft YaHei UI");
            Grid.SetColumn(stamp, 1);
            grid.Children.Add(stamp);

            var details = new StackPanel();
            var title = Text(e.Title, 16, e.Completed ? Palette.Done : Palette.Ink);
            if (e.Completed) title.TextDecorations = TextDecorations.Strikethrough;
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            details.Children.Add(title);
            details.Children.Add(Text(Labels.Status(e), 12, Palette.Muted));

            var edit = new Button { Content = details, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(8, 5, 8, 5), ToolTip = "编辑日程" };
            edit.Click += delegate { Edit(e); };
            AutomationProperties.SetName(edit, "编辑 " + e.Title);
            Grid.SetColumn(edit, 2);
            grid.Children.Add(edit);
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
            return new Border { Child = outer, BorderBrush = Palette.Divider, BorderThickness = new Thickness(0, 0, 0, 1) };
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

        void CheckDue()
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
                agenda.DeliverDue(DateTime.Now, due =>
                {
                    string message = "日程提醒  ·  " + String.Join("、", due.Select(e => e.Title));
                    Toast.Show(message);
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
