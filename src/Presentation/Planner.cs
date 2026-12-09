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
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Shixu
{
    /// <summary>
    /// 「时序」深冷蓝半透明竖条主控台：
    /// 左侧外挂分类书签耳标，顶/底极简线框图标按需唤出日历、时间轴、搜索、提取、外观透明度与设置。
    /// 彻底移除常驻透明度滑块；所有复杂功能均委托给独立协作器/子窗，保持高内聚低耦合。
    /// </summary>
    public class Planner : Window
    {
        const double TabGutterWidth = 88;
        const double DefaultPanelWidth = 356;
        const double CollapsedHeight = 36;
        static readonly CultureInfo Zh = CultureInfo.GetCultureInfo("zh-CN");

        readonly Agenda agenda;
        readonly IReminderPolicyStore policyStore;
        readonly IDisplayPreferenceStore displayStore;
        readonly GlobalHotkeys hotkeys;
        readonly DesktopEmbed desktopEmbed;
        readonly WindowSnapGuard snapGuard;
        readonly AgendaRowBuilder rowBuilder;
        readonly QuickCaptureController quickCapture;
        readonly DispatcherTimer timer = new DispatcherTimer();
        public readonly Grid Page;

        ReminderPolicy policy;
        DisplayPreference displayPref;
        string selectedCategory = ""; // "" 表示「全部」
        string viewMode = "list";     // "list" | "reminders" | "day"
        DateTime filterDay = DateTime.Today;
        string searchQuery = "";
        bool updatingPopups;
        bool isCollapsed;
        double expandedHeight;

        DeskList desk;
        MonthCalendarWidget monthWidget;
        WeekBarWidget weekWidget;
        TimelineWindow timelineWindow;
        TrayHost tray;
        bool exitingApp;
        DateTime lastDay = DateTime.Today;

        public bool IsCollapsed { get { return isCollapsed; } }

        T Find<T>(string name) where T : FrameworkElement { return (T)Page.FindName(name); }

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
            this.snapGuard = new WindowSnapGuard(this);

            Title = "时序 · 桌面日程主控台";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.CanResizeWithGrip;
            MinWidth = TabGutterWidth + 300;
            MaxWidth = TabGutterWidth + 520;
            MinHeight = CollapsedHeight;

            var area = SystemParameters.WorkArea;
            double maxAllowedHeight = Math.Max(420, Math.Min(860, area.Height - 36));
            MaxHeight = maxAllowedHeight;
            Width = TabGutterWidth + DefaultPanelWidth;
            expandedHeight = Math.Min(700, maxAllowedHeight);
            Height = expandedHeight;
            Left = Math.Max(area.Left, area.Right - Width - 22);
            Top = area.Top + 18;

            Topmost = !displayPref.EmbedOnDesktop && displayPref.MainTopmost;
            Language = XmlLanguage.GetLanguage("zh-CN");
            Page = Layouts.Load("Main.xaml");
            Content = Page;

            this.rowBuilder = new AgendaRowBuilder(ToggleEntryCompleted, Edit, ToggleMemberCompleted, UndoCompletionRecord);
            this.quickCapture = new QuickCaptureController(
                Page,
                agenda,
                delegate { return selectedCategory; },
                Warn,
                delegate { Paint(); });

            WireTopAndBottomActions();
            WirePopups();
            WindowSnapGuard.EnableSmoothDrag(this, Find<Border>("TopGrip"), null, delegate
            {
                if (WindowState == WindowState.Maximized) WindowState = WindowState.Normal;
            });

            PreviewKeyDown += OnWindowShortcut;
            ApplySurfaceVisuals();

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
                snapGuard.Dispose();
                if (tray != null) { tray.Dispose(); tray = null; }
                if (desk != null) desk.Close();
                if (monthWidget != null) monthWidget.Close();
                if (weekWidget != null) weekWidget.Close();
                if (timelineWindow != null) timelineWindow.Close();
            };
            Paint();
        }

        void WireTopAndBottomActions()
        {
            Find<Button>("ReminderBellButton").Click += delegate
            {
                viewMode = viewMode == "reminders" ? "list" : "reminders";
                Paint(false);
            };
            Find<Button>("BackupMenuButton").Click += delegate { OpenAppearancePopup(Find<Button>("BackupMenuButton")); };
            Find<Button>("MainMenuButton").Click += delegate { OpenAppearancePopup(Find<Button>("MainMenuButton")); };
            Find<Button>("CollapseToggleButton").Click += delegate { ToggleCollapse(); };
            Find<Button>("CalendarHubButton").Click += delegate { OpenMonthWidget(); };
            Find<Button>("CategoryMoreButton").Click += delegate { OpenCategoryMorePopup(); };

            Find<Button>("Dismiss").Click += delegate { Find<Border>("Notice").Visibility = Visibility.Collapsed; };
            Find<Button>("EmptyAdd").Click += delegate { quickCapture.ExpandAndFocus(); };

            // 搜索条按需显隐
            var searchInput = Find<TextBox>("SearchInput");
            searchInput.TextChanged += delegate
            {
                searchQuery = searchInput.Text ?? "";
                Find<TextBlock>("SearchPlaceholder").Visibility = String.IsNullOrEmpty(searchQuery) ? Visibility.Visible : Visibility.Collapsed;
                Paint(false);
            };
            Find<Button>("ClearSearchButton").Click += delegate
            {
                searchInput.Text = "";
                Find<Border>("SearchBar").Visibility = Visibility.Collapsed;
                Paint(false);
            };

            // 底部左侧 3 枚视图图标
            Find<Button>("RemindersViewButton").Click += delegate
            {
                viewMode = viewMode == "reminders" ? "list" : "reminders";
                Paint(false);
            };
            Find<Button>("HistoryTimelineButton").Click += delegate { OpenTimelineWindow(0); };
            Find<Button>("SearchToggleButton").Click += delegate { ToggleSearchBar(); };

            // 底部右侧 4 枚工具图标：+ 完整新建 / 文本提取 / 周挂件 / ⋮ 透明度与更多
            Find<Button>("Add").Click += delegate { Edit(null); };
            Find<Button>("Capture").Click += delegate
            {
                var capture = new CaptureDialog(agenda, selectedCategory) { Owner = this };
                if (capture.ShowDialog() == true) Paint();
            };
            Find<Button>("WeekWidget").Click += delegate { OpenWeekWidget(); };
            Find<Button>("MoreToolsButton").Click += delegate { OpenAppearancePopup(Find<Button>("MoreToolsButton")); };
        }

        void WirePopups()
        {
            // 按需外观与透明度浮层
            var slider = Find<Slider>("MainTransparencySlider");
            slider.ValueChanged += delegate
            {
                Find<TextBlock>("MainTransparencyValue").Text = Math.Round(slider.Value).ToString(CultureInfo.InvariantCulture) + "%";
                if (updatingPopups) return;
                displayPref.MainTransparency = Math.Round(slider.Value);
                displayPref = displayPref.Normalize();
                ApplySurfaceVisuals();
                try { displayStore.Save(displayPref); } catch { }
            };

            var embedCheck = Find<CheckBox>("EmbedMenuCheck");
            embedCheck.Click += delegate { ToggleEmbedDesktop(); };

            var topCheck = Find<CheckBox>("TopmostMenuCheck");
            topCheck.Click += delegate
            {
                var next = displayStore.Load();
                next.MainTopmost = topCheck.IsChecked == true;
                if (next.MainTopmost) next.EmbedOnDesktop = false;
                next = next.Normalize();
                displayStore.Save(next);
                ApplyDisplayPreference(next);
            };

            var lockCheck = Find<CheckBox>("LockMenuCheck");
            lockCheck.Click += delegate
            {
                var next = displayStore.Load();
                next.LockMainWindow = lockCheck.IsChecked == true;
                next = next.Normalize();
                displayStore.Save(next);
                ApplyDisplayPreference(next);
            };

            Find<Button>("MenuReminderSettings").Click += delegate
            {
                Find<Popup>("AppearancePopup").IsOpen = false;
                OpenReminderSettings();
            };
            Find<Button>("MenuDisplaySettings").Click += delegate
            {
                Find<Popup>("AppearancePopup").IsOpen = false;
                OpenDisplaySettings();
            };
            Find<Button>("MenuExportBackup").Click += delegate
            {
                Find<Popup>("AppearancePopup").IsOpen = false;
                BackupController.ExportDialog(this, agenda, Warn);
            };
            Find<Button>("MenuImportBackup").Click += delegate
            {
                Find<Popup>("AppearancePopup").IsOpen = false;
                if (BackupController.ImportDialog(this, agenda, Warn)) Paint();
            };
            Find<Button>("MenuExitApp").Click += delegate
            {
                Find<Popup>("AppearancePopup").IsOpen = false;
                ExitApplication();
            };

            // 分类更多操作浮层（排序、已完成效果、云游、清理已完成）
            Find<Button>("SortByTimeItem").Click += delegate { SetSortMode(EntrySortMode.ByTime); };
            Find<Button>("SortByImpItem").Click += delegate { SetSortMode(EntrySortMode.ByImportance); };
            Find<Button>("SortByTitleItem").Click += delegate { SetSortMode(EntrySortMode.ByTitle); };
            Find<Button>("EffectSinkItem").Click += delegate { SetCompletedEffect(CompletedDisplayMode.SinkBottom); };
            Find<Button>("EffectStrikeItem").Click += delegate { SetCompletedEffect(CompletedDisplayMode.Strikethrough); };
            Find<Button>("EffectHideItem").Click += delegate { SetCompletedEffect(CompletedDisplayMode.Hide); };
            Find<Button>("CloudWanderItem").Click += delegate
            {
                Find<Popup>("CategoryMorePopup").IsOpen = false;
                OpenDeskWidget(selectedCategory);
            };
            Find<Button>("DeleteCompletedItem").Click += delegate
            {
                Find<Popup>("CategoryMorePopup").IsOpen = false;
                ClearCompletedInCurrentCategory();
            };

            // 新建分类书签浮层
            var newCatInput = Find<TextBox>("NewCategoryInput");
            Action submitNewCat = delegate
            {
                string cat = (newCatInput.Text ?? "").Trim();
                if (cat.Length == 0) return;
                if (cat.Length > 40) cat = cat.Substring(0, 40);
                var next = displayStore.Load();
                if (!next.PinnedCategories.Contains(cat)) next.PinnedCategories.Add(cat);
                next = next.Normalize();
                displayStore.Save(next);
                displayPref = next;
                selectedCategory = cat;
                viewMode = "list";
                newCatInput.Text = "";
                Find<Popup>("AddCategoryPopup").IsOpen = false;
                Paint(false);
            };
            Find<Button>("ConfirmNewCategoryButton").Click += delegate { submitNewCat(); };
            newCatInput.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Enter) { submitNewCat(); e.Handled = true; }
            };
        }

        void OpenAppearancePopup(UIElement anchor)
        {
            updatingPopups = true;
            try
            {
                Find<Slider>("MainTransparencySlider").Value = displayPref.MainTransparency;
                Find<TextBlock>("MainTransparencyValue").Text = Math.Round(displayPref.MainTransparency).ToString(CultureInfo.InvariantCulture) + "%";
                Find<CheckBox>("EmbedMenuCheck").IsChecked = displayPref.EmbedOnDesktop;
                Find<CheckBox>("TopmostMenuCheck").IsChecked = !displayPref.EmbedOnDesktop && displayPref.MainTopmost;
                Find<CheckBox>("LockMenuCheck").IsChecked = displayPref.LockMainWindow;
            }
            finally { updatingPopups = false; }
            var popup = Find<Popup>("AppearancePopup");
            popup.PlacementTarget = anchor;
            popup.Placement = anchor == Find<Button>("MoreToolsButton") ? PlacementMode.Top : PlacementMode.Bottom;
            popup.IsOpen = !popup.IsOpen;
        }

        void OpenCategoryMorePopup()
        {
            Find<Button>("SortByTimeItem").Content = (displayPref.SortMode == EntrySortMode.ByTime ? "✓ " : "   ") + "按时间排序";
            Find<Button>("SortByImpItem").Content = (displayPref.SortMode == EntrySortMode.ByImportance ? "✓ " : "   ") + "按重要度排序";
            Find<Button>("SortByTitleItem").Content = (displayPref.SortMode == EntrySortMode.ByTitle ? "✓ " : "   ") + "按标题排序";
            Find<Button>("EffectSinkItem").Content = (displayPref.CompletedEffect == CompletedDisplayMode.SinkBottom ? "✓ " : "   ") + "柔灰沉底";
            Find<Button>("EffectStrikeItem").Content = (displayPref.CompletedEffect == CompletedDisplayMode.Strikethrough ? "✓ " : "   ") + "保留划线";
            Find<Button>("EffectHideItem").Content = (displayPref.CompletedEffect == CompletedDisplayMode.Hide ? "✓ " : "   ") + "隐藏已完成";
            var popup = Find<Popup>("CategoryMorePopup");
            popup.PlacementTarget = Find<Button>("CategoryMoreButton");
            popup.IsOpen = !popup.IsOpen;
        }

        void SetSortMode(EntrySortMode mode)
        {
            Find<Popup>("CategoryMorePopup").IsOpen = false;
            displayPref.SortMode = mode;
            displayPref = displayPref.Normalize();
            try { displayStore.Save(displayPref); } catch { }
            if (desk != null) desk.ApplyPreference(displayPref);
            Paint(false);
        }

        void SetCompletedEffect(CompletedDisplayMode mode)
        {
            Find<Popup>("CategoryMorePopup").IsOpen = false;
            displayPref.CompletedEffect = mode;
            displayPref = displayPref.Normalize();
            try { displayStore.Save(displayPref); } catch { }
            Paint(false);
        }

        void ClearCompletedInCurrentCategory()
        {
            var targets = agenda.Items.Where(e => e.Completed && !e.IsRecurring && MatchesCategory(e.EffectiveCategory)).ToList();
            if (targets.Count == 0) { Warn("当前分类没有可清理的已完成条目"); return; }
            int removed = 0;
            foreach (var item in targets)
            {
                try { agenda.Delete(item.Id); removed++; }
                catch { }
            }
            Warn("已清理 " + removed + " 条已完成待办（周期完成历史不受影响）");
            Paint();
        }

        public void ToggleCollapse()
        {
            isCollapsed = !isCollapsed;
            var vis = isCollapsed ? Visibility.Collapsed : Visibility.Visible;
            Find<ScrollViewer>("CategoryTabsHost").Visibility = vis;
            Find<Border>("HeaderSection").Visibility = vis;
            Find<StackPanel>("OverlayBanners").Visibility = vis;
            Find<DockPanel>("CategoryHeaderSection").Visibility = vis;
            Find<Grid>("QuickBar").Visibility = vis;
            Find<Grid>("ListSection").Visibility = vis;
            Find<Border>("BottomDock").Visibility = vis;
            Find<System.Windows.Shapes.Path>("CollapseChevron").Data = Geometry.Parse(isCollapsed ? "M1.5,3 L6,7.5 L10.5,3" : "M1.5,7.5 L6,3 L10.5,7.5");
            if (isCollapsed)
            {
                if (Height >= 200) expandedHeight = Height;
                ResizeMode = ResizeMode.NoResize;
                Height = CollapsedHeight;
            }
            else
            {
                ResizeMode = ResizeMode.CanResizeWithGrip;
                Height = Math.Max(420, Math.Min(expandedHeight, MaxHeight));
            }
        }

        void ToggleSearchBar()
        {
            var bar = Find<Border>("SearchBar");
            if (bar.Visibility == Visibility.Visible)
            {
                Find<TextBox>("SearchInput").Text = "";
                bar.Visibility = Visibility.Collapsed;
                Paint(false);
            }
            else
            {
                bar.Visibility = Visibility.Visible;
                Find<TextBox>("SearchInput").Focus();
            }
        }

        void ApplySurfaceVisuals()
        {
            Find<Border>("MainSurface").Background = Palette.CreateHubSurfaceBrush(displayPref.MainTransparency);
            updatingPopups = true;
            try
            {
                Find<Slider>("MainTransparencySlider").Value = displayPref.MainTransparency;
                Find<TextBlock>("MainTransparencyValue").Text = Math.Round(displayPref.MainTransparency).ToString(CultureInfo.InvariantCulture) + "%";
                Find<CheckBox>("EmbedMenuCheck").IsChecked = displayPref.EmbedOnDesktop;
                Find<CheckBox>("TopmostMenuCheck").IsChecked = !displayPref.EmbedOnDesktop && displayPref.MainTopmost;
                Find<CheckBox>("LockMenuCheck").IsChecked = displayPref.LockMainWindow;
            }
            finally { updatingPopups = false; }
            PaintCategoryTabs(agenda.Items.ToList());
        }

        List<string> AllCategories()
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            foreach (var cat in agenda.Categories) set.Add(cat);
            if (displayPref.PinnedCategories != null)
            {
                foreach (var cat in displayPref.PinnedCategories)
                {
                    if (!String.IsNullOrWhiteSpace(cat)) set.Add(cat.Trim());
                }
            }
            return set.OrderBy(c => c == Entry.DefaultCategory ? "" : c, StringComparer.Ordinal).ToList();
        }

        void PaintCategoryTabs(List<Entry> all)
        {
            var host = Find<StackPanel>("CategoryTabs");
            host.Children.Clear();
            var now = DateTime.Now;

            // 「全部」置顶耳标
            host.Children.Add(BuildCategoryTab("", "全部", all.Any(e => !e.Completed && e.Reminder && !e.Unscheduled && e.At.Date <= now.Date)));

            foreach (var cat in AllCategories())
            {
                bool hasAlert = all.Any(e => !e.Completed && e.Reminder && !e.Unscheduled
                    && e.At.Date <= now.Date && String.Equals(e.EffectiveCategory, cat, StringComparison.Ordinal));
                host.Children.Add(BuildCategoryTab(cat, cat, hasAlert));
            }

            // 底部「＋」新建分类耳标（与分类书签保持同一贴边直角样式）
            var addTab = new Border
            {
                Width = 44,
                Height = 28,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 4, -1, 0),
                CornerRadius = new CornerRadius(6, 0, 0, 6),
                Background = Palette.CreateHubTabBrush(false, displayPref.MainTransparency),
                BorderBrush = Palette.HubTabBorder,
                BorderThickness = new Thickness(1, 1, 0, 1),
                Cursor = Cursors.Hand,
                ToolTip = "新建分类书签",
                Child = new TextBlock { Text = "＋", FontSize = 14, FontWeight = FontWeights.Bold, Foreground = Palette.HubText, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
            };
            AutomationProperties.SetName(addTab, "新建分类");
            addTab.MouseLeftButtonDown += delegate
            {
                var popup = Find<Popup>("AddCategoryPopup");
                popup.PlacementTarget = addTab;
                popup.IsOpen = true;
                Find<TextBox>("NewCategoryInput").Focus();
            };
            host.Children.Add(addTab);
        }

        FrameworkElement BuildCategoryTab(string categoryKey, string displayName, bool hasAlert)
        {
            bool active = String.Equals(selectedCategory, categoryKey, StringComparison.Ordinal);
            string compact = displayName.Length <= 2 ? displayName : displayName.Substring(0, 2);

            var grid = new Grid();
            var label = new TextBlock
            {
                Text = active ? displayName : compact,
                FontSize = 12,
                FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = active ? Brushes.White : Palette.Of("#C4D8EE"),
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(6, 0, 6, 0)
            };
            grid.Children.Add(label);

            if (hasAlert)
            {
                grid.Children.Add(new Ellipse
                {
                    Width = 6,
                    Height = 6,
                    Fill = Palette.HubAlertRed,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(4, 3, 0, 0)
                });
            }

            var border = new Border
            {
                Width = active ? 86 : 52,
                Height = 32,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 0, -1, 4),
                CornerRadius = new CornerRadius(6, 0, 0, 6),
                Background = Palette.CreateHubTabBrush(active, displayPref.MainTransparency),
                BorderBrush = active ? Palette.HubTabActiveBorder : Palette.HubTabBorder,
                BorderThickness = active ? new Thickness(1.3, 1.3, 0, 1.3) : new Thickness(1, 1, 0, 1),
                Cursor = Cursors.Hand,
                ToolTip = displayName,
                Child = grid
            };
            border.MouseLeftButtonDown += delegate
            {
                selectedCategory = categoryKey;
                viewMode = "list";
                Paint(false);
            };
            AutomationProperties.SetName(border, "分类 " + displayName);
            return border;
        }

        bool MatchesCategory(string category)
        {
            if (String.IsNullOrEmpty(selectedCategory)) return true;
            string effective = String.IsNullOrWhiteSpace(category) ? Entry.DefaultCategory : category.Trim();
            return String.Equals(effective, selectedCategory, StringComparison.Ordinal);
        }

        bool MatchesQuery(Entry e)
        {
            string q = searchQuery.Trim();
            if (q.Length == 0) return true;
            if (e.Title != null && e.Title.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (e.EffectiveCategory.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (e.IsTeamAssigned && e.Assignment.Members.Any(m => m.MemberId.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)) return true;
            return false;
        }

        public void SelectCategory(string category)
        {
            selectedCategory = category ?? "";
            viewMode = "list";
            Paint(false);
        }

        public void Paint(bool syncWidgets = true)
        {
            var all = agenda.Items.ToList();
            var today = DateTime.Today;
            var now = DateTime.Now;

            // 顶栏提醒角标（未完成且到期或今日待提醒）
            int pendingReminders = all.Count(e => !e.Completed && !e.Unscheduled && e.Reminder && e.At.Date <= today);
            Find<TextBlock>("ReminderCountText").Text = pendingReminders.ToString(CultureInfo.InvariantCulture);
            Find<Ellipse>("ReminderBadgeDot").Visibility = pendingReminders > 0 ? Visibility.Visible : Visibility.Collapsed;

            // 头栏：日期 + 农历 + 今日进度
            Find<TextBlock>("HeaderDate").Text = today.ToString("M月d日 dddd", Zh);
            string lunar = RecurrenceCalculator.FormatLunarDate(today);
            string holiday = HolidayCalendar.HolidayName(today);
            int todayTotal = all.Count(e => !e.Unscheduled && e.At.Date == today);
            int todayDone = all.Count(e => !e.Unscheduled && e.At.Date == today && e.Completed);
            var subParts = new List<string>();
            if (!String.IsNullOrEmpty(lunar)) subParts.Add(lunar);
            if (!String.IsNullOrEmpty(holiday)) subParts.Add(holiday);
            subParts.Add(String.Format("今日 {0}/{1}", todayDone, todayTotal));
            Find<TextBlock>("HeaderSub").Text = String.Join(" · ", subParts);

            // 左侧外挂分类耳标
            PaintCategoryTabs(all);

            // 过滤与排序
            bool isReminderMode = viewMode == "reminders";
            bool isDayMode = viewMode == "day";
            bool searching = !String.IsNullOrWhiteSpace(searchQuery);

            var filtered = all.Where(e =>
                (searching || isReminderMode || isDayMode || MatchesCategory(e.EffectiveCategory))
                && MatchesQuery(e)
                && (!isReminderMode || (!e.Unscheduled && e.Reminder && !e.Completed))
                && (!isDayMode || (!e.Unscheduled && e.At.Date == filterDay))
                && (displayPref.CompletedEffect != CompletedDisplayMode.Hide || !e.Completed));

            bool sinkDone = displayPref.CompletedEffect == CompletedDisplayMode.SinkBottom;
            var shown = displayPref.SortEntries(filtered, sinkDone).ToList();

            // 分类头标题与模式提示胶囊
            Find<TextBlock>("CategoryTitle").Text = isReminderMode ? "提醒日程"
                : isDayMode ? filterDay.ToString("M月d日 安排")
                : String.IsNullOrEmpty(selectedCategory) ? "全部待办" : selectedCategory;
            Find<TextBlock>("Count").Text = shown.Count.ToString(CultureInfo.InvariantCulture);

            var modePill = Find<Border>("ModePill");
            if (isReminderMode)
            {
                Find<TextBlock>("ModePillText").Text = "仅看提醒";
                modePill.Visibility = Visibility.Visible;
            }
            else if (isDayMode)
            {
                Find<TextBlock>("ModePillText").Text = "按日筛选";
                modePill.Visibility = Visibility.Visible;
            }
            else if (displayPref.SortMode != EntrySortMode.ByTime)
            {
                Find<TextBlock>("ModePillText").Text = DisplayPreference.DescribeSortMode(displayPref.SortMode);
                modePill.Visibility = Visibility.Visible;
            }
            else
            {
                modePill.Visibility = Visibility.Collapsed;
            }

            // 底栏图标激活态
            Find<System.Windows.Shapes.Path>("RemindersIcon").Stroke = isReminderMode ? Palette.HubIconActive : Palette.HubIcon;
            Find<System.Windows.Shapes.Path>("SearchIcon").Stroke = Find<Border>("SearchBar").Visibility == Visibility.Visible ? Palette.HubIconActive : Palette.HubIcon;

            // 渲染单行高密度列表
            var rows = Find<StackPanel>("Rows");
            rows.Children.Clear();
            bool showCatBadge = String.IsNullOrEmpty(selectedCategory) || isReminderMode || isDayMode || searching;
            foreach (var e in shown)
                rows.Children.Add(rowBuilder.BuildHubEntryRow(e, displayPref.CompletedEffect, showCatBadge));

            Find<StackPanel>("Empty").Visibility = shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            Find<TextBlock>("EmptyText").Text = searching ? "没有匹配的日程"
                : isReminderMode ? "当前没有待处理的提醒日程"
                : isDayMode ? filterDay.ToString("M月d日 暂无排期")
                : "当前分类还没有待办";

            if (syncWidgets) RefreshWidgets();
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

        void Warn(string message)
        {
            Find<TextBlock>("NoticeText").Text = message;
            Find<Border>("Notice").Visibility = Visibility.Visible;
        }

        public void ApplyDisplayPreference(DisplayPreference next)
        {
            displayPref = (next ?? DisplayPreference.CreateDefault()).Normalize();
            agenda.RecordEditsInTimeline = displayPref.RecordEditsInTimeline;
            Topmost = !displayPref.EmbedOnDesktop && displayPref.MainTopmost;
            desktopEmbed.Apply(displayPref.EmbedOnDesktop, displayPref.LockMainWindow);
            if (tray != null) tray.SyncEmbedChecked(displayPref.EmbedOnDesktop);
            ApplyGlobalHotkeys();
            ApplySurfaceVisuals();
            Paint(false);
            if (desk != null) desk.ApplyPreference(displayPref);
            if (monthWidget != null) monthWidget.Refresh();
            if (weekWidget != null) weekWidget.Refresh();
            if (timelineWindow != null) timelineWindow.Refresh();
        }

        void RefreshWidgets()
        {
            if (desk != null) desk.Refresh();
            if (monthWidget != null) monthWidget.Refresh();
            if (weekWidget != null) weekWidget.Refresh();
            if (timelineWindow != null) timelineWindow.Refresh();
        }

        void OpenDeskWidget(string categoryScope = "")
        {
            if (desk != null)
            {
                desk.SetCategoryScope(categoryScope);
                desk.Activate();
                return;
            }
            desk = new DeskList(agenda, delegate { Paint(false); }, displayStore, categoryScope);
            desk.Closed += delegate { desk = null; };
            desk.Show();
        }

        void OpenMonthWidget()
        {
            if (monthWidget == null)
            {
                monthWidget = new MonthCalendarWidget(agenda, displayStore, SelectDayFromWidget, filterDay);
                monthWidget.Closed += delegate { monthWidget = null; };
                monthWidget.Show();
            }
            else monthWidget.Activate();
        }

        void OpenWeekWidget()
        {
            if (weekWidget == null)
            {
                weekWidget = new WeekBarWidget(agenda, displayStore, SelectDayFromWidget, filterDay);
                weekWidget.Closed += delegate { weekWidget = null; };
                weekWidget.Show();
            }
            else weekWidget.Activate();
        }

        void OpenTimelineWindow(int initialTab = 0)
        {
            if (timelineWindow == null)
            {
                timelineWindow = new TimelineWindow(agenda, displayStore, delegate { Paint(false); }, initialTab);
                timelineWindow.Closed += delegate { timelineWindow = null; };
                timelineWindow.Show();
            }
            else
            {
                timelineWindow.SelectTab(initialTab);
                timelineWindow.Refresh();
                timelineWindow.Activate();
            }
        }

        void SelectDayFromWidget(DateTime selected)
        {
            if (!IsVisible) Show();
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            if (isCollapsed) ToggleCollapse();
            filterDay = selected.Date;
            viewMode = "day";
            Paint(false);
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
                ? "已嵌入桌面底层（免疫 Win+D；可在 ≡ 菜单或托盘随时退出）"
                : "已退出桌面嵌入模式，恢复普通窗口");
            return next.EmbedOnDesktop;
        }

        void OpenReminderSettings()
        {
            var dialog = new ReminderSettingsDialog(policyStore, null);
            if (!dialog.ShowDialog(this)) return;
            policy = dialog.SavedPolicy;
            Warn("已更新提醒策略 · 重要追提醒 " + (policy.ImportantRepeatMinutes > 0 ? policy.ImportantRepeatMinutes + " 分钟" : "关闭"));
        }

        void OpenDisplaySettings()
        {
            var dialog = new DisplaySettingsDialog(displayStore, null);
            if (!dialog.ShowDialog(this)) return;
            ApplyDisplayPreference(dialog.SavedPreference);
            Warn("已更新显示偏好");
        }

        void EnsureTrayHost()
        {
            if (tray != null) return;
            var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero) return;
            tray = new TrayHost(
                ToggleMainWindow,
                FocusQuickCapture,
                delegate { OpenDeskWidget(selectedCategory); },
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
                Warn("全局热键冲突：" + String.Join("、", failed));
        }

        void ToggleMainWindow()
        {
            if (WindowState == WindowState.Minimized || !IsVisible)
            {
                Show();
                WindowState = WindowState.Normal;
                if (isCollapsed) ToggleCollapse();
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
            if (isCollapsed) ToggleCollapse();
            Activate();
            quickCapture.ExpandAndFocus();
        }

        void OnWindowShortcut(object sender, KeyEventArgs e)
        {
            var mods = Keyboard.Modifiers;
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if ((mods == ModifierKeys.Control && key == Key.F) || (mods == ModifierKeys.Alt && key == Key.C))
            {
                if (Find<Border>("SearchBar").Visibility != Visibility.Visible) ToggleSearchBar();
                else Find<TextBox>("SearchInput").Focus();
                e.Handled = true;
            }
            else if (mods == ModifierKeys.Control && key == Key.N) { Edit(null); e.Handled = true; }
            else if (mods == ModifierKeys.None && key == Key.F6) { OpenTimelineWindow(1); e.Handled = true; }
            else if (mods == ModifierKeys.None && key == Key.F7) { OpenTimelineWindow(0); e.Handled = true; }
            else if (mods == ModifierKeys.None && key == Key.F8) { OpenMonthWidget(); e.Handled = true; }
            else if (mods == ModifierKeys.Alt && key == Key.Z) { OpenAppearancePopup(Find<Button>("MainMenuButton")); e.Handled = true; }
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
            var basis = viewMode == "day" ? filterDay : DateTime.Today;
            var dialog = new EditorDialog(agenda, existing, basis, DateTime.Now, selectedCategory, null);
            if (!dialog.ShowDialog(this)) return;
            Paint();
        }
    }
}
