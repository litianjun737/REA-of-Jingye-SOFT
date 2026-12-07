using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Serialization;

namespace Shixu
{
    /// <summary>
    /// XML 存储：临时文件写完后原子替换，读取时校验记录完整性。
    /// 只负责落盘，不含任何日程规则。
    /// </summary>
    public sealed class XmlAgendaStore : IAgendaStore
    {
        readonly string path;
        readonly XmlSerializer serializer = new XmlSerializer(typeof(List<Entry>));

        public XmlAgendaStore(string path)
        {
            this.path = path;
        }

        public string Location
        {
            get { return path; }
        }

        public List<Entry> Load()
        {
            try
            {
                using (var stream = File.OpenRead(path))
                {
                    var items = (List<Entry>)serializer.Deserialize(stream);
                    if (items.Any(e => e == null || String.IsNullOrWhiteSpace(e.Id) || String.IsNullOrWhiteSpace(e.Title))
                        || items.GroupBy(e => e.Id).Any(g => g.Count() > 1))
                        throw new InvalidDataException("日程文件中存在无效记录。");
                    return items;
                }
            }
            catch (FileNotFoundException) { return new List<Entry>(); }
            catch (DirectoryNotFoundException) { return new List<Entry>(); }
        }

        public void Save(List<Entry> entries)
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path));
            var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    serializer.Serialize(stream, entries);
                    stream.Flush(true);
                }
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
    }
}
