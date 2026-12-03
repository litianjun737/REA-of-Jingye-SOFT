using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Shixu
{
    public sealed class CaptureDialog : Window
    {
        public readonly Grid Page=Planner.Layout("Capture.xaml");
        public sealed class Candidate
        {
            public string Title;
            public bool Action;
        }
        public static IEnumerable<Candidate> Candidates(string text)
        {
            foreach (var item in TodoExtractor.Extract(text))
                yield return new Candidate { Title = item.Title, Action = item.Action };
        }
        T Find<T>(string name) where T:FrameworkElement {return (T)Page.FindName(name);}
        public CaptureDialog(Agenda agenda)
        {
            Title="提取待办"; Width=480; Height=485; MinWidth=380; MinHeight=350;
            WindowStartupLocation=WindowStartupLocation.CenterOwner;Content=Page;
            var source=Find<TextBox>("SourceText");
            var choices=Find<StackPanel>("Choices");
            var import=Find<Button>("Import");
            Action update=delegate {
                int selected=choices.Children.OfType<CheckBox>().Count(c=>c.IsChecked==true);
                Find<TextBlock>("Selection").Text=String.Format("候选 {0} 项  ·  已选 {1} 项",choices.Children.Count,selected);
                import.IsEnabled=selected>0;
            };
            source.TextChanged+=delegate {
                // Preserve intentional exclusions while the source is being edited.
                var previous=choices.Children.OfType<CheckBox>().GroupBy(c=>(string)c.Tag)
                    .ToDictionary(g=>g.Key,g=>new Queue<bool>(g.Select(c=>c.IsChecked==true)));
                choices.Children.Clear();
                foreach(var candidate in Candidates(source.Text))
                {
                    string title=candidate.Title;
                    Queue<bool> prior;
                    bool selected=previous.TryGetValue(title,out prior)&&prior.Count>0?prior.Dequeue():candidate.Action;
                    var check=new CheckBox {Content=new TextBlock {Text=title,TextWrapping=TextWrapping.Wrap},Tag=title,
                        IsChecked=selected,Margin=new Thickness(2,4,5,4)};
                    check.Click+=delegate {update();};choices.Children.Add(check);
                }
                update();
            };
            import.Click+=delegate {
                try {
                    agenda.Capture(choices.Children.OfType<CheckBox>().Where(c=>c.IsChecked==true).Select(c=>(string)c.Tag));
                    DialogResult=true;
                } catch(Exception ex) {Find<TextBlock>("Validation").Text=ex.Message;}
            };
            update();Loaded+=delegate {source.Focus();};
        }
    }
}
