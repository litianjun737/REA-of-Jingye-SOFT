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
    static void VerifyRecurrence(string folder)
    {
        var path = Path.Combine(folder, "recurrence.xml");
        var agenda = new Agenda(path);
        var day1 = new DateTime(2026, 12, 1, 9, 0, 0);
        var dailyId = agenda.Save(null, "每日站会", day1, true, false,
            new RecurrenceRule { Frequency = RecurrenceFrequency.Daily, Interval = 1 });
        Check(Deliver(agenda, day1).SequenceEqual(new[] { dailyId }), "recurring reminder fires on first occurrence");
        Check(Deliver(new Agenda(path), day1.AddMinutes(5)).Length == 0, "recurring reminder deduplicates on reopen");

        agenda.Complete(dailyId, true, day1.AddMinutes(10));
        var reloaded = new Agenda(path);
        var nextDaily = reloaded.Items.Single(e => e.Id == dailyId);
        var completion = reloaded.Completions.Single(c => c.EntryId == dailyId);
        Check(!nextDaily.Completed && !nextDaily.Notified && nextDaily.At == day1.AddDays(1)
            && completion.ScheduledAt == day1 && completion.AdvancedToAt == day1.AddDays(1),
            "completing recurring item records history and advances to next occurrence");
        Check(Deliver(reloaded, day1.AddHours(2)).Length == 0, "completed occurrence does not refire on reopen");
        Check(Deliver(reloaded, day1.AddDays(1)).SequenceEqual(new[] { dailyId }), "next occurrence fires on schedule");
        Check(Deliver(new Agenda(path), day1.AddDays(1).AddMinutes(5)).Length == 0, "next occurrence deduplicates after reload");

        // Rollback latest completion restores previous occurrence and notification state.
        reloaded.UndoCompletion(completion.Id);
        var rolledBack = new Agenda(path);
        var restored = rolledBack.Items.Single(e => e.Id == dailyId);
        Check(!rolledBack.Completions.Any(c => c.EntryId == dailyId) && restored.At == day1 && restored.Notified,
            "undoing latest recurring completion restores previous occurrence and notified flag");

        // Multi-day overdue catch-up prevents reminder storm.
        rolledBack.Complete(dailyId, true, new DateTime(2026, 12, 5, 10, 0, 0));
        Check(new Agenda(path).Items.Single(e => e.Id == dailyId).At == new DateTime(2026, 12, 6, 9, 0, 0),
            "overdue recurring completion catches up past missed periods");

        // Monthly anchor day preserved across Feb and across rename.
        var jan31 = new DateTime(2026, 1, 31, 9, 0, 0);
        var monthlyId = rolledBack.Save(null, "月末对账", jan31, true, false,
            new RecurrenceRule { Frequency = RecurrenceFrequency.Monthly, Interval = 1 });
        rolledBack.Complete(monthlyId, true, jan31.AddMinutes(30));
        var feb = rolledBack.Items.Single(e => e.Id == monthlyId);
        Check(feb.At == new DateTime(2026, 2, 28, 9, 0, 0), "monthly recurrence clamps Jan 31 to Feb 28");
        rolledBack.Save(monthlyId, "月末财务对账", feb.At, true, false,
            new RecurrenceRule { Frequency = RecurrenceFrequency.Monthly, Interval = 1 });
        rolledBack.Complete(monthlyId, true, feb.At.AddMinutes(30));
        Check(new Agenda(path).Items.Single(e => e.Id == monthlyId).At == new DateTime(2026, 3, 31, 9, 0, 0),
            "monthly recurrence restores anchor day 31 in March after rename");

        // Weekdays skips weekend.
        var fri = new DateTime(2026, 12, 4, 9, 30, 0);
        var wdId = rolledBack.Save(null, "工作日晨会", fri, true, false,
            new RecurrenceRule { Frequency = RecurrenceFrequency.Weekdays, Interval = 1 }, "工作");
        rolledBack.Complete(wdId, true, fri.AddMinutes(5));
        Check(new Agenda(path).Items.Single(e => e.Id == wdId).At == new DateTime(2026, 12, 7, 9, 30, 0),
            "weekdays recurrence skips Saturday and Sunday");

        // Single-occurrence override preserves series slot and rolls back cleanly.
        var wed = new DateTime(2026, 12, 2, 9, 0, 0);
        var weeklyId = rolledBack.Save(null, "周三同步会", wed, true, false,
            new RecurrenceRule { Frequency = RecurrenceFrequency.Weekly, Interval = 1 }, "工作");
        rolledBack.RescheduleOccurrence(weeklyId, new DateTime(2026, 12, 3, 14, 0, 0));
        rolledBack.Complete(weeklyId, true, new DateTime(2026, 12, 3, 14, 15, 0));
        var afterOverride = new Agenda(path);
        Check(afterOverride.Items.Single(e => e.Id == weeklyId).At == new DateTime(2026, 12, 9, 9, 0, 0),
            "overridden weekly occurrence advances back to next Wednesday");

        // Lunar yearly Spring Festival 2026 -> 2027.
        var cny2026 = new DateTime(2026, 2, 17, 9, 0, 0);
        var lunarId = afterOverride.Save(null, "春节拜年", cny2026, true, false,
            new RecurrenceRule { Frequency = RecurrenceFrequency.Yearly, Interval = 1, Calendar = "Lunar" }, "个人");
        afterOverride.Complete(lunarId, true, cny2026.AddMinutes(10));
        Check(new Agenda(path).Items.Single(e => e.Id == lunarId).At == new DateTime(2027, 2, 6, 9, 0, 0),
            "lunar yearly recurrence advances 2026 Spring Festival to 2027-02-06");

        // Category search and entry deletion.
        Check(afterOverride.Search("春节", "个人").Single().Id == lunarId, "category and keyword search works");
        afterOverride.Delete(lunarId);
        Check(!new Agenda(path).Items.Any(e => e.Id == lunarId), "delete removes entry from disk");

        // Team assignment Any/All and Markdown/JSON export.
        var teamId = afterOverride.Save(null, "发版评审", wed, true, false, null, "工作");
        afterOverride.SetAssignment(teamId, TeamCompletionMode.All, new[] { "张三", "李四" });
        afterOverride.CompleteMember(teamId, "张三", true, wed.AddMinutes(5));
        Check(!new Agenda(path).Items.Single(e => e.Id == teamId).Completed, "team All stays pending until all complete");
        afterOverride.CompleteMember(teamId, "李四", true, wed.AddMinutes(10));
        Check(new Agenda(path).Items.Single(e => e.Id == teamId).Completed, "team All completes when final member completes");
        var exportedMd = AgendaTransfer.ExportMarkdown(afterOverride.ExportSnapshot());
        var exportedJson = AgendaTransfer.ExportJson(afterOverride.ExportSnapshot());
        Check(exportedMd.Contains("发版评审") && exportedJson.Contains("\"entries\""), "Markdown and JSON export produce output");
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
            VerifyRecurrence(args[0]);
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
            Check(page.FindName("CategoryFilter")!=null && page.FindName("SearchInput")!=null && page.FindName("Export")!=null,"main layout has category filter, search, and export");
            Snapshot(page,Path.Combine(args[1],"preview.png"),960,625);
            ((Button)page.FindName("DoneView")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(((StackPanel)page.FindName("Rows")).Children.Count==1,"completed view");
            ((Button)page.FindName("PendingView")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(((StackPanel)page.FindName("Rows")).Children.Count==3,"pending view");
            ((Button)page.FindName("Next")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(((StackPanel)page.FindName("Empty")).Visibility==Visibility.Visible,"week navigation / empty state");
            var editor=Planner.Layout("Editor.xaml");
            Check(editor.FindName("SaveButton")!=null && editor.FindName("TimeInput")!=null
                && editor.FindName("RepeatInput")!=null && editor.FindName("IntervalInput")!=null
                && editor.FindName("CategoryInput")!=null && editor.FindName("CalendarInput")!=null
                && editor.FindName("TeamModeInput")!=null && editor.FindName("TeamMembersInput")!=null
                && editor.FindName("OccurrenceOnlyInput")!=null && editor.FindName("DeleteButton")!=null,"editor layout");
            var lines=CaptureDialog.Candidates("- [ ] 核对议程\n- [x] 上次已做\n1. 约时间\n\n☐ 联系设计师\n2026.12.01 样稿").Select(c=>c.Title).ToArray();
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
            Check(((StackPanel)page.FindName("Rows")).Children.Count == 3, "done view shows recurring completion history alongside completed one-offs");
            return 0;
        }
        catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
}
