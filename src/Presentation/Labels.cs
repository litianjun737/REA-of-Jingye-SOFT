namespace Shixu
{
    /// <summary>列表与浮窗共用的文案规则，集中一处避免两处各写一套。</summary>
    public static class Labels
    {
        public static string WithRule(string rule, string text)
        {
            string label = Recurrence.Label(rule);
            return label.Length == 0 ? text : label + " · " + text;
        }

        public static string Status(Entry e)
        {
            string state = e.Skipped ? "已跳过"
                : e.Completed ? "已完成"
                : !e.Reminder ? "无提醒"
                : e.Notified ? "已提醒"
                : "到点提醒";
            return WithRule(e.Repeat, state);
        }

        public static string Stamp(Entry e, string format)
        {
            return WithRule(e.Repeat, e.Unscheduled ? "未排期" : e.At.ToString(format));
        }
    }
}
