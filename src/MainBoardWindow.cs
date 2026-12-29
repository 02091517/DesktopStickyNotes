using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;

namespace DesktopStickyNotes
{
    public class MainBoardWindow : Window
    {
        private enum DockSide { None, Left, Right, Top }
        private enum BoardSection { Notes, Todos }
        private enum BoardView { Notes, Todo, Active, Completed, Timeline, Trash }

        private readonly AppController _controller;
        private readonly AppDataStore _store;

        private Border _outerBorder;
        private Border _headerBorder;
        private Border _brandBadge;
        private TextBlock _titleText;
        private TextBlock _dateSubText;
        private Border _headerDivider;
        private Border _sectionSwitchBorder;
        private Button _secNotesBtn;
        private Button _secTodosBtn;
        private Border _searchContainer;
        private TextBox _searchBox;
        private TextBlock _searchPlaceholder;
        private Border _quickAddBorder;
        private TextBox _quickAddBox;
        private TextBlock _quickAddPlaceholder;
        private WrapPanel _categoryPanel;
        private StackPanel _viewTabsPanel;
        private Border _undoBanner;
        private TextBlock _undoText;
        private StackPanel _listPanel;
        private TextBlock _footerStatus;

        private Button _searchBtn;
        private Button _calBtn;
        private Button _pinBtn;
        private Button _dockBtn;
        private Button _themeBtn;
        private Button _toolsBtn;
        private Button _closeBtn;
        private Popup _themePopup;
        private Popup _toolsPopup;
        private Slider _opacitySlider;
        private TextBlock _opacityLabel;
        private ComboBox _boardFontCombo;
        private TextBlock _boardFontSizeLabel;
        private CheckBox _boardBoldCheck;
        private CheckBox _autoStartCheck;

        private string _selectedCategory = "全部";
        private Point _catDragStart;
        private string _catDragPending;
        private Button _catDragChip;
        private bool _isDraggingCat;
        private bool _catOrderChanged;
        private bool _suppressNextCatClick;

        private Point _cardDragStart;
        private NoteItem _cardDragNote;
        private Border _cardDragBorder;
        private bool _isDraggingCard;
        private bool _cardOrderChanged;
        private bool _suppressNextCardDblClick;

        private BoardSection _currentSection = BoardSection.Notes;
        private BoardView _currentView = BoardView.Notes;
        private bool _isLoading;
        private bool _allowClose;
        private HwndSource _hwndSource;
        private DispatcherTimer _geomSaveTimer;

        public MainBoardWindow(AppController controller, AppDataStore store)
        {
            _controller = controller;
            _store = store;

            _geomSaveTimer = new DispatcherTimer();
            _geomSaveTimer.Interval = TimeSpan.FromMilliseconds(450);
            _geomSaveTimer.Tick += delegate
            {
                _geomSaveTimer.Stop();
                _controller.SaveStore();
            };

            ConfigureWindow();
            BuildUI();
            ApplyTheme();
            ApplyOpacity();
            UpdateDockButtonUI();
            RefreshAll();
        }

        protected override AutomationPeer OnCreateAutomationPeer()
        {
            return new SafeWindowAutomationPeer(this);
        }

        private void ConfigureWindow()
        {
            Title = "桌面便签";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            ResizeMode = ResizeMode.NoResize;
            MinWidth = 310;
            MinHeight = 400;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            TextOptions.SetTextRenderingMode(this, TextRenderingMode.ClearType);

            double waLeft = SystemParameters.WorkArea.Left;
            double waTop = SystemParameters.WorkArea.Top;
            double waW = SystemParameters.WorkArea.Width;
            double waH = SystemParameters.WorkArea.Height;

            double w = Math.Max(310, _store.BoardWidth);
            double h = Math.Max(400, _store.BoardHeight);
            double x = _store.BoardLeft;
            double y = _store.BoardTop;

            if (x < waLeft || x > waLeft + waW - 80)
                x = waLeft + Math.Max(40, waW - w - 36);
            if (y < waTop || y > waTop + waH - 80)
                y = waTop + 60;

            Left = x;
            Top = y;
            Width = w;
            Height = h;

            SourceInitialized += OnSourceInitialized;
            LocationChanged += OnGeometryChanged;
            SizeChanged += OnGeometryChanged;
            Deactivated += delegate
            {
                EndCategoryDrag();
                EndCardDrag();
                if (_themePopup != null) _themePopup.IsOpen = false;
                if (_toolsPopup != null) _toolsPopup.IsOpen = false;
                if (Mouse.Captured != null) Mouse.Capture(null);
            };
            PreviewMouseMove += delegate(object s, MouseEventArgs e)
            {
                OnWindowPreviewMouseMoveForCatDrag(s, e);
                OnWindowPreviewMouseMoveForCardDrag(s, e);
            };
            PreviewMouseLeftButtonUp += delegate
            {
                EndCategoryDrag();
                EndCardDrag();
            };
            Closing += OnWindowClosing;
        }

        private void OnSourceInitialized(object sender, EventArgs e)
        {
            Win32Interop.HideFromAltTab(this);
            _hwndSource = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
            if (_hwndSource != null) _hwndSource.AddHook(WndProc);
            ApplyLayerMode();
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == Win32Interop.WM_WINDOWPOSCHANGING && GetLayerMode() == NoteLayerMode.DesktopPinned)
            {
                Win32Interop.WINDOWPOS pos = (Win32Interop.WINDOWPOS)Marshal.PtrToStructure(lParam, typeof(Win32Interop.WINDOWPOS));
                pos.hwndInsertAfter = Win32Interop.HWND_BOTTOM;
                pos.flags &= ~Win32Interop.SWP_NOZORDER;
                Marshal.StructureToPtr(pos, lParam, true);
            }
            return IntPtr.Zero;
        }

        private NoteLayerMode GetLayerMode()
        {
            if (_store.BoardLayerMode == (int)NoteLayerMode.Topmost) return NoteLayerMode.Topmost;
            if (_store.BoardLayerMode == (int)NoteLayerMode.DesktopPinned) return NoteLayerMode.DesktopPinned;
            return NoteLayerMode.Normal;
        }

