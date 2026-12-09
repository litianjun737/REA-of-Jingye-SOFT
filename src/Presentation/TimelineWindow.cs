using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;

namespace Shixu
{
    /// <summary>
    /// 独立按需弹出的「事件时间轴 &amp; 已完成记录」窗口（由主面板底栏 ☑ 图标或 F6/F7 唤出）。
    /// 支持 4 维筛选、隐私修改审计开关、日志清理保护与周期完成撤回。
    /// </summary>
    public sealed class TimelineWindow : Window
    {
        static readonly CultureInfo Zh = CultureInfo.GetCultureInfo("zh-CN");

        public readonly Grid Page = Layouts.Load("Timeline.xaml");

        readonly Agenda agenda;
        readonly IDisplayPreferenceStore displayStore;
        readonly Action onChanged;
        readonly AgendaRowBuilder rowBuilder;
        int activeTab; // 0 = 时间轴, 1 = 已完成记录
        bool updatingFilter;

        T Find<T>(string name) where T : FrameworkElement { return (T)Page.FindName(name); }

        public TimelineWindow(Agenda agenda, IDisplayPreferenceStore displayStore, Action onChanged, int initialTab = 0)
        {
            this.agenda = agenda;
            this.displayStore = displayStore ?? new InMemoryDisplayPreferenceStore();
            this.onChanged = onChanged ?? delegate { };
            this.activeTab = initialTab;
            this.rowBuilder = new AgendaRowBuilder(
                delegate(Entry e, bool done)
                {
                    try { this.agenda.Complete(e.Id, done, DateTime.Now); }
                    catch (Exception ex) { MessageBox.Show(this, ex.Message, "操作失败"); }
                    this.onChanged();
                    Refresh();
                },
                delegate { },
                delegate { },
                delegate(CompletionRecord rec)
                {
                    try { this.agenda.UndoCompletion(rec.Id); }
                    catch (Exception ex) { MessageBox.Show(this, ex.Message, "撤回失败"); }
                    this.onChanged();
                    Refresh();
                });

            Title = "时序 · 事件时间轴与完成历史";
            Width = 760;
            Height = 560;
            MinWidth = 620;
            MinHeight = 420;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Language = XmlLanguage.GetLanguage("zh-CN");
            Content = Page;

            Find<Button>("TimelineTabBtn").Click += delegate { SelectTab(0); };
            Find<Button>("CompletedTabBtn").Click += delegate { SelectTab(1); };
            Find<ComboBox>("TimelineCategoryFilter").SelectionChanged += delegate { if (!updatingFilter) Refresh(); };
            Find<TextBox>("TimelineSearchInput").TextChanged += delegate { Refresh(); };
            Find<ComboBox>("TimelineOpFilter").SelectionChanged += delegate { Refresh(); };
            Find<ComboBox>("TimelineRangeFilter").SelectionChanged += delegate { Refresh(); };

            var editCheck = Find<CheckBox>("TimelineRecordEditsCheck");
            editCheck.IsChecked = this.displayStore.Load().RecordEditsInTimeline;
            editCheck.Click += delegate
            {
                bool enabled = editCheck.IsChecked == true;
                this.agenda.RecordEditsInTimeline = enabled;
                var pref = this.displayStore.Load();
                pref.RecordEditsInTimeline = enabled;
                try { this.displayStore.Save(pref.Normalize()); } catch { }
            };

            Find<Button>("TimelineClearButton").Click += delegate
            {
                try
                {
                    this.agenda.ClearTimeline();
                    this.onChanged();
                    Refresh();
                }
                catch (Exception ex) { MessageBox.Show(this, ex.Message, "清理失败"); }
            };

            Refresh();
        }

        public void SelectTab(int tabIndex)
        {
            activeTab = tabIndex == 1 ? 1 : 0;
            Refresh();
        }

