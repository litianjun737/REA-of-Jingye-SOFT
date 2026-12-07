using System;

namespace Shixu
{
    /// <summary>重复规则：取值、推算与文案集中在此，避免字符串常量散落在各层。</summary>
    public static class Recurrence
    {
        public const string Daily = "Daily";
        public const string Weekly = "Weekly";
        public const string Monthly = "Monthly";

        public static bool IsRepeat(string rule)
        {
            return rule == Daily || rule == Weekly || rule == Monthly;
        }

        /// <summary>从系列首期按份数推算第 index 期，避免短月夹取后逐月漂移。</summary>
        public static DateTime SlotAt(DateTime first, string rule, int index)
        {
            try
            {
                if (rule == Daily) return first.AddDays(index);
                if (rule == Weekly) return first.AddDays(7 * index);
                if (rule == Monthly) return first.AddMonths(index);
            }
            catch (ArgumentOutOfRangeException) { }
            return DateTime.MinValue;
        }

        public static string Label(string rule)
        {
            if (rule == Daily) return "每天";
            if (rule == Weekly) return "每周";
            if (rule == Monthly) return "每月";
            return "";
        }
    }
}
