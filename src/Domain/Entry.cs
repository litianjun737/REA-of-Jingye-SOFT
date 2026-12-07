using System;

namespace Shixu
{
    /// <summary>
    /// 一条日程记录：一次性条目，或系列中的某一期。
    /// 字段即 XML 结构，改名会破坏旧文件兼容；缺省值必须保持"一次性条目"语义。
    /// </summary>
    public class Entry
    {
        public string Id { get; set; }
        public string Title { get; set; }
        public DateTime At { get; set; }
        public bool Reminder { get; set; }
        public bool Completed { get; set; }
        public bool Notified { get; set; }
        public bool Unscheduled { get; set; }
        public bool Skipped { get; set; }
        public string SeriesId { get; set; }
        public string Repeat { get; set; }
        public DateTime Slot { get; set; }

        public bool IsSeries
        {
            get { return !String.IsNullOrEmpty(SeriesId); }
        }

        /// <summary>到期判断只看本条自身字段，不依赖日程簿。</summary>
        public bool IsDue(DateTime now)
        {
            return !Unscheduled && !Completed && !Skipped && Reminder && !Notified && At <= now;
        }

        public Entry Copy()
        {
            return (Entry)MemberwiseClone();
        }

        /// <summary>按模板复制出某一期：保留系列、规则与时刻，重置完成与投递状态。</summary>
        public static Entry NextOf(Entry template, DateTime slot)
        {
            return new Entry
            {
                Id = Guid.NewGuid().ToString("N"),
                Title = template.Title,
                SeriesId = template.SeriesId,
                Repeat = template.Repeat,
                Slot = slot.Date,
                At = DateTime.SpecifyKind(slot.Date + template.At.TimeOfDay, DateTimeKind.Unspecified),
                Reminder = template.Reminder
            };
        }
    }
}
