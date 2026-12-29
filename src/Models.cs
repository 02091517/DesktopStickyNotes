using System;
using System.Collections.Generic;
using System.Runtime.Serialization;

namespace DesktopStickyNotes
{
    public enum NoteLayerMode
    {
        Normal = 0,
        Topmost = 1,
        DesktopPinned = 2
    }

    public enum ReminderRepeatMode
    {
        None = 0,
        Daily = 1,
        Weekly = 2,
        Monthly = 3
    }

    [DataContract]
    public class NoteColorPreset
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string HeaderHex { get; set; }
        public string BodyHex { get; set; }
        public string BorderHex { get; set; }
        public string TextHex { get; set; }

        public static List<NoteColorPreset> All = new List<NoteColorPreset>
        {
            new NoteColorPreset { Id = "yellow", Name = "暖阳黄", HeaderHex = "#FDE68A", BodyHex = "#FFFBEB", BorderHex = "#F3D37A", TextHex = "#141210" },
            new NoteColorPreset { Id = "red",    Name = "珊瑚红", HeaderHex = "#FECACA", BodyHex = "#FFF5F5", BorderHex = "#F5A8A8", TextHex = "#1F0D0D" },
            new NoteColorPreset { Id = "blue",   Name = "晴空蓝", HeaderHex = "#BFDBFE", BodyHex = "#F0F7FF", BorderHex = "#9EC5F8", TextHex = "#0F172A" },
            new NoteColorPreset { Id = "green",  Name = "薄荷绿", HeaderHex = "#BBF7D0", BodyHex = "#F0FDF4", BorderHex = "#8EE3AE", TextHex = "#0B1F14" },
            new NoteColorPreset { Id = "purple", Name = "薰衣草", HeaderHex = "#DDD6FE", BodyHex = "#F6F3FF", BorderHex = "#C2B5F8", TextHex = "#1A122B" },
            new NoteColorPreset { Id = "orange", Name = "蜜桃橙", HeaderHex = "#FED7AA", BodyHex = "#FFF7ED", BorderHex = "#F5BA7F", TextHex = "#1F140A" },
            new NoteColorPreset { Id = "pink",   Name = "樱花粉", HeaderHex = "#FBCFE8", BodyHex = "#FDF2F8", BorderHex = "#F2A8D1", TextHex = "#240E1A" },
            new NoteColorPreset { Id = "gray",   Name = "极简白", HeaderHex = "#E5E7EB", BodyHex = "#FFFFFF", BorderHex = "#D1D5DB", TextHex = "#111827" }
        };