        void SyncCategories()
        {
            var box = Find<ComboBox>("TimelineCategoryFilter");
            string current = box.SelectedIndex > 0 ? Convert.ToString(box.SelectedItem) : "";
            var categories = agenda.Categories.ToList();
            updatingFilter = true;
            try
            {
                box.Items.Clear();
                box.Items.Add("全部分类");
                foreach (var c in categories) box.Items.Add(c);
                int idx = String.IsNullOrEmpty(current) ? 0 : categories.IndexOf(current) + 1;
                box.SelectedIndex = idx < 0 ? 0 : idx;
            }
            finally { updatingFilter = false; }
        }

        public void Refresh()
        {
            SyncCategories();
            bool isTimeline = activeTab == 0;
            var tlBtn = Find<Button>("TimelineTabBtn");
            var doneBtn = Find<Button>("CompletedTabBtn");
            tlBtn.Background = isTimeline ? Palette.Of("#3A52B2FF") : Palette.Clear;
            tlBtn.Foreground = isTimeline ? Brushes.White : Palette.HubTextMuted;
            doneBtn.Background = !isTimeline ? Palette.Of("#3A52B2FF") : Palette.Clear;
            doneBtn.Foreground = !isTimeline ? Brushes.White : Palette.HubTextMuted;
            Find<Border>("TimelineFilterBar").Visibility = isTimeline ? Visibility.Visible : Visibility.Collapsed;

            var catBox = Find<ComboBox>("TimelineCategoryFilter");
            string cat = catBox.SelectedIndex > 0 ? Convert.ToString(catBox.SelectedItem) : "";
            string query = (Find<TextBox>("TimelineSearchInput").Text ?? "").Trim();
            var rows = Find<StackPanel>("TimelineRows");
            rows.Children.Clear();

            if (isTimeline)
            {
                var opBox = Find<ComboBox>("TimelineOpFilter");
                var rangeBox = Find<ComboBox>("TimelineRangeFilter");
                TimelineOperation? op = opBox.SelectedIndex > 0 ? (TimelineOperation?)(opBox.SelectedIndex - 1) : null;
                DateTime? fromDate = null;
                DateTime? toDate = null;
                if (rangeBox.SelectedIndex == 1) { fromDate = DateTime.Today; toDate = DateTime.Today; }
                else if (rangeBox.SelectedIndex == 2) { fromDate = DateTime.Today.AddDays(-6); toDate = DateTime.Today; }
                else if (rangeBox.SelectedIndex == 3) { fromDate = DateTime.Today.AddDays(-29); toDate = DateTime.Today; }

                var events = agenda.QueryTimeline(op, cat, query, fromDate, toDate);
                Find<TextBlock>("TimelineCount").Text = events.Count + " 条";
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
                            FontSize = 11.5,
                            FontWeight = FontWeights.SemiBold,
                            Foreground = Palette.HubTimeBadge,
                            Margin = new Thickness(4, rows.Children.Count == 0 ? 4 : 12, 0, 4)
                        });
                    }
                    rows.Children.Add(rowBuilder.BuildTimelineRow(ev));
                }
                Find<TextBlock>("TimelineEmpty").Visibility = events.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            }
            else
            {
                var doneEntries = agenda.Items
                    .Where(e => e.Completed
                        && (String.IsNullOrEmpty(cat) || String.Equals(e.EffectiveCategory, cat, StringComparison.Ordinal))
                        && (query.Length == 0 || e.Title.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0))
                    .OrderByDescending(e => e.At).ThenBy(e => e.Title).ToList();
                var history = agenda.Completions
                    .Where(c => (String.IsNullOrEmpty(cat) || String.Equals(c.Category, cat, StringComparison.Ordinal))
                        && (query.Length == 0 || c.Title.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0))
                    .OrderByDescending(c => c.CompletedAt).ThenByDescending(c => c.ScheduledAt).ToList();

                int total = doneEntries.Count + history.Count;
                Find<TextBlock>("TimelineCount").Text = total + " 项";
                foreach (var e in doneEntries) rows.Children.Add(rowBuilder.BuildHubEntryRow(e, CompletedDisplayMode.Strikethrough, true));
                foreach (var h in history) rows.Children.Add(rowBuilder.BuildHistoryRow(h));
                Find<TextBlock>("TimelineEmpty").Visibility = total == 0 ? Visibility.Visible : Visibility.Collapsed;
            }
        }
    }
}
