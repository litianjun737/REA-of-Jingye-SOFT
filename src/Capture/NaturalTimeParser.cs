using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Shixu
{
    /// <summary>
    /// 本地中文自然语言时间解析器（纯函数，无 UI 与存储依赖）。
    /// 支持相对时长、相对日期、星期、公历月日与常见中文时刻表达，并剥离已识别短语得到干净标题。
    /// </summary>
    public static class NaturalTimeParser
    {
        public sealed class ParsedTodo
        {
            public string RawText;
            public string Title;
            public bool HasTime;
            public DateTime At;
            public string MatchedPhrase;
            public bool SuggestedImportant;
        }

        static readonly CultureInfo Zh = CultureInfo.GetCultureInfo("zh-CN");

        static readonly Regex RelativeDurationRegex = new Regex(
            @"(?:(?<half>半)\s*(?:个)?\s*小时后|(?<num>\d{1,3}|[一二两三四五六七八九十]{1,3})\s*(?:(?<halfhour>个半小时)|(?<hour>(?:个)?小时)|(?<min>分钟|分))后)",
            RegexOptions.Compiled);

        static readonly Regex ExplicitYmdRegex = new Regex(
            @"(?<y>20\d{2})[-/.年](?<m>\d{1,2})[-/.月](?<d>\d{1,2})[日号]?",
            RegexOptions.Compiled);

        static readonly Regex ExplicitMdRegex = new Regex(
            @"(?<m>\d{1,2})月(?<d>\d{1,2})[日号]?",
            RegexOptions.Compiled);

        static readonly Regex RelativeDayRegex = new Regex(
            @"(?<day>大后天|后天|明天|明早|明晚|今天|今早|今晚)",
            RegexOptions.Compiled);

        static readonly Regex WeekdayRegex = new Regex(
            @"(?<prefix>下下周|下周|下星期|本周|这周|这星期|周|星期)(?<wd>[一二三四五六日天])",
            RegexOptions.Compiled);

        static readonly Regex TimeOfDayRegex = new Regex(
            @"(?<period>凌晨|早上|早晨|早|上午|中午|下午|傍晚|晚上|晚)?\s*(?:(?<hh>\d{1,2})[:：](?<mm>\d{2})|(?<hcn>\d{1,2}|[一二两三四五六七八九十]{1,3})\s*(?:点|时)(?:(?<half>半)|(?<mcn>\d{1,2}|[一二三四五六七八九十]{1,3})\s*分?)?)",
            RegexOptions.Compiled);

        static readonly Regex PeriodOnlyRegex = new Regex(
            @"(?<period>早上|早晨|上午|中午|下午|傍晚|晚上)",
            RegexOptions.Compiled);

        public static ParsedTodo Parse(string input, DateTime now)
        {
            var raw = (input ?? "").Trim();
            var result = new ParsedTodo
            {
                RawText = raw,
                Title = raw,
                HasTime = false,
                At = DateTime.MinValue,
                MatchedPhrase = "",
                SuggestedImportant = false
            };
            if (raw.Length == 0) return result;

            string working = raw;
            if (working.StartsWith("!") || working.StartsWith("！"))
            {
                result.SuggestedImportant = true;
                working = working.Substring(1).Trim();
            }
            else if (working.StartsWith("[重要]") || working.StartsWith("【重要】"))
            {
                result.SuggestedImportant = true;
                working = working.Substring(4).Trim();
            }
            else if (working.StartsWith("重要：") || working.StartsWith("重要:"))
            {
                result.SuggestedImportant = true;
                working = working.Substring(3).Trim();
            }

            // 1. 优先匹配相对时长：半小时后 / 30分钟后 / 2小时后 / 1个半小时后
            var durMatch = RelativeDurationRegex.Match(working);
            if (durMatch.Success)
            {
                int minutes = 0;
                if (durMatch.Groups["half"].Success)
                {
                    minutes = 30;
                }
                else
                {
                    int n = ParseChineseOrArabicInt(durMatch.Groups["num"].Value);
                    if (n > 0)
                    {
                        if (durMatch.Groups["halfhour"].Success) minutes = n * 60 + 30;
                        else if (durMatch.Groups["hour"].Success) minutes = n * 60;
                        else if (durMatch.Groups["min"].Success) minutes = n;
                    }
                }
                if (minutes > 0 && minutes <= 7 * 24 * 60)
                {
                    var target = TruncateToMinute(now).AddMinutes(minutes);
                    result.HasTime = true;
                    result.At = DateTime.SpecifyKind(target, DateTimeKind.Unspecified);
                    result.MatchedPhrase = durMatch.Value;
                    result.Title = CleanTitle(RemoveSpan(working, durMatch.Index, durMatch.Length), working);
                    return result;
                }
            }

            // 2. 匹配日期部分
            bool hasDate = false;
            DateTime date = now.Date;
            int defaultHour = 9;
            int defaultMinute = 0;
            bool impliedPeriod = false;
            string remaining = working;
            string matchedDate = "";

            var ymdMatch = ExplicitYmdRegex.Match(remaining);
            if (ymdMatch.Success && TryBuildDate(
                Int32.Parse(ymdMatch.Groups["y"].Value, CultureInfo.InvariantCulture),
                Int32.Parse(ymdMatch.Groups["m"].Value, CultureInfo.InvariantCulture),
                Int32.Parse(ymdMatch.Groups["d"].Value, CultureInfo.InvariantCulture),
                out date))
            {
                hasDate = true;
                matchedDate = ymdMatch.Value;
                remaining = RemoveSpan(remaining, ymdMatch.Index, ymdMatch.Length);
            }
            else
            {
                var mdMatch = ExplicitMdRegex.Match(remaining);
                if (mdMatch.Success)
                {
                    int month = Int32.Parse(mdMatch.Groups["m"].Value, CultureInfo.InvariantCulture);
                    int day = Int32.Parse(mdMatch.Groups["d"].Value, CultureInfo.InvariantCulture);
                    int year = now.Year;
                    if (TryBuildDate(year, month, day, out date))
                    {
                        if (date < now.Date)
                        {
                            DateTime nextYear;
                            if (TryBuildDate(year + 1, month, day, out nextYear)) date = nextYear;
                        }
                        hasDate = true;
                        matchedDate = mdMatch.Value;
                        remaining = RemoveSpan(remaining, mdMatch.Index, mdMatch.Length);
                    }
                }
            }

            if (!hasDate)
            {
                var relDay = RelativeDayRegex.Match(remaining);
                if (relDay.Success)
                {
                    hasDate = true;
                    matchedDate = relDay.Value;
                    switch (relDay.Groups["day"].Value)
                    {
                        case "今天": date = now.Date; break;
                        case "今早": date = now.Date; defaultHour = 8; impliedPeriod = true; break;
                        case "今晚": date = now.Date; defaultHour = 20; impliedPeriod = true; break;
                        case "明天": date = now.Date.AddDays(1); break;
                        case "明早": date = now.Date.AddDays(1); defaultHour = 8; impliedPeriod = true; break;
                        case "明晚": date = now.Date.AddDays(1); defaultHour = 20; impliedPeriod = true; break;
                        case "后天": date = now.Date.AddDays(2); break;
                        case "大后天": date = now.Date.AddDays(3); break;
                    }
                    remaining = RemoveSpan(remaining, relDay.Index, relDay.Length);
                }
            }

            if (!hasDate)
            {
                var wdMatch = WeekdayRegex.Match(remaining);
                if (wdMatch.Success)
                {
                    int targetDow = ParseChineseWeekday(wdMatch.Groups["wd"].Value);
                    if (targetDow >= 0)
                    {
                        hasDate = true;
                        matchedDate = wdMatch.Value;
                        date = ResolveWeekdayDate(now.Date, wdMatch.Groups["prefix"].Value, targetDow);
                        remaining = RemoveSpan(remaining, wdMatch.Index, wdMatch.Length);
                    }
                }
            }

            // 3. 匹配具体时刻（HH:mm / X点半 / 下午3点）
            bool hasClock = false;
            int hour = defaultHour;
            int minute = defaultMinute;
            string matchedTime = "";

            var clockMatch = TimeOfDayRegex.Match(remaining);
            if (clockMatch.Success)
            {
                int parsedH = -1;
                int parsedM = 0;
                if (clockMatch.Groups["hh"].Success)
                {
                    parsedH = Int32.Parse(clockMatch.Groups["hh"].Value, CultureInfo.InvariantCulture);
                    parsedM = Int32.Parse(clockMatch.Groups["mm"].Value, CultureInfo.InvariantCulture);
                }
                else if (clockMatch.Groups["hcn"].Success)
                {
                    parsedH = ParseChineseOrArabicInt(clockMatch.Groups["hcn"].Value);
                    if (clockMatch.Groups["half"].Success) parsedM = 30;
                    else if (clockMatch.Groups["mcn"].Success) parsedM = ParseChineseOrArabicInt(clockMatch.Groups["mcn"].Value);
                }

                string period = clockMatch.Groups["period"].Value;
                if (parsedH >= 0 && parsedH <= 23 && parsedM >= 0 && parsedM <= 59)
                {
                    parsedH = AdjustHourByPeriod(parsedH, period);
                    if (parsedH >= 0 && parsedH <= 23)
                    {
                        hasClock = true;
                        hour = parsedH;
                        minute = parsedM;
                        matchedTime = clockMatch.Value.Trim();
                        remaining = RemoveSpan(remaining, clockMatch.Index, clockMatch.Length);
                    }
                }
            }
            else if (hasDate && !impliedPeriod)
            {
                var periodMatch = PeriodOnlyRegex.Match(remaining);
                if (periodMatch.Success)
                {
                    hasClock = true;
                    hour = DefaultHourForPeriod(periodMatch.Groups["period"].Value);
                    minute = 0;
                    matchedTime = periodMatch.Value;
                    remaining = RemoveSpan(remaining, periodMatch.Index, periodMatch.Length);
                }
            }

            if (!hasDate && !hasClock)
            {
                result.Title = working;
                return result;
            }

            DateTime candidate;
            if (hasClock)
            {
                candidate = date.AddHours(hour).AddMinutes(minute);
                // 若只说了时刻（如“下午3点”）且今天该时刻已过，自动顺延到明天
                if (!hasDate && candidate <= now)
                {
                    candidate = candidate.AddDays(1);
                }
            }
            else
            {
                candidate = date.AddHours(defaultHour).AddMinutes(defaultMinute);
                if (date == now.Date && !impliedPeriod && candidate <= now)
                {
                    var nextSlot = TruncateToMinute(now).AddHours(1);
                    candidate = nextSlot.Date == now.Date
                        ? new DateTime(now.Year, now.Month, now.Day, nextSlot.Hour, 0, 0)
                        : now.Date.AddHours(23).AddMinutes(30);
                }
            }

            result.HasTime = true;
            result.At = DateTime.SpecifyKind(candidate, DateTimeKind.Unspecified);
            result.MatchedPhrase = (matchedDate + " " + matchedTime).Trim();
            result.Title = CleanTitle(remaining, working);
            return result;
        }

        public static string FormatCapsule(DateTime at, DateTime now)
        {
            string dayPrefix;
            int diff = (at.Date - now.Date).Days;
            if (diff == 0) dayPrefix = "今天";
            else if (diff == 1) dayPrefix = "明天";
            else if (diff == 2) dayPrefix = "后天";
            else dayPrefix = at.ToString("M月d日", Zh);
            return dayPrefix + " " + at.ToString("HH:mm", CultureInfo.InvariantCulture) + " " + at.ToString("ddd", Zh);
        }

        static DateTime TruncateToMinute(DateTime dt)
        {
            return new DateTime(dt.Year, dt.Month, dt.Day, dt.Hour, dt.Minute, 0, DateTimeKind.Unspecified);
        }

        static bool TryBuildDate(int year, int month, int day, out DateTime value)
        {
            value = DateTime.MinValue;
            if (year < 2000 || year > 2100 || month < 1 || month > 12) return false;
            int maxDay = DateTime.DaysInMonth(year, month);
            if (day < 1 || day > maxDay) return false;
            value = new DateTime(year, month, day);
            return true;
        }

        static DateTime ResolveWeekdayDate(DateTime today, string prefix, int targetMonBased)
        {
            int currentMonBased = ((int)today.DayOfWeek + 6) % 7; // Mon=0..Sun=6
            DateTime monday = today.AddDays(-currentMonBased);
            if (prefix == "下下周") return monday.AddDays(14 + targetMonBased);
            if (prefix == "下周" || prefix == "下星期") return monday.AddDays(7 + targetMonBased);
            if (prefix == "本周" || prefix == "这周" || prefix == "这星期") return monday.AddDays(targetMonBased);
            int delta = (targetMonBased - currentMonBased + 7) % 7;
            if (delta == 0) delta = 7;
            return today.AddDays(delta);
        }

        static int ParseChineseWeekday(string wd)
        {
            switch (wd)
            {
                case "一": return 0;
                case "二": return 1;
                case "三": return 2;
                case "四": return 3;
                case "五": return 4;
                case "六": return 5;
                case "日":
                case "天": return 6;
                default: return -1;
            }
        }

        static int AdjustHourByPeriod(int h, string period)
        {
            if (String.IsNullOrEmpty(period)) return h;
            if ((period == "下午" || period == "傍晚" || period == "晚上" || period == "晚") && h >= 1 && h <= 11)
                return h + 12;
            if (period == "中午" && h >= 1 && h <= 4)
                return h + 12;
            if (period == "凌晨" && h == 12)
                return 0;
            return h;
        }

        static int DefaultHourForPeriod(string period)
        {
            switch (period)
            {
                case "早上":
                case "早晨": return 8;
                case "上午": return 9;
                case "中午": return 12;
                case "下午": return 14;
                case "傍晚": return 18;
                case "晚上": return 20;
                default: return 9;
            }
        }

        static int ParseChineseOrArabicInt(string token)
        {
            if (String.IsNullOrWhiteSpace(token)) return -1;
            int numeric;
            if (Int32.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out numeric))
                return numeric;
            switch (token)
            {
                case "零": return 0;
                case "一": return 1;
                case "二":
                case "两": return 2;
                case "三": return 3;
                case "四": return 4;
                case "五": return 5;
                case "六": return 6;
                case "七": return 7;
                case "八": return 8;
                case "九": return 9;
                case "十": return 10;
            }
            if (token.StartsWith("十") && token.Length == 2)
            {
                int unit = ParseChineseOrArabicInt(token.Substring(1));
                return unit >= 0 ? 10 + unit : -1;
            }
            if (token.EndsWith("十") && token.Length == 2)
            {
                int tens = ParseChineseOrArabicInt(token.Substring(0, 1));
                return tens >= 0 ? tens * 10 : -1;
            }
            if (token.Length == 3 && token[1] == '十')
            {
                int tens = ParseChineseOrArabicInt(token.Substring(0, 1));
                int unit = ParseChineseOrArabicInt(token.Substring(2, 1));
                return tens >= 0 && unit >= 0 ? tens * 10 + unit : -1;
            }
            return -1;
        }

        static string RemoveSpan(string text, int index, int length)
        {
            return (text.Substring(0, index) + " " + text.Substring(index + length)).Trim();
        }

        static string CleanTitle(string cleaned, string fallback)
        {
            var s = Regex.Replace(cleaned ?? "", @"\s+", " ").Trim();
            s = Regex.Replace(s, @"^[,，、:：\-—]+\s*", "").Trim();
            s = Regex.Replace(s, @"\s*[,，、:：\-—]+$", "").Trim();
            return s.Length > 0 ? s : fallback;
        }
    }
}
