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
            var editor=Planner.Layout("Editor.xaml");
            Check(editor.FindName("SaveButton")!=null && editor.FindName("TimeInput")!=null,"editor layout");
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
            return 0;
        }
        catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
}
