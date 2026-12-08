using System;
using System.IO;
using System.Xml.Serialization;

namespace Shixu
{
    /// <summary>
    /// 提醒策略独立 XML 存储：与业务日程簿分离，采用刷盘原子替换。
    /// </summary>
    public sealed class XmlPolicyStore : IReminderPolicyStore
    {
        readonly string path;
        readonly XmlSerializer serializer = new XmlSerializer(typeof(ReminderPolicy));

        public XmlPolicyStore(string path)
        {
            if (String.IsNullOrWhiteSpace(path))
                throw new ArgumentException("提醒策略文件路径不能为空。");
            this.path = path;
        }

        public ReminderPolicy Load()
        {
            try
            {
                using (var stream = File.OpenRead(path))
                {
                    var loaded = (ReminderPolicy)serializer.Deserialize(stream);
                    return (loaded ?? ReminderPolicy.CreateDefault()).Normalize();
                }
            }
            catch (FileNotFoundException) { return ReminderPolicy.CreateDefault(); }
            catch (DirectoryNotFoundException) { return ReminderPolicy.CreateDefault(); }
            catch (InvalidOperationException) { return ReminderPolicy.CreateDefault(); }
        }

        public void Save(ReminderPolicy policy)
        {
            if (policy == null) throw new ArgumentNullException("policy");
            var normalized = policy.Normalize();
            var dir = Path.GetDirectoryName(path);
            if (!String.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    serializer.Serialize(stream, normalized);
                    stream.Flush(true);
                }
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
        }
    }
}