        private void BuildUI()
        {
            Resources.Add(typeof(ScrollBar), UiStyles.CreateThinScrollBarStyle());

            Grid rootWrapper = new Grid { Margin = new Thickness(12) };

            // Separate shadow layer behind content so DropShadowEffect never disables ClearType on text
            Border shadowLayer = new Border
            {
                CornerRadius = new CornerRadius(16),
                Background = UiStyles.Brush(1, 0, 0, 0),
                IsHitTestVisible = false,
                Effect = new DropShadowEffect
                {
                    Color = Colors.Black,
                    BlurRadius = 18,
                    ShadowDepth = 3,
                    Opacity = 0.18
                }
            };
            rootWrapper.Children.Add(shadowLayer);

            _outerBorder = new Border
            {
                CornerRadius = new CornerRadius(16),
                BorderThickness = new Thickness(1)
            };

            Grid mainGrid = new Grid();
            mainGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(58) }); // 0: Balanced Spacious Header
            mainGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });   // 1: Top 2-Mode Switch (笔记便签 / 待办事项)
            mainGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });   // 2: Search (collapsible)
            mainGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });   // 3: Quick Add
            mainGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });   // 4: Categories
            mainGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });   // 5: Sub-tabs
            mainGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });   // 6: Undo banner
            mainGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // 7: List
            mainGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(28) }); // 8: Footer

            // 1. Executive Minimalist Header (Custom Vector Brand Lockup + Crisp Anti-Aliased Vector Icons)
            _headerBorder = new Border
            {
                CornerRadius = new CornerRadius(15, 15, 0, 0),
                BorderThickness = new Thickness(0, 0, 0, 1),
                Cursor = Cursors.SizeAll
            };
            _headerBorder.MouseLeftButtonDown += OnHeaderMouseDown;

            DockPanel headerDock = new DockPanel { Margin = new Thickness(15, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };

            StackPanel rightBtns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(rightBtns, Dock.Right);

            // Original 7 recognizable symbols redrawn as crisp HD 20x20 vector paths (zero jagged pixels)
            _searchBtn = CreateVectorHeaderBtn(
                "M 8.5,2.2 A 6.3,6.3 0 1 0 8.5,14.8 A 6.3,6.3 0 1 0 8.5,2.2 M 13.2,13.2 L 17.8,17.8",
                "搜索便签 (Ctrl+Alt+F)", OnToggleSearch, false);
            _calBtn = CreateVectorHeaderBtn(
                "M 2.5,5.2 C 2.5,3.9 3.5,3 4.8,3 L 15.2,3 C 16.5,3 17.5,3.9 17.5,5.2 L 17.5,15.2 C 17.5,16.5 16.5,17.5 15.2,17.5 L 4.8,17.5 C 3.5,17.5 2.5,16.5 2.5,15.2 Z M 6.2,1.5 L 6.2,4.4 M 13.8,1.5 L 13.8,4.4 M 2.5,7.6 L 17.5,7.6 M 6.5,11 L 8.2,11 M 11.8,11 L 13.5,11 M 6.5,14.2 L 8.2,14.2 M 11.8,14.2 L 13.5,14.2",
                "打开日历月视图（农历/日程）", delegate { _controller.ShowCalendarWindow(); }, false);
            _themeBtn = CreateVectorHeaderBtn(
                "M 10,2.2 C 5.5,2.2 2.2,5.6 2.2,10 C 2.2,14.4 5.6,17.8 10,17.8 C 11.5,17.8 12.6,16.8 12.6,15.5 C 12.6,14.8 12.3,14.3 12.3,13.8 C 12.3,13 13,12.4 13.8,12.4 L 15.2,12.4 C 16.8,12.4 17.8,11.2 17.8,9.6 C 17.8,5.4 14.3,2.2 10,2.2 Z M 6.4,8.6 A 0.7,0.7 0 1 0 6.4,10 A 0.7,0.7 0 1 0 6.4,8.6 M 8.8,5.6 A 0.7,0.7 0 1 0 8.8,7 A 0.7,0.7 0 1 0 8.8,5.6 M 12.5,5.9 A 0.7,0.7 0 1 0 12.5,7.3 A 0.7,0.7 0 1 0 12.5,5.9 M 14.4,8.8 A 0.7,0.7 0 1 0 14.4,10.2 A 0.7,0.7 0 1 0 14.4,8.8",
                "切换皮肤、字体与透明度", OnToggleThemePopup, false);
            _pinBtn = CreateVectorHeaderBtn(
                "M 10,2.2 A 4,4 0 1 0 10,10.2 A 4,4 0 1 0 10,2.2 M 10,10.2 L 10,17.8",
                "切换层级：普通 / 置顶 / 嵌入桌面", OnCycleLayerMode, false);
            _dockBtn = CreateVectorHeaderBtn(
                "M 7.2,4.2 L 13.2,10 L 7.2,15.8",
                "收回至边缘胶囊队列（也可拖到屏幕边缘松手收回）", OnTuckNowClick, false);
            _toolsBtn = CreateVectorHeaderBtn(
                "M 10,6.6 A 3.4,3.4 0 1 0 10,13.4 A 3.4,3.4 0 1 0 10,6.6 M 10,2 L 10,4.2 M 10,15.8 L 10,18 M 2,10 L 4.2,10 M 15.8,10 L 18,10 M 4.3,4.3 L 5.9,5.9 M 14.1,14.1 L 15.7,15.7 M 15.7,4.3 L 14.1,5.9 M 5.9,14.1 L 4.3,15.7 M 10,4.2 A 5.8,5.8 0 1 0 10,15.8 A 5.8,5.8 0 1 0 10,4.2",
                "备份、导出、开机自启与快捷键", OnToggleToolsPopup, false);

            _headerDivider = new Border
            {
                Width = 1,
                Height = 14,
                Margin = new Thickness(5, 0, 5, 0),
                VerticalAlignment = VerticalAlignment.Center
            };

            _closeBtn = CreateVectorHeaderBtn(
                "M 4.6,4.6 L 15.4,15.4 M 15.4,4.6 L 4.6,15.4",
                "收起主面板（保留托盘与胶囊）", delegate { _controller.TuckMainBoardIntoQueue(EdgeDockSide.None); }, true);

            rightBtns.Children.Add(_searchBtn);
            rightBtns.Children.Add(_calBtn);
            rightBtns.Children.Add(_themeBtn);
            rightBtns.Children.Add(_pinBtn);
            rightBtns.Children.Add(_dockBtn);
            rightBtns.Children.Add(_toolsBtn);
            rightBtns.Children.Add(_headerDivider);
            rightBtns.Children.Add(_closeBtn);
            headerDock.Children.Add(rightBtns);

            // Left Brand Lockup: Generous Geometric Vector Mark + Grand Title + Subtle Date Caption
            StackPanel titlePanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

            _brandBadge = new Border
            {
                Width = 26,
                Height = 26,
                CornerRadius = new CornerRadius(7.5),
                Margin = new Thickness(0, 0, 9, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new Viewbox
                {
                    Width = 14,
                    Height = 14,
                    Child = new Canvas
                    {
                        Width = 16,
                        Height = 16,
                        Children =
                        {
                            new Path
                            {
                                Data = Geometry.Parse("M 3,2.5 L 13,2.5 C 13.6,2.5 14,2.9 14,3.5 L 14,10.2 L 10.2,14 L 3,14 C 2.4,14 2,13.6 2,13 L 2,3.5 C 2,2.9 2.4,2.5 3,2.5 Z M 9.8,14 L 9.8,10.4 C 9.8,10.1 10.1,9.8 10.4,9.8 L 14,9.8 M 5,6.2 L 11,6.2 M 5,9.2 L 8.2,9.2"),
                                Stroke = Brushes.White,
                                StrokeThickness = 1.6,
                                StrokeStartLineCap = PenLineCap.Round,
                                StrokeEndLineCap = PenLineCap.Round,
                                StrokeLineJoin = PenLineJoin.Round
                            }
                        }
                    }
                }
            };
            titlePanel.Children.Add(_brandBadge);

            _titleText = new TextBlock
            {
                Text = "桌面便签",
                FontSize = 15.5,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center
            };
            titlePanel.Children.Add(_titleText);

            DateTime today = DateTime.Now;
            _dateSubText = new TextBlock
            {
                Text = string.Format("{0}/{1}", today.Month, today.Day),
                FontSize = 11,
                FontWeight = FontWeights.Medium,
                Opacity = 0.55,
                Margin = new Thickness(6, 2, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            titlePanel.Children.Add(_dateSubText);

            headerDock.Children.Add(titlePanel);
            _headerBorder.Child = headerDock;
            Grid.SetRow(_headerBorder, 0);
            mainGrid.Children.Add(_headerBorder);

            // 1.5 Top-Level 2-Mode Workspace Switcher (笔记便签 | 待办事项) - sleek compact bar
            _sectionSwitchBorder = new Border
            {
                CornerRadius = new CornerRadius(8),
                Margin = new Thickness(12, 6, 12, 0),
                Padding = new Thickness(2)
            };
            Grid secSwitchGrid = new Grid();
            secSwitchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            secSwitchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _secNotesBtn = new Button
            {
                Content = "📝 笔记便签",
                Height = 24,
                FontSize = 11.5,
                Margin = new Thickness(0, 0, 1.5, 0),
                ToolTip = "切换到「笔记便签」板块（独立管理笔记分类与内容）"
            };
            _secNotesBtn.Click += delegate
            {
                if (_currentSection != BoardSection.Notes || _currentView != BoardView.Notes)
                {
                    _currentSection = BoardSection.Notes;
                    _selectedCategory = "全部";
                    _currentView = BoardView.Notes;
                    RefreshAll();
                }
            };
            Grid.SetColumn(_secNotesBtn, 0);
            secSwitchGrid.Children.Add(_secNotesBtn);

            _secTodosBtn = new Button
            {
                Content = "✅ 待办事项",
                Height = 24,
                FontSize = 11.5,
                Margin = new Thickness(1.5, 0, 0, 0),
                ToolTip = "切换到「待办事项」板块（管理待办/进行中/已完成任务）"
            };
            _secTodosBtn.Click += delegate
            {
                if (_currentSection != BoardSection.Todos || _currentView == BoardView.Notes)
                {
                    _currentSection = BoardSection.Todos;
                    _selectedCategory = "全部";
                    if (_currentView == BoardView.Notes || _currentView == BoardView.Trash)
                        _currentView = BoardView.Todo;
                    RefreshAll();
                }
            };
            Grid.SetColumn(_secTodosBtn, 1);
            secSwitchGrid.Children.Add(_secTodosBtn);

            _sectionSwitchBorder.Child = secSwitchGrid;
            Grid.SetRow(_sectionSwitchBorder, 1);
            mainGrid.Children.Add(_sectionSwitchBorder);

            // 2. Collapsible Search Box
            _searchContainer = new Border
            {
                CornerRadius = new CornerRadius(10),
                Margin = new Thickness(12, 8, 12, 0),
                Padding = new Thickness(10, 4, 10, 4),
                Visibility = Visibility.Collapsed
            };
            Grid searchGrid = new Grid();
            _searchBox = new TextBox
            {
                Height = 26,
                BorderThickness = new Thickness(0),
                Background = Brushes.Transparent,
                FontSize = 12.5,
                VerticalContentAlignment = VerticalAlignment.Center
            };
            _searchBox.TextChanged += delegate
            {
                _searchPlaceholder.Visibility = string.IsNullOrEmpty(_searchBox.Text) ? Visibility.Visible : Visibility.Collapsed;
                RefreshList();
            };
            _searchPlaceholder = new TextBlock
            {
                Text = "输入关键词实时搜索...",
                FontSize = 12,
                IsHitTestVisible = false,
                VerticalAlignment = VerticalAlignment.Center
            };
            searchGrid.Children.Add(_searchBox);
            searchGrid.Children.Add(_searchPlaceholder);
            _searchContainer.Child = searchGrid;
            Grid.SetRow(_searchContainer, 2);
            mainGrid.Children.Add(_searchContainer);

            // 3. Quick-Add Bar (compact sleek input)
            _quickAddBorder = new Border
            {
                CornerRadius = new CornerRadius(9),
                Margin = new Thickness(12, 5, 12, 5),
                Padding = new Thickness(9, 3, 5, 3)
            };
            DockPanel qaDock = new DockPanel();
            StackPanel qaBtns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(qaBtns, Dock.Right);

            Button addBtn = new Button
            {
                Content = "＋",
                ToolTip = "添加便签 (Enter)",
                Width = 22,
                Height = 22,
                FontSize = 12.5,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(4, 0, 2, 0),
                Style = UiStyles.CreatePillButtonStyle(UiStyles.Brush("#D97706"), UiStyles.Brush("#B45309"), Brushes.White, null, 6)
            };
            addBtn.Click += delegate { CommitQuickAdd(); };

            Button popNewBtn = new Button
            {
                Content = "🗗",
                ToolTip = "新建独立贴纸窗口（支持富文本/加粗/贴图）",
                Width = 22,
                Height = 22,
                FontSize = 11,
                Margin = new Thickness(2, 0, 0, 0),
                Style = UiStyles.CreateIconButtonStyle(6)
            };
            popNewBtn.Click += delegate
            {
                string cat;
                if (_currentSection == BoardSection.Notes)
                {
                    cat = (_selectedCategory != "全部" && _controller.IsNoteOnlyCategory(_selectedCategory))
                        ? _selectedCategory
                        : (_controller.GetFirstNoteOnlyCategory() ?? "日常笔记");
                    _controller.EnsureCategoryExists(cat);
                    _controller.SetCategoryNoteOnly(cat, true);
                }
                else
                {
                    cat = _selectedCategory == "全部" ? _controller.GetFirstTodoCategory() : _selectedCategory;
                }
                _controller.CreateNewNote(null, null, cat, null, true);
                RefreshAll();
            };
            qaBtns.Children.Add(addBtn);
            qaBtns.Children.Add(popNewBtn);
            qaDock.Children.Add(qaBtns);

            Grid qaInputGrid = new Grid();
            _quickAddBox = new TextBox
            {
                Height = 22,
                BorderThickness = new Thickness(0),
                Background = Brushes.Transparent,
                FontSize = 12,
                VerticalContentAlignment = VerticalAlignment.Center
            };
            _quickAddBox.TextChanged += delegate
            {
                _quickAddPlaceholder.Visibility = string.IsNullOrEmpty(_quickAddBox.Text) ? Visibility.Visible : Visibility.Collapsed;
            };
            _quickAddBox.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Enter)
                {
                    CommitQuickAdd();
                    e.Handled = true;
                }
            };
            _quickAddPlaceholder = new TextBlock
            {
                Text = "记一条新笔记，回车快速保存...",
                FontSize = 11.5,
                IsHitTestVisible = false,
                VerticalAlignment = VerticalAlignment.Center
            };
            qaInputGrid.Children.Add(_quickAddBox);
            qaInputGrid.Children.Add(_quickAddPlaceholder);
            qaDock.Children.Add(qaInputGrid);
            _quickAddBorder.Child = qaDock;
            Grid.SetRow(_quickAddBorder, 3);
            mainGrid.Children.Add(_quickAddBorder);

            // 4. Category Pills
            _categoryPanel = new WrapPanel { Margin = new Thickness(12, 2, 12, 4) };
            Grid.SetRow(_categoryPanel, 4);
            mainGrid.Children.Add(_categoryPanel);

            // 5. Sub-tabs (Section-scoped)
            _viewTabsPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(12, 2, 12, 6)
            };
            Grid.SetRow(_viewTabsPanel, 5);
            mainGrid.Children.Add(_viewTabsPanel);

            // 6. Undo Delete Banner
            _undoBanner = new Border
            {
                Background = UiStyles.Brush("#FEF3C7"),
                BorderBrush = UiStyles.Brush("#FCD34D"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(10, 5, 8, 5),
                Margin = new Thickness(12, 0, 12, 6),
                Visibility = Visibility.Collapsed
            };
            DockPanel undoDock = new DockPanel();
            Button undoBtn = new Button
            {
                Content = "撤销",
                Padding = new Thickness(9, 2, 9, 2),
                FontSize = 11.5,
                Style = UiStyles.CreatePillButtonStyle(UiStyles.Brush("#D97706"), UiStyles.Brush("#B45309"), Brushes.White, null, 6)
            };
            undoBtn.Click += delegate { _controller.UndoLastDelete(); RefreshAll(); };
            DockPanel.SetDock(undoBtn, Dock.Right);
            undoDock.Children.Add(undoBtn);
            _undoText = new TextBlock { FontSize = 11.5, Foreground = UiStyles.Brush("#92400E"), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            undoDock.Children.Add(_undoText);
            _undoBanner.Child = undoDock;
            Grid.SetRow(_undoBanner, 6);
            mainGrid.Children.Add(_undoBanner);

            // 7. Scrollable List
            ScrollViewer sv = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Margin = new Thickness(10, 0, 6, 4)
            };
            _listPanel = new StackPanel { Margin = new Thickness(2, 0, 6, 8) };
            sv.Content = _listPanel;
            Grid.SetRow(sv, 7);
            mainGrid.Children.Add(sv);

            // 8. Footer
            Border footer = new Border { Padding = new Thickness(14, 0, 14, 4) };
            _footerStatus = new TextBlock
            {
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center
            };
            footer.Child = _footerStatus;
            Grid.SetRow(footer, 8);
            mainGrid.Children.Add(footer);

            _outerBorder.Child = mainGrid;
            rootWrapper.Children.Add(_outerBorder);
            AddResizeThumbs(rootWrapper);

            BuildPopups();
            Content = rootWrapper;
        }

        private void BuildPopups()
        {
            // Theme & Opacity popup
            _themePopup = new Popup
            {
                PlacementTarget = _themeBtn,
                Placement = PlacementMode.Bottom,
                StaysOpen = false,
                AllowsTransparency = true
            };
            Border tBorder = new Border
            {
                Background = Brushes.White,
                BorderBrush = UiStyles.Brush("#E5E7EB"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(12),
                Width = 220,
                Effect = new DropShadowEffect { BlurRadius = 16, ShadowDepth = 4, Opacity = 0.16 }
            };
            StackPanel tStack = new StackPanel();
            tStack.Children.Add(new TextBlock { Text = "主题皮肤", FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = UiStyles.Brush("#1F2937"), Margin = new Thickness(0, 0, 0, 8) });

            WrapPanel skinRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
            for (int i = 0; i < BoardThemePreset.All.Count; i++)
            {
                BoardThemePreset tp = BoardThemePreset.All[i];
                Button sb = new Button
                {
                    Content = tp.Name,
                    Padding = new Thickness(8, 4, 8, 4),
                    Margin = new Thickness(0, 0, 5, 5),
                    FontSize = 11.5,
                    Style = UiStyles.CreatePillButtonStyle(
                        UiStyles.Brush(tp.HeaderBg),
                        UiStyles.Brush(tp.CardHoverBg),
                        UiStyles.Brush(tp.PrimaryText),
                        UiStyles.Brush(tp.BorderHex),
                        8)
                };
                sb.Click += delegate
                {
                    _store.BoardThemeId = tp.Id;
                    _store.BoardTextColorHex = "";
                    ApplyTheme();
                    RefreshAll();
                    _controller.SaveStore();
                };
                skinRow.Children.Add(sb);
            }
            tStack.Children.Add(skinRow);

            DockPanel opHead = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
            _opacityLabel = new TextBlock { Text = "96%", FontSize = 11.5, Foreground = UiStyles.Brush("#6B7280") };
            DockPanel.SetDock(_opacityLabel, Dock.Right);
            opHead.Children.Add(_opacityLabel);
            opHead.Children.Add(new TextBlock { Text = "主面板透明度", FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = UiStyles.Brush("#1F2937") });
            tStack.Children.Add(opHead);

            _opacitySlider = new Slider { Minimum = 0.20, Maximum = 1.0, Value = _store.BoardOpacity, TickFrequency = 0.05, IsSnapToTickEnabled = true, Margin = new Thickness(0, 0, 0, 10) };
            _opacitySlider.ValueChanged += delegate
            {
                if (_isLoading) return;
                _store.BoardOpacity = Math.Round(_opacitySlider.Value, 2);
                ApplyOpacity();
                RefreshList();
                _controller.SaveStore();
            };
            tStack.Children.Add(_opacitySlider);

            // Board Font Family & Size
            tStack.Children.Add(new TextBlock { Text = "字体与字号", FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = UiStyles.Brush("#111827"), Margin = new Thickness(0, 0, 0, 5) });
            DockPanel fontRow = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            StackPanel szBtns = new StackPanel { Orientation = Orientation.Horizontal };
            DockPanel.SetDock(szBtns, Dock.Right);

            Button szDec = new Button
            {
                Content = "A-",
                Padding = new Thickness(6, 2, 6, 2),
                FontSize = 11,
                Style = UiStyles.CreatePillButtonStyle(UiStyles.Brush("#F3F4F6"), UiStyles.Brush("#E5E7EB"), UiStyles.Brush("#111827"), null, 6)
            };
            szDec.Click += delegate { ChangeBoardFontSize(-1); };

            _boardFontSizeLabel = new TextBlock { Text = ((int)_store.BoardFontSize).ToString(), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(5, 0, 5, 0), FontSize = 12, Foreground = UiStyles.Brush("#111827") };

            Button szInc = new Button
            {
                Content = "A+",
                Padding = new Thickness(6, 2, 6, 2),
                FontSize = 11,
                Style = UiStyles.CreatePillButtonStyle(UiStyles.Brush("#F3F4F6"), UiStyles.Brush("#E5E7EB"), UiStyles.Brush("#111827"), null, 6)
            };
            szInc.Click += delegate { ChangeBoardFontSize(1); };

            szBtns.Children.Add(szDec);
            szBtns.Children.Add(_boardFontSizeLabel);
            szBtns.Children.Add(szInc);
            fontRow.Children.Add(szBtns);

            _boardFontCombo = new ComboBox { Height = 25, Margin = new Thickness(0, 0, 6, 0), FontSize = 12 };
            int selFontIdx = 0;
            for (int i = 0; i < BoardThemePreset.FontOptions.Length; i++)
            {
                _boardFontCombo.Items.Add(BoardThemePreset.FontOptions[i][0]);
                if (BoardThemePreset.FontOptions[i][1] == _store.BoardFontFamily) selFontIdx = i;
            }
            _boardFontCombo.SelectedIndex = selFontIdx;
            _boardFontCombo.SelectionChanged += delegate
            {
                if (_isLoading || _boardFontCombo.SelectedIndex < 0) return;
                _store.BoardFontFamily = BoardThemePreset.FontOptions[_boardFontCombo.SelectedIndex][1];
                ApplyTheme();
                RefreshAll();
                _controller.SaveStore();
            };
            fontRow.Children.Add(_boardFontCombo);
            tStack.Children.Add(fontRow);

            _boardBoldCheck = new CheckBox
            {
                Content = "文字加粗更醒目",
                IsChecked = _store.BoardBoldText,
                FontSize = 12,
                Foreground = UiStyles.Brush("#111827"),
                Margin = new Thickness(0, 2, 0, 8),
                Cursor = Cursors.Hand
            };
            _boardBoldCheck.Checked += delegate { _store.BoardBoldText = true; ApplyTheme(); RefreshAll(); _controller.SaveStore(); };
            _boardBoldCheck.Unchecked += delegate { _store.BoardBoldText = false; ApplyTheme(); RefreshAll(); _controller.SaveStore(); };
            tStack.Children.Add(_boardBoldCheck);

            // Deep Text Color Swatches
            tStack.Children.Add(new TextBlock { Text = "字体颜色（加深更清晰）", FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = UiStyles.Brush("#111827"), Margin = new Thickness(0, 0, 0, 5) });
            WrapPanel txtColorRow = new WrapPanel();
            string[][] tcOpts = new string[][]
            {
                new string[] { "", "默认深色", "#1F2937" },
                new string[] { "#000000", "纯黑（最清晰）", "#000000" },
                new string[] { "#0F296B", "深海蓝", "#0F296B" },
                new string[] { "#064E3B", "深墨绿", "#064E3B" },
                new string[] { "#881337", "深酒红", "#881337" },
                new string[] { "#FFFFFF", "纯白（配深色壁纸）", "#FFFFFF" }
            };
            for (int i = 0; i < tcOpts.Length; i++)
            {
                string valHex = tcOpts[i][0];
                string tipName = tcOpts[i][1];
                string previewHex = tcOpts[i][2];
                Button tb = new Button
                {
                    Width = 22,
                    Height = 22,
                    Margin = new Thickness(0, 0, 6, 2),
                    Content = string.IsNullOrEmpty(valHex) ? "自" : "",
                    FontSize = 10,
                    Foreground = Brushes.White,
                    ToolTip = tipName,
                    Style = UiStyles.CreateCircleSwatchStyle(UiStyles.Brush(previewHex), UiStyles.Brush("#9CA3AF"))
                };
                tb.Click += delegate
                {
                    _store.BoardTextColorHex = valHex;
                    ApplyTheme();
                    RefreshAll();
                    _controller.SaveStore();
                };
                txtColorRow.Children.Add(tb);
            }
            tStack.Children.Add(txtColorRow);

            tBorder.Child = tStack;
            _themePopup.Child = tBorder;

            // Tools & Backup popup
            _toolsPopup = new Popup
            {
                PlacementTarget = _toolsBtn,
                Placement = PlacementMode.Bottom,
                StaysOpen = false,
                AllowsTransparency = true
            };
            Border toolBorder = new Border
            {
                Background = Brushes.White,
                BorderBrush = UiStyles.Brush("#E5E7EB"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(12),
                Width = 225,
                Effect = new DropShadowEffect { BlurRadius = 16, ShadowDepth = 4, Opacity = 0.16 }
            };
            StackPanel toolStack = new StackPanel();
            toolStack.Children.Add(MakeMenuBtn("👁 显示全部独立便签", delegate { _toolsPopup.IsOpen = false; _controller.ShowAllPoppedNotes(); }));
            toolStack.Children.Add(MakeMenuBtn("🙈 隐藏全部独立便签", delegate { _toolsPopup.IsOpen = false; _controller.HideAllPoppedNotes(); }));
            toolStack.Children.Add(new Separator { Margin = new Thickness(0, 5, 0, 5) });
            toolStack.Children.Add(MakeMenuBtn("📄 导出全部为文本 (.txt)", delegate { _toolsPopup.IsOpen = false; OnExportText(); }));
            toolStack.Children.Add(MakeMenuBtn("💾 一键完整备份 (.json)", delegate { _toolsPopup.IsOpen = false; OnExportBackup(); }));
            toolStack.Children.Add(MakeMenuBtn("📥 从备份文件恢复", delegate { _toolsPopup.IsOpen = false; OnImportBackup(); }));
            toolStack.Children.Add(new Separator { Margin = new Thickness(0, 5, 0, 5) });

            _autoStartCheck = new CheckBox
            {
                Content = "开机自动启动",
                IsChecked = Win32Interop.IsAutoStartEnabled(),
                Margin = new Thickness(4, 3, 4, 6),
                FontSize = 12,
                Foreground = UiStyles.Brush("#1F2937"),
                Cursor = Cursors.Hand
            };
            _autoStartCheck.Checked += delegate { Win32Interop.SetAutoStart(true); };
            _autoStartCheck.Unchecked += delegate { Win32Interop.SetAutoStart(false); };
            toolStack.Children.Add(_autoStartCheck);

            toolStack.Children.Add(new TextBlock
            {
                Text = "快捷键：\nCtrl+Alt+N 新建独立便签\nCtrl+Alt+H 全部显隐\nCtrl+Alt+F 打开主面板搜索",
                FontSize = 11,
                Foreground = UiStyles.Brush("#6B7280"),
                Margin = new Thickness(4, 2, 4, 0)
            });

            toolBorder.Child = toolStack;
            _toolsPopup.Child = toolBorder;
        }

        private Button MakeMenuBtn(string text, Action onClick)
        {
            Button b = new Button
            {
                Content = text,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(8, 6, 8, 6),
                Margin = new Thickness(0, 1, 0, 1),
                FontSize = 12,
                Style = UiStyles.CreatePillButtonStyle(Brushes.Transparent, UiStyles.Brush("#F3F4F6"), UiStyles.Brush("#1F2937"), null, 7)
            };
            b.Click += delegate { onClick(); };
            return b;
        }

        private Button CreateVectorHeaderBtn(string pathData, string tip, RoutedEventHandler handler, bool isDangerHover)
        {
            Path iconPath = new Path
            {
                Data = Geometry.Parse(pathData),
                StrokeThickness = 1.65,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                SnapsToDevicePixels = false
            };
            iconPath.SetBinding(Path.StrokeProperty, new System.Windows.Data.Binding("Foreground")
            {
                RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(Button), 1)
            });

            Canvas cv = new Canvas { Width = 20, Height = 20 };
            cv.Children.Add(iconPath);
            Viewbox vb = new Viewbox { Width = 15.5, Height = 15.5, Child = cv };

            Button b = new Button
            {
                Content = vb,
                ToolTip = tip,
                Width = 30,
                Height = 30,
                Margin = new Thickness(1.5, 0, 1.5, 0),
                Style = isDangerHover
                    ? UiStyles.CreatePillButtonStyle(Brushes.Transparent, UiStyles.Brush(34, 220, 38, 38), UiStyles.Brush("#4B5563"), null, 8)
                    : UiStyles.CreateIconButtonStyle(8)
            };
            b.Click += handler;
            return b;
        }

        private Brush GetPrimaryTextBrush(BoardThemePreset t)
        {
            if (!string.IsNullOrEmpty(_store.BoardTextColorHex))
                return UiStyles.Brush(_store.BoardTextColorHex);
            return UiStyles.Brush(t.PrimaryText);
        }

        private Brush GetSecondaryTextBrush(BoardThemePreset t)
        {
            if (!string.IsNullOrEmpty(_store.BoardTextColorHex))
                return UiStyles.BrushWithAlpha(_store.BoardTextColorHex, 0.80);
            return UiStyles.Brush(t.SecondaryText);
        }

        private FontFamily GetBoardFontFamily()
        {
            string ff = string.IsNullOrEmpty(_store.BoardFontFamily) ? "Microsoft YaHei UI" : _store.BoardFontFamily;
            return new FontFamily(ff);
        }

        private FontWeight GetBoardFontWeight()
        {
            return _store.BoardBoldText ? FontWeights.SemiBold : FontWeights.Medium;
        }

        private void ChangeBoardFontSize(int delta)
        {
            double next = Math.Max(11, Math.Min(22, _store.BoardFontSize + delta));
            _store.BoardFontSize = next;
            if (_boardFontSizeLabel != null) _boardFontSizeLabel.Text = ((int)next).ToString();
            ApplyTheme();
            RefreshAll();
            _controller.SaveStore();
        }

        public void ApplyTheme()
        {
            BoardThemePreset t = BoardThemePreset.GetById(_store.BoardThemeId);
            double bgAlpha = Math.Max(0.20, Math.Min(1.0, _store.BoardOpacity));
            Brush primaryFg = GetPrimaryTextBrush(t);
            Brush secondaryFg = GetSecondaryTextBrush(t);
            FontFamily ff = GetBoardFontFamily();

            FontFamily = ff;
            _outerBorder.Background = UiStyles.BrushWithAlpha(t.WindowBg, bgAlpha);
            _outerBorder.BorderBrush = UiStyles.BrushWithAlpha(t.BorderHex, Math.Min(1.0, bgAlpha + 0.18));
            _headerBorder.Background = UiStyles.BrushWithAlpha(t.HeaderBg, Math.Min(1.0, bgAlpha + 0.08));
            _headerBorder.BorderBrush = UiStyles.BrushWithAlpha(t.BorderHex, 0.32);
            _titleText.Foreground = primaryFg;
            _titleText.FontFamily = ff;
            if (_dateSubText != null)
            {
                _dateSubText.Foreground = secondaryFg;
                _dateSubText.FontFamily = ff;
            }
            if (_brandBadge != null)
            {
                Color accentCol = (Color)ColorConverter.ConvertFromString(t.AccentHex);
                Color lighterCol = Color.FromRgb(
                    (byte)Math.Min(255, accentCol.R + 28),
                    (byte)Math.Min(255, accentCol.G + 28),
                    (byte)Math.Min(255, accentCol.B + 28));
                _brandBadge.Background = new LinearGradientBrush(lighterCol, accentCol, new Point(0, 0), new Point(1, 1));
            }
            if (_headerDivider != null)
                _headerDivider.Background = UiStyles.BrushWithAlpha(t.BorderHex, 0.55);

            if (_sectionSwitchBorder != null)
                _sectionSwitchBorder.Background = UiStyles.BrushWithAlpha(t.InputBg, Math.Min(1.0, bgAlpha + 0.12));

            _searchContainer.Background = UiStyles.BrushWithAlpha(t.InputBg, Math.Min(1.0, bgAlpha + 0.12));
            _searchBox.Foreground = primaryFg;
            _searchBox.CaretBrush = primaryFg;
            _searchBox.FontFamily = ff;
            _searchPlaceholder.Foreground = secondaryFg;

            _quickAddBorder.Background = UiStyles.BrushWithAlpha(t.InputBg, Math.Min(1.0, bgAlpha + 0.12));
            _quickAddBox.Foreground = primaryFg;
            _quickAddBox.CaretBrush = primaryFg;
            _quickAddBox.FontFamily = ff;
            _quickAddPlaceholder.Foreground = secondaryFg;

            _footerStatus.Foreground = secondaryFg;

            Brush iconFg = UiStyles.BrushWithAlpha(t.PrimaryText, 0.80);
            if (_searchBtn != null) _searchBtn.Foreground = iconFg;
            if (_calBtn != null) _calBtn.Foreground = iconFg;
            if (_themeBtn != null) _themeBtn.Foreground = iconFg;
            if (_toolsBtn != null) _toolsBtn.Foreground = iconFg;
            if (_closeBtn != null) _closeBtn.Foreground = iconFg;
            ApplyLayerMode();
            UpdateDockButtonUI();
        }

        private void ApplyOpacity()
        {
            _isLoading = true;
            double op = Math.Max(0.20, Math.Min(1.0, _store.BoardOpacity));
            _store.BoardOpacity = op;
            Opacity = 1.0; // Keep text & icons 100% opaque; only background uses alpha
            ApplyTheme();
            if (_opacitySlider != null) _opacitySlider.Value = op;
            if (_opacityLabel != null) _opacityLabel.Text = ((int)Math.Round(op * 100)) + "%";
            _isLoading = false;
        }

        public void ApplyLayerMode()
        {
            NoteLayerMode m = GetLayerMode();
            BoardThemePreset t = BoardThemePreset.GetById(_store.BoardThemeId);
            if (m == NoteLayerMode.Topmost)
            {
                Topmost = true;
                _pinBtn.Foreground = UiStyles.Brush("#DC2626");
                _pinBtn.ToolTip = "当前：置顶显示（点击切换为嵌入桌面）";
            }
            else if (m == NoteLayerMode.DesktopPinned)
            {
                Topmost = false;
                _pinBtn.Foreground = UiStyles.Brush("#2563EB");
                _pinBtn.ToolTip = "当前：嵌入桌面底层（点击切换为普通跟随）";
                Win32Interop.SendToBottom(this);
            }
            else
            {
                Topmost = false;
                _pinBtn.Foreground = UiStyles.BrushWithAlpha(t.PrimaryText, 0.80);
                _pinBtn.ToolTip = "当前：普通跟随窗口（点击切换为置顶）";
            }
        }

        private void UpdateDockButtonUI()
        {
            BoardThemePreset t = BoardThemePreset.GetById(_store.BoardThemeId);
            _dockBtn.Foreground = UiStyles.BrushWithAlpha(t.PrimaryText, 0.80);
            _dockBtn.ToolTip = "点击立即贴边收成胶囊（把窗口拖到屏幕左/右/上边缘也会自动变胶囊）";
        }

        public void RefreshAll()
        {
            if (_autoStartCheck != null) _autoStartCheck.IsChecked = Win32Interop.IsAutoStartEnabled();
            if (_quickAddPlaceholder != null)
            {
                _quickAddPlaceholder.Text = (_currentSection == BoardSection.Notes)
                    ? "记一条新笔记，回车快速保存..."
                    : "写一条新待办，回车快速添加...";
            }
            UpdateSectionSwitchUI();
            BuildCategoryPills();
            BuildViewTabs();
            RefreshUndoBanner();
            RefreshList();
        }

        private void UpdateSectionSwitchUI()
        {
            if (_secNotesBtn == null || _secTodosBtn == null) return;
            BoardThemePreset t = BoardThemePreset.GetById(_store.BoardThemeId);

            int notesCnt = 0, todosCnt = 0;
            for (int i = 0; i < _store.Notes.Count; i++)
            {
                NoteItem n = _store.Notes[i];
                if (n.IsDeleted || n.IsLinkedDoc || n.IsCompleted) continue;
                if (_controller.IsNoteOnlyCategory(n.Category)) notesCnt++;
                else todosCnt++;
            }

            bool notesActive = (_currentSection == BoardSection.Notes);
            _secNotesBtn.Content = "📝 笔记便签" + (notesCnt > 0 ? (" " + notesCnt) : "");
            _secNotesBtn.FontWeight = notesActive ? FontWeights.Bold : FontWeights.Medium;
            _secNotesBtn.Style = UiStyles.CreatePillButtonStyle(
                notesActive ? UiStyles.Brush(t.AccentHex) : Brushes.Transparent,
                notesActive ? UiStyles.Brush(t.AccentHex) : UiStyles.BrushWithAlpha(t.CardBg, 0.55),
                notesActive ? Brushes.White : GetSecondaryTextBrush(t),
                null,
                6);

            bool todosActive = (_currentSection == BoardSection.Todos);
            _secTodosBtn.Content = "✅ 待办事项" + (todosCnt > 0 ? (" " + todosCnt) : "");
            _secTodosBtn.FontWeight = todosActive ? FontWeights.Bold : FontWeights.Medium;
            _secTodosBtn.Style = UiStyles.CreatePillButtonStyle(
                todosActive ? UiStyles.Brush(t.AccentHex) : Brushes.Transparent,
                todosActive ? UiStyles.Brush(t.AccentHex) : UiStyles.BrushWithAlpha(t.CardBg, 0.55),
                todosActive ? Brushes.White : GetSecondaryTextBrush(t),
                null,
                6);
        }

        private void BuildCategoryPills()
        {
            BoardThemePreset t = BoardThemePreset.GetById(_store.BoardThemeId);
            _categoryPanel.Children.Clear();

            bool wantNoteCats = (_currentSection == BoardSection.Notes);
            List<string> cats = new List<string> { "全部" };
            List<string> allCats = _controller.GetCategories();
            for (int i = 0; i < allCats.Count; i++)
            {
                if (_controller.IsNoteOnlyCategory(allCats[i]) == wantNoteCats)
                    cats.Add(allCats[i]);
            }

            // Ensure _selectedCategory belongs to current section
            if (_selectedCategory != "全部" && !cats.Contains(_selectedCategory))
                _selectedCategory = "全部";

            for (int i = 0; i < cats.Count; i++)
            {
                string cat = cats[i];
                bool active = (cat == _selectedCategory);
                bool isAll = (cat == "全部");

                Button chip = new Button
                {
                    Content = cat,
                    Tag = cat,
                    Padding = new Thickness(9, 3, 9, 3),
                    Margin = new Thickness(0, 0, 5, 4),
                    FontSize = 11.5,
                    ToolTip = isAll
                        ? (wantNoteCats ? "显示全部笔记分类" : "显示全部待办分类")
                        : ("点击筛选「" + cat + "」，按住可左右滑动排序，右键可管理"),
                    Style = UiStyles.CreatePillButtonStyle(
                        active ? UiStyles.Brush(t.AccentHex) : UiStyles.Brush(t.CardBg),
                        active ? UiStyles.Brush(t.AccentHex) : UiStyles.Brush(t.CardHoverBg),
                        active ? Brushes.White : UiStyles.Brush(t.PrimaryText),
                        active ? null : UiStyles.Brush(t.BorderHex),
                        11)
                };
                chip.Click += delegate
                {
                    if (_suppressNextCatClick)
                    {
                        _suppressNextCatClick = false;
                        return;
                    }
                    _selectedCategory = cat;
                    RefreshAll();
                };

                if (!isAll)
                {
                    chip.PreviewMouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
                    {
                        _catDragStart = e.GetPosition(_categoryPanel);
                        _catDragPending = cat;
                        _catDragChip = chip;
                        _isDraggingCat = false;
                        _catOrderChanged = false;
                        _suppressNextCatClick = false;
                    };

                    ContextMenu cm = new ContextMenu();
                    MenuItem toFirst = new MenuItem { Header = "⬅ 移到最前" };
                    toFirst.Click += delegate { _controller.ReorderCategory(cat, "全部", false); RefreshAll(); };
                    MenuItem toLast = new MenuItem { Header = "➡ 移到最后" };
                    toLast.Click += delegate { _controller.ReorderCategory(cat, "+", true); RefreshAll(); };
                    bool isNoteCat = _controller.IsNoteOnlyCategory(cat);
                    MenuItem toggleMode = new MenuItem
                    {
                        Header = isNoteCat ? "🔄 移到「待办事项」板块" : "📒 移到「笔记便签」板块"
                    };
                    toggleMode.Click += delegate
                    {
                        _controller.SetCategoryNoteOnly(cat, !isNoteCat);
                        if (_selectedCategory == cat)
                            _selectedCategory = "全部";
                        RefreshAll();
                    };
                    MenuItem delCat = new MenuItem { Header = "🗑 删除分类" };
                    delCat.Click += delegate
                    {
                        if (ShowConfirmDeleteDialog("删除分类", "确定要删除分类「" + cat + "」吗？\n\n该分类下已有的便签不会被删除，会自动保留在其他分类中。", "确认删除"))
                        {
                            _controller.DeleteCategory(cat);
                            if (string.Equals(_selectedCategory, cat, StringComparison.OrdinalIgnoreCase))
                                _selectedCategory = "全部";
                            RefreshAll();
                        }
                    };
                    cm.Items.Add(toFirst);
                    cm.Items.Add(toLast);
                    cm.Items.Add(new Separator());
                    cm.Items.Add(toggleMode);
                    cm.Items.Add(delCat);
                    chip.ContextMenu = cm;
                }

                _categoryPanel.Children.Add(chip);
            }

            Button addCatBtn = new Button
            {
                Content = "＋",
                ToolTip = wantNoteCats ? "新建笔记分类" : "新建待办分类",
                Padding = new Thickness(7, 2, 7, 2),
                Margin = new Thickness(0, 0, 0, 4),
                FontSize = 11.5,
                Style = UiStyles.CreatePillButtonStyle(Brushes.Transparent, UiStyles.Brush(t.InputBg), UiStyles.Brush(t.SecondaryText), UiStyles.Brush(t.BorderHex), 11)
            };
            addCatBtn.Click += OnAddCategoryClick;
            _categoryPanel.Children.Add(addCatBtn);
        }

        private void OnWindowPreviewMouseMoveForCatDrag(object sender, MouseEventArgs e)
        {
            if (string.IsNullOrEmpty(_catDragPending) || _catDragChip == null) return;
            if (e.LeftButton != MouseButtonState.Pressed)
            {
                EndCategoryDrag();
                return;
            }

            Point cur = e.GetPosition(_categoryPanel);
            if (!_isDraggingCat)
            {
                if (Math.Abs(cur.X - _catDragStart.X) < 4 && Math.Abs(cur.Y - _catDragStart.Y) < 4)
                    return;
                _isDraggingCat = true;
                _suppressNextCatClick = true;
                Panel.SetZIndex(_catDragChip, 99);
                _catDragChip.Opacity = 0.92;
                _catDragChip.RenderTransform = new TranslateTransform();
            }

            // Smoothly glide the dragged chip under the mouse cursor
            TranslateTransform tt = _catDragChip.RenderTransform as TranslateTransform;
            if (tt == null)
            {
                tt = new TranslateTransform();
                _catDragChip.RenderTransform = tt;
            }
            tt.X = cur.X - _catDragStart.X;
            tt.Y = Math.Max(-8, Math.Min(8, (cur.Y - _catDragStart.Y) * 0.35)) - 1.5;

            // Check live swap with any movable sibling chip (index 1 .. Count-2; 0 is "全部", last is "＋")
            int draggedUiIdx = _categoryPanel.Children.IndexOf(_catDragChip);
            if (draggedUiIdx < 1) return;

            int movableEnd = _categoryPanel.Children.Count - 2; // exclude "＋"
            for (int i = 1; i <= movableEnd; i++)
            {
                if (i == draggedUiIdx) continue;
                Button other = _categoryPanel.Children[i] as Button;
                if (other == null) continue;

                Point otherPos = other.TranslatePoint(new Point(0, 0), _categoryPanel);
                double otherLeft = otherPos.X;
                double otherRight = otherLeft + other.ActualWidth;
                double otherTop = otherPos.Y;
                double otherBottom = otherTop + other.ActualHeight;

                if (cur.Y >= otherTop - 8 && cur.Y <= otherBottom + 8 && cur.X >= otherLeft && cur.X <= otherRight)
                {
                    // Trigger live swap as soon as cursor crosses into neighbor's center zone
                    double midX = otherLeft + other.ActualWidth * 0.5;
                    bool shouldSwap = (i < draggedUiIdx && cur.X < midX + 6) || (i > draggedUiIdx && cur.X > midX - 6);
                    if (!shouldSwap) continue;

                    // Record pre-swap positions for seamless glide + smooth neighbor slide animation
                    Point oldDragPos = _catDragChip.TranslatePoint(new Point(0, 0), _categoryPanel);
                    Dictionary<Button, double> oldLefts = new Dictionary<Button, double>();
                    for (int k = 1; k <= movableEnd; k++)
                    {
                        Button b = _categoryPanel.Children[k] as Button;
                        if (b != null && b != _catDragChip)
                            oldLefts[b] = b.TranslatePoint(new Point(0, 0), _categoryPanel).X;
                    }

                    // Update data list in-place using real category names (safe when category bar is filtered by section!)
                    string movingName = _catDragChip.Tag as string;
                    string targetName = other.Tag as string;
                    int srcCatIdx = string.IsNullOrEmpty(movingName) ? -1 : _store.Categories.IndexOf(movingName);
                    int dstCatIdx = string.IsNullOrEmpty(targetName) ? -1 : _store.Categories.IndexOf(targetName);
                    if (srcCatIdx >= 0 && dstCatIdx >= 0 && srcCatIdx != dstCatIdx)
                    {
                        _store.Categories.RemoveAt(srcCatIdx);
                        if (srcCatIdx < dstCatIdx) dstCatIdx--;
                        if (i > draggedUiIdx) dstCatIdx++;
                        if (dstCatIdx < 0) dstCatIdx = 0;
                        if (dstCatIdx > _store.Categories.Count) dstCatIdx = _store.Categories.Count;
                        _store.Categories.Insert(dstCatIdx, movingName);
                        _catOrderChanged = true;
                    }

                    // Move UI element in-place without rebuilding
                    _categoryPanel.Children.RemoveAt(draggedUiIdx);
                    _categoryPanel.Children.Insert(i, _catDragChip);
                    _categoryPanel.UpdateLayout();

                    // Re-anchor _catDragStart so dragged chip stays glued to cursor with 0 jump (including wrapped rows)
                    Point newDragPos = _catDragChip.TranslatePoint(new Point(0, 0), _categoryPanel);
                    _catDragStart.X += (newDragPos.X - oldDragPos.X);
                    _catDragStart.Y += (newDragPos.Y - oldDragPos.Y);
                    tt.X = cur.X - _catDragStart.X;
                    tt.Y = Math.Max(-8, Math.Min(8, (cur.Y - _catDragStart.Y) * 0.35)) - 1.5;

                    // Smooth 130ms ease-out slide animation for shifted sibling chips
                    foreach (KeyValuePair<Button, double> kv in oldLefts)
                    {
                        double newLeft = kv.Key.TranslatePoint(new Point(0, 0), _categoryPanel).X;
                        double shift = kv.Value - newLeft;
                        if (Math.Abs(shift) > 1.0)
                        {
                            TranslateTransform nt = new TranslateTransform(shift, 0);
                            kv.Key.RenderTransform = nt;
                            DoubleAnimation anim = new DoubleAnimation(shift, 0, TimeSpan.FromMilliseconds(130))
                            {
                                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                            };
                            nt.BeginAnimation(TranslateTransform.XProperty, anim);
                        }
                    }
                    break;
                }
            }
        }

        private void EndCategoryDrag()
        {
            if (_catDragChip != null)
            {
                Panel.SetZIndex(_catDragChip, 0);
                _catDragChip.Opacity = 1.0;
                TranslateTransform tt = _catDragChip.RenderTransform as TranslateTransform;
                if (tt != null && (Math.Abs(tt.X) > 0.5 || Math.Abs(tt.Y) > 0.5))
                {
                    DoubleAnimation ax = new DoubleAnimation(tt.X, 0, TimeSpan.FromMilliseconds(120))
                    {
                        EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                    };
                    DoubleAnimation ay = new DoubleAnimation(tt.Y, 0, TimeSpan.FromMilliseconds(120))
                    {
                        EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                    };
                    tt.BeginAnimation(TranslateTransform.XProperty, ax);
                    tt.BeginAnimation(TranslateTransform.YProperty, ay);
                }
                else
                {
                    _catDragChip.RenderTransform = null;
                }
            }

            bool needSave = _catOrderChanged;
            bool hadSuppress = _suppressNextCatClick;
            _catDragPending = null;
            _catDragChip = null;
            _isDraggingCat = false;
            _catOrderChanged = false;

            if (hadSuppress)
            {
                Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(delegate
                {
                    _suppressNextCatClick = false;
                }));
            }

            if (needSave)
            {
                _controller.SaveStore();
            }
        }

        private void OnAddCategoryClick(object sender, RoutedEventArgs e)
        {
            bool isNotesSec = (_currentSection == BoardSection.Notes);
            Window dlg = new SafeDialogWindow
            {
                Title = isNotesSec ? "新建笔记分类" : "新建待办分类",
                Width = 310,
                SizeToContent = SizeToContent.Height,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = this,
                ResizeMode = ResizeMode.NoResize,
                Background = UiStyles.Brush("#F9FAFB")
            };
            StackPanel sp = new StackPanel { Margin = new Thickness(16) };
            sp.Children.Add(new TextBlock
            {
                Text = isNotesSec ? "新分类将添加到「笔记便签」板块：" : "新分类将添加到「待办事项」板块：",
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = UiStyles.Brush("#374151"),
                Margin = new Thickness(0, 0, 0, 6)
            });
            TextBox tb = new TextBox { Height = 28, FontSize = 13, Margin = new Thickness(0, 0, 0, 12), VerticalContentAlignment = VerticalAlignment.Center };
            sp.Children.Add(tb);

            Button ok = new Button
            {
                Content = "添加分类",
                Padding = new Thickness(14, 5, 14, 5),
                HorizontalAlignment = HorizontalAlignment.Right,
                Style = UiStyles.CreatePillButtonStyle(UiStyles.Brush("#D97706"), UiStyles.Brush("#B45309"), Brushes.White, null, 7)
            };
            ok.Click += delegate { dlg.DialogResult = true; dlg.Close(); };
            tb.KeyDown += delegate(object s, KeyEventArgs ke) { if (ke.Key == Key.Enter) { dlg.DialogResult = true; dlg.Close(); } };
            sp.Children.Add(ok);
            dlg.Content = sp;
            dlg.Loaded += delegate { tb.Focus(); };

            if (dlg.ShowDialog() == true)
            {
                string name = (tb.Text ?? "").Trim();
                if (!string.IsNullOrEmpty(name))
                {
                    _controller.EnsureCategoryExists(name);
                    _controller.SetCategoryNoteOnly(name, isNotesSec);
                    _selectedCategory = name;
                    _currentView = isNotesSec ? BoardView.Notes : BoardView.Todo;
                    RefreshAll();
                }
            }
        }

        private void BuildViewTabs()
        {
            BoardThemePreset t = BoardThemePreset.GetById(_store.BoardThemeId);
            _viewTabsPanel.Children.Clear();

            int notesCnt = 0, todoCnt = 0, activeCnt = 0, doneCnt = 0, trashCnt = 0;
            for (int i = 0; i < _store.Notes.Count; i++)
            {
                NoteItem n = _store.Notes[i];
                if (n.IsLinkedDoc && !n.IsDeleted) continue;
                if (n.IsDeleted) trashCnt++;
                else if (n.IsCompleted) doneCnt++;
                else if (_controller.IsNoteOnlyCategory(n.Category)) notesCnt++;
                else if (n.IsInProgress) activeCnt++;
                else todoCnt++;
            }

            if (_currentSection == BoardSection.Notes)
            {
                if (_currentView != BoardView.Notes && _currentView != BoardView.Trash)
                    _currentView = BoardView.Notes;
                AddViewTab("全部笔记 " + notesCnt, BoardView.Notes, t);
                AddViewTab("回收站" + (trashCnt > 0 ? " " + trashCnt : ""), BoardView.Trash, t);
            }
            else
            {
                if (_currentView == BoardView.Notes)
                    _currentView = BoardView.Todo;
                AddViewTab("待办 " + todoCnt, BoardView.Todo, t);
                AddViewTab("进行中 " + activeCnt, BoardView.Active, t);
                AddViewTab("已完成 " + doneCnt, BoardView.Completed, t);
                AddViewTab("时间轴", BoardView.Timeline, t);
                AddViewTab("回收站" + (trashCnt > 0 ? " " + trashCnt : ""), BoardView.Trash, t);
            }
        }

        private void AddViewTab(string label, BoardView view, BoardThemePreset t)
        {
            bool sel = (_currentView == view);
            Button b = new Button
            {
                Content = label,
                Padding = new Thickness(8, 3, 8, 3),
                Margin = new Thickness(0, 0, 6, 0),
                FontSize = 12,
                FontWeight = sel ? FontWeights.Bold : FontWeights.Medium,
                Style = UiStyles.CreatePillButtonStyle(
                    sel ? UiStyles.BrushWithAlpha(t.InputBg, 0.85) : Brushes.Transparent,
                    UiStyles.BrushWithAlpha(t.InputBg, 0.85),
                    sel ? GetPrimaryTextBrush(t) : GetSecondaryTextBrush(t),
                    null,
                    7)
            };
            b.Click += delegate
            {
                _currentView = view;
                if (view == BoardView.Trash)
                {
                    _selectedCategory = "全部";
                }
                else if (_selectedCategory != "全部")
                {
                    bool selIsNoteOnly = _controller.IsNoteOnlyCategory(_selectedCategory);
                    if (view == BoardView.Notes && !selIsNoteOnly)
                        _selectedCategory = "全部";
                    else if ((view == BoardView.Todo || view == BoardView.Active) && selIsNoteOnly)
                        _selectedCategory = "全部";
                }
                RefreshAll();
            };
            _viewTabsPanel.Children.Add(b);
        }

        private void RefreshUndoBanner()
        {
            NoteItem lastDel = _controller.GetLastDeletedNote();
            if (lastDel != null && lastDel.IsDeleted)
            {
                _undoText.Text = "已删「" + lastDel.GetDisplaySnippet() + "」";
                _undoBanner.Visibility = Visibility.Visible;
            }
            else
            {
                _undoBanner.Visibility = Visibility.Collapsed;
            }
        }

        private static int GetScheduleSortMinutes(NoteItem n)
        {
            if (n == null) return -1;
            string title = (n.Title ?? "").Trim();
            if (title.Length >= 5 && (title[2] == ':' || title[2] == '：')
                && char.IsDigit(title[0]) && char.IsDigit(title[1])
                && char.IsDigit(title[3]) && char.IsDigit(title[4]))
            {
                int hh = (title[0] - '0') * 10 + (title[1] - '0');
                int mm = (title[3] - '0') * 10 + (title[4] - '0');
                if (hh >= 0 && hh <= 23 && mm >= 0 && mm <= 59)
                    return hh * 60 + mm;
            }
            DateTime? rt = n.GetReminderTime();
            if (rt.HasValue && !n.ReminderTriggered)
            {
                return rt.Value.Hour * 60 + rt.Value.Minute;
            }
            return -1;
        }

        public void RefreshList()
        {
            BoardThemePreset t = BoardThemePreset.GetById(_store.BoardThemeId);
            _listPanel.Children.Clear();

            if (_currentView == BoardView.Timeline)
            {
                RenderTimeline(t);
                return;
            }

            string kw = (_searchBox.Text ?? "").Trim().ToLowerInvariant();
            List<NoteItem> filtered = new List<NoteItem>();

            for (int i = 0; i < _store.Notes.Count; i++)
            {
                NoteItem n = _store.Notes[i];
                if (n.IsLinkedDoc && _currentView != BoardView.Trash) continue;
                bool isNoteOnly = _controller.IsNoteOnlyCategory(n.Category);
                if (_currentView == BoardView.Trash && !n.IsDeleted) continue;
                if (_currentView == BoardView.Notes && (n.IsDeleted || n.IsCompleted || !isNoteOnly)) continue;
                if (_currentView == BoardView.Todo && (n.IsDeleted || n.IsCompleted || n.IsInProgress || isNoteOnly)) continue;
                if (_currentView == BoardView.Active && (n.IsDeleted || n.IsCompleted || !n.IsInProgress || isNoteOnly)) continue;
                if (_currentView == BoardView.Completed && (n.IsDeleted || !n.IsCompleted)) continue;

                if (_selectedCategory != "全部" && !string.Equals(n.Category, _selectedCategory, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (!string.IsNullOrEmpty(kw))
                {
                    string hay = ((n.Title ?? "") + " " + (n.PlainText ?? "") + " " + (n.Category ?? "")).ToLowerInvariant();
                    if (!hay.Contains(kw)) continue;
                }
                filtered.Add(n);
            }

            // Sort: Pinned first; for Notes respect manual drag order; for Todo/Active keep daily schedule in chronological order (HH:mm ascending)
            filtered.Sort(delegate(NoteItem a, NoteItem b)
            {
                if (a.IsPinnedInList != b.IsPinnedInList) return a.IsPinnedInList ? -1 : 1;
                if (_currentView == BoardView.Notes)
                {
                    bool hasA = a.ManualSortOrder > 0;
                    bool hasB = b.ManualSortOrder > 0;
                    if (hasA && hasB && a.ManualSortOrder != b.ManualSortOrder)
                        return a.ManualSortOrder.CompareTo(b.ManualSortOrder);
                    if (hasA && !hasB) return -1;
                    if (!hasA && hasB) return 1;
                }
                if (_currentView == BoardView.Todo || _currentView == BoardView.Active)
                {
                    int ma = GetScheduleSortMinutes(a);
                    int mb = GetScheduleSortMinutes(b);
                    if (ma >= 0 && mb >= 0)
                    {
                        if (ma != mb) return ma.CompareTo(mb);
                        int tc = string.Compare(a.Title ?? "", b.Title ?? "", StringComparison.Ordinal);
                        if (tc != 0) return tc;
                        return string.Compare(a.CreatedAtIso ?? "", b.CreatedAtIso ?? "", StringComparison.Ordinal);
                    }
                    if (ma >= 0) return -1;
                    if (mb >= 0) return 1;
                }
                return string.Compare(b.UpdatedAtIso ?? "", a.UpdatedAtIso ?? "", StringComparison.Ordinal);
            });

            for (int i = 0; i < filtered.Count; i++)
            {
                _listPanel.Children.Add(CreateNoteCard(filtered[i], t, filtered, i));
            }

            if (filtered.Count == 0)
            {
                string emptyMsg = "当前没有进行中的事项，到点闹钟响后会自动跳到这里 ✦";
                if (_currentView == BoardView.Notes) emptyMsg = "暂无日常笔记，选择笔记类分类并在上方输入框回车即可记录 ✦";
                else if (_currentView == BoardView.Todo) emptyMsg = "暂无待办事项，在上方输入框回车即可快速添加 ✦";
                else if (_currentView == BoardView.Completed) emptyMsg = "还没有已完成的事项，点卡片左侧圆圈即可打勾完成";
                else if (_currentView == BoardView.Trash) emptyMsg = "回收站是空的";

                _listPanel.Children.Add(new TextBlock
                {
                    Text = emptyMsg,
                    Foreground = UiStyles.Brush(t.SecondaryText),
                    FontSize = 12,
                    TextWrapping = TextWrapping.Wrap,
                    TextAlignment = TextAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(16, 48, 16, 0)
                });
            }
            else if (_currentView == BoardView.Trash)
            {
                Button emptyBtn = new Button
                {
                    Content = "🧹 清空回收站",
                    Padding = new Thickness(10, 5, 10, 5),
                    Margin = new Thickness(0, 6, 0, 4),
                    FontSize = 11.5,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Style = UiStyles.CreatePillButtonStyle(UiStyles.Brush("#FEE2E2"), UiStyles.Brush("#FECACA"), UiStyles.Brush("#DC2626"), null, 8)
                };
                emptyBtn.Click += delegate
                {
                    if (MessageBox.Show("确定永久清空回收站吗？", "确认", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes)
                    {
                        _controller.EmptyTrash();
                        RefreshAll();
                    }
                };
                _listPanel.Children.Add(emptyBtn);
            }

            _footerStatus.Text = _currentView == BoardView.Notes
                ? string.Format("共 {0} 条 · 上下拖拽卡片可调顺序 · 双击弹出独立便签", filtered.Count)
                : string.Format("共 {0} 条 · 双击卡片弹出独立富文本便签", filtered.Count);
        }

        private static bool IsInsideInteractiveChild(DependencyObject source, DependencyObject stopAt)
        {
            DependencyObject cur = source;
            while (cur != null && cur != stopAt)
            {
                if (cur is ButtonBase || cur is TextBox) return true;
                cur = VisualTreeHelper.GetParent(cur);
            }
            return false;
        }

        private void OnWindowPreviewMouseMoveForCardDrag(object sender, MouseEventArgs e)
        {
            if (_cardDragNote == null || _cardDragBorder == null) return;
            if (e.LeftButton != MouseButtonState.Pressed)
            {
                EndCardDrag();
                return;
            }

            Point cur = e.GetPosition(_listPanel);
            double dy = cur.Y - _cardDragStart.Y;
            double dx = cur.X - _cardDragStart.X;

            if (!_isDraggingCard)
            {
                if (Math.Abs(dy) < 6 && Math.Abs(dx) < 6) return;
                _isDraggingCard = true;
                _suppressNextCardDblClick = true;
                Panel.SetZIndex(_cardDragBorder, 99);
                _cardDragBorder.Opacity = 0.90;
                _cardDragBorder.RenderTransform = new TranslateTransform(0, 0);
            }

            TranslateTransform tt = _cardDragBorder.RenderTransform as TranslateTransform;
            if (tt == null)
            {
                tt = new TranslateTransform(0, 0);
                _cardDragBorder.RenderTransform = tt;
            }
            tt.Y = dy;
            tt.X = Math.Max(-8, Math.Min(8, dx * 0.25));

            int curIdx = _listPanel.Children.IndexOf(_cardDragBorder);
            if (curIdx < 0) return;

            for (int i = 0; i < _listPanel.Children.Count; i++)
            {
                if (i == curIdx) continue;
                Border other = _listPanel.Children[i] as Border;
                if (other == null) continue;
                NoteItem otherNote = other.Tag as NoteItem;
                if (otherNote == null) continue;
                if (otherNote.IsPinnedInList != _cardDragNote.IsPinnedInList) continue;

                Point otherPos = other.TranslatePoint(new Point(0, 0), _listPanel);
                double midY = otherPos.Y + other.ActualHeight * 0.5;
                bool shouldSwap = (i < curIdx && cur.Y < midY) || (i > curIdx && cur.Y > midY);
                if (!shouldSwap) continue;

                // Record old Y positions of all cards before reordering
                Dictionary<Border, double> oldTops = new Dictionary<Border, double>();
                for (int k = 0; k < _listPanel.Children.Count; k++)
                {
                    Border b = _listPanel.Children[k] as Border;
                    if (b != null) oldTops[b] = b.TranslatePoint(new Point(0, 0), _listPanel).Y;
                }
                double draggedOldTop = oldTops[_cardDragBorder];

                _listPanel.Children.RemoveAt(curIdx);
                _listPanel.Children.Insert(i, _cardDragBorder);
                _listPanel.UpdateLayout();

                // Assign sequential ManualSortOrder based on new visual order
                int order = 1;
                for (int k = 0; k < _listPanel.Children.Count; k++)
                {
                    Border b = _listPanel.Children[k] as Border;
                    if (b != null && b.Tag is NoteItem)
                    {
                        ((NoteItem)b.Tag).ManualSortOrder = order++;
                    }
                }
                _cardOrderChanged = true;

                double draggedNewTop = _cardDragBorder.TranslatePoint(new Point(0, 0), _listPanel).Y;
                _cardDragStart.Y += (draggedNewTop - draggedOldTop);
                tt.Y = cur.Y - _cardDragStart.Y;

                // Smooth 130ms ease-out slide animation on displaced neighbor cards
                foreach (KeyValuePair<Border, double> kv in oldTops)
                {
                    if (kv.Key == _cardDragBorder) continue;
                    double newTop = kv.Key.TranslatePoint(new Point(0, 0), _listPanel).Y;
                    double shift = kv.Value - newTop;
                    if (Math.Abs(shift) > 1.0)
                    {
                        TranslateTransform nt = new TranslateTransform(0, shift);
                        kv.Key.RenderTransform = nt;
                        DoubleAnimation anim = new DoubleAnimation(shift, 0, TimeSpan.FromMilliseconds(130))
                        {
                            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                        };
                        nt.BeginAnimation(TranslateTransform.YProperty, anim);
                    }
                }
                break;
            }
        }

        private void EndCardDrag()
        {
            if (_cardDragBorder != null)
            {
                Panel.SetZIndex(_cardDragBorder, 0);
                _cardDragBorder.Opacity = 1.0;
                TranslateTransform tt = _cardDragBorder.RenderTransform as TranslateTransform;
                if (tt != null && (Math.Abs(tt.X) > 0.5 || Math.Abs(tt.Y) > 0.5))
                {
                    DoubleAnimation ax = new DoubleAnimation(tt.X, 0, TimeSpan.FromMilliseconds(120))
                    {
                        EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                    };
                    DoubleAnimation ay = new DoubleAnimation(tt.Y, 0, TimeSpan.FromMilliseconds(120))
                    {
                        EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                    };
                    tt.BeginAnimation(TranslateTransform.XProperty, ax);
                    tt.BeginAnimation(TranslateTransform.YProperty, ay);
                }
                else
                {
                    _cardDragBorder.RenderTransform = null;
                }
            }

            bool needSave = _cardOrderChanged;
            bool hadSuppress = _suppressNextCardDblClick;
            _cardDragNote = null;
            _cardDragBorder = null;
            _isDraggingCard = false;
            _cardOrderChanged = false;

            if (hadSuppress)
            {
                Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(delegate
                {
                    _suppressNextCardDblClick = false;
                }));
            }

            if (needSave)
            {
                _controller.SaveStore();
            }
        }

        private static bool TryParseHHmmAt(string s, int pos, out int minutes)
        {
            minutes = -1;
            if (string.IsNullOrEmpty(s) || pos < 0 || pos + 5 > s.Length) return false;
            if ((s[pos + 2] != ':' && s[pos + 2] != '：')
                || !char.IsDigit(s[pos]) || !char.IsDigit(s[pos + 1])
                || !char.IsDigit(s[pos + 3]) || !char.IsDigit(s[pos + 4]))
                return false;
            int hh = (s[pos] - '0') * 10 + (s[pos + 1] - '0');
            int mm = (s[pos + 3] - '0') * 10 + (s[pos + 4] - '0');
            if (hh < 0 || hh > 23 || mm < 0 || mm > 59) return false;
            minutes = hh * 60 + mm;
            return true;
        }

        private static bool TryParseRangeAfterStart(string s, int afterStartPos, out int endMin, out int afterEndPos)
        {
            endMin = -1;
            afterEndPos = afterStartPos;
            if (string.IsNullOrEmpty(s)) return false;
            int p = afterStartPos;
            while (p < s.Length && s[p] == ' ') p++;
            if (p >= s.Length) return false;
            char sep = s[p];
            if (sep != '-' && sep != '–' && sep != '—' && sep != '~' && sep != '～' && sep != '到') return false;
            p++;
            while (p < s.Length && s[p] == ' ') p++;
            if (TryParseHHmmAt(s, p, out endMin))
            {
                afterEndPos = p + 5;
                return true;
            }
            return false;
        }

        private static bool TryFindTimeRangeInText(string text, int expectedStartMin, out int startMin, out int endMin)
        {
            startMin = -1;
            endMin = -1;
            if (string.IsNullOrEmpty(text)) return false;
            for (int i = 0; i <= text.Length - 5; i++)
            {
                int sm;
                if (TryParseHHmmAt(text, i, out sm))
                {
                    int em, afterEnd;
                    if (TryParseRangeAfterStart(text, i + 5, out em, out afterEnd))
                    {
                        if (expectedStartMin < 0 || sm == expectedStartMin)
                        {
                            startMin = sm;
                            endMin = em;
                            return true;
                        }
                    }
                }
            }
            return false;
        }

        private bool TryGetTodoScheduleDisplay(NoteItem n, List<NoteItem> sortedList, int curIdx, out string displayTitle, out string durationBadge)
        {
            displayTitle = null;
            durationBadge = null;
            if (n == null || n.IsDeleted || _currentSection != BoardSection.Todos || _controller.IsNoteOnlyCategory(n.Category))
                return false;

            string raw = !string.IsNullOrWhiteSpace(n.Title) ? n.Title.Trim() : (n.GetDisplaySnippet() ?? "").Trim();
            int startMin;
            if (!TryParseHHmmAt(raw, 0, out startMin)) return false;

            int endMin = -1;
            string taskName;
            int afterEnd;
            if (TryParseRangeAfterStart(raw, 5, out endMin, out afterEnd))
            {
                taskName = raw.Substring(afterEnd).Trim();
            }
            else
            {
                taskName = raw.Substring(5).Trim();
                int foundStart, foundEnd;
                if (TryFindTimeRangeInText(n.PlainText, startMin, out foundStart, out foundEnd))
                {
                    endMin = foundEnd;
                }
                else if (sortedList != null && curIdx >= 0 && curIdx + 1 < sortedList.Count)
                {
                    int nextStart = GetScheduleSortMinutes(sortedList[curIdx + 1]);
                    if (nextStart > startMin && (nextStart - startMin) <= 480)
                    {
                        endMin = nextStart;
                    }
                }
            }

            if (endMin <= startMin) return false;
            int mins = endMin - startMin;
            string rangeStr = string.Format("{0:D2}:{1:D2}-{2:D2}:{3:D2}", startMin / 60, startMin % 60, endMin / 60, endMin % 60);
            displayTitle = string.IsNullOrEmpty(taskName) ? rangeStr : (rangeStr + " " + taskName);

            if (mins < 60) durationBadge = string.Format("共{0}分钟", mins);
            else if (mins % 60 == 0) durationBadge = string.Format("共{0}小时", mins / 60);
            else durationBadge = string.Format("共{0}小时{1}分", mins / 60, mins % 60);
            return true;
        }

        private Border CreateNoteCard(NoteItem n, BoardThemePreset t, List<NoteItem> sortedList, int curIdx)
        {
            NoteColorPreset color = NoteColorPreset.GetById(n.ColorId);
            double cardAlpha = Math.Max(0.22, Math.Min(1.0, _store.BoardOpacity));
            Brush normalCardBg = UiStyles.BrushWithAlpha(t.CardBg, cardAlpha);
            Brush hoverCardBg = UiStyles.BrushWithAlpha(t.CardHoverBg, Math.Min(1.0, cardAlpha + 0.12));

            Border card = new Border
            {
                Tag = n,
                Background = normalCardBg,
                BorderBrush = UiStyles.BrushWithAlpha(t.BorderHex, Math.Min(1.0, cardAlpha + 0.15)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(11),
                Margin = new Thickness(0, 0, 0, 7),
                Padding = new Thickness(10, 8, 8, 8),
                Cursor = Cursors.Hand
            };

            card.MouseEnter += delegate { card.Background = hoverCardBg; };
            card.MouseLeave += delegate { card.Background = normalCardBg; };
            if (_currentView == BoardView.Notes && !n.IsDeleted)
            {
                card.PreviewMouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
                {
                    if (e.ClickCount != 1) return;
                    if (IsInsideInteractiveChild(e.OriginalSource as DependencyObject, card)) return;
                    _cardDragStart = e.GetPosition(_listPanel);
                    _cardDragNote = n;
                    _cardDragBorder = card;
                    _isDraggingCard = false;
                    _cardOrderChanged = false;
                };
            }
            card.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (_suppressNextCardDblClick) return;
                if (e.ClickCount == 2 && !n.IsDeleted)
                {
                    _controller.OpenStandaloneNote(n.Id);
                    e.Handled = true;
                }
            };

            DockPanel dock = new DockPanel();

            // Left color stripe
            Border stripe = new Border
            {
                Width = 4,
                CornerRadius = new CornerRadius(2),
                Background = UiStyles.Brush(color.HeaderHex),
                Margin = new Thickness(0, 1, 8, 1)
            };
            DockPanel.SetDock(stripe, Dock.Left);
            dock.Children.Add(stripe);

            // Stage button: 待办(▶) -> 进行中(○) -> 已完成(✔) -> 待办 (hidden for Note-Only categories!)
            bool isNoteOnlyCard = _controller.IsNoteOnlyCategory(n.Category);
            if (!n.IsDeleted && !(isNoteOnlyCard && !n.IsCompleted))
            {
                string btnText = n.IsCompleted ? "✔" : (n.IsInProgress ? "" : "▶");
                string btnTip = n.IsCompleted
                    ? "恢复到待办"
                    : (n.IsInProgress ? "完成任务（移入已完成）" : "开始任务（移入进行中）");
                Brush btnBg = n.IsCompleted ? UiStyles.Brush("#10B981") : Brushes.Transparent;
                Brush btnHover = n.IsCompleted ? UiStyles.Brush("#059669") : UiStyles.Brush(t.InputBg);
                Brush btnFg = n.IsCompleted ? Brushes.White : UiStyles.Brush(t.AccentHex);
                Brush btnBorder = n.IsCompleted ? null : (n.IsInProgress ? UiStyles.Brush("#10B981") : UiStyles.Brush(t.SecondaryText));

                Button chk = new Button
                {
                    Content = btnText,
                    Width = 18,
                    Height = 18,
                    FontSize = n.IsCompleted ? 10 : 8.5,
                    Margin = new Thickness(0, 2, 8, 0),
                    VerticalAlignment = VerticalAlignment.Top,
                    ToolTip = btnTip,
                    Style = UiStyles.CreatePillButtonStyle(btnBg, btnHover, btnFg, btnBorder, 9)
                };
                chk.Click += delegate(object s, RoutedEventArgs e)
                {
                    e.Handled = true;
                    _controller.AdvanceNoteStage(n.Id);
                    RefreshAll();
                };
                DockPanel.SetDock(chk, Dock.Left);
                dock.Children.Add(chk);
            }

            // Right quick action buttons
            StackPanel actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
            DockPanel.SetDock(actions, Dock.Right);

            if (n.IsDeleted)
            {
                actions.Children.Add(CreateCardMiniBtn("↩", "恢复便签", t, delegate { _controller.RestoreNote(n.Id); RefreshAll(); }));
                actions.Children.Add(CreateCardMiniBtn("✕", "彻底删除", t, delegate
                {
                    if (MessageBox.Show("彻底删除后无法恢复，确定吗？", "确认", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes)
                    {
                        _controller.PermanentDeleteNote(n.Id);
                        RefreshAll();
                    }
                }));
            }
            else
            {
                // Linked dedicated note pill button (clean, balanced slate pill like reference app)
                NoteItem linkedDoc = _controller.GetLinkedDoc(n);
                bool hasLinked = (linkedDoc != null);
                string linkLabel = hasLinked
                    ? (string.IsNullOrEmpty(linkedDoc.Title) ? "笔记" : linkedDoc.Title)
                    : "＋笔记";
                if (linkLabel.Length > 7) linkLabel = linkLabel.Substring(0, 7) + "…";

                Brush linkBg = hasLinked
                    ? (t.IsDark ? UiStyles.Brush("#334155") : UiStyles.Brush("#E2E8F0"))
                    : (t.IsDark ? UiStyles.Brush("#252936") : UiStyles.Brush("#F1F5F9"));
                Brush linkHover = hasLinked
                    ? (t.IsDark ? UiStyles.Brush("#475569") : UiStyles.Brush("#CBD5E1"))
                    : (t.IsDark ? UiStyles.Brush("#334155") : UiStyles.Brush("#E2E8F0"));
                Brush linkFg = hasLinked
                    ? (t.IsDark ? UiStyles.Brush("#F1F5F9") : UiStyles.Brush("#1E293B"))
                    : (t.IsDark ? UiStyles.Brush("#94A3B8") : UiStyles.Brush("#475569"));
                Brush linkBorder = hasLinked
                    ? (t.IsDark ? UiStyles.Brush("#64748B") : UiStyles.Brush("#94A3B8"))
                    : (t.IsDark ? UiStyles.Brush("#475569") : UiStyles.Brush("#CBD5E1"));

                Button linkBtn = new Button
                {
                    Content = linkLabel,
                    Height = 21,
                    Padding = new Thickness(hasLinked ? 8 : 6, 0, hasLinked ? 8 : 6, 0),
                    FontSize = 11,
                    FontWeight = hasLinked ? FontWeights.SemiBold : FontWeights.Normal,
                    Margin = new Thickness(0, 1, 5, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    ToolTip = hasLinked
                        ? ("打开关联笔记：" + linkedDoc.Title + "（右键可改名/切换关联）")
                        : ("点击打开专属关联笔记：" + _controller.ExtractCleanSubjectName(n) + "（右键可关联已有笔记）"),
                    Style = UiStyles.CreatePillButtonStyle(linkBg, linkHover, linkFg, linkBorder, 6)
                };
                linkBtn.Click += delegate(object s, RoutedEventArgs e)
                {
                    e.Handled = true;
                    _controller.OpenOrCreateLinkedDoc(n.Id, false);
                };
                linkBtn.ContextMenu = BuildLinkedDocContextMenu(n, linkedDoc);
                actions.Children.Add(linkBtn);

                if (n.IsCompleted)
                {
                    bool nextDayOn = !string.IsNullOrEmpty(n.NextDayResetDate);
                    Button nextDayBtn = new Button
                    {
                        Content = nextDayOn ? "🔁 已设次日" : "🔁 次日",
                        Height = 22,
                        Padding = new Thickness(6, 0, 6, 0),
                        FontSize = 10.5,
                        FontWeight = nextDayOn ? FontWeights.Bold : FontWeights.Normal,
                        Margin = new Thickness(0, 0, 4, 0),
                        ToolTip = nextDayOn
                            ? ("已预约 " + n.NextDayResetDate + " 自动进入待办（再次点击取消）")
                            : "点击开启：到了第二天自动进入待办",
                        Style = UiStyles.CreatePillButtonStyle(
                            nextDayOn ? UiStyles.Brush("#D1FAE5") : UiStyles.Brush(t.InputBg),
                            nextDayOn ? UiStyles.Brush("#A7F3D0") : UiStyles.Brush(t.CardHoverBg),
                            nextDayOn ? UiStyles.Brush("#047857") : UiStyles.Brush(t.SecondaryText),
                            nextDayOn ? UiStyles.Brush("#34D399") : null,
                            11)
                    };
                    nextDayBtn.Click += delegate(object s, RoutedEventArgs e)
                    {
                        e.Handled = true;
                        _controller.ToggleNextDayReset(n.Id);
                        RefreshAll();
                    };
                    actions.Children.Add(nextDayBtn);
                }
                if (n.IsInProgress || n.IsCompleted)
                {
                    string revertTip = n.IsCompleted ? "退回进行中（返回上一阶段）" : "退回待办（返回上一阶段）";
                    actions.Children.Add(CreateCardMiniBtn("↩", revertTip, t, delegate
                    {
                        _controller.RevertNoteStage(n.Id);
                        RefreshAll();
                    }));
                }
                actions.Children.Add(CreateCardMiniBtn(n.IsPinnedInList ? "★" : "☆", n.IsPinnedInList ? "取消列表置顶" : "列表置顶", t, delegate
                {
                    _controller.TogglePinInList(n.Id);
                    RefreshAll();
                }));
                actions.Children.Add(CreateCardMiniBtn("⏰", "设置提醒闹钟", t, delegate
                {
                    OpenReminderForNote(n);
                }));
                actions.Children.Add(CreateCardMiniBtn("🗗", "独立便签窗口打开（支持加粗/变色/贴图）", t, delegate
                {
                    _controller.OpenStandaloneNote(n.Id);
                }));
                actions.Children.Add(CreateCardMiniBtn("🗑", "删除（进回收站）", t, delegate
                {
                    _controller.SoftDeleteNote(n.Id);
                    RefreshAll();
                }));
            }
            dock.Children.Add(actions);

            // Center content
            StackPanel center = new StackPanel();
            string schedTitle, schedDuration;
            if (TryGetTodoScheduleDisplay(n, sortedList, curIdx, out schedTitle, out schedDuration))
            {
                WrapPanel titleRow = new WrapPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                TextBlock bodyText = new TextBlock
                {
                    Text = schedTitle,
                    FontFamily = GetBoardFontFamily(),
                    FontSize = Math.Max(11, _store.BoardFontSize),
                    FontWeight = n.IsCompleted ? FontWeights.Normal : GetBoardFontWeight(),
                    TextWrapping = TextWrapping.Wrap,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = n.IsCompleted ? GetSecondaryTextBrush(t) : GetPrimaryTextBrush(t),
                    TextDecorations = n.IsCompleted ? TextDecorations.Strikethrough : null
                };
                titleRow.Children.Add(bodyText);

                Border durPill = new Border
                {
                    CornerRadius = new CornerRadius(5),
                    Background = UiStyles.BrushWithAlpha(t.AccentHex, t.IsDark ? 0.22 : 0.12),
                    Padding = new Thickness(6, 1, 6, 1),
                    Margin = new Thickness(7, 1, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = new TextBlock
                    {
                        Text = schedDuration,
                        FontSize = 11,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = UiStyles.Brush(t.AccentHex)
                    }
                };
                titleRow.Children.Add(durPill);
                center.Children.Add(titleRow);
            }
            else
            {
                TextBlock bodyText = new TextBlock
                {
                    Text = n.GetDisplaySnippet(),
                    FontFamily = GetBoardFontFamily(),
                    FontSize = Math.Max(11, _store.BoardFontSize),
                    FontWeight = n.IsCompleted ? FontWeights.Normal : GetBoardFontWeight(),
                    TextWrapping = TextWrapping.Wrap,
                    MaxHeight = 68,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Foreground = n.IsCompleted ? GetSecondaryTextBrush(t) : GetPrimaryTextBrush(t),
                    TextDecorations = n.IsCompleted ? TextDecorations.Strikethrough : null
                };
                center.Children.Add(bodyText);
            }

            // Meta row (category + countdown + locked)
            WrapPanel meta = new WrapPanel { Margin = new Thickness(0, 5, 0, 0) };
            meta.Children.Add(new TextBlock
            {
                Text = n.Category ?? "日常",
                FontSize = 11,
                FontWeight = FontWeights.Medium,
                Foreground = GetSecondaryTextBrush(t),
                Margin = new Thickness(0, 0, 8, 0)
            });

            int secCnt = n.GetEffectiveSectionCount();
            int totalPages = n.GetTotalPageCountAcrossSections();
            if (secCnt > 1)
            {
                meta.Children.Add(new TextBlock
                {
                    Text = "📚 " + secCnt + "分类 · 共" + totalPages + "页",
                    FontSize = 10.5,
                    FontWeight = FontWeights.Medium,
                    Foreground = UiStyles.Brush(t.AccentHex),
                    Margin = new Thickness(0, 0, 8, 0)
                });
            }
            else if (totalPages > 1)
            {
                meta.Children.Add(new TextBlock
                {
                    Text = "📄 共" + totalPages + "页",
                    FontSize = 10.5,
                    FontWeight = FontWeights.Medium,
                    Foreground = UiStyles.Brush(t.AccentHex),
                    Margin = new Thickness(0, 0, 8, 0)
                });
            }

            if (n.IsLocked)
            {
                meta.Children.Add(new TextBlock
                {
                    Text = "🔒已锁",
                    FontSize = 10.5,
                    Foreground = UiStyles.Brush("#DC2626"),
                    Margin = new Thickness(0, 0, 8, 0)
                });
            }

            string countdown = n.GetCountdownText();
            if (!string.IsNullOrEmpty(countdown) && !n.IsCompleted)
            {
                bool overdue = countdown.StartsWith("已超时");
                meta.Children.Add(new TextBlock
                {
                    Text = "⏰ " + countdown,
                    FontSize = 10.5,
                    FontWeight = FontWeights.Medium,
                    Foreground = overdue ? UiStyles.Brush("#DC2626") : UiStyles.Brush("#D97706")
                });
            }
            center.Children.Add(meta);
            dock.Children.Add(center);

            card.Child = dock;
            return card;
        }

        private ContextMenu BuildLinkedDocContextMenu(NoteItem task, NoteItem currentDoc)
        {
            ContextMenu cm = new ContextMenu();

            MenuItem openItem = new MenuItem { Header = currentDoc != null ? ("📒 打开「" + currentDoc.Title + "」") : "📒 创建并打开关联笔记" };
            openItem.Click += delegate { _controller.OpenOrCreateLinkedDoc(task.Id, false); };
            cm.Items.Add(openItem);

            if (currentDoc != null)
            {
                MenuItem renameItem = new MenuItem { Header = "✏ 修改关联笔记名称..." };
                renameItem.Click += delegate { PromptRenameLinkedDocFromBoard(currentDoc); };
                cm.Items.Add(renameItem);
            }

            MenuItem newSepItem = new MenuItem { Header = "📄 新建独立关联笔记" };
            newSepItem.Click += delegate { _controller.OpenOrCreateLinkedDoc(task.Id, true); };
            cm.Items.Add(newSepItem);

            List<NoteItem> allDocs = _controller.GetAllLinkedDocs();
            if (allDocs.Count > 0)
            {
                MenuItem pickParent = new MenuItem { Header = "🔗 关联到已有笔记" };
                for (int i = 0; i < allDocs.Count; i++)
                {
                    NoteItem cand = allDocs[i];
                    MenuItem sub = new MenuItem
                    {
                        Header = string.IsNullOrEmpty(cand.Title) ? "关联笔记" : cand.Title,
                        IsChecked = (currentDoc != null && currentDoc.Id == cand.Id)
                    };
                    sub.Click += delegate { _controller.LinkTaskToExistingDoc(task.Id, cand.Id); };
                    pickParent.Items.Add(sub);
                }
                cm.Items.Add(pickParent);
            }

            if (currentDoc != null)
            {
                cm.Items.Add(new Separator());
                MenuItem unlinkItem = new MenuItem { Header = "✕ 解除此项关联" };
                unlinkItem.Click += delegate { _controller.UnlinkTaskDoc(task.Id); RefreshAll(); };
                cm.Items.Add(unlinkItem);
            }

            return cm;
        }

        private void PromptRenameLinkedDocFromBoard(NoteItem doc)
        {
            if (doc == null) return;
            Window dlg = new SafeDialogWindow
            {
                Title = "修改关联笔记名称",
                Width = 280,
                Height = 140,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = this,
                ResizeMode = ResizeMode.NoResize,
                Background = UiStyles.Brush("#F9FAFB")
            };
            StackPanel sp = new StackPanel { Margin = new Thickness(16) };
            TextBox tb = new TextBox { Text = doc.Title ?? "", Height = 28, FontSize = 13, Margin = new Thickness(0, 0, 0, 12), VerticalContentAlignment = VerticalAlignment.Center };
            Button ok = new Button
            {
                Content = "保存名称",
                Padding = new Thickness(12, 5, 12, 5),
                HorizontalAlignment = HorizontalAlignment.Right,
                Style = UiStyles.CreatePillButtonStyle(UiStyles.Brush("#2563EB"), UiStyles.Brush("#1D4ED8"), Brushes.White, null, 7)
            };
            ok.Click += delegate { dlg.DialogResult = true; dlg.Close(); };
            tb.KeyDown += delegate(object s, KeyEventArgs ke) { if (ke.Key == Key.Enter) { dlg.DialogResult = true; dlg.Close(); } };
            sp.Children.Add(tb);
            sp.Children.Add(ok);
            dlg.Content = sp;
            dlg.Loaded += delegate { tb.Focus(); tb.SelectAll(); };

            if (dlg.ShowDialog() == true)
            {
                string name = (tb.Text ?? "").Trim();
                if (!string.IsNullOrEmpty(name))
                {
                    _controller.RenameLinkedDoc(doc.Id, name);
                    RefreshAll();
                }
            }
        }

        private Button CreateCardMiniBtn(string text, string tip, BoardThemePreset t, Action onClick)
        {
            Button b = new Button
            {
                Content = text,
                ToolTip = tip,
                Width = 22,
                Height = 22,
                FontSize = 11.5,
                Foreground = GetSecondaryTextBrush(t),
                Style = UiStyles.CreateIconButtonStyle(6)
            };
            b.Click += delegate(object s, RoutedEventArgs e) { e.Handled = true; onClick(); };
            return b;
        }

        private bool ShowConfirmDeleteDialog(string title, string message, string confirmText)
        {
            Window dlg = new SafeDialogWindow
            {
                Title = title,
                Width = 330,
                SizeToContent = SizeToContent.Height,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = this,
                ResizeMode = ResizeMode.NoResize,
                Background = UiStyles.Brush("#FFFFFF")
            };
            StackPanel sp = new StackPanel { Margin = new Thickness(18, 16, 18, 16) };
            sp.Children.Add(new TextBlock
            {
                Text = message,
                FontSize = 13,
                Foreground = UiStyles.Brush("#1F2937"),
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 20,
                Margin = new Thickness(0, 0, 0, 16)
            });

            StackPanel btnRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            Button cancelBtn = new Button
            {
                Content = "取消",
                Padding = new Thickness(14, 5, 14, 5),
                Margin = new Thickness(0, 0, 8, 0),
                FontSize = 12.5,
                Style = UiStyles.CreatePillButtonStyle(UiStyles.Brush("#F3F4F6"), UiStyles.Brush("#E5E7EB"), UiStyles.Brush("#374151"), null, 7)
            };
            cancelBtn.Click += delegate { dlg.DialogResult = false; dlg.Close(); };

            Button confirmBtn = new Button
            {
                Content = confirmText,
                Padding = new Thickness(14, 5, 14, 5),
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Style = UiStyles.CreatePillButtonStyle(UiStyles.Brush("#DC2626"), UiStyles.Brush("#B91C1C"), Brushes.White, null, 7)
            };
            confirmBtn.Click += delegate { dlg.DialogResult = true; dlg.Close(); };

            btnRow.Children.Add(cancelBtn);
            btnRow.Children.Add(confirmBtn);
            sp.Children.Add(btnRow);
            dlg.Content = sp;
            return dlg.ShowDialog() == true;
        }

        private void RenderTimeline(BoardThemePreset t)
        {
            if (_store.Timeline == null || _store.Timeline.Count == 0)
            {
                _listPanel.Children.Add(new TextBlock
                {
                    Text = "时间轴暂无记录，新增、完成或删除便签后会自动记录在这里。",
                    Foreground = UiStyles.Brush(t.SecondaryText),
                    FontSize = 12,
                    TextWrapping = TextWrapping.Wrap,
                    TextAlignment = TextAlignment.Center,
                    Margin = new Thickness(16, 48, 16, 0)
                });
                _footerStatus.Text = "时间轴 · 自动记录操作历史";
                return;
            }

            // Top bar with Clear All Timeline button
            DockPanel tlBar = new DockPanel { Margin = new Thickness(2, 0, 2, 8) };
            Button clearAllBtn = new Button
            {
                Content = "🗑 清空时间轴",
                Padding = new Thickness(10, 4, 10, 4),
                FontSize = 11.5,
                ToolTip = "清空全部历史记录（不影响便签本身）",
                Style = UiStyles.CreatePillButtonStyle(UiStyles.Brush("#FEE2E2"), UiStyles.Brush("#FECACA"), UiStyles.Brush("#DC2626"), UiStyles.Brush("#FCA5A5"), 8)
            };
            clearAllBtn.Click += delegate
            {
                if (ShowConfirmDeleteDialog("清空时间轴", "确定要清空全部 " + _store.Timeline.Count + " 条时间轴历史记录吗？\n\n清空后无法恢复（不会影响您的便签和笔记内容）。", "确认删除"))
                {
                    _controller.ClearTimeline();
                    RefreshList();
                }
            };
            DockPanel.SetDock(clearAllBtn, Dock.Right);
            tlBar.Children.Add(clearAllBtn);
            tlBar.Children.Add(new TextBlock
            {
                Text = "共 " + _store.Timeline.Count + " 条历史记录（点右侧 🗑 可删单条）",
                FontSize = 11.5,
                Foreground = GetSecondaryTextBrush(t),
                VerticalAlignment = VerticalAlignment.Center
            });
            _listPanel.Children.Add(tlBar);

            for (int i = _store.Timeline.Count - 1; i >= 0; i--)
            {
                int entryIndex = i;
                TimelineEntry entry = _store.Timeline[i];
                DateTime dt;
                string timeStr = DateTime.TryParse(entry.TimestampIso, out dt) ? dt.ToString("MM-dd HH:mm") : "";

                double cardAlpha = Math.Max(0.22, Math.Min(1.0, _store.BoardOpacity));
                Border row = new Border
                {
                    Background = UiStyles.BrushWithAlpha(t.CardBg, cardAlpha),
                    BorderBrush = UiStyles.BrushWithAlpha(t.BorderHex, Math.Min(1.0, cardAlpha + 0.15)),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(9),
                    Padding = new Thickness(10, 7, 8, 7),
                    Margin = new Thickness(0, 0, 0, 6)
                };
                StackPanel sp = new StackPanel();
                DockPanel head = new DockPanel { Margin = new Thickness(0, 0, 0, 3) };

                StackPanel rightMeta = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                DockPanel.SetDock(rightMeta, Dock.Right);
                rightMeta.Children.Add(new TextBlock
                {
                    Text = timeStr,
                    FontSize = 10.5,
                    Foreground = UiStyles.Brush(t.SecondaryText),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 6, 0)
                });
                rightMeta.Children.Add(CreateCardMiniBtn("🗑", "删除此条记录", t, delegate
                {
                    _controller.DeleteTimelineEntry(entryIndex);
                    RefreshList();
                }));
                head.Children.Add(rightMeta);

                head.Children.Add(new TextBlock
                {
                    Text = string.Format("● {0}  [{1}]", entry.Action, entry.Category ?? "日常"),
                    FontSize = 11,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = UiStyles.Brush(t.AccentHex),
                    VerticalAlignment = VerticalAlignment.Center
                });
                sp.Children.Add(head);
                sp.Children.Add(new TextBlock
                {
                    Text = entry.Snippet ?? "",
                    FontSize = 12,
                    Foreground = UiStyles.Brush(t.PrimaryText),
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                row.Child = sp;
                _listPanel.Children.Add(row);
            }

            _footerStatus.Text = string.Format("时间轴共 {0} 条历史记录", _store.Timeline.Count);
        }

        private void CommitQuickAdd()
        {
            string text = (_quickAddBox.Text ?? "").Trim();
            if (string.IsNullOrEmpty(text)) return;

            string cat;
            bool isNoteOnly;
            if (_currentSection == BoardSection.Notes)
            {
                if (_selectedCategory != "全部" && _controller.IsNoteOnlyCategory(_selectedCategory))
                    cat = _selectedCategory;
                else
                    cat = _controller.GetFirstNoteOnlyCategory() ?? "日常笔记";
                _controller.EnsureCategoryExists(cat);
                _controller.SetCategoryNoteOnly(cat, true);
                isNoteOnly = true;
                _currentView = BoardView.Notes;
            }
            else
            {
                cat = _selectedCategory == "全部" ? _controller.GetFirstTodoCategory() : _selectedCategory;
                isNoteOnly = _controller.IsNoteOnlyCategory(cat);
            }

            bool startInProgress = (!isNoteOnly && _currentView == BoardView.Active);
            _controller.QuickAddNote(text, cat, startInProgress);
            _quickAddBox.Text = "";
            if (isNoteOnly) _currentView = BoardView.Notes;
            else if (_currentView != BoardView.Active && _currentView != BoardView.Todo) _currentView = BoardView.Todo;
            RefreshAll();
        }

        private void OpenReminderForNote(NoteItem n)
        {
            ReminderDialog dlg = new ReminderDialog(
                n.GetReminderTime(),
                n.GetRepeatMode(),
                n.ReminderSoundId,
                n.ReminderCustomSoundPath);
            dlg.Owner = this;
            if (dlg.ShowDialog() == true)
            {
                if (dlg.Cleared)
                {
                    n.ReminderTimeIso = null;
                    n.ReminderRepeat = (int)ReminderRepeatMode.None;
                    n.ReminderTriggered = false;
                }
                else if (dlg.SelectedTime.HasValue)
                {
                    n.ReminderTimeIso = dlg.SelectedTime.Value.ToString("o");
                    n.ReminderRepeat = (int)dlg.SelectedRepeat;
                    n.ReminderSoundId = dlg.SelectedSoundId;
                    n.ReminderCustomSoundPath = dlg.SelectedCustomSoundPath;
                    n.ReminderTriggered = false;
                }
                _controller.NotifyNoteUpdated(n);
                RefreshAll();
            }
        }

        private void OnToggleSearch(object sender, RoutedEventArgs e)
        {
            if (_searchContainer.Visibility == Visibility.Visible)
            {
                _searchBox.Text = "";
                _searchContainer.Visibility = Visibility.Collapsed;
            }
            else
            {
                _searchContainer.Visibility = Visibility.Visible;
                _searchBox.Focus();
            }
        }

        public void FocusSearchBox()
        {
            BringToFront();
            _searchContainer.Visibility = Visibility.Visible;
            _searchBox.Focus();
        }

        private void OnToggleThemePopup(object sender, RoutedEventArgs e) { _themePopup.IsOpen = !_themePopup.IsOpen; }
        private void OnToggleToolsPopup(object sender, RoutedEventArgs e)
        {
            _autoStartCheck.IsChecked = Win32Interop.IsAutoStartEnabled();
            _toolsPopup.IsOpen = !_toolsPopup.IsOpen;
        }

        private void OnCycleLayerMode(object sender, RoutedEventArgs e)
        {
            NoteLayerMode cur = GetLayerMode();
            if (cur == NoteLayerMode.Normal) _store.BoardLayerMode = (int)NoteLayerMode.Topmost;
            else if (cur == NoteLayerMode.Topmost) _store.BoardLayerMode = (int)NoteLayerMode.DesktopPinned;
            else _store.BoardLayerMode = (int)NoteLayerMode.Normal;
            ApplyLayerMode();
            _controller.SaveStore();
        }

        private void OnHeaderMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.LeftButton == MouseButtonState.Pressed)
            {
                Keyboard.ClearFocus();
                try { DragMove(); }
                catch { }

                EdgeDockSide edge = Win32Interop.DetectPhysicalEdge(this, 70);
                if (edge == EdgeDockSide.Left || edge == EdgeDockSide.Right)
                {
                    // Restore normal board position before tucking so next time it opens beside the queue, not half off-screen
                    Rect wa = SystemParameters.WorkArea;
                    if (edge == EdgeDockSide.Right)
                        Left = Math.Max(wa.Left + 20, wa.Right - Width - 135);
                    else
                        Left = wa.Left + 135;
                    _store.BoardLeft = Left;
                    _store.BoardTop = Top;
                    _controller.SaveStore();
                    _controller.TuckMainBoardIntoQueue(edge, Top + 40);
                }
            }
        }

        private void OnTuckNowClick(object sender, RoutedEventArgs e)
        {
            Keyboard.ClearFocus();
            Rect wa = SystemParameters.WorkArea;
            double distLeft = Math.Abs(Left - wa.Left);
            double distRight = Math.Abs((Left + Width) - wa.Right);
            EdgeDockSide side = (distLeft < distRight) ? EdgeDockSide.Left : EdgeDockSide.Right;
            _controller.TuckMainBoardIntoQueue(side, Top + 40);
        }

        private void OnGeometryChanged(object sender, EventArgs e)
        {
            if (_isLoading) return;
            if (WindowState == WindowState.Normal)
            {
                _store.BoardLeft = Left;
                _store.BoardTop = Top;
                _store.BoardWidth = Width;
                _store.BoardHeight = Height;
                _geomSaveTimer.Stop();
                _geomSaveTimer.Start();
            }
        }

        private void AddResizeThumbs(Grid container)
        {
            AddThumb(container, HorizontalAlignment.Left, VerticalAlignment.Stretch, 6, double.NaN, Cursors.SizeWE, -1, 0);
            AddThumb(container, HorizontalAlignment.Right, VerticalAlignment.Stretch, 6, double.NaN, Cursors.SizeWE, 1, 0);
            AddThumb(container, HorizontalAlignment.Stretch, VerticalAlignment.Top, double.NaN, 6, Cursors.SizeNS, 0, -1);
            AddThumb(container, HorizontalAlignment.Stretch, VerticalAlignment.Bottom, double.NaN, 6, Cursors.SizeNS, 0, 1);
            AddThumb(container, HorizontalAlignment.Left, VerticalAlignment.Top, 10, 10, Cursors.SizeNWSE, -1, -1);
            AddThumb(container, HorizontalAlignment.Right, VerticalAlignment.Top, 10, 10, Cursors.SizeNESW, 1, -1);
            AddThumb(container, HorizontalAlignment.Left, VerticalAlignment.Bottom, 10, 10, Cursors.SizeNESW, -1, 1);
            AddThumb(container, HorizontalAlignment.Right, VerticalAlignment.Bottom, 10, 10, Cursors.SizeNWSE, 1, 1);
        }

        private void AddThumb(Grid container, HorizontalAlignment ha, VerticalAlignment va, double w, double h, Cursor cursor, int dx, int dy)
        {
            Thumb t = new Thumb { HorizontalAlignment = ha, VerticalAlignment = va, Opacity = 0, Cursor = cursor };
            if (!double.IsNaN(w)) t.Width = w;
            if (!double.IsNaN(h)) t.Height = h;
            t.DragDelta += delegate(object s, DragDeltaEventArgs e)
            {
                if (dx == 1) Width = Math.Max(MinWidth, Width + e.HorizontalChange);
                else if (dx == -1)
                {
                    double nw = Width - e.HorizontalChange;
                    if (nw >= MinWidth) { Left += e.HorizontalChange; Width = nw; }
                }
                if (dy == 1) Height = Math.Max(MinHeight, Height + e.VerticalChange);
                else if (dy == -1)
                {
                    double nh = Height - e.VerticalChange;
                    if (nh >= MinHeight) { Top += e.VerticalChange; Height = nh; }
                }
            };
            container.Children.Add(t);
        }

        private void OnExportText()
        {
            SaveFileDialog dlg = new SaveFileDialog
            {
                Title = "导出全部便签为文本",
                Filter = "文本文件 (*.txt)|*.txt",
                FileName = "桌面便签导出_" + DateTime.Now.ToString("yyyyMMdd") + ".txt"
            };
            if (dlg.ShowDialog(this) == true)
            {
                try { _controller.ExportPlainText(dlg.FileName); MessageBox.Show("导出成功！", "完成", MessageBoxButton.OK, MessageBoxImage.Information); }
                catch (Exception ex) { MessageBox.Show("导出失败：" + ex.Message, "错误", MessageBoxButton.OK, MessageBoxImage.Error); }
            }
        }

        private void OnExportBackup()
        {
            SaveFileDialog dlg = new SaveFileDialog
            {
                Title = "一键备份全部便签（含格式与图片）",
                Filter = "便签备份文件 (*.json)|*.json",
                FileName = "桌面便签备份_" + DateTime.Now.ToString("yyyyMMdd_HHmm") + ".json"
            };
            if (dlg.ShowDialog(this) == true)
            {
                try { _controller.ExportBackup(dlg.FileName); MessageBox.Show("备份成功！", "完成", MessageBoxButton.OK, MessageBoxImage.Information); }
                catch (Exception ex) { MessageBox.Show("备份失败：" + ex.Message, "错误", MessageBoxButton.OK, MessageBoxImage.Error); }
            }
        }

        private void OnImportBackup()
        {
            OpenFileDialog dlg = new OpenFileDialog { Title = "选择便签备份文件恢复", Filter = "便签备份文件 (*.json)|*.json" };
            if (dlg.ShowDialog(this) == true)
            {
                if (MessageBox.Show("恢复备份将覆盖当前便签数据，确定继续吗？", "确认恢复", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
                {
                    try { _controller.ImportBackup(dlg.FileName); RefreshAll(); MessageBox.Show("备份恢复成功！", "完成", MessageBoxButton.OK, MessageBoxImage.Information); }
                    catch (Exception ex) { MessageBox.Show("恢复失败：" + ex.Message, "错误", MessageBoxButton.OK, MessageBoxImage.Error); }
                }
            }
        }

        public void BringToFront()
        {
            if (!IsVisible) Show();
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            if (GetLayerMode() == NoteLayerMode.DesktopPinned) { ApplyLayerMode(); return; }
            bool wasTop = Topmost;
            Topmost = true;
            Activate();
            Topmost = wasTop;
        }

        public void ForceClose()
        {
            if (_geomSaveTimer != null && _geomSaveTimer.IsEnabled)
            {
                _geomSaveTimer.Stop();
                _controller.SaveStore();
            }
            _allowClose = true;
            Close();
        }

        private void OnWindowClosing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (!_allowClose) { e.Cancel = true; Hide(); return; }
            if (_hwndSource != null) _hwndSource.RemoveHook(WndProc);
        }
    }
}
