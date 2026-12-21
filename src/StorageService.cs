using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Windows;
using System.Windows.Documents;

namespace DesktopStickyNotes
{
    public class StorageService
    {
        public string DataDir { get; private set; }
        public string ContentDir { get; private set; }
        public string StoreFilePath { get; private set; }

        public StorageService()
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            DataDir = Path.Combine(baseDir, "data");
            ContentDir = Path.Combine(DataDir, "content");
            StoreFilePath = Path.Combine(DataDir, "notes.json");
            EnsureDirectories();
        }

        private void EnsureDirectories()
        {
            if (!Directory.Exists(DataDir)) Directory.CreateDirectory(DataDir);
            if (!Directory.Exists(ContentDir)) Directory.CreateDirectory(ContentDir);
        }

        public AppDataStore LoadStore()
        {
            EnsureDirectories();
            if (!File.Exists(StoreFilePath))
            {
                return new AppDataStore();
            }

            try
            {
                byte[] bytes = File.ReadAllBytes(StoreFilePath);
                using (MemoryStream ms = new MemoryStream(bytes))
                {
                    DataContractJsonSerializer ser = new DataContractJsonSerializer(typeof(AppDataStore));
                    AppDataStore store = (AppDataStore)ser.ReadObject(ms);
                    if (store == null) store = new AppDataStore();
                    if (store.Notes == null) store.Notes = new List<NoteItem>();
                    if (store.Timeline == null) store.Timeline = new List<TimelineEntry>();
                    if (store.Categories == null || store.Categories.Count == 0)
                    {
                        store.Categories = new List<string> { "日常", "工作", "生活", "购物", "紧急" };
                    }
                    if (string.IsNullOrEmpty(store.DefaultFontFamily)) store.DefaultFontFamily = "Microsoft YaHei UI";
                    if (store.DefaultFontSize <= 0) store.DefaultFontSize = 14;
                    if (string.IsNullOrEmpty(store.BoardThemeId)) store.BoardThemeId = "light";
                    if (store.BoardWidth < 300) store.BoardWidth = 365;
                    if (store.BoardHeight < 380) store.BoardHeight = 580;
                    if (store.BoardOpacity < 0.20 || store.BoardOpacity > 1.0) store.BoardOpacity = 0.96;
                    if (store.CalendarOpacity < 0.20 || store.CalendarOpacity > 1.0) store.CalendarOpacity = 0.96;
                    if (string.IsNullOrEmpty(store.BoardFontFamily)) store.BoardFontFamily = "Microsoft YaHei UI";
                    if (store.BoardFontSize < 11 || store.BoardFontSize > 24) store.BoardFontSize = 14;
                    store.BoardAutoDock = true; // Always enable edge-capsule docking when dragged to screen edge
                    return store;
                }
            }
            catch
            {
                // Backup corrupted file and start fresh
                try
                {
                    string bak = StoreFilePath + ".corrupt." + DateTime.Now.ToString("yyyyMMddHHmmss");
                    File.Copy(StoreFilePath, bak, true);
                }
                catch { }
                return new AppDataStore();
            }
        }

