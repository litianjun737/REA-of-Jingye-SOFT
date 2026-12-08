using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Serialization;

namespace Shixu
{
    public enum TeamCompletionMode
    {
        Single = 0,
        Any = 1,
        All = 2
    }

    public class MemberProgress
    {
        public string MemberId { get; set; }
        public bool Completed { get; set; }
        public DateTime CompletedAt { get; set; }

        public MemberProgress Copy()
        {
            return (MemberProgress)MemberwiseClone();
        }
    }

    public class TeamAssignment
    {
        public TeamCompletionMode Mode { get; set; }
        public List<MemberProgress> Members { get; set; }

        public TeamAssignment()
        {
            Members = new List<MemberProgress>();
        }

        [XmlIgnore]
        public bool IsActive
        {
            get { return Mode != TeamCompletionMode.Single && Members != null && Members.Count > 0; }
        }

        public TeamAssignment Copy()
        {
            return new TeamAssignment
            {
                Mode = Mode,
                Members = Members == null ? new List<MemberProgress>() : Members.Select(m => m.Copy()).ToList()
            };
        }

        public bool IsSatisfied()
        {
            if (!IsActive) return false;
            if (Mode == TeamCompletionMode.Any) return Members.Any(m => m.Completed);
            if (Mode == TeamCompletionMode.All) return Members.Count > 0 && Members.All(m => m.Completed);
            return false;
        }

        public int CompletedCount()
        {
            return Members == null ? 0 : Members.Count(m => m.Completed);
        }

        public void ResetProgress()
        {
            if (Members == null) return;
            foreach (var m in Members)
            {
                m.Completed = false;
                m.CompletedAt = DateTime.MinValue;
            }
        }

        public void MarkAllCompleted(DateTime completedAt)
        {
            if (Members == null) return;
            var ts = DateTime.SpecifyKind(completedAt, DateTimeKind.Unspecified);
            foreach (var m in Members)
            {
                if (!m.Completed)
                {
                    m.Completed = true;
                    m.CompletedAt = ts;
                }
            }
        }

        public string Describe()
        {
            if (!IsActive) return "";
            string label = Mode == TeamCompletionMode.Any ? "任一完成" : "全员完成";
            return String.Format("{0} ({1}/{2})", label, CompletedCount(), Members.Count);
        }

        public static TeamAssignment Normalize(TeamCompletionMode mode, IEnumerable<string> memberIds, TeamAssignment existing = null)
        {
            if (mode == TeamCompletionMode.Single) return null;
            if (memberIds == null)
                throw new ArgumentException("团队指派至少需要 1 名成员。");
            var existingMap = new Dictionary<string, MemberProgress>(StringComparer.Ordinal);
            if (existing != null && existing.Members != null)
            {
                foreach (var m in existing.Members)
                {
                    if (m != null && !String.IsNullOrWhiteSpace(m.MemberId))
                        existingMap[m.MemberId.Trim()] = m;
                }
            }
            var normalized = new List<MemberProgress>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var raw in memberIds)
            {
                if (String.IsNullOrWhiteSpace(raw)) continue;
                string id = raw.Trim();
                if (id.Length > 40)
                    throw new ArgumentException("成员名称不能超过 40 个字符。");
                if (!seen.Add(id)) continue;
                MemberProgress prior;
                if (existingMap.TryGetValue(id, out prior))
                    normalized.Add(prior.Copy());
                else
                    normalized.Add(new MemberProgress { MemberId = id, Completed = false, CompletedAt = DateTime.MinValue });
            }
            if (normalized.Count == 0)
                throw new ArgumentException("团队指派至少需要 1 名成员。");
            if (normalized.Count > 50)
                throw new ArgumentException("单条任务最多指派 50 名成员。");
            return new TeamAssignment { Mode = mode, Members = normalized };
        }

        public static string[] ParseMemberList(string input)
        {
            if (String.IsNullOrWhiteSpace(input)) return new string[0];
            return input.Split(new[] { ',', '，', '、', ';', '；', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(s => s.Trim())
                .Where(s => s.Length > 0)
                .Distinct(StringComparer.Ordinal)
                .ToArray();
        }
    }
}
