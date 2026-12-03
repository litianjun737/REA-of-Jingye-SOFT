using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Serialization;

namespace Shixu
{
    public interface IAgendaStore
    {
        AgendaBook Load();
        void Save(AgendaBook book);
    }

    public sealed class XmlAgendaStore : IAgendaStore
    {
        readonly string path;
        readonly XmlSerializer legacySerializer = new XmlSerializer(typeof(List<Entry>));
        readonly XmlSerializer bookSerializer = new XmlSerializer(typeof(AgendaBook));

        public XmlAgendaStore(string path)
        {
            if (String.IsNullOrWhiteSpace(path))
                throw new ArgumentException("日程文件路径不能为空。");
            this.path = path;
        }

        public string FilePath { get { return path; } }

        public AgendaBook Load()
        {
            try
            {
                using (var stream = File.OpenRead(path))
                using (var reader = XmlReader.Create(stream))
                {
                    reader.MoveToContent();
                    if (reader.LocalName == "ArrayOfEntry")
                    {
                        var legacy = (List<Entry>)legacySerializer.Deserialize(reader);
                        return new AgendaBook
                        {
                            Version = 1,
                            Entries = legacy ?? new List<Entry>(),
                            Completions = new List<CompletionRecord>()
                        };
                    }
                    if (reader.LocalName == "AgendaBook")
                    {
                        var book = (AgendaBook)bookSerializer.Deserialize(reader);
                        if (book == null) throw new InvalidDataException("日程文件内容为空。");
                        if (book.Entries == null) book.Entries = new List<Entry>();
                        if (book.Completions == null) book.Completions = new List<CompletionRecord>();
                        return book;
                    }
                    throw new InvalidDataException("无法识别的日程文件格式。");
                }
            }
            catch (FileNotFoundException) { return null; }
            catch (DirectoryNotFoundException) { return null; }
        }

        public void Save(AgendaBook book)
        {
            var dir = Path.GetDirectoryName(path);
            if (!String.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    bookSerializer.Serialize(stream, book);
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
                Completions = source.Completions == null ? new List<CompletionRecord>() : source.Completions.Select(c => c.Copy()).ToList()
            };
        }
    }
}