        private static void SafeAtomicReplace(string tempPath, string targetPath)
        {
            for (int attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    if (File.Exists(targetPath))
                    {
                        File.Replace(tempPath, targetPath, null);
                    }
                    else
                    {
                        File.Move(tempPath, targetPath);
                    }
                    return;
                }
                catch (IOException)
                {
                    if (attempt == 2)
                    {
                        try { File.Copy(tempPath, targetPath, true); File.Delete(tempPath); } catch { }
                        return;
                    }
                    System.Threading.Thread.Sleep(25);
                }
            }
        }

        public void SaveStore(AppDataStore store)
        {
            EnsureDirectories();
            string tempPath = StoreFilePath + ".tmp";
            using (MemoryStream ms = new MemoryStream())
            {
                DataContractJsonSerializer ser = new DataContractJsonSerializer(typeof(AppDataStore));
                ser.WriteObject(ms, store);
                File.WriteAllBytes(tempPath, ms.ToArray());
            }
            SafeAtomicReplace(tempPath, StoreFilePath);
        }

        public string GetContentPath(string noteId)
        {
            return Path.Combine(ContentDir, noteId + ".xamlpkg");
        }

        public void SaveFlowDocument(string noteId, FlowDocument doc)
        {
            EnsureDirectories();
            string path = GetContentPath(noteId);
            string tempPath = path + ".tmp";
            TextRange range = new TextRange(doc.ContentStart, doc.ContentEnd);
            byte[] data;
            using (MemoryStream ms = new MemoryStream())
            {
                range.Save(ms, DataFormats.XamlPackage);
                data = ms.ToArray();
            }
            File.WriteAllBytes(tempPath, data);
            SafeAtomicReplace(tempPath, path);
        }

        public bool LoadFlowDocument(string noteId, FlowDocument doc)
        {
            string path = GetContentPath(noteId);
            if (!File.Exists(path)) return false;
            try
            {
                TextRange range = new TextRange(doc.ContentStart, doc.ContentEnd);
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read))
                {
                    range.Load(fs, DataFormats.XamlPackage);
                }
                return true;
            }
            catch
            {
                return false;
            }
        }

        public void DeleteNoteContent(string noteId)
        {
            string path = GetContentPath(noteId);
            try
            {
                if (File.Exists(path)) File.Delete(path);
            }
            catch { }
        }

        public void ExportPlainText(AppDataStore store, string targetFilePath)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("========================================");
            sb.AppendLine("桌面便签导出 - " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("========================================");
            sb.AppendLine();

            int count = 0;
            for (int i = 0; i < store.Notes.Count; i++)
            {
                NoteItem n = store.Notes[i];
                if (n.IsDeleted) continue;
                count++;
                sb.AppendLine(string.Format("【{0}】 [{1}] {2}", count, n.Category, string.IsNullOrWhiteSpace(n.Title) ? "无标题" : n.Title));
                if (!string.IsNullOrEmpty(n.ReminderTimeIso))
                {
                    DateTime? rt = n.GetReminderTime();
                    if (rt.HasValue) sb.AppendLine("提醒时间: " + rt.Value.ToString("yyyy-MM-dd HH:mm"));
                }
                sb.AppendLine("更新时间: " + n.UpdatedAtIso);
                sb.AppendLine("----------------------------------------");
                sb.AppendLine(n.PlainText ?? "");
                sb.AppendLine();
                sb.AppendLine();
            }

            File.WriteAllText(targetFilePath, sb.ToString(), new UTF8Encoding(true));
        }

        public void ExportBackup(AppDataStore store, string targetFilePath)
        {
            BackupPackage pkg = new BackupPackage();
            pkg.ExportedAtIso = DateTime.Now.ToString("o");
            pkg.Store = store;

            for (int i = 0; i < store.Notes.Count; i++)
            {
                NoteItem n = store.Notes[i];
                string path = GetContentPath(n.Id);
                if (File.Exists(path))
                {
                    byte[] bytes = File.ReadAllBytes(path);
                    pkg.Contents.Add(new BackupNoteContent
                    {
                        NoteId = n.Id,
                        XamlPackageBase64 = Convert.ToBase64String(bytes)
                    });
                }
            }

            using (MemoryStream ms = new MemoryStream())
            {
                DataContractJsonSerializer ser = new DataContractJsonSerializer(typeof(BackupPackage));
                ser.WriteObject(ms, pkg);
                File.WriteAllBytes(targetFilePath, ms.ToArray());
            }
        }

        public AppDataStore ImportBackup(string backupFilePath)
        {
            byte[] bytes = File.ReadAllBytes(backupFilePath);
            using (MemoryStream ms = new MemoryStream(bytes))
            {
                DataContractJsonSerializer ser = new DataContractJsonSerializer(typeof(BackupPackage));
                BackupPackage pkg = (BackupPackage)ser.ReadObject(ms);
                if (pkg == null || pkg.Store == null)
                {
                    throw new InvalidOperationException("备份文件格式无效。");
                }

                EnsureDirectories();
                if (pkg.Contents != null)
                {
                    for (int i = 0; i < pkg.Contents.Count; i++)
                    {
                        BackupNoteContent c = pkg.Contents[i];
                        if (!string.IsNullOrEmpty(c.NoteId) && !string.IsNullOrEmpty(c.XamlPackageBase64))
                        {
                            byte[] raw = Convert.FromBase64String(c.XamlPackageBase64);
                            File.WriteAllBytes(GetContentPath(c.NoteId), raw);
                        }
                    }
                }

                SaveStore(pkg.Store);
                return pkg.Store;
            }
        }
    }
}
