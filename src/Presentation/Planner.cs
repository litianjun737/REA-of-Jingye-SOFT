using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;

namespace Shixu
{
    /// <summary>
    /// 主窗口：负责视图状态、列表渲染与到期轮询。
    /// 编辑交给 EditorDialog，提示交给 Toast，规则与存储都在 Agenda 之后。
    /// </summary>
    public class Planner : Window
    {
        static readonly CultureInfo Zh = CultureInfo.GetCultureInfo("zh-CN");

        readonly Agenda agenda;
        readonly DispatcherTimer timer = new DispatcherTimer();
        public readonly Grid Page;
        DateTime day = DateTime.Today;
        string view = "day";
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
            Page = Layouts.Load("Main.xaml"); Content = Page;
            Find<Button>("DayView").Click += delegate { Pick("day", day); };
            Find<Button>("PendingView").Click += delegate { Pick("pending", day); };
            Find<Button>("DoneView").Click += delegate { Pick("done", day); };
            Find<Button>("Prev").Click += delegate { MoveWeek(-7); };
            Find<Button>("Next").Click += delegate { MoveWeek(7); };
            Find<Button>("Today").Click += delegate { Pick("day", DateTime.Today); };
            Find<Button>("Add").Click += delegate { Edit(null); };
            Find<Button>("EmptyAdd").Click += delegate { Edit(null); };
            Find<Button>("Float").Click += delegate {
                if (desk == null) {
                    desk = new DeskList(agenda, Paint);
                    desk.Closed += delegate { desk = null; };
                    desk.Show();
                } else desk.Activate();
            };
            Find<Button>("Capture").Click += delegate {
                var capture = new CaptureDialog(agenda) { Owner=this };
                if (capture.ShowDialog()==true) Pick("pending",day);
            };
            Find<Button>("Dismiss").Click += delegate { Find<Border>("Notice").Visibility = Visibility.Collapsed; };
            timer.Interval = TimeSpan.FromSeconds(1);
            timer.Tick += delegate { CheckDue(); };
            Loaded += delegate { agenda.EnsureOccurrences(DateTime.Now); Paint(); CheckDue(); timer.Start(); };
            Closed += delegate { timer.Stop(); if(desk!=null) desk.Close(); };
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

        void Paint()
        {
            bool daily = view == "day";
            Find<TextBlock>("Heading").Text = daily ? day.ToString("M月d日 dddd", Zh) : view == "pending" ? "全部待办" : "已完成";
            Find<TextBlock>("MonthLabel").Text = daily ? day.ToString("yyyy 年 MM 月", Zh) : "我的日程簿";
            Find<StackPanel>("WeekPanel").Visibility = daily ? Visibility.Visible : Visibility.Collapsed;
            Find<Button>("DayView").Background = daily ? Palette.NavActive : Palette.Clear;
            Find<Button>("PendingView").Background = view == "pending" ? Palette.NavActive : Palette.Clear;
            Find<Button>("DoneView").Background = view == "done" ? Palette.NavActive : Palette.Clear;
            var all = agenda.Items.ToList();
            if (daily) PaintWeek(all);
            var shown = all.Where(e => daily ? !e.Unscheduled && e.At.Date == day : e.Completed == (view == "done"))
                .OrderBy(e=>e.Unscheduled).ThenBy(e=>e.At).ThenBy(e=>e.Title).ToList();
            Find<TextBlock>("ListTitle").Text = daily ? "当日安排" : view == "pending" ? "待办日程" : "完成记录";
            Find<TextBlock>("Count").Text = daily ? String.Format("{0} 项  ·  已完成 {1} 项",shown.Count,shown.Count(e=>e.Completed)) : shown.Count + " 项";
            var rows = Find<StackPanel>("Rows"); rows.Children.Clear();
            foreach (var e in shown) rows.Children.Add(Row(e,daily));
            Find<StackPanel>("Empty").Visibility = shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            Find<TextBlock>("EmptyText").Text = daily ? "这一天还没有安排" : view == "done" ? "还没有完成记录" : "没有待办日程";
            Find<Button>("EmptyAdd").Visibility=view=="done"?Visibility.Collapsed:Visibility.Visible;
            if(desk!=null) desk.Refresh();
        }

