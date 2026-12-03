using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Shixu
{
    public sealed class TodoCandidate
    {
        public string Title;
        public bool Action;
    }

    public static class TodoExtractor
    {
        public static IEnumerable<TodoCandidate> Extract(string text)
        {
            if (String.IsNullOrEmpty(text)) yield break;
            foreach (var line in Regex.Split(text, @"\r\n|\n|\r"))
            {
                var value = Regex.Replace(line.Trim(), @"^(?:[-*]\s+|•\s*|\d+[.)]\s+|\d+、\s*)", "");
                if (Regex.IsMatch(value, @"^(?:\[[xX✓]\]|☑|✅)")) continue;
                const string marker = @"^(?:\[ \]|☐|□|(?:待办(?:事项)?|行动项|TODO)\s*[:：])\s*";
                bool marked = Regex.IsMatch(value, marker, RegexOptions.IgnoreCase);
                value = Regex.Replace(value, marker, "", RegexOptions.IgnoreCase).Trim();
                bool action = marked || Regex.IsMatch(value, @"^(?:请|需(?:要)?|联系|整理|核对|安排|跟进|提交|确认|发送|更新|预约|准备|复核|完成)|负责.+");
                if (value.Length > 0) yield return new TodoCandidate { Title = value, Action = action };
            }
        }
    }
}
