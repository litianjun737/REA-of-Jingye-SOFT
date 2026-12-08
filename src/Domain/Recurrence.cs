using System;
using System.Globalization;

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

        public bool IsLunar
        {
            get { return String.Equals(NormalizedCalendar, "Lunar", StringComparison.OrdinalIgnoreCase); }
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
            bool isGregorian = String.Equals(calendar, "Gregorian", StringComparison.OrdinalIgnoreCase);
            bool isLunar = String.Equals(calendar, "Lunar", StringComparison.OrdinalIgnoreCase);
            if (!isGregorian && !isLunar)
                throw new ArgumentException("仅支持公历（Gregorian）或农历（Lunar）周期。");
            if (isLunar && rule.Frequency != RecurrenceFrequency.Monthly && rule.Frequency != RecurrenceFrequency.Yearly)
                throw new ArgumentException("农历重复仅支持按月或按年。");

            int anchorDay = rule.AnchorDay;
            if (rule.Frequency == RecurrenceFrequency.Monthly || rule.Frequency == RecurrenceFrequency.Yearly)
            {
                if (isLunar)
                {
                    if (anchorDay < 1 || anchorDay > 30)
                        anchorDay = RecurrenceCalculator.GetLunarDay(anchorAt);
                }
                else
                {
                    if (anchorDay < 1 || anchorDay > 31)
                        anchorDay = anchorAt.Day;
                }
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
                Calendar = isLunar ? "Lunar" : "Gregorian"
            };
        }

        public string Describe()
        {
            if (!IsActive) return "";
            int n = NormalizedInterval;
            string prefix = IsLunar ? "农历" : "";
            switch (Frequency)
            {
                case RecurrenceFrequency.Daily: return n == 1 ? "每天" : "每" + n + "天";
                case RecurrenceFrequency.Weekdays: return n == 1 ? "工作日" : "每" + n + "个工作日";
                case RecurrenceFrequency.Weekly: return n == 1 ? "每周" : "每" + n + "周";
                case RecurrenceFrequency.Monthly: return prefix + (n == 1 ? "每月" : "每" + n + "个月");
                case RecurrenceFrequency.Yearly: return prefix + (n == 1 ? "每年" : "每" + n + "年");
                default: return "";
            }
        }
    }

    public static class RecurrenceCalculator
    {
        static readonly ChineseLunisolarCalendar Lunar = new ChineseLunisolarCalendar();
        static readonly string[] LunarMonths = new[] { "", "正月", "二月", "三月", "四月", "五月", "六月", "七月", "八月", "九月", "十月", "冬月", "腊月" };
        static readonly string[] LunarDays = new[]
        {
            "", "初一", "初二", "初三", "初四", "初五", "初六", "初七", "初八", "初九", "初十",
            "十一", "十二", "十三", "十四", "十五", "十六", "十七", "十八", "十九", "二十",
            "廿一", "廿二", "廿三", "廿四", "廿五", "廿六", "廿七", "廿八", "廿九", "三十"
        };

        public static int GetLunarDay(DateTime gregorian)
        {
            ValidateLunarRange(gregorian);
            return Lunar.GetDayOfMonth(gregorian);
        }

        public static string FormatLunarDate(DateTime gregorian)
        {
            if (gregorian < Lunar.MinSupportedDateTime || gregorian > Lunar.MaxSupportedDateTime)
                return "";
            int year, logicalMonth, day;
            bool isLeap;
            ToLogicalLunar(gregorian, out year, out logicalMonth, out isLeap, out day);
            return (isLeap ? "闰" : "") + LunarMonths[logicalMonth] + LunarDays[day];
        }

        public static DateTime Next(DateTime current, RecurrenceRule rule)
        {
            if (rule == null || !rule.IsActive)
                throw new ArgumentException("无效的重复规则。");
            int n = rule.NormalizedInterval;
            DateTime next;
            if (rule.IsLunar)
            {
                switch (rule.Frequency)
                {
                    case RecurrenceFrequency.Monthly:
                        next = AddLunarMonthsAnchored(current, n, rule.AnchorDay);
                        break;
                    case RecurrenceFrequency.Yearly:
                        next = AddLunarMonthsAnchored(current, 12 * n, rule.AnchorDay);
                        break;
                    default:
                        throw new ArgumentException("农历重复仅支持按月或按年。");
                }
                return DateTime.SpecifyKind(next, DateTimeKind.Unspecified);
            }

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

        static void ValidateLunarRange(DateTime gregorian)
        {
            if (gregorian < Lunar.MinSupportedDateTime || gregorian > Lunar.MaxSupportedDateTime)
                throw new ArgumentOutOfRangeException("gregorian", "日期超出农历支持范围（1901–2100）。");
        }

        static void ToLogicalLunar(DateTime gregorian, out int lunarYear, out int logicalMonth, out bool isLeapMonth, out int lunarDay)
        {
            ValidateLunarRange(gregorian);
            lunarYear = Lunar.GetYear(gregorian);
            int rawMonth = Lunar.GetMonth(gregorian);
            lunarDay = Lunar.GetDayOfMonth(gregorian);
            int leap = Lunar.GetLeapMonth(lunarYear);
            if (leap > 0)
            {
                if (rawMonth == leap) { logicalMonth = rawMonth - 1; isLeapMonth = true; }
                else if (rawMonth > leap) { logicalMonth = rawMonth - 1; isLeapMonth = false; }
                else { logicalMonth = rawMonth; isLeapMonth = false; }
            }
            else
            {
                logicalMonth = rawMonth;
                isLeapMonth = false;
            }
        }

        static DateTime AddLunarMonthsAnchored(DateTime current, int months, int anchorDay)
        {
            int lunarYear, logicalMonth, lunarDay;
            bool isLeap;
            ToLogicalLunar(current, out lunarYear, out logicalMonth, out isLeap, out lunarDay);
            int effectiveAnchor = anchorDay > 0 ? anchorDay : lunarDay;
            int totalMonths = (lunarYear - 1) * 12 + (logicalMonth - 1) + months;
            int targetYear = totalMonths / 12 + 1;
            int targetLogicalMonth = totalMonths % 12 + 1;
            if (targetYear < 1901 || targetYear > 2100)
                throw new ArgumentOutOfRangeException("months", "目标日期超出农历支持范围（1901–2100）。");
            int leap = Lunar.GetLeapMonth(targetYear);
            int rawMonth = (leap > 0 && targetLogicalMonth >= leap) ? targetLogicalMonth + 1 : targetLogicalMonth;
            int maxDay = Lunar.GetDaysInMonth(targetYear, rawMonth);
            int targetDay = Math.Min(effectiveAnchor, maxDay);
            DateTime targetDate = Lunar.ToDateTime(targetYear, rawMonth, targetDay, 0, 0, 0, 0);
            return targetDate.Add(current.TimeOfDay);
        }
    }
}
