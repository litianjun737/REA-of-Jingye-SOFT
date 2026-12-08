using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Shixu;

class Verify
{
    static int Passed;

    static void Check(bool ok, string name)
    {
        if (!ok) throw new Exception("FAIL: " + name);
        Passed++;
        Console.WriteLine("PASS " + name);
    }

    static void Snapshot(Grid page, string path, int w, int h)
    {
        page.Measure(new Size(w, h));
        page.Arrange(new Rect(0, 0, w, h));
        page.UpdateLayout();
        var image = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        image.Render(page);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(image));
        using (var file = File.Create(path)) png.Save(file);
    }

    static string[] Deliver(Agenda agenda, DateTime now)
    {
        var ids = new string[0];
        agenda.DeliverDue(now, due => ids = due.Select(e => e.Id).ToArray());
        return ids;
    }

    static void VerifyReminderRecovery(string folder, DateTime now)
    {
        var path = Path.Combine(folder, "delivery-recovery.xml");
        var agenda = new Agenda(path);
        string id = agenda.Save(null, "弹窗故障样例", now, true);
        var displayFailure = new InvalidOperationException("simulated display failure");
        bool displayFailed = false;
        try
        {
            agenda.DeliverDue(now, due =>
            {
                Check(due.Single().Id == id && !new Agenda(path).Items.Single().Notified,
                    "reminder stays pending on disk until display succeeds");
                throw displayFailure;
            });
        }
        catch (InvalidOperationException ex)
        {
            if (ex != displayFailure) throw;
            displayFailed = true;
        }
        Check(displayFailed && !agenda.Items.Single().Notified && Deliver(new Agenda(path), now).Single() == id,
            "failed display recovers the same reminder on reopen");
        Check(Deliver(new Agenda(path), now).Length == 0, "recovered reminder is saved only once");

        agenda = new Agenda(path);
        string heldId = agenda.Save(null, "写入故障样例", now, true);
        string[] shown = new string[0];
        bool saveFailed = false;
        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            try
            {
                agenda.DeliverDue(now, due => shown = due.Select(e => e.Id).ToArray());
            }
            catch (IOException)
            {
                saveFailed = true;
            }
            Check(saveFailed && shown.SequenceEqual(new[] { heldId }) &&
                !new Agenda(path).Items.Single(e => e.Id == heldId).Notified,
                "failed XML replacement keeps the displayed reminder pending on disk");
        }
        Check(Deliver(agenda, now).Length == 0 && new Agenda(path).Items.Single(e => e.Id == heldId).Notified,
            "running process retries the XML write without showing the reminder again");
    }

    static void VerifyLegacyAgenda(string folder, DateTime now)
    {
        var path = Path.Combine(folder, "legacy-v1.xml");
        File.WriteAllText(path, @"<ArrayOfEntry>
  <Entry><Id>legacy-pending</Id><Title>旧版待提醒</Title><At>2026-11-30T09:30:00</At><Reminder>true</Reminder><Completed>false</Completed><Notified>false</Notified></Entry>
  <Entry><Id>legacy-shown</Id><Title>旧版已提醒</Title><At>2026-11-30T09:30:00</At><Reminder>true</Reminder><Completed>false</Completed><Notified>true</Notified></Entry>
</ArrayOfEntry>");
        var agenda = new Agenda(path);
        Check(Deliver(agenda, now).SequenceEqual(new[] { "legacy-pending" }),
            "legacy v1 XML keeps IDs, schedules, and already notified reminders");

        // Also verify backward-compatible reading of flat-series XML from earlier main branch.
        var flatPath = Path.Combine(folder, "legacy-flat.xml");
        File.WriteAllText(flatPath, @"<ArrayOfEntry>
  <Entry><Id>flat-1</Id><Title>旧平表条目</Title><At>2026-12-05T09:30:00</At><Reminder>true</Reminder><Completed>false</Completed><Notified>false</Notified><SeriesId>s1</SeriesId><Repeat>Weekly</Repeat><Slot>2026-12-05T00:00:00</Slot><Skipped>false</Skipped></Entry>
</ArrayOfEntry>");
        var flatAgenda = new Agenda(flatPath);
        var loadedFlat = flatAgenda.Items.Single();
        Check(loadedFlat.Id == "flat-1" && loadedFlat.Title == "旧平表条目" && loadedFlat.EffectiveCategory == Entry.DefaultCategory,
            "earlier flat-series ArrayOfEntry XML loads without error and keeps ID");
        flatAgenda.Save("flat-1", "旧平表条目改名", new DateTime(2026, 12, 15, 9, 30, 0), true);
        var upgraded = new Agenda(flatPath).Items.Single();
        Check(upgraded.Id == "flat-1" && upgraded.Title == "旧平表条目改名" && upgraded.At == new DateTime(2026, 12, 15, 9, 30, 0),
            "legacy XML upgrades cleanly to v4 AgendaBook while keeping entry ID");
    }

    static void VerifyRecurrenceAndOverrides(string folder)
    {
        var path = Path.Combine(folder, "recurrence.xml");
        var agenda = new Agenda(path);
        var day1 = new DateTime(2026, 12, 1, 9, 0, 0);

        // Daily + completion history + rollback
        var dailyId = agenda.Save(null, "每日站会", day1, true, false,
            new RecurrenceRule { Frequency = RecurrenceFrequency.Daily, Interval = 1 }, "工作");
        Check(Deliver(agenda, day1).SequenceEqual(new[] { dailyId }), "recurring reminder fires on first occurrence");
        Check(Deliver(new Agenda(path), day1.AddMinutes(5)).Length == 0, "recurring reminder deduplicates on reopen");

        agenda.Complete(dailyId, true, day1.AddMinutes(10));
        var reloaded = new Agenda(path);
        var nextDaily = reloaded.Items.Single(e => e.Id == dailyId);
        var completion = reloaded.Completions.Single(c => c.EntryId == dailyId);
        Check(!nextDaily.Completed && !nextDaily.Notified && nextDaily.At == day1.AddDays(1)
            && completion.ScheduledAt == day1 && completion.AdvancedToAt == day1.AddDays(1),
            "completing recurring item records history and advances next period");

        reloaded.UndoCompletion(completion.Id);
        var rolledBack = new Agenda(path);
        var restoredDaily = rolledBack.Items.Single(e => e.Id == dailyId);
        Check(rolledBack.Completions.Count() == 0 && restoredDaily.At == day1 && restoredDaily.Notified,
            "undoing latest completion restores scheduled time and previous notified state");

        // Long-running daily (> 400 days) must never silently stop advancing
        var cursor = day1;
        var dailyRule = new RecurrenceRule { Frequency = RecurrenceFrequency.Daily, Interval = 1 };
        for (int i = 0; i < 450; i++) cursor = RecurrenceCalculator.Next(cursor, dailyRule);
        Check(cursor == day1.AddDays(450), "daily recurrence advances beyond 400 periods without cap");

        // Overdue catch-up: completing 5 days late advances past asOf without redundant intermediate prompts
        var lateNext = RecurrenceCalculator.AdvanceAfterCompletion(day1, dailyRule, day1.AddDays(5).AddHours(2));
        Check(lateNext == day1.AddDays(6), "overdue recurring completion catches up to future slot");

        // Single-occurrence override (BaseAt) returns to original grid on next period
        var weeklyId = agenda.Save(null, "每周复盘", new DateTime(2026, 12, 7, 10, 0, 0), true, false,
            new RecurrenceRule { Frequency = RecurrenceFrequency.Weekly, Interval = 1 }, "工作");
        agenda.RescheduleOccurrence(weeklyId, new DateTime(2026, 12, 9, 15, 0, 0));
        var overridden = new Agenda(path).Items.Single(e => e.Id == weeklyId);
        Check(overridden.HasOccurrenceOverride && overridden.At == new DateTime(2026, 12, 9, 15, 0, 0)
            && overridden.BaseAt == new DateTime(2026, 12, 7, 10, 0, 0),
            "single-occurrence reschedule stores BaseAt without mutating series grid");
        agenda.Complete(weeklyId, true, new DateTime(2026, 12, 9, 16, 0, 0));
        var afterOverride = new Agenda(path).Items.Single(e => e.Id == weeklyId);
        Check(!afterOverride.HasOccurrenceOverride && afterOverride.At == new DateTime(2026, 12, 14, 10, 0, 0),
            "completing overridden occurrence returns next period to original weekly anchor");

        // Skip current period advances without adding completion history
        int compBeforeSkip = agenda.Completions.Count();
        agenda.SkipOccurrence(weeklyId, new DateTime(2026, 12, 14, 9, 0, 0));
        var afterSkip = new Agenda(path).Items.Single(e => e.Id == weeklyId);
        Check(afterSkip.At == new DateTime(2026, 12, 21, 10, 0, 0) && afterSkip.Notified == false
            && new Agenda(path).Completions.Count() == compBeforeSkip,
            "skipping current occurrence advances schedule without recording completion");

        // Monthly anchor clamping & recovery (Jan 31 -> Feb 28 -> Mar 31)
        var monthlyRule = RecurrenceRule.Normalize(new RecurrenceRule { Frequency = RecurrenceFrequency.Monthly, Interval = 1 }, new DateTime(2027, 1, 31, 10, 0, 0));
        var feb = RecurrenceCalculator.Next(new DateTime(2027, 1, 31, 10, 0, 0), monthlyRule);
        var mar = RecurrenceCalculator.Next(feb, monthlyRule);
        Check(feb == new DateTime(2027, 2, 28, 10, 0, 0) && mar == new DateTime(2027, 3, 31, 10, 0, 0),
            "monthly anchor clamps short month and recovers original day");

        // Weekdays skips Saturday and Sunday
        var fri = new DateTime(2026, 12, 4, 9, 0, 0);
        var mon = RecurrenceCalculator.Next(fri, new RecurrenceRule { Frequency = RecurrenceFrequency.Weekdays, Interval = 1 });
        Check(mon == new DateTime(2026, 12, 7, 9, 0, 0), "weekdays recurrence skips weekend");

        // Lunar monthly & yearly recurrence
        var lunarStart = new DateTime(2026, 2, 17, 9, 0, 0); // 农历正月初一
        var lunarRule = RecurrenceRule.Normalize(new RecurrenceRule { Frequency = RecurrenceFrequency.Yearly, Interval = 1, Calendar = "Lunar" }, lunarStart);
        var lunarNext = RecurrenceCalculator.Next(lunarStart, lunarRule);
        Check(RecurrenceCalculator.FormatLunarDate(lunarStart) == "正月初一"
            && RecurrenceCalculator.FormatLunarDate(lunarNext) == "正月初一"
            && lunarNext.Year == 2027,
            "lunar yearly recurrence preserves lunar month and day across years");
    }

    static void VerifyTeamAndTransfer(string folder)
    {
        var store = new InMemoryAgendaStore();
        var agenda = new Agenda(store);
        var at = new DateTime(2026, 12, 8, 10, 0, 0);

        // Atomic SaveWithAssignment + All completion mode
        string teamAllId = agenda.SaveWithAssignment(null, "发版评审", at, true, false, null, "工作",
            TeamCompletionMode.All, new[] { "张三", "李四" });
        agenda.CompleteMember(teamAllId, "张三", true, at);
        Check(!agenda.Items.Single(e => e.Id == teamAllId).Completed, "team All mode stays pending when only one member completes");
        agenda.CompleteMember(teamAllId, "李四", true, at.AddMinutes(5));
        Check(agenda.Items.Single(e => e.Id == teamAllId).Completed, "team All mode completes when all members finish");

        // Bug fix verification: unchecking main checkbox resets member states cleanly
        agenda.Complete(teamAllId, false, at.AddMinutes(6));
        var afterUncheck = agenda.Items.Single(e => e.Id == teamAllId);
        Check(!afterUncheck.Completed && afterUncheck.Assignment.CompletedCount() == 0,
            "restoring non-recurring team task resets member progress to stay consistent");

        // Checking main checkbox on non-recurring team task satisfies member states
        agenda.Complete(teamAllId, true, at.AddMinutes(7));
        var afterCheck = agenda.Items.Single(e => e.Id == teamAllId);
        Check(afterCheck.Completed && afterCheck.Assignment.IsSatisfied(),
            "completing non-recurring team task keeps assignment invariant satisfied");

        // Team Any mode on recurring task advances schedule, logs CompletedBy, and resets members
        string teamRecurId = agenda.SaveWithAssignment(null, "值班巡检", at, true, false,
            new RecurrenceRule { Frequency = RecurrenceFrequency.Daily, Interval = 1 }, "运维",
            TeamCompletionMode.Any, new[] { "王五", "赵六" });
        agenda.CompleteMember(teamRecurId, "王五", true, at.AddMinutes(10));
        var advancedTeam = agenda.Items.Single(e => e.Id == teamRecurId);
        var teamComp = agenda.Completions.Single(c => c.EntryId == teamRecurId);
        Check(advancedTeam.At == at.AddDays(1) && advancedTeam.Assignment.CompletedCount() == 0 && teamComp.CompletedBy == "王五",
            "team Any mode on recurring entry records CompletedBy, advances slot, and resets member progress");

        // SkipOccurrence on recurring team task also resets partial member progress
        string teamAllRecurId = agenda.SaveWithAssignment(null, "周度联调", at, true, false,
            new RecurrenceRule { Frequency = RecurrenceFrequency.Weekly, Interval = 1 }, "研发",
            TeamCompletionMode.All, new[] { "甲", "乙" });
        agenda.CompleteMember(teamAllRecurId, "甲", true, at);
        agenda.SkipOccurrence(teamAllRecurId, at);
        var skippedTeam = agenda.Items.Single(e => e.Id == teamAllRecurId);
        Check(skippedTeam.At == at.AddDays(7) && skippedTeam.Assignment.CompletedCount() == 0,
            "skipping recurring team entry advances slot and clears partial member progress");

        // Search by title, category, and member
        Check(agenda.Search("王五").Single().Id == teamRecurId, "search matches assigned team member");
        Check(agenda.Search("", "运维").Single().Id == teamRecurId, "search filters by category");

        // Export Markdown & JSON + idempotent MergeFrom + Delete
        var snapshot = agenda.ExportSnapshot();
        string md = AgendaTransfer.ExportMarkdown(snapshot);
        string json = AgendaTransfer.ExportJson(snapshot);
        Check(md.Contains("## 工作") && md.Contains("王五") && json.Contains("\"version\": 4"),
            "export generates structured Markdown and v4 JSON");

        var targetStore = new InMemoryAgendaStore();
        int firstMerge = AgendaTransfer.Migrate(store, targetStore);
        int secondMerge = AgendaTransfer.Migrate(store, targetStore);
        Check(firstMerge == snapshot.Entries.Count + snapshot.Completions.Count && secondMerge == 0,
            "cross-store migration and merge are idempotent");

        agenda.Delete(teamAllId);
        Check(agenda.Items.All(e => e.Id != teamAllId), "delete removes entry cleanly");
        Check(Labels.Status(advancedTeam).Contains("运维") && Labels.Status(advancedTeam).Contains("任一完成"),
            "shared Labels formats category, recurrence, and team assignment consistently");
    }

    static void VerifyNaturalTimeAndMetadata(string root)
    {
        var now = new DateTime(2026, 12, 8, 10, 15, 0); // 周二

        var p1 = NaturalTimeParser.Parse("明天下午3点 评审方案", now);
        Check(p1.HasTime && p1.At == new DateTime(2026, 12, 9, 15, 0, 0) && p1.Title == "评审方案",
            "natural parser resolves tomorrow afternoon and strips phrase");

        var p2 = NaturalTimeParser.Parse("半小时后 回电话", now);
        Check(p2.HasTime && p2.At == new DateTime(2026, 12, 8, 10, 45, 0) && p2.Title == "回电话",
            "natural parser resolves relative half-hour duration");

        var p3 = NaturalTimeParser.Parse("下周三 10:30 产品对齐", now);
        Check(p3.HasTime && p3.At == new DateTime(2026, 12, 16, 10, 30, 0) && p3.Title == "产品对齐",
            "natural parser resolves next weekday with clock");

        var p4 = NaturalTimeParser.Parse("12月20日 项目结项", now);
        Check(p4.HasTime && p4.At == new DateTime(2026, 12, 20, 9, 0, 0) && p4.Title == "项目结项",
            "natural parser resolves explicit month-day with default 09:00");

        var p5 = NaturalTimeParser.Parse("!明早 核对账单", now);
        Check(p5.HasTime && p5.At == new DateTime(2026, 12, 9, 8, 0, 0) && p5.SuggestedImportant && p5.Title == "核对账单",
            "natural parser detects important prefix and morning slot");

        var p6 = NaturalTimeParser.Parse("普通无时间待办", now);
        Check(!p6.HasTime && p6.Title == "普通无时间待办",
            "natural parser leaves timeless todo untouched");

        var p7 = NaturalTimeParser.Parse("明天", now);
        Check(p7.HasTime && p7.Title == "明天",
            "natural parser keeps fallback title when input is time-only");

        var metaPath = Path.Combine(root, "meta.xml");
        var metaAgenda = new Agenda(metaPath);
        var mid = metaAgenda.Save(null, "关键里程碑", new DateTime(2026, 12, 10, 9, 0, 0), true, false, null, "工作", true, "coral");
        metaAgenda.Save(mid, "关键里程碑（改名）", new DateTime(2026, 12, 10, 9, 0, 0), true);
        var reloadedMeta = new Agenda(metaPath).Items.Single(e => e.Id == mid);
        Check(reloadedMeta.Important && reloadedMeta.ColorTag == "coral",
            "important and colorTag survive reload and are preserved when omitted on rename");

        var badColorId = metaAgenda.Save(null, "非法色标归一", new DateTime(2026, 12, 10, 11, 0, 0), false, false, null, "工作", false, "neon-pink");
        Check(metaAgenda.Items.Single(e => e.Id == badColorId).ColorTag == "",
            "invalid colorTag normalizes to empty string");

        var snap = metaAgenda.ExportSnapshot();
        Check(AgendaTransfer.ExportMarkdown(snap).Contains("重要")
            && AgendaTransfer.ExportJson(snap).Contains("\"important\": true")
            && AgendaTransfer.ExportJson(snap).Contains("\"colorTag\": \"coral\""),
            "markdown and json export include important and colorTag");
        Check(Labels.Status(reloadedMeta).Contains("★ 重要") && Labels.ReminderSummary(reloadedMeta, now).Contains("珊瑚红"),
            "shared Labels formats important flag and reminder summary");
    }

    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            var path = Path.Combine(args[0], "fixture.xml");
            var agenda = new Agenda(path);
            var a = new DateTime(2026, 11, 30, 9, 30, 0);
            var b = a.AddMinutes(5);
            var id = agenda.Save(null, "改期样例", a, true);
            agenda.Save(id, "改期样例", b, true);
            agenda = new Agenda(path);
            Check(agenda.Items.Single().At == b, "reschedule survives reload");
            Check(Deliver(agenda, a).Length == 0, "old reminder suppressed");
            Check(Deliver(agenda, b).Single() == id, "new reminder fires");
            Check(Deliver(new Agenda(path), b.AddDays(1)).Length == 0, "delivered state survives reload");
            agenda.Save(id, "更名", b, true);
            Check(Deliver(agenda, b).Length == 0, "rename does not rearm");
            agenda.Save(id, "改期", b.AddHours(2), true);
            agenda.Complete(id, true);
            Check(Deliver(new Agenda(path), b.AddDays(1)).Length == 0, "completed reminder stays quiet");
            agenda.Complete(id, false);
            Check(Deliver(new Agenda(path), b.AddDays(1)).Length == 1, "missed reminder on reopen");
            agenda = new Agenda(path);
            agenda.Save(null, "静音", a, false);
            Check(Deliver(agenda, b.AddDays(2)).Length == 0, "disabled reminder stays quiet");
            var count = agenda.Items.Count();
            try { agenda.Save(null, "  ", a, true); } catch (ArgumentException) { }
            Check(agenda.Items.Count() == count, "blank title rejected");

            VerifyReminderRecovery(args[0], b);
            VerifyLegacyAgenda(args[0], b);
            VerifyRecurrenceAndOverrides(args[0]);
            VerifyTeamAndTransfer(args[0]);
            VerifyNaturalTimeAndMetadata(args[0]);

            // WPF UI, DeskList, CaptureDialog, Category/Search, and Offscreen Snapshots
            var sample = new Agenda(Path.Combine(args[0], "sample.xml"));
            var today = DateTime.Today;
            sample.Complete(sample.Save(null, "整理本周项目清单", today.AddHours(9), false, false, null, "工作"), true);
            sample.SaveWithAssignment(null, "讨论日历视图设计", today.AddHours(10).AddMinutes(30), true, false, null, "工作",
                TeamCompletionMode.All, new[] { "产品", "设计" }, true, "teal");
            sample.Save(null, "复核改期提醒用例", today.AddHours(14), true, false,
                new RecurrenceRule { Frequency = RecurrenceFrequency.Weekly, Interval = 1 }, "研发", false, "amber");
            sample.Save(null, "留半小时读书", today.AddHours(20), false, false, null, "个人");

            var planner = new Planner(sample);
            var page = planner.Page;
            planner.Content = null;
            page.Language = XmlLanguage.GetLanguage("zh-CN");
            Check(((StackPanel)page.FindName("Rows")).Children.Count == 4, "day view shows four fixtures");
            Snapshot(page, Path.Combine(args[1], "preview.png"), 960, 625);

            ((TextBox)page.FindName("SearchInput")).Text = "日历";
            Check(((StackPanel)page.FindName("Rows")).Children.Count == 1, "search input filters visible rows");
            ((TextBox)page.FindName("SearchInput")).Text = "";

            ((Button)page.FindName("DoneView")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(((StackPanel)page.FindName("Rows")).Children.Count == 1, "completed view");
            ((Button)page.FindName("PendingView")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(((StackPanel)page.FindName("Rows")).Children.Count == 3, "pending view");
            ((Button)page.FindName("Next")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(((StackPanel)page.FindName("Empty")).Visibility == Visibility.Visible, "week navigation / empty state");

            var editor = Layouts.Load("Editor.xaml");
            Check(editor.FindName("SaveButton") != null && editor.FindName("TimeInput") != null
                && editor.FindName("CategoryInput") != null && editor.FindName("RepeatInput") != null
                && editor.FindName("CalendarInput") != null && editor.FindName("IntervalInput") != null
                && editor.FindName("TeamModeInput") != null && editor.FindName("TeamMembersInput") != null
                && editor.FindName("OccurrenceOnlyInput") != null && editor.FindName("SkipButton") != null
                && editor.FindName("DeleteButton") != null && editor.FindName("ImportantInput") != null
                && editor.FindName("ColorTagInput") != null,
                "editor exposes category, recurrence, lunar, team, override, skip, delete, important, and color controls");
            foreach (var name in new[] { "OccurrenceOnlyInput", "SkipButton", "DeleteButton" })
                ((FrameworkElement)editor.FindName(name)).Visibility = Visibility.Visible;
            ((TextBlock)editor.FindName("FormHeading")).Text = "编辑日程";
            ((TextBox)editor.FindName("TitleInput")).Text = "每周复盘";
            Snapshot(editor, Path.Combine(args[1], "editor-preview.png"), 440, 690);

            var lines = TodoExtractor.Extract("- [ ] 核对议程\n- [x] 上次已做\n1. 约时间\n\n☐ 联系设计师\n2026.12.01 样稿").Select(c => c.Title).ToArray();
            Check(lines.SequenceEqual(new[] { "核对议程", "约时间", "联系设计师", "2026.12.01 样稿" }), "extract open checklist lines and preserve dates");

            var capture = new CaptureDialog(sample);
            ((TextBox)capture.Page.FindName("SourceText")).Text = "整理图纸\n约时间";
            Check(((StackPanel)capture.Page.FindName("Choices")).Children.Count == 2, "capture preview selectable rows");
            ((TextBox)capture.Page.FindName("SourceText")).Text = "周例会纪要\n待办：核对数据\n李工负责提交初稿";
            Check(((StackPanel)capture.Page.FindName("Choices")).Children.OfType<CheckBox>()
                .Where(c => c.IsChecked == true).Select(c => (string)c.Tag).SequenceEqual(new[] { "核对数据", "李工负责提交初稿" }),
                "action extraction separates meeting context from tasks");

            sample.Capture(lines.Take(2), "工作");
            var unscheduled = sample.Items.First(e => e.Unscheduled);
            Check(new Agenda(Path.Combine(args[0], "sample.xml")).Items.Count(e => e.Unscheduled) == 2
                && unscheduled.EffectiveCategory == "工作", "batch persists as unscheduled with category");
            int before = sample.Items.Count();
            try { sample.Capture(new[] { "未提交行", new string('X', 181) }); } catch (ArgumentException) { }
            Check(sample.Items.Count() == before, "invalid batch is atomic");
            var unscheduledIds = sample.Items.Where(e => e.Unscheduled).Select(e => e.Id).ToArray();
            Check(!Deliver(sample, today.AddYears(1)).Intersect(unscheduledIds).Any(), "unscheduled not notified");

            var desk = new DeskList(sample, delegate { ((Button)page.FindName("PendingView")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); });
            var deskRows = (StackPanel)desk.Page.FindName("DeskRows");
            ((ComboBox)desk.Page.FindName("Scope")).SelectedIndex = 2;
            Check(deskRows.Children.Count == 2, "desktop filters unscheduled");
            var toggle = deskRows.Children.OfType<CheckBox>().Single(c => (string)c.Tag == unscheduled.Id);
            toggle.IsChecked = true;
            toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(deskRows.Children.Count == 1 && ((StackPanel)page.FindName("Rows")).Children.Count == 4 &&
                new Agenda(Path.Combine(args[0], "sample.xml")).Items.Single(e => e.Id == unscheduled.Id).Completed,
                "desktop check updates shared main view and disk");

            var showDone = (CheckBox)desk.Page.FindName("IncludeDone");
            showDone.IsChecked = true;
            showDone.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var restore = deskRows.Children.OfType<CheckBox>().Single(c => (string)c.Tag == unscheduled.Id);
            restore.IsChecked = false;
            restore.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(!sample.Items.Single(e => e.Id == unscheduled.Id).Completed, "desktop restores completed task");

            var slider = (Slider)desk.Page.FindName("Transparency");
            slider.Value = 45;
            Check(Math.Abs(((Border)desk.Page.FindName("Surface")).Background.Opacity - .55) < .001 && desk.Page.Opacity == 1,
                "background transparency preserves content opacity");
            var pin = (CheckBox)desk.Page.FindName("Pin");
            pin.IsChecked = false;
            pin.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(!desk.Topmost, "desktop pin switch");

            sample.Save(unscheduled.Id, unscheduled.Title, b, true);
            Check(!sample.Items.Single(e => e.Id == unscheduled.Id).Unscheduled, "captured task can be scheduled");
            ((ComboBox)desk.Page.FindName("Scope")).SelectedIndex = 0;
            slider.Value = 15;
            var deskPage = desk.Page;
            desk.Content = null;
            Snapshot(deskPage, Path.Combine(args[1], "desktop-preview.png"), 350, 420);

            var scheduledToggle = deskRows.Children.OfType<CheckBox>().Single(c => (string)c.Tag == unscheduled.Id);
            scheduledToggle.IsChecked = true;
            scheduledToggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var reopened = new Agenda(Path.Combine(args[0], "sample.xml"));
            Check(reopened.Items.Single(e => e.Id == unscheduled.Id).Completed &&
                !Deliver(reopened, b).Contains(unscheduled.Id), "desktop completion suppresses a scheduled reminder after reopen");

            var recurringId = sample.Save(null, "每日复盘", today.AddHours(18), true, false,
                new RecurrenceRule { Frequency = RecurrenceFrequency.Daily, Interval = 1 });
            desk.Refresh();
            var recurringToggle = deskRows.Children.OfType<CheckBox>().Single(c => (string)c.Tag == recurringId);
            recurringToggle.IsChecked = true;
            recurringToggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var afterDeskRecur = new Agenda(Path.Combine(args[0], "sample.xml"));
            Check(afterDeskRecur.Completions.Any(c => c.EntryId == recurringId)
                && afterDeskRecur.Items.Single(e => e.Id == recurringId).At > DateTime.Now,
                "desktop completion of recurring item logs history and advances schedule");

            ((Button)page.FindName("DoneView")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(((StackPanel)page.FindName("Rows")).Children.Count == 3,
                "done view shows recurring completion history alongside completed one-offs");

            // Inline quick capture in main window (NLP capsule, dismiss, preset micro-panel) and desk window
            ((Button)page.FindName("PendingView")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var quickInput = (TextBox)page.FindName("QuickInput");
            quickInput.Text = "明天下午3点 同步进度";
            Check(((WrapPanel)page.FindName("QuickCapsuleBar")).Visibility == Visibility.Visible
                && ((TextBlock)page.FindName("QuickCapsuleText")).Text.Contains("15:00"),
                "inline quick input detects Chinese time and shows capsule");

            ((Button)page.FindName("QuickClearTime")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            ((Button)page.FindName("QuickAddButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var dismissedEntry = sample.Items.Single(e => e.Title == "明天下午3点 同步进度");
            Check(dismissedEntry.Unscheduled && !dismissedEntry.Reminder,
                "dismissing quick capsule saves entry as unscheduled todo");

            ((Button)page.FindName("QuickPanelToggle")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(((Border)page.FindName("QuickPanel")).Visibility == Visibility.Visible,
                "quick preset micro-panel expands on toggle");
            quickInput.Text = "发版复核";
            ((Button)page.FindName("QuickDayTomorrow")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            ((Button)page.FindName("QuickTime18")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            ((Button)page.FindName("QuickImportantToggle")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var coralSwatch = ((StackPanel)page.FindName("QuickColorSwatches")).Children.OfType<Button>()
                .Single(btn => String.Equals(Convert.ToString(btn.Tag), "coral", StringComparison.Ordinal));
            coralSwatch.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            ((Button)page.FindName("QuickAddButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var presetEntry = sample.Items.Single(e => e.Title == "发版复核");
            Check(!presetEntry.Unscheduled && presetEntry.At == today.AddDays(1).AddHours(18)
                && presetEntry.Important && presetEntry.ColorTag == "coral",
                "quick micro-panel saves preset date, time, important flag, and color tag");

            var deskQuick = (TextBox)desk.Page.FindName("DeskQuickInput");
            deskQuick.Text = "明天9点 浮窗快录验证";
            Check(((Border)desk.Page.FindName("DeskQuickCapsule")).Visibility == Visibility.Visible,
                "desktop quick input displays detected time capsule");
            ((Button)desk.Page.FindName("DeskQuickAdd")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var deskAdded = new Agenda(Path.Combine(args[0], "sample.xml")).Items.Single(e => e.Title == "浮窗快录验证");
            Check(!deskAdded.Unscheduled && deskAdded.At == today.AddDays(1).AddHours(9) && deskAdded.Reminder,
                "desktop quick capture persists parsed reminder and syncs shared agenda");

            Console.WriteLine("TOTAL PASSED: " + Passed);
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
    }
}
