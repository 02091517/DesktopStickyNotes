using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace DesktopStickyNotes
{
    public static class LunarHelper
    {
        private static readonly ChineseLunisolarCalendar Cal = new ChineseLunisolarCalendar();
        private static readonly string[] LunarMonths = { "", "正月", "二月", "三月", "四月", "五月", "六月", "七月", "八月", "九月", "十月", "冬月", "腊月" };
        private static readonly string[] LunarDays =
        {
            "", "初一", "初二", "初三", "初四", "初五", "初六", "初七", "初八", "初九", "初十",
            "十一", "十二", "十三", "十四", "十五", "十六", "十七", "十八", "十九", "二十",
            "廿一", "廿二", "廿三", "廿四", "廿五", "廿六", "廿七", "廿八", "廿九", "三十"
        };

        public static string GetLunarLabel(DateTime dt, out bool isFestival)
        {
            isFestival = false;

            // Solar festivals
            if (dt.Month == 1 && dt.Day == 1) { isFestival = true; return "元旦"; }
            if (dt.Month == 5 && dt.Day == 1) { isFestival = true; return "劳动节"; }
            if (dt.Month == 6 && dt.Day == 1) { isFestival = true; return "儿童节"; }
            if (dt.Month == 10 && dt.Day == 1) { isFestival = true; return "国庆节"; }

            try
            {
                int lYear = Cal.GetYear(dt);
                int lMonth = Cal.GetMonth(dt);
                int lDay = Cal.GetDayOfMonth(dt);
                int leapMonth = Cal.GetLeapMonth(lYear);
                bool isLeap = false;

                if (leapMonth > 0)
                {
                    if (lMonth == leapMonth)
                    {
                        isLeap = true;
                        lMonth--;
                    }
                    else if (lMonth > leapMonth)
                    {
                        lMonth--;
                    }
                }

                // Lunar festivals
                if (!isLeap)
                {
                    if (lMonth == 1 && lDay == 1) { isFestival = true; return "春节"; }
                    if (lMonth == 1 && lDay == 15) { isFestival = true; return "元宵"; }
                    if (lMonth == 5 && lDay == 5) { isFestival = true; return "端午"; }
                    if (lMonth == 7 && lDay == 7) { isFestival = true; return "七夕"; }
                    if (lMonth == 8 && lDay == 15) { isFestival = true; return "中秋"; }
                    if (lMonth == 9 && lDay == 9) { isFestival = true; return "重阳"; }
                }

                if (lDay == 1)
                {
                    return (isLeap ? "闰" : "") + LunarMonths[lMonth];
                }
                return LunarDays[lDay];
            }
            catch
            {
                return "";
            }
        }
    }

    public class CalendarWindow : Window
    {
        private enum CalFilterMode { All, RemindersOnly, CompletedOnly }

        private readonly AppController _controller;
        private readonly AppDataStore _store;

        private int _viewYear;
        private int _viewMonth;
        private DateTime _selectedDate;
        private CalFilterMode _filterMode = CalFilterMode.All;

        private Border _outerBorder;
        private Border _headerBorder;
        private TextBlock _monthTitleText;
        private Button _prevBtn;
        private Button _nextBtn;
        private Button _closeBtn;
        private Slider _opacitySlider;
        private TextBlock _opacityLabel;
        private Border _qaBoxBorder;
        private UniformGrid _weekHeader;
        private StackPanel _filterPanel;
        private UniformGrid _daysGrid;
        private Border _sidePanelBorder;
        private TextBlock _selectedDateHeader;
        private TextBlock _selectedLunarHeader;
        private StackPanel _dayNotesPanel;
        private TextBox _quickAddBox;
        private TextBlock _quickAddPlaceholder;
        private ComboBox _quickHourCombo;
        private ComboBox _quickMinCombo;
        private CheckBox _withReminderCheck;

        private bool _allowClose;

        protected override AutomationPeer OnCreateAutomationPeer()
        {
            return new SafeWindowAutomationPeer(this);
        }

        public CalendarWindow(AppController controller, AppDataStore store)
        {
            _controller = controller;
            _store = store;

            DateTime today = DateTime.Today;
            _viewYear = today.Year;
            _viewMonth = today.Month;
            _selectedDate = today;

            Title = "桌面便签 · 日历月视图";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            Width = 860;
            Height = 600;
            MinWidth = 740;
            MinHeight = 500;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            TextOptions.SetTextRenderingMode(this, TextRenderingMode.ClearType);

            Closing += delegate(object s, System.ComponentModel.CancelEventArgs e)
            {
                if (!_allowClose)
                {
                    e.Cancel = true;
                    Hide();
                }
            };

            BuildUI();
            RefreshCalendar();
        }

        private void BuildUI()
        {
            Resources.Add(typeof(ScrollBar), UiStyles.CreateThinScrollBarStyle());

            Grid rootWrap = new Grid { Margin = new Thickness(12) };

            Border shadowLayer = new Border
            {
                CornerRadius = new CornerRadius(16),
                Background = UiStyles.Brush(1, 0, 0, 0),
                IsHitTestVisible = false,
                Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 18, ShadowDepth = 3, Opacity = 0.20 }
            };
            rootWrap.Children.Add(shadowLayer);

            _outerBorder = new Border
            {
                CornerRadius = new CornerRadius(16),
                BorderThickness = new Thickness(1)
            };

            Grid mainGrid = new Grid();
            mainGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(50) });
            mainGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            // 1. Top Header Bar
            _headerBorder = new Border
            {
                CornerRadius = new CornerRadius(15, 15, 0, 0),
                Cursor = Cursors.SizeAll
            };
            _headerBorder.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.LeftButton == MouseButtonState.Pressed)
                {
                    try { DragMove(); } catch { }
                }
            };

            DockPanel headDock = new DockPanel { Margin = new Thickness(16, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };

            // Right: Filter pills + Close button
            StackPanel rightControls = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(rightControls, Dock.Right);

            _filterPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
            rightControls.Children.Add(_filterPanel);

            // Background-only opacity slider (text stays 100% opaque)
            StackPanel opPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0), ToolTip = "调节日历背景透明度（文字保持 100% 清晰）" };
            opPanel.Children.Add(new TextBlock { Text = "💧", FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 3, 0) });
            _opacitySlider = new Slider
            {
                Minimum = 0.20,
                Maximum = 1.0,
                Value = (_store.CalendarOpacity >= 0.20 && _store.CalendarOpacity <= 1.0) ? _store.CalendarOpacity : 0.96,
                TickFrequency = 0.05,
                IsSnapToTickEnabled = true,
                Width = 74,
                VerticalAlignment = VerticalAlignment.Center
            };
            _opacityLabel = new TextBlock
            {
                Text = ((int)Math.Round(_opacitySlider.Value * 100)) + "%",
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4, 0, 0, 0),
                MinWidth = 30
            };
            _opacitySlider.ValueChanged += delegate
            {
                _store.CalendarOpacity = Math.Round(_opacitySlider.Value, 2);
                if (_opacityLabel != null) _opacityLabel.Text = ((int)Math.Round(_store.CalendarOpacity * 100)) + "%";
                RefreshCalendar();
                _controller.SaveStore();
            };
            opPanel.Children.Add(_opacitySlider);
            opPanel.Children.Add(_opacityLabel);
            rightControls.Children.Add(opPanel);

            _closeBtn = new Button
            {
                Content = "✕",
                ToolTip = "关闭日历",
                Width = 28,
                Height = 28,
                FontSize = 13,
                Style = UiStyles.CreateIconButtonStyle(14)
            };
            _closeBtn.Click += delegate { Hide(); };
            rightControls.Children.Add(_closeBtn);
            headDock.Children.Add(rightControls);

            // Left: Month navigation
            StackPanel leftNav = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _prevBtn = MakeNavBtn("◀", "上个月", delegate { ShiftMonth(-1); });
            leftNav.Children.Add(_prevBtn);

            _monthTitleText = new TextBlock
            {
                FontSize = 16,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(10, 0, 10, 0),
                MinWidth = 110,
                TextAlignment = TextAlignment.Center
            };
            leftNav.Children.Add(_monthTitleText);

            _nextBtn = MakeNavBtn("▶", "下个月", delegate { ShiftMonth(1); });
            leftNav.Children.Add(_nextBtn);

            Button todayBtn = new Button
            {
                Content = "今天",
                Padding = new Thickness(10, 4, 10, 4),
                Margin = new Thickness(10, 0, 0, 0),
                FontSize = 12,
                Style = UiStyles.CreatePillButtonStyle(UiStyles.Brush("#FEF3C7"), UiStyles.Brush("#FDE68A"), UiStyles.Brush("#92400E"), UiStyles.Brush("#FCD34D"), 8)
            };
            todayBtn.Click += delegate
            {
                DateTime t = DateTime.Today;
                _viewYear = t.Year;
                _viewMonth = t.Month;
                _selectedDate = t;
                RefreshCalendar();
            };
            leftNav.Children.Add(todayBtn);

            headDock.Children.Add(leftNav);
            _headerBorder.Child = headDock;
            Grid.SetRow(_headerBorder, 0);
            mainGrid.Children.Add(_headerBorder);

            // 2. Body: Left Calendar Grid + Right Selected Day Detail Panel
            Grid bodyGrid = new Grid { Margin = new Thickness(12, 8, 12, 12) };
            bodyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            bodyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(255) });

            // Left calendar container
            Grid calLeft = new Grid { Margin = new Thickness(0, 0, 12, 0) };
            calLeft.RowDefinitions.Add(new RowDefinition { Height = new GridLength(28) });
            calLeft.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            _weekHeader = new UniformGrid { Columns = 7, Rows = 1 };
            string[] weekNames = { "周一", "周二", "周三", "周四", "周五", "周六", "周日" };
            for (int i = 0; i < 7; i++)
            {
                _weekHeader.Children.Add(new TextBlock
                {
                    Text = weekNames[i],
                    FontSize = 12,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = (i >= 5) ? UiStyles.Brush("#D97706") : UiStyles.Brush("#4B5563"),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                });
            }
            Grid.SetRow(_weekHeader, 0);
            calLeft.Children.Add(_weekHeader);

            _daysGrid = new UniformGrid { Columns = 7, Rows = 6 };
            Grid.SetRow(_daysGrid, 1);
            calLeft.Children.Add(_daysGrid);

            Grid.SetColumn(calLeft, 0);
            bodyGrid.Children.Add(calLeft);

            // Right detail panel
            _sidePanelBorder = new Border
            {
                CornerRadius = new CornerRadius(12),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(12)
            };

            Grid sideGrid = new Grid();
            sideGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Selected date header
            sideGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Notes list
            sideGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Quick add for this date

            StackPanel dateHead = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
            _selectedDateHeader = new TextBlock { FontSize = 15, FontWeight = FontWeights.Bold };
            _selectedLunarHeader = new TextBlock { FontSize = 11.5, Margin = new Thickness(0, 2, 0, 0) };
            dateHead.Children.Add(_selectedDateHeader);
            dateHead.Children.Add(_selectedLunarHeader);
            Grid.SetRow(dateHead, 0);
            sideGrid.Children.Add(dateHead);

            ScrollViewer sv = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            _dayNotesPanel = new StackPanel();
            sv.Content = _dayNotesPanel;
            Grid.SetRow(sv, 1);
            sideGrid.Children.Add(sv);

            // Quick add for selected date
            _qaBoxBorder = new Border
            {
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1),
                BorderBrush = UiStyles.Brush("#D1D5DB"),
                Background = Brushes.White,
                Padding = new Thickness(8, 6, 8, 6),
                Margin = new Thickness(0, 8, 0, 0)
            };
            StackPanel qaStack = new StackPanel();

            Grid inputGrid = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            _quickAddBox = new TextBox
            {
                Height = 26,
                BorderThickness = new Thickness(0),
                Background = Brushes.Transparent,
                FontSize = 12.5,
                Foreground = UiStyles.Brush("#111827"),
                VerticalContentAlignment = VerticalAlignment.Center
            };
            _quickAddBox.TextChanged += delegate
            {
                _quickAddPlaceholder.Visibility = string.IsNullOrEmpty(_quickAddBox.Text) ? Visibility.Visible : Visibility.Collapsed;
            };
            _quickAddBox.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Enter) { CommitDateQuickAdd(); e.Handled = true; }
            };
            _quickAddPlaceholder = new TextBlock
            {
                Text = "给这天添一条提醒或便签...",
                FontSize = 12,
                Foreground = UiStyles.Brush("#9CA3AF"),
                IsHitTestVisible = false,
                VerticalAlignment = VerticalAlignment.Center
            };
            inputGrid.Children.Add(_quickAddBox);
            inputGrid.Children.Add(_quickAddPlaceholder);
            qaStack.Children.Add(inputGrid);

            DockPanel timeRow = new DockPanel();
            Button addBtn = new Button
            {
                Content = "添加",
                Padding = new Thickness(10, 3, 10, 3),
                FontSize = 11.5,
                Style = UiStyles.CreatePillButtonStyle(UiStyles.Brush("#D97706"), UiStyles.Brush("#B45309"), Brushes.White, null, 7)
            };
            addBtn.Click += delegate { CommitDateQuickAdd(); };
            DockPanel.SetDock(addBtn, Dock.Right);
            timeRow.Children.Add(addBtn);

            StackPanel timePick = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _withReminderCheck = new CheckBox
            {
                Content = "⏰",
                IsChecked = true,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 4, 0),
                ToolTip = "是否同时设为闹钟提醒"
            };
            _quickHourCombo = new ComboBox { Width = 48, Height = 22, FontSize = 11 };
            _quickMinCombo = new ComboBox { Width = 48, Height = 22, FontSize = 11, Margin = new Thickness(3, 0, 0, 0) };
            for (int h = 0; h < 24; h++) _quickHourCombo.Items.Add(h.ToString("00"));
            for (int m = 0; m < 60; m += 5) _quickMinCombo.Items.Add(m.ToString("00"));
            _quickHourCombo.SelectedIndex = Math.Min(23, DateTime.Now.Hour + 1);
            _quickMinCombo.SelectedIndex = 0;

            timePick.Children.Add(_withReminderCheck);
            timePick.Children.Add(_quickHourCombo);
            timePick.Children.Add(new TextBlock { Text = ":", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 0, 0) });
            timePick.Children.Add(_quickMinCombo);
            timeRow.Children.Add(timePick);

            qaStack.Children.Add(timeRow);
            _qaBoxBorder.Child = qaStack;
            Grid.SetRow(_qaBoxBorder, 2);
            sideGrid.Children.Add(_qaBoxBorder);

            _sidePanelBorder.Child = sideGrid;
            Grid.SetColumn(_sidePanelBorder, 1);
            bodyGrid.Children.Add(_sidePanelBorder);

            Grid.SetRow(bodyGrid, 1);
            mainGrid.Children.Add(bodyGrid);

            _outerBorder.Child = mainGrid;
            rootWrap.Children.Add(_outerBorder);
            Content = rootWrap;
        }

        private Button MakeNavBtn(string text, string tip, Action onClick)
        {
            Button b = new Button
            {
                Content = text,
                ToolTip = tip,
                Width = 28,
                Height = 28,
                FontSize = 11,
                Style = UiStyles.CreateIconButtonStyle(14)
            };
            b.Click += delegate { onClick(); };
            return b;
        }

        private void ShiftMonth(int delta)
        {
            DateTime next = new DateTime(_viewYear, _viewMonth, 1).AddMonths(delta);
            _viewYear = next.Year;
            _viewMonth = next.Month;
            RefreshCalendar();
        }

        private double GetBgAlpha()
        {
            return Math.Max(0.20, Math.Min(1.0, _store.CalendarOpacity <= 0 ? 0.96 : _store.CalendarOpacity));
        }

        public void RefreshCalendar()
        {
            BoardThemePreset t = BoardThemePreset.GetById(_store.BoardThemeId);
            double bgAlpha = GetBgAlpha();
            Brush primaryFg = UiStyles.Brush(t.PrimaryText);

            Opacity = 1.0; // Keep all text & buttons 100% opaque; only backgrounds use alpha
            _outerBorder.Background = UiStyles.BrushWithAlpha(t.WindowBg, bgAlpha);
            _outerBorder.BorderBrush = UiStyles.BrushWithAlpha(t.BorderHex, Math.Min(1.0, bgAlpha + 0.15));
            _headerBorder.Background = UiStyles.BrushWithAlpha(t.HeaderBg, Math.Min(1.0, bgAlpha + 0.06));
            _monthTitleText.Foreground = primaryFg;
            _monthTitleText.Text = string.Format("{0}年 {1:00}月", _viewYear, _viewMonth);
            if (_prevBtn != null) _prevBtn.Foreground = primaryFg;
            if (_nextBtn != null) _nextBtn.Foreground = primaryFg;
            if (_closeBtn != null) _closeBtn.Foreground = primaryFg;
            if (_opacityLabel != null)
            {
                _opacityLabel.Foreground = UiStyles.Brush(t.SecondaryText);
                _opacityLabel.Text = ((int)Math.Round(bgAlpha * 100)) + "%";
            }

            if (_weekHeader != null)
            {
                for (int i = 0; i < _weekHeader.Children.Count; i++)
                {
                    TextBlock wb = _weekHeader.Children[i] as TextBlock;
                    if (wb != null)
                    {
                        wb.Foreground = (i >= 5) ? UiStyles.Brush("#F59E0B") : UiStyles.Brush(t.SecondaryText);
                    }
                }
            }

            _sidePanelBorder.Background = UiStyles.BrushWithAlpha(t.CardBg, bgAlpha);
            _sidePanelBorder.BorderBrush = UiStyles.BrushWithAlpha(t.BorderHex, Math.Min(1.0, bgAlpha + 0.15));
            if (_qaBoxBorder != null)
            {
                _qaBoxBorder.Background = UiStyles.BrushWithAlpha("#FFFFFF", Math.Max(0.35, bgAlpha));
            }
            _selectedDateHeader.Foreground = primaryFg;
            _selectedLunarHeader.Foreground = UiStyles.Brush(t.SecondaryText);

            BuildFilterButtons(t);
            BuildMonthGrid(t);
            BuildSelectedDayList(t);
        }

        private void BuildFilterButtons(BoardThemePreset t)
        {
            _filterPanel.Children.Clear();
            AddFilterBtn("全部事项", CalFilterMode.All, t);
            AddFilterBtn("仅看提醒", CalFilterMode.RemindersOnly, t);
            AddFilterBtn("已完成", CalFilterMode.CompletedOnly, t);
        }

        private void AddFilterBtn(string label, CalFilterMode mode, BoardThemePreset t)
        {
            bool sel = (_filterMode == mode);
            Button b = new Button
            {
                Content = label,
                Padding = new Thickness(9, 4, 9, 4),
                Margin = new Thickness(0, 0, 5, 0),
                FontSize = 11.5,
                Style = UiStyles.CreatePillButtonStyle(
                    sel ? UiStyles.Brush(t.AccentHex) : UiStyles.Brush(t.CardBg),
                    sel ? UiStyles.Brush(t.AccentHex) : UiStyles.Brush(t.CardHoverBg),
                    sel ? Brushes.White : UiStyles.Brush(t.PrimaryText),
                    sel ? null : UiStyles.Brush(t.BorderHex),
                    8)
            };
            b.Click += delegate { _filterMode = mode; RefreshCalendar(); };
            _filterPanel.Children.Add(b);
        }

        private List<NoteItem> GetNotesForDate(DateTime date)
        {
            List<NoteItem> list = new List<NoteItem>();
            for (int i = 0; i < _store.Notes.Count; i++)
            {
                NoteItem n = _store.Notes[i];
                if (n.IsDeleted || n.IsLinkedDoc) continue;

                if (_filterMode == CalFilterMode.CompletedOnly)
                {
                    if (!n.IsCompleted) continue;
                    DateTime cdt;
                    if (!string.IsNullOrEmpty(n.CompletedAtIso) && DateTime.TryParse(n.CompletedAtIso, out cdt))
                    {
                        if (cdt.Date == date.Date) list.Add(n);
                    }
                    else if (!string.IsNullOrEmpty(n.UpdatedAtIso) && DateTime.TryParse(n.UpdatedAtIso, out cdt) && cdt.Date == date.Date)
                    {
                        list.Add(n);
                    }
                    continue;
                }

                DateTime? rt = n.GetReminderTime();
                if (_filterMode == CalFilterMode.RemindersOnly)
                {
                    if (rt.HasValue && MatchesReminderDate(rt.Value, n.GetRepeatMode(), date))
                    {
                        list.Add(n);
                    }
                    continue;
                }

                // All mode: match by reminder date OR created date
                bool matched = false;
                if (rt.HasValue && MatchesReminderDate(rt.Value, n.GetRepeatMode(), date))
                {
                    matched = true;
                }
                else if (!rt.HasValue && !string.IsNullOrEmpty(n.CreatedAtIso))
                {
                    DateTime cdt;
                    if (DateTime.TryParse(n.CreatedAtIso, out cdt) && cdt.Date == date.Date)
                    {
                        matched = true;
                    }
                }
                if (matched) list.Add(n);
            }
            return list;
        }

        private bool MatchesReminderDate(DateTime remTime, ReminderRepeatMode rep, DateTime targetDate)
        {
            if (remTime.Date == targetDate.Date) return true;
            if (targetDate.Date < remTime.Date) return false;
            if (rep == ReminderRepeatMode.Daily) return true;
            if (rep == ReminderRepeatMode.Weekly) return remTime.DayOfWeek == targetDate.DayOfWeek;
            if (rep == ReminderRepeatMode.Monthly)
            {
                int expectedDay = Math.Min(remTime.Day, DateTime.DaysInMonth(targetDate.Year, targetDate.Month));
                return targetDate.Day == expectedDay;
            }
            return false;
        }

        private void BuildMonthGrid(BoardThemePreset t)
        {
            _daysGrid.Children.Clear();
            DateTime firstOfMonth = new DateTime(_viewYear, _viewMonth, 1);
            int offset = ((int)firstOfMonth.DayOfWeek + 6) % 7; // Monday = 0 .. Sunday = 6
            DateTime startDate = firstOfMonth.AddDays(-offset);
            DateTime today = DateTime.Today;

            for (int i = 0; i < 42; i++)
            {
                DateTime day = startDate.AddDays(i);
                bool inCurrentMonth = (day.Month == _viewMonth);
                bool isToday = (day.Date == today);
                bool isSelected = (day.Date == _selectedDate.Date);
                List<NoteItem> dayNotes = GetNotesForDate(day);

                double bgAlpha = GetBgAlpha();
                Border cell = new Border
                {
                    CornerRadius = new CornerRadius(8),
                    Margin = new Thickness(2.5),
                    Padding = new Thickness(5, 4, 5, 4),
                    Cursor = Cursors.Hand,
                    BorderThickness = new Thickness(isSelected ? 1.8 : 1),
                    BorderBrush = isSelected
                        ? UiStyles.Brush(t.AccentHex)
                        : (isToday ? UiStyles.Brush("#F59E0B") : UiStyles.BrushWithAlpha(t.BorderHex, inCurrentMonth ? Math.Min(1.0, bgAlpha + 0.1) : 0.30)),
                    Background = isSelected
                        ? UiStyles.BrushWithAlpha(t.CardHoverBg, Math.Min(1.0, bgAlpha + 0.08))
                        : UiStyles.BrushWithAlpha(t.CardBg, inCurrentMonth ? bgAlpha : bgAlpha * 0.45)
                };

                StackPanel sp = new StackPanel();

                // Top row: Solar day + Lunar / Festival
                DockPanel numRow = new DockPanel { Margin = new Thickness(0, 0, 0, 2) };
                bool isFest;
                string lunar = LunarHelper.GetLunarLabel(day, out isFest);
                TextBlock lunarTb = new TextBlock
                {
                    Text = lunar,
                    FontSize = 9.5,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = isFest
                        ? UiStyles.Brush("#DC2626")
                        : UiStyles.BrushWithAlpha(t.SecondaryText, inCurrentMonth ? 0.85 : 0.45)
                };
                DockPanel.SetDock(lunarTb, Dock.Right);
                numRow.Children.Add(lunarTb);

                StackPanel dayLeft = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                TextBlock dayNum = new TextBlock
                {
                    Text = day.Day.ToString(),
                    FontSize = 13,
                    FontWeight = (isToday || isSelected) ? FontWeights.Bold : FontWeights.SemiBold,
                    Foreground = isToday
                        ? UiStyles.Brush("#D97706")
                        : UiStyles.BrushWithAlpha(t.PrimaryText, inCurrentMonth ? 1.0 : 0.38)
                };
                dayLeft.Children.Add(dayNum);

                if (isToday)
                {
                    Border todayTag = new Border
                    {
                        Background = UiStyles.Brush("#D97706"),
                        CornerRadius = new CornerRadius(4),
                        Padding = new Thickness(3, 0, 3, 0),
                        Margin = new Thickness(3, 0, 0, 0),
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    todayTag.Child = new TextBlock { Text = "今", FontSize = 9, Foreground = Brushes.White, FontWeight = FontWeights.Bold };
                    dayLeft.Children.Add(todayTag);
                }

                numRow.Children.Add(dayLeft);
                sp.Children.Add(numRow);

                // Show up to 2 compact event pills inside the day cell (Jingyeqian style!)
                int maxShow = Math.Min(2, dayNotes.Count);
                for (int k = 0; k < maxShow; k++)
                {
                    NoteItem n = dayNotes[k];
                    NoteColorPreset cp = NoteColorPreset.GetById(n.ColorId);
                    Border tag = new Border
                    {
                        Background = UiStyles.BrushWithAlpha(cp.HeaderHex, n.IsCompleted ? 0.45 : 0.90),
                        CornerRadius = new CornerRadius(4),
                        Padding = new Thickness(4, 1, 4, 1),
                        Margin = new Thickness(0, 1.5, 0, 0)
                    };
                    string prefix = n.GetReminderTime().HasValue ? "⏰" : "";
                    tag.Child = new TextBlock
                    {
                        Text = prefix + n.GetDisplaySnippet(),
                        FontSize = 9.5,
                        Foreground = UiStyles.Brush("#1F2937"),
                        TextTrimming = TextTrimming.CharacterEllipsis,
                        TextDecorations = n.IsCompleted ? TextDecorations.Strikethrough : null
                    };
                    sp.Children.Add(tag);
                }
                if (dayNotes.Count > 2)
                {
                    sp.Children.Add(new TextBlock
                    {
                        Text = "+" + (dayNotes.Count - 2) + " 条",
                        FontSize = 9,
                        Foreground = UiStyles.Brush(t.AccentHex),
                        FontWeight = FontWeights.SemiBold,
                        Margin = new Thickness(2, 1, 0, 0)
                    });
                }

                cell.Child = sp;
                DateTime capturedDay = day;
                cell.MouseLeftButtonUp += delegate
                {
                    _selectedDate = capturedDay;
                    if (capturedDay.Month != _viewMonth || capturedDay.Year != _viewYear)
                    {
                        _viewYear = capturedDay.Year;
                        _viewMonth = capturedDay.Month;
                    }
                    RefreshCalendar();
                };

                _daysGrid.Children.Add(cell);
            }
        }

        private void BuildSelectedDayList(BoardThemePreset t)
        {
            string[] weekCn = { "星期日", "星期一", "星期二", "星期三", "星期四", "星期五", "星期六" };
            bool isFest;
            string lunar = LunarHelper.GetLunarLabel(_selectedDate, out isFest);
            _selectedDateHeader.Text = string.Format("{0}月{1}日 {2}", _selectedDate.Month, _selectedDate.Day, weekCn[(int)_selectedDate.DayOfWeek]);
            _selectedLunarHeader.Text = "农历 " + lunar + (_selectedDate.Date == DateTime.Today ? " · 今天" : "");

            _dayNotesPanel.Children.Clear();
            List<NoteItem> items = GetNotesForDate(_selectedDate);

            if (items.Count == 0)
            {
                _dayNotesPanel.Children.Add(new TextBlock
                {
                    Text = "这一天暂无安排\n在下方输入框可直接为这天添加提醒或便签",
                    FontSize = 12,
                    Foreground = UiStyles.Brush(t.SecondaryText),
                    TextWrapping = TextWrapping.Wrap,
                    TextAlignment = TextAlignment.Center,
                    Margin = new Thickness(8, 40, 8, 0)
                });
                return;
            }

            for (int i = 0; i < items.Count; i++)
            {
                NoteItem n = items[i];
                NoteColorPreset cp = NoteColorPreset.GetById(n.ColorId);

                double bgAlpha = GetBgAlpha();
                Border card = new Border
                {
                    Background = UiStyles.BrushWithAlpha(t.WindowBg, bgAlpha),
                    BorderBrush = UiStyles.BrushWithAlpha(t.BorderHex, Math.Min(1.0, bgAlpha + 0.15)),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(9),
                    Padding = new Thickness(8, 7, 8, 7),
                    Margin = new Thickness(0, 0, 0, 7),
                    Cursor = Cursors.Hand
                };
                card.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
                {
                    if (e.ClickCount == 2) _controller.OpenStandaloneNote(n.Id);
                };

                DockPanel dk = new DockPanel();
                Border stripe = new Border
                {
                    Width = 4,
                    CornerRadius = new CornerRadius(2),
                    Background = UiStyles.Brush(cp.HeaderHex),
                    Margin = new Thickness(0, 1, 7, 1)
                };
                DockPanel.SetDock(stripe, Dock.Left);
                dk.Children.Add(stripe);

                Button chk = new Button
                {
                    Content = n.IsCompleted ? "✔" : "",
                    Width = 17,
                    Height = 17,
                    FontSize = 9.5,
                    Margin = new Thickness(0, 2, 7, 0),
                    VerticalAlignment = VerticalAlignment.Top,
                    Style = UiStyles.CreatePillButtonStyle(
                        n.IsCompleted ? UiStyles.Brush("#10B981") : Brushes.Transparent,
                        n.IsCompleted ? UiStyles.Brush("#059669") : UiStyles.Brush(t.InputBg),
                        Brushes.White,
                        n.IsCompleted ? null : UiStyles.Brush(t.SecondaryText),
                        8.5)
                };
                chk.Click += delegate
                {
                    _controller.ToggleCompleteNote(n.Id);
                    RefreshCalendar();
                };
                DockPanel.SetDock(chk, Dock.Left);
                dk.Children.Add(chk);

                StackPanel btns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
                DockPanel.SetDock(btns, Dock.Right);

                Button openBtn = new Button
                {
                    Content = "🗗",
                    ToolTip = "打开独立便签",
                    Width = 22,
                    Height = 22,
                    FontSize = 11,
                    Foreground = UiStyles.Brush(t.SecondaryText),
                    Style = UiStyles.CreateIconButtonStyle(6)
                };
                openBtn.Click += delegate { _controller.OpenStandaloneNote(n.Id); };
                btns.Children.Add(openBtn);
                dk.Children.Add(btns);

                StackPanel info = new StackPanel();
                info.Children.Add(new TextBlock
                {
                    Text = n.GetDisplaySnippet(),
                    FontSize = 12.5,
                    FontWeight = FontWeights.Medium,
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = n.IsCompleted ? UiStyles.Brush(t.SecondaryText) : UiStyles.Brush(t.PrimaryText),
                    TextDecorations = n.IsCompleted ? TextDecorations.Strikethrough : null
                });

                DateTime? rt = n.GetReminderTime();
                string metaStr = "[" + (n.Category ?? "日常") + "]";
                if (rt.HasValue)
                {
                    metaStr += "  ⏰ " + rt.Value.ToString("HH:mm");
                    string rep = n.GetRepeatLabel();
                    if (!string.IsNullOrEmpty(rep)) metaStr += " · " + rep;
                }
                info.Children.Add(new TextBlock
                {
                    Text = metaStr,
                    FontSize = 10.5,
                    Foreground = rt.HasValue ? UiStyles.Brush("#D97706") : UiStyles.Brush(t.SecondaryText),
                    Margin = new Thickness(0, 3, 0, 0)
                });
                dk.Children.Add(info);

                card.Child = dk;
                _dayNotesPanel.Children.Add(card);
            }
        }

        private void CommitDateQuickAdd()
        {
            string text = (_quickAddBox.Text ?? "").Trim();
            if (string.IsNullOrEmpty(text)) return;

            DateTime? reminder = null;
            if (_withReminderCheck.IsChecked == true)
            {
                int h = Math.Max(0, _quickHourCombo.SelectedIndex);
                int m = Math.Max(0, _quickMinCombo.SelectedIndex) * 5;
                reminder = new DateTime(_selectedDate.Year, _selectedDate.Month, _selectedDate.Day, h, m, 0);
            }

            _controller.QuickAddNoteWithDate(text, "日常", _selectedDate, reminder);
            _quickAddBox.Text = "";
            RefreshCalendar();
        }

        public void BringToFront()
        {
            RefreshCalendar();
            if (!IsVisible) Show();
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            bool wasTop = Topmost;
            Topmost = true;
            Activate();
            Topmost = wasTop;
        }

        public void ForceClose()
        {
            _allowClose = true;
            Close();
        }
    }
}
