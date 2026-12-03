using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Shixu;

class CoreTests
{
    static int passed;

    static void Check(bool ok, string name)
    {
        if (!ok) throw new Exception("FAIL: " + name);
        passed++;
        Console.WriteLine("PASS " + name);
    }

    static string[] Deliver(Agenda agenda, DateTime now)
    {
        var ids = new string[0];
        agenda.DeliverDue(now, due => ids = due.Select(e => e.Id).ToArray());
        return ids;
    }

    static bool Throws<TException>(Action action) where TException : Exception
    {
        try { action(); return false; }
        catch (TException) { return true; }
    }

    static void VerifyOneOffAndValidation(string dir)
    {
        var path = Path.Combine(dir, "fixture.xml");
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
        Check(Throws<ArgumentException>(delegate { agenda.Save(null, "   ", a, true); }), "blank title rejected");
        Check(Throws<ArgumentException>(delegate { agenda.Save(null, new string('A', 181), a, true); }), "over-180-char title rejected in Save");
        Check(Throws<KeyNotFoundException>(delegate { agenda.Save("missing-id", "不存在", a, true); }), "missing entry id throws KeyNotFoundException");
        Check(agenda.Items.Count() == count, "rejected saves do not mutate agenda");

        // Relative filename without directory segment should commit cleanly.
        var prevCwd = Directory.GetCurrentDirectory();
        try
        {
            Directory.SetCurrentDirectory(dir);
            var rel = new Agenda("relative-only.xml");
            rel.Save(null, "相对路径样例", a, false);
            Check(File.Exists(Path.Combine(dir, "relative-only.xml")), "relative filename without directory commits safely");
        }
        finally { Directory.SetCurrentDirectory(prevCwd); }
    }

