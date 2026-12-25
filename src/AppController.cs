using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using WinForms = System.Windows.Forms;

namespace DesktopStickyNotes
{
    public class AppController : IDisposable
    {
        private const int HOTKEY_NEW = 9001;
        private const int HOTKEY_TOGGLE_ALL = 9002;
        private const int HOTKEY_SEARCH = 9003;

        private readonly StorageService _storage;
        private AppDataStore _store;
        private readonly Dictionary<string, NoteWindow> _openWindows = new Dictionary<string, NoteWindow>();
        private readonly Stack<string> _deletedUndoStack = new Stack<string>();

        private MainBoardWindow _mainBoard;
        private EdgeCapsuleQueueWindow _capsuleQueue;
        private CalendarWindow _calendarWindow;
        private WinForms.NotifyIcon _trayIcon;
        private WinForms.ToolStripMenuItem _autoStartMenuItem;
        private WinForms.ToolStripMenuItem _undoMenuItem;

        private HwndSource _hotkeyHost;
        private DispatcherTimer _reminderTimer;
        private int _tickCounter;
        private bool _disposed;

        public AppController()
        {
            _storage = new StorageService();
            _store = _storage.LoadStore();
            if (_store.NoteOnlyCategories == null)
            {
                _store.NoteOnlyCategories = new List<string>();
                if (_store.Categories != null)
                {
                    for (int i = 0; i < _store.Categories.Count; i++)
                    {
                        if (string.Equals(_store.Categories[i], "日常笔记", StringComparison.OrdinalIgnoreCase))
                        {
                            _store.NoteOnlyCategories.Add(_store.Categories[i]);
                            break;
                        }
                    }
                }
            }
        }

        public void Start()
        {
            SetupTrayIcon();
            SetupGlobalHotkeys();
            SetupReminderTimer();

            if (_store.Notes.Count == 0)
            {
                CreateWelcomeNote();
            }

            CheckNextDayTodoResets(false);

            // Always show ONLY the MainBoardWindow on startup (do not auto-pop standalone notes or edge capsule)
            EnsureMainBoard();
            _mainBoard.BringToFront();
        }

        private void EnsureCapsuleQueue()
        {
            if (_disposed) return;
            if (_capsuleQueue == null || _capsuleQueue.IsClosed)
            {
                _capsuleQueue = new EdgeCapsuleQueueWindow(this);
            }
        }

        private void RefreshCapsuleQueue()
        {
            if (_capsuleQueue != null && _capsuleQueue.IsVisible)
            {
                _capsuleQueue.RebuildUI();
            }
        }

        private void EnsureMainBoard()
        {
            if (_mainBoard == null)
            {
                _mainBoard = new MainBoardWindow(this, _store);
            }
        }

        private void CreateWelcomeNote()
        {
            NoteItem welcome = new NoteItem();
            welcome.Category = "日常";
            welcome.ColorId = "yellow";
            welcome.IsPoppedOut = false;
            welcome.PlainText = "欢迎使用桌面便签（敬业签风格）！\n• 顶部输入框回车即可快速记一笔\n• 拖到屏幕左/右/上边缘可自动贴边隐藏\n• 点卡片右侧 🗗 或双击卡片，可撕下来变成独立富文本贴纸（加粗/变色/标重点/待办框/Ctrl+V 贴截图）\n• 支持 5 套皮肤（含暗夜黑）、重复提醒、动态倒计时与时间轴";
            _store.Notes.Add(welcome);
            AddTimeline("新增", welcome.Category, welcome.GetDisplaySnippet());
            _storage.SaveStore(_store);
        }

        private void SetupTrayIcon()
        {
            _trayIcon = new WinForms.NotifyIcon();
            _trayIcon.Text = "桌面便签 (双击显示主面板)";
            _trayIcon.Icon = CreateStickyNoteIcon();
            _trayIcon.Visible = true;
            _trayIcon.DoubleClick += delegate
            {
                Dispatch(ShowMainBoard);
            };

            WinForms.ContextMenuStrip menu = new WinForms.ContextMenuStrip();
            menu.Items.Add("✦ 打开主面板 / 搜索 (Ctrl+Alt+F)", null, delegate { menu.Close(); Dispatch(ShowMainBoard); });
            menu.Items.Add("📅 打开日历月视图", null, delegate { menu.Close(); Dispatch(ShowCalendarWindow); });
            menu.Items.Add("＋ 新建独立贴纸 (Ctrl+Alt+N)", null, delegate { menu.Close(); Dispatch(delegate { CreateNewNote(null, null, null, null, true); }); });
            menu.Items.Add(new WinForms.ToolStripSeparator());
            menu.Items.Add("👁 全部显示", null, delegate { menu.Close(); Dispatch(ShowAllNotes); });
            menu.Items.Add("🙈 全部隐藏", null, delegate { menu.Close(); Dispatch(HideAllNotes); });

            _undoMenuItem = new WinForms.ToolStripMenuItem("↩ 撤销上次删除");
            _undoMenuItem.Enabled = false;
            _undoMenuItem.Click += delegate { menu.Close(); Dispatch(UndoLastDelete); };
            menu.Items.Add(_undoMenuItem);

            menu.Items.Add(new WinForms.ToolStripSeparator());

            _autoStartMenuItem = new WinForms.ToolStripMenuItem("开机自动启动");
            _autoStartMenuItem.CheckOnClick = true;
            _autoStartMenuItem.Checked = Win32Interop.IsAutoStartEnabled();
            _autoStartMenuItem.Click += delegate
            {
                menu.Close();
                Win32Interop.SetAutoStart(_autoStartMenuItem.Checked);
                RefreshBoardIfOpen();
            };
            menu.Items.Add(_autoStartMenuItem);

            menu.Items.Add(new WinForms.ToolStripSeparator());
            menu.Items.Add("退出程序", null, delegate { menu.Close(); Dispatch(ExitApplication); });

            menu.Opening += delegate
            {
                _autoStartMenuItem.Checked = Win32Interop.IsAutoStartEnabled();
                _undoMenuItem.Enabled = GetLastDeletedNote() != null;
            };

            _trayIcon.ContextMenuStrip = menu;
        }

