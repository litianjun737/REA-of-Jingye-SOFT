using System;
using System.IO;
using System.Text;
using System.Windows;
using Microsoft.Win32;

namespace Shixu
{
    /// <summary>
    /// 日程簿备份导入导出控制器：封装 Markdown / JSON / XML 导出及幂等 XML 导入合并。
    /// 隔离文件对话框与文件写入逻辑，保持 Planner 主类轻量聚焦。
    /// </summary>
    public static class BackupController
    {
        public static void ExportDialog(Window owner, Agenda agenda, Action<string> onNotice)
        {
            var dlg = new SaveFileDialog
            {
                Title = "导出时序日程簿",
                FileName = "shixu-backup-" + DateTime.Now.ToString("yyyyMMdd"),
                Filter = "Markdown 清单 (*.md)|*.md|JSON 数据 (*.json)|*.json|XML 完整备份 (*.xml)|*.xml"
            };
            if (dlg.ShowDialog(owner) != true) return;
            try
            {
                ExportToFile(agenda, dlg.FileName);
                onNotice("已导出至 " + dlg.FileName);
            }
            catch (Exception ex) { onNotice("导出失败：" + ex.Message); }
        }

        public static void ExportToFile(Agenda agenda, string filePath)
        {
            var snapshot = agenda.ExportSnapshot();
            string ext = (Path.GetExtension(filePath) ?? "").ToLowerInvariant();
            if (ext == ".xml")
                new XmlAgendaStore(filePath).Save(snapshot);
            else if (ext == ".json")
                File.WriteAllText(filePath, AgendaTransfer.ExportJson(snapshot), new UTF8Encoding(false));
            else
                File.WriteAllText(filePath, AgendaTransfer.ExportMarkdown(snapshot), new UTF8Encoding(false));
        }

        public static bool ImportDialog(Window owner, Agenda agenda, Action<string> onNotice)
        {
            var dlg = new OpenFileDialog
            {
                Title = "导入并合并时序 XML 备份",
                Filter = "时序 XML 备份 (*.xml)|*.xml|所有文件 (*.*)|*.*"
            };
            if (dlg.ShowDialog(owner) != true) return false;
            try
            {
                int added = ImportFromXmlFile(agenda, dlg.FileName);
                onNotice(added > 0
                    ? "已从备份合并导入 " + added + " 条新记录（已有条目保持不变）"
                    : "备份中的记录已全部存在，未新增重复条目");
                return added > 0;
            }
            catch (Exception ex)
            {
                onNotice("导入失败：" + ex.Message);
                return false;
            }
        }

        public static int ImportFromXmlFile(Agenda agenda, string filePath)
        {
            var incoming = new XmlAgendaStore(filePath).Load();
            if (incoming == null) throw new FileNotFoundException("未找到指定的备份文件。", filePath);
            return agenda.MergeFrom(incoming);
        }
    }
}