    static void VerifyLegacyAndCorruptXml(string dir)
    {
        var now = new DateTime(2026, 11, 30, 9, 35, 0);
        var legacyPath = Path.Combine(dir, "legacy.xml");
        File.WriteAllText(legacyPath, @"<ArrayOfEntry>
  <Entry><Id>legacy-pending</Id><Title>旧版待提醒</Title><At>2026-11-30T09:30:00</At><Reminder>true</Reminder><Completed>false</Completed><Notified>false</Notified></Entry>
  <Entry><Id>legacy-shown</Id><Title>旧版已提醒</Title><At>2026-11-30T09:30:00</At><Reminder>true</Reminder><Completed>false</Completed><Notified>true</Notified></Entry>
</ArrayOfEntry>");
        var agenda = new Agenda(legacyPath);
        Check(Deliver(agenda, now).SequenceEqual(new[] { "legacy-pending" }),
            "legacy ArrayOfEntry XML keeps IDs, schedules, and notified flags");
        Check(new Agenda(legacyPath).Items.Count() == 2 && Deliver(new Agenda(legacyPath), now).Length == 0,
            "legacy XML migrates cleanly to AgendaBook on save");

        var unknownRoot = Path.Combine(dir, "unknown.xml");
        File.WriteAllText(unknownRoot, "<UnknownRoot />");
        Check(Throws<InvalidDataException>(delegate { new Agenda(unknownRoot); }), "unknown XML root rejected");

        var dupId = Path.Combine(dir, "dup.xml");
        File.WriteAllText(dupId, @"<ArrayOfEntry>
  <Entry><Id>same</Id><Title>A</Title><At>2026-11-30T09:30:00</At></Entry>
  <Entry><Id>same</Id><Title>B</Title><At>2026-11-30T09:30:00</At></Entry>
</ArrayOfEntry>");
        Check(Throws<InvalidDataException>(delegate { new Agenda(dupId); }), "duplicate entry IDs rejected");
    }

    static void VerifyDeliveryRecovery(string dir)
    {
        var now = new DateTime(2026, 11, 30, 9, 35, 0);
        var path = Path.Combine(dir, "delivery-recovery.xml");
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
        Check(displayFailed && !agenda.Items.Single().Notified && !agenda.HasPendingSave
            && Deliver(new Agenda(path), now).Single() == id,
            "failed display recovers the same reminder on reopen");
        Check(Deliver(new Agenda(path), now).Length == 0, "recovered reminder is saved only once");

        // Simulate write failure by making target directory read-only during commit.
        var roDir = Path.Combine(dir, "ro-retry");
        Directory.CreateDirectory(roDir);
        var roPath = Path.Combine(roDir, "agenda.xml");
        var retryAgenda = new Agenda(roPath);
        string heldId = retryAgenda.Save(null, "写入故障样例", now, true);
        string[] shown = new string[0];
        bool saveFailed = false;
        // On Linux we can simulate a commit failure by replacing path with a directory conflict or read-only mode;
        // here we lock via read-only directory permission or create a conflicting temp blocker? Better: test via chmod only if non-root.
        var chmodProc = System.Diagnostics.Process.Start("chmod", "555 \"" + roDir + "\"");
        chmodProc.WaitForExit();
        try
        {
            try
            {
                retryAgenda.DeliverDue(now, due => shown = due.Select(e => e.Id).ToArray());
            }
            catch (UnauthorizedAccessException) { saveFailed = true; }
            catch (IOException) { saveFailed = true; }
            Check(saveFailed && retryAgenda.HasPendingSave && shown.SequenceEqual(new[] { heldId })
                && !new Agenda(roPath).Items.Single(e => e.Id == heldId).Notified,
                "failed XML write keeps reminder pending on disk and flags HasPendingSave");
        }
        finally
        {
            var restoreProc = System.Diagnostics.Process.Start("chmod", "755 \"" + roDir + "\"");
            restoreProc.WaitForExit();
        }
        Check(Deliver(retryAgenda, now).Length == 0 && !retryAgenda.HasPendingSave
            && new Agenda(roPath).Items.Single(e => e.Id == heldId).Notified,
            "running process retries XML write without redisplaying and clears HasPendingSave");
    }

    static void VerifyTodoExtractor()
    {
        Check(!TodoExtractor.Extract(null).Any(), "null input yields no candidates");
        Check(!TodoExtractor.Extract("").Any(), "empty input yields no candidates");

        var lines = TodoExtractor.Extract("- [ ] 核对议程\n- [x] 上次已做\n1. 约时间\n\n☐ 联系设计师\n2026.12.01 样稿")
            .Select(c => c.Title).ToArray();
        Check(lines.SequenceEqual(new[] { "核对议程", "约时间", "联系设计师", "2026.12.01 样稿" }),
            "extract open checklist lines and preserve dates");

        var actions = TodoExtractor.Extract("周例会纪要\n待办：核对数据\n李工负责提交初稿")
            .Where(c => c.Action).Select(c => c.Title).ToArray();
        Check(actions.SequenceEqual(new[] { "核对数据", "李工负责提交初稿" }),
            "action extraction separates meeting context from tasks");
    }

    static void VerifyRecurrenceCalculator()
    {
        // Daily & interval
        var t0 = new DateTime(2026, 12, 1, 9, 0, 0);
        Check(RecurrenceCalculator.Next(t0, new RecurrenceRule { Frequency = RecurrenceFrequency.Daily, Interval = 3 })
            == new DateTime(2026, 12, 4, 9, 0, 0), "daily interval=3 advances 3 days");

        // Weekly
        Check(RecurrenceCalculator.Next(t0, new RecurrenceRule { Frequency = RecurrenceFrequency.Weekly, Interval = 2 })
            == new DateTime(2026, 12, 15, 9, 0, 0), "weekly interval=2 advances 14 days");

        // Weekdays: Fri -> Mon, Sat -> Mon, Fri + 2 weekdays -> Tue
        var fri = new DateTime(2026, 12, 4, 9, 30, 0);
        var sat = new DateTime(2026, 12, 5, 9, 30, 0);
        Check(RecurrenceCalculator.Next(fri, new RecurrenceRule { Frequency = RecurrenceFrequency.Weekdays, Interval = 1 })
            == new DateTime(2026, 12, 7, 9, 30, 0), "weekdays Friday advances to Monday");
        Check(RecurrenceCalculator.Next(sat, new RecurrenceRule { Frequency = RecurrenceFrequency.Weekdays, Interval = 1 })
            == new DateTime(2026, 12, 7, 9, 30, 0), "weekdays Saturday advances to Monday");
        Check(RecurrenceCalculator.Next(fri, new RecurrenceRule { Frequency = RecurrenceFrequency.Weekdays, Interval = 2 })
            == new DateTime(2026, 12, 8, 9, 30, 0), "weekdays interval=2 from Friday advances to Tuesday");

        // Monthly anchor day: non-leap 2026 Jan 31 -> Feb 28 -> Mar 31 -> Apr 30
        var monthly31 = new RecurrenceRule { Frequency = RecurrenceFrequency.Monthly, Interval = 1, AnchorDay = 31 };
        var m1 = new DateTime(2026, 1, 31, 9, 0, 0);
        var m2 = RecurrenceCalculator.Next(m1, monthly31);
        var m3 = RecurrenceCalculator.Next(m2, monthly31);
        var m4 = RecurrenceCalculator.Next(m3, monthly31);
        Check(m2 == new DateTime(2026, 2, 28, 9, 0, 0)
            && m3 == new DateTime(2026, 3, 31, 9, 0, 0)
            && m4 == new DateTime(2026, 4, 30, 9, 0, 0),
            "monthly anchor day 31 clamps to 28/30 and restores 31");

        // Monthly leap year 2024 Jan 31 -> Feb 29 -> Mar 31
        var leapJan = new DateTime(2024, 1, 31, 9, 0, 0);
        Check(RecurrenceCalculator.Next(leapJan, monthly31) == new DateTime(2024, 2, 29, 9, 0, 0),
            "monthly anchor day 31 clamps to Feb 29 in leap year");

        // Yearly leap day: 2024-02-29 -> 2025-02-28 -> 2028-02-29
        var yearly29 = new RecurrenceRule { Frequency = RecurrenceFrequency.Yearly, Interval = 1, AnchorDay = 29 };
        var y1 = new DateTime(2024, 2, 29, 8, 0, 0);
        var y2 = RecurrenceCalculator.Next(y1, yearly29);
        var y3 = RecurrenceCalculator.Next(y2, yearly29);
        var y4 = RecurrenceCalculator.Next(y3, yearly29);
        var y5 = RecurrenceCalculator.Next(y4, yearly29);
        Check(y2 == new DateTime(2025, 2, 28, 8, 0, 0) && y5 == new DateTime(2028, 2, 29, 8, 0, 0),
            "yearly Feb 29 clamps on common years and restores on next leap year");

        // Catch-up advancement
        var daily = new RecurrenceRule { Frequency = RecurrenceFrequency.Daily, Interval = 1 };
        Check(RecurrenceCalculator.AdvanceAfterCompletion(t0, daily, new DateTime(2026, 12, 5, 8, 30, 0))
            == new DateTime(2026, 12, 5, 9, 0, 0), "overdue daily completed before 09:00 lands on today 09:00");
        Check(RecurrenceCalculator.AdvanceAfterCompletion(t0, daily, new DateTime(2026, 12, 5, 10, 0, 0))
            == new DateTime(2026, 12, 6, 9, 0, 0), "overdue daily completed after 09:00 lands on tomorrow 09:00");
        Check(RecurrenceCalculator.AdvanceAfterCompletion(t0, daily, new DateTime(2026, 11, 30, 20, 0, 0))
            == new DateTime(2026, 12, 2, 9, 0, 0), "early completion still advances past current occurrence");
        Check(RecurrenceCalculator.AdvanceAfterCompletion(new DateTime(2026, 11, 15, 9, 0, 0),
            new RecurrenceRule { Frequency = RecurrenceFrequency.Monthly, Interval = 1, AnchorDay = 15 },
            new DateTime(2026, 12, 1, 10, 0, 0)) == new DateTime(2026, 12, 15, 9, 0, 0),
            "slightly late monthly bill advances to next month rather than skipping it");

        // Validation
        Check(Throws<ArgumentException>(delegate
        {
            RecurrenceRule.Normalize(new RecurrenceRule { Frequency = RecurrenceFrequency.Daily, Interval = 0 }, t0);
        }), "interval 0 rejected");
        Check(Throws<ArgumentException>(delegate
        {
            RecurrenceRule.Normalize(new RecurrenceRule { Frequency = RecurrenceFrequency.Daily, Interval = 1, Calendar = "Lunar" }, t0);
        }), "unsupported calendar rejected cleanly");
    }

    static void VerifyRecurringAgendaLifecycle(string dir)
    {
        var path = Path.Combine(dir, "recurrence-lifecycle.xml");
        var agenda = new Agenda(path);
        var day1 = new DateTime(2026, 12, 1, 9, 0, 0);
        var dailyId = agenda.Save(null, "每日站会", day1, true, false,
            new RecurrenceRule { Frequency = RecurrenceFrequency.Daily, Interval = 1 });

        // 1. Fire once & deduplicate on reopen
        Check(Deliver(agenda, day1).SequenceEqual(new[] { dailyId }), "recurring day1 fires");
        Check(Deliver(new Agenda(path), day1.AddMinutes(5)).Length == 0, "recurring day1 deduplicates on reopen");

        // 2. Complete day1 -> CompletionRecord saved, advances to day2, Notified reset, EntryId stable
        agenda.Complete(dailyId, true, day1.AddMinutes(10));
        var reloaded = new Agenda(path);
        var entry = reloaded.Items.Single(e => e.Id == dailyId);
        var c1 = reloaded.Completions.Single(c => c.EntryId == dailyId);
        Check(entry.Id == dailyId && !entry.Completed && !entry.Notified && entry.At == day1.AddDays(1),
            "completing recurring item keeps ID and advances to day2 with Notified=false");
        Check(c1.ScheduledAt == day1 && c1.AdvancedToAt == day1.AddDays(1) && c1.PreviousNotified,
            "completion record snapshots scheduledAt, advancedToAt, and previousNotified");
        Check(Deliver(reloaded, day1.AddHours(3)).Length == 0, "no duplicate delivery before day2");

        // 3. Fire day2 & complete day2 -> 2 completion records
        Check(Deliver(reloaded, day1.AddDays(1)).SequenceEqual(new[] { dailyId }), "recurring day2 fires");
        Check(Deliver(new Agenda(path), day1.AddDays(1).AddMinutes(1)).Length == 0, "recurring day2 deduplicates");
        reloaded.Complete(dailyId, true, day1.AddDays(1).AddMinutes(15));
        var afterDay2 = new Agenda(path);
        Check(afterDay2.Completions.Count(c => c.EntryId == dailyId) == 2
            && afterDay2.Items.Single(e => e.Id == dailyId).At == day1.AddDays(2),
            "second cycle adds second completion record and advances to day3");

        // 4. Undo earlier completion (c1) does NOT clobber current day3 schedule
        afterDay2.UndoCompletion(c1.Id);
        var afterUndoOld = new Agenda(path);
        Check(afterUndoOld.Completions.Count(c => c.EntryId == dailyId) == 1
            && afterUndoOld.Items.Single(e => e.Id == dailyId).At == day1.AddDays(2),
            "undoing non-latest completion removes history without clobbering current schedule");

        // 5. Undo latest completion (c2) rolls back day3 -> day2 with PreviousNotified=true
        var c2 = afterUndoOld.Completions.Single(c => c.EntryId == dailyId);
        afterUndoOld.UndoCompletion(c2.Id);
        var afterUndoLatest = new Agenda(path);
        var rolled = afterUndoLatest.Items.Single(e => e.Id == dailyId);
        Check(!afterUndoLatest.Completions.Any(c => c.EntryId == dailyId)
            && rolled.At == day1.AddDays(1) && rolled.Notified,
            "undoing latest completion rolls back to day2 and restores PreviousNotified");

        // 6. Undo after manual reschedule does NOT clobber manual reschedule
        afterUndoLatest.Complete(dailyId, true, day1.AddDays(1).AddMinutes(20)); // advances to day3
        var c3 = afterUndoLatest.Completions.Single(c => c.EntryId == dailyId);
        var manualAt = new DateTime(2026, 12, 10, 14, 0, 0);
        afterUndoLatest.Save(dailyId, "每日站会（调整后）", manualAt, true, false,
            new RecurrenceRule { Frequency = RecurrenceFrequency.Daily, Interval = 1 });
        afterUndoLatest.UndoCompletion(c3.Id);
        var afterManualUndo = new Agenda(path);
        Check(afterManualUndo.Items.Single(e => e.Id == dailyId).At == manualAt
            && !afterManualUndo.Completions.Any(c => c.EntryId == dailyId),
            "undoing completion after manual reschedule preserves manual schedule");

        // 7. Converting recurring to unscheduled clears recurrence but preserves past completions
        afterManualUndo.Complete(dailyId, true, manualAt.AddMinutes(5));
        afterManualUndo.Save(dailyId, "每日站会（暂缓）", DateTime.MinValue, false, true, null);
        var unsched = new Agenda(path);
        var unschedEntry = unsched.Items.Single(e => e.Id == dailyId);
        Check(unschedEntry.Unscheduled && !unschedEntry.IsRecurring && unsched.Completions.Count(c => c.EntryId == dailyId) == 1,
            "converting recurring entry to unscheduled clears rule and preserves completion history");

        // 8. Monthly anchor day preserved across rename on clamped Feb 28
        var jan31 = new DateTime(2026, 1, 31, 9, 0, 0);
        var monthlyId = unsched.Save(null, "月末对账", jan31, true, false,
            new RecurrenceRule { Frequency = RecurrenceFrequency.Monthly, Interval = 1 });
        unsched.Complete(monthlyId, true, jan31.AddMinutes(5));
        var febEntry = unsched.Items.Single(e => e.Id == monthlyId);
        Check(febEntry.At == new DateTime(2026, 2, 28, 9, 0, 0), "Jan 31 advances to Feb 28");
        unsched.Save(monthlyId, "月末财务对账", febEntry.At, true, false,
            new RecurrenceRule { Frequency = RecurrenceFrequency.Monthly, Interval = 1 });
        unsched.Complete(monthlyId, true, febEntry.At.AddMinutes(5));
        Check(new Agenda(path).Items.Single(e => e.Id == monthlyId).At == new DateTime(2026, 3, 31, 9, 0, 0),
            "rename on Feb 28 preserves anchor day 31 for March");
    }

    static int Main()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "ShixuCoreQA-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            VerifyOneOffAndValidation(tempDir);
            VerifyLegacyAndCorruptXml(tempDir);
            VerifyDeliveryRecovery(tempDir);
            VerifyTodoExtractor();
            VerifyRecurrenceCalculator();
            VerifyRecurringAgendaLifecycle(tempDir);
            Console.WriteLine("ALL " + passed + " CORE CHECKS PASSED");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
        }
    }
}
