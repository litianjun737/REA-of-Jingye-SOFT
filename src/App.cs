using System;
using System.IO;
using System.Security.Principal;
using System.Threading;
using System.Windows;

namespace Shixu
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            string key = @"Local\ShixuAgenda." + WindowsIdentity.GetCurrent().User.Value;
            bool first;
            using (var guard = new Mutex(true, key, out first))
            {
                if (!first) { MessageBox.Show("时序已在运行，请从任务栏打开。","时序"); return; }
                try
                {
                    var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                    var dir = Path.Combine(root, "ShixuPlanner");
                    var agenda = new Agenda(Path.Combine(dir, "agenda.xml"));
                    var policyStore = new XmlPolicyStore(Path.Combine(dir, "reminder-policy.xml"));
                    var displayStore = new XmlDisplayPreferenceStore(Path.Combine(dir, "display-preference.xml"));
                    var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
                    app.Run(new Planner(agenda, policyStore, displayStore));
                }
                catch (Exception ex) { MessageBox.Show("无法打开日程簿。\n" + ex.Message,"时序"); }
                finally { guard.ReleaseMutex(); }
            }
        }
    }
}