        void PaintWeek(System.Collections.Generic.List<Entry> all)
        {
            var start = day.AddDays(-(((int)day.DayOfWeek + 6) % 7));
            var week = Find<UniformGrid>("Week"); week.Children.Clear();
            DateTime end = start > DateTime.MaxValue.AddDays(-6) ? DateTime.MaxValue.Date : start.AddDays(6);
            Find<TextBlock>("RangeLabel").Text = start.ToString("M.d") + "  —  " + end.ToString("M.d");
            for (var i = 0; i < 7 && i <= (end - start).Days; i++)
            {
                var date = start.AddDays(i);
                bool active = date == day;
                var stack = new StackPanel();
                var weekday = Text(date == DateTime.Today ? "今天" : date.ToString("ddd", Zh), 12, active ? Palette.WeekdayActive : Palette.Weekday);
                var num = Text(date.Day.ToString("00"), 22, active ? Brushes.White : Palette.DayNumber);
                weekday.HorizontalAlignment = num.HorizontalAlignment = HorizontalAlignment.Center;
                stack.Children.Add(weekday); stack.Children.Add(num);
                stack.Children.Add(new Border { Height=3, Width=12, CornerRadius=new CornerRadius(2), Margin=new Thickness(0,3,0,0),
                    Background=all.Any(e=>e.At.Date==date) ? (active?Palette.DayDotActive:Palette.DayDot) : Palette.Clear });
                var choose = new Button { Content=stack, Background=active?Palette.Accent:Palette.DayCell, Padding=new Thickness(3,7,3,5), Margin=new Thickness(0,0,4,0) };
                AutomationProperties.SetName(choose,date.ToString("D", Zh));
                choose.Click += delegate { Pick("day", date); };
                week.Children.Add(choose);
            }
        }

        FrameworkElement Row(Entry e,bool daily)
        {
            var grid = new Grid { Margin=new Thickness(0,5,0,5) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width=GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width=new GridLength(daily?70:105) });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            var check = new CheckBox { IsChecked=e.Completed, VerticalAlignment=VerticalAlignment.Center, Margin=new Thickness(5,0,14,0) };
            AutomationProperties.SetName(check,(e.Completed?"恢复待办 ":"标记完成 ")+e.Title);
            check.ToolTip=e.Completed?"恢复待办":"标记完成";
            check.Click += delegate {
                try { agenda.Complete(e.Id,check.IsChecked==true); }
                catch(Exception ex) { Warn(ex.Message); }
                Paint();
            };
            grid.Children.Add(check);
            var stamp=Text(e.Unscheduled?"未排期":e.At.ToString(daily?"HH:mm":"MM/dd HH:mm"),daily?18:14,Palette.Stamp);
            stamp.FontFamily=new FontFamily("Consolas, Microsoft YaHei UI");
            Grid.SetColumn(stamp,1);grid.Children.Add(stamp);
            var details=new StackPanel();
            var title=Text(e.Title,16,e.Completed?Palette.Done:e.Skipped?Palette.Skipped:Palette.Ink);
            if(e.Completed) title.TextDecorations=TextDecorations.Strikethrough;
            title.TextTrimming=TextTrimming.CharacterEllipsis; details.Children.Add(title);
            details.Children.Add(Text(Labels.Status(e),12,Palette.Muted));
            var edit=new Button {Content=details, HorizontalContentAlignment=HorizontalAlignment.Stretch,Padding=new Thickness(8,5,8,5),ToolTip="编辑日程"};
            edit.Click+=delegate { Edit(e); }; AutomationProperties.SetName(edit,"编辑 "+e.Title);
            Grid.SetColumn(edit,2);grid.Children.Add(edit);
            return new Border {Child=grid,BorderBrush=Palette.Divider,BorderThickness=new Thickness(0,0,0,1)};
        }

        void Warn(string message)
        {
            Find<TextBlock>("NoticeText").Text=message;
            Find<Border>("Notice").Visibility=Visibility.Visible;
        }

        void CheckDue()
        {
            if (lastDay != DateTime.Today)
            {
                if(day==lastDay) day=DateTime.Today;
                lastDay=DateTime.Today; agenda.EnsureOccurrences(DateTime.Now); Paint();
            }
            string shown = null;
            try
            {
                agenda.DeliverDue(DateTime.Now, due =>
                {
                    string message = "日程提醒  ·  " + String.Join("、", due.Select(e => e.Title));
                    Toast.Show(message);
                    shown = message;
                });
                if (shown == null) return;
                Warn(shown);
                Paint();
                System.Media.SystemSounds.Asterisk.Play();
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
            var dialog = new EditorDialog(agenda, existing, basis, DateTime.Now, Page.Resources);
            if (dialog.ShowDialog(this))
            {
                agenda.EnsureOccurrences(DateTime.Now);
                Pick(dialog.SavedScheduled ? "day" : existing != null && existing.Completed ? "done" : "pending", dialog.SavedAt);
            }
            else if (dialog.Stopped)
            {
                agenda.EnsureOccurrences(DateTime.Now);
                Pick("pending", DateTime.Today);
            }
        }
    }
}
