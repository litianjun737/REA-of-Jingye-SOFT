using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Shixu
{
    /// <summary>
    /// 透明桌面月历挂件（只读投影视图）：
    /// 按日投影公历、农历、法定节假日与排期/提醒条目，点击日期回调主窗口定位，支持嵌入桌面与透明度持久化。
    /// </summary>
    public sealed class MonthCalendarWidget : Window
    {
        static readonly CultureInfo Zh = CultureInfo.GetCultureInfo("zh-CN");

        public readonly Grid Page = Layouts.Load("MonthCalendar.xaml");

        readonly Agenda agenda;
        readonly IDisplayPreferenceStore displayStore;
        readonly Action<DateTime> onSelectDay;
        readonly DesktopEmbed embedController;
        readonly WindowSnapGuard snapGuard;
        DateTime currentMonth;
        bool initializing = true;

        T Find<T>(string name) where T : FrameworkElement { return (T)Page.FindName(name); }

        public MonthCalendarWidget(
            Agenda agenda,
            IDisplayPreferenceStore displayStore,
            Action<DateTime> onSelectDay,
            DateTime? initialMonth = null)
        {
            this.agenda = agenda;
            this.displayStore = displayStore ?? new InMemoryDisplayPreferenceStore();
            this.onSelectDay = onSelectDay;
            this.embedController = new DesktopEmbed(this);
            this.snapGuard = new WindowSnapGuard(this);

            DateTime seed = initialMonth.HasValue ? initialMonth.Value : DateTime.Today;
            currentMonth = new DateTime(seed.Year, seed.Month, 1);

            Title = "时序 · 透明月历";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.CanResizeWithGrip;
            Width = 760; Height = 560; MinWidth = 600; MinHeight = 440;
            var area = SystemParameters.WorkArea;
            Left = Math.Max(area.Left + 24, area.Left + (area.Width - Width) / 2);
            Top = Math.Max(area.Top + 24, area.Top + (area.Height - Height) / 2);
            ShowActivated = false;
            Content = Page;

            var pref = this.displayStore.Load();
            Find<Slider>("MonthTransparency").Value = pref.MonthTransparency;

            Find<Button>("CloseMonth").Click += delegate { Close(); };
            WindowSnapGuard.EnableSmoothDrag(this, Find<Border>("MonthGrip"));
            Find<Button>("MonthPrev").Click += delegate { currentMonth = currentMonth.AddMonths(-1); Refresh(); };
            Find<Button>("MonthToday").Click += delegate { currentMonth = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1); Refresh(); };
            Find<Button>("MonthNext").Click += delegate { currentMonth = currentMonth.AddMonths(1); Refresh(); };
            Find<ComboBox>("MonthFilter").SelectionChanged += delegate { Refresh(); };
            Find<Slider>("MonthTransparency").ValueChanged += delegate
            {
                SetBackground();
                if (!initializing) PersistTransparency();
            };
            Find<CheckBox>("MonthEmbed").Click += delegate
            {
                bool embed = Find<CheckBox>("MonthEmbed").IsChecked == true;
                embedController.Apply(embed, false);
            };
            Closed += delegate { embedController.Dispose(); snapGuard.Dispose(); };

            SetBackground();
            initializing = false;
            Refresh();
        }

        void SetBackground()
        {
            double opacity = 1 - Find<Slider>("MonthTransparency").Value / 100.0;
            Find<Border>("MonthSurface").Background = new SolidColorBrush(Palette.DeskSurface) { Opacity = opacity };
        }

        void PersistTransparency()
        {
            try
            {
                var p = displayStore.Load();
                p.MonthTransparency = Math.Round(Find<Slider>("MonthTransparency").Value);
                displayStore.Save(p);
            }
            catch { }
        }

        public void Refresh()
        {
            var pref = displayStore.Load();
            Find<TextBlock>("MonthTitle").Text = currentMonth.ToString("yyyy 年 M 月", Zh);
            string lunarMonth = RecurrenceCalculator.FormatLunarDate(currentMonth);
            Find<TextBlock>("MonthSubtitle").Text = String.IsNullOrEmpty(lunarMonth) ? "" : "农历 " + lunarMonth + "起";

            var headers = Find<System.Windows.Controls.Primitives.UniformGrid>("MonthHeaders");
            headers.Children.Clear();
            string[] names = pref.WeekStartsOnSunday
                ? new[] { "周日", "周一", "周二", "周三", "周四", "周五", "周六" }
                : new[] { "周一", "周二", "周三", "周四", "周五", "周六", "周日" };
            foreach (var h in names)
            {
                headers.Children.Add(new TextBlock
                {
                    Text = h,
                    FontSize = 12,
                    Foreground = Palette.DeskText,
                    HorizontalAlignment = HorizontalAlignment.Center
                });
            }

            bool reminderOnly = Find<ComboBox>("MonthFilter").SelectedIndex == 1;
            var grouped = agenda.Items
                .Where(e => !e.Unscheduled && (!reminderOnly || e.Reminder))
                .OrderBy(e => e.Completed).ThenBy(e => e.At)
                .GroupBy(e => e.At.Date)
                .ToDictionary(g => g.Key, g => g.ToList());

            DateTime gridStart = pref.WeekStartOf(currentMonth);
            var grid = Find<System.Windows.Controls.Primitives.UniformGrid>("MonthGrid");
            grid.Children.Clear();

            for (int i = 0; i < 42; i++)
            {
                DateTime d = gridStart.AddDays(i);
                bool inMonth = d.Month == currentMonth.Month;
                bool isToday = d == DateTime.Today;
                string holiday = HolidayCalendar.HolidayName(d);
                string lunar = ShortLunarDay(d);

                var stack = new StackPanel();
                var topRow = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 3) };

                var dayBadge = new Border
                {
                    Width = 22,
                    Height = 22,
                    CornerRadius = new CornerRadius(11),
                    Background = isToday ? Palette.WidgetAccent : Palette.Clear,
                    Child = new TextBlock
                    {
                        Text = d.Day.ToString(CultureInfo.InvariantCulture),
                        FontSize = 12,
                        FontWeight = isToday ? FontWeights.SemiBold : FontWeights.Normal,
                        Foreground = isToday ? Brushes.White : (inMonth ? Palette.ToastText : Palette.Of("#636874")),
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    }
                };
                DockPanel.SetDock(dayBadge, Dock.Left);
                topRow.Children.Add(dayBadge);

                string sub = !String.IsNullOrEmpty(holiday) ? holiday : lunar;
                if (!String.IsNullOrEmpty(sub))
                {
                    topRow.Children.Add(new TextBlock
                    {
                        Text = sub,
                        FontSize = 10,
                        Foreground = !String.IsNullOrEmpty(holiday) ? Palette.WidgetHoliday : Palette.Of("#8E95A3"),
                        HorizontalAlignment = HorizontalAlignment.Right,
                        VerticalAlignment = VerticalAlignment.Center,
                        TextTrimming = TextTrimming.CharacterEllipsis
                    });
                }
                stack.Children.Add(topRow);

                List<Entry> dayItems;
                if (grouped.TryGetValue(d, out dayItems))
                {
                    foreach (var item in dayItems.Take(2))
                    {
                        var dotBrush = !String.IsNullOrEmpty(item.ColorTag)
                            ? Palette.TagAccent(item.ColorTag)
                            : (item.Important ? Palette.Of("#FF9F0A") : Palette.WidgetAccent);
                        var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 1, 0, 0) };
                        line.Children.Add(new Border
                        {
                            Width = 5,
                            Height = 5,
                            CornerRadius = new CornerRadius(3),
                            Background = item.Completed ? Palette.Of("#636874") : dotBrush,
                            VerticalAlignment = VerticalAlignment.Center,
                            Margin = new Thickness(0, 0, 4, 0)
                        });
                        var t = new TextBlock
                        {
                            Text = item.Title,
                            FontSize = 11,
                            Foreground = item.Completed ? Palette.Of("#7C8391") : Palette.Of("#E5E7EB"),
                            TextTrimming = TextTrimming.CharacterEllipsis,
                            MaxWidth = 78
                        };
                        if (item.Completed) t.TextDecorations = TextDecorations.Strikethrough;
                        line.Children.Add(t);
                        stack.Children.Add(line);
                    }
                    if (dayItems.Count > 2)
                    {
                        stack.Children.Add(new TextBlock
                        {
                            Text = "+" + (dayItems.Count - 2) + " 项",
                            FontSize = 10,
                            Foreground = Palette.DayDotActive,
                            Margin = new Thickness(9, 1, 0, 0)
                        });
                    }
                }

                var currentDate = d;
                var cell = new Button
                {
                    Content = stack,
                    Tag = currentDate,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    VerticalContentAlignment = VerticalAlignment.Top,
                    Padding = new Thickness(6, 5, 6, 4),
                    Margin = new Thickness(2),
                    Background = isToday ? Palette.Of("#253750") : (inMonth ? Palette.WidgetCardBg : Palette.Of("#1E2128")),
                    BorderBrush = isToday ? Palette.WidgetAccent : Palette.WidgetBorder,
                    BorderThickness = new Thickness(1)
                };
                AutomationProperties.SetName(cell, currentDate.ToString("yyyy年M月d日", Zh));
                cell.Click += delegate { if (onSelectDay != null) onSelectDay(currentDate); };
                grid.Children.Add(cell);
            }
        }

        static string ShortLunarDay(DateTime d)
        {
            string full = RecurrenceCalculator.FormatLunarDate(d);
            if (String.IsNullOrEmpty(full)) return "";
            int monthIdx = full.IndexOf('月');
            if (monthIdx >= 0 && monthIdx + 1 < full.Length)
            {
                string dayPart = full.Substring(monthIdx + 1);
                return dayPart == "初一" ? full.Substring(0, monthIdx + 1) : dayPart;
            }
            return full;
        }
    }
}