        private Icon CreateStickyNoteIcon()
        {
            try
            {
                string exePath = System.Reflection.Assembly.GetExecutingAssembly().Location;
                Icon extracted = Icon.ExtractAssociatedIcon(exePath);
                if (extracted != null) return extracted;
            }
            catch { }

            using (Bitmap bmp = new Bitmap(32, 32))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                using (SolidBrush body = new SolidBrush(Color.FromArgb(255, 242, 160)))
                using (Pen border = new Pen(Color.FromArgb(190, 145, 30), 2f))
                {
                    g.FillRectangle(body, 3, 3, 26, 26);
                    g.DrawRectangle(border, 3, 3, 26, 26);
                }
                return Icon.FromHandle(bmp.GetHicon());
            }
        }

        private void SetupGlobalHotkeys()
        {
            HwndSourceParameters p = new HwndSourceParameters("DesktopStickyNotesHotkeyHost");
            p.Width = 0;
            p.Height = 0;
            p.WindowStyle = 0;
            _hotkeyHost = new HwndSource(p);
            _hotkeyHost.AddHook(HotkeyWndProc);

            uint mods = Win32Interop.MOD_CONTROL | Win32Interop.MOD_ALT | Win32Interop.MOD_NOREPEAT;
            Win32Interop.RegisterHotKey(_hotkeyHost.Handle, HOTKEY_NEW, mods, (uint)'N');
            Win32Interop.RegisterHotKey(_hotkeyHost.Handle, HOTKEY_TOGGLE_ALL, mods, (uint)'H');
            Win32Interop.RegisterHotKey(_hotkeyHost.Handle, HOTKEY_SEARCH, mods, (uint)'F');
        }