        public static NoteColorPreset GetById(string id)
        {
            for (int i = 0; i < All.Count; i++)
            {
                if (string.Equals(All[i].Id, id, StringComparison.OrdinalIgnoreCase))
                    return All[i];
            }
            return All[0];
        }
    }

    public class BoardThemePreset
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string WindowBg { get; set; }
        public string HeaderBg { get; set; }
        public string CardBg { get; set; }
        public string CardHoverBg { get; set; }
        public string BorderHex { get; set; }
        public string PrimaryText { get; set; }
        public string SecondaryText { get; set; }
        public string AccentHex { get; set; }
        public string InputBg { get; set; }
        public bool IsDark { get; set; }

        public static List<BoardThemePreset> All = new List<BoardThemePreset>
        {
            new BoardThemePreset { Id = "light", Name = "雅致白", WindowBg = "#F7F8FA", HeaderBg = "#FFFFFF", CardBg = "#FFFFFF", CardHoverBg = "#EDF2FF", BorderHex = "#D1D5DB", PrimaryText = "#111827", SecondaryText = "#374151", AccentHex = "#D97706", InputBg = "#EEF0F4", IsDark = false },
            new BoardThemePreset { Id = "warm",  Name = "暖纸黄", WindowBg = "#FDF8EC", HeaderBg = "#FEF3C7", CardBg = "#FFFDF7", CardHoverBg = "#FEF6D8", BorderHex = "#E5CFA0", PrimaryText = "#181410", SecondaryText = "#44403C", AccentHex = "#B45309", InputBg = "#F5E7C6", IsDark = false },
            new BoardThemePreset { Id = "dark",  Name = "暗夜黑", WindowBg = "#181A22", HeaderBg = "#20232E", CardBg = "#252836", CardHoverBg = "#2E3345", BorderHex = "#3B4054", PrimaryText = "#FFFFFF", SecondaryText = "#D1D5DB", AccentHex = "#F59E0B", InputBg = "#2C3040", IsDark = true },
            new BoardThemePreset { Id = "blue",  Name = "晴空蓝", WindowBg = "#EFF6FF", HeaderBg = "#DBEAFE", CardBg = "#FFFFFF", CardHoverBg = "#E0EEFF", BorderHex = "#93C5FD", PrimaryText = "#0F172A", SecondaryText = "#334155", AccentHex = "#1D4ED8", InputBg = "#DBEAFE", IsDark = false },
            new BoardThemePreset { Id = "green", Name = "护眼绿", WindowBg = "#ECFDF5", HeaderBg = "#D1FAE5", CardBg = "#FFFFFF", CardHoverBg = "#DDF9EC", BorderHex = "#86EFAC", PrimaryText = "#0B1F14", SecondaryText = "#1F4232", AccentHex = "#047857", InputBg = "#D1FAE5", IsDark = false }
        };

        public static string[][] FontOptions = new string[][]
        {
            new string[] { "微软雅黑", "Microsoft YaHei UI" },
            new string[] { "黑体（厚重）", "SimHei" },
            new string[] { "华文中宋", "STZhongsong" },
            new string[] { "等线", "DengXian" },
            new string[] { "楷体", "KaiTi" },
            new string[] { "幼圆", "YouYuan" },
            new string[] { "宋体", "SimSun" },
            new string[] { "仿宋", "FangSong" },
            new string[] { "华文行楷", "STXingkai" },
            new string[] { "华文新魏", "STXinwei" },
            new string[] { "隶书", "LiSu" },
            new string[] { "Consolas", "Consolas" }
        };

        public static BoardThemePreset GetById(string id)
        {
            for (int i = 0; i < All.Count; i++)
            {
                if (string.Equals(All[i].Id, id, StringComparison.OrdinalIgnoreCase))
                    return All[i];
            }
            return All[0];
        }
    }

    [DataContract]
    public class TimelineEntry
    {
        [DataMember] public string TimestampIso { get; set; }
        [DataMember] public string Action { get; set; }
        [DataMember] public string Category { get; set; }
        [DataMember] public string Snippet { get; set; }
    }

    [DataContract]
    public class NoteSectionInfo
    {
        [DataMember] public string Id { get; set; }
        [DataMember] public string Title { get; set; }
        [DataMember] public int PageCount { get; set; }
        [DataMember] public int CurrentPageIndex { get; set; }
        [DataMember] public List<string> PageTitles { get; set; }
        [DataMember] public List<List<int>> PageTodoStates { get; set; }
        [DataMember] public List<List<string>> PageAttachments { get; set; }
        [DataMember] public List<List<string>> PageHeadings { get; set; }

        public NoteSectionInfo()
        {
            Id = "";
            Title = "笔记 1";
            PageCount = 1;
            CurrentPageIndex = 0;
            PageTitles = new List<string>();
            PageTodoStates = new List<List<int>>();
            PageAttachments = new List<List<string>>();
            PageHeadings = new List<List<string>>();
        }

        public int GetEffectivePageCount()
        {
            return PageCount < 1 ? 1 : PageCount;
        }

        public int GetEffectivePageIndex()
        {
            int cnt = GetEffectivePageCount();
            if (CurrentPageIndex < 0) return 0;
            if (CurrentPageIndex >= cnt) return cnt - 1;
            return CurrentPageIndex;
        }

        public string GetPageCustomTitle(int pageIndex)
        {
            if (PageTitles != null && pageIndex >= 0 && pageIndex < PageTitles.Count)
                return PageTitles[pageIndex] ?? "";
            return "";
        }

        public void SetPageCustomTitle(int pageIndex, string title)
        {
            if (pageIndex < 0) return;
            if (PageTitles == null) PageTitles = new List<string>();
            while (PageTitles.Count <= pageIndex) PageTitles.Add("");
            PageTitles[pageIndex] = (title ?? "").Trim();
        }

        public List<int> GetTodoStatesForPage(int pageIndex)
        {
            if (PageTodoStates != null && pageIndex >= 0 && pageIndex < PageTodoStates.Count)
                return PageTodoStates[pageIndex];
            return null;
        }

        public void SetTodoStatesForPage(int pageIndex, List<int> states)
        {
            if (pageIndex < 0) return;
            if (PageTodoStates == null) PageTodoStates = new List<List<int>>();
            while (PageTodoStates.Count <= pageIndex) PageTodoStates.Add(new List<int>());
            PageTodoStates[pageIndex] = states ?? new List<int>();
        }

        public List<string> GetAttachmentsForPage(int pageIndex)
        {
            if (PageAttachments != null && pageIndex >= 0 && pageIndex < PageAttachments.Count)
                return PageAttachments[pageIndex];
            return null;
        }

        public void SetAttachmentsForPage(int pageIndex, List<string> attachments)
        {
            if (pageIndex < 0) return;
            if (PageAttachments == null) PageAttachments = new List<List<string>>();
            while (PageAttachments.Count <= pageIndex) PageAttachments.Add(new List<string>());
            PageAttachments[pageIndex] = attachments ?? new List<string>();
        }

        public List<string> GetHeadingsForPage(int pageIndex)
        {
            if (PageHeadings != null && pageIndex >= 0 && pageIndex < PageHeadings.Count)
                return PageHeadings[pageIndex];
            return null;
        }

        public void SetHeadingsForPage(int pageIndex, List<string> headings)
        {
            if (pageIndex < 0) return;
            if (PageHeadings == null) PageHeadings = new List<List<string>>();
            while (PageHeadings.Count <= pageIndex) PageHeadings.Add(new List<string>());
            PageHeadings[pageIndex] = headings ?? new List<string>();
        }
    }

    [DataContract]
    public class NoteItem
    {
        [DataMember] public string Id { get; set; }
        [DataMember] public string Title { get; set; }
        [DataMember] public string Category { get; set; }
        [DataMember] public string ColorId { get; set; }
        [DataMember] public string PlainText { get; set; }

        [DataMember] public double Left { get; set; }
        [DataMember] public double Top { get; set; }
        [DataMember] public double Width { get; set; }
        [DataMember] public double Height { get; set; }

        [DataMember] public double Opacity { get; set; }
        [DataMember] public string FontFamily { get; set; }
        [DataMember] public double FontSize { get; set; }
        [DataMember] public double LineSpacing { get; set; }
        [DataMember] public int LetterSpacing { get; set; }

        [DataMember] public int LayerMode { get; set; }
        [DataMember] public bool IsLocked { get; set; }
        [DataMember] public bool IsHidden { get; set; }
        [DataMember] public bool IsDeleted { get; set; }
        [DataMember] public bool IsCompleted { get; set; }
        [DataMember] public bool IsTodo { get; set; }
        [DataMember] public bool IsInProgress { get; set; }
        [DataMember] public bool IsPinnedInList { get; set; }
        [DataMember] public bool IsPoppedOut { get; set; }
        [DataMember] public List<int> ParagraphTodoStates { get; set; }

        [DataMember] public string ReminderTimeIso { get; set; }
        [DataMember] public int ReminderRepeat { get; set; } // ReminderRepeatMode
        [DataMember] public string ReminderSoundId { get; set; }
        [DataMember] public string ReminderCustomSoundPath { get; set; }
        [DataMember] public bool ReminderTriggered { get; set; }

        [DataMember] public string CreatedAtIso { get; set; }
        [DataMember] public string UpdatedAtIso { get; set; }
        [DataMember] public string CompletedAtIso { get; set; }
        [DataMember] public string DeletedAtIso { get; set; }
        [DataMember] public string NextDayResetDate { get; set; }
        [DataMember] public string LinkedNoteId { get; set; }
        [DataMember] public bool IsLinkedDoc { get; set; }
        [DataMember] public int ManualSortOrder { get; set; }
        [DataMember] public int PageCount { get; set; }
        [DataMember] public int CurrentPageIndex { get; set; }
        [DataMember] public List<string> PageTitles { get; set; }
        [DataMember] public List<List<int>> PageTodoStates { get; set; }
        [DataMember] public List<NoteSectionInfo> Sections { get; set; }
        [DataMember] public int CurrentSectionIndex { get; set; }

        public NoteItem()
        {
            Id = Guid.NewGuid().ToString("N");
            Title = "";
            Category = "日常";
            ColorId = "yellow";
            PlainText = "";
            Left = 360;
            Top = 100;
            Width = 310;
            Height = 320;
            Opacity = 1.0;
            FontFamily = "Microsoft YaHei UI";
            FontSize = 14;
            LineSpacing = 1.5;
            LetterSpacing = 0;
            LayerMode = (int)NoteLayerMode.Normal;
            IsLocked = false;
            IsHidden = false;
            IsDeleted = false;
            IsCompleted = false;
            IsPinnedInList = false;
            IsPoppedOut = false;
            ReminderTimeIso = null;
            ReminderRepeat = (int)ReminderRepeatMode.None;
            ReminderSoundId = "chime";
            ReminderCustomSoundPath = null;
            ReminderTriggered = false;
            ManualSortOrder = 0;
            PageCount = 1;
            CurrentPageIndex = 0;
            string now = DateTime.Now.ToString("o");
            CreatedAtIso = now;
            UpdatedAtIso = now;
        }

        public int GetEffectivePageCount()
        {
            return PageCount < 1 ? 1 : PageCount;
        }

        public int GetEffectivePageIndex()
        {
            int cnt = GetEffectivePageCount();
            if (CurrentPageIndex < 0) return 0;
            if (CurrentPageIndex >= cnt) return cnt - 1;
            return CurrentPageIndex;
        }

        public string GetPageCustomTitle(int pageIndex)
        {
            if (PageTitles != null && pageIndex >= 0 && pageIndex < PageTitles.Count)
                return PageTitles[pageIndex] ?? "";
            return "";
        }

        public void SetPageCustomTitle(int pageIndex, string title)
        {
            if (pageIndex < 0) return;
            if (PageTitles == null) PageTitles = new List<string>();
            while (PageTitles.Count <= pageIndex) PageTitles.Add("");
            PageTitles[pageIndex] = (title ?? "").Trim();
        }

        public void EnsureSectionsInitialized()
        {
            if (Sections != null && Sections.Count > 0)
            {
                for (int i = 0; i < Sections.Count; i++)
                {
                    if (Sections[i].PageCount < 1) Sections[i].PageCount = 1;
                    if (Sections[i].Id == null) Sections[i].Id = "";
                }
                if (CurrentSectionIndex < 0) CurrentSectionIndex = 0;
                if (CurrentSectionIndex >= Sections.Count) CurrentSectionIndex = Sections.Count - 1;
                return;
            }

            NoteSectionInfo first = new NoteSectionInfo();
            first.Id = "";
            first.Title = IsLinkedDoc
                ? (string.IsNullOrWhiteSpace(Title) ? "笔记 1" : Title)
                : (string.IsNullOrWhiteSpace(Category) ? "日常" : Category);
            first.PageCount = GetEffectivePageCount();
            first.CurrentPageIndex = GetEffectivePageIndex();
            first.PageTitles = PageTitles != null ? new List<string>(PageTitles) : new List<string>();
            first.PageTodoStates = new List<List<int>>();
            first.SetTodoStatesForPage(0, ParagraphTodoStates != null ? new List<int>(ParagraphTodoStates) : new List<int>());
            if (PageTodoStates != null)
            {
                for (int i = 0; i < PageTodoStates.Count; i++)
                {
                    first.SetTodoStatesForPage(i + 1, PageTodoStates[i] != null ? new List<int>(PageTodoStates[i]) : new List<int>());
                }
            }
            Sections = new List<NoteSectionInfo> { first };
            CurrentSectionIndex = 0;
        }

        public int GetEffectiveSectionCount()
        {
            return (Sections != null && Sections.Count > 0) ? Sections.Count : 1;
        }

        public int GetTotalPageCountAcrossSections()
        {
            if (Sections != null && Sections.Count > 0)
            {
                int sum = 0;
                for (int i = 0; i < Sections.Count; i++)
                    sum += Sections[i].GetEffectivePageCount();
                return Math.Max(1, sum);
            }
            return GetEffectivePageCount();
        }

        public bool IsTodoItem()
        {
            if (IsTodo) return true;
            if (!string.IsNullOrEmpty(PlainText) && (PlainText.Contains("[ ]") || PlainText.Contains("[x]")))
                return true;
            if (ParagraphTodoStates != null)
            {
                for (int i = 0; i < ParagraphTodoStates.Count; i++)
                {
                    if (ParagraphTodoStates[i] == 0 || ParagraphTodoStates[i] == 1) return true;
                }
            }
            return false;
        }

        public NoteLayerMode GetLayerMode()
        {
            if (LayerMode == (int)NoteLayerMode.Topmost) return NoteLayerMode.Topmost;
            if (LayerMode == (int)NoteLayerMode.DesktopPinned) return NoteLayerMode.DesktopPinned;
            return NoteLayerMode.Normal;
        }

        public ReminderRepeatMode GetRepeatMode()
        {
            if (ReminderRepeat == (int)ReminderRepeatMode.Daily) return ReminderRepeatMode.Daily;
            if (ReminderRepeat == (int)ReminderRepeatMode.Weekly) return ReminderRepeatMode.Weekly;
            if (ReminderRepeat == (int)ReminderRepeatMode.Monthly) return ReminderRepeatMode.Monthly;
            return ReminderRepeatMode.None;
        }

        public string GetRepeatLabel()
        {
            ReminderRepeatMode r = GetRepeatMode();
            if (r == ReminderRepeatMode.Daily) return "每天";
            if (r == ReminderRepeatMode.Weekly) return "每周";
            if (r == ReminderRepeatMode.Monthly) return "每月";
            return "";
        }

        public DateTime? GetReminderTime()
        {
            if (string.IsNullOrEmpty(ReminderTimeIso)) return null;
            DateTime dt;
            if (DateTime.TryParse(ReminderTimeIso, out dt)) return dt;
            return null;
        }

        public string GetCountdownText()
        {
            DateTime? rt = GetReminderTime();
            if (!rt.HasValue) return "";
            TimeSpan diff = rt.Value - DateTime.Now;
            string rep = GetRepeatLabel();
            string repSuffix = string.IsNullOrEmpty(rep) ? "" : " · " + rep;

            if (diff.TotalSeconds <= 0)
            {
                TimeSpan over = DateTime.Now - rt.Value;
                if (over.TotalDays >= 1) return string.Format("已超时 {0}天{1}", (int)over.TotalDays, repSuffix);
                if (over.TotalHours >= 1) return string.Format("已超时 {0}小时{1}", (int)over.TotalHours, repSuffix);
                return string.Format("已超时 {0}分钟{1}", Math.Max(1, (int)over.TotalMinutes), repSuffix);
            }
            if (diff.TotalDays >= 1)
                return string.Format("剩 {0}天{1}小时{2}", (int)diff.TotalDays, diff.Hours, repSuffix);
            if (diff.TotalHours >= 1)
                return string.Format("剩 {0}小时{1}分{2}", (int)diff.TotalHours, diff.Minutes, repSuffix);
            return string.Format("剩 {0}分钟{1}", Math.Max(1, (int)Math.Ceiling(diff.TotalMinutes)), repSuffix);
        }

        public string GetDisplaySnippet()
        {
            string src = !string.IsNullOrWhiteSpace(Title) ? Title : PlainText;
            if (string.IsNullOrWhiteSpace(src)) return "(空白便签)";
            src = src.Replace("\r", " ").Replace("\n", " ").Trim();
            while (src.Contains("  ")) src = src.Replace("  ", " ");
            if (src.Length > 70) return src.Substring(0, 70) + "...";
            return src;
        }
    }

    [DataContract]
    public class AppDataStore
    {
        [DataMember] public List<NoteItem> Notes { get; set; }
        [DataMember] public List<string> Categories { get; set; }
        [DataMember] public List<string> NoteOnlyCategories { get; set; }
        [DataMember] public List<TimelineEntry> Timeline { get; set; }
        [DataMember] public bool AllHidden { get; set; }
        [DataMember] public string DefaultFontFamily { get; set; }
        [DataMember] public double DefaultFontSize { get; set; }

        // Main Board (Jingyeqian-style) settings
        [DataMember] public string BoardThemeId { get; set; }
        [DataMember] public double BoardLeft { get; set; }
        [DataMember] public double BoardTop { get; set; }
        [DataMember] public double BoardWidth { get; set; }
        [DataMember] public double BoardHeight { get; set; }
        [DataMember] public double BoardOpacity { get; set; }
        [DataMember] public double CalendarOpacity { get; set; }
        [DataMember] public int BoardLayerMode { get; set; }
        [DataMember] public bool BoardAutoDock { get; set; }
        [DataMember] public string BoardFontFamily { get; set; }
        [DataMember] public double BoardFontSize { get; set; }
        [DataMember] public bool BoardBoldText { get; set; }
        [DataMember] public string BoardTextColorHex { get; set; }

        public AppDataStore()
        {
            Notes = new List<NoteItem>();
            Categories = new List<string> { "日常", "工作", "生活", "购物", "紧急" };
            NoteOnlyCategories = new List<string>();
            Timeline = new List<TimelineEntry>();
            AllHidden = false;
            DefaultFontFamily = "Microsoft YaHei UI";
            DefaultFontSize = 14;

            BoardThemeId = "light";
            BoardLeft = -1;
            BoardTop = 70;
            BoardWidth = 365;
            BoardHeight = 580;
            BoardOpacity = 0.96;
            CalendarOpacity = 0.96;
            BoardLayerMode = (int)NoteLayerMode.Normal;
            BoardAutoDock = true;
            BoardFontFamily = "Microsoft YaHei UI";
            BoardFontSize = 14;
            BoardBoldText = false;
            BoardTextColorHex = "";
        }
    }

    [DataContract]
    public class BackupPackage
    {
        [DataMember] public string ExportedAtIso { get; set; }
        [DataMember] public AppDataStore Store { get; set; }
        [DataMember] public List<BackupNoteContent> Contents { get; set; }

        public BackupPackage()
        {
            Contents = new List<BackupNoteContent>();
        }
    }

    [DataContract]
    public class BackupNoteContent
    {
        [DataMember] public string NoteId { get; set; }
        [DataMember] public string SectionId { get; set; }
        [DataMember] public int PageIndex { get; set; }
        [DataMember] public string XamlPackageBase64 { get; set; }
    }
}
