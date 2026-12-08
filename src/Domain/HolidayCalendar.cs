using System;
using System.Collections.Generic;

namespace Shixu
{
    /// <summary>
    /// 共享只读历法与节假日服务：同时服务于日历视图渲染与节假日免打扰投递判定。
    /// 内置 2026–2027 年常见法定节假日静态表，不依赖外部网络。
    /// </summary>
    public static class HolidayCalendar
    {
        static readonly Dictionary<DateTime, string> BuiltInHolidays = new Dictionary<DateTime, string>
        {
            // 2026 年中国常见法定节假日核心日
            { new DateTime(2026, 1, 1), "元旦" },
            { new DateTime(2026, 2, 16), "除夕" },
            { new DateTime(2026, 2, 17), "春节" },
            { new DateTime(2026, 2, 18), "春节" },
            { new DateTime(2026, 2, 19), "春节" },
            { new DateTime(2026, 2, 20), "春节" },
            { new DateTime(2026, 2, 21), "春节" },
            { new DateTime(2026, 2, 22), "春节" },
            { new DateTime(2026, 4, 5), "清明节" },
            { new DateTime(2026, 5, 1), "劳动节" },
            { new DateTime(2026, 5, 2), "劳动节" },
            { new DateTime(2026, 5, 3), "劳动节" },
            { new DateTime(2026, 6, 19), "端午节" },
            { new DateTime(2026, 9, 25), "中秋节" },
            { new DateTime(2026, 10, 1), "国庆节" },
            { new DateTime(2026, 10, 2), "国庆节" },
            { new DateTime(2026, 10, 3), "国庆节" },
            { new DateTime(2026, 10, 4), "国庆节" },
            { new DateTime(2026, 10, 5), "国庆节" },
            { new DateTime(2026, 10, 6), "国庆节" },
            { new DateTime(2026, 10, 7), "国庆节" },

            // 2027 年中国常见法定节假日核心日
            { new DateTime(2027, 1, 1), "元旦" },
            { new DateTime(2027, 2, 5), "除夕" },
            { new DateTime(2027, 2, 6), "春节" },
            { new DateTime(2027, 2, 7), "春节" },
            { new DateTime(2027, 2, 8), "春节" },
            { new DateTime(2027, 2, 9), "春节" },
            { new DateTime(2027, 2, 10), "春节" },
            { new DateTime(2027, 2, 11), "春节" },
            { new DateTime(2027, 4, 5), "清明节" },
            { new DateTime(2027, 5, 1), "劳动节" },
            { new DateTime(2027, 6, 9), "端午节" },
            { new DateTime(2027, 9, 15), "中秋节" },
            { new DateTime(2027, 10, 1), "国庆节" },
            { new DateTime(2027, 10, 2), "国庆节" },
            { new DateTime(2027, 10, 3), "国庆节" },
            { new DateTime(2027, 10, 4), "国庆节" },
            { new DateTime(2027, 10, 5), "国庆节" },
            { new DateTime(2027, 10, 6), "国庆节" },
            { new DateTime(2027, 10, 7), "国庆节" }
        };

        public static bool IsHoliday(DateTime date, IEnumerable<DateTime> extraHolidays = null)
        {
            var d = date.Date;
            if (BuiltInHolidays.ContainsKey(d)) return true;
            if (extraHolidays != null)
            {
                foreach (var h in extraHolidays)
                {
                    if (h.Date == d) return true;
                }
            }
            return false;
        }

        public static string HolidayName(DateTime date)
        {
            string name;
            return BuiltInHolidays.TryGetValue(date.Date, out name) ? name : "";
        }
    }
}