        private IntPtr HotkeyWndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == Win32Interop.WM_HOTKEY)
            {
                int id = wParam.ToInt32();
                if (id == HOTKEY_NEW)
                {
                    CreateNewNote(null, null, null, null, true);
                    handled = true;
                }
                else if (id == HOTKEY_TOGGLE_ALL)
                {
                    ToggleShowHideAll();
                    handled = true;
                }
                else if (id == HOTKEY_SEARCH)
                {
                    EnsureMainBoard();
                    _mainBoard.FocusSearchBox();
                    handled = true;
                }
            }
            return IntPtr.Zero;
        }

        private void SetupReminderTimer()
        {
            _reminderTimer = new DispatcherTimer();
            _reminderTimer.Interval = TimeSpan.FromSeconds(5);
            _reminderTimer.Tick += CheckReminders;
            _reminderTimer.Start();
        }

        private void CheckReminders(object sender, EventArgs e)
        {
            _tickCounter++;
            CheckNextDayTodoResets(true);
            DateTime now = DateTime.Now;
            bool anyChanged = false;

            for (int i = 0; i < _store.Notes.Count; i++)
            {
                NoteItem n = _store.Notes[i];
                if (n.IsDeleted || n.IsCompleted || n.ReminderTriggered) continue;
                DateTime? rt = n.GetReminderTime();
                if (rt.HasValue && rt.Value <= now)
                {
                    n.ReminderTriggered = true;
                    anyChanged = true;
                    ShowAlarmPopup(n);
                }
            }

            if (anyChanged)
            {
                _storage.SaveStore(_store);
                RefreshBoardIfOpen();
            }

            // Refresh live countdown badges every 30s
            if (_tickCounter % 6 == 0 && _mainBoard != null && _mainBoard.IsVisible)
            {
                _mainBoard.RefreshList();
            }
        }

        private void ShowAlarmPopup(NoteItem note)
        {
            AlarmPopupWindow popup = new AlarmPopupWindow(
                note,
                delegate(int snoozeMin)
                {
                    note.ReminderTimeIso = DateTime.Now.AddMinutes(snoozeMin).ToString("o");
                    note.ReminderTriggered = false;
                    _storage.SaveStore(_store);
                    UpdateOpenWindowBadge(note.Id);
                    RefreshBoardIfOpen();
                },
                delegate
                {
                    MoveNoteToInProgress(note.Id);
                    AdvanceRepeatingReminderIfNeeded(note);
                    _storage.SaveStore(_store);
                    OpenStandaloneNote(note.Id);
                },
                delegate
                {
                    MoveNoteToInProgress(note.Id);
                    AdvanceRepeatingReminderIfNeeded(note);
                    _storage.SaveStore(_store);
                    UpdateOpenWindowBadge(note.Id);
                    RefreshBoardIfOpen();
                });
            popup.Show();
            popup.Activate();
        }

        private void AdvanceRepeatingReminderIfNeeded(NoteItem note)
        {
            ReminderRepeatMode rep = note.GetRepeatMode();
            DateTime? rt = note.GetReminderTime();
            if (rep == ReminderRepeatMode.None || !rt.HasValue) return;

            DateTime next = rt.Value;
            DateTime now = DateTime.Now;
            while (next <= now)
            {
                if (rep == ReminderRepeatMode.Daily) next = next.AddDays(1);
                else if (rep == ReminderRepeatMode.Weekly) next = next.AddDays(7);
                else if (rep == ReminderRepeatMode.Monthly) next = next.AddMonths(1);
                else break;
            }
            note.ReminderTimeIso = next.ToString("o");
            note.ReminderTriggered = false;
        }

        private void UpdateOpenWindowBadge(string noteId)
        {
            NoteWindow w;
            if (_openWindows.TryGetValue(noteId, out w)) w.UpdateReminderBadge();
        }

        public NoteItem QuickAddNote(string text, string category, bool startInProgress = false)
        {
            return QuickAddNoteWithDate(text, category, DateTime.Today, null, startInProgress);
        }

        public NoteItem QuickAddNoteWithDate(string text, string category, DateTime targetDate, DateTime? reminderTime, bool startInProgress = false)
        {
            NoteItem n = new NoteItem();
            n.Category = string.IsNullOrEmpty(category) ? "日常" : category;
            n.ColorId = GetDefaultColorForCategory(n.Category);
            n.PlainText = text;
            n.IsTodo = true;
            n.IsInProgress = startInProgress;
            n.FontFamily = _store.DefaultFontFamily;
            n.FontSize = _store.DefaultFontSize;
            n.IsPoppedOut = false;
            if (targetDate.Date != DateTime.Today)
            {
                n.CreatedAtIso = new DateTime(targetDate.Year, targetDate.Month, targetDate.Day, DateTime.Now.Hour, DateTime.Now.Minute, 0).ToString("o");
            }
            if (reminderTime.HasValue)
            {
                n.ReminderTimeIso = reminderTime.Value.ToString("o");
                n.ReminderTriggered = (reminderTime.Value <= DateTime.Now);
            }

            _store.Notes.Add(n);
            AddTimeline("新增", n.Category, n.GetDisplaySnippet());
            _storage.SaveStore(_store);
            RefreshBoardIfOpen();
            return n;
        }

        public void ShowCalendarWindow()
        {
            if (_calendarWindow == null)
            {
                _calendarWindow = new CalendarWindow(this, _store);
            }
            _calendarWindow.BringToFront();
        }

        private string GetDefaultColorForCategory(string cat)
        {
            if (cat == "紧急") return "red";
            if (cat == "工作") return "blue";
            if (cat == "生活") return "green";
            if (cat == "购物") return "pink";
            return "yellow";
        }

        public NoteItem CreateNewNote(double? left = null, double? top = null, string category = null, string colorId = null, bool popOut = true)
        {
            NoteItem n = new NoteItem();
            n.Category = string.IsNullOrEmpty(category) ? "日常" : category;
            n.ColorId = string.IsNullOrEmpty(colorId) ? GetDefaultColorForCategory(n.Category) : colorId;
            n.FontFamily = _store.DefaultFontFamily;
            n.FontSize = _store.DefaultFontSize;
            n.IsPoppedOut = popOut;

            double offset = (_openWindows.Count % 8) * 28;
            double waW = SystemParameters.WorkArea.Width;
            double waH = SystemParameters.WorkArea.Height;

            double x = left.HasValue ? left.Value : Math.Max(40, (waW - n.Width) / 2 + offset - 80);
            double y = top.HasValue ? top.Value : Math.Max(40, (waH - n.Height) / 2 + offset - 80);
            if (x + n.Width > waW) x = 60 + offset;
            if (y + n.Height > waH) y = 60 + offset;

            n.Left = x;
            n.Top = y;

            _store.Notes.Add(n);
            _store.AllHidden = false;
            AddTimeline("新建贴纸", n.Category, "(新便签)");
            _storage.SaveStore(_store);

            if (popOut)
            {
                NoteWindow w = OpenNoteWindow(n);
                w.BringToFront();
            }
            RefreshBoardIfOpen();
            return n;
        }

        public void OpenStandaloneNote(string noteId)
        {
            NoteItem n = FindNote(noteId);
            if (n == null || n.IsDeleted) return;
            n.IsPoppedOut = true;
            n.IsHidden = false;
            _storage.SaveStore(_store);
            NoteWindow w = OpenNoteWindow(n);
            w.BringToFront();
            RefreshBoardIfOpen();
        }

        private NoteWindow OpenNoteWindow(NoteItem note)
        {
            NoteWindow existing;
            if (_openWindows.TryGetValue(note.Id, out existing))
            {
                if (!existing.IsVisible) existing.Show();
                return existing;
            }

            NoteWindow w = new NoteWindow(note, this, _storage);
            _openWindows[note.Id] = w;
            w.Show();
            return w;
        }

        private void OpenPoppedOutNotes(bool bringToFront)
        {
            for (int i = 0; i < _store.Notes.Count; i++)
            {
                NoteItem n = _store.Notes[i];
                if (!n.IsDeleted && !n.IsHidden && n.IsPoppedOut)
                {
                    NoteWindow w = OpenNoteWindow(n);
                    if (bringToFront) w.BringToFront();
                }
            }
        }

        public void ShowMainBoard()
        {
            EnsureMainBoard();
            _mainBoard.RefreshAll();
            _mainBoard.BringToFront();
        }

        public void ShowManagerWindow()
        {
            ShowMainBoard();
        }

        public void ShowAllPoppedNotes()
        {
            for (int i = 0; i < _store.Notes.Count; i++)
            {
                NoteItem n = _store.Notes[i];
                if (n.IsDeleted || n.IsCompleted || n.IsLinkedDoc) continue;
                n.IsHidden = false;
                if (n.IsPoppedOut)
                {
                    NoteWindow w = OpenNoteWindow(n);
                    w.BringToFront();
                }
            }
            _storage.SaveStore(_store);
            RefreshBoardIfOpen();
        }

        public List<NoteItem> GetActiveQueueNotes()
        {
            List<NoteItem> list = new List<NoteItem>();
            for (int i = 0; i < _store.Notes.Count; i++)
            {
                NoteItem n = _store.Notes[i];
                if (!n.IsDeleted && !n.IsCompleted && !n.IsLinkedDoc && !IsNoteOnlyCategory(n.Category) && n.IsInProgress) list.Add(n);
            }
            list.Sort(delegate(NoteItem a, NoteItem b)
            {
                if (a.IsPinnedInList != b.IsPinnedInList) return a.IsPinnedInList ? -1 : 1;
                return string.Compare(a.Title ?? "", b.Title ?? "", StringComparison.Ordinal);
            });
            return list;
        }

        public bool IsNoteWindowOpenAndVisible(string noteId)
        {
            NoteWindow w;
            return _openWindows.TryGetValue(noteId, out w) && w.IsVisible;
        }

        public void OpenOrToggleNoteFromQueue(string noteId, EdgeDockSide side, double queueTop)
        {
            NoteItem n = FindNote(noteId);
            if (n == null || n.IsDeleted) return;

            NoteWindow existing;
            if (_openWindows.TryGetValue(noteId, out existing) && existing.IsVisible)
            {
                TuckNoteIntoQueue(noteId, EdgeDockSide.None);
                return;
            }

            Rect wa = SystemParameters.WorkArea;
            double w = Math.Max(240, n.Width);
            if (side == EdgeDockSide.Left)
            {
                if (n.Left < wa.Left + 130 || n.Left + w > wa.Right - 40)
                    n.Left = wa.Left + 155;
            }
            else
            {
                if (n.Left + w > wa.Right - 130 || n.Left < wa.Left + 20)
                    n.Left = Math.Max(wa.Left + 20, wa.Right - w - 165);
            }
            if (n.Top < wa.Top + 10 || n.Top + n.Height > wa.Bottom - 10)
            {
                n.Top = Math.Max(wa.Top + 30, Math.Min(wa.Bottom - n.Height - 30, queueTop));
            }

            if (existing != null)
            {
                existing.Left = n.Left;
                existing.Top = n.Top;
            }

            OpenStandaloneNote(noteId);
        }

        public void ToggleMainBoardFromQueue(EdgeDockSide side, double queueTop)
        {
            EnsureMainBoard();
            if (_mainBoard.IsVisible)
            {
                _mainBoard.Hide();
                return;
            }

            Rect wa = SystemParameters.WorkArea;
            if (side == EdgeDockSide.Left && _mainBoard.Left < wa.Left + 130)
            {
                _mainBoard.Left = wa.Left + 155;
            }
            else if (side != EdgeDockSide.Left && _mainBoard.Left + _mainBoard.Width > wa.Right - 130)
            {
                _mainBoard.Left = Math.Max(wa.Left + 20, wa.Right - _mainBoard.Width - 165);
            }
            ShowMainBoard();
        }

        public void TuckMainBoardIntoQueue(EdgeDockSide side, double? preferredTop = null)
        {
            if (_disposed) return;
            if (_mainBoard != null && _mainBoard.IsVisible)
            {
                _mainBoard.Hide();
            }
            EnsureCapsuleQueue();
            if (_capsuleQueue == null) return;
            if (side == EdgeDockSide.Left || side == EdgeDockSide.Right)
            {
                _capsuleQueue.SetSide(side, preferredTop);
            }
            _capsuleQueue.ShowAndRefresh();
        }

        public void TuckNoteIntoQueue(string noteId, EdgeDockSide side = EdgeDockSide.None, double? preferredTop = null)
        {
            if (_disposed) return;
            NoteItem n = FindNote(noteId);
            if (n != null)
            {
                n.IsHidden = true;
                n.IsPoppedOut = false;
                _storage.SaveStore(_store);
            }
            NoteWindow w;
            if (_openWindows.TryGetValue(noteId, out w))
            {
                w.SaveNow();
                w.Hide();
            }
            EnsureCapsuleQueue();
            if (_capsuleQueue == null) return;
            if (side == EdgeDockSide.Left || side == EdgeDockSide.Right)
            {
                _capsuleQueue.SetSide(side, preferredTop);
            }
            _capsuleQueue.ShowAndRefresh();
            RefreshBoardIfOpen();
        }

        public void HideAllPoppedNotes(bool persistUnpop = true)
        {
            List<NoteWindow> wins = new List<NoteWindow>(_openWindows.Values);
            for (int i = 0; i < wins.Count; i++)
            {
                wins[i].SaveNow();
                wins[i].Hide();
                if (persistUnpop && wins[i].Note != null)
                {
                    wins[i].Note.IsPoppedOut = false;
                    wins[i].Note.IsHidden = true;
                }
            }
            if (persistUnpop) _storage.SaveStore(_store);
            RefreshBoardIfOpen();
            RefreshCapsuleQueue();
        }

        public void ShowAllNotes()
        {
            _store.AllHidden = false;
            EnsureCapsuleQueue();
            _capsuleQueue.ShowAndRefresh();
            ShowMainBoard();
            OpenPoppedOutNotes(true);
            _storage.SaveStore(_store);
        }

        public void HideAllNotes()
        {
            _store.AllHidden = true;
            if (_mainBoard != null && _mainBoard.IsVisible) _mainBoard.Hide();
            if (_calendarWindow != null && _calendarWindow.IsVisible) _calendarWindow.Hide();
            if (_capsuleQueue != null && _capsuleQueue.IsVisible) _capsuleQueue.Hide();
            HideAllPoppedNotes(false);
            _storage.SaveStore(_store);
        }

        public void ToggleShowHideAll()
        {
            bool anyVisible = (_mainBoard != null && _mainBoard.IsVisible)
                           || (_capsuleQueue != null && _capsuleQueue.IsVisible);
            if (!anyVisible)
            {
                foreach (NoteWindow w in _openWindows.Values)
                {
                    if (w.IsVisible) { anyVisible = true; break; }
                }
            }

            if (anyVisible) HideAllNotes();
            else ShowAllNotes();
        }

        public void HideSingleNote(string noteId)
        {
            TuckNoteIntoQueue(noteId, EdgeDockSide.None);
        }

        public void FocusOrShowNote(string noteId)
        {
            OpenStandaloneNote(noteId);
        }

        public void MoveNoteToInProgress(string noteId)
        {
            NoteItem n = FindNote(noteId);
            if (n == null || n.IsDeleted) return;
            n.IsCompleted = false;
            n.CompletedAtIso = null;
            n.IsInProgress = true;
            n.UpdatedAtIso = DateTime.Now.ToString("o");
            AddTimeline("开始进行", n.Category, n.GetDisplaySnippet());
            _storage.SaveStore(_store);
            RefreshBoardIfOpen();
        }

        public void AdvanceNoteStage(string noteId)
        {
            NoteItem n = FindNote(noteId);
            if (n == null || n.IsDeleted) return;
            if (!n.IsCompleted && !n.IsInProgress)
            {
                // Stage 1 -> Stage 2: 待办 -> 进行中
                MoveNoteToInProgress(noteId);
            }
            else if (!n.IsCompleted && n.IsInProgress)
            {
                // Stage 2 -> Stage 3: 进行中 -> 已完成
                ToggleCompleteNote(noteId);
            }
            else
            {
                // Stage 3 -> Stage 1: 已完成 -> 恢复回待办
                ToggleCompleteNote(noteId);
            }
        }

        public void RevertNoteStage(string noteId)
        {
            NoteItem n = FindNote(noteId);
            if (n == null || n.IsDeleted) return;
            if (n.IsCompleted)
            {
                // Stage 3 -> Stage 2: 已完成 -> 退回进行中
                n.IsCompleted = false;
                n.CompletedAtIso = null;
                n.NextDayResetDate = null;
                n.IsInProgress = true;
                n.UpdatedAtIso = DateTime.Now.ToString("o");
                AlignStaleDailyReminderIfNeeded(n);
                AddTimeline("退回进行中", n.Category, n.GetDisplaySnippet());
                _storage.SaveStore(_store);
                RefreshBoardIfOpen();
            }
            else if (n.IsInProgress)
            {
                // Stage 2 -> Stage 1: 进行中 -> 退回待办
                n.IsInProgress = false;
                n.UpdatedAtIso = DateTime.Now.ToString("o");
                AddTimeline("退回待办", n.Category, n.GetDisplaySnippet());
                _storage.SaveStore(_store);
                RefreshBoardIfOpen();
            }
        }

        public void ToggleNextDayReset(string noteId)
        {
            NoteItem n = FindNote(noteId);
            if (n == null || n.IsDeleted || !n.IsCompleted) return;
            if (string.IsNullOrEmpty(n.NextDayResetDate))
            {
                n.NextDayResetDate = DateTime.Today.AddDays(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            }
            else
            {
                n.NextDayResetDate = null;
            }
            _storage.SaveStore(_store);
            RefreshBoardIfOpen();
        }

        private void AlignStaleDailyReminderIfNeeded(NoteItem n)
        {
            if (n == null || n.ReminderRepeat != (int)ReminderRepeatMode.Daily) return;
            DateTime? rt = n.GetReminderTime();
            DateTime now = DateTime.Now;
            if (rt.HasValue && rt.Value <= now)
            {
                DateTime today = DateTime.Today;
                DateTime next = new DateTime(today.Year, today.Month, today.Day, rt.Value.Hour, rt.Value.Minute, rt.Value.Second);
                if (next <= now) next = next.AddDays(1);
                n.ReminderTimeIso = next.ToString("o");
                n.ReminderTriggered = false;
            }
        }

        private bool CheckNextDayTodoResets(bool refreshUi)
        {
            bool anyReset = false;
            DateTime today = DateTime.Today;
            DateTime now = DateTime.Now;

            for (int i = 0; i < _store.Notes.Count; i++)
            {
                NoteItem n = _store.Notes[i];
                if (n.IsDeleted || n.IsLinkedDoc || !n.IsCompleted || string.IsNullOrEmpty(n.NextDayResetDate)) continue;

                DateTime resetDay;
                if (DateTime.TryParseExact(n.NextDayResetDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out resetDay)
                    && today >= resetDay.Date)
                {
                    n.IsCompleted = false;
                    n.CompletedAtIso = null;
                    n.IsInProgress = false;
                    n.NextDayResetDate = null;
                    n.UpdatedAtIso = now.ToString("o");

                    // Align daily reminder to today so it fires on schedule
                    DateTime? rt = n.GetReminderTime();
                    if (rt.HasValue && n.ReminderRepeat == (int)ReminderRepeatMode.Daily)
                    {
                        DateTime todayReminder = new DateTime(today.Year, today.Month, today.Day, rt.Value.Hour, rt.Value.Minute, rt.Value.Second);
                        if (todayReminder <= now) todayReminder = todayReminder.AddDays(1);
                        n.ReminderTimeIso = todayReminder.ToString("o");
                        n.ReminderTriggered = false;
                    }

                    AddTimeline("次日自动回待办", n.Category, n.GetDisplaySnippet());
                    anyReset = true;
                }
            }

            if (anyReset)
            {
                _storage.SaveStore(_store);
                if (refreshUi) RefreshBoardIfOpen();
            }
            return anyReset;
        }

        public string ExtractCleanSubjectName(NoteItem task)
        {
            if (task == null) return "笔记";
            string raw = (task.Title ?? "").Trim();
            if (string.IsNullOrEmpty(raw) && !string.IsNullOrEmpty(task.PlainText))
            {
                string[] lines = task.PlainText.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                if (lines.Length > 0) raw = lines[0].Trim();
            }
            if (raw.Length >= 5 && (raw[2] == ':' || raw[2] == '：')
                && char.IsDigit(raw[0]) && char.IsDigit(raw[1])
                && char.IsDigit(raw[3]) && char.IsDigit(raw[4]))
            {
                raw = raw.Substring(5).Trim();
            }
            if (string.IsNullOrEmpty(raw)) return "笔记";
            if (raw.Length > 12) raw = raw.Substring(0, 12);
            return raw;
        }

        public NoteItem GetLinkedDoc(NoteItem task)
        {
            if (task == null || task.IsLinkedDoc) return null;
            if (task.LinkedNoteId == "-") return null;

            if (!string.IsNullOrEmpty(task.LinkedNoteId))
            {
                NoteItem byId = FindNote(task.LinkedNoteId);
                if (byId != null && !byId.IsDeleted) return byId;
            }

            string subj = ExtractCleanSubjectName(task);
            if (!string.IsNullOrEmpty(subj))
            {
                for (int i = 0; i < _store.Notes.Count; i++)
                {
                    NoteItem cand = _store.Notes[i];
                    if (cand.IsLinkedDoc && !cand.IsDeleted && string.Equals((cand.Title ?? "").Trim(), subj, StringComparison.OrdinalIgnoreCase))
                    {
                        return cand;
                    }
                }
            }
            return null;
        }

        public List<NoteItem> GetAllLinkedDocs()
        {
            List<NoteItem> list = new List<NoteItem>();
            for (int i = 0; i < _store.Notes.Count; i++)
            {
                NoteItem n = _store.Notes[i];
                if (n.IsLinkedDoc && !n.IsDeleted) list.Add(n);
            }
            return list;
        }

        private void PlaceLinkedDocBesideBoard(NoteItem doc)
        {
            if (doc == null || _mainBoard == null || !_mainBoard.IsVisible) return;
            Rect wa = SystemParameters.WorkArea;
            double w = Math.Max(320, doc.Width > 0 ? doc.Width : 380);
            double h = Math.Max(300, doc.Height > 0 ? doc.Height : 460);
            doc.Width = w;
            doc.Height = h;

            double rightX = _mainBoard.Left + _mainBoard.Width + 10;
            double leftX = _mainBoard.Left - w - 10;
            if (rightX + w <= wa.Right - 6)
            {
                doc.Left = rightX;
            }
            else if (leftX >= wa.Left + 6)
            {
                doc.Left = leftX;
            }
            else
            {
                doc.Left = Math.Max(wa.Left + 20, wa.Right - w - 30);
            }
            doc.Top = Math.Max(wa.Top + 20, Math.Min(wa.Bottom - h - 20, _mainBoard.Top + 24));
        }

        public void OpenOrCreateLinkedDoc(string taskNoteId, bool forceNewSeparate)
        {
            NoteItem task = FindNote(taskNoteId);
            if (task == null || task.IsDeleted) return;

            if (task.LinkedNoteId == "-" && !forceNewSeparate)
            {
                task.LinkedNoteId = null;
            }

            NoteItem doc = forceNewSeparate ? null : GetLinkedDoc(task);
            if (doc == null)
            {
                doc = new NoteItem
                {
                    IsLinkedDoc = true,
                    Title = ExtractCleanSubjectName(task),
                    Category = string.IsNullOrEmpty(task.Category) ? "日常" : task.Category,
                    ColorId = "gray",
                    Width = 380,
                    Height = 460,
                    FontSize = 14,
                    LineSpacing = 1.5,
                    PlainText = ""
                };
                PlaceLinkedDocBesideBoard(doc);
                _store.Notes.Add(doc);
                task.LinkedNoteId = doc.Id;
                _storage.SaveStore(_store);
                RefreshBoardIfOpen();
            }
            else
            {
                task.LinkedNoteId = doc.Id;
                NoteWindow existing;
                bool alreadyOpen = _openWindows.TryGetValue(doc.Id, out existing) && existing.IsVisible;
                if (!alreadyOpen)
                {
                    PlaceLinkedDocBesideBoard(doc);
                    if (existing != null)
                    {
                        existing.Left = doc.Left;
                        existing.Top = doc.Top;
                    }
                }
                _storage.SaveStore(_store);
                RefreshBoardIfOpen();
            }

            OpenStandaloneNote(doc.Id);
        }

        public void LinkTaskToExistingDoc(string taskNoteId, string docId)
        {
            NoteItem task = FindNote(taskNoteId);
            NoteItem doc = FindNote(docId);
            if (task == null || doc == null || doc.IsDeleted) return;
            task.LinkedNoteId = doc.Id;
            _storage.SaveStore(_store);
            RefreshBoardIfOpen();
            OpenOrCreateLinkedDoc(taskNoteId, false);
        }

        public void UnlinkTaskDoc(string taskNoteId)
        {
            NoteItem task = FindNote(taskNoteId);
            if (task == null) return;
            task.LinkedNoteId = "-";
            _storage.SaveStore(_store);
            RefreshBoardIfOpen();
        }

        public void RenameLinkedDoc(string docId, string newTitle)
        {
            NoteItem doc = FindNote(docId);
            if (doc == null || string.IsNullOrWhiteSpace(newTitle)) return;
            doc.Title = newTitle.Trim();
            if (doc.Sections != null && doc.Sections.Count > 0)
            {
                doc.Sections[0].Title = doc.Title;
            }
            doc.UpdatedAtIso = DateTime.Now.ToString("o");
            _storage.SaveStore(_store);
            NoteWindow w;
            if (_openWindows.TryGetValue(docId, out w))
            {
                w.UpdateCategoryUI();
            }
            RefreshBoardIfOpen();
        }

        public void ToggleCompleteNote(string noteId)
        {
            NoteItem n = FindNote(noteId);
            if (n == null) return;
            n.IsCompleted = !n.IsCompleted;
            n.CompletedAtIso = n.IsCompleted ? DateTime.Now.ToString("o") : null;
            if (!n.IsCompleted)
            {
                n.NextDayResetDate = null;
                AlignStaleDailyReminderIfNeeded(n);
            }
            n.UpdatedAtIso = DateTime.Now.ToString("o");
            if (n.IsCompleted)
            {
                n.IsInProgress = false;
                n.IsPoppedOut = false;
                NoteWindow w;
                if (_openWindows.TryGetValue(noteId, out w) && w.IsVisible)
                {
                    w.SaveNow();
                    w.Hide();
                }
            }
            AddTimeline(n.IsCompleted ? "已完成" : "取消完成", n.Category, n.GetDisplaySnippet());
            _storage.SaveStore(_store);
            RefreshBoardIfOpen();
        }

        public void TogglePinInList(string noteId)
        {
            NoteItem n = FindNote(noteId);
            if (n == null) return;
            n.IsPinnedInList = !n.IsPinnedInList;
            _storage.SaveStore(_store);
            RefreshBoardIfOpen();
        }

        public void SoftDeleteNote(string noteId)
        {
            NoteItem n = FindNote(noteId);
            if (n == null) return;

            n.IsDeleted = true;
            n.IsPoppedOut = false;
            n.DeletedAtIso = DateTime.Now.ToString("o");
            _deletedUndoStack.Push(n.Id);
            AddTimeline("删除", n.Category, n.GetDisplaySnippet());

            NoteWindow w;
            if (_openWindows.TryGetValue(noteId, out w))
            {
                _openWindows.Remove(noteId);
                w.ForceClose();
            }

            _storage.SaveStore(_store);
            RefreshBoardIfOpen();

            try
            {
                _trayIcon.ShowBalloonTip(2000, "已移入回收站", "可在主面板或托盘右键随时撤销恢复。", WinForms.ToolTipIcon.Info);
            }
            catch { }
        }

        public void UndoLastDelete()
        {
            while (_deletedUndoStack.Count > 0)
            {
                string id = _deletedUndoStack.Pop();
                NoteItem n = FindNote(id);
                if (n != null && n.IsDeleted)
                {
                    RestoreNote(id);
                    return;
                }
            }
        }

        public NoteItem GetLastDeletedNote()
        {
            if (_deletedUndoStack.Count == 0) return null;
            string topId = _deletedUndoStack.Peek();
            NoteItem n = FindNote(topId);
            if (n != null && n.IsDeleted) return n;
            return null;
        }

        public void RestoreNote(string noteId)
        {
            NoteItem n = FindNote(noteId);
            if (n == null) return;
            n.IsDeleted = false;
            n.IsHidden = false;
            n.DeletedAtIso = null;
            AddTimeline("恢复", n.Category, n.GetDisplaySnippet());
            _storage.SaveStore(_store);
            RefreshBoardIfOpen();
        }

        public void PermanentDeleteNote(string noteId)
        {
            NoteItem n = FindNote(noteId);
            if (n != null)
            {
                _store.Notes.Remove(n);
                _storage.DeleteNoteContent(noteId);
                _storage.SaveStore(_store);
            }
            RefreshBoardIfOpen();
        }

        public void EmptyTrash()
        {
            for (int i = _store.Notes.Count - 1; i >= 0; i--)
            {
                if (_store.Notes[i].IsDeleted)
                {
                    _storage.DeleteNoteContent(_store.Notes[i].Id);
                    _store.Notes.RemoveAt(i);
                }
            }
            _deletedUndoStack.Clear();
            _storage.SaveStore(_store);
            RefreshBoardIfOpen();
        }

        private void AddTimeline(string action, string category, string snippet)
        {
            if (_store.Timeline == null) _store.Timeline = new List<TimelineEntry>();
            _store.Timeline.Add(new TimelineEntry
            {
                TimestampIso = DateTime.Now.ToString("o"),
                Action = action,
                Category = category,
                Snippet = snippet
            });
            if (_store.Timeline.Count > 300)
            {
                _store.Timeline.RemoveAt(0);
            }
        }

        public void SaveStore()
        {
            _storage.SaveStore(_store);
        }

        public void RefreshBoardIfOpen()
        {
            if (_mainBoard != null && _mainBoard.IsVisible)
            {
                _mainBoard.RefreshAll();
            }
            if (_calendarWindow != null && _calendarWindow.IsVisible)
            {
                _calendarWindow.RefreshCalendar();
            }
            RefreshCapsuleQueue();
        }

        public void NotifyNoteUpdated(NoteItem note)
        {
            _storage.SaveStore(_store);
            if (note != null) UpdateOpenWindowBadge(note.Id);
            RefreshBoardIfOpen();
        }

        public List<NoteItem> GetAllNotes() { return new List<NoteItem>(_store.Notes); }
        public List<string> GetCategories() { return new List<string>(_store.Categories); }

        public bool IsNoteOnlyCategory(string category)
        {
            if (string.IsNullOrWhiteSpace(category) || _store.NoteOnlyCategories == null) return false;
            for (int i = 0; i < _store.NoteOnlyCategories.Count; i++)
            {
                if (string.Equals(_store.NoteOnlyCategories[i], category, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        public string GetFirstNoteOnlyCategory()
        {
            if (_store.NoteOnlyCategories != null && _store.NoteOnlyCategories.Count > 0)
                return _store.NoteOnlyCategories[0];
            return null;
        }

        public string GetFirstTodoCategory()
        {
            if (_store.Categories != null)
            {
                for (int i = 0; i < _store.Categories.Count; i++)
                {
                    if (!IsNoteOnlyCategory(_store.Categories[i]))
                        return _store.Categories[i];
                }
            }
            return "日常";
        }

        public void SetCategoryNoteOnly(string category, bool isNoteOnly)
        {
            if (string.IsNullOrWhiteSpace(category)) return;
            if (_store.NoteOnlyCategories == null) _store.NoteOnlyCategories = new List<string>();

            int existingIdx = -1;
            for (int i = 0; i < _store.NoteOnlyCategories.Count; i++)
            {
                if (string.Equals(_store.NoteOnlyCategories[i], category, StringComparison.OrdinalIgnoreCase))
                {
                    existingIdx = i;
                    break;
                }
            }

            if (isNoteOnly)
            {
                if (existingIdx < 0) _store.NoteOnlyCategories.Add(category);
                for (int i = 0; i < _store.Notes.Count; i++)
                {
                    NoteItem n = _store.Notes[i];
                    if (!n.IsDeleted && !n.IsCompleted && string.Equals(n.Category, category, StringComparison.OrdinalIgnoreCase))
                    {
                        n.IsInProgress = false;
                    }
                }
            }
            else if (existingIdx >= 0)
            {
                _store.NoteOnlyCategories.RemoveAt(existingIdx);
            }

            _storage.SaveStore(_store);
            RefreshBoardIfOpen();
        }

        public void EnsureCategoryExists(string category)
        {
            if (string.IsNullOrWhiteSpace(category)) return;
            for (int i = 0; i < _store.Categories.Count; i++)
            {
                if (string.Equals(_store.Categories[i], category, StringComparison.OrdinalIgnoreCase)) return;
            }
            _store.Categories.Add(category);
            _storage.SaveStore(_store);
        }

        public void ReorderCategory(string sourceCategory, string targetCategory, bool insertAfter)
        {
            if (string.IsNullOrEmpty(sourceCategory) || _store.Categories == null) return;
            int srcIdx = _store.Categories.IndexOf(sourceCategory);
            if (srcIdx < 0) return;

            if (targetCategory == "全部")
            {
                if (srcIdx == 0) return;
                _store.Categories.RemoveAt(srcIdx);
                _store.Categories.Insert(0, sourceCategory);
                _storage.SaveStore(_store);
                return;
            }

            if (targetCategory == "+")
            {
                if (srcIdx == _store.Categories.Count - 1) return;
                _store.Categories.RemoveAt(srcIdx);
                _store.Categories.Add(sourceCategory);
                _storage.SaveStore(_store);
                return;
            }

            if (sourceCategory == targetCategory) return;
            _store.Categories.RemoveAt(srcIdx);
            int dstIdx = _store.Categories.IndexOf(targetCategory);
            if (dstIdx < 0)
            {
                _store.Categories.Add(sourceCategory);
            }
            else
            {
                int insertIdx = insertAfter ? (dstIdx + 1) : dstIdx;
                if (insertIdx < 0) insertIdx = 0;
                if (insertIdx > _store.Categories.Count) insertIdx = _store.Categories.Count;
                _store.Categories.Insert(insertIdx, sourceCategory);
            }
            _storage.SaveStore(_store);
        }

        public void DeleteCategory(string category)
        {
            if (string.IsNullOrWhiteSpace(category) || _store.Categories == null) return;
            int idx = -1;
            for (int i = 0; i < _store.Categories.Count; i++)
            {
                if (string.Equals(_store.Categories[i], category, StringComparison.OrdinalIgnoreCase))
                {
                    idx = i;
                    break;
                }
            }
            if (idx < 0) return;

            bool wasNoteOnly = IsNoteOnlyCategory(category);
            _store.Categories.RemoveAt(idx);
            if (_store.NoteOnlyCategories != null)
            {
                for (int i = _store.NoteOnlyCategories.Count - 1; i >= 0; i--)
                {
                    if (string.Equals(_store.NoteOnlyCategories[i], category, StringComparison.OrdinalIgnoreCase))
                        _store.NoteOnlyCategories.RemoveAt(i);
                }
            }
            string fallback = wasNoteOnly
                ? (GetFirstNoteOnlyCategory() ?? (_store.Categories.Count > 0 ? _store.Categories[0] : "日常"))
                : GetFirstTodoCategory();
            for (int i = 0; i < _store.Notes.Count; i++)
            {
                if (string.Equals(_store.Notes[i].Category, category, StringComparison.OrdinalIgnoreCase))
                {
                    _store.Notes[i].Category = fallback;
                }
            }
            foreach (NoteWindow w in _openWindows.Values)
            {
                w.UpdateCategoryUI();
            }
            _storage.SaveStore(_store);
            RefreshBoardIfOpen();
        }

        public void DeleteTimelineEntry(int index)
        {
            if (_store.Timeline == null || index < 0 || index >= _store.Timeline.Count) return;
            _store.Timeline.RemoveAt(index);
            _storage.SaveStore(_store);
        }

        public void ClearTimeline()
        {
            if (_store.Timeline == null) return;
            _store.Timeline.Clear();
            _storage.SaveStore(_store);
        }

        public void ExportPlainText(string filePath)
        {
            SaveAllOpenNotes();
            _storage.ExportPlainText(_store, filePath);
        }

        public void ExportBackup(string filePath)
        {
            SaveAllOpenNotes();
            _storage.ExportBackup(_store, filePath);
        }

        public void ImportBackup(string filePath)
        {
            CloseAllNoteWindows();
            _store = _storage.ImportBackup(filePath);
            _deletedUndoStack.Clear();
            if (_mainBoard != null)
            {
                _mainBoard.ForceClose();
                _mainBoard = null;
            }
            if (_calendarWindow != null)
            {
                _calendarWindow.ForceClose();
                _calendarWindow = null;
            }
            EnsureCapsuleQueue();
            _capsuleQueue.ShowAndRefresh();
            ShowMainBoard();
            OpenPoppedOutNotes(false);
        }

        private void SaveAllOpenNotes()
        {
            foreach (NoteWindow w in _openWindows.Values) w.SaveNow();
        }

        private void CloseAllNoteWindows()
        {
            List<NoteWindow> wins = new List<NoteWindow>(_openWindows.Values);
            _openWindows.Clear();
            for (int i = 0; i < wins.Count; i++) wins[i].ForceClose();
        }

        private NoteItem FindNote(string id)
        {
            for (int i = 0; i < _store.Notes.Count; i++)
            {
                if (_store.Notes[i].Id == id) return _store.Notes[i];
            }
            return null;
        }

        private void Dispatch(Action action)
        {
            if (Application.Current != null) Application.Current.Dispatcher.BeginInvoke(action);
        }

        public void ExitApplication()
        {
            SaveAllOpenNotes();
            _storage.SaveStore(_store);
            Dispose();
            if (Application.Current != null) Application.Current.Shutdown();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            if (_reminderTimer != null) _reminderTimer.Stop();

            if (_hotkeyHost != null)
            {
                try
                {
                    Win32Interop.UnregisterHotKey(_hotkeyHost.Handle, HOTKEY_NEW);
                    Win32Interop.UnregisterHotKey(_hotkeyHost.Handle, HOTKEY_TOGGLE_ALL);
                    Win32Interop.UnregisterHotKey(_hotkeyHost.Handle, HOTKEY_SEARCH);
                    _hotkeyHost.Dispose();
                }
                catch { }
            }

            CloseAllNoteWindows();
            if (_mainBoard != null)
            {
                try { _mainBoard.ForceClose(); } catch { }
            }
            if (_calendarWindow != null)
            {
                try { _calendarWindow.ForceClose(); } catch { }
            }
            if (_capsuleQueue != null)
            {
                try { _capsuleQueue.Close(); } catch { }
            }

            if (_trayIcon != null)
            {
                _trayIcon.Visible = false;
                _trayIcon.Dispose();
            }
        }
    }
}
