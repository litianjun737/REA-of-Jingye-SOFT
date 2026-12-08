using System;
using System.Xml.Serialization;

namespace Shixu
{
    /// <summary>
    /// 日程条目实体：支持一次性待办、未排期条目、公历/农历周期模板与团队指派。
    /// 保留与 v1 ArrayOfEntry XML 兼容的基础字段名。
    /// </summary>
    public class Entry
    {
        public const string DefaultCategory = "默认";

        public string Id { get; set; }
        public string Title { get; set; }
        public string Category { get; set; }
        public DateTime At { get; set; }
        public DateTime BaseAt { get; set; }
        public bool Reminder { get; set; }
        public bool Important { get; set; }
        public string ColorTag { get; set; }
        public bool Completed { get; set; }
        public bool Notified { get; set; }
        public DateTime LastRemindedAt { get; set; }
        public bool Unscheduled { get; set; }
        public RecurrenceRule Recurrence { get; set; }
        public TeamAssignment Assignment { get; set; }

        [XmlIgnore]
        public bool IsRecurring
        {
            get { return !Unscheduled && Recurrence != null && Recurrence.IsActive; }
        }

        [XmlIgnore]
        public bool HasOccurrenceOverride
        {
            get { return IsRecurring && BaseAt != DateTime.MinValue; }
        }

        [XmlIgnore]
        public bool IsTeamAssigned
        {
            get { return Assignment != null && Assignment.IsActive; }
        }

        [XmlIgnore]
        public string EffectiveCategory
        {
            get { return String.IsNullOrWhiteSpace(Category) ? DefaultCategory : Category.Trim(); }
        }

        /// <summary>到期判断只看本条自身字段，不依赖日程簿。</summary>
        public bool IsDue(DateTime now)
        {
            return !Unscheduled && !Completed && Reminder && !Notified && At <= now;
        }

        /// <summary>重要事项追提醒判断：首次提醒后未完成时，按策略间隔再次触发。</summary>
        public bool IsFollowUpDue(DateTime now, int repeatMinutes)
        {
            if (repeatMinutes <= 0 || Unscheduled || Completed || !Reminder || !Important || !Notified || At > now)
                return false;
            DateTime anchor = LastRemindedAt == DateTime.MinValue ? At : LastRemindedAt;
            return anchor.AddMinutes(repeatMinutes) <= now;
        }

        public Entry Copy()
        {
            var copy = (Entry)MemberwiseClone();
            if (copy.Recurrence != null) copy.Recurrence = copy.Recurrence.Copy();
            if (copy.Assignment != null) copy.Assignment = copy.Assignment.Copy();
            return copy;
        }
    }
}
