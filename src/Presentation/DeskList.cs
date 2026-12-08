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
        readonly IDisplayPreferenceStore displayStore;
        bool initializing = true;
        bool deskTimeDismissed;
        string deskLastMatchedPhrase = "";

        T Find<T>(string name) where T : FrameworkElement { return (T)Page.FindName(name); }

        public DeskList(Agenda agenda, Action changed, IDisplayPreferenceStore displayStore = null)
        {
            this.agenda = agenda;
            this.changed = changed;
            this.displayStore = displayStore ?? new InMemoryDisplayPreferenceStore();
            Title = "时序 · 桌面清单";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.CanResizeWithGrip;
            MinWidth = 300; MinHeight = 215;
            ShowActivated = false;
            Content = Page;

            var pref = this.displayStore.Load();
            ApplyGeometry(pref);
            Topmost = pref.DeskPin;
            Find<CheckBox>("Pin").IsChecked = pref.DeskPin;
            Find<Slider>("Transparency").Value = pref.DeskTransparency;

            Find<Button>("CloseDesk").Click += delegate { Close(); };
            Find<Border>("Grip").MouseLeftButtonDown += delegate
            {
                if (Mouse.LeftButton == MouseButtonState.Pressed)
                {
                    DragMove();
                    PersistDeskState(true);
                }
            };
            Find<CheckBox>("Pin").Click += delegate
            {
                Topmost = Find<CheckBox>("Pin").IsChecked == true;
                PersistDeskState(false);
            };
            Find<ComboBox>("Scope").SelectionChanged += delegate { Refresh(); };
            Find<CheckBox>("IncludeDone").Click += delegate { Refresh(); };
            Find<Slider>("Transparency").ValueChanged += delegate
            {
                SetBackground();
                if (!initializing) PersistDeskState(false);
            };
            Closed += delegate { PersistDeskState(IsLoaded); };
            WireDeskQuickCapture();
            SetBackground();
            initializing = false;
            Refresh();
        }

        public void ApplyPreference(DisplayPreference pref)
        {
            if (pref == null) return;
            initializing = true;
            try
            {
                if (!pref.DeskHasPosition) ApplyGeometry(pref);
                Find<Slider>("Transparency").Value = pref.DeskTransparency;
                SetBackground();
            }
            finally { initializing = false; }
            Refresh();
        }

        void ApplyGeometry(DisplayPreference pref)
        {
            var area = SystemParameters.WorkArea;
            Width = Math.Min(Math.Max(pref.DeskWidth, 300), Math.Max(300, area.Width));
            Height = Math.Min(Math.Max(pref.DeskHeight, 215), Math.Max(215, area.Height));
            if (pref.DeskHasPosition)
            {
                Left = Math.Max(area.Left, Math.Min(pref.DeskLeft, area.Right - Width));
                Top = Math.Max(area.Top, Math.Min(pref.DeskTop, area.Bottom - Height));
            }
            else
            {
                Left = Math.Max(area.Left, area.Right - Width - 24);
                Top = area.Top + 24;
            }
        }

        void PersistDeskState(bool includePosition)
        {
            if (displayStore == null) return;
            try
            {
                var current = displayStore.Load();
                current.DeskPin = Topmost;
                current.DeskTransparency = Math.Round(Find<Slider>("Transparency").Value);
                if (includePosition)
                {
                    current.DeskHasPosition = true;
                    current.DeskLeft = Left;
                    current.DeskTop = Top;
                    current.DeskWidth = ActualWidth >= 300 ? ActualWidth : Width;
                    current.DeskHeight = ActualHeight >= 215 ? ActualHeight : Height;
                }
                displayStore.Save(current);
            }
            catch { }
        }

        void WireDeskQuickCapture()
        {
            var input = Find<TextBox>("DeskQuickInput");
            input.TextChanged += delegate
            {
                Find<TextBlock>("DeskQuickPlaceholder").Visibility = String.IsNullOrEmpty(input.Text) ? Visibility.Visible : Visibility.Collapsed;
                UpdateDeskQuickPreview();
            };
            input.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key == Key.Enter)
                {
                    SubmitDeskQuickCapture();
                    e.Handled = true;
                }
            };
            Find<Button>("DeskQuickAdd").Click += delegate { SubmitDeskQuickCapture(); };
            Find<Button>("DeskClearTime").Click += delegate
            {
                deskTimeDismissed = true;
                UpdateDeskQuickPreview();
            };
        }

        void UpdateDeskQuickPreview()
        {
            var now = DateTime.Now;
            var parsed = NaturalTimeParser.Parse(Find<TextBox>("DeskQuickInput").Text, now);
            if (!String.Equals(parsed.MatchedPhrase, deskLastMatchedPhrase, StringComparison.Ordinal))
            {
                deskLastMatchedPhrase = parsed.MatchedPhrase;
                if (!String.IsNullOrEmpty(parsed.MatchedPhrase)) deskTimeDismissed = false;
            }
            bool show = !deskTimeDismissed && parsed.HasTime;
            Find<Border>("DeskQuickCapsule").Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (show)
                Find<TextBlock>("DeskQuickCapsuleText").Text = "⏰ " + NaturalTimeParser.FormatCapsule(parsed.At, now);
        }

        void SubmitDeskQuickCapture()
        {
            var input = Find<TextBox>("DeskQuickInput");
            var raw = (input.Text ?? "").Trim();
            if (raw.Length == 0) return;

            var now = DateTime.Now;
            var parsed = NaturalTimeParser.Parse(raw, now);
            bool useTime = !deskTimeDismissed && parsed.HasTime;
            string title = useTime || parsed.SuggestedImportant ? parsed.Title : raw;
            if (String.IsNullOrWhiteSpace(title)) title = raw;
            try
            {
                agenda.Save(
                    null,
                    title,
                    useTime ? parsed.At : DateTime.MinValue,
                    useTime,
                    !useTime,
                    null,
                    Entry.DefaultCategory,
                    parsed.SuggestedImportant,
                    "");
                input.Text = "";
                deskTimeDismissed = false;
                deskLastMatchedPhrase = "";
                UpdateDeskQuickPreview();
                changed();
                Refresh();
                input.Focus();
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "保存失败"); }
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
                var rowBox = new DockPanel { LastChildFill = true };
                if (!String.IsNullOrEmpty(current.ColorTag) && !current.Completed)
                {
                    var bar = new Border
                    {
                        Width = 4,
                        CornerRadius = new CornerRadius(2),
                        Margin = new Thickness(0, 2, 7, 2),
                        Background = Palette.TagAccent(current.ColorTag)
                    };
                    DockPanel.SetDock(bar, Dock.Left);
                    rowBox.Children.Add(bar);
                }
                var label = new StackPanel();
                var titleText = (current.Important ? "★ " : "") + current.Title;
                var title = new TextBlock { Foreground = Brushes.White, Text = titleText, TextWrapping = TextWrapping.Wrap, FontSize = 15 };
                if (current.Completed) title.TextDecorations = TextDecorations.Strikethrough;
                label.Children.Add(title);
                label.Children.Add(new TextBlock { Text = Labels.DeskMeta(current), FontSize = 12, Foreground = Palette.DeskText, TextWrapping = TextWrapping.Wrap });
                rowBox.Children.Add(label);

                var toggle = new CheckBox
                {
                    Content = rowBox,
                    IsChecked = current.Completed,
                    Tag = current.Id,
                    Margin = new Thickness(1, 6, 6, 6),
                    VerticalContentAlignment = VerticalAlignment.Center,
                    ToolTip = Labels.ReminderSummary(current, DateTime.Now)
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
