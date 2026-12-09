using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace Shixu
{
    /// <summary>
    /// 列表行视图构建器：专责渲染日程行、周期完成历史行与时间轴审计行。
    /// 仅依赖 Palette/Labels 并通过回调回传动作，与 Planner 窗口状态完全解耦。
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

        public FrameworkElement BuildEntryRow(Entry e, bool daily)
        {
            var outer = new StackPanel();
            var grid = new Grid { Margin = new Thickness(0, 5, 0, e.IsTeamAssigned ? 2 : 5) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(daily ? 70 : 105) });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            bool hasColor = !String.IsNullOrEmpty(e.ColorTag) && !e.Completed;
            grid.Children.Add(new Border
            {
                Width = 4,
                CornerRadius = new CornerRadius(2),
                Margin = new Thickness(0, 3, 6, 3),
                Background = hasColor ? Palette.TagAccent(e.ColorTag) : Palette.Clear
            });

            var check = new CheckBox { IsChecked = e.Completed, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 12, 0), Tag = e.Id };
            AutomationProperties.SetName(check, Labels.ActionPrefix(e) + e.Title);
            check.ToolTip = e.Completed ? "恢复待办" : e.IsRecurring ? "完成本期并推进到下期" : "标记完成";
            check.Click += delegate { onToggleComplete(e, check.IsChecked == true); };
            Grid.SetColumn(check, 1);
            grid.Children.Add(check);

            var stamp = Text(e.Unscheduled ? "未排期" : e.At.ToString(daily ? "HH:mm" : "MM/dd HH:mm"), daily ? 15 : 13, Palette.Stamp);
            stamp.FontFamily = new FontFamily("Cascadia Mono, Consolas, Microsoft YaHei UI");
            Grid.SetColumn(stamp, 2);
            grid.Children.Add(stamp);

            var details = new StackPanel();
            var titleRow = new StackPanel { Orientation = Orientation.Horizontal };
            if (e.Important)
            {
                titleRow.Children.Add(new Border
                {
                    Background = Palette.ImportantBg,
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(5, 1, 5, 1),
                    Margin = new Thickness(0, 0, 6, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = Text("★", 12, Palette.ImportantFg)
                });
            }
            var title = Text(e.Title, 16, e.Completed ? Palette.Done : Palette.Ink);
            if (e.Completed) title.TextDecorations = TextDecorations.Strikethrough;
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            titleRow.Children.Add(title);
            details.Children.Add(titleRow);
            details.Children.Add(Text(Labels.Status(e), 12, Palette.Muted));

            var edit = new Button { Content = details, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(8, 5, 8, 5), ToolTip = "编辑日程" };
            edit.Click += delegate { onEdit(e); };
            AutomationProperties.SetName(edit, "编辑 " + e.Title);
            Grid.SetColumn(edit, 3);
            grid.Children.Add(edit);

            if (!e.Unscheduled && e.Reminder && !e.Completed)
            {
                var bell = new Button
                {
                    Content = "⏰",
                    FontSize = 14,
                    Foreground = e.Important ? Palette.ImportantFg : Palette.Accent,
                    Padding = new Thickness(8, 4, 8, 4),
                    VerticalAlignment = VerticalAlignment.Center,
                    ToolTip = Labels.ReminderSummary(e, DateTime.Now)
                };
                AutomationProperties.SetName(bell, "提醒速览 " + e.Title);
                bell.Click += delegate { onEdit(e); };
                Grid.SetColumn(bell, 4);
                grid.Children.Add(bell);
            }
            outer.Children.Add(grid);

            if (e.IsTeamAssigned)
            {
                var pills = new WrapPanel { Margin = new Thickness(daily ? 110 : 145, 0, 8, 7) };
                foreach (var member in e.Assignment.Members)
                {
                    var currentMember = member;
                    var pill = new Button
                    {
                        Content = (currentMember.Completed ? "✓ " : "○ ") + currentMember.MemberId,
                        FontSize = 12,
                        Padding = new Thickness(8, 2, 8, 2),
                        Margin = new Thickness(0, 0, 6, 4),
                        Background = currentMember.Completed ? Palette.MemberDoneBg : Palette.MemberTodoBg,
                        Foreground = currentMember.Completed ? Palette.MemberDoneFg : Palette.MemberTodoFg,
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
                CornerRadius = hasColor ? new CornerRadius(6) : new CornerRadius(0),
                BorderBrush = Palette.Divider,
                BorderThickness = new Thickness(0, 0, 0, 1)
            };
        }

        public FrameworkElement BuildHistoryRow(CompletionRecord record, bool daily)
        {
            var grid = new Grid { Margin = new Thickness(0, 5, 0, 5) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(daily ? 70 : 105) });
            grid.ColumnDefinitions.Add(new ColumnDefinition());

            var check = new CheckBox { IsChecked = true, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(5, 0, 14, 0), Tag = record.Id };
            AutomationProperties.SetName(check, "撤回完成 " + record.Title);
            check.ToolTip = "撤回本期完成记录";
            check.Click += delegate { onUndoCompletion(record); };
            grid.Children.Add(check);

            var stamp = Text(record.ScheduledAt.ToString(daily ? "HH:mm" : "MM/dd HH:mm"), daily ? 18 : 14, Palette.Done);
            stamp.FontFamily = new FontFamily("Cascadia Mono, Consolas, Microsoft YaHei UI");
            Grid.SetColumn(stamp, 1);
            grid.Children.Add(stamp);

            var details = new StackPanel { Margin = new Thickness(8, 5, 8, 5) };
            var title = Text(record.Title, 16, Palette.Done);
            title.TextDecorations = TextDecorations.Strikethrough;
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            details.Children.Add(title);
            details.Children.Add(Text(Labels.HistoryMeta(record), 12, Palette.Muted));
            Grid.SetColumn(details, 2);
            grid.Children.Add(details);
            return new Border { Child = grid, BorderBrush = Palette.Divider, BorderThickness = new Thickness(0, 0, 0, 1) };
        }

        public FrameworkElement BuildTimelineRow(TimelineEvent ev)
        {
            var grid = new Grid { Margin = new Thickness(2, 6, 4, 6) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(116) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition());

            grid.Children.Add(new Border
            {
                Width = 8,
                Height = 8,
                CornerRadius = new CornerRadius(4),
                Background = Palette.TimelineOpFg(ev.Operation),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(2, 0, 10, 0)
            });

            var stamp = Text(ev.OccurredAt.ToString("MM/dd HH:mm:ss"), 12, Palette.Stamp);
            stamp.FontFamily = new FontFamily("Cascadia Mono, Consolas, Microsoft YaHei UI");
            Grid.SetColumn(stamp, 1);
            grid.Children.Add(stamp);

            var badge = new Border
            {
                Background = Palette.TimelineOpBg(ev.Operation),
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(7, 2, 7, 2),
                Margin = new Thickness(0, 0, 10, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = Text(TimelineEvent.OperationLabel(ev.Operation), 12, Palette.TimelineOpFg(ev.Operation))
            };
            Grid.SetColumn(badge, 2);
            grid.Children.Add(badge);

            var details = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var title = Text(ev.Title, 14, Palette.Ink);
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            details.Children.Add(title);

            string cat = String.IsNullOrWhiteSpace(ev.Category) ? Entry.DefaultCategory : ev.Category;
            string meta = String.IsNullOrWhiteSpace(ev.Detail) ? cat : cat + "  ·  " + ev.Detail;
            details.Children.Add(Text(meta, 12, Palette.Muted));
            Grid.SetColumn(details, 3);
            grid.Children.Add(details);

            return new Border { Child = grid, BorderBrush = Palette.Divider, BorderThickness = new Thickness(0, 0, 0, 1) };
        }
    }
}
