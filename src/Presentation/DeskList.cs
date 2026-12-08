using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Shixu
{
    /// <summary>
    /// 桌面浮窗：与主窗口共享同一条目 ID，勾选后回调主窗口重绘。
    /// 依赖 Layouts/Palette/Labels，不引用 Planner 或复制领域规则。
    /// </summary>
    public sealed class DeskList : Window
    {
        public readonly Grid Page = Layouts.Load("Desk.xaml");

        readonly Agenda agenda;
        readonly Action changed;

        T Find<T>(string name) where T : FrameworkElement { return (T)Page.FindName(name); }

        public DeskList(Agenda agenda, Action changed)
        {
            this.agenda = agenda;
            this.changed = changed;
            Title = "时序 · 桌面清单";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.CanResizeWithGrip;
            Width = 350; Height = 380; MinWidth = 300; MinHeight = 215;
            var area = SystemParameters.WorkArea;
            Left = Math.Max(area.Left, area.Right - Width - 24);
            Top = area.Top + 24;
            Topmost = true;
            ShowActivated = false;
            Content = Page;

            Find<Button>("CloseDesk").Click += delegate { Close(); };
            Find<Border>("Grip").MouseLeftButtonDown += delegate { if (Mouse.LeftButton == MouseButtonState.Pressed) DragMove(); };
            Find<CheckBox>("Pin").Click += delegate { Topmost = Find<CheckBox>("Pin").IsChecked == true; };
            Find<ComboBox>("Scope").SelectionChanged += delegate { Refresh(); };
            Find<CheckBox>("IncludeDone").Click += delegate { Refresh(); };
            Find<Slider>("Transparency").ValueChanged += delegate { SetBackground(); };
            SetBackground();
            Refresh();
        }

        void SetBackground()
        {
            double opacity = 1 - Find<Slider>("Transparency").Value / 100;
            Find<Border>("Surface").Background = new SolidColorBrush(Palette.DeskSurface) { Opacity = opacity };
        }

        public void Refresh()
        {
            var rows = Find<StackPanel>("DeskRows");
            rows.Children.Clear();
            int scope = Find<ComboBox>("Scope").SelectedIndex;
            bool includeDone = Find<CheckBox>("IncludeDone").IsChecked == true;
            var entries = agenda.Items.Where(e => (includeDone || !e.Completed) &&
                (scope == 0 || (scope == 1 ? !e.Unscheduled && e.At.Date == DateTime.Today : e.Unscheduled)))
                .OrderBy(e => e.Completed).ThenBy(e => e.Unscheduled).ThenBy(e => e.At).ThenBy(e => e.Title);

            foreach (var entry in entries)
            {
                var current = entry;
                var label = new StackPanel();
                var title = new TextBlock { Foreground = Brushes.White, Text = current.Title, TextWrapping = TextWrapping.Wrap, FontSize = 15 };
                if (current.Completed) title.TextDecorations = TextDecorations.Strikethrough;
                label.Children.Add(title);
                label.Children.Add(new TextBlock { Text = Labels.DeskMeta(current), FontSize = 12, Foreground = Palette.DeskText });

                var toggle = new CheckBox
                {
                    Content = label,
                    IsChecked = current.Completed,
                    Tag = current.Id,
                    Margin = new Thickness(1, 6, 6, 6),
                    VerticalContentAlignment = VerticalAlignment.Center
                };
                AutomationProperties.SetName(toggle, Labels.ActionPrefix(current) + current.Title);
                toggle.Click += delegate
                {
                    try { agenda.Complete(current.Id, toggle.IsChecked == true, DateTime.Now); }
                    catch (Exception ex) { MessageBox.Show(this, ex.Message, "保存失败"); }
                    changed();
                    Refresh();
                };
                rows.Children.Add(toggle);
            }
            Find<TextBlock>("None").Visibility = rows.Children.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
    }
}
