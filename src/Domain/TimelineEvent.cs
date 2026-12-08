using System;

namespace Shixu
{
    public enum TimelineOperation
    {
        Create = 0,
        Complete = 1,
        Edit = 2,
        Delete = 3,
        Skip = 4,
        Snooze = 5
    }

    /// <summary>
    /// 本地审计时间轴事件快照：与支撑周期撤回的 CompletionRecord 严格分离，
    /// 清理审计日志或关闭修改审计开关绝不影响周期完成回滚能力。
    /// </summary>
    public class TimelineEvent
    {
        public string Id { get; set; }
        public string EntryId { get; set; }
        public TimelineOperation Operation { get; set; }
        public string Title { get; set; }
        public string Category { get; set; }
        public DateTime OccurredAt { get; set; }
        public string Detail { get; set; }

        public TimelineEvent Copy()
        {
            return (TimelineEvent)MemberwiseClone();
        }

        public static string OperationLabel(TimelineOperation op)
        {
            switch (op)
            {
                case TimelineOperation.Create: return "新增";
                case TimelineOperation.Complete: return "完成";
                case TimelineOperation.Edit: return "修改";
                case TimelineOperation.Delete: return "删除";
                case TimelineOperation.Skip: return "跳过";
                case TimelineOperation.Snooze: return "延时";
                default: return "记录";
            }
        }
    }
}
