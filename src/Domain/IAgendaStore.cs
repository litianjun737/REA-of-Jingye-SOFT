using System.Collections.Generic;
using System.Linq;

namespace Shixu
{
    /// <summary>日程的存取边界。领域只依赖这个接口，不关心落盘形式。</summary>
    public interface IAgendaStore
    {
        List<Entry> Load();
        void Save(List<Entry> entries);
    }

    /// <summary>内存存储：验证规则时使用，让领域测试不依赖文件系统。</summary>
    public sealed class MemoryAgendaStore : IAgendaStore
    {
        List<Entry> held = new List<Entry>();

        public List<Entry> Load()
        {
            return held.Select(e => e.Copy()).ToList();
        }

        public void Save(List<Entry> entries)
        {
            held = entries.Select(e => e.Copy()).ToList();
        }
    }
}
