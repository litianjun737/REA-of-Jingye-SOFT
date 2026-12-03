using System;

namespace Shixu
{
    public enum RecurrenceFrequency
    {
        None = 0,
        Daily = 1,
        Weekdays = 2,
        Weekly = 3,
        Monthly = 4,
        Yearly = 5
    }

    public class RecurrenceRule
    {
        public RecurrenceFrequency Frequency { get; set; }
        public int Interval { get; set; }
        public int AnchorDay { get; set; }
        public string Calendar { get; set; }

        public RecurrenceRule()
        {
            Interval = 1;
            Calendar = "Gregorian";
        }

        public bool IsActive
        {
            get { return Frequency != RecurrenceFrequency.None; }
        }

        public int NormalizedInterval
        {
            get { return Interval < 1 ? 1 : Interval; }
        }

        public string NormalizedCalendar
        {
            get { return String.IsNullOrWhiteSpace(Calendar) ? "Gregorian" : Calendar.Trim(); }
        }

        public RecurrenceRule Copy()
        {
            return (RecurrenceRule)MemberwiseClone();
        }

        public bool SameAs(RecurrenceRule other)
        {
            if (other == null) return !IsActive;
            if (!IsActive && !other.IsActive) return true;
            return Frequency == other.Frequency
                && NormalizedInterval == other.NormalizedInterval
                && AnchorDay == other.AnchorDay
                && String.Equals(NormalizedCalendar, other.NormalizedCalendar, StringComparison.OrdinalIgnoreCase);
        }

        public static RecurrenceRule Normalize(RecurrenceRule rule, DateTime anchorAt)
        {
            if (rule == null || rule.Frequency == RecurrenceFrequency.None) return null;
            if (rule.Interval < 1 || rule.Interval > 366)
                throw new ArgumentException("重复间隔请输入 1 至 366 之间的整数。");
            var calendar = rule.NormalizedCalendar;
            if (!String.Equals(calendar, "Gregorian", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("当前版本仅支持公历周期（Gregorian）。");
            int anchorDay = rule.AnchorDay;
            if (rule.Frequency == RecurrenceFrequency.Monthly || rule.Frequency == RecurrenceFrequency.Yearly)
            {
                if (anchorDay < 1 || anchorDay > 31) anchorDay = anchorAt.Day;
            }
            else
            {
                anchorDay = 0;
            }
            return new RecurrenceRule
            {
                Frequency = rule.Frequency,
                Interval = rule.Interval,
                AnchorDay = anchorDay,
                Calendar = "Gregorian"
            };
        }

        public string Describe()
        {
            if (!IsActive) return "";
            int n = NormalizedInterval;
            switch (Frequency)
            {
                case RecurrenceFrequency.Daily: return n == 1 ? "每天" : "每" + n + "天";
                case RecurrenceFrequency.Weekdays: return n == 1 ? "工作日" : "每" + n + "个工作日";
                case RecurrenceFrequency.Weekly: return n == 1 ? "每周" : "每" + n + "周";
                case RecurrenceFrequency.Monthly: return n == 1 ? "每月" : "每" + n + "个月";
                case RecurrenceFrequency.Yearly: return n == 1 ? "每年" : "每" + n + "年";
                default: return "";
            }
        }
    }

    public static class RecurrenceCalculator
    {
        public static DateTime Next(DateTime current, RecurrenceRule rule)
        {
            if (rule == null || !rule.IsActive)
                throw new ArgumentException("无效的重复规则。");
            int n = rule.NormalizedInterval;
            DateTime next;
            switch (rule.Frequency)
            {
                case RecurrenceFrequency.Daily:
                    next = current.AddDays(n);
                    break;
                case RecurrenceFrequency.Weekdays:
                    next = AddWeekdays(current, n);
                    break;
                case RecurrenceFrequency.Weekly:
                    next = current.AddDays(7 * n);
                    break;
                case RecurrenceFrequency.Monthly:
                    next = AddMonthsAnchored(current, n, rule.AnchorDay > 0 ? rule.AnchorDay : current.Day);
                    break;
                case RecurrenceFrequency.Yearly:
                    next = AddMonthsAnchored(current, 12 * n, rule.AnchorDay > 0 ? rule.AnchorDay : current.Day);
                    break;
                default:
                    throw new ArgumentException("不支持的重复频率。");
            }
            return DateTime.SpecifyKind(next, DateTimeKind.Unspecified);
        }

        public static DateTime AdvanceAfterCompletion(DateTime scheduledAt, RecurrenceRule rule, DateTime? asOf)
        {
            DateTime next = Next(scheduledAt, rule);
            if (!asOf.HasValue) return next;
            DateTime boundary = DateTime.SpecifyKind(asOf.Value, DateTimeKind.Unspecified);
            while (next <= boundary)
            {
                DateTime candidate = Next(next, rule);
                if (candidate <= next) break;
                next = candidate;
            }
            return next;
        }

        static DateTime AddWeekdays(DateTime current, int count)
        {
            DateTime cursor = current;
            int remaining = count;
            while (remaining > 0)
            {
                cursor = cursor.AddDays(1);
                if (cursor.DayOfWeek != DayOfWeek.Saturday && cursor.DayOfWeek != DayOfWeek.Sunday)
                    remaining--;
            }
            return cursor;
        }

        static DateTime AddMonthsAnchored(DateTime current, int months, int anchorDay)
        {
            int totalMonths = (current.Year - 1) * 12 + (current.Month - 1) + months;
            int year = totalMonths / 12 + 1;
            int month = totalMonths % 12 + 1;
            int day = Math.Min(anchorDay, DateTime.DaysInMonth(year, month));
            return new DateTime(year, month, day, current.Hour, current.Minute, current.Second, current.Millisecond, DateTimeKind.Unspecified);
        }
    }
}
