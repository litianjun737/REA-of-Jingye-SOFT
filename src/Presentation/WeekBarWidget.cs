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
    /// 半透明桌面周历挂件（只读投影条）：
    /// 横向展示本周 7 日（遵循一周起始日偏好）、节假日与日程投影，支持嵌入桌面与透明度调节。
    /// </summary>
    public sealed class WeekBarWidget : Window
    {
        static readonly CultureInfo Zh = CultureInfo.GetCultureInfo("zh-CN");

        public readonly Grid Page = Layouts.Load("WeekBar.xaml");

        readonly Agenda agenda;
        readonly IDisplayPreferenceStore displayStore;
        readonly Action<DateTime> onSelectDay;
        readonly DesktopEmbed embedController;
        readonly WindowSnapGuard snapGuard;
        DateTime anchorDay = DateTime.Today;
        bool initializing = true;

        T Find<T>(string name) where T : FrameworkElement { return (T)Page.FindName(name); }

        public WeekBarWidget(
            Agenda agenda,
            IDisplayPreferenceStore displayStore,
            Action<DateTime> onSelectDay,
            DateTime? initialDay = null)
        {
            this.agenda = agenda;
            this.displayStore = displayStore ?? new InMemoryDisplayPreferenceStore();
            this.onSelectDay = onSelectDay;
            this.embedController = new DesktopEmbed(this);
            this.snapGuard = new WindowSnapGuard(this);
            if (initialDay.HasValue) anchorDay = initialDay.Value.Date;

            Title = "时序 · 桌面周挂件";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.CanResizeWithGrip;
            Width = 780; Height = 190; MinWidth = 620; MinHeight = 155;
            var area = SystemParameters.WorkArea;
            Left = Math.Max(area.Left + 24, area.Left + (area.Width - Width) / 2);
            Top = area.Top + 28;
            ShowActivated = false;
            Content = Page;

            var pref = this.displayStore.Load();
            Find<Slider>("WeekBarTransparency").Value = pref.WeekTransparency;

            Find<Button>("CloseWeekBar").Click += delegate { Close(); };
            WindowSnapGuard.EnableSmoothDrag(this, Find<Border>("WeekBarGrip"));
            Find<Button>("WeekBarPrev").Click += delegate { anchorDay = anchorDay.AddDays(-7); Refresh(); };
            Find<Button>("WeekBarToday").Click += delegate { anchorDay = DateTime.Today; Refresh(); };
            Find<Button>("WeekBarNext").Click += delegate { anchorDay = anchorDay.AddDays(7); Refresh(); };
            Find<Slider>("WeekBarTransparency").ValueChanged += delegate
            {
                SetBackground();
                if (!initializing) PersistTransparency();
            };
            Find<CheckBox>("WeekBarEmbed").Click += delegate
            {
                bool embed = Find<CheckBox>("WeekBarEmbed").IsChecked == true;
                embedController.Apply(embed, false);
            };
            Closed += delegate { embedController.Dispose(); snapGuard.Dispose(); };

            SetBackground();
            initializing = false;
            Refresh();
        }

        void SetBackground()
        {
            double opacity = 1 - Find<Slider>("WeekBarTransparency").Value / 100.0;
            Find<Border>("WeekSurface").Background = new SolidColorBrush(Palette.DeskSurface) { Opacity = opacity };
        }

        void PersistTransparency()
        {
            try
            {
                var p = displayStore.Load();
                p.WeekTransparency = Math.Round(Find<Slider>("WeekBarTransparency").Value);
                displayStore.Save(p);
            }
            catch { }
        }

        public void Refresh()
        {
            var pref = displayStore.Load();
            DateTime start = pref.WeekStartOf(anchorDay);
            DateTime end = start.AddDays(6);
            int weekNum = Zh.Calendar.GetWeekOfYear(
                anchorDay,
                CalendarWeekRule.FirstDay,
                pref.WeekStartsOnSunday ? DayOfWeek.Sunday : DayOfWeek.Monday);

            Find<TextBlock>("WeekBarTitle").Text = anchorDay.ToString("yyyy 年 M 月", Zh) + " · 第 " + weekNum + " 周";
            Find<TextBlock>("WeekBarRange").Text = start.ToString("M.d") + " — " + end.ToString("M.d");

            var grouped = agenda.Items
                .Where(e => !e.Unscheduled && e.At.Date >= start && e.At.Date <= end)
                .OrderBy(e => e.Completed).ThenBy(e => e.At)
                .GroupBy(e => e.At.Date)
                .ToDictionary(g => g.Key, g => g.ToList());

            var grid = Find<System.Windows.Controls.Primitives.UniformGrid>("WeekBarGrid");
            grid.Children.Clear();

            for (int i = 0; i < 7; i++)
            {
                DateTime d = start.AddDays(i);
                bool isToday = d == DateTime.Today;
                string holiday = HolidayCalendar.HolidayName(d);

                var stack = new StackPanel();
                var header = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 5) };
                header.Children.Add(new TextBlock
                {
                    Text = isToday ? "今 " + d.Day : d.ToString("ddd", Zh) + " " + d.Day,
                    FontSize = 12,
                    FontWeight = isToday ? FontWeights.SemiBold : FontWeights.Normal,
                    Foreground = isToday ? Palette.DayDotActive : Palette.ToastText
                });
                if (!String.IsNullOrEmpty(holiday))
                {
                    var hol = new TextBlock
                    {
                        Text = holiday,
                        FontSize = 10,
                        Foreground = Palette.WidgetHoliday,
                        HorizontalAlignment = HorizontalAlignment.Right
                    };
                    DockPanel.SetDock(hol, Dock.Right);
                    header.Children.Insert(0, hol);
                }
                stack.Children.Add(header);

                List<Entry> dayItems;
                if (grouped.TryGetValue(d, out dayItems))
                {
                    foreach (var item in dayItems.Take(3))
                    {
                        var dotBrush = !String.IsNullOrEmpty(item.ColorTag)
                            ? Palette.TagAccent(item.ColorTag)
                            : (item.Important ? Palette.Of("#FF9F0A") : Palette.WidgetAccent);
                        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 1.5, 0, 0) };
                        row.Children.Add(new Border
                        {
                            Width = 5,
                            Height = 5,
                            CornerRadius = new CornerRadius(3),
                            Background = item.Completed ? Palette.Of("#636874") : dotBrush,
                            VerticalAlignment = VerticalAlignment.Center,
                            Margin = new Thickness(0, 0, 4, 0)
                        });
                        var label = new TextBlock
                        {
                            Text = item.At.ToString("HH:mm") + " " + item.Title,
                            FontSize = 11,
                            Foreground = item.Completed ? Palette.Of("#7C8391") : Palette.Of("#E5E7EB"),
                            TextTrimming = TextTrimming.CharacterEllipsis,
                            MaxWidth = 86
                        };
                        if (item.Completed) label.TextDecorations = TextDecorations.Strikethrough;
                        row.Children.Add(label);
                        stack.Children.Add(row);
                    }
                    if (dayItems.Count > 3)
                    {
                        stack.Children.Add(new TextBlock
                        {
                            Text = "+" + (dayItems.Count - 3) + " 项",
                            FontSize = 10,
                            Foreground = Palette.DayDotActive,
                            Margin = new Thickness(9, 2, 0, 0)
                        });
                    }
                }
                else
                {
                    stack.Children.Add(new TextBlock
                    {
                        Text = "无排期",
                        FontSize = 11,
                        Foreground = Palette.Of("#636874"),
                        Margin = new Thickness(0, 6, 0, 0)
                    });
                }

                var currentDate = d;
                var cell = new Button
                {
                    Content = stack,
                    Tag = currentDate,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    VerticalContentAlignment = VerticalAlignment.Top,
                    Padding = new Thickness(7, 6, 7, 5),
                    Margin = new Thickness(2.5, 0, 2.5, 0),
                    Background = isToday ? Palette.Of("#253750") : Palette.WidgetCardBg,
                    BorderBrush = isToday ? Palette.WidgetAccent : Palette.WidgetBorder,
                    BorderThickness = new Thickness(1)
                };
                AutomationProperties.SetName(cell, currentDate.ToString("yyyy年M月d日", Zh));
                cell.Click += delegate { if (onSelectDay != null) onSelectDay(currentDate); };
                grid.Children.Add(cell);
            }
        }
    }
}
