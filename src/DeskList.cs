using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Shixu
{
    public sealed class DeskList : Window
    {
        public readonly Grid Page = Planner.Layout("Desk.xaml");
        readonly Agenda agenda;
        readonly Action changed;
        T Find<T>(string name) where T:FrameworkElement { return (T)Page.FindName(name); }
        public DeskList(Agenda agenda, Action changed)
        {
            this.agenda=agenda;
            this.changed=changed;
            Title="时序 · 桌面清单";
            WindowStyle=WindowStyle.None;
            AllowsTransparency=true;
            Background=Brushes.Transparent;
            ResizeMode=ResizeMode.CanResizeWithGrip;
            Width=350; Height=380; MinWidth=300; MinHeight=215;
            var area=SystemParameters.WorkArea;
            Left=Math.Max(area.Left,area.Right-Width-24); Top=area.Top+24;
            Topmost=true; ShowActivated=false; Content=Page;
            Find<Button>("CloseDesk").Click+=delegate {Close();};
            Find<Border>("Grip").MouseLeftButtonDown+=delegate {if(Mouse.LeftButton==MouseButtonState.Pressed) DragMove();};
            Find<CheckBox>("Pin").Click+=delegate {Topmost=Find<CheckBox>("Pin").IsChecked==true;};
            Find<ComboBox>("Scope").SelectionChanged+=delegate {Refresh();};
            Find<CheckBox>("IncludeDone").Click+=delegate {Refresh();};
            Find<Slider>("Transparency").ValueChanged+=delegate {SetBackground();};
            SetBackground(); Refresh();
        }
        void SetBackground()
        {
            double opacity=1-Find<Slider>("Transparency").Value/100;
            Find<Border>("Surface").Background=new SolidColorBrush(Color.FromRgb(23,38,54)){Opacity=opacity};
        }
        public void Refresh()
        {
            var rows=Find<StackPanel>("DeskRows");rows.Children.Clear();
            int scope=Find<ComboBox>("Scope").SelectedIndex;
            bool includeDone=Find<CheckBox>("IncludeDone").IsChecked==true;
            var entries=agenda.Items.Where(e=>(includeDone||!e.Completed) &&
                (scope==0 || (scope==1 ? !e.Unscheduled && e.At.Date==DateTime.Today : e.Unscheduled)))
                .OrderBy(e=>e.Completed).ThenBy(e=>e.Unscheduled).ThenBy(e=>e.At).ThenBy(e=>e.Title);
            foreach(var entry in entries)
            {
                var label=new StackPanel();
                var title=new TextBlock { Foreground=Brushes.White,Text=entry.Title,TextWrapping=TextWrapping.Wrap,FontSize=15 };
                if(entry.Completed) title.TextDecorations=TextDecorations.Strikethrough;
                label.Children.Add(title);
                label.Children.Add(new TextBlock {Text=entry.Unscheduled?"未排期":entry.At.ToString("M月d日  HH:mm"),
                    FontSize=12, Foreground=new SolidColorBrush(Color.FromRgb(211,232,245))});
                var toggle=new CheckBox {Content=label,IsChecked=entry.Completed,Tag=entry.Id,
                    Margin=new Thickness(1,6,6,6),VerticalContentAlignment=VerticalAlignment.Center};
                System.Windows.Automation.AutomationProperties.SetName(toggle,(entry.Completed?"恢复待办 ":"标记完成 ")+entry.Title);
                toggle.Click+=delegate {
                    try {agenda.Complete(entry.Id,toggle.IsChecked==true);}
                    catch(Exception ex) {MessageBox.Show(this,ex.Message,"保存失败");}
                    changed(); Refresh();
                };
                rows.Children.Add(toggle);
            }
            Find<TextBlock>("None").Visibility=rows.Children.Count==0?Visibility.Visible:Visibility.Collapsed;
        }
    }
}
