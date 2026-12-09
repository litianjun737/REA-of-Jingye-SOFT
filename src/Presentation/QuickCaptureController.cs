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
    /// 主面板内联快录控制器：平时收起为安静的通栏「新增待办」细框按钮，
    /// 点击或热键呼出后原地展开自然语言时间识别胶囊、快捷日期/时刻/重要/色标微面板，提交后自动收起。
    /// </summary>
    public sealed class QuickCaptureController
    {
        readonly Grid page;
        readonly Agenda agenda;
        readonly Func<string> getSelectedCategory;
        readonly Action<string> onNotice;
        readonly Action onSaved;

        DateTime? manualAt;
        bool timeDismissed;
        string lastMatchedPhrase = "";
        bool important;
        string colorTag = "";

        T Find<T>(string name) where T : FrameworkElement { return (T)page.FindName(name); }

        public QuickCaptureController(
            Grid page,
            Agenda agenda,
            Func<string> getSelectedCategory,
            Action<string> onNotice,
            Action onSaved)
        {
            this.page = page;
            this.agenda = agenda;
            this.getSelectedCategory = getSelectedCategory;
            this.onNotice = onNotice;
            this.onSaved = onSaved;
            Wire();
        }

        public void ExpandAndFocus()
        {
            Find<Button>("QuickAddTrigger").Visibility = Visibility.Collapsed;
            Find<Border>("QuickInputPanel").Visibility = Visibility.Visible;
            Find<TextBox>("QuickInput").Focus();
        }

        public void Collapse()
        {
            Find<TextBox>("QuickInput").Text = "";
            manualAt = null;
            timeDismissed = false;
            lastMatchedPhrase = "";
            important = false;
            colorTag = "";
            Find<Border>("QuickPanel").Visibility = Visibility.Collapsed;
            Find<Border>("QuickInputPanel").Visibility = Visibility.Collapsed;
            Find<Button>("QuickAddTrigger").Visibility = Visibility.Visible;
            UpdatePreview();
        }

        void Wire()
        {
            Find<Button>("QuickAddTrigger").Click += delegate { ExpandAndFocus(); };
            Find<Button>("QuickCancelButton").Click += delegate { Collapse(); };

            var input = Find<TextBox>("QuickInput");
            input.TextChanged += delegate
            {
                Find<TextBlock>("QuickPlaceholder").Visibility = String.IsNullOrEmpty(input.Text) ? Visibility.Visible : Visibility.Collapsed;
                UpdatePreview();
            };
            input.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key == Key.Enter)
                {
                    Submit();
                    e.Handled = true;
                }
                else if (e.Key == Key.Escape)
                {
                    Collapse();
                    e.Handled = true;
                }
            };
            Find<Button>("QuickAddButton").Click += delegate { Submit(); };
            Find<Button>("QuickClearTime").Click += delegate
            {
                manualAt = null;
                timeDismissed = true;
                UpdatePreview();
            };
            Find<Button>("QuickPanelToggle").Click += delegate
            {
                var panel = Find<Border>("QuickPanel");
                panel.Visibility = panel.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
            };
            Find<Button>("QuickImportantToggle").Click += delegate
            {
                important = !important;
                SyncControls();
            };
            Find<Button>("QuickDayToday").Click += delegate { ApplyDate(DateTime.Today); };
            Find<Button>("QuickDayTomorrow").Click += delegate { ApplyDate(DateTime.Today.AddDays(1)); };
            Find<Button>("QuickDayAfter").Click += delegate { ApplyDate(DateTime.Today.AddDays(2)); };
            Find<Button>("QuickDayNextMon").Click += delegate
            {
                int daysToMon = (8 - (int)DateTime.Today.DayOfWeek) % 7;
                if (daysToMon == 0) daysToMon = 7;
                ApplyDate(DateTime.Today.AddDays(daysToMon));
            };
            Find<Button>("QuickTime08").Click += delegate { ApplyClock(8, 0); };
            Find<Button>("QuickTime12").Click += delegate { ApplyClock(12, 0); };
            Find<Button>("QuickTime18").Click += delegate { ApplyClock(18, 0); };
            Find<Button>("QuickTime21").Click += delegate { ApplyClock(21, 0); };
            Find<Button>("QuickResetPreset").Click += delegate
            {
                manualAt = null;
                timeDismissed = true;
                colorTag = "";
                important = false;
                UpdatePreview();
            };

            BuildColorSwatches();
            SyncControls();
        }

        void BuildColorSwatches()
        {
            var host = Find<StackPanel>("QuickColorSwatches");
            host.Children.Clear();
            foreach (var key in Palette.ColorTagKeys)
            {
                var currentKey = key;
                var dot = new Border
                {
                    Width = 13,
                    Height = 13,
                    CornerRadius = new CornerRadius(6.5),
                    Background = String.IsNullOrEmpty(currentKey) ? Brushes.Transparent : Palette.TagAccent(currentKey),
                    BorderBrush = Palette.HubTextMuted,
                    BorderThickness = new Thickness(String.IsNullOrEmpty(currentKey) ? 1.5 : 0)
                };
                var btn = new Button
                {
                    Content = dot,
                    Tag = currentKey,
                    Padding = new Thickness(3),
                    Margin = new Thickness(0, 0, 4, 0),
                    ToolTip = Palette.ColorTagLabel(currentKey)
                };
                AutomationProperties.SetName(btn, "选择色标 " + Palette.ColorTagLabel(currentKey));
                btn.Click += delegate
                {
                    colorTag = currentKey;
                    UpdatePreview();
                };
                host.Children.Add(btn);
            }
        }

        void ApplyDate(DateTime targetDate)
        {
            var current = ResolveTargetAt(NaturalTimeParser.Parse(Find<TextBox>("QuickInput").Text, DateTime.Now));
            TimeSpan clock = current.HasValue ? current.Value.TimeOfDay : new TimeSpan(9, 0, 0);
            manualAt = targetDate.Date.Add(clock);
            timeDismissed = false;
            UpdatePreview();
        }

        void ApplyClock(int hour, int minute)
        {
            var current = ResolveTargetAt(NaturalTimeParser.Parse(Find<TextBox>("QuickInput").Text, DateTime.Now));
            DateTime baseDate = current.HasValue ? current.Value.Date : DateTime.Today;
            manualAt = baseDate.AddHours(hour).AddMinutes(minute);
            timeDismissed = false;
            UpdatePreview();
        }

        DateTime? ResolveTargetAt(NaturalTimeParser.ParsedTodo parsed)
        {
            if (manualAt.HasValue) return manualAt.Value;
            if (!timeDismissed && parsed != null && parsed.HasTime) return parsed.At;
            return null;
        }

        void UpdatePreview()
        {
            var now = DateTime.Now;
            var parsed = NaturalTimeParser.Parse(Find<TextBox>("QuickInput").Text, now);
            if (!String.Equals(parsed.MatchedPhrase, lastMatchedPhrase, StringComparison.Ordinal))
            {
                lastMatchedPhrase = parsed.MatchedPhrase;
                if (!String.IsNullOrEmpty(parsed.MatchedPhrase)) timeDismissed = false;
            }

            DateTime? target = ResolveTargetAt(parsed);
            var capsuleBar = Find<WrapPanel>("QuickCapsuleBar");
            var capsuleText = Find<TextBlock>("QuickCapsuleText");
            var clearBtn = Find<Button>("QuickClearTime");
            var colorBadge = Find<Border>("QuickColorBadge");
            var colorBadgeText = Find<TextBlock>("QuickColorBadgeText");

            if (target.HasValue)
            {
                string source = manualAt.HasValue ? "提醒 " : "智能识别 ";
                capsuleText.Text = "⏰ " + source + NaturalTimeParser.FormatCapsule(target.Value, now);
                capsuleText.Visibility = Visibility.Visible;
                clearBtn.Visibility = Visibility.Visible;
                ((Border)capsuleBar.Children[0]).Visibility = Visibility.Visible;
            }
            else
            {
                ((Border)capsuleBar.Children[0]).Visibility = Visibility.Collapsed;
            }

            if (!String.IsNullOrEmpty(colorTag))
            {
                colorBadge.Background = Palette.TagSoftBg(colorTag);
                colorBadge.BorderBrush = Palette.TagAccent(colorTag);
                colorBadge.BorderThickness = new Thickness(1);
                colorBadgeText.Text = "● " + Palette.ColorTagLabel(colorTag);
                colorBadgeText.Foreground = Palette.TagAccent(colorTag);
                colorBadge.Visibility = Visibility.Visible;
            }
            else
            {
                colorBadge.Visibility = Visibility.Collapsed;
            }

            capsuleBar.Visibility = (target.HasValue || !String.IsNullOrEmpty(colorTag)) ? Visibility.Visible : Visibility.Collapsed;
            SyncControls(parsed.SuggestedImportant);
        }

        void SyncControls(bool suggestedImportant = false)
        {
            bool effectiveImp = important || suggestedImportant;
            var impBtn = Find<Button>("QuickImportantToggle");
            impBtn.Content = effectiveImp ? "★" : "☆";
            impBtn.Foreground = effectiveImp ? Palette.ImportantFg : Palette.HubIcon;
            impBtn.Background = effectiveImp ? Palette.ImportantBg : Palette.Clear;

            var swatches = Find<StackPanel>("QuickColorSwatches");
            foreach (var child in swatches.Children.OfType<Button>())
            {
                bool active = String.Equals(Convert.ToString(child.Tag), colorTag, StringComparison.OrdinalIgnoreCase);
                child.BorderBrush = active ? Palette.HubTabActiveBorder : Palette.Clear;
                child.Background = active ? Palette.CapsuleBg : Palette.Clear;
            }
        }

        void Submit()
        {
            var input = Find<TextBox>("QuickInput");
            var raw = (input.Text ?? "").Trim();
            if (raw.Length == 0) return;

            var now = DateTime.Now;
            var parsed = NaturalTimeParser.Parse(raw, now);
            DateTime? target = ResolveTargetAt(parsed);
            bool scheduled = target.HasValue;
            string title = scheduled && !manualAt.HasValue ? parsed.Title : (parsed.SuggestedImportant ? parsed.Title : raw);
            if (String.IsNullOrWhiteSpace(title)) title = raw;
            bool effectiveImportant = important || parsed.SuggestedImportant;
            string selectedCat = getSelectedCategory();
            string category = String.IsNullOrEmpty(selectedCat) ? Entry.DefaultCategory : selectedCat;

            try
            {
                agenda.Save(
                    null,
                    title,
                    scheduled ? target.Value : DateTime.MinValue,
                    scheduled,
                    !scheduled,
                    null,
                    category,
                    effectiveImportant,
                    colorTag);

                Collapse();
                onSaved();
            }
            catch (Exception ex) { onNotice(ex.Message); }
        }
    }
}
