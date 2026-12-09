using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using Shixu;

class FaultInjectingStore : IAgendaStore
{
    readonly IAgendaStore inner;
    public bool FailNextSave;
    public int SaveAttempts;

    public FaultInjectingStore(IAgendaStore inner)
    {
        this.inner = inner;
    }

    public AgendaBook Load() { return inner.Load(); }

    public void Save(AgendaBook book)
    {
        SaveAttempts++;
        if (FailNextSave)
        {
            FailNextSave = false;
            throw new IOException("simulated storage write failure");
        }
        inner.Save(book);
    }
}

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

    static DateTime ParseIso(string text)
    {
        return DateTime.ParseExact(text, "yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None);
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
        Check(Throws<ArgumentException>(delegate { agenda.Save(null, "超长分类", a, false, false, null, new string('C', 41)); }), "over-40-char category rejected");
        Check(Throws<KeyNotFoundException>(delegate { agenda.Save("missing-id", "不存在", a, true); }), "missing entry id throws KeyNotFoundException");
        Check(agenda.Items.Count() == count, "rejected saves do not mutate agenda");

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
        Check(agenda.Items.All(e => e.EffectiveCategory == Entry.DefaultCategory && e.BaseAt == DateTime.MinValue),
            "legacy v1 ArrayOfEntry XML initializes default category and empty BaseAt");
        Check(Deliver(agenda, now).SequenceEqual(new[] { "legacy-pending" }),
            "legacy ArrayOfEntry XML keeps IDs, schedules, and notified flags");
        Check(new Agenda(legacyPath).Items.Count() == 2 && Deliver(new Agenda(legacyPath), now).Length == 0,
            "legacy XML migrates cleanly to AgendaBook on save");

        var v2Path = Path.Combine(dir, "v2.xml");
        File.WriteAllText(v2Path, @"<AgendaBook>
  <Version>2</Version>
  <Entries>
    <Entry><Id>v2-rec</Id><Title>v2周期项</Title><At>2026-12-02T09:00:00</At><Reminder>true</Reminder><Recurrence><Frequency>Daily</Frequency><Interval>1</Interval><Calendar>Gregorian</Calendar></Recurrence></Entry>
  </Entries>
  <Completions>
    <CompletionRecord><Id>v2-c1</Id><EntryId>v2-rec</EntryId><Title>v2周期项</Title><ScheduledAt>2026-12-01T09:00:00</ScheduledAt><CompletedAt>2026-12-01T09:05:00</CompletedAt><AdvancedToAt>2026-12-02T09:00:00</AdvancedToAt><PreviousNotified>true</PreviousNotified></CompletionRecord>
  </Completions>
</AgendaBook>");
        var v2Agenda = new Agenda(v2Path);
        Check(v2Agenda.Items.Single().EffectiveCategory == Entry.DefaultCategory && v2Agenda.Completions.Single().Category == Entry.DefaultCategory,
            "v2 AgendaBook XML migrates seamlessly into v3 schema");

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

    static void VerifyDeliveryRecoveryWithStore()
    {
        var now = new DateTime(2026, 11, 30, 9, 35, 0);
        var mem = new InMemoryAgendaStore();
        var store = new FaultInjectingStore(mem);
        var agenda = new Agenda(store);
        string id = agenda.Save(null, "弹窗故障样例", now, true);

        var displayFailure = new InvalidOperationException("simulated display failure");
        bool displayFailed = false;
        try
        {
            agenda.DeliverDue(now, due =>
            {
                Check(due.Single().Id == id && !new Agenda(mem).Items.Single().Notified,
                    "reminder stays pending in store until display succeeds");
                throw displayFailure;
            });
        }
        catch (InvalidOperationException ex)
        {
            if (ex != displayFailure) throw;
            displayFailed = true;
        }
        Check(displayFailed && !agenda.Items.Single().Notified && !agenda.HasPendingSave
            && Deliver(new Agenda(mem), now).Single() == id,
            "failed display recovers the same reminder on reopen");
        Check(Deliver(new Agenda(mem), now).Length == 0, "recovered reminder is saved only once");

        // Deterministic store write failure via FaultInjectingStore
        agenda = new Agenda(store);
        string heldId = agenda.Save(null, "写入故障样例", now, true);
        store.FailNextSave = true;
        string[] shown = new string[0];
        bool saveFailed = false;
        try
        {
            agenda.DeliverDue(now, due => shown = due.Select(e => e.Id).ToArray());
        }
        catch (IOException) { saveFailed = true; }
        Check(saveFailed && agenda.HasPendingSave && shown.SequenceEqual(new[] { heldId })
            && !new Agenda(mem).Items.Single(e => e.Id == heldId).Notified,
            "failed store write keeps reminder pending in store and flags HasPendingSave");

        Check(Deliver(agenda, now).Length == 0 && !agenda.HasPendingSave
            && new Agenda(mem).Items.Single(e => e.Id == heldId).Notified,
            "running process retries store write without redisplaying and clears HasPendingSave");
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

    static void VerifySharedSpecVectors()
    {
        var vectorsPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "spec-vectors.json"));
        if (!File.Exists(vectorsPath))
            vectorsPath = Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "tests", "spec-vectors.json"));
        Check(File.Exists(vectorsPath), "shared tests/spec-vectors.json located");

        using (var doc = JsonDocument.Parse(File.ReadAllText(vectorsPath)))
        {
            foreach (var item in doc.RootElement.GetProperty("recurrenceNext").EnumerateArray())
            {
                string name = item.GetProperty("name").GetString();
                var freq = (RecurrenceFrequency)Enum.Parse(typeof(RecurrenceFrequency), item.GetProperty("frequency").GetString());
                var rule = new RecurrenceRule
                {
                    Calendar = item.GetProperty("calendar").GetString(),
                    Frequency = freq,
                    Interval = item.GetProperty("interval").GetInt32(),
                    AnchorDay = item.GetProperty("anchorDay").GetInt32()
                };
                var current = ParseIso(item.GetProperty("current").GetString());
                var expected = ParseIso(item.GetProperty("expected").GetString());
                var actual = RecurrenceCalculator.Next(current, rule);
                Check(actual == expected, "spec-vector recurrenceNext: " + name);
            }

            foreach (var item in doc.RootElement.GetProperty("occurrenceOverride").EnumerateArray())
            {
                string name = item.GetProperty("name").GetString();
                var freq = (RecurrenceFrequency)Enum.Parse(typeof(RecurrenceFrequency), item.GetProperty("frequency").GetString());
                var seriesSlot = ParseIso(item.GetProperty("seriesSlot").GetString());
                var overriddenTo = ParseIso(item.GetProperty("overriddenTo").GetString());
                var completedAt = ParseIso(item.GetProperty("completedAt").GetString());
                var expectedNext = ParseIso(item.GetProperty("expectedNext").GetString());

                var store = new InMemoryAgendaStore();
                var agenda = new Agenda(store);
                var id = agenda.Save(null, name, seriesSlot, true, false,
                    new RecurrenceRule { Frequency = freq, Interval = item.GetProperty("interval").GetInt32() }, "工作");
                agenda.RescheduleOccurrence(id, overriddenTo);
                var overridden = agenda.Items.Single(e => e.Id == id);
                Check(overridden.HasOccurrenceOverride && overridden.At == overriddenTo && overridden.BaseAt == seriesSlot,
                    "spec-vector override sets BaseAt: " + name);

                agenda.Complete(id, true, completedAt);
                var after = new Agenda(store);
                var advanced = after.Items.Single(e => e.Id == id);
                var record = after.Completions.Single(c => c.EntryId == id);
                Check(advanced.At == expectedNext && !advanced.HasOccurrenceOverride && record.WasOverridden && record.SeriesSlotAt == seriesSlot,
                    "spec-vector override advances from seriesSlot: " + name);

                after.UndoCompletion(record.Id);
                var undone = new Agenda(store).Items.Single(e => e.Id == id);
                Check(undone.At == overriddenTo && undone.BaseAt == seriesSlot && undone.HasOccurrenceOverride,
                    "spec-vector undo restores overridden At and BaseAt: " + name);
            }

            foreach (var item in doc.RootElement.GetProperty("teamCompletion").EnumerateArray())
            {
                string name = item.GetProperty("name").GetString();
                string modeStr = item.GetProperty("mode").GetString();
                var mode = String.Equals(modeStr, "any", StringComparison.OrdinalIgnoreCase)
                    ? TeamCompletionMode.Any
                    : TeamCompletionMode.All;
                var members = item.GetProperty("members").EnumerateArray().Select(m => m.GetString()).ToList();
                var completedMembers = item.GetProperty("completedMembers").EnumerateArray().Select(m => m.GetString()).ToList();
                bool expectedCompleted = item.GetProperty("expectedEntryCompleted").GetBoolean();

                var store = new InMemoryAgendaStore();
                var agenda = new Agenda(store);
                var id = agenda.Save(null, name, new DateTime(2026, 12, 5, 10, 0, 0), true, false, null, "工作");
                agenda.SetAssignment(id, mode, members);
                foreach (var m in completedMembers)
                    agenda.CompleteMember(id, m, true, new DateTime(2026, 12, 5, 10, 5, 0));
                var actual = new Agenda(store).Items.Single(e => e.Id == id).Completed;
                Check(actual == expectedCompleted, "spec-vector teamCompletion: " + name);
            }
        }
    }

    static void VerifyTeamAssignments(string dir)
    {
        var path = Path.Combine(dir, "team.xml");
        var agenda = new Agenda(path);
        var day1 = new DateTime(2026, 12, 1, 9, 0, 0);

        // One-off Any mode: check -> completes & suppresses reminder; uncheck -> reopens
        var anyId = agenda.Save(null, "值班巡检", day1, true, false, null, "运维");
        agenda.SetAssignment(anyId, TeamCompletionMode.Any, new[] { "张三", "李四" });
        Check(agenda.Search("李四", null).Single().Id == anyId, "Search finds entry by assigned member name");
        agenda.CompleteMember(anyId, "张三", true, day1.AddMinutes(-5));
        var afterAny = new Agenda(path);
        Check(afterAny.Items.Single(e => e.Id == anyId).Completed && Deliver(afterAny, day1).Length == 0,
            "team Any completion marks entry done and suppresses reminder");
        afterAny.CompleteMember(anyId, "张三", false, day1);
        Check(!new Agenda(path).Items.Single(e => e.Id == anyId).Completed,
            "unchecking sole completed member in Any mode reopens entry");

        // Recurring All mode: partial stays on day1, final member logs CompletedBy, advances to day2, resets members
        var recId = afterAny.Save(null, "版本发布检查", day1, true, false,
            new RecurrenceRule { Frequency = RecurrenceFrequency.Daily, Interval = 1 }, "工作");
        afterAny.SetAssignment(recId, TeamCompletionMode.All, new[] { "开发A", "测试B" });
        afterAny.CompleteMember(recId, "开发A", true, day1.AddMinutes(10));
        var mid = new Agenda(path);
        var midEntry = mid.Items.Single(e => e.Id == recId);
        Check(midEntry.At == day1 && midEntry.Assignment.CompletedCount() == 1 && !mid.Completions.Any(c => c.EntryId == recId),
            "recurring team All partial completion keeps current occurrence and persists member state");
        mid.CompleteMember(recId, "测试B", true, day1.AddMinutes(20));
        var next = new Agenda(path);
        var nextEntry = next.Items.Single(e => e.Id == recId);
        var comp = next.Completions.Single(c => c.EntryId == recId);
        Check(nextEntry.At == day1.AddDays(1) && nextEntry.Assignment.CompletedCount() == 0
            && comp.CompletedBy == "开发A、测试B",
            "recurring team All full completion logs CompletedBy, advances cycle, and resets member progress");

        // Validation guards
        Check(Throws<ArgumentException>(delegate { next.SetAssignment(recId, TeamCompletionMode.All, new string[0]); }),
            "empty team member list rejected");
        Check(Throws<KeyNotFoundException>(delegate { next.CompleteMember(recId, "未知成员", true); }),
            "unknown team member rejected");
    }

    static void VerifyTransferAndXmlSqliteRoundTrip(string dir)
    {
        var xmlIn = Path.Combine(dir, "rich-in.xml");
        var agenda = new Agenda(xmlIn);
        var d1 = new DateTime(2026, 3, 18, 9, 0, 0); // 2026 正月三十
        var id1 = agenda.Save(null, "农历月度 <复盘> & \"总结\"", d1, true, false,
            new RecurrenceRule { Frequency = RecurrenceFrequency.Monthly, Interval = 1, Calendar = "Lunar" }, "工作");
        agenda.SetAssignment(id1, TeamCompletionMode.All, new[] { "张三", "李四" });
        agenda.CompleteMember(id1, "张三", true, d1.AddMinutes(5));
        agenda.RescheduleOccurrence(id1, new DateTime(2026, 3, 19, 14, 0, 0));

        var id2 = agenda.Save(null, "每日例会", new DateTime(2026, 12, 1, 9, 0, 0), true, false,
            new RecurrenceRule { Frequency = RecurrenceFrequency.Daily, Interval = 1 }, "工作");
        agenda.Complete(id2, true, new DateTime(2026, 12, 1, 9, 15, 0));

        var snapshot = agenda.ExportSnapshot();
        var md = AgendaTransfer.ExportMarkdown(snapshot);
        Check(md.Contains("## 工作") && md.Contains("农历每月") && md.Contains("全员完成 (1/2)") && md.Contains("## 周期完成历史"),
            "ExportMarkdown includes categories, lunar metadata, team progress, and completion history");

        var json = AgendaTransfer.ExportJson(snapshot);
        using (var parsed = JsonDocument.Parse(json))
        {
            Check(parsed.RootElement.GetProperty("entries").GetArrayLength() == 2
                && parsed.RootElement.GetProperty("completions").GetArrayLength() == 1
                && parsed.RootElement.GetProperty("entries")[0].GetProperty("title").GetString() == "农历月度 <复盘> & \"总结\"",
                "ExportJson produces valid escaped UTF-8 JSON");
        }

        // Idempotent MergeFrom & Migrate (includes Entries + Completions + Timeline)
        var targetStore = new InMemoryAgendaStore();
        int expectedMerge = snapshot.Entries.Count + snapshot.Completions.Count + snapshot.Timeline.Count;
        int firstMerge = AgendaTransfer.Migrate(new XmlAgendaStore(xmlIn), targetStore);
        int secondMerge = AgendaTransfer.Migrate(new XmlAgendaStore(xmlIn), targetStore);
        Check(firstMerge == expectedMerge && secondMerge == 0, "AgendaTransfer.Migrate and MergeFrom are idempotent");

        // End-to-end XML -> SQLite -> XML round-trip via tools/migrate-xml-sqlite.mjs
        var toolPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "tools", "migrate-xml-sqlite.mjs"));
        if (!File.Exists(toolPath))
            toolPath = Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "tools", "migrate-xml-sqlite.mjs"));
        Check(File.Exists(toolPath), "tools/migrate-xml-sqlite.mjs located");

        var xmlOut = Path.Combine(dir, "rich-out.xml");
        var psi = new System.Diagnostics.ProcessStartInfo("node", "\"" + toolPath + "\" roundtrip \"" + xmlIn + "\" \"" + xmlOut + "\"")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        using (var proc = System.Diagnostics.Process.Start(psi))
        {
            proc.WaitForExit();
            string err = proc.StandardError.ReadToEnd();
            Check(proc.ExitCode == 0, "XML -> SQLite -> XML bridge exits cleanly: " + err);
        }

        var reloaded = new Agenda(xmlOut);
        var r1 = reloaded.Items.Single(e => e.Id == id1);
        var r2 = reloaded.Items.Single(e => e.Id == id2);
        var rc = reloaded.Completions.Single(c => c.EntryId == id2);
        Check(r1.Title == "农历月度 <复盘> & \"总结\""
            && r1.Category == "工作"
            && r1.At == new DateTime(2026, 3, 19, 14, 0, 0)
            && r1.BaseAt == d1
            && r1.Recurrence.IsLunar && r1.Recurrence.AnchorDay == 30
            && r1.IsTeamAssigned && r1.Assignment.Mode == TeamCompletionMode.All && r1.Assignment.CompletedCount() == 1
            && r2.At == new DateTime(2026, 12, 2, 9, 0, 0)
            && rc.ScheduledAt == new DateTime(2026, 12, 1, 9, 0, 0)
            && reloaded.Timeline.Count() == snapshot.Timeline.Count
            && reloaded.Timeline.Any(t => t.EntryId == id2 && t.Operation == TimelineOperation.Complete),
            "XML -> SQLite -> XML round-trip preserves entries, completions, and timeline losslessly");
    }

    static void VerifyExtendedDomainModules(string dir)
    {
        // 1. NaturalTimeParser
        var anchor = new DateTime(2026, 12, 9, 10, 0, 0); // Wednesday
        var p1 = NaturalTimeParser.Parse("明天下午3点 评审方案", anchor);
        Check(p1.HasTime && p1.At == new DateTime(2026, 12, 10, 15, 0, 0) && p1.Title == "评审方案",
            "NaturalTimeParser resolves Chinese relative day + afternoon clock");
        var p2 = NaturalTimeParser.Parse("重要：半小时后 回电话", anchor);
        Check(p2.HasTime && p2.SuggestedImportant && p2.At == anchor.AddMinutes(30) && p2.Title == "回电话",
            "NaturalTimeParser resolves important prefix and relative minutes");
        var p3 = NaturalTimeParser.Parse("整理资料清单", anchor);
        Check(!p3.HasTime && p3.Title == "整理资料清单", "NaturalTimeParser preserves timeless todo");

        // 2. Snooze + ReminderPolicy + HolidayCalendar
        var store = new InMemoryAgendaStore();
        var agenda = new Agenda(store);
        var policy = ReminderPolicy.CreateDefault();
        policy.ImportantRepeatMinutes = 10;
        policy.HolidayDoNotDisturb = true;

        var holiday = new DateTime(2026, 10, 1, 9, 0, 0);
        Check(HolidayCalendar.IsHoliday(holiday) && !HolidayCalendar.IsHoliday(anchor),
            "HolidayCalendar distinguishes statutory holiday from workday");

        var hId = agenda.Save(null, "国庆测试", holiday, true, false, null, "个人", true, "coral");
        var deliveredHoliday = new List<Entry>();
        agenda.DeliverDue(holiday, policy, due => deliveredHoliday.AddRange(due), false);
        Check(deliveredHoliday.Count == 0, "HolidayDoNotDisturb suppresses delivery on statutory holiday");

        var wId = agenda.Save(null, "重要巡检", anchor, true, false, null, "研发", true, "teal");
        var wave1 = new List<Entry>();
        agenda.DeliverDue(anchor, policy, due => wave1.AddRange(due), false);
        var wave2 = new List<Entry>();
        agenda.DeliverDue(anchor.AddMinutes(10), policy, due => wave2.AddRange(due), false);
        Check(wave1.Any(e => e.Id == wId) && wave2.Any(e => e.Id == wId),
            "ReminderPolicy re-delivers important item after configured repeat interval");

        DateTime snoozedTo = agenda.Snooze(wId, TimeSpan.FromMinutes(15), anchor.AddMinutes(10));
        Check(snoozedTo == anchor.AddMinutes(25) && agenda.Items.Single(e => e.Id == wId).At == snoozedTo,
            "Snooze updates target time and rearms delivery");

        // 3. Timeline audit + clear protection
        agenda.Complete(wId, true, anchor.AddMinutes(26));
        Check(agenda.QueryTimeline(TimelineOperation.Snooze).Count == 1
            && agenda.QueryTimeline(TimelineOperation.Complete).Count == 1,
            "Timeline tracks Snooze and Complete operations");

        // 4. DisplayPreference normalization & legacy maximized size auto-heal
        var rawPref = new DisplayPreference
        {
            DeskTransparency = 99,
            DeskWidth = 2048,
            DeskHeight = 1056,
            DeskHasPosition = true,
            EmbedOnDesktop = true,
            MainTopmost = true
        }.Normalize();
        Check(rawPref.DeskTransparency == 65
            && rawPref.DeskWidth == DisplayPreference.DefaultDeskWidth
            && rawPref.DeskHeight == DisplayPreference.DefaultDeskHeight
            && !rawPref.DeskHasPosition
            && rawPref.EmbedOnDesktop && !rawPref.MainTopmost,
            "DisplayPreference normalizes transparency, exclusivity, and auto-heals maximized dimensions");

        // 5. Policy & Display XML stores round-trip
        var polStore = new XmlPolicyStore(Path.Combine(dir, "policy.xml"));
        polStore.Save(policy);
        var loadedPol = polStore.Load();
        Check(loadedPol.ImportantRepeatMinutes == 10 && loadedPol.HolidayDoNotDisturb,
            "XmlPolicyStore persists and reloads reminder policy");

        var dispStore = new XmlDisplayPreferenceStore(Path.Combine(dir, "display.xml"));
        rawPref.SortMode = EntrySortMode.ByImportance;
        dispStore.Save(rawPref);
        var loadedDisp = dispStore.Load();
        Check(loadedDisp.EmbedOnDesktop && Math.Abs(loadedDisp.DeskTransparency - 65) < 0.001
            && loadedDisp.SortMode == EntrySortMode.ByImportance,
            "XmlDisplayPreferenceStore persists and reloads display preferences including SortMode");

        // 6. EntrySortMode deterministic ordering (ByTime / ByImportance / ByTitle)
        var sortEntries = new[]
        {
            new Entry { Id = "s-b", Title = "B任务", At = anchor.AddHours(1), Important = false },
            new Entry { Id = "s-a", Title = "A任务", At = anchor.AddHours(3), Important = false },
            new Entry { Id = "s-imp", Title = "Z重要任务", At = anchor.AddHours(2), Important = true }
        };
        Check(new DisplayPreference { SortMode = EntrySortMode.ByTime }.SortEntries(sortEntries, false).Select(e => e.Id).SequenceEqual(new[] { "s-b", "s-imp", "s-a" })
            && new DisplayPreference { SortMode = EntrySortMode.ByImportance }.SortEntries(sortEntries, false).Select(e => e.Id).SequenceEqual(new[] { "s-imp", "s-b", "s-a" })
            && new DisplayPreference { SortMode = EntrySortMode.ByTitle }.SortEntries(sortEntries, false).Select(e => e.Id).SequenceEqual(new[] { "s-a", "s-b", "s-imp" }),
            "DisplayPreference.SortEntries orders consistently across ByTime, ByImportance, and ByTitle");
    }

    static void VerifyLunarAndValidation()
    {
        var t0 = new DateTime(2026, 2, 17, 9, 0, 0); // 2026 正月初一
        Check(RecurrenceCalculator.FormatLunarDate(t0) == "正月初一", "FormatLunarDate formats 2026-02-17 as 正月初一");
        Check(RecurrenceCalculator.FormatLunarDate(new DateTime(2025, 8, 8, 9, 0, 0)) == "闰六月十五",
            "FormatLunarDate formats 2025 leap 6th month accurately");

        Check(Throws<ArgumentException>(delegate
        {
            RecurrenceRule.Normalize(new RecurrenceRule { Frequency = RecurrenceFrequency.Daily, Interval = 0 }, t0);
        }), "interval 0 rejected");
        Check(Throws<ArgumentException>(delegate
        {
            RecurrenceRule.Normalize(new RecurrenceRule { Frequency = RecurrenceFrequency.Daily, Interval = 1, Calendar = "Lunar" }, t0);
        }), "lunar daily recurrence rejected cleanly");
        Check(Throws<ArgumentException>(delegate
        {
            RecurrenceRule.Normalize(new RecurrenceRule { Frequency = RecurrenceFrequency.Monthly, Interval = 1, Calendar = "Mars" }, t0);
        }), "unknown calendar rejected cleanly");

        // Lunar monthly agenda end-to-end across 30 -> 29 -> 30 + rename preservation
        var store = new InMemoryAgendaStore();
        var agenda = new Agenda(store);
        var m1d30 = new DateTime(2026, 3, 18, 9, 0, 0); // 2026 正月三十
        var lid = agenda.Save(null, "农历月度复盘", m1d30, true, false,
            new RecurrenceRule { Frequency = RecurrenceFrequency.Monthly, Interval = 1, Calendar = "Lunar" }, "个人");
        agenda.Complete(lid, true, m1d30.AddMinutes(10));
        var m2 = new Agenda(store).Items.Single(e => e.Id == lid);
        Check(m2.At == new DateTime(2026, 4, 16, 9, 0, 0) && m2.Recurrence.AnchorDay == 30,
            "lunar monthly clamps to 29 in small month while keeping AnchorDay=30");
        agenda.Save(lid, "农历月度总结", m2.At, true, false,
            new RecurrenceRule { Frequency = RecurrenceFrequency.Monthly, Interval = 1, Calendar = "Lunar" });
        agenda.Complete(lid, true, m2.At.AddMinutes(10));
        Check(new Agenda(store).Items.Single(e => e.Id == lid).At == new DateTime(2026, 5, 16, 9, 0, 0),
            "lunar monthly restores lunar day 30 after rename on day 29");
    }

    static void VerifyRecurringLifecycleCategorySearchDelete(string dir)
    {
        var path = Path.Combine(dir, "recurrence-lifecycle.xml");
        var agenda = new Agenda(path);
        var day1 = new DateTime(2026, 12, 1, 9, 0, 0);
        var dailyId = agenda.Save(null, "每日站会", day1, true, false,
            new RecurrenceRule { Frequency = RecurrenceFrequency.Daily, Interval = 1 }, "工作");
        var personalId = agenda.Save(null, "阅读设计书", day1.AddHours(11), false, false, null, "个人");

        // Category & Search
        Check(agenda.Categories.SequenceEqual(new[] { "默认", "个人", "工作" }), "Categories returns sorted distinct list with Default first");
        Check(agenda.Search("站会", null).Single().Id == dailyId, "Search matches by title keyword");
        Check(agenda.Search("", "个人").Single().Id == personalId, "Search isolates entries by category");
        Check(!agenda.Search("站会", "个人").Any(), "Search combines keyword and category filter");

        // RescheduleOccurrence rejected on one-off entry
        Check(Throws<InvalidOperationException>(delegate
        {
            agenda.RescheduleOccurrence(personalId, day1.AddDays(1));
        }), "RescheduleOccurrence rejects one-off entries");

        // Re-overriding an overridden occurrence preserves original BaseAt
        agenda.RescheduleOccurrence(dailyId, day1.AddHours(2));
        agenda.RescheduleOccurrence(dailyId, day1.AddHours(4));
        var twice = new Agenda(path).Items.Single(e => e.Id == dailyId);
        Check(twice.At == day1.AddHours(4) && twice.BaseAt == day1, "repeated RescheduleOccurrence preserves original BaseAt");
        Check(Deliver(agenda, day1).Length == 0 && Deliver(agenda, day1.AddHours(4)).SequenceEqual(new[] { dailyId }),
            "overridden occurrence suppresses old time and fires at overridden time");

        // Complete overridden occurrence & verify next occurrence + history
        agenda.Complete(dailyId, true, day1.AddHours(5));
        var reloaded = new Agenda(path);
        var next = reloaded.Items.Single(e => e.Id == dailyId);
        Check(next.At == day1.AddDays(1) && !next.HasOccurrenceOverride && !next.Notified,
            "completing overridden daily entry returns to normal next-day schedule");

        // Delete entry preserves immutable completion history and allows safe UndoCompletion
        var compId = reloaded.Completions.Single(c => c.EntryId == dailyId).Id;
        reloaded.Delete(dailyId);
        var afterDelete = new Agenda(path);
        Check(!afterDelete.Items.Any(e => e.Id == dailyId) && afterDelete.Completions.Any(c => c.Id == compId),
            "Delete removes entry while preserving completion history");
        afterDelete.UndoCompletion(compId);
        Check(!new Agenda(path).Completions.Any(c => c.Id == compId),
            "UndoCompletion on deleted entry safely removes history record");

        // Multi-day overdue catch-up
        var catchId = afterDelete.Save(null, "每日打卡", day1, true, false,
            new RecurrenceRule { Frequency = RecurrenceFrequency.Daily, Interval = 1 });
        afterDelete.Complete(catchId, true, new DateTime(2026, 12, 5, 10, 0, 0));
        Check(new Agenda(path).Items.Single(e => e.Id == catchId).At == new DateTime(2026, 12, 6, 9, 0, 0),
            "overdue recurring completion catches up past missed periods");
    }

    static int Main()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "ShixuCoreQA-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            VerifyOneOffAndValidation(tempDir);
            VerifyLegacyAndCorruptXml(tempDir);
            VerifyDeliveryRecoveryWithStore();
            VerifyTodoExtractor();
            VerifySharedSpecVectors();
            VerifyLunarAndValidation();
            VerifyRecurringLifecycleCategorySearchDelete(tempDir);
            VerifyTeamAssignments(tempDir);
            VerifyTransferAndXmlSqliteRoundTrip(tempDir);
            VerifyExtendedDomainModules(tempDir);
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
