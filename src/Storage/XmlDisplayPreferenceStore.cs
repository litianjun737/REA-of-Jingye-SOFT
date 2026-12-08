using System;
using System.IO;
using System.Xml.Serialization;

namespace Shixu
{
    /// <summary>
    /// 显示与交互偏好独立 XML 存储：与业务日程簿及提醒策略分离，刷盘原子替换。
    /// </summary>
    public sealed class XmlDisplayPreferenceStore : IDisplayPreferenceStore
    {
        readonly string path;
        readonly XmlSerializer serializer = new XmlSerializer(typeof(DisplayPreference));

        public XmlDisplayPreferenceStore(string path)
        {
            if (String.IsNullOrWhiteSpace(path))
                throw new ArgumentException("显示偏好文件路径不能为空。");
            this.path = path;
        }

        public DisplayPreference Load()
        {
            try
            {
                using (var stream = File.OpenRead(path))
                {
                    var loaded = (DisplayPreference)serializer.Deserialize(stream);
                    return (loaded ?? DisplayPreference.CreateDefault()).Normalize();
                }
            }
            catch (FileNotFoundException) { return DisplayPreference.CreateDefault(); }
            catch (DirectoryNotFoundException) { return DisplayPreference.CreateDefault(); }
            catch (InvalidOperationException) { return DisplayPreference.CreateDefault(); }
        }

        public void Save(DisplayPreference preference)
        {
            if (preference == null) throw new ArgumentNullException("preference");
            var normalized = preference.Normalize();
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
