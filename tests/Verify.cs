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
    static void Check(bool ok,string name)
    {
        if (!ok) throw new Exception(name);
        Console.WriteLine("PASS " + name);
    }
    static void Snapshot(Grid page, string path, int w, int h)
    {
        page.Measure(new Size(w,h));
        page.Arrange(new Rect(0,0,w,h)); page.UpdateLayout();
        var image=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);
        image.Render(page);
        var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(image));
        using(var file=File.Create(path)) png.Save(file);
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
        var path = Path.Combine(folder, "legacy.xml");
        File.WriteAllText(path, @"<ArrayOfEntry>
  <Entry><Id>legacy-pending</Id><Title>旧版待提醒</Title><At>2026-11-30T09:30:00</At><Reminder>true</Reminder><Completed>false</Completed><Notified>false</Notified></Entry>
  <Entry><Id>legacy-shown</Id><Title>旧版已提醒</Title><At>2026-11-30T09:30:00</At><Reminder>true</Reminder><Completed>false</Completed><Notified>true</Notified></Entry>
</ArrayOfEntry>");
        var agenda = new Agenda(path);
        Check(Deliver(agenda, now).SequenceEqual(new[] { "legacy-pending" }),
            "legacy XML keeps IDs, schedules, and already notified reminders");
    }
    static void VerifyRecurring(string folder, string output)
    {
        var now = new DateTime(2026, 12, 7, 8, 0, 0);
        var path = Path.Combine(folder, "recurring.xml");
        var agenda = new Agenda(path);
        agenda.Save(null, "每周复盘", now.Date.AddHours(9), true, false, "Weekly");
        agenda.EnsureOccurrences(now);
        Check(agenda.Items.Select(e => e.Slot).OrderBy(d => d).SequenceEqual(new[] { now.Date, now.Date.AddDays(7) }),
            "weekly series expands this period and the next");
        Check(new Agenda(path).Items.Count() == 2, "expanded periods persist to disk");

        agenda.EnsureOccurrences(now);
        agenda.EnsureOccurrences(now.AddDays(1));
        Check(agenda.Items.Count() == 2, "expansion is idempotent across repeated runs");

        string current = agenda.Items.Single(e => e.Slot.Date == now.Date).Id;
        string upcoming = agenda.Items.Single(e => e.Slot.Date == now.Date.AddDays(7)).Id;
        agenda.Complete(current, true);
        agenda.EnsureOccurrences(now.AddDays(1));
        Check(new Agenda(path).Items.Single(e => e.Id == current).Completed, "this period keeps its own completion record");
        Check(agenda.Items.Count(e => e.Slot.Date == now.Date.AddDays(7)) == 1, "completing this period leaves the next one intact");

        agenda.Save(current, "复盘（本期补记）", now.Date.AddHours(10), true, false, "Weekly");
        Check(agenda.Items.Single(e => e.Id == upcoming).Title == "每周复盘", "editing one period does not rewrite the series");

        var longRun = new Agenda(Path.Combine(folder, "long-run.xml"));
        longRun.Save(null, "周会", now.Date.AddHours(9), true, false, "Weekly");
        longRun.EnsureOccurrences(now.AddDays(30));
        Check(longRun.Items.Count() >= 5 && longRun.Items.All(e => e.Slot.DayOfWeek == now.DayOfWeek),
            "weekly series keeps expanding up to the horizon on the same weekday");

        agenda.Save(upcoming, "每周复盘", now.Date.AddDays(7).AddHours(9), true, false, "None");
        agenda.EnsureOccurrences(now.AddDays(30));
        Check(agenda.Items.Count(e => e.Slot.Date > now.Date.AddDays(7)) == 0, "clearing the rule stops future periods");

        var monthlyPath = Path.Combine(folder, "monthly.xml");
        var monthly = new Agenda(monthlyPath);
        monthly.Save(null, "月末对账", new DateTime(2027, 1, 31, 10, 0, 0), true, false, "Monthly");
        monthly.EnsureOccurrences(new DateTime(2027, 2, 27, 9, 0, 0));
        Check(monthly.Items.Any(e => e.Slot == new DateTime(2027, 2, 28)), "monthly rule clamps to the last day of a short month");
        monthly.EnsureOccurrences(new DateTime(2027, 3, 27, 9, 0, 0));
        Check(monthly.Items.Any(e => e.Slot == new DateTime(2027, 3, 31)), "monthly rule returns to the original day after clamping");

        var dailyPath = Path.Combine(folder, "daily.xml");
        var daily = new Agenda(dailyPath);
        daily.Save(null, "每日站会", new DateTime(2026, 12, 4, 9, 0, 0), true, false, "Daily");
        daily.EnsureOccurrences(now);
        Check(daily.Items.Count() == 11, "daily series backfills the closed window");
        string[] due = Deliver(daily, new DateTime(2026, 12, 7, 10, 0, 0));
        Check(due.Length == 1 && daily.Items.Single(e => e.Id == due[0]).Slot.Date == now.Date,
            "only the latest missed period is announced");
        Check(daily.Items.Count(e => !e.Completed && e.Notified && e.Slot < now.Date) == 3,
            "earlier missed periods are recorded without a second prompt");
        Check(Deliver(new Agenda(dailyPath), new DateTime(2026, 12, 7, 10, 0, 0)).Length == 0,
            "reopening does not repeat the missed prompt");

        var convertPath = Path.Combine(folder, "convert.xml");
        var convert = new Agenda(convertPath);
        string convertId = convert.Save(null, "临时例会", now.Date.AddHours(15), true);
        convert.Save(convertId, "临时例会", now.Date.AddHours(15), true, false, "Daily");
        convert.EnsureOccurrences(now);
        Check(convert.Items.Count() == 8, "a scheduled entry can be promoted to a series");

        var batchPath = Path.Combine(folder, "batch.xml");
        var batch = new Agenda(batchPath);
        batch.Capture(new[] { "整理资料" });
        batch.EnsureOccurrences(now);
        Check(batch.Items.Count() == 1 && batch.Items.Single().SeriesId == null, "captured todos stay one-off");

        var skipPath = Path.Combine(folder, "skip.xml");
        var skipped = new Agenda(skipPath);
        skipped.Save(null, "每日巡检", now.Date.AddHours(9), true, false, "Daily");
        skipped.EnsureOccurrences(now);
        string skippedId = skipped.Items.Single(e => e.Slot.Date == now.Date).Id;
        string tomorrow = skipped.Items.Single(e => e.Slot.Date == now.Date.AddDays(1)).Id;
        skipped.Skip(skippedId, true);
        Check(Deliver(skipped, new DateTime(2026, 12, 7, 10, 0, 0)).Length == 0, "a skipped period raises no reminder");
        Check(Deliver(skipped, new DateTime(2026, 12, 8, 10, 0, 0)).Single() == tomorrow, "the next period still arrives after a skip");
        var skippedOnDisk = new Agenda(skipPath).Items.Single(e => e.Id == skippedId);
        Check(skippedOnDisk.Skipped && !skippedOnDisk.Completed, "skip is recorded without counting as done");
        skipped.Skip(skippedId, false);
        Check(Deliver(skipped, new DateTime(2026, 12, 7, 10, 0, 0)).Single() == skippedId, "restoring a skipped period makes it due again");

        var stopPath = Path.Combine(folder, "stop.xml");
        var stopping = new Agenda(stopPath);
        stopping.Save(null, "每周站会", now.Date.AddHours(9), true, false, "Weekly");
        stopping.EnsureOccurrences(now);
        var stopList = stopping.Items.OrderBy(e => e.Slot).ToList();
        stopping.Complete(stopList[0].Id, true);
        stopping.StopSeries(stopList[1].Id);
        Check(stopping.Items.Count() == 1 && stopping.Items.Single().Id == stopList[0].Id,
            "stopping a series removes its unfinished future periods");
        stopping.EnsureOccurrences(now.AddDays(60));
        Check(stopping.Items.Count() == 1, "a stopped series does not grow on reopen");
        Check(new Agenda(stopPath).Items.All(e => e.Repeat == null), "stopping persists without leaving a live rule");

        var allPath = Path.Combine(folder, "apply-all.xml");
        var applying = new Agenda(allPath);
        applying.Save(null, "周会", now.Date.AddHours(9), true, false, "Weekly");
        applying.EnsureOccurrences(now.AddDays(14));
        var applyList = applying.Items.OrderBy(e => e.Slot).ToList();
        Check(applyList.Count == 4, "four weekly periods are available for a series edit");
        applying.Complete(applyList[0].Id, true);
        applying.SaveSeriesFuture(applyList[1].Id, "周会（改晚间）", now.Date.AddDays(7).AddHours(20), true, "Weekly");
        Check(applying.Items.Count(e => !e.Completed && e.Title == "周会（改晚间）" && e.At.Hour == 20) == 3,
            "apply-to-all rewrites every unfinished future period");
        var kept = applying.Items.Single(e => e.Id == applyList[0].Id);
        Check(kept.Title == "周会" && kept.At.Hour == 9, "completed history keeps its original title and time");
        applying.EnsureOccurrences(now.AddDays(21));
        Check(applying.Items.Any(e => e.Slot == now.Date.AddDays(28) && e.Title == "周会（改晚间）" && e.At.Hour == 20),
            "periods generated later inherit the edited title and time");

        var legacyPath = Path.Combine(folder, "legacy-roundtrip.xml");
        File.WriteAllText(legacyPath, "<ArrayOfEntry><Entry><Id>old-1</Id><Title>旧条目</Title><At>2026-12-05T09:30:00</At><Reminder>true</Reminder><Completed>false</Completed><Notified>false</Notified></Entry></ArrayOfEntry>");
        var legacy = new Agenda(legacyPath);
        legacy.EnsureOccurrences(now);
        Check(legacy.Items.Count() == 1, "legacy entries without a series never expand");
        legacy.Save("old-1", "旧条目改名", new DateTime(2026, 12, 15, 9, 30, 0), true);
        var reread = new Agenda(legacyPath).Items.Single();
        Check(reread.Id == "old-1" && reread.SeriesId == null && reread.Repeat == null && !reread.Completed
            && reread.At == new DateTime(2026, 12, 15, 9, 30, 0), "legacy file keeps its identity and gains no series after a rewrite");
        Check(Layouts.Load("Editor.xaml").FindName("RepeatInput") != null, "editor exposes a repeat choice");
        var editorPage = Layouts.Load("Editor.xaml");
        Check(editorPage.FindName("SkipInput") != null && editorPage.FindName("StopSeries") != null
            && editorPage.FindName("ApplyAll") != null, "editor exposes skip, stop and apply-to-all actions");
        foreach (var name in new[] { "SkipInput", "StopSeries", "ApplyAll" })
            ((FrameworkElement)editorPage.FindName(name)).Visibility = Visibility.Visible;
        ((CheckBox)editorPage.FindName("SkipInput")).IsChecked = true;
        ((TextBlock)editorPage.FindName("FormHeading")).Text = "编辑日程";
        ((TextBox)editorPage.FindName("TitleInput")).Text = "每周复盘";
        Snapshot(editorPage, Path.Combine(output, "editor-preview.png"), 400, 560);
    }
    static void VerifyDomainSeams(DateTime now)
    {
        var store = new MemoryAgendaStore();
        var agenda = new Agenda(store);
        agenda.Save(null, "内存条目", now.Date.AddHours(9), true, false, Recurrence.Daily);
        agenda.EnsureOccurrences(now);
        Check(agenda.Items.Count() == 8, "domain rules run without touching the file system");
        Check(store.Load().Count() == 8, "the store receives every committed period");

        Check(Recurrence.SlotAt(new DateTime(2027, 1, 31), Recurrence.Monthly, 1) == new DateTime(2027, 2, 28), "recurrence clamps short months");
        Check(Recurrence.SlotAt(new DateTime(2027, 1, 31), Recurrence.Monthly, 2) == new DateTime(2027, 3, 31), "recurrence keeps the anchor day");
        Check(Recurrence.SlotAt(now.Date, Recurrence.Weekly, 2) == now.Date.AddDays(14), "recurrence steps a fixed span");
        Check(Recurrence.Label(Recurrence.Weekly) == "每周" && Recurrence.Label(null) == "", "rule labels live in one place");

        var probe = new Entry { At = now.Date.AddHours(9), Reminder = true };
        Check(!probe.IsDue(now.Date.AddHours(8)) && probe.IsDue(now.Date.AddHours(10)), "due test reads only the entry");
        probe.Skipped = true;
        Check(!probe.IsDue(now.Date.AddHours(10)), "skipped entries are never due");
        Check(Labels.Status(new Entry { Repeat = Recurrence.Weekly, Skipped = true }) == "每周 · 已跳过", "status label carries the rule prefix");
        Check(TodoExtractor.Extract("- [ ] 复核清单").Single().Title == "复核清单", "extraction works without a window");
    }
    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            var path=Path.Combine(args[0],"fixture.xml");
            var agenda=new Agenda(path);
            var a=new DateTime(2026,11,30,9,30,0);
            var b=a.AddMinutes(5);
            var id=agenda.Save(null,"改期样例",a,true);
            agenda.Save(id,"改期样例",b,true);
            agenda=new Agenda(path);
            Check(agenda.Items.Single().At==b,"reschedule survives reload");
            Check(Deliver(agenda,a).Length==0,"old reminder suppressed");
            Check(Deliver(agenda,b).Single()==id,"new reminder fires");
            Check(Deliver(new Agenda(path),b.AddDays(1)).Length==0,"delivered state survives reload");
            agenda.Save(id,"更名",b,true);
            Check(Deliver(agenda,b).Length==0,"rename does not rearm");
            agenda.Save(id,"改期",b.AddHours(2),true);
            agenda.Complete(id,true);
            Check(Deliver(new Agenda(path),b.AddDays(1)).Length==0,"completed reminder stays quiet");
            agenda.Complete(id,false);
            Check(Deliver(new Agenda(path),b.AddDays(1)).Length==1,"missed reminder on reopen");
            agenda=new Agenda(path);
            agenda.Save(null,"静音",a,false);
            Check(Deliver(agenda,b.AddDays(2)).Length==0,"disabled reminder stays quiet");
            var count=agenda.Items.Count();
            try {agenda.Save(null,"  ",a,true);} catch(ArgumentException){}
            Check(agenda.Items.Count()==count,"blank title rejected");
            VerifyReminderRecovery(args[0],b);
            VerifyLegacyAgenda(args[0],b);
            VerifyRecurring(args[0], args[1]);
            VerifyDomainSeams(b);
            var sample=new Agenda(Path.Combine(args[0],"sample.xml"));
            var today=DateTime.Today;
            sample.Complete(sample.Save(null,"整理本周项目清单",today.AddHours(9),false),true);
            sample.Save(null,"讨论日历视图设计",today.AddHours(10).AddMinutes(30),true);
            sample.Save(null,"复核改期提醒用例",today.AddHours(14),true);
            sample.Save(null,"留半小时读书",today.AddHours(20),false);
            var planner=new Planner(sample);
            var page=planner.Page;
            planner.Content=null;
            page.Language=XmlLanguage.GetLanguage("zh-CN");
            Check(((StackPanel)page.FindName("Rows")).Children.Count==4,"day view shows four fixtures");
            Snapshot(page,Path.Combine(args[1],"preview.png"),960,625);
            ((Button)page.FindName("DoneView")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(((StackPanel)page.FindName("Rows")).Children.Count==1,"completed view");
            ((Button)page.FindName("PendingView")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(((StackPanel)page.FindName("Rows")).Children.Count==3,"pending view");
            ((Button)page.FindName("Next")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(((StackPanel)page.FindName("Empty")).Visibility==Visibility.Visible,"week navigation / empty state");
            var editor=Layouts.Load("Editor.xaml");
            Check(editor.FindName("SaveButton")!=null && editor.FindName("TimeInput")!=null,"editor layout");
            var lines=TodoExtractor.Extract("- [ ] 核对议程\n- [x] 上次已做\n1. 约时间\n\n☐ 联系设计师\n2026.12.01 样稿").Select(c=>c.Title).ToArray();
            Check(lines.SequenceEqual(new[]{"核对议程","约时间","联系设计师","2026.12.01 样稿"}),"extract open checklist lines and preserve dates");
            var capture=new CaptureDialog(sample);
            ((TextBox)capture.Page.FindName("SourceText")).Text="整理图纸\n约时间";
            Check(((StackPanel)capture.Page.FindName("Choices")).Children.Count==2,"capture preview selectable rows");
            ((TextBox)capture.Page.FindName("SourceText")).Text="周例会纪要\n待办：核对数据\n李工负责提交初稿";
            Check(((StackPanel)capture.Page.FindName("Choices")).Children.OfType<CheckBox>()
                .Where(c=>c.IsChecked==true).Select(c=>(string)c.Tag).SequenceEqual(new[]{"核对数据","李工负责提交初稿"}),"action extraction separates meeting context from tasks");
            sample.Capture(lines.Take(2));
            var unscheduled=sample.Items.First(e=>e.Unscheduled);
            Check(new Agenda(Path.Combine(args[0],"sample.xml")).Items.Count(e=>e.Unscheduled)==2,"batch persists as unscheduled");
            int before=sample.Items.Count();
            try {sample.Capture(new[]{"未提交行",new string('X',181)});} catch(ArgumentException){}
            Check(sample.Items.Count()==before,"invalid batch is atomic");
            var unscheduledIds=sample.Items.Where(e=>e.Unscheduled).Select(e=>e.Id).ToArray();
            Check(!Deliver(sample,today.AddYears(1)).Intersect(unscheduledIds).Any(),"unscheduled not notified");
            var desk=new DeskList(sample,delegate{((Button)page.FindName("PendingView")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));});
            var deskRows=(StackPanel)desk.Page.FindName("DeskRows");
            ((ComboBox)desk.Page.FindName("Scope")).SelectedIndex=2;
            Check(deskRows.Children.Count==2,"desktop filters unscheduled");
            var toggle=deskRows.Children.OfType<CheckBox>().Single(c=>(string)c.Tag==unscheduled.Id);
            toggle.IsChecked=true;toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(deskRows.Children.Count==1 && ((StackPanel)page.FindName("Rows")).Children.Count==4 &&
                new Agenda(Path.Combine(args[0],"sample.xml")).Items.Single(e=>e.Id==unscheduled.Id).Completed,"desktop check updates shared main view and disk");
            var showDone=(CheckBox)desk.Page.FindName("IncludeDone");
            showDone.IsChecked=true;showDone.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var restore=deskRows.Children.OfType<CheckBox>().Single(c=>(string)c.Tag==unscheduled.Id);
            restore.IsChecked=false;restore.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(!sample.Items.Single(e=>e.Id==unscheduled.Id).Completed,"desktop restores completed task");
            var slider=(Slider)desk.Page.FindName("Transparency");slider.Value=45;
            Check(Math.Abs(((Border)desk.Page.FindName("Surface")).Background.Opacity-.55)<.001 && desk.Page.Opacity==1,"background transparency preserves content opacity");
            var pin=(CheckBox)desk.Page.FindName("Pin");pin.IsChecked=false;pin.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(!desk.Topmost,"desktop pin switch");
            sample.Save(unscheduled.Id,unscheduled.Title,b,true);
            Check(!sample.Items.Single(e=>e.Id==unscheduled.Id).Unscheduled,"captured task can be scheduled");
            ((ComboBox)desk.Page.FindName("Scope")).SelectedIndex=0;
            slider.Value=15;
            var deskPage=desk.Page;desk.Content=null;
            Snapshot(deskPage,Path.Combine(args[1],"desktop-preview.png"),350,420);
            var scheduledToggle = deskRows.Children.OfType<CheckBox>().Single(c => (string)c.Tag == unscheduled.Id);
            scheduledToggle.IsChecked = true;
            scheduledToggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var reopened = new Agenda(Path.Combine(args[0], "sample.xml"));
            Check(reopened.Items.Single(e => e.Id == unscheduled.Id).Completed &&
                !Deliver(reopened, b).Contains(unscheduled.Id), "desktop completion suppresses a scheduled reminder after reopen");
            return 0;
        }
        catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
}
