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
        public string AttachmentsDir { get; private set; }
        public string StoreFilePath { get; private set; }

        public StorageService()
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            DataDir = Path.Combine(baseDir, "data");
            ContentDir = Path.Combine(DataDir, "content");
            AttachmentsDir = Path.Combine(DataDir, "attachments");
            StoreFilePath = Path.Combine(DataDir, "notes.json");
            EnsureDirectories();
        }

        private void EnsureDirectories()
        {
            if (!Directory.Exists(DataDir)) Directory.CreateDirectory(DataDir);
            if (!Directory.Exists(ContentDir)) Directory.CreateDirectory(ContentDir);
            if (!Directory.Exists(AttachmentsDir)) Directory.CreateDirectory(AttachmentsDir);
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
            return GetContentPath(noteId, 0);
        }

        public string GetContentPath(string noteId, int pageIndex)
        {
            if (pageIndex <= 0) return Path.Combine(ContentDir, noteId + ".xamlpkg");
            return Path.Combine(ContentDir, noteId + "_p" + pageIndex + ".xamlpkg");
        }

        public string GetContentPath(string noteId, string sectionId, int pageIndex)
        {
            if (string.IsNullOrEmpty(sectionId)) return GetContentPath(noteId, pageIndex);
            return Path.Combine(ContentDir, noteId + "__sec_" + sectionId + "_p" + Math.Max(0, pageIndex) + ".xamlpkg");
        }

        public void SaveFlowDocument(string noteId, FlowDocument doc)
        {
            SaveFlowDocument(noteId, "", 0, doc);
        }

        public void SaveFlowDocument(string noteId, int pageIndex, FlowDocument doc)
        {
            SaveFlowDocument(noteId, "", pageIndex, doc);
        }

        public void SaveFlowDocument(string noteId, string sectionId, int pageIndex, FlowDocument doc)
        {
            EnsureDirectories();
            string path = GetContentPath(noteId, sectionId, pageIndex);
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
            return LoadFlowDocument(noteId, "", 0, doc);
        }

        public bool LoadFlowDocument(string noteId, int pageIndex, FlowDocument doc)
        {
            return LoadFlowDocument(noteId, "", pageIndex, doc);
        }

        public bool LoadFlowDocument(string noteId, string sectionId, int pageIndex, FlowDocument doc)
        {
            string path = GetContentPath(noteId, sectionId, pageIndex);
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

        public void SaveRawXamlPackage(string noteId, int pageIndex, byte[] data)
        {
            SaveRawXamlPackage(noteId, "", pageIndex, data);
        }

        public void SaveRawXamlPackage(string noteId, string sectionId, int pageIndex, byte[] data)
        {
            EnsureDirectories();
            string path = GetContentPath(noteId, sectionId, pageIndex);
            if (data == null || data.Length == 0)
            {
                try { if (File.Exists(path)) File.Delete(path); } catch { }
                return;
            }
            string tempPath = path + ".tmp";
            File.WriteAllBytes(tempPath, data);
            SafeAtomicReplace(tempPath, path);
        }

        public void TrimExtraPageFiles(string noteId, int validPageCount)
        {
            TrimExtraPageFiles(noteId, "", validPageCount);
        }

        public void TrimExtraPageFiles(string noteId, string sectionId, int validPageCount)
        {
            try
            {
                if (!Directory.Exists(ContentDir)) return;
                if (string.IsNullOrEmpty(sectionId))
                {
                    int minKeep = Math.Max(1, validPageCount);
                    string prefix = noteId + "_p";
                    string[] extra = Directory.GetFiles(ContentDir, noteId + "_p*.xamlpkg");
                    for (int i = 0; i < extra.Length; i++)
                    {
                        string name = Path.GetFileNameWithoutExtension(extra[i]);
                        if (name != null && name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                        {
                            string numPart = name.Substring(prefix.Length);
                            int idx;
                            if (int.TryParse(numPart, out idx) && idx >= minKeep)
                            {
                                try { File.Delete(extra[i]); } catch { }
                            }
                        }
                    }
                }
                else
                {
                    int minKeep = Math.Max(0, validPageCount);
                    string prefix = noteId + "__sec_" + sectionId + "_p";
                    string[] extra = Directory.GetFiles(ContentDir, prefix + "*.xamlpkg");
                    for (int i = 0; i < extra.Length; i++)
                    {
                        string name = Path.GetFileNameWithoutExtension(extra[i]);
                        if (name != null && name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                        {
                            string numPart = name.Substring(prefix.Length);
                            int idx;
                            if (int.TryParse(numPart, out idx) && idx >= minKeep)
                            {
                                try { File.Delete(extra[i]); } catch { }
                            }
                        }
                    }
                }
            }
            catch { }
        }

        public void DeleteSectionContent(string noteId, string sectionId)
        {
            try
            {
                if (string.IsNullOrEmpty(sectionId))
                {
                    string p0 = GetContentPath(noteId, 0);
                    if (File.Exists(p0)) File.Delete(p0);
                    TrimExtraPageFiles(noteId, "", 1);
                }
                else
                {
                    TrimExtraPageFiles(noteId, sectionId, 0);
                }
            }
            catch { }
        }

        public void DeletePageContentAndShift(string noteId, int pageIndex, int totalPages)
        {
            try
            {
                string delPath = GetContentPath(noteId, pageIndex);
                if (File.Exists(delPath)) File.Delete(delPath);

                for (int i = pageIndex + 1; i < totalPages; i++)
                {
                    string src = GetContentPath(noteId, i);
                    string dst = GetContentPath(noteId, i - 1);
                    if (File.Exists(dst)) File.Delete(dst);
                    if (File.Exists(src)) File.Move(src, dst);
                }
            }
            catch { }
        }

        public string SaveAttachmentFile(string noteId, string sourceFilePath, out string originalName, out long fileSize)
        {
            EnsureDirectories();
            FileInfo fi = new FileInfo(sourceFilePath);
            originalName = fi.Name;
            fileSize = fi.Length;

            string noteAttDir = Path.Combine(AttachmentsDir, noteId);
            if (!Directory.Exists(noteAttDir)) Directory.CreateDirectory(noteAttDir);

            string safeName = originalName.Replace("|", "_");
            string storedName = Guid.NewGuid().ToString("N").Substring(0, 8) + "_" + safeName;
            string destPath = Path.Combine(noteAttDir, storedName);
            File.Copy(sourceFilePath, destPath, true);
            return Path.Combine("attachments", Path.Combine(noteId, storedName));
        }

        public string ResolveAttachmentPath(string relPath)
        {
            if (string.IsNullOrEmpty(relPath)) return "";
            if (Path.IsPathRooted(relPath)) return relPath;
            return Path.Combine(DataDir, relPath);
        }

        public void DeleteAttachmentFile(string relPath)
        {
            try
            {
                string full = ResolveAttachmentPath(relPath);
                if (!string.IsNullOrEmpty(full) && File.Exists(full))
                    File.Delete(full);
            }
            catch { }
        }

        public void DeleteNoteContent(string noteId)
        {
            string path = GetContentPath(noteId, 0);
            try
            {
                if (File.Exists(path)) File.Delete(path);
                if (Directory.Exists(ContentDir))
                {
                    string[] extra = Directory.GetFiles(ContentDir, noteId + "_p*.xamlpkg");
                    for (int i = 0; i < extra.Length; i++)
                    {
                        try { File.Delete(extra[i]); } catch { }
                    }
                    string[] secFiles = Directory.GetFiles(ContentDir, noteId + "__sec_*.xamlpkg");
                    for (int i = 0; i < secFiles.Length; i++)
                    {
                        try { File.Delete(secFiles[i]); } catch { }
                    }
                }
                string noteAttDir = Path.Combine(AttachmentsDir, noteId);
                if (Directory.Exists(noteAttDir))
                {
                    try { Directory.Delete(noteAttDir, true); } catch { }
                }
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
                if (n.Sections != null && n.Sections.Count > 0)
                {
                    for (int s = 0; s < n.Sections.Count; s++)
                    {
                        NoteSectionInfo sec = n.Sections[s];
                        int pc = sec.GetEffectivePageCount();
                        for (int p = 0; p < pc; p++)
                        {
                            string path = GetContentPath(n.Id, sec.Id, p);
                            if (File.Exists(path))
                            {
                                byte[] bytes = File.ReadAllBytes(path);
                                pkg.Contents.Add(new BackupNoteContent
                                {
                                    NoteId = n.Id,
                                    SectionId = sec.Id ?? "",
                                    PageIndex = p,
                                    XamlPackageBase64 = Convert.ToBase64String(bytes)
                                });
                            }
                        }
                    }
                }
                else
                {
                    int pc = n.GetEffectivePageCount();
                    for (int p = 0; p < pc; p++)
                    {
                        string path = GetContentPath(n.Id, p);
                        if (File.Exists(path))
                        {
                            byte[] bytes = File.ReadAllBytes(path);
                            pkg.Contents.Add(new BackupNoteContent
                            {
                                NoteId = n.Id,
                                SectionId = "",
                                PageIndex = p,
                                XamlPackageBase64 = Convert.ToBase64String(bytes)
                            });
                        }
                    }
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
                            File.WriteAllBytes(GetContentPath(c.NoteId, c.SectionId, c.PageIndex), raw);
                        }
                    }
                }

                SaveStore(pkg.Store);
                return pkg.Store;
            }
        }
    }
}
