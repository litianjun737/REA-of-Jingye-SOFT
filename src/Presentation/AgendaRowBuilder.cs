using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace Shixu
{
    /// <summary>
    /// 列表行视图构建器：专责渲染深色半透明主控台高密度单行条目、周期完成历史行与时间轴审计行。
    /// 仅依赖 Palette/Labels 并通过回调回传动作，与 Planner/TimelineWindow 完全解耦。
    /// </summary>
    public sealed class AgendaRowBuilder
    {
        readonly Action<Entry, bool> onToggleComplete;
        readonly Action<Entry> onEdit;
        readonly Action<Entry, MemberProgress> onToggleMember;
        readonly Action<CompletionRecord> onUndoCompletion;

        public AgendaRowBuilder(
            Action<Entry, bool> onToggleComplete,
            Action<Entry> onEdit,
            Action<Entry, MemberProgress> onToggleMember,
            Action<CompletionRecord> onUndoCompletion)
        {
            this.onToggleComplete = onToggleComplete;
            this.onEdit = onEdit;
            this.onToggleMember = onToggleMember;
            this.onUndoCompletion = onUndoCompletion;
        }

        static TextBlock Text(string content, double size, Brush color)
        {
            return new TextBlock { Text = content, FontSize = size, Foreground = color, VerticalAlignment = VerticalAlignment.Center };
        }

        /// <summary>高密度单行深蓝半透明清单项（对齐竞品清晰分层：未完成近白，已完成柔灰沉底）。</summary>
        public FrameworkElement BuildHubEntryRow(Entry e, CompletedDisplayMode completedEffect, bool showCategoryBadge)
        {
            var outer = new StackPanel();
            var grid = new Grid { Margin = new Thickness(4, 3, 4, e.IsTeamAssigned && !e.Completed ? 2 : 3) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            bool hasColor = !String.IsNullOrEmpty(e.ColorTag) && !e.Completed;
            grid.Children.Add(new Border
            {
                Width = 3,
                Height = 16,
                CornerRadius = new CornerRadius(1.5),
                Margin = new Thickness(0, 0, 5, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Background = hasColor ? Palette.TagAccent(e.ColorTag) : Palette.Clear
            });

            var check = new CheckBox
            {
                IsChecked = e.Completed,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 9, 0),
                Tag = e.Id,
                Opacity = e.Completed ? 0.62 : 0.92
            };
            AutomationProperties.SetName(check, Labels.ActionPrefix(e) + e.Title);
            check.ToolTip = e.Completed ? "恢复待办" : e.IsRecurring ? "完成本期并推进到下期" : "标记完成";
            check.Click += delegate { onToggleComplete(e, check.IsChecked == true); };
            Grid.SetColumn(check, 1);
            grid.Children.Add(check);

            var titleDock = new DockPanel { LastChildFill = true, VerticalAlignment = VerticalAlignment.Center };
            if (e.Important && !e.Completed)
            {
                var star = new TextBlock
                {
                    Text = "★",
                    FontSize = 11.5,
                    Foreground = Palette.ImportantFg,
                    Margin = new Thickness(0, 0, 5, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                DockPanel.SetDock(star, Dock.Left);
                titleDock.Children.Add(star);
            }
            var title = Text(e.Title, 13.5, e.Completed ? Palette.HubTextDone : Palette.HubText);
            if (e.Completed && completedEffect == CompletedDisplayMode.Strikethrough)
                title.TextDecorations = TextDecorations.Strikethrough;
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            titleDock.Children.Add(title);

            var editBtn = new Button
            {
                Content = titleDock,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(2, 4, 4, 4),
                ToolTip = BuildEntryTooltip(e)
            };
            editBtn.Click += delegate { onEdit(e); };
            AutomationProperties.SetName(editBtn, "编辑 " + e.Title);
            Grid.SetColumn(editBtn, 2);
            grid.Children.Add(editBtn);

            // 右侧极简行尾微标（不撑破单行高密度排版）
            var rightBadges = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 2, 0) };
            if (showCategoryBadge && e.EffectiveCategory != Entry.DefaultCategory)
            {
                rightBadges.Children.Add(new Border
                {
                    Background = Palette.Of("#2A4B76A8"),
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(5, 1, 5, 1),
                    Margin = new Thickness(0, 0, 4, 0),
                    Child = Text(e.EffectiveCategory, 10.5, Palette.HubTextMuted)
                });
            }
            if (e.IsRecurring && !e.Completed)
            {
                rightBadges.Children.Add(new TextBlock
                {
                    Text = "↻",
                    FontSize = 11.5,
                    Foreground = Palette.HubTimeBadge,
                    Margin = new Thickness(0, 0, 4, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    ToolTip = Labels.RecurrenceTag(e)
                });
            }
            if (!e.Unscheduled && !e.Completed)
            {
                string clock = e.At.Date == DateTime.Today ? e.At.ToString("HH:mm") : e.At.ToString("M/d HH:mm");
                var timeText = Text(clock, 11, e.Reminder && e.At <= DateTime.Now ? Palette.HubAlertRed : Palette.HubTimeBadge);
                timeText.FontFamily = new FontFamily("Cascadia Mono, Consolas, Microsoft YaHei UI");
                timeText.Margin = new Thickness(0, 0, 2, 0);
                rightBadges.Children.Add(timeText);
            }
            Grid.SetColumn(rightBadges, 3);
            grid.Children.Add(rightBadges);
            outer.Children.Add(grid);

            // 团队指派成员紧凑胶囊（仅在未完成且设置了团队指派时展开一行）
            if (e.IsTeamAssigned && !e.Completed)
            {
                var pills = new WrapPanel { Margin = new Thickness(32, 0, 6, 4) };
                foreach (var member in e.Assignment.Members)
                {
                    var currentMember = member;
                    var pill = new Button
                    {
                        Content = (currentMember.Completed ? "✓ " : "○ ") + currentMember.MemberId,
                        FontSize = 11,
                        Padding = new Thickness(6, 1, 6, 1),
                        Margin = new Thickness(0, 0, 5, 2),
                        Background = currentMember.Completed ? Palette.HubTeamDoneBg : Palette.HubTeamBg,
                        Foreground = currentMember.Completed ? Palette.HubTeamDoneFg : Palette.HubTeamFg,
                        ToolTip = currentMember.Completed ? "点击取消该成员完成" : "点击标记该成员完成"
                    };
                    AutomationProperties.SetName(pill, "成员状态 " + currentMember.MemberId);
                    pill.Click += delegate { onToggleMember(e, currentMember); };
                    pills.Children.Add(pill);
                }
                outer.Children.Add(pills);
            }

            return new Border
            {
                Child = outer,
                Background = hasColor ? Palette.TagSoftBg(e.ColorTag) : Palette.Clear,
                CornerRadius = new CornerRadius(5),
                Margin = new Thickness(0, 1, 0, 1)
            };
        }

        static string BuildEntryTooltip(Entry e)
        {
            string status = Labels.Status(e);
            string reminder = Labels.ReminderSummary(e, DateTime.Now);
            return String.IsNullOrEmpty(reminder) ? e.Title + "\n" + status : e.Title + "\n" + status + "\n" + reminder;
        }

        public FrameworkElement BuildHistoryRow(CompletionRecord record)
        {
            var grid = new Grid { Margin = new Thickness(4, 5, 4, 5) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(98) });
            grid.ColumnDefinitions.Add(new ColumnDefinition());

            var check = new CheckBox { IsChecked = true, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 10, 0), Tag = record.Id };
            AutomationProperties.SetName(check, "撤回完成 " + record.Title);
            check.ToolTip = "点击撤回本期完成记录";
            check.Click += delegate { if (onUndoCompletion != null) onUndoCompletion(record); };
            grid.Children.Add(check);

            var stamp = Text(record.ScheduledAt.ToString("MM/dd HH:mm"), 12, Palette.HubTextDone);
            stamp.FontFamily = new FontFamily("Cascadia Mono, Consolas, Microsoft YaHei UI");
            Grid.SetColumn(stamp, 1);
            grid.Children.Add(stamp);

            var details = new StackPanel { Margin = new Thickness(6, 2, 4, 2) };
            var title = Text(record.Title, 13.5, Palette.HubTextDone);
            title.TextDecorations = TextDecorations.Strikethrough;
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            details.Children.Add(title);
            details.Children.Add(Text(Labels.HistoryMeta(record), 11.5, Palette.HubTextMuted));
            Grid.SetColumn(details, 2);
            grid.Children.Add(details);
            return new Border { Child = grid, BorderBrush = Palette.HubDivider, BorderThickness = new Thickness(0, 0, 0, 1) };
        }

        public FrameworkElement BuildTimelineRow(TimelineEvent ev)
        {
            var grid = new Grid { Margin = new Thickness(4, 6, 4, 6) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(112) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition());

            grid.Children.Add(new Border
            {
                Width = 7,
                Height = 7,
                CornerRadius = new CornerRadius(3.5),
                Background = Palette.TimelineOpFg(ev.Operation),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(2, 0, 9, 0)
            });

            var stamp = Text(ev.OccurredAt.ToString("MM/dd HH:mm:ss"), 11.5, Palette.HubTextMuted);
            stamp.FontFamily = new FontFamily("Cascadia Mono, Consolas, Microsoft YaHei UI");
            Grid.SetColumn(stamp, 1);
            grid.Children.Add(stamp);

            var badge = new Border
            {
                Background = Palette.TimelineOpBg(ev.Operation),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(6, 1.5, 6, 1.5),
                Margin = new Thickness(0, 0, 9, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = Text(TimelineEvent.OperationLabel(ev.Operation), 11.5, Palette.TimelineOpFg(ev.Operation))
            };
            Grid.SetColumn(badge, 2);
            grid.Children.Add(badge);

            var details = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var title = Text(ev.Title, 13.5, Palette.HubText);
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            details.Children.Add(title);

            string cat = String.IsNullOrWhiteSpace(ev.Category) ? Entry.DefaultCategory : ev.Category;
            string meta = String.IsNullOrWhiteSpace(ev.Detail) ? cat : cat + "  ·  " + ev.Detail;
            details.Children.Add(Text(meta, 11.5, Palette.HubTextMuted));
            Grid.SetColumn(details, 3);
            grid.Children.Add(details);

            return new Border { Child = grid, BorderBrush = Palette.HubDivider, BorderThickness = new Thickness(0, 0, 0, 1) };
        }
    }
}
