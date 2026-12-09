using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Shixu
{
    /// <summary>
    /// 独立「云游」浮窗：可按全部分类或单一分类悬浮展示，共享同一条目 ID。
    /// 彻底移除底部常驻透明度滑块，透明度与置顶收进右上角 ⋮ 按需浮层，支持吸顶自动收起与防最大化。
    /// </summary>
    public sealed class DeskList : Window
    {
        const double DockSnapThreshold = 12;
        const double DockUndockThreshold = 18;
        const double CollapsedHeight = 22;

        public readonly Grid Page = Layouts.Load("Desk.xaml");

        readonly Agenda agenda;
        readonly Action changed;
        readonly IDisplayPreferenceStore displayStore;
        readonly WindowSnapGuard snapGuard;
        readonly DispatcherTimer collapseTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(320) };
        bool initializing = true;
        bool deskTimeDismissed;
        string deskLastMatchedPhrase = "";
        bool autoHideAtTop = true;
        EntrySortMode sortMode = EntrySortMode.ByTime;
        string categoryScope = "";
        bool isDockedTop;
        bool isCollapsed;
        double expandedHeight = DisplayPreference.DefaultDeskHeight;

        public bool IsDockedTop { get { return isDockedTop; } }
        public bool IsCollapsed { get { return isCollapsed; } }

        T Find<T>(string name) where T : FrameworkElement { return (T)Page.FindName(name); }

        public DeskList(Agenda agenda, Action changed, IDisplayPreferenceStore displayStore = null, string categoryScope = "")
        {
            this.agenda = agenda;
            this.changed = changed;
            this.displayStore = displayStore ?? new InMemoryDisplayPreferenceStore();
            this.categoryScope = (categoryScope ?? "").Trim();
            this.snapGuard = new WindowSnapGuard(this);
            Title = String.IsNullOrEmpty(this.categoryScope) ? "时序 · 云游清单" : "时序 · " + this.categoryScope;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.CanResizeWithGrip;
            MinWidth = DisplayPreference.MinDeskWidth;
            MaxWidth = DisplayPreference.MaxDeskWidth;
            MinHeight = CollapsedHeight;
            MaxHeight = Math.Max(DisplayPreference.MinDeskHeight, Math.Min(DisplayPreference.MaxDeskHeight, SystemParameters.WorkArea.Height - 40));
            ShowActivated = false;
            Content = Page;

            var pref = this.displayStore.Load();
            autoHideAtTop = pref.DeskAutoHideAtTop;
            sortMode = pref.SortMode;
            expandedHeight = Math.Max(DisplayPreference.MinDeskHeight, Math.Min(pref.DeskHeight, MaxHeight));
            ApplyGeometry(pref);
            Topmost = pref.DeskPin;
            Find<CheckBox>("Pin").IsChecked = pref.DeskPin;
            Find<Slider>("Transparency").Value = pref.DeskTransparency;
            SyncScopeTitle();

            collapseTimer.Tick += delegate
            {
                collapseTimer.Stop();
                if (isDockedTop && autoHideAtTop && !IsMouseOver && !Find<TextBox>("DeskQuickInput").IsKeyboardFocusWithin)
                    CollapseDocked();
            };

            Find<Button>("CloseDesk").Click += delegate { Close(); };
            Find<Button>("DeskMenuButton").Click += delegate
            {
                var popup = Find<Popup>("DeskMenuPopup");
                popup.PlacementTarget = Find<Button>("DeskMenuButton");
                popup.IsOpen = !popup.IsOpen;
            };
            WindowSnapGuard.EnableSmoothDrag(
                this,
                Find<Border>("Grip"),
                delegate
                {
                    collapseTimer.Stop();
                    if (isCollapsed) ExpandDocked();
                },
                delegate
                {
                    if (WindowState == WindowState.Maximized) WindowState = WindowState.Normal;
                    CheckTopDock();
                    PersistDeskState(true);
                });
            Find<Border>("DockedStrip").MouseEnter += delegate { collapseTimer.Stop(); ExpandDocked(); };
            MouseEnter += delegate { collapseTimer.Stop(); if (isCollapsed) ExpandDocked(); };
            MouseLeave += delegate
            {
                if (isDockedTop && autoHideAtTop && !isCollapsed)
                {
                    collapseTimer.Stop();
                    collapseTimer.Start();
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
            SizeChanged += delegate
            {
                if (!initializing && !isCollapsed && WindowState == WindowState.Normal
                    && ActualHeight >= DisplayPreference.MinDeskHeight && ActualHeight <= MaxHeight)
                    expandedHeight = ActualHeight;
            };
            Closed += delegate
            {
                collapseTimer.Stop();
                snapGuard.Dispose();
                PersistDeskState(IsLoaded);
            };
            WireDeskQuickCapture();
            SetBackground();
            initializing = false;
            CheckTopDock();
            Refresh();
        }

        public void SetCategoryScope(string scopeCategory)
        {
            categoryScope = (scopeCategory ?? "").Trim();
            SyncScopeTitle();
            Refresh();
        }

        void SyncScopeTitle()
        {
            string label = String.IsNullOrEmpty(categoryScope) ? "云游清单" : "云游 · " + categoryScope;
            Find<TextBlock>("DeskHeaderTitle").Text = label;
            Find<TextBlock>("DockedTitle").Text = label;
            Title = "时序 · " + label;
        }

        public void ApplyPreference(DisplayPreference pref)
        {
            if (pref == null) return;
            initializing = true;
            try
            {
                autoHideAtTop = pref.DeskAutoHideAtTop;
                sortMode = pref.SortMode;
                if (!autoHideAtTop && isCollapsed) ExpandDocked();
                if (!pref.DeskHasPosition)
                {
                    isDockedTop = false;
                    if (isCollapsed) ExpandDocked();
                    ApplyGeometry(pref);
                }
                Find<Slider>("Transparency").Value = pref.DeskTransparency;
                SetBackground();
            }
            finally { initializing = false; }
            Refresh();
        }

        public void CheckTopDock()
        {
            var area = SystemParameters.WorkArea;
            if (Top <= area.Top + DockSnapThreshold)
            {
                Top = area.Top;
                isDockedTop = autoHideAtTop;
            }
            else if (Top > area.Top + DockUndockThreshold)
            {
                isDockedTop = false;
                if (isCollapsed) ExpandDocked();
            }
        }

        public void CollapseDocked()
        {
            if (!isDockedTop || !autoHideAtTop || isCollapsed) return;
            if (Height >= DisplayPreference.MinDeskHeight && Height <= MaxHeight) expandedHeight = Height;
            isCollapsed = true;
            Find<Border>("Surface").Visibility = Visibility.Collapsed;
            Find<Border>("DockedStrip").Visibility = Visibility.Visible;
            ResizeMode = ResizeMode.NoResize;
            Height = CollapsedHeight;
            Top = SystemParameters.WorkArea.Top;
        }

        public void ExpandDocked()
        {
            if (!isCollapsed) return;
            isCollapsed = false;
            Find<Border>("DockedStrip").Visibility = Visibility.Collapsed;
            Find<Border>("Surface").Visibility = Visibility.Visible;
            ResizeMode = ResizeMode.CanResizeWithGrip;
            Height = Math.Max(DisplayPreference.MinDeskHeight, Math.Min(expandedHeight, MaxHeight));
            if (isDockedTop) Top = SystemParameters.WorkArea.Top;
        }

        void ApplyGeometry(DisplayPreference pref)
        {
            var area = SystemParameters.WorkArea;
            double maxAllowedHeight = Math.Max(DisplayPreference.MinDeskHeight, Math.Min(DisplayPreference.MaxDeskHeight, area.Height - 40));
            MaxHeight = maxAllowedHeight;
            Width = Math.Min(Math.Max(pref.DeskWidth, DisplayPreference.MinDeskWidth), DisplayPreference.MaxDeskWidth);
            expandedHeight = Math.Min(Math.Max(pref.DeskHeight, DisplayPreference.MinDeskHeight), maxAllowedHeight);
            Height = expandedHeight;
            if (pref.DeskHasPosition)
            {
                Left = Math.Max(area.Left, Math.Min(pref.DeskLeft, area.Right - Width));
                Top = Math.Max(area.Top, Math.Min(pref.DeskTop, area.Bottom - Height));
            }
            else
            {
                Left = Math.Max(area.Left, area.Right - Width - 28);
                Top = area.Top + 28;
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
                if (includePosition && WindowState == WindowState.Normal)
                {
                    double w = ActualWidth >= DisplayPreference.MinDeskWidth && ActualWidth <= DisplayPreference.MaxDeskWidth ? ActualWidth : Width;
                    double h = isCollapsed
                        ? expandedHeight
                        : (ActualHeight >= DisplayPreference.MinDeskHeight && ActualHeight <= MaxHeight ? ActualHeight : expandedHeight);
                    if (w >= DisplayPreference.MinDeskWidth && w <= DisplayPreference.MaxDeskWidth
                        && h >= DisplayPreference.MinDeskHeight && h <= DisplayPreference.MaxDeskHeight)
                    {
                        current.DeskHasPosition = true;
                        current.DeskLeft = Left;
                        current.DeskTop = Top;
                        current.DeskWidth = w;
                        current.DeskHeight = h;
                    }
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
            var capsule = Find<Border>("DeskQuickCapsule");
            if (!deskTimeDismissed && parsed.HasTime)
            {
                Find<TextBlock>("DeskQuickCapsuleText").Text = "⏰ " + NaturalTimeParser.FormatCapsule(parsed.At, now);
                capsule.Visibility = Visibility.Visible;
            }
            else
            {
                capsule.Visibility = Visibility.Collapsed;
            }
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
            string cat = String.IsNullOrEmpty(categoryScope) ? Entry.DefaultCategory : categoryScope;
            try
            {
                agenda.Save(
                    null,
                    title,
                    useTime ? parsed.At : DateTime.MinValue,
                    useTime,
                    !useTime,
                    null,
                    cat,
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
            double val = Find<Slider>("Transparency").Value;
            double opacity = 1 - val / 100;
            Find<Border>("Surface").Background = Palette.CreateHubSurfaceBrush(val);
            Find<Border>("DockedStrip").Background = new SolidColorBrush(Palette.HubSurfaceTop) { Opacity = Math.Min(0.94, opacity + 0.12) };
            Find<TextBlock>("DeskTransparencyLabel").Text = Math.Round(val).ToString(CultureInfo.InvariantCulture) + "%";
        }

        public void Refresh()
        {
            var rows = Find<StackPanel>("DeskRows");
            rows.Children.Clear();
            int scope = Find<ComboBox>("Scope").SelectedIndex;
            bool includeDone = Find<CheckBox>("IncludeDone").IsChecked == true;
            var filtered = agenda.Items.Where(e =>
                (includeDone || !e.Completed)
                && (String.IsNullOrEmpty(categoryScope) || String.Equals(e.EffectiveCategory, categoryScope, StringComparison.Ordinal))
                && (scope == 0 || (scope == 1 ? !e.Unscheduled && e.At.Date == DateTime.Today : e.Unscheduled)));
            var entries = new DisplayPreference { SortMode = sortMode }.SortEntries(filtered, true);

            foreach (var entry in entries)
            {
                var current = entry;
                var rowBox = new DockPanel { LastChildFill = true };
                if (!String.IsNullOrEmpty(current.ColorTag) && !current.Completed)
                {
                    var bar = new Border
                    {
                        Width = 3,
                        Height = 16,
                        CornerRadius = new CornerRadius(1.5),
                        Margin = new Thickness(0, 0, 6, 0),
                        VerticalAlignment = VerticalAlignment.Center,
                        Background = Palette.TagAccent(current.ColorTag)
                    };
                    DockPanel.SetDock(bar, Dock.Left);
                    rowBox.Children.Add(bar);
                }
                var titleText = (current.Important && !current.Completed ? "★ " : "") + current.Title;
                var title = new TextBlock
                {
                    Foreground = current.Completed ? Palette.HubTextDone : Palette.HubText,
                    Text = titleText,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    FontSize = 13.5,
                    VerticalAlignment = VerticalAlignment.Center
                };
                rowBox.Children.Add(title);

                var toggle = new CheckBox
                {
                    Content = rowBox,
                    IsChecked = current.Completed,
                    Tag = current.Id,
                    Opacity = current.Completed ? 0.62 : 0.94,
                    Margin = new Thickness(2, 4, 4, 4),
                    VerticalContentAlignment = VerticalAlignment.Center,
                    ToolTip = Labels.DeskMeta(current)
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
