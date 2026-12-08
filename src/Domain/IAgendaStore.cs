using System.Collections.Generic;
using System.Linq;

namespace Shixu
{
    /// <summary>日程存取边界：领域层只依赖此接口，不接触文件系统。</summary>
    public interface IAgendaStore
    {
        AgendaBook Load();
        void Save(AgendaBook book);
    }

    /// <summary>内存存储：用于规则验证与跨平台单元测试。</summary>
    public sealed class InMemoryAgendaStore : IAgendaStore
    {
        AgendaBook snapshot;

        public AgendaBook Load()
        {
            return snapshot == null ? null : Clone(snapshot);
        }

        public void Save(AgendaBook book)
        {
            snapshot = book == null ? null : Clone(book);
        }

        static AgendaBook Clone(AgendaBook source)
        {
            return new AgendaBook
            {
                Version = source.Version,
                Entries = source.Entries == null ? new List<Entry>() : source.Entries.Select(e => e.Copy()).ToList(),
                Completions = source.Completions == null ? new List<CompletionRecord>() : source.Completions.Select(c => c.Copy()).ToList(),
                Timeline = source.Timeline == null ? new List<TimelineEvent>() : source.Timeline.Select(t => t.Copy()).ToList()
            };
        }
    }
}
