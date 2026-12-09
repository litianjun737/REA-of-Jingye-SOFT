using System;
using System.Collections.Generic;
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

    static void Snapshot(FrameworkElement page, string path, int w, int h)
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

    static void SnapshotOnDesktopBackdrop(FrameworkElement page, string path, int w, int h)
    {
        var backdrop = new Grid { Width = w, Height = h };
        backdrop.Background = new LinearGradientBrush(
            Color.FromRgb(22, 118, 210),
            Color.FromRgb(10, 62, 138),
            new Point(0, 0),
            new Point(1, 1));
        var glow = new Border
        {
            Width = w * 0.72,
            Height = h * 0.45,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(-30, 0, 0, 0),
            CornerRadius = new CornerRadius(14),
            Background = new SolidColorBrush(Color.FromArgb(46, 120, 210, 255)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(72, 165, 232, 255)),
            BorderThickness = new Thickness(1)
        };
        backdrop.Children.Add(glow);
        var host = new Border { Padding = new Thickness(12), Child = page };
        backdrop.Children.Add(host);
        Snapshot(backdrop, path, w, h);
        host.Child = null;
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
        Check(firstMerge == snapshot.Entries.Count + snapshot.Completions.Count + snapshot.Timeline.Count && secondMerge == 0,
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

    static string[] DeliverWithPolicy(Agenda agenda, DateTime now, ReminderPolicy policy, bool isStartup = false)
    {
        var ids = new List<string>();
        agenda.DeliverDue(now, policy, due => ids.AddRange(due.Select(e => e.Id)), isStartup);
        return ids.ToArray();
    }

    static void VerifySnoozeAndReminderPolicy(string root, string outDir)
    {
        // 1. 单次条目 Snooze 重装提醒并落盘
        var snoozePath = Path.Combine(root, "snooze.xml");
        var agenda = new Agenda(snoozePath);
        var t0 = new DateTime(2026, 12, 8, 9, 0, 0);
        var oneOffId = agenda.Save(null, "提交周报", t0, true, false, null, "工作", false, "teal");
        Check(Deliver(agenda, t0).Single() == oneOffId, "snooze fixture fires initially");
        agenda.Snooze(oneOffId, TimeSpan.FromMinutes(15), t0);
        var reloadedSnooze = new Agenda(snoozePath);
        Check(reloadedSnooze.Items.Single(e => e.Id == oneOffId).At == t0.AddMinutes(15)
            && !reloadedSnooze.Items.Single(e => e.Id == oneOffId).Notified,
            "one-off snooze updates reminder slot and rearms delivery on disk");
        Check(Deliver(reloadedSnooze, t0.AddMinutes(14)).Length == 0
            && Deliver(reloadedSnooze, t0.AddMinutes(15)).Single() == oneOffId,
            "one-off snooze stays quiet before delay and fires at snoozed time");

        // 2. 周期条目连续多次 Snooze 仍保持原始 BaseAt 锚点，完成后回到原周期网格
        var wed10 = new DateTime(2026, 12, 9, 10, 0, 0);
        var recurId = reloadedSnooze.Save(null, "周三同步", wed10, true, false,
            new RecurrenceRule { Frequency = RecurrenceFrequency.Weekly, Interval = 1 }, "研发", true, "amber");
        reloadedSnooze.Snooze(recurId, TimeSpan.FromMinutes(15), wed10);
        reloadedSnooze.Snooze(recurId, TimeSpan.FromMinutes(30), wed10.AddMinutes(15));
        var snoozedRecur = reloadedSnooze.Items.Single(e => e.Id == recurId);
        Check(snoozedRecur.At == wed10.AddMinutes(45) && snoozedRecur.BaseAt == wed10,
            "repeated snooze on recurring entry preserves original BaseAt anchor");
        reloadedSnooze.Complete(recurId, true, wed10.AddMinutes(46));
        var nextRecur = reloadedSnooze.Items.Single(e => e.Id == recurId);
        Check(nextRecur.At == wed10.AddDays(7) && nextRecur.BaseAt == DateTime.MinValue,
            "completing snoozed recurring entry returns next period to original weekly anchor");

        // 3. 已完成条目禁止 Snooze
        reloadedSnooze.Complete(oneOffId, true, t0.AddMinutes(20));
        bool rejectedCompletedSnooze = false;
        try { reloadedSnooze.Snooze(oneOffId, TimeSpan.FromMinutes(5), t0.AddMinutes(20)); }
        catch (InvalidOperationException) { rejectedCompletedSnooze = true; }
        Check(rejectedCompletedSnooze, "completed entry rejects snooze");

        // 4. 重要事项间隔追提醒 vs 普通事项一次性提醒
        var followAgenda = new Agenda(new InMemoryAgendaStore());
        var impId = followAgenda.Save(null, "客户紧急回电", t0, true, false, null, "工作", true, "coral");
        var normId = followAgenda.Save(null, "普通查阅", t0, true, false, null, "工作", false, "");
        var repeatPolicy = new ReminderPolicy { ImportantRepeatMinutes = 15, StartupCatchup = true, HolidayDoNotDisturb = false };
        var firstWave = DeliverWithPolicy(followAgenda, t0, repeatPolicy);
        Check(firstWave.Contains(impId) && firstWave.Contains(normId), "initial wave delivers both important and normal entries");
        Check(DeliverWithPolicy(followAgenda, t0.AddMinutes(10), repeatPolicy).Length == 0,
            "important follow-up stays quiet before repeat interval");
        var secondWave = DeliverWithPolicy(followAgenda, t0.AddMinutes(15), repeatPolicy);
        Check(secondWave.Length == 1 && secondWave[0] == impId,
            "important entry repeats at configured interval while normal entry stays quiet");
        var thirdWave = DeliverWithPolicy(followAgenda, t0.AddMinutes(30), repeatPolicy);
        Check(thirdWave.Length == 1 && thirdWave[0] == impId,
            "important entry continues repeating until completed");
        followAgenda.Complete(impId, true, t0.AddMinutes(31));
        Check(DeliverWithPolicy(followAgenda, t0.AddMinutes(45), repeatPolicy).Length == 0,
            "completing important entry stops follow-up reminders");

        // 5. 启动补发关闭时静默吞掉历史遗漏，但后续新到期正常触发
        var startupAgenda = new Agenda(new InMemoryAgendaStore());
        var missedId = startupAgenda.Save(null, "离线遗漏事项", t0, true);
        var freshId = startupAgenda.Save(null, "启动后新到期", t0.AddHours(1).AddMinutes(5), true);
        var noCatchupPolicy = new ReminderPolicy { StartupCatchup = false, ImportantRepeatMinutes = 0 };
        Check(DeliverWithPolicy(startupAgenda, t0.AddHours(1), noCatchupPolicy, true).Length == 0,
            "disabling startup catchup suppresses missed reminders on startup");
        Check(DeliverWithPolicy(startupAgenda, t0.AddHours(1).AddMinutes(1), noCatchupPolicy, false).Length == 0,
            "suppressed startup reminders do not re-fire on next tick");
        Check(DeliverWithPolicy(startupAgenda, t0.AddHours(1).AddMinutes(5), noCatchupPolicy, false).Single() == freshId,
            "newly due reminder still fires normally after startup suppression");
        Check(startupAgenda.Items.Single(e => e.Id == missedId).Notified,
            "suppressed missed entry is marked notified");

        // 6. 节假日免打扰（共享 HolidayCalendar）
        var nationalDay = new DateTime(2026, 10, 1, 9, 0, 0);
        Check(HolidayCalendar.IsHoliday(nationalDay) && HolidayCalendar.HolidayName(nationalDay) == "国庆节",
            "HolidayCalendar identifies statutory holiday");
        var dndAgenda = new Agenda(new InMemoryAgendaStore());
        var holId = dndAgenda.Save(null, "节假日免打扰校验", nationalDay, true);
        var dndPolicy = new ReminderPolicy { HolidayDoNotDisturb = true };
        Check(DeliverWithPolicy(dndAgenda, nationalDay, dndPolicy).Length == 0,
            "holiday DND suppresses reminder delivery on statutory holiday");
        var workdayAfter = new DateTime(2026, 10, 8, 9, 0, 0);
        Check(DeliverWithPolicy(dndAgenda, workdayAfter, dndPolicy).Single() == holId,
            "holiday DND resumes reminder delivery on workday");

        // 7. XmlPolicyStore 独立持久化与预设解析校验
        var policyPath = Path.Combine(root, "reminder-policy.xml");
        var policyStore = new XmlPolicyStore(policyPath);
        policyStore.Save(new ReminderPolicy
        {
            StartupCatchup = false,
            AutoCloseNormal = false,
            NormalAutoCloseSeconds = 45,
            ImportantRepeatMinutes = 20,
            HolidayDoNotDisturb = true,
            SnoozePresetsMinutes = ReminderPolicy.ParseSnoozePresets("5, 30, 120")
        });
        var loadedPolicy = new XmlPolicyStore(policyPath).Load();
        Check(!loadedPolicy.StartupCatchup && !loadedPolicy.AutoCloseNormal && loadedPolicy.NormalAutoCloseSeconds == 45
            && loadedPolicy.ImportantRepeatMinutes == 20 && loadedPolicy.HolidayDoNotDisturb
            && loadedPolicy.SnoozePresetsMinutes.SequenceEqual(new[] { 5, 30, 120 }),
            "XmlPolicyStore persists and reloads all reminder policy settings independently");

        // 8. 交互式 Toast 提醒卡片与 ReminderSettings.xaml 控件及离屏预览验证
        string snoozedId = null;
        int snoozedMin = 0;
        string completedId = null;
        var cardEntry = new Entry
        {
            Id = "toast-1",
            Title = "评审第二阶段提醒延时卡片",
            Category = "产品",
            At = new DateTime(2026, 12, 8, 15, 0, 0),
            Reminder = true,
            Important = true,
            ColorTag = "coral"
        };
        var defaultPolicy = ReminderPolicy.CreateDefault();
        var card = Toast.BuildReminderCard(
            cardEntry,
            defaultPolicy,
            (id, min) => { snoozedId = id; snoozedMin = min; },
            id => { completedId = id; },
            null);
        var cardButtons = FindVisualButtons(card);
        var btn15 = cardButtons.Single(b => b.Tag is int && (int)b.Tag == 15);
        var btnComplete = cardButtons.Single(b => String.Equals(Convert.ToString(b.Tag), "complete", StringComparison.Ordinal));
        btn15.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        btnComplete.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(snoozedId == "toast-1" && snoozedMin == 15 && completedId == "toast-1",
            "interactive Toast card wires snooze preset and complete callbacks");
        Snapshot(card, Path.Combine(outDir, "toast-preview.png"), 348, 160);

        var settingsPage = Layouts.Load("ReminderSettings.xaml");
        Check(settingsPage.FindName("StartupCatchupInput") != null
            && settingsPage.FindName("AutoCloseNormalInput") != null
            && settingsPage.FindName("AutoCloseSecondsInput") != null
            && settingsPage.FindName("HolidayDndInput") != null
            && settingsPage.FindName("ImportantIntervalInput") != null
            && settingsPage.FindName("SnoozePresetsInput") != null
            && settingsPage.FindName("SavePolicyButton") != null,
            "ReminderSettings.xaml exposes all policy controls");
        ((CheckBox)settingsPage.FindName("StartupCatchupInput")).IsChecked = true;
        ((CheckBox)settingsPage.FindName("AutoCloseNormalInput")).IsChecked = true;
        ((TextBox)settingsPage.FindName("AutoCloseSecondsInput")).Text = "60";
        ((TextBox)settingsPage.FindName("ImportantIntervalInput")).Text = "15";
        ((TextBox)settingsPage.FindName("SnoozePresetsInput")).Text = "5, 15, 60";
        Snapshot(settingsPage, Path.Combine(outDir, "settings-preview.png"), 540, 675);
    }

    static void VerifyDisplayPreferenceAndPersistence(string root, string outDir)
    {
        // 1. XmlDisplayPreferenceStore 持久化与越界钳制
        var prefPath = Path.Combine(root, "display-preference.xml");
        var prefStore = new XmlDisplayPreferenceStore(prefPath);
        prefStore.Save(new DisplayPreference
        {
            CompletedEffect = CompletedDisplayMode.SinkBottom,
            WeekStartsOnSunday = true,
            MainTopmost = true,
            EnableGlobalHotkeys = false,
            MainTransparency = 30,
            PinnedCategories = new List<string> { "工作", "研发" },
            DeskPin = false,
            DeskTransparency = 35,
            DeskHasPosition = true,
            DeskLeft = 220,
            DeskTop = 140,
            DeskWidth = 360,
            DeskHeight = 400
        });
        var loaded = new XmlDisplayPreferenceStore(prefPath).Load();
        Check(loaded.CompletedEffect == CompletedDisplayMode.SinkBottom
            && loaded.WeekStartsOnSunday && loaded.MainTopmost && !loaded.EnableGlobalHotkeys
            && Math.Abs(loaded.MainTransparency - 30) < 0.001
            && loaded.PinnedCategories.SequenceEqual(new[] { "工作", "研发" })
            && !loaded.DeskPin && Math.Abs(loaded.DeskTransparency - 35) < 0.001
            && loaded.DeskHasPosition && Math.Abs(loaded.DeskLeft - 220) < 0.001,
            "XmlDisplayPreferenceStore persists and reloads all display preferences");

        var clamped = new DisplayPreference { MainTransparency = 99, DeskTransparency = 99, MonthTransparency = 99, WeekTransparency = -5, DeskWidth = 100, DeskHeight = 50, EmbedOnDesktop = true, MainTopmost = true }.Normalize();
        Check(Math.Abs(clamped.MainTransparency - 65) < 0.001
            && Math.Abs(clamped.DeskTransparency - 65) < 0.001
            && Math.Abs(clamped.MonthTransparency - 65) < 0.001
            && Math.Abs(clamped.WeekTransparency - 0) < 0.001
            && Math.Abs(clamped.DeskWidth - DisplayPreference.DefaultDeskWidth) < 0.001
            && Math.Abs(clamped.DeskHeight - DisplayPreference.DefaultDeskHeight) < 0.001
            && clamped.EmbedOnDesktop && !clamped.MainTopmost,
            "DisplayPreference normalizes transparency, desk dimensions, and embed/topmost exclusivity");

        var healed = new DisplayPreference { DeskHasPosition = true, DeskLeft = 900, DeskTop = 30, DeskWidth = 2048, DeskHeight = 1056 }.Normalize();
        Check(Math.Abs(healed.DeskWidth - 360) < 0.001 && Math.Abs(healed.DeskHeight - 720) < 0.001 && !healed.DeskHasPosition,
            "DisplayPreference auto-heals legacy maximized fullscreen desk dimensions back to 1:2 portrait ratio");

        // 2. 周起始日计算
        var tue = new DateTime(2026, 12, 8);
        Check(new DisplayPreference { WeekStartsOnSunday = false }.WeekStartOf(tue) == new DateTime(2026, 12, 7)
            && new DisplayPreference { WeekStartsOnSunday = true }.WeekStartOf(tue) == new DateTime(2026, 12, 6),
            "WeekStartOf supports Monday and Sunday start preferences");

        // 3. 完成显示效果（沉底 / 划线 / 隐藏）与底层完成状态解耦 + 主窗按需透明度调节
        var prefAgenda = new Agenda(new InMemoryAgendaStore());
        var d0 = DateTime.Today;
        var doneId = prefAgenda.Save(null, "早间已完成", d0.AddHours(9), false, false, null, "工作");
        prefAgenda.Complete(doneId, true, d0.AddHours(9).AddMinutes(5));
        var open1 = prefAgenda.Save(null, "上午未完成", d0.AddHours(10), true, false, null, "工作");
        var open2 = prefAgenda.Save(null, "下午未完成", d0.AddHours(14), true, false, null, "研发");

        var mainPrefPath = Path.Combine(root, "main-hub-pref.xml");
        var pStore = new XmlDisplayPreferenceStore(mainPrefPath);
        var pWin = new Planner(prefAgenda, null, pStore);
        var pPage = pWin.Page;
        pWin.Content = null;
        var rows = (StackPanel)pPage.FindName("Rows");
        Check(rows.Children.Count == 3
            && FindFirstCheckBoxTag(rows.Children[0]) == open1
            && FindFirstCheckBoxTag(rows.Children[2]) == doneId,
            "Hub defaults to SinkBottom mode sinking completed items below active items");

        ((Button)pPage.FindName("EffectStrikeItem")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(rows.Children.Count == 3 && FindFirstCheckBoxTag(rows.Children[0]) == doneId,
            "Strikethrough mode keeps chronological order in primary hub");

        ((Button)pPage.FindName("EffectHideItem")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(rows.Children.Count == 2 && prefAgenda.Items.Single(e => e.Id == doneId).Completed,
            "Hide mode hides completed items in primary hub while preserving Completed state");

        var donePopout = new TimelineWindow(prefAgenda, pStore, delegate { }, 1);
        Check(((StackPanel)donePopout.Page.FindName("TimelineRows")).Children.Count == 1,
            "TimelineWindow completed tab still displays completed items even when hub hides them");

        var mainSlider = (Slider)pPage.FindName("MainTransparencySlider");
        mainSlider.Value = 38;
        Check(Math.Abs(((Border)pPage.FindName("MainSurface")).Background.Opacity - 0.62) < 0.001
            && Math.Abs(new XmlDisplayPreferenceStore(mainPrefPath).Load().MainTransparency - 38) < 0.001,
            "On-demand MainTransparencySlider updates glass surface opacity and persists preference");

        // 3b. 排序模式（按时间 / 按重要度 / 按标题）主窗浮层切换、持久化与浮窗联动
        var sortAgenda = new Agenda(new InMemoryAgendaStore());
        var sEarly = sortAgenda.Save(null, "B早间常规", d0.AddHours(9), false, false, null, "工作", false, "");
        var sImp = sortAgenda.Save(null, "Z晚间重要", d0.AddHours(19), true, false, null, "工作", true, "coral");
        var sAlpha = sortAgenda.Save(null, "A午间跟进", d0.AddHours(12), false, false, null, "工作", false, "");
        var sortPrefPath = Path.Combine(root, "sort-pref.xml");
        var sortStore = new XmlDisplayPreferenceStore(sortPrefPath);
        var sortWin = new Planner(sortAgenda, null, sortStore);
        var sortPage = sortWin.Page;
        sortWin.Content = null;
        var sortRows = (StackPanel)sortPage.FindName("Rows");
        Check(FindFirstCheckBoxTag(sortRows.Children[0]) == sEarly,
            "Primary hub defaults to chronological ByTime order");

        ((Button)sortPage.FindName("SortByImpItem")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(FindFirstCheckBoxTag(sortRows.Children[0]) == sImp
            && new XmlDisplayPreferenceStore(sortPrefPath).Load().SortMode == EntrySortMode.ByImportance,
            "CategoryMorePopup SortByImpItem promotes important entry first and persists preference");

        var sortDesk = new DeskList(sortAgenda, delegate { }, sortStore, "工作");
        var sortDeskRows = (StackPanel)sortDesk.Page.FindName("DeskRows");
        Check((string)((CheckBox)sortDeskRows.Children[0]).Tag == sImp
            && ((TextBlock)sortDesk.Page.FindName("DeskHeaderTitle")).Text.Contains("工作"),
            "Category-scoped DeskList honors persisted ByImportance sort mode");

        ((Button)sortPage.FindName("SortByTitleItem")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(FindFirstCheckBoxTag(sortRows.Children[0]) == sAlpha,
            "CategoryMorePopup SortByTitleItem sorts entries alphabetically");

        // 4. DeskList 偏好持久化与重建恢复
        var deskPrefPath = Path.Combine(root, "desk-pref.xml");
        var deskStore = new XmlDisplayPreferenceStore(deskPrefPath);
        var desk1 = new DeskList(prefAgenda, delegate { }, deskStore);
        ((Slider)desk1.Page.FindName("Transparency")).Value = 40;
        var pin1 = (CheckBox)desk1.Page.FindName("Pin");
        pin1.IsChecked = false;
        pin1.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var persistedDesk = new XmlDisplayPreferenceStore(deskPrefPath).Load();
        Check(Math.Abs(persistedDesk.DeskTransparency - 40) < 0.001 && !persistedDesk.DeskPin,
            "DeskList persists transparency and pin state changes to display preference store");

        persistedDesk.DeskHasPosition = true;
        persistedDesk.DeskLeft = 180;
        persistedDesk.DeskTop = 120;
        persistedDesk.DeskWidth = 360;
        persistedDesk.DeskHeight = 440;
        deskStore.Save(persistedDesk);
        var desk2 = new DeskList(prefAgenda, delegate { }, new XmlDisplayPreferenceStore(deskPrefPath));
        var area = SystemParameters.WorkArea;
        double expectedLeft = Math.Max(area.Left, Math.Min(180, area.Right - desk2.Width));
        double expectedTop = Math.Max(area.Top, Math.Min(120, area.Bottom - desk2.Height));
        Check(Math.Abs(((Slider)desk2.Page.FindName("Transparency")).Value - 40) < 0.001
            && !desk2.Topmost
            && Math.Abs(desk2.Height - 440) < 1.0
            && Math.Abs(desk2.Left - expectedLeft) < 1.0 && Math.Abs(desk2.Top - expectedTop) < 1.0,
            "DeskList restores persisted transparency, pin state, and window position");

        // 5. DisplaySettings.xaml 控件验收与离屏截图
        var displayPage = Layouts.Load("DisplaySettings.xaml");
        Check(displayPage.FindName("CompletedEffectInput") != null
            && displayPage.FindName("WeekStartInput") != null
            && displayPage.FindName("EmbedDesktopInput") != null
            && displayPage.FindName("MainTopmostInput") != null
            && displayPage.FindName("LockWindowInput") != null
            && displayPage.FindName("DeskAutoHideInput") != null
            && displayPage.FindName("MinimizeTrayInput") != null
            && displayPage.FindName("GlobalHotkeysInput") != null
            && displayPage.FindName("DeskTransparencyInput") != null
            && displayPage.FindName("ResetDeskPositionButton") != null
            && displayPage.FindName("SaveDisplayButton") != null,
            "DisplaySettings.xaml exposes all display, embed, tray, and desktop preference controls");
        ((CheckBox)displayPage.FindName("DeskAutoHideInput")).IsChecked = true;
        ((CheckBox)displayPage.FindName("GlobalHotkeysInput")).IsChecked = true;
        ((CheckBox)displayPage.FindName("MinimizeTrayInput")).IsChecked = true;
        Snapshot(displayPage, Path.Combine(outDir, "display-settings-preview.png"), 560, 770);
    }

    static void VerifyDesktopEmbedAndCalendarWidgets(string root, string outDir)
    {
        var wAgenda = new Agenda(new InMemoryAgendaStore());
        var today = DateTime.Today;
        wAgenda.Save(null, "产品设计评审", today.AddHours(10), true, false, null, "工作", true, "teal");
        wAgenda.Save(null, "整理技术文档", today.AddHours(15), false, false, null, "研发", false, "amber");
        wAgenda.Save(null, "团队周会同步", today.AddDays(1).AddHours(9).AddMinutes(30), true, false, null, "工作", false, "indigo");
        wAgenda.Save(null, "版本发布验收", today.AddDays(3).AddHours(16), true, false, null, "研发", true, "coral");

        var prefPath = Path.Combine(root, "embed-pref.xml");
        var dStore = new XmlDisplayPreferenceStore(prefPath);
        var p = new Planner(wAgenda, null, dStore);
        var pPage = p.Page;
        p.Content = null;

        Check(pPage.FindName("CalendarHubButton") != null
            && pPage.FindName("WeekWidget") != null
            && pPage.FindName("MainMenuButton") != null
            && pPage.FindName("MoreToolsButton") != null
            && pPage.FindName("CategoryMoreButton") != null
            && pPage.FindName("MenuImportBackup") != null
            && pPage.FindName("HistoryTimelineButton") != null
            && pPage.FindName("RemindersViewButton") != null
            && pPage.FindName("SearchToggleButton") != null
            && pPage.FindName("Add") != null
            && pPage.FindName("Capture") != null
            && pPage.FindName("CollapseToggleButton") != null,
            "Main.xaml exposes primary hub navigation, calendar, tools, backup, and collapse controls");

        // BackupController 导出与幂等导入合并验证
        var backupXml = Path.Combine(root, "backup-merge.xml");
        BackupController.ExportToFile(wAgenda, backupXml);
        var mergeTarget = new Agenda(new InMemoryAgendaStore());
        int mergedFirst = BackupController.ImportFromXmlFile(mergeTarget, backupXml);
        int mergedSecond = BackupController.ImportFromXmlFile(mergeTarget, backupXml);
        Check(mergedFirst > 0 && mergedSecond == 0 && mergeTarget.Items.Count() == wAgenda.Items.Count(),
            "BackupController exports XML and imports idempotently without duplicating entries");

        bool embeddedOn = p.ToggleEmbedDesktop();
        var afterEmbed = new XmlDisplayPreferenceStore(prefPath).Load();
        Check(embeddedOn && afterEmbed.EmbedOnDesktop && !afterEmbed.MainTopmost && !p.ShowInTaskbar
            && ((CheckBox)pPage.FindName("EmbedMenuCheck")).IsChecked == true,
            "ToggleEmbedDesktop activates desktop embed mode, hides taskbar entry, and persists");

        bool embeddedOff = p.ToggleEmbedDesktop();
        var afterRestore = new XmlDisplayPreferenceStore(prefPath).Load();
        Check(!embeddedOff && !afterRestore.EmbedOnDesktop && p.ShowInTaskbar
            && ((CheckBox)pPage.FindName("EmbedMenuCheck")).IsChecked == false,
            "ToggleEmbedDesktop cleanly restores normal window mode");

        double fullHubHeight = p.Height;
        p.ToggleCollapse();
        Check(p.IsCollapsed && Math.Abs(p.Height - 36) < 0.5
            && ((Grid)pPage.FindName("ListSection")).Visibility == Visibility.Collapsed,
            "Primary hub ToggleCollapse shrinks to 36px top bar");
        p.ToggleCollapse();
        Check(!p.IsCollapsed && Math.Abs(p.Height - fullHubHeight) < 1.0
            && ((Grid)pPage.FindName("ListSection")).Visibility == Visibility.Visible,
            "Primary hub ToggleCollapse expands cleanly back to original height");

        // 透明月历挂件验证与离屏截图
        DateTime? monthPicked = null;
        var monthWin = new MonthCalendarWidget(wAgenda, dStore, d => monthPicked = d, today);
        var monthGrid = (System.Windows.Controls.Primitives.UniformGrid)monthWin.Page.FindName("MonthGrid");
        Check(monthGrid.Children.Count == 42, "MonthCalendarWidget renders 42-cell month grid");
        var firstCell = monthGrid.Children.OfType<Button>().First();
        firstCell.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(monthPicked.HasValue && monthPicked.Value == (DateTime)firstCell.Tag,
            "MonthCalendarWidget clicking date cell notifies host with exact date");
        ((Slider)monthWin.Page.FindName("MonthTransparency")).Value = 30;
        Check(Math.Abs(new XmlDisplayPreferenceStore(prefPath).Load().MonthTransparency - 30) < 0.001,
            "MonthCalendarWidget persists transparency preference");
        var monthPage = monthWin.Page;
        monthWin.Content = null;
        Snapshot(monthPage, Path.Combine(outDir, "month-preview.png"), 760, 560);

        // 桌面周挂件验证与离屏截图
        DateTime? weekPicked = null;
        var weekWin = new WeekBarWidget(wAgenda, dStore, d => weekPicked = d, today);
        var weekGrid = (System.Windows.Controls.Primitives.UniformGrid)weekWin.Page.FindName("WeekBarGrid");
        Check(weekGrid.Children.Count == 7, "WeekBarWidget renders 7-day horizontal strip");
        var todayCell = weekGrid.Children.OfType<Button>().Single(b => ((DateTime)b.Tag) == today);
        todayCell.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(weekPicked.HasValue && weekPicked.Value == today,
            "WeekBarWidget clicking day cell notifies host with exact date");
        ((Slider)weekWin.Page.FindName("WeekBarTransparency")).Value = 28;
        Check(Math.Abs(new XmlDisplayPreferenceStore(prefPath).Load().WeekTransparency - 28) < 0.001,
            "WeekBarWidget persists transparency preference");
        var weekPage = weekWin.Page;
        weekWin.Content = null;
        Snapshot(weekPage, Path.Combine(outDir, "week-preview.png"), 780, 195);

        // 桌面清单吸顶自动收起/展开与防最大化验证
        var dockDesk = new DeskList(wAgenda, delegate { }, new InMemoryDisplayPreferenceStore(DisplayPreference.CreateDefault()));
        double initialHeight = dockDesk.Height;
        dockDesk.WindowState = WindowState.Maximized;
        Check(dockDesk.WindowState == WindowState.Normal,
            "DeskList WindowSnapGuard prevents accidental Aero Snap maximization");
        dockDesk.Top = SystemParameters.WorkArea.Top + 4;
        dockDesk.CheckTopDock();
        Check(dockDesk.IsDockedTop && Math.Abs(dockDesk.Top - SystemParameters.WorkArea.Top) < 0.5,
            "DeskList snaps to top edge without maximizing");
        dockDesk.CollapseDocked();
        Check(dockDesk.IsCollapsed && dockDesk.Height < 30
            && ((Border)dockDesk.Page.FindName("DockedStrip")).Visibility == Visibility.Visible
            && ((Border)dockDesk.Page.FindName("Surface")).Visibility == Visibility.Collapsed,
            "DeskList collapses into sleek top grabber strip when docked");
        dockDesk.ExpandDocked();
        Check(!dockDesk.IsCollapsed && Math.Abs(dockDesk.Height - initialHeight) < 1.0
            && ((Border)dockDesk.Page.FindName("Surface")).Visibility == Visibility.Visible,
            "DeskList expands cleanly back to original portrait height");
        dockDesk.Top = SystemParameters.WorkArea.Top + 120;
        dockDesk.CheckTopDock();
        Check(!dockDesk.IsDockedTop, "DeskList undocks automatically when dragged away from top edge");
    }

    static void VerifyTimelineAuditAndProtection(string root, string outDir)
    {
        var tlPath = Path.Combine(root, "timeline.xml");
        var agenda = new Agenda(tlPath);
        var today = DateTime.Today;

        // 1. 默认关闭 RecordEditsInTimeline：记 Create/Complete/Snooze/Skip/Delete，不记 Edit
        var e1 = agenda.Save(null, "编写时间轴设计", today.AddHours(9), true, false, null, "研发");
        agenda.Save(e1, "编写时间轴设计（微调）", today.AddHours(9), true, false, null, "研发");
        Check(agenda.QueryTimeline(TimelineOperation.Create).Count == 1
            && agenda.QueryTimeline(TimelineOperation.Edit).Count == 0,
            "timeline records Create by default and suppresses Edit when audit switch is off");

        agenda.RecordEditsInTimeline = true;
        agenda.Save(e1, "编写时间轴设计（定稿）", today.AddHours(10), true, false, null, "研发");
        Check(agenda.QueryTimeline(TimelineOperation.Edit).Count == 1,
            "enabling RecordEditsInTimeline records Edit events");

        agenda.Snooze(e1, TimeSpan.FromMinutes(15), today.AddHours(10));
        agenda.Complete(e1, true, today.AddHours(10).AddMinutes(20));

        var recId = agenda.Save(null, "每日晨会", today.AddHours(8), true, false,
            new RecurrenceRule { Frequency = RecurrenceFrequency.Daily, Interval = 1 }, "工作");
        agenda.SkipOccurrence(recId, today.AddHours(8));
        var nextMorning = agenda.Items.Single(x => x.Id == recId).At;
        agenda.Complete(recId, true, nextMorning.AddMinutes(5));

        var delId = agenda.Save(null, "临时草稿", today.AddHours(18), false, false, null, "个人");
        agenda.Delete(delId);

        // 2. XML 持久化与 4 维查询验证
        var reloaded = new Agenda(tlPath);
        Check(reloaded.QueryTimeline(TimelineOperation.Create).Count == 3
            && reloaded.QueryTimeline(TimelineOperation.Edit).Count == 1
            && reloaded.QueryTimeline(TimelineOperation.Snooze).Count == 1
            && reloaded.QueryTimeline(TimelineOperation.Skip).Count == 1
            && reloaded.QueryTimeline(TimelineOperation.Complete).Count == 2
            && reloaded.QueryTimeline(TimelineOperation.Delete).Count == 1,
            "all six timeline operation types persist and query accurately");

        Check(reloaded.QueryTimeline(null, "研发", "定稿", today, today).Count >= 1
            && reloaded.QueryTimeline(TimelineOperation.Delete, "个人", "草稿", today, today).Count == 1,
            "QueryTimeline filters by operation, category, keyword, and date range");

        var snap = reloaded.ExportSnapshot();
        Check(AgendaTransfer.ExportMarkdown(snap).Contains("## 本地事件时间轴")
            && AgendaTransfer.ExportJson(snap).Contains("\"timeline\":"),
            "markdown and json export include timeline audit trail");

        // 3. 独立按需弹出 TimelineWindow 渲染、筛选、完成历史切换与离屏截图
        var dispStore = new InMemoryDisplayPreferenceStore(DisplayPreference.CreateDefault());
        var tlWin = new TimelineWindow(reloaded, dispStore, delegate { }, 0);
        var page = tlWin.Page;
        tlWin.Content = null;
        page.Language = XmlLanguage.GetLanguage("zh-CN");
        Check(((Border)page.FindName("TimelineFilterBar")).Visibility == Visibility.Visible
            && ((TextBlock)page.FindName("TimelineCount")).Text == "9 条",
            "TimelineWindow shows filter bar and displays all timeline records");
        Snapshot(page, Path.Combine(outDir, "timeline-preview.png"), 760, 560);

        ((ComboBox)page.FindName("TimelineOpFilter")).SelectedIndex = 2; // 完成
        Check(((TextBlock)page.FindName("TimelineCount")).Text == "2 条",
            "TimelineOpFilter filters visible timeline rows by operation");
        ((ComboBox)page.FindName("TimelineOpFilter")).SelectedIndex = 0;

        var editCheck = (CheckBox)page.FindName("TimelineRecordEditsCheck");
        editCheck.IsChecked = true;
        editCheck.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(reloaded.RecordEditsInTimeline && dispStore.Load().RecordEditsInTimeline,
            "TimelineRecordEditsCheck persists audit edit switch to display preferences");

        tlWin.SelectTab(1);
        Check(((Border)page.FindName("TimelineFilterBar")).Visibility == Visibility.Collapsed
            && ((TextBlock)page.FindName("TimelineCount")).Text == "2 项",
            "TimelineWindow completed tab lists completed entries and recurring history");

        // 4. 核心保护不变量：清理时间轴绝不破坏周期完成记录与最近一期撤回！
        var compRecord = reloaded.Completions.Single(c => c.EntryId == recId);
        int cleared = reloaded.ClearTimeline();
        Check(cleared == 9 && reloaded.Timeline.Count() == 0 && reloaded.Completions.Count() == 1,
            "ClearTimeline removes audit logs while keeping CompletionRecord intact");
        reloaded.UndoCompletion(compRecord.Id);
        Check(reloaded.Items.Single(e => e.Id == recId).At == nextMorning,
            "UndoCompletion still rolls back recurring entry after timeline log is cleared");
    }

    static string FindFirstCheckBoxTag(DependencyObject root)
    {
        if (root == null) return null;
        var cb = root as CheckBox;
        if (cb != null && cb.Tag is string) return (string)cb.Tag;
        var panel = root as Panel;
        if (panel != null)
        {
            foreach (var child in panel.Children.OfType<DependencyObject>())
            {
                var found = FindFirstCheckBoxTag(child);
                if (found != null) return found;
            }
        }
        var decorator = root as Decorator;
        if (decorator != null && decorator.Child != null)
            return FindFirstCheckBoxTag(decorator.Child);
        var contentCtrl = root as ContentControl;
        if (contentCtrl != null && contentCtrl.Content is DependencyObject)
            return FindFirstCheckBoxTag((DependencyObject)contentCtrl.Content);
        return null;
    }

    static List<Button> FindVisualButtons(DependencyObject root)
    {
        var results = new List<Button>();
        if (root == null) return results;
        var btn = root as Button;
        if (btn != null) results.Add(btn);
        var panel = root as Panel;
        if (panel != null)
        {
            foreach (var child in panel.Children.OfType<DependencyObject>())
                results.AddRange(FindVisualButtons(child));
        }
        var decorator = root as Decorator;
        if (decorator != null && decorator.Child != null)
            results.AddRange(FindVisualButtons(decorator.Child));
        var contentCtrl = root as ContentControl;
        if (contentCtrl != null && contentCtrl.Content is DependencyObject)
            results.AddRange(FindVisualButtons((DependencyObject)contentCtrl.Content));
        return results;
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
            VerifySnoozeAndReminderPolicy(args[0], args[1]);
            VerifyDisplayPreferenceAndPersistence(args[0], args[1]);
            VerifyTimelineAuditAndProtection(args[0], args[1]);
            VerifyDesktopEmbedAndCalendarWidgets(args[0], args[1]);

            // WPF Primary Translucent Hub, External Category Tabs, DeskList, CaptureDialog, and Offscreen Snapshots
            var sample = new Agenda(Path.Combine(args[0], "sample.xml"));
            var today = DateTime.Today;
            sample.SaveWithAssignment(null, "讨论桌面主控台视觉方案与字体对比", today.AddHours(10).AddMinutes(30), true, false, null, "工作",
                TeamCompletionMode.All, new[] { "产品", "设计" }, true, "teal");
            sample.Save(null, "复核改期提醒与周期撤回用例", today.AddHours(14), true, false,
                new RecurrenceRule { Frequency = RecurrenceFrequency.Weekly, Interval = 1 }, "研发", false, "amber");
            sample.Save(null, "核对月历挂件与周视图联动边界", today.AddHours(16), true, false, null, "研发", false, "");
            sample.Save(null, "整理本周客户跟进纪要", today.AddHours(17).AddMinutes(30), false, false, null, "工作", false, "");
            sample.Save(null, "晚间留半小时阅读架构笔记", today.AddHours(20), false, false, null, "个人", false, "");
            sample.Complete(sample.Save(null, "整理本周项目清单", today.AddHours(9), false, false, null, "工作"), true);
            sample.Complete(sample.Save(null, "确认旧版 XML 数据迁移兼容", today.AddHours(11), false, false, null, "研发"), true);
            sample.Complete(sample.Save(null, "更新本地备份恢复指南", today.AddHours(13), false, false, null, "工作"), true);

            var planner = new Planner(sample);
            var page = planner.Page;
            planner.Content = null;
            page.Language = XmlLanguage.GetLanguage("zh-CN");
            Check(((StackPanel)page.FindName("Rows")).Children.Count == 8, "primary translucent hub renders all eight synthetic fixtures");
            Check(((StackPanel)page.FindName("CategoryTabs")).Children.Count == 6, "external left category tabs include All, Default + three categories, and + add button");
            SnapshotOnDesktopBackdrop(page, Path.Combine(args[1], "preview.png"), 480, 740);

            planner.SelectCategory("工作");
            var tabsPanel = (StackPanel)page.FindName("CategoryTabs");
            var workTab = tabsPanel.Children.OfType<Border>().Single(br => String.Equals(Convert.ToString(br.ToolTip), "工作", StringComparison.Ordinal));
            var devTab = tabsPanel.Children.OfType<Border>().Single(br => String.Equals(Convert.ToString(br.ToolTip), "研发", StringComparison.Ordinal));
            Check(Math.Abs(workTab.Width - 86) < 0.5 && Math.Abs(devTab.Width - 52) < 0.5
                && ((StackPanel)page.FindName("Rows")).Children.Count == 4,
                "selecting external category bookmark expands active tab outward and filters list");
            planner.SelectCategory("");

            ((Button)page.FindName("SearchToggleButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(((Border)page.FindName("SearchBar")).Visibility == Visibility.Visible, "search toggle opens inline search bar on demand");
            ((TextBox)page.FindName("SearchInput")).Text = "月历";
            Check(((StackPanel)page.FindName("Rows")).Children.Count == 1, "search input filters visible rows");
            ((Button)page.FindName("ClearSearchButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(((Border)page.FindName("SearchBar")).Visibility == Visibility.Collapsed && ((StackPanel)page.FindName("Rows")).Children.Count == 8,
                "clearing search collapses search bar and restores hub rows");

            ((Button)page.FindName("RemindersViewButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(((StackPanel)page.FindName("Rows")).Children.Count == 3, "reminders bottom-dock toggle isolates open scheduled reminders");
            ((Button)page.FindName("RemindersViewButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(((StackPanel)page.FindName("Rows")).Children.Count == 8, "toggling reminders button again returns to full category list");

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
            Snapshot(editor, Path.Combine(args[1], "editor-preview.png"), 440, 720);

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

            var desk = new DeskList(sample, delegate { planner.Paint(false); });
            var deskRows = (StackPanel)desk.Page.FindName("DeskRows");
            ((ComboBox)desk.Page.FindName("Scope")).SelectedIndex = 2;
            Check(deskRows.Children.Count == 2, "desktop filters unscheduled");
            var toggle = deskRows.Children.OfType<CheckBox>().Single(c => (string)c.Tag == unscheduled.Id);
            toggle.IsChecked = true;
            toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(deskRows.Children.Count == 1 && ((StackPanel)page.FindName("Rows")).Children.Count == 10 &&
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
                "on-demand popup transparency slider preserves content opacity");
            var pin = (CheckBox)desk.Page.FindName("Pin");
            pin.IsChecked = false;
            pin.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(!desk.Topmost, "desktop pin switch");

            sample.Save(unscheduled.Id, unscheduled.Title, b, true);
            Check(!sample.Items.Single(e => e.Id == unscheduled.Id).Unscheduled, "captured task can be scheduled");
            ((ComboBox)desk.Page.FindName("Scope")).SelectedIndex = 0;
            slider.Value = 22;
            var deskPage = desk.Page;
            desk.Content = null;
            SnapshotOnDesktopBackdrop(deskPage, Path.Combine(args[1], "desktop-preview.png"), 384, 740);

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

            var historyWin = new TimelineWindow(sample, null, delegate { }, 1);
            Check(((StackPanel)historyWin.Page.FindName("TimelineRows")).Children.Count == 5,
                "TimelineWindow completed tab shows recurring completion history alongside completed one-offs");

            // Expandable quiet "新增待办" bar in primary hub (NLP capsule, dismiss, preset micro-panel, auto-collapse)
            ((Button)page.FindName("QuickAddTrigger")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(((Border)page.FindName("QuickInputPanel")).Visibility == Visibility.Visible,
                "quiet 新增待办 trigger expands inline quick capture panel");
            var quickInput = (TextBox)page.FindName("QuickInput");
            quickInput.Text = "明天下午3点 同步进度";
            Check(((WrapPanel)page.FindName("QuickCapsuleBar")).Visibility == Visibility.Visible
                && ((TextBlock)page.FindName("QuickCapsuleText")).Text.Contains("15:00"),
                "inline quick input detects Chinese time and shows capsule");

            ((Button)page.FindName("QuickClearTime")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            ((Button)page.FindName("QuickAddButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var dismissedEntry = sample.Items.Single(e => e.Title == "明天下午3点 同步进度");
            Check(dismissedEntry.Unscheduled && !dismissedEntry.Reminder
                && ((Border)page.FindName("QuickInputPanel")).Visibility == Visibility.Collapsed,
                "dismissing quick capsule saves unscheduled todo and auto-collapses bar");

            ((Button)page.FindName("QuickAddTrigger")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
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
