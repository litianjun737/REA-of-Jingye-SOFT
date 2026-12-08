using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Shixu
{
    /// <summary>
    /// 提醒投递策略域（与核心业务条目与纯展示偏好严格解耦）：
    /// 控制启动离线补发、普通提醒自动关闭、重要事项循环追提醒、节假日免打扰与延时预设。
    /// </summary>
    public sealed class ReminderPolicy
    {
        public bool StartupCatchup { get; set; }
        public bool AutoCloseNormal { get; set; }
        public int NormalAutoCloseSeconds { get; set; }
        public int ImportantRepeatMinutes { get; set; }
        public bool HolidayDoNotDisturb { get; set; }
        public List<int> SnoozePresetsMinutes { get; set; }

        public ReminderPolicy()
        {
            StartupCatchup = true;
            AutoCloseNormal = true;
            NormalAutoCloseSeconds = 60;
            ImportantRepeatMinutes = 15;
            HolidayDoNotDisturb = false;
            // 留空以免 XmlSerializer 反序列化 List 时向默认值末尾追加；空列表由 CreateDefault/Normalize 补齐默认预设。
            SnoozePresetsMinutes = new List<int>();
        }

        public static ReminderPolicy CreateDefault()
        {
            return new ReminderPolicy
            {
                SnoozePresetsMinutes = new List<int> { 5, 15, 60 }
            };
        }

        public ReminderPolicy Copy()
        {
            return new ReminderPolicy
            {
                StartupCatchup = StartupCatchup,
                AutoCloseNormal = AutoCloseNormal,
                NormalAutoCloseSeconds = NormalAutoCloseSeconds,
                ImportantRepeatMinutes = ImportantRepeatMinutes,
                HolidayDoNotDisturb = HolidayDoNotDisturb,
                SnoozePresetsMinutes = SnoozePresetsMinutes == null
                    ? new List<int> { 5, 15, 60 }
                    : new List<int>(SnoozePresetsMinutes)
            };
        }

        public ReminderPolicy Normalize()
        {
            var copy = Copy();
            if (copy.NormalAutoCloseSeconds < 5) copy.NormalAutoCloseSeconds = 5;
            if (copy.NormalAutoCloseSeconds > 3600) copy.NormalAutoCloseSeconds = 3600;
            if (copy.ImportantRepeatMinutes < 0) copy.ImportantRepeatMinutes = 0;
            if (copy.ImportantRepeatMinutes > 1440) copy.ImportantRepeatMinutes = 1440;

            var clean = new List<int>();
            if (copy.SnoozePresetsMinutes != null)
            {
                foreach (int m in copy.SnoozePresetsMinutes)
                {
                    if (m >= 1 && m <= 1440 && !clean.Contains(m))
                    {
                        clean.Add(m);
                        if (clean.Count == 5) break;
                    }
                }
            }
            if (clean.Count == 0) clean.AddRange(new[] { 5, 15, 60 });
            copy.SnoozePresetsMinutes = clean;
            return copy;
        }

        public static List<int> ParseSnoozePresets(string raw)
        {
            var list = new List<int>();
            if (String.IsNullOrWhiteSpace(raw)) return list;
            var tokens = raw.Split(new[] { ',', '，', '、', ';', '；', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var token in tokens)
            {
                int minutes;
                if (!Int32.TryParse(token.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out minutes)
                    || minutes < 1 || minutes > 1440)
                {
                    throw new ArgumentException("延时预设请输入 1 至 1440 分钟之间的整数，用逗号分隔。");
                }
                if (!list.Contains(minutes)) list.Add(minutes);
            }
            if (list.Count == 0)
                throw new ArgumentException("请至少保留一个延时预设分钟数（例如 5, 15, 60）。");
            if (list.Count > 5)
                throw new ArgumentException("延时预设最多支持 5 项。");
            return list;
        }

        public static string FormatMinutesLabel(int minutes)
        {
            if (minutes >= 60 && minutes % 60 == 0)
                return (minutes / 60) + "小时";
            return minutes + "分";
        }
    }

    public interface IReminderPolicyStore
    {
        ReminderPolicy Load();
        void Save(ReminderPolicy policy);
    }

    public sealed class InMemoryReminderPolicyStore : IReminderPolicyStore
    {
        ReminderPolicy current;

        public InMemoryReminderPolicyStore(ReminderPolicy initial = null)
        {
            current = (initial ?? ReminderPolicy.CreateDefault()).Normalize();
        }

        public ReminderPolicy Load()
        {
            return current.Copy();
        }

        public void Save(ReminderPolicy policy)
        {
            if (policy == null) throw new ArgumentNullException("policy");
            current = policy.Normalize();
        }
    }
}
