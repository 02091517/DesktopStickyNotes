using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace DesktopStickyNotes
{
    public class NoteWindow : Window
    {
        public NoteItem Note { get; private set; }
        private readonly AppController _controller;
        private readonly StorageService _storage;

        private class PageSnapshot
        {
            public byte[] XamlBytes;
            public string CustomTitle;
            public List<int> TodoStates;
            public List<string> Attachments;
            public List<string> Headings;
        }

        private class HeadingToggleState
        {
            public int Level;
            public bool IsCollapsed;
            public Paragraph HostParagraph;
            public RichTextBox HostEditor;
            public Button ToggleButton;
            public List<Block> HiddenBlocks;

            public HeadingToggleState()
            {
                HiddenBlocks = new List<Block>();
            }
        }

        private Border _outerBorder;
        private Border _headerBorder;
        private ScrollViewer _sectionTabsScroll;
        private StackPanel _sectionTabsPanel;
        private Border _pageNavStrip;
        private ScrollViewer _pageNavScroll;
        private StackPanel _pageNavButtonsPanel;
        private ScrollViewer _pagesScrollViewer;
        private StackPanel _pagesStack;
        private Border _toolbarBorder;
        private WrapPanel _formatToolbarPanel;
        private RichTextBox _editor;
        private readonly List<SafeRichTextBox> _pageEditors = new List<SafeRichTextBox>();
        private readonly List<Border> _pageCards = new List<Border>();
        private readonly List<Button> _pageNavPills = new List<Button>();
        private readonly List<TextBlock> _pageHeaderTitles = new List<TextBlock>();
        private readonly HashSet<object> _wiredUiElements = new HashSet<object>();
        private TextBlock _reminderBadge;
        private TextBlock _lockBadge;
        private Button _pinButton;
        private Button _lockButton;
        private Button _settingsButton;
        private Popup _settingsPopup;
        private Popup _colorTextPopup;
        private Popup _highlightPopup;
        private Popup _typographyPopup;
        private Popup _listSymbolPopup;
        private Popup _headingPopup;

        private DispatcherTimer _saveTimer;
        private bool _isLoading;
        private bool _allowClose;
        private bool _suppressScrollSpy;
        private int _currentSectionIndex;
        private int _currentPageIndex;
        private Image _resizingImage;
        private Point _imgResizeStartPt;
        private double _imgResizeStartW;
        private double _imgResizeAspect;
        private HwndSource _hwndSource;

        private NoteSectionInfo ActiveSection
        {
            get
            {
                Note.EnsureSectionsInitialized();
                if (_currentSectionIndex < 0) _currentSectionIndex = 0;
                if (_currentSectionIndex >= Note.Sections.Count) _currentSectionIndex = Note.Sections.Count - 1;
                return Note.Sections[_currentSectionIndex];
            }
        }

        private ComboBox _categoryCombo;
        private ComboBox _fontCombo;
        private TextBlock _fontSizeLabel;
        private TextBlock _typoScopeLabel;
        private Slider _fontSizeSlider;
        private TextBlock _typoFontSizeLabel;
        private Slider _lineSpacingSlider;
        private TextBlock _lineSpacingLabel;
        private Slider _letterSpacingSlider;
        private TextBlock _letterSpacingLabel;
        private Slider _opacitySlider;
        private TextBlock _opacityLabel;

        public NoteWindow(NoteItem note, AppController controller, StorageService storage)
        {
            Note = note;
            _controller = controller;
            _storage = storage;

            _saveTimer = new DispatcherTimer();
            _saveTimer.Interval = TimeSpan.FromMilliseconds(450);
            _saveTimer.Tick += OnSaveTimerTick;

            ConfigureWindow();
            BuildUI();
            LoadNoteData();
        }

        protected override AutomationPeer OnCreateAutomationPeer()
        {
            return new SafeWindowAutomationPeer(this);
        }

        private void ConfigureWindow()
        {
            Title = "便签";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            ResizeMode = ResizeMode.NoResize;
            MinWidth = 240;
            MinHeight = 200;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            TextOptions.SetTextRenderingMode(this, TextRenderingMode.ClearType);

            double waLeft = SystemParameters.WorkArea.Left;
            double waTop = SystemParameters.WorkArea.Top;
            double waWidth = SystemParameters.WorkArea.Width;
            double waHeight = SystemParameters.WorkArea.Height;

            double w = Math.Max(240, Note.Width);
            double h = Math.Max(200, Note.Height);
            double x = Note.Left;
            double y = Note.Top;

            if (x < waLeft || x > waLeft + waWidth - 80)
                x = waLeft + Math.Max(40, (waWidth - w) / 2);
            if (y < waTop || y > waTop + waHeight - 80)
                y = waTop + Math.Max(40, (waHeight - h) / 2);

            Left = x;
            Top = y;
            Width = w;
            Height = h;
            Note.Left = x;
            Note.Top = y;

            SourceInitialized += OnSourceInitialized;
            LocationChanged += OnGeometryChanged;
            SizeChanged += OnGeometryChanged;
            Deactivated += delegate
            {
                EndImageResize();
                if (_settingsPopup != null) _settingsPopup.IsOpen = false;
                if (_colorTextPopup != null) _colorTextPopup.IsOpen = false;
                if (_highlightPopup != null) _highlightPopup.IsOpen = false;
                if (_typographyPopup != null) _typographyPopup.IsOpen = false;
                if (_listSymbolPopup != null) _listSymbolPopup.IsOpen = false;
                if (_headingPopup != null) _headingPopup.IsOpen = false;
                if (Mouse.Captured != null) Mouse.Capture(null);
            };
            PreviewMouseMove += OnWindowPreviewMouseMoveForImageResize;
            PreviewMouseLeftButtonUp += delegate { EndImageResize(); };
            Closing += OnWindowClosing;
            PreviewKeyDown += OnWindowPreviewKeyDown;
        }

        private void OnSourceInitialized(object sender, EventArgs e)
        {
            Win32Interop.HideFromAltTab(this);
            _hwndSource = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
            if (_hwndSource != null)
            {
                _hwndSource.AddHook(WndProc);
            }
            ApplyLayerMode();
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == Win32Interop.WM_WINDOWPOSCHANGING && Note.GetLayerMode() == NoteLayerMode.DesktopPinned)
            {
                Win32Interop.WINDOWPOS pos = (Win32Interop.WINDOWPOS)Marshal.PtrToStructure(lParam, typeof(Win32Interop.WINDOWPOS));
                pos.hwndInsertAfter = Win32Interop.HWND_BOTTOM;
                pos.flags &= ~Win32Interop.SWP_NOZORDER;
                Marshal.StructureToPtr(pos, lParam, true);
            }
            return IntPtr.Zero;
        }

        private void BuildUI()
        {
            Resources.Add(typeof(ScrollBar), UiStyles.CreateThinScrollBarStyle());

            Grid rootWrapper = new Grid();
            rootWrapper.Margin = new Thickness(12);

            Border shadowLayer = new Border
            {
                CornerRadius = new CornerRadius(14),
                Background = UiStyles.Brush(1, 0, 0, 0),
                IsHitTestVisible = false,
                Effect = new DropShadowEffect
                {
                    Color = Colors.Black,
                    BlurRadius = 16,
                    ShadowDepth = 3,
                    Opacity = 0.16
                }
            };
            rootWrapper.Children.Add(shadowLayer);

            _outerBorder = new Border();
            _outerBorder.CornerRadius = new CornerRadius(14);
            _outerBorder.BorderThickness = new Thickness(1);

            Grid mainGrid = new Grid();
            mainGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(44) });
            mainGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            mainGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            mainGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // 1. Header Bar (drag area, prevents accidental text editing)
            _headerBorder = new Border();
            _headerBorder.CornerRadius = new CornerRadius(13, 13, 0, 0);
            _headerBorder.Cursor = Cursors.SizeAll;
            _headerBorder.MouseLeftButtonDown += OnHeaderMouseDown;

            Grid headerContainer = new Grid();
            // Subtle centered drag handle pill at very top
            Border dragPill = new Border
            {
                Width = 34,
                Height = 3.5,
                CornerRadius = new CornerRadius(2),
                Background = UiStyles.Brush(42, 0, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 5, 0, 0),
                IsHitTestVisible = false
            };
            headerContainer.Children.Add(dragPill);

            DockPanel headerDock = new DockPanel();
            headerDock.LastChildFill = true;
            headerDock.Margin = new Thickness(8, 6, 8, 2);

            // Right-side header buttons
            StackPanel rightBtns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(rightBtns, Dock.Right);

            _pinButton = CreateIconButton("📌", "切换层级：普通 / 置顶 / 固定桌面", OnCycleLayerMode);
            _lockButton = CreateIconButton("🔓", "锁定/解锁（防误改）", OnToggleLock);
            Button alarmBtn = CreateIconButton("⏰", "设置提醒闹钟", OnOpenReminder);
            Button tuckBtn = CreateIconButton("❯", "收回至边缘胶囊队列（也可直接拖到边缘松手收回）", OnTuckNoteNowClick);
            _settingsButton = CreateIconButton("⚙", "外观、分类、透明度与更多", OnToggleSettings);
            Button hideBtn = CreateIconButton("—", "收起回胶囊队列", OnHideNote);

            if (Note.IsLinkedDoc)
            {
                alarmBtn.Visibility = Visibility.Collapsed;
                tuckBtn.Visibility = Visibility.Collapsed;
                hideBtn.Content = "✕";
                hideBtn.ToolTip = "关闭关联笔记（内容已自动保存）";
            }

            rightBtns.Children.Add(_pinButton);
            rightBtns.Children.Add(_lockButton);
            rightBtns.Children.Add(alarmBtn);
            rightBtns.Children.Add(tuckBtn);
            rightBtns.Children.Add(_settingsButton);
            rightBtns.Children.Add(hideBtn);
            headerDock.Children.Add(rightBtns);

            // Left-side: + New button, 1st-tier Section Tabs (horizontally scrollable), and compact badges
            DockPanel leftDock = new DockPanel { LastChildFill = true, VerticalAlignment = VerticalAlignment.Center };

            if (!Note.IsLinkedDoc)
            {
                Button newBtn = CreateIconButton("＋", "新建一条便签 (Ctrl+Alt+N)", OnNewNoteClick);
                newBtn.FontWeight = FontWeights.Bold;
                newBtn.FontSize = 14;
                DockPanel.SetDock(newBtn, Dock.Left);
                leftDock.Children.Add(newBtn);
            }

            StackPanel statusBadges = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(statusBadges, Dock.Right);

            _lockBadge = new TextBlock
            {
                Text = "🔒",
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(2, 0, 2, 0),
                ToolTip = "已锁定",
                Visibility = Visibility.Collapsed
            };
            statusBadges.Children.Add(_lockBadge);

            _reminderBadge = new TextBlock
            {
                FontSize = 11,
                FontWeight = FontWeights.Medium,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4, 0, 4, 0),
                Foreground = new SolidColorBrush(Color.FromRgb(190, 70, 20)),
                Cursor = Cursors.Hand,
                Visibility = Visibility.Collapsed,
                ToolTip = "点击修改提醒时间"
            };
            _reminderBadge.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                OnOpenReminder(s, null);
            };
            statusBadges.Children.Add(_reminderBadge);
            leftDock.Children.Add(statusBadges);

            _sectionTabsScroll = new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(2, 0, 4, 0)
            };
            _sectionTabsScroll.PreviewMouseWheel += delegate(object s, MouseWheelEventArgs e)
            {
                double next = _sectionTabsScroll.HorizontalOffset - (e.Delta * 0.4);
                if (next < 0) next = 0;
                if (next > _sectionTabsScroll.ScrollableWidth) next = _sectionTabsScroll.ScrollableWidth;
                _sectionTabsScroll.ScrollToHorizontalOffset(next);
                e.Handled = true;
            };
            _sectionTabsPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            _sectionTabsScroll.Content = _sectionTabsPanel;
            leftDock.Children.Add(_sectionTabsScroll);

            headerDock.Children.Add(leftDock);
            headerContainer.Children.Add(headerDock);
            _headerBorder.Child = headerContainer;
            Grid.SetRow(_headerBorder, 0);
            mainGrid.Children.Add(_headerBorder);

            // 2. Quick-Jump Page Navigation Strip (auto-hidden when only 1 page)
            _pageNavStrip = new Border
            {
                Background = UiStyles.Brush(10, 0, 0, 0),
                BorderBrush = UiStyles.Brush(22, 0, 0, 0),
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(8, 4, 8, 4),
                Visibility = Visibility.Collapsed
            };
            _pageNavScroll = new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            _pageNavScroll.PreviewMouseWheel += delegate(object s, MouseWheelEventArgs e)
            {
                double next = _pageNavScroll.HorizontalOffset - (e.Delta * 0.4);
                if (next < 0) next = 0;
                if (next > _pageNavScroll.ScrollableWidth) next = _pageNavScroll.ScrollableWidth;
                _pageNavScroll.ScrollToHorizontalOffset(next);
                e.Handled = true;
            };
            _pageNavButtonsPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            _pageNavScroll.Content = _pageNavButtonsPanel;
            _pageNavStrip.Child = _pageNavScroll;
            Grid.SetRow(_pageNavStrip, 1);
            mainGrid.Children.Add(_pageNavStrip);

            // 3. Word-Style Continuous Vertical Multi-Page ScrollViewer
            _pagesScrollViewer = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Background = Brushes.Transparent,
                CanContentScroll = false
            };
            _pagesScrollViewer.PreviewMouseWheel += OnPagesPreviewMouseWheel;
            _pagesScrollViewer.ScrollChanged += OnPagesScrollChanged;
            _pagesScrollViewer.SizeChanged += delegate { UpdateSinglePageMinHeight(); };

            _pagesStack = new StackPanel
            {
                Orientation = Orientation.Vertical
            };
            _pagesScrollViewer.Content = _pagesStack;

            Grid.SetRow(_pagesScrollViewer, 2);
            mainGrid.Children.Add(_pagesScrollViewer);

            // 4. Bottom Floating Pill Formatting Toolbar (pure formatting, single clean row)
            _toolbarBorder = new Border();
            _toolbarBorder.Background = UiStyles.Brush(14, 0, 0, 0);
            _toolbarBorder.CornerRadius = new CornerRadius(10);
            _toolbarBorder.Margin = new Thickness(10, 2, 10, 9);
            _toolbarBorder.Padding = new Thickness(5, 4, 5, 4);
            _toolbarBorder.Opacity = 0.25;

            _formatToolbarPanel = new WrapPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

            Button boldBtn = CreateToolbarButton("B", "加粗 (Ctrl+B)", OnToggleBold);
            boldBtn.FontWeight = FontWeights.Bold;
            _formatToolbarPanel.Children.Add(boldBtn);

            Button textColorBtn = CreateToolbarButton("A", "文字颜色", OnOpenTextColorPopup);
            textColorBtn.Foreground = UiStyles.Brush("#DC2626");
            textColorBtn.FontWeight = FontWeights.Bold;
            _formatToolbarPanel.Children.Add(textColorBtn);

            Button highlightBtn = CreateToolbarButton("重点", "标记重点高亮", OnOpenHighlightPopup);
            _formatToolbarPanel.Children.Add(highlightBtn);

            Button typoBtn = CreateToolbarButton("Aa 排版", "调节字体大小、行间距、字间距（选中文字可局部调节）", OnOpenTypographyPopup);
            _formatToolbarPanel.Children.Add(typoBtn);

            Button listBtn = CreateToolbarButton("1. 序号", "插入 1–10 独立序号与项目小符号", OnOpenListSymbolPopup);
            _formatToolbarPanel.Children.Add(listBtn);

            Button headingBtn = CreateToolbarButton("H 标题", "设置可折叠大纲标题（标题1 / 标题2 / 标题3 / 正文）", OnOpenHeadingPopup);
            _formatToolbarPanel.Children.Add(headingBtn);

            Button todoBtn = CreateToolbarButton("☑ 待办", "插入待办勾选框", OnInsertCheckbox);
            _formatToolbarPanel.Children.Add(todoBtn);

            Button imgBtn = CreateToolbarButton("🖼 贴图", "插入图片（也可直接 Ctrl+V 粘贴截图或拖入图片）", OnInsertImage);
            _formatToolbarPanel.Children.Add(imgBtn);

            Button attBtn = CreateToolbarButton("📎 附件", "插入本地文档/文件附件（也可直接拖入任意文档）", OnInsertAttachment);
            _formatToolbarPanel.Children.Add(attBtn);

            Button delBtn = CreateToolbarButton("🗑", "删除选中图片/文字（未选中时删除整篇便签）", OnDeleteNote);
            delBtn.Margin = new Thickness(2, 0, 0, 0);
            _formatToolbarPanel.Children.Add(delBtn);

            _toolbarBorder.Child = _formatToolbarPanel;
            Grid.SetRow(_toolbarBorder, 3);
            mainGrid.Children.Add(_toolbarBorder);

            MouseEnter += delegate
            {
                AnimateToolbarOpacity(1.0);
            };
            MouseLeave += delegate
            {
                if (!IsActive || !IsKeyboardFocusWithin)
                {
                    if (!_settingsPopup.IsOpen && !_colorTextPopup.IsOpen && !_highlightPopup.IsOpen && !_typographyPopup.IsOpen && !_listSymbolPopup.IsOpen && !_headingPopup.IsOpen)
                    {
                        AnimateToolbarOpacity(0.2);
                    }
                }
            };

            _outerBorder.Child = mainGrid;
            rootWrapper.Children.Add(_outerBorder);
            AddResizeThumbs(rootWrapper);

            BuildPopups(textColorBtn, highlightBtn, typoBtn, listBtn, headingBtn);
            Content = rootWrapper;
        }

        private void AnimateToolbarOpacity(double target)
        {
            if (_toolbarBorder == null) return;
            DoubleAnimation anim = new DoubleAnimation(target, TimeSpan.FromMilliseconds(180));
            _toolbarBorder.BeginAnimation(UIElement.OpacityProperty, anim);
        }

        private void AddResizeThumbs(Grid container)
        {
            // Edges
            AddThumb(container, HorizontalAlignment.Left, VerticalAlignment.Stretch, 6, double.NaN, Cursors.SizeWE, -1, 0);
            AddThumb(container, HorizontalAlignment.Right, VerticalAlignment.Stretch, 6, double.NaN, Cursors.SizeWE, 1, 0);
            AddThumb(container, HorizontalAlignment.Stretch, VerticalAlignment.Top, double.NaN, 6, Cursors.SizeNS, 0, -1);
            AddThumb(container, HorizontalAlignment.Stretch, VerticalAlignment.Bottom, double.NaN, 6, Cursors.SizeNS, 0, 1);
            // Corners
            AddThumb(container, HorizontalAlignment.Left, VerticalAlignment.Top, 10, 10, Cursors.SizeNWSE, -1, -1);
            AddThumb(container, HorizontalAlignment.Right, VerticalAlignment.Top, 10, 10, Cursors.SizeNESW, 1, -1);
            AddThumb(container, HorizontalAlignment.Left, VerticalAlignment.Bottom, 10, 10, Cursors.SizeNESW, -1, 1);
            AddThumb(container, HorizontalAlignment.Right, VerticalAlignment.Bottom, 10, 10, Cursors.SizeNWSE, 1, 1);
        }

        private void AddThumb(Grid container, HorizontalAlignment ha, VerticalAlignment va, double w, double h, Cursor cursor, int dx, int dy)
        {
            Thumb t = new Thumb
            {
                HorizontalAlignment = ha,
                VerticalAlignment = va,
                Opacity = 0,
                Cursor = cursor
            };
            if (!double.IsNaN(w)) t.Width = w;
            if (!double.IsNaN(h)) t.Height = h;

            t.DragDelta += delegate(object s, DragDeltaEventArgs e)
            {
                if (dx == 1)
                {
                    Width = Math.Max(MinWidth, Width + e.HorizontalChange);
                }
                else if (dx == -1)
                {
                    double nextW = Width - e.HorizontalChange;
                    if (nextW >= MinWidth)
                    {
                        Left += e.HorizontalChange;
                        Width = nextW;
                    }
                }

                if (dy == 1)
                {
                    Height = Math.Max(MinHeight, Height + e.VerticalChange);
                }
                else if (dy == -1)
                {
                    double nextH = Height - e.VerticalChange;
                    if (nextH >= MinHeight)
                    {
                        Top += e.VerticalChange;
                        Height = nextH;
                    }
                }
            };
            container.Children.Add(t);
        }

        private void BuildPopups(Button textColorBtn, Button highlightBtn, Button typoBtn, Button listBtn, Button headingBtn)
        {
            // Collapsible Outline Heading popup (H1 / H2 / H3 / Body + Collapse/Expand All)
            _headingPopup = new Popup
            {
                PlacementTarget = headingBtn,
                Placement = PlacementMode.Top,
                StaysOpen = false,
                AllowsTransparency = true
            };
            Border headBorder = CreatePopupContainer();
            headBorder.Width = 225;
            StackPanel headStack = new StackPanel();
            headStack.Children.Add(new TextBlock
            {
                Text = "大纲标题（点击行首 ▾ / ▸ 折叠内容）",
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = UiStyles.Brush("#374151"),
                Margin = new Thickness(0, 0, 0, 6)
            });

            Button h1Btn = CreateSmallActionBtn("H1  标题 1（大标题 · 可折叠）", delegate { ApplyHeadingLevel(1); _headingPopup.IsOpen = false; });
            h1Btn.FontSize = 13.5;
            h1Btn.FontWeight = FontWeights.Bold;
            h1Btn.HorizontalAlignment = HorizontalAlignment.Stretch;
            h1Btn.HorizontalContentAlignment = HorizontalAlignment.Left;
            h1Btn.Margin = new Thickness(0, 0, 0, 4);
            headStack.Children.Add(h1Btn);

            Button h2Btn = CreateSmallActionBtn("H2  标题 2（中标题 · 可折叠）", delegate { ApplyHeadingLevel(2); _headingPopup.IsOpen = false; });
            h2Btn.FontSize = 12.5;
            h2Btn.FontWeight = FontWeights.Bold;
            h2Btn.HorizontalAlignment = HorizontalAlignment.Stretch;
            h2Btn.HorizontalContentAlignment = HorizontalAlignment.Left;
            h2Btn.Margin = new Thickness(0, 0, 0, 4);
            headStack.Children.Add(h2Btn);

            Button h3Btn = CreateSmallActionBtn("H3  标题 3（小标题 · 可折叠）", delegate { ApplyHeadingLevel(3); _headingPopup.IsOpen = false; });
            h3Btn.FontSize = 11.5;
            h3Btn.FontWeight = FontWeights.SemiBold;
            h3Btn.HorizontalAlignment = HorizontalAlignment.Stretch;
            h3Btn.HorizontalContentAlignment = HorizontalAlignment.Left;
            h3Btn.Margin = new Thickness(0, 0, 0, 6);
            headStack.Children.Add(h3Btn);

            Button bodyBtn = CreateSmallActionBtn("¶   还原为普通正文", delegate { ApplyHeadingLevel(0); _headingPopup.IsOpen = false; });
            bodyBtn.HorizontalAlignment = HorizontalAlignment.Stretch;
            bodyBtn.HorizontalContentAlignment = HorizontalAlignment.Left;
            bodyBtn.Margin = new Thickness(0, 0, 0, 6);
            headStack.Children.Add(bodyBtn);

            Grid foldRow = new Grid();
            foldRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            foldRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Button foldAllBtn = CreateSmallActionBtn("▸ 全部折叠", delegate { SetAllHeadingsCollapsed(true); _headingPopup.IsOpen = false; });
            foldAllBtn.Margin = new Thickness(0, 0, 3, 0);
            Grid.SetColumn(foldAllBtn, 0);
            foldRow.Children.Add(foldAllBtn);

            Button unfoldAllBtn = CreateSmallActionBtn("▾ 全部展开", delegate { SetAllHeadingsCollapsed(false); _headingPopup.IsOpen = false; });
            unfoldAllBtn.Margin = new Thickness(3, 0, 0, 0);
            Grid.SetColumn(unfoldAllBtn, 1);
            foldRow.Children.Add(unfoldAllBtn);
            headStack.Children.Add(foldRow);

            headBorder.Child = headStack;
            _headingPopup.Child = headBorder;

            // Numbering & Bullet Symbols popup (Individual 1-10 buttons per style!)
            _listSymbolPopup = new Popup
            {
                PlacementTarget = listBtn,
                Placement = PlacementMode.Top,
                StaysOpen = false,
                AllowsTransparency = true
            };
            Border listBorder = CreatePopupContainer();
            listBorder.Width = 310;
            StackPanel listStack = new StackPanel();

            AddNumberRowToPopup(listStack, "汉字序号（点单个插入，多选自动连编）", "cn");
            AddNumberRowToPopup(listStack, "括号汉字", "cn_paren");
            AddNumberRowToPopup(listStack, "数字序号", "num_dot");
            AddNumberRowToPopup(listStack, "括号数字", "num_paren");
            AddNumberRowToPopup(listStack, "圆圈序号", "circle");

            listStack.Children.Add(new TextBlock
            {
                Text = "项目小符号",
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = UiStyles.Brush("#4B5563"),
                Margin = new Thickness(0, 2, 0, 4)
            });

            WrapPanel symWrap = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
            string[] bullets = { "•", "▪", "▸", "★", "◆", "✓", "→", "⚡" };
            for (int i = 0; i < bullets.Length; i++)
            {
                string sym = bullets[i];
                Button sb = CreateSmallActionBtn(sym, delegate
                {
                    ApplyListStyle("bullet", sym, 1);
                    _listSymbolPopup.IsOpen = false;
                });
                sb.MinWidth = 26;
                sb.Padding = new Thickness(5, 2, 5, 2);
                sb.Margin = new Thickness(0, 0, 4, 3);
                symWrap.Children.Add(sb);
            }
            listStack.Children.Add(symWrap);

            Button clearListBtn = CreateSmallActionBtn("✕ 清除当前/选中行首序号与符号", delegate
            {
                ApplyListStyle("clear", null, 1);
                _listSymbolPopup.IsOpen = false;
            });
            clearListBtn.HorizontalAlignment = HorizontalAlignment.Stretch;
            clearListBtn.Margin = new Thickness(0);
            listStack.Children.Add(clearListBtn);

            listBorder.Child = listStack;
            _listSymbolPopup.Child = listBorder;

            // Typography popup (Font Size, Line Spacing, Letter Spacing)
            _typographyPopup = new Popup
            {
                PlacementTarget = typoBtn,
                Placement = PlacementMode.Top,
                StaysOpen = false,
                AllowsTransparency = true
            };
            Border typoBorder = CreatePopupContainer();
            typoBorder.Width = 248;
            StackPanel typoStack = new StackPanel();

            _typoScopeLabel = new TextBlock
            {
                Text = "📄 调整整篇（选中文字可局部调字号）",
                FontSize = 11,
                FontWeight = FontWeights.Medium,
                Foreground = UiStyles.Brush("#6B7280"),
                Margin = new Thickness(0, 0, 0, 7)
            };
            typoStack.Children.Add(_typoScopeLabel);

            // 1. Font Size
            DockPanel fsHead = new DockPanel { Margin = new Thickness(0, 0, 0, 2) };
            _typoFontSizeLabel = new TextBlock { Text = "14 px", FontSize = 11.5, Foreground = UiStyles.Brush("#6B7280") };
            DockPanel.SetDock(_typoFontSizeLabel, Dock.Right);
            fsHead.Children.Add(_typoFontSizeLabel);
            fsHead.Children.Add(new TextBlock { Text = "字体大小", FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = UiStyles.Brush("#111827") });
            typoStack.Children.Add(fsHead);

            _fontSizeSlider = new Slider { Minimum = 10, Maximum = 36, Value = 14, TickFrequency = 1, IsSnapToTickEnabled = true, Margin = new Thickness(0, 0, 0, 8) };
            _fontSizeSlider.ValueChanged += OnFontSizeSliderChanged;
            typoStack.Children.Add(_fontSizeSlider);

            // 2. Line Spacing
            DockPanel lsHead = new DockPanel { Margin = new Thickness(0, 0, 0, 2) };
            _lineSpacingLabel = new TextBlock { Text = "1.5x", FontSize = 11.5, Foreground = UiStyles.Brush("#6B7280") };
            DockPanel.SetDock(_lineSpacingLabel, Dock.Right);
            lsHead.Children.Add(_lineSpacingLabel);
            lsHead.Children.Add(new TextBlock { Text = "行间距", FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = UiStyles.Brush("#111827") });
            typoStack.Children.Add(lsHead);

            _lineSpacingSlider = new Slider { Minimum = 1.0, Maximum = 2.6, Value = 1.5, TickFrequency = 0.1, IsSnapToTickEnabled = true, Margin = new Thickness(0, 0, 0, 8) };
            _lineSpacingSlider.ValueChanged += OnLineSpacingSliderChanged;
            typoStack.Children.Add(_lineSpacingSlider);

            // 3. Letter Spacing
            DockPanel csHead = new DockPanel { Margin = new Thickness(0, 0, 0, 2) };
            _letterSpacingLabel = new TextBlock { Text = "默认 (0)", FontSize = 11.5, Foreground = UiStyles.Brush("#6B7280") };
            DockPanel.SetDock(_letterSpacingLabel, Dock.Right);
            csHead.Children.Add(_letterSpacingLabel);
            csHead.Children.Add(new TextBlock { Text = "字间距", FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = UiStyles.Brush("#111827") });
            typoStack.Children.Add(csHead);

            _letterSpacingSlider = new Slider { Minimum = 0, Maximum = 4, Value = 0, TickFrequency = 1, IsSnapToTickEnabled = true, Margin = new Thickness(0, 0, 0, 4) };
            _letterSpacingSlider.ValueChanged += OnLetterSpacingSliderChanged;
            typoStack.Children.Add(_letterSpacingSlider);

            typoBorder.Child = typoStack;
            _typographyPopup.Child = typoBorder;

            // Text color popup
            _colorTextPopup = new Popup
            {
                PlacementTarget = textColorBtn,
                Placement = PlacementMode.Top,
                StaysOpen = false,
                AllowsTransparency = true
            };
            Border tcBorder = CreatePopupContainer();
            StackPanel tcPanel = new StackPanel { Orientation = Orientation.Horizontal };
            string[] fgColors = { "#2B2B2B", "#D93025", "#1A73E8", "#188038", "#E37400", "#8E24AA" };
            string[] fgNames = { "默认黑", "红色", "蓝色", "绿色", "橙色", "紫色" };
            for (int i = 0; i < fgColors.Length; i++)
            {
                string hex = fgColors[i];
                Button b = new Button
                {
                    Width = 22,
                    Height = 22,
                    Margin = new Thickness(3),
                    Style = UiStyles.CreateCircleSwatchStyle(BrushFromHex(hex), UiStyles.Brush(45, 0, 0, 0)),
                    ToolTip = fgNames[i]
                };
                b.Click += delegate
                {
                    ApplyForegroundColor(hex);
                    _colorTextPopup.IsOpen = false;
                };
                tcPanel.Children.Add(b);
            }
            tcBorder.Child = tcPanel;
            _colorTextPopup.Child = tcBorder;

            // Highlight popup
            _highlightPopup = new Popup
            {
                PlacementTarget = highlightBtn,
                Placement = PlacementMode.Top,
                StaysOpen = false,
                AllowsTransparency = true
            };
            Border hlBorder = CreatePopupContainer();
            StackPanel hlPanel = new StackPanel { Orientation = Orientation.Horizontal };
            string[] hlColors = { "#FFF176", "#FFCCBC", "#C8E6C9", "#BBDEFB", "#F8BBD0", "" };
            string[] hlNames = { "黄色荧光", "橙红标记", "绿色标记", "蓝色标记", "粉色标记", "清除标记" };
            for (int i = 0; i < hlColors.Length; i++)
            {
                string hex = hlColors[i];
                Button b = new Button
                {
                    Width = 22,
                    Height = 22,
                    Margin = new Thickness(3),
                    Content = string.IsNullOrEmpty(hex) ? "✕" : "",
                    FontSize = 10,
                    Style = UiStyles.CreateCircleSwatchStyle(
                        string.IsNullOrEmpty(hex) ? Brushes.White : BrushFromHex(hex),
                        UiStyles.Brush(55, 0, 0, 0)),
                    ToolTip = hlNames[i]
                };
                b.Click += delegate
                {
                    ApplyHighlightColor(hex);
                    _highlightPopup.IsOpen = false;
                };
                hlPanel.Children.Add(b);
            }
            hlBorder.Child = hlPanel;
            _highlightPopup.Child = hlBorder;

            // Settings popup
            _settingsPopup = new Popup
            {
                PlacementTarget = _settingsButton,
                Placement = PlacementMode.Bottom,
                StaysOpen = false,
                AllowsTransparency = true
            };
            Border setBorder = CreatePopupContainer();
            setBorder.Width = 245;
            StackPanel setStack = new StackPanel();

            // Colors
            setStack.Children.Add(new TextBlock { Text = "便签颜色", FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 5) });
            WrapPanel colorRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
            for (int i = 0; i < NoteColorPreset.All.Count; i++)
            {
                NoteColorPreset preset = NoteColorPreset.All[i];
                Button cb = new Button
                {
                    Width = 24,
                    Height = 24,
                    Margin = new Thickness(3),
                    Style = UiStyles.CreateCircleSwatchStyle(BrushFromHex(preset.HeaderHex), BrushFromHex(preset.BorderHex)),
                    ToolTip = preset.Name
                };
                cb.Click += delegate
                {
                    Note.ColorId = preset.Id;
                    ApplyTheme();
                    SaveMetadataImmediate();
                };
                colorRow.Children.Add(cb);
            }
            setStack.Children.Add(colorRow);

            // Category
            setStack.Children.Add(new TextBlock { Text = "分类 / 标签（可直接输入自定义）", FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
            _categoryCombo = new ComboBox { IsEditable = true, Margin = new Thickness(0, 0, 0, 8), Height = 26 };
            _categoryCombo.SelectionChanged += OnCategoryChanged;
            _categoryCombo.LostFocus += OnCategoryTextCommitted;
            _categoryCombo.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Enter) OnCategoryTextCommitted(s, e);
            };
            setStack.Children.Add(_categoryCombo);

            // Layer mode
            setStack.Children.Add(new TextBlock { Text = "窗口层级模式", FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
            StackPanel modeRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            Button mNormal = CreateSmallActionBtn("普通跟随", delegate { SetLayerMode(NoteLayerMode.Normal); });
            Button mTop = CreateSmallActionBtn("置顶显示", delegate { SetLayerMode(NoteLayerMode.Topmost); });
            Button mDesk = CreateSmallActionBtn("固定桌面", delegate { SetLayerMode(NoteLayerMode.DesktopPinned); });
            modeRow.Children.Add(mNormal);
            modeRow.Children.Add(mTop);
            modeRow.Children.Add(mDesk);
            setStack.Children.Add(modeRow);

            // Opacity
            DockPanel opHeader = new DockPanel { Margin = new Thickness(0, 0, 0, 2) };
            _opacityLabel = new TextBlock { Text = "100%", FontSize = 11, Foreground = Brushes.DimGray };
            DockPanel.SetDock(_opacityLabel, Dock.Right);
            opHeader.Children.Add(_opacityLabel);
            opHeader.Children.Add(new TextBlock { Text = "透明度", FontSize = 12, FontWeight = FontWeights.SemiBold });
            setStack.Children.Add(opHeader);

            _opacitySlider = new Slider { Minimum = 0.20, Maximum = 1.0, Value = 1.0, TickFrequency = 0.05, IsSnapToTickEnabled = true, Margin = new Thickness(0, 0, 0, 8) };
            _opacitySlider.ValueChanged += OnOpacitySliderChanged;
            setStack.Children.Add(_opacitySlider);

            // Font
            setStack.Children.Add(new TextBlock { Text = "字体与字号", FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
            DockPanel fontRow = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            StackPanel sizeBtns = new StackPanel { Orientation = Orientation.Horizontal };
            DockPanel.SetDock(sizeBtns, Dock.Right);
            Button szDec = CreateSmallActionBtn("A-", delegate { ChangeFontSize(-1); });
            _fontSizeLabel = new TextBlock { Text = "14", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 4, 0), FontSize = 12 };
            Button szInc = CreateSmallActionBtn("A+", delegate { ChangeFontSize(1); });
            sizeBtns.Children.Add(szDec);
            sizeBtns.Children.Add(_fontSizeLabel);
            sizeBtns.Children.Add(szInc);
            fontRow.Children.Add(sizeBtns);

            _fontCombo = new ComboBox { Height = 24, Margin = new Thickness(0, 0, 6, 0) };
            for (int i = 0; i < BoardThemePreset.FontOptions.Length; i++)
                _fontCombo.Items.Add(BoardThemePreset.FontOptions[i][1]);
            _fontCombo.SelectionChanged += OnFontFamilyChanged;
            fontRow.Children.Add(_fontCombo);
            setStack.Children.Add(fontRow);

            // Manager & Delete row
            DockPanel bottomRow = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
            Button mgrBtn = CreateSmallActionBtn("📋 便签管理/搜索", delegate
            {
                _settingsPopup.IsOpen = false;
                _controller.ShowManagerWindow();
            });
            bottomRow.Children.Add(mgrBtn);
            setStack.Children.Add(bottomRow);

            setBorder.Child = setStack;
            _settingsPopup.Child = setBorder;
        }

        private Border CreatePopupContainer()
        {
            return new Border
            {
                Background = Brushes.White,
                BorderBrush = UiStyles.Brush("#E5E7EB"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(12),
                Effect = new DropShadowEffect { BlurRadius = 16, ShadowDepth = 4, Opacity = 0.16 }
            };
        }

        private Button CreateIconButton(string content, string tooltip, RoutedEventHandler handler)
        {
            Button btn = new Button
            {
                Content = content,
                ToolTip = tooltip,
                Width = 26,
                Height = 26,
                FontSize = 12,
                Style = UiStyles.CreateIconButtonStyle(13),
                Foreground = UiStyles.Brush(190, 35, 35, 35)
            };
            btn.Click += handler;
            return btn;
        }

        private Button CreateToolbarButton(string content, string tooltip, RoutedEventHandler handler)
        {
            Button btn = new Button
            {
                Content = content,
                ToolTip = tooltip,
                Focusable = false,
                Height = 24,
                MinWidth = 24,
                Padding = new Thickness(6, 0, 6, 0),
                Margin = new Thickness(0, 0, 2, 0),
                FontSize = 11.5,
                Style = UiStyles.CreatePillButtonStyle(
                    Brushes.Transparent,
                    UiStyles.Brush(26, 0, 0, 0),
                    UiStyles.Brush("#374151"),
                    null,
                    7)
            };
            btn.Click += handler;
            return btn;
        }

        private Button CreateSheetHeaderBtn(string content, string tooltip, RoutedEventHandler handler)
        {
            Button btn = new Button
            {
                Content = content,
                ToolTip = tooltip,
                Height = 19,
                MinWidth = 20,
                Padding = new Thickness(4, 0, 4, 0),
                Margin = new Thickness(2, 0, 0, 0),
                FontSize = 10,
                Style = UiStyles.CreatePillButtonStyle(
                    Brushes.Transparent,
                    UiStyles.Brush(28, 0, 0, 0),
                    UiStyles.Brush(185, 30, 30, 30),
                    null,
                    5)
            };
            btn.Click += handler;
            return btn;
        }

        private Button CreateSmallActionBtn(string text, Action onClick)
        {
            Button b = new Button
            {
                Content = text,
                Padding = new Thickness(8, 4, 8, 4),
                Margin = new Thickness(0, 0, 4, 0),
                FontSize = 11.5,
                Style = UiStyles.CreatePillButtonStyle(
                    UiStyles.Brush("#F3F4F6"),
                    UiStyles.Brush("#E5E7EB"),
                    UiStyles.Brush("#1F2937"),
                    UiStyles.Brush("#E5E7EB"),
                    7)
            };
            b.Click += delegate { onClick(); };
            return b;
        }

        private void LoadNoteData()
        {
            _isLoading = true;
            try
            {
                Note.EnsureSectionsInitialized();
                _currentSectionIndex = Note.CurrentSectionIndex;
                if (_currentSectionIndex < 0) _currentSectionIndex = 0;
                if (_currentSectionIndex >= Note.Sections.Count) _currentSectionIndex = Note.Sections.Count - 1;
                Note.CurrentSectionIndex = _currentSectionIndex;

                NoteSectionInfo sec = ActiveSection;
                _currentPageIndex = sec.GetEffectivePageIndex();
                sec.PageCount = sec.GetEffectivePageCount();
                sec.CurrentPageIndex = _currentPageIndex;

                RebuildSectionTabsUI();
                RebuildPagesUI();
                ApplyTheme();
                ApplyOpacity();
                ApplyFont();
                ApplyLockState();
                UpdateCategoryUI();
                UpdateReminderBadge();
                SyncTypographySliders();

                int initialPage = _currentPageIndex;
                if (initialPage > 0)
                {
                    Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(delegate
                    {
                        ScrollToPage(initialPage, false);
                    }));
                }
            }
            finally
            {
                _isLoading = false;
            }
        }

        private void RebuildSectionTabsUI()
        {
            if (_sectionTabsPanel == null) return;
            Note.EnsureSectionsInitialized();
            _sectionTabsPanel.Children.Clear();

            int secCount = Note.Sections.Count;
            if (_currentSectionIndex < 0) _currentSectionIndex = 0;
            if (_currentSectionIndex >= secCount) _currentSectionIndex = secCount - 1;

            string accentHex = string.Equals(Note.ColorId, "gray", StringComparison.OrdinalIgnoreCase) ? "#2563EB" : "#D97706";
            Brush activeBorder = BrushFromHex(accentHex);

            for (int s = 0; s < secCount; s++)
            {
                int capturedSec = s;
                NoteSectionInfo sec = Note.Sections[s];
                bool isActive = (s == _currentSectionIndex);
                string rawTitle = string.IsNullOrWhiteSpace(sec.Title) ? ("笔记 " + (s + 1)) : sec.Title;
                string shortName = rawTitle.Length > 10 ? rawTitle.Substring(0, 10) + "…" : rawTitle;
                string display;
                if (secCount == 1 && Note.IsLinkedDoc)
                    display = "📒 " + shortName;
                else
                    display = isActive ? ("● " + shortName) : shortName;

                Button tabBtn = new Button
                {
                    Content = display,
                    Height = isActive ? 24 : 22,
                    Padding = isActive ? new Thickness(9, 0, 9, 0) : new Thickness(8, 0, 8, 0),
                    Margin = new Thickness(0, 0, 4, 0),
                    FontSize = isActive ? 11.5 : 11,
                    FontWeight = isActive ? FontWeights.Bold : FontWeights.Normal,
                    Opacity = isActive ? 1.0 : 0.72,
                    VerticalAlignment = VerticalAlignment.Center,
                    ToolTip = string.Format("{0}（共 {1} 页 · 点击切换，双击或右键重命名/移动/删除）", rawTitle, sec.GetEffectivePageCount()),
                    Style = isActive
                        ? UiStyles.CreatePillButtonStyle(
                            UiStyles.Brush(248, 255, 255, 255),
                            Brushes.White,
                            UiStyles.Brush("#0F172A"),
                            activeBorder,
                            9)
                        : UiStyles.CreatePillButtonStyle(
                            UiStyles.Brush(16, 0, 0, 0),
                            UiStyles.Brush(34, 0, 0, 0),
                            UiStyles.Brush(165, 35, 35, 35),
                            null,
                            9)
                };

                tabBtn.PreviewMouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
                {
                    if (e.ClickCount == 2 && !Note.IsLocked)
                    {
                        e.Handled = true;
                        PromptRenameSection(capturedSec);
                    }
                };
                tabBtn.Click += delegate
                {
                    if (capturedSec != _currentSectionIndex)
                    {
                        SwitchToSection(capturedSec);
                    }
                    else if (secCount == 1 && !Note.IsLocked)
                    {
                        if (Note.IsLinkedDoc) PromptRenameSection(0);
                        else OnToggleSettings(tabBtn, null);
                    }
                };
                tabBtn.ContextMenu = BuildSectionTabContextMenu(capturedSec, secCount);
                _sectionTabsPanel.Children.Add(tabBtn);

                if (isActive)
                {
                    Button activeBtnRef = tabBtn;
                    Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(delegate
                    {
                        try { activeBtnRef.BringIntoView(); } catch { }
                    }));
                }
            }

            if (!Note.IsLocked)
            {
                Button addSecBtn = new Button
                {
                    Content = "＋分类",
                    Height = 21,
                    Padding = new Thickness(7, 0, 7, 0),
                    Margin = new Thickness(1, 0, 2, 0),
                    FontSize = 10.5,
                    FontWeight = FontWeights.SemiBold,
                    VerticalAlignment = VerticalAlignment.Center,
                    ToolTip = "新增一个一级分类（拥有独立的 1、2、3… 子页面）",
                    Style = UiStyles.CreatePillButtonStyle(
                        UiStyles.Brush(18, 0, 0, 0),
                        UiStyles.Brush(36, 0, 0, 0),
                        UiStyles.Brush(200, 25, 25, 25),
                        null,
                        9)
                };
                addSecBtn.Click += delegate { PromptAddNewSection(); };
                _sectionTabsPanel.Children.Add(addSecBtn);

                // Only show quick "＋新页" on Row 0 when 1 section & 1 page (Row 1 is auto-hidden)
                if (secCount == 1 && ActiveSection.GetEffectivePageCount() <= 1)
                {
                    Button addPageBtn = new Button
                    {
                        Content = "＋新页",
                        Height = 21,
                        Padding = new Thickness(7, 0, 7, 0),
                        Margin = new Thickness(1, 0, 2, 0),
                        FontSize = 10.5,
                        FontWeight = FontWeights.SemiBold,
                        VerticalAlignment = VerticalAlignment.Center,
                        ToolTip = "在当前分类下新增第 2 页（开启 Word 式连续分页）",
                        Style = UiStyles.CreatePillButtonStyle(
                            UiStyles.Brush(18, 0, 0, 0),
                            UiStyles.Brush(36, 0, 0, 0),
                            UiStyles.Brush(200, 25, 25, 25),
                            null,
                            9)
                    };
                    addPageBtn.Click += delegate { AddNewPageAtEnd(); };
                    _sectionTabsPanel.Children.Add(addPageBtn);
                }
            }
        }

        private ContextMenu BuildSectionTabContextMenu(int secIdx, int totalSec)
        {
            ContextMenu cm = new ContextMenu();
            if (secIdx != _currentSectionIndex)
            {
                MenuItem openMi = new MenuItem { Header = "📂 切换到此分类" };
                openMi.Click += delegate { SwitchToSection(secIdx); };
                cm.Items.Add(openMi);
            }
            if (!Note.IsLocked)
            {
                if (cm.Items.Count > 0) cm.Items.Add(new Separator());
                MenuItem renameMi = new MenuItem { Header = "✏ 重命名此分类..." };
                renameMi.Click += delegate { PromptRenameSection(secIdx); };
                cm.Items.Add(renameMi);

                MenuItem addMi = new MenuItem { Header = "＋ 新建分类..." };
                addMi.Click += delegate { PromptAddNewSection(); };
                cm.Items.Add(addMi);

                if (secIdx > 0)
                {
                    MenuItem leftMi = new MenuItem { Header = "← 左移此分类" };
                    leftMi.Click += delegate { MoveSection(secIdx, secIdx - 1); };
                    cm.Items.Add(leftMi);
                }
                if (secIdx < totalSec - 1)
                {
                    MenuItem rightMi = new MenuItem { Header = "→ 右移此分类" };
                    rightMi.Click += delegate { MoveSection(secIdx, secIdx + 1); };
                    cm.Items.Add(rightMi);
                }
                if (totalSec > 1)
                {
                    cm.Items.Add(new Separator());
                    MenuItem delMi = new MenuItem { Header = "🗑 删除此分类及其全部页面" };
                    delMi.Click += delegate { DeleteSectionAt(secIdx); };
                    cm.Items.Add(delMi);
                }
            }
            return cm;
        }

        private void SwitchToSection(int targetSecIdx)
        {
            Note.EnsureSectionsInitialized();
            if (targetSecIdx < 0) targetSecIdx = 0;
            if (targetSecIdx >= Note.Sections.Count) targetSecIdx = Note.Sections.Count - 1;
            if (targetSecIdx == _currentSectionIndex) return;

            _saveTimer.Stop();
            SaveNow();

            _currentSectionIndex = targetSecIdx;
            Note.CurrentSectionIndex = _currentSectionIndex;
            _currentPageIndex = ActiveSection.GetEffectivePageIndex();

            _isLoading = true;
            try
            {
                RebuildSectionTabsUI();
                RebuildPagesUI();
                SyncTypographySliders();
            }
            finally
            {
                _isLoading = false;
            }

            SaveMetadataImmediate();
            int targetPage = _currentPageIndex;
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(delegate
            {
                ScrollToPage(targetPage, true);
            }));
        }

        private void PromptAddNewSection()
        {
            if (Note.IsLocked) return;
            Note.EnsureSectionsInitialized();
            string defaultName = "笔记 " + (Note.Sections.Count + 1);

            Window dlg = new SafeDialogWindow
            {
                Title = "新建一级分类",
                Width = 290,
                Height = 148,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = this,
                ResizeMode = ResizeMode.NoResize,
                Background = UiStyles.Brush("#F9FAFB")
            };
            StackPanel sp = new StackPanel { Margin = new Thickness(16) };
            sp.Children.Add(new TextBlock
            {
                Text = "分类名称（每个分类拥有独立的 1、2、3… 子页面）：",
                FontSize = 11.5,
                Foreground = UiStyles.Brush("#4B5563"),
                Margin = new Thickness(0, 0, 0, 6)
            });
            TextBox tb = new TextBox
            {
                Text = defaultName,
                Height = 28,
                FontSize = 13,
                Margin = new Thickness(0, 0, 0, 10),
                VerticalContentAlignment = VerticalAlignment.Center
            };
            Button ok = new Button
            {
                Content = "创建分类",
                Padding = new Thickness(14, 4, 14, 4),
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
                if (string.IsNullOrEmpty(name)) name = defaultName;

                _saveTimer.Stop();
                SaveNow();

                NoteSectionInfo newSec = new NoteSectionInfo
                {
                    Id = "s_" + Guid.NewGuid().ToString("N").Substring(0, 8),
                    Title = name,
                    PageCount = 1,
                    CurrentPageIndex = 0
                };
                Note.Sections.Add(newSec);
                _currentSectionIndex = Note.Sections.Count - 1;
                Note.CurrentSectionIndex = _currentSectionIndex;
                _currentPageIndex = 0;

                _isLoading = true;
                try
                {
                    RebuildSectionTabsUI();
                    RebuildPagesUI();
                    SyncTypographySliders();
                }
                finally
                {
                    _isLoading = false;
                }

                SaveNow();
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(delegate
                {
                    ScrollToPage(0, true);
                }));
            }
        }

        private void PromptRenameSection(int secIdx)
        {
            if (Note.IsLocked) return;
            Note.EnsureSectionsInitialized();
            if (secIdx < 0 || secIdx >= Note.Sections.Count) return;

            Window dlg = new SafeDialogWindow
            {
                Title = "修改分类名称",
                Width = 280,
                Height = 140,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = this,
                ResizeMode = ResizeMode.NoResize,
                Background = UiStyles.Brush("#F9FAFB")
            };
            StackPanel sp = new StackPanel { Margin = new Thickness(16) };
            TextBox tb = new TextBox
            {
                Text = Note.Sections[secIdx].Title ?? "",
                Height = 28,
                FontSize = 13,
                Margin = new Thickness(0, 0, 0, 12),
                VerticalContentAlignment = VerticalAlignment.Center
            };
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
                    Note.Sections[secIdx].Title = name;
                    if (Note.IsLinkedDoc && secIdx == 0)
                    {
                        _controller.RenameLinkedDoc(Note.Id, name);
                    }
                    RebuildSectionTabsUI();
                    SaveMetadataImmediate();
                }
            }
        }

        private void MoveSection(int fromIdx, int toIdx)
        {
            if (Note.IsLocked) return;
            Note.EnsureSectionsInitialized();
            if (fromIdx < 0 || fromIdx >= Note.Sections.Count || toIdx < 0 || toIdx >= Note.Sections.Count || fromIdx == toIdx) return;

            _saveTimer.Stop();
            SaveNow();

            NoteSectionInfo tmp = Note.Sections[fromIdx];
            Note.Sections[fromIdx] = Note.Sections[toIdx];
            Note.Sections[toIdx] = tmp;

            if (_currentSectionIndex == fromIdx) _currentSectionIndex = toIdx;
            else if (_currentSectionIndex == toIdx) _currentSectionIndex = fromIdx;
            Note.CurrentSectionIndex = _currentSectionIndex;

            RebuildSectionTabsUI();
            SaveMetadataImmediate();
        }

        private void DeleteSectionAt(int delIdx)
        {
            if (Note.IsLocked) return;
            Note.EnsureSectionsInitialized();
            if (Note.Sections.Count <= 1 || delIdx < 0 || delIdx >= Note.Sections.Count) return;

            NoteSectionInfo target = Note.Sections[delIdx];
            string secTitle = string.IsNullOrWhiteSpace(target.Title) ? ("笔记 " + (delIdx + 1)) : target.Title;
            if (MessageBox.Show(
                string.Format("确定删除分类「{0}」及其包含的全部 {1} 个页面吗？删除后无法恢复。", secTitle, target.GetEffectivePageCount()),
                "删除分类确认",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning) != MessageBoxResult.Yes)
            {
                return;
            }

            _saveTimer.Stop();
            SaveNow();

            _storage.DeleteSectionContent(Note.Id, target.Id);
            Note.Sections.RemoveAt(delIdx);

            if (delIdx < _currentSectionIndex) _currentSectionIndex--;
            if (_currentSectionIndex >= Note.Sections.Count) _currentSectionIndex = Note.Sections.Count - 1;
            if (_currentSectionIndex < 0) _currentSectionIndex = 0;
            Note.CurrentSectionIndex = _currentSectionIndex;
            _currentPageIndex = ActiveSection.GetEffectivePageIndex();

            _isLoading = true;
            try
            {
                RebuildSectionTabsUI();
                RebuildPagesUI();
                UpdateNotePlainTextSummary();
            }
            finally
            {
                _isLoading = false;
            }
            SaveMetadataImmediate();
        }

        private SafeRichTextBox CreatePageEditor(int pageIndex)
        {
            NoteColorPreset preset = NoteColorPreset.GetById(Note.ColorId);
            string ff = string.IsNullOrEmpty(Note.FontFamily) ? "Microsoft YaHei UI" : Note.FontFamily;
            double fs = Note.FontSize < 10 ? 14 : Note.FontSize;

            SafeRichTextBox ed = new SafeRichTextBox();
            ed.Background = Brushes.Transparent;
            ed.BorderThickness = new Thickness(0);
            ed.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
            ed.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            ed.AcceptsReturn = true;
            ed.AcceptsTab = true;
            ed.IsDocumentEnabled = true;
            ed.IsInactiveSelectionHighlightEnabled = true;
            ed.SpellCheck.IsEnabled = false;
            ed.IsReadOnly = Note.IsLocked;
            ed.Foreground = BrushFromHex(preset.TextHex);
            ed.FontFamily = new FontFamily(ff);
            ed.FontSize = fs;
            ed.Document.FontFamily = new FontFamily(ff);
            ed.Document.FontSize = fs;
            ed.Document.PagePadding = new Thickness(0);
            ed.Document.LineStackingStrategy = LineStackingStrategy.MaxHeight;

            int capturedIdx = pageIndex;
            ed.GotKeyboardFocus += delegate
            {
                SetActivePage(capturedIdx);
                AnimateToolbarOpacity(1.0);
            };
            ed.PreviewMouseDown += delegate
            {
                SetActivePage(capturedIdx);
            };
            ed.LostKeyboardFocus += delegate
            {
                if (!IsMouseOver) AnimateToolbarOpacity(0.18);
            };
            ed.TextChanged += delegate
            {
                if (_isLoading) return;
                ScheduleSave();
                UpdateNavPillLabel(capturedIdx);
            };
            ed.SelectionChanged += delegate
            {
                if (_isLoading) return;
                if (ed.IsKeyboardFocusWithin)
                {
                    EnsureCaretVisibleInScrollViewer(ed);
                }
            };
            ed.AllowDrop = true;
            ed.PreviewDragOver += OnEditorPreviewDragOver;
            ed.PreviewDrop += delegate(object s, DragEventArgs e)
            {
                OnEditorPreviewDrop(ed, capturedIdx, e);
            };
            DataObject.AddPastingHandler(ed, OnEditorPasting);
            DataObject.AddCopyingHandler(ed, OnEditorCopying);
            return ed;
        }

        private void RebuildPagesUI()
        {
            NoteSectionInfo sec = ActiveSection;
            int total = sec.GetEffectivePageCount();
            if (_currentPageIndex < 0) _currentPageIndex = 0;
            if (_currentPageIndex >= total) _currentPageIndex = total - 1;
            sec.CurrentPageIndex = _currentPageIndex;

            _pagesStack.Children.Clear();
            _pageEditors.Clear();
            _pageCards.Clear();
            _pageHeaderTitles.Clear();
            _wiredUiElements.Clear();

            for (int pIdx = 0; pIdx < total; pIdx++)
            {
                int capturedIdx = pIdx;
                SafeRichTextBox ed = CreatePageEditor(pIdx);
                ed.Document.Blocks.Clear();
                bool loaded = _storage.LoadFlowDocument(Note.Id, sec.Id, pIdx, ed.Document);
                if (!loaded)
                {
                    if (string.IsNullOrEmpty(sec.Id) && pIdx == 0 && !string.IsNullOrEmpty(Note.PlainText))
                    {
                        ed.Document.Blocks.Add(new Paragraph(new Run(Note.PlainText)));
                    }
                    else
                    {
                        ed.Document.Blocks.Add(new Paragraph());
                    }
                }
                RestoreSavedCheckBoxesForEditor(ed, pIdx);
                RestoreSavedAttachmentsForEditor(ed, pIdx);
                RewireCheckBoxesAndImagesForEditor(ed);
                ApplyLineSpacingToEditor(ed);
                RestoreSavedHeadingsForEditor(ed, pIdx);

                _pageEditors.Add(ed);

                ed.Padding = new Thickness(12, 8, 12, 12);
                ed.MinHeight = (total == 1) ? 180 : 165;

                Border card = new Border
                {
                    CornerRadius = new CornerRadius(10),
                    BorderThickness = new Thickness(1),
                    Margin = new Thickness(10, pIdx == 0 ? 8 : 4, 10, 8)
                };

                StackPanel cardStack = new StackPanel { Orientation = Orientation.Vertical };

                // Word-style Sheet Header Divider Bar (always shown so 1-page <-> 2-page transitions never look like pages vanished)
                Border sheetHeader = new Border
                {
                    Height = 25,
                    CornerRadius = new CornerRadius(9, 9, 0, 0),
                    Background = UiStyles.Brush(15, 0, 0, 0),
                    BorderBrush = UiStyles.Brush(18, 0, 0, 0),
                    BorderThickness = new Thickness(0, 0, 0, 1),
                    Padding = new Thickness(9, 0, 5, 0)
                };

                DockPanel hdrDock = new DockPanel { LastChildFill = true };

                if (!Note.IsLocked)
                {
                    StackPanel hdrBtns = new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    DockPanel.SetDock(hdrBtns, Dock.Right);

                    hdrBtns.Children.Add(CreateSheetHeaderBtn("✎", "修改本页标题", delegate { PromptRenamePageTitle(capturedIdx); }));
                    if (pIdx > 0)
                        hdrBtns.Children.Add(CreateSheetHeaderBtn("↑", "与上一页交换位置", delegate { MovePage(capturedIdx, capturedIdx - 1); }));
                    if (pIdx < total - 1)
                        hdrBtns.Children.Add(CreateSheetHeaderBtn("↓", "与下一页交换位置", delegate { MovePage(capturedIdx, capturedIdx + 1); }));
                    hdrBtns.Children.Add(CreateSheetHeaderBtn("＋", "在此页下方插入新页", delegate { InsertPageAfter(capturedIdx); }));
                    if (total > 1)
                        hdrBtns.Children.Add(CreateSheetHeaderBtn("🗑", "删除本页", delegate { DeletePageAt(capturedIdx); }));

                    hdrDock.Children.Add(hdrBtns);
                }

                TextBlock titleTb = new TextBlock
                {
                    Text = GetSheetHeaderText(pIdx),
                    FontSize = 11,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = UiStyles.Brush(180, 25, 25, 25),
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Cursor = Note.IsLocked ? Cursors.Arrow : Cursors.Hand,
                    ToolTip = Note.IsLocked ? null : "点击修改本页标题"
                };
                if (!Note.IsLocked)
                {
                    titleTb.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
                    {
                        e.Handled = true;
                        PromptRenamePageTitle(capturedIdx);
                    };
                }
                _pageHeaderTitles.Add(titleTb);
                hdrDock.Children.Add(titleTb);
                sheetHeader.Child = hdrDock;

                cardStack.Children.Add(sheetHeader);
                cardStack.Children.Add(ed);
                card.Child = cardStack;

                _pageCards.Add(card);
                _pagesStack.Children.Add(card);
            }

            if (total >= 2 && !Note.IsLocked)
            {
                Button footerAddBtn = new Button
                {
                    Content = "＋ 点击新增下一页",
                    Height = 28,
                    Margin = new Thickness(10, 0, 10, 10),
                    FontSize = 11.5,
                    FontWeight = FontWeights.SemiBold,
                    Style = UiStyles.CreatePillButtonStyle(
                        UiStyles.Brush(14, 0, 0, 0),
                        UiStyles.Brush(28, 0, 0, 0),
                        UiStyles.Brush(185, 30, 30, 30),
                        UiStyles.Brush(28, 0, 0, 0),
                        8)
                };
                footerAddBtn.Click += delegate { AddNewPageAtEnd(); };
                _pagesStack.Children.Add(footerAddBtn);
            }

            _editor = _pageEditors[_currentPageIndex];
            RebuildPageNavStrip();
            ApplyPageCardsTheme();
            UpdateSinglePageMinHeight();
        }

        private void UpdateSinglePageMinHeight()
        {
            if (_pagesScrollViewer == null || _pageEditors.Count != 1) return;
            double vh = _pagesScrollViewer.ViewportHeight;
            _pageEditors[0].MinHeight = Math.Max(140, vh > 55 ? vh - 46 : 160);
        }

        private string GetSheetHeaderText(int pageIndex)
        {
            string custom = ActiveSection.GetPageCustomTitle(pageIndex);
            if (!string.IsNullOrEmpty(custom))
                return string.Format("📄 第 {0} 页 · {1}", pageIndex + 1, custom);
            return string.Format("📄 第 {0} 页", pageIndex + 1);
        }

        private string GetNavPillText(int pageIndex)
        {
            string custom = ActiveSection.GetPageCustomTitle(pageIndex);
            if (!string.IsNullOrEmpty(custom))
            {
                string shortTitle = custom.Length > 7 ? custom.Substring(0, 7) + "…" : custom;
                return string.Format("{0} · {1}", pageIndex + 1, shortTitle);
            }
            if (pageIndex >= 0 && pageIndex < _pageEditors.Count)
            {
                string plain = ExtractPlainText(_pageEditors[pageIndex].Document);
                if (!string.IsNullOrWhiteSpace(plain))
                {
                    string firstLine = plain.Replace("\r", "\n").Split('\n')[0].Trim();
                    if (firstLine.StartsWith("[ ] ") || firstLine.StartsWith("[x] "))
                        firstLine = firstLine.Substring(4).Trim();
                    if (!string.IsNullOrEmpty(firstLine))
                    {
                        string shortLine = firstLine.Length > 5 ? firstLine.Substring(0, 5) + "…" : firstLine;
                        return string.Format("{0} · {1}", pageIndex + 1, shortLine);
                    }
                }
            }
            return string.Format("第 {0} 页", pageIndex + 1);
        }

        private void UpdateNavPillLabel(int pageIndex)
        {
            if (pageIndex >= 0 && pageIndex < _pageNavPills.Count)
            {
                _pageNavPills[pageIndex].Content = GetNavPillText(pageIndex);
            }
        }

        private void RebuildPageNavStrip()
        {
            if (_pageNavStrip == null || _pageNavButtonsPanel == null) return;
            _pageNavButtonsPanel.Children.Clear();
            _pageNavPills.Clear();

            NoteSectionInfo sec = ActiveSection;
            int total = sec.GetEffectivePageCount();
            int secCount = Note.GetEffectiveSectionCount();
            if (secCount <= 1 && total <= 1)
            {
                _pageNavStrip.Visibility = Visibility.Collapsed;
                return;
            }

            _pageNavStrip.Visibility = Visibility.Visible;
            for (int i = 0; i < total; i++)
            {
                int capturedIdx = i;
                Button pill = new Button
                {
                    Content = GetNavPillText(i),
                    Height = 22,
                    Padding = new Thickness(8, 0, 8, 0),
                    Margin = new Thickness(0, 0, 4, 0),
                    FontSize = 11,
                    ToolTip = string.Format("点击跳转到第 {0} 页（右键可改名/插入/调序/删除）", i + 1)
                };
                pill.Click += delegate { ScrollToPage(capturedIdx, true); };
                pill.ContextMenu = BuildPagePillContextMenu(capturedIdx, total);
                _pageNavPills.Add(pill);
                _pageNavButtonsPanel.Children.Add(pill);
            }

            if (!Note.IsLocked)
            {
                Button addPill = new Button
                {
                    Content = "＋新页",
                    Height = 22,
                    Padding = new Thickness(7, 0, 7, 0),
                    Margin = new Thickness(0, 0, 2, 0),
                    FontSize = 10.5,
                    FontWeight = FontWeights.SemiBold,
                    ToolTip = "在当前分类末尾新增一页",
                    Style = UiStyles.CreatePillButtonStyle(
                        UiStyles.Brush(18, 0, 0, 0),
                        UiStyles.Brush(36, 0, 0, 0),
                        UiStyles.Brush(190, 30, 30, 30),
                        null,
                        7)
                };
                addPill.Click += delegate { AddNewPageAtEnd(); };
                _pageNavButtonsPanel.Children.Add(addPill);
            }

            RefreshActivePageVisuals();
        }

        private ContextMenu BuildPagePillContextMenu(int pageIndex, int total)
        {
            ContextMenu cm = new ContextMenu();
            MenuItem jumpMi = new MenuItem { Header = "📄 跳转到第 " + (pageIndex + 1) + " 页" };
            jumpMi.Click += delegate { ScrollToPage(pageIndex, true); };
            cm.Items.Add(jumpMi);

            if (!Note.IsLocked)
            {
                cm.Items.Add(new Separator());
                MenuItem renameMi = new MenuItem { Header = "✏ 修改本页标题..." };
                renameMi.Click += delegate { PromptRenamePageTitle(pageIndex); };
                cm.Items.Add(renameMi);

                MenuItem insMi = new MenuItem { Header = "＋ 在此页下方插入新页" };
                insMi.Click += delegate { InsertPageAfter(pageIndex); };
                cm.Items.Add(insMi);

                if (pageIndex > 0)
                {
                    MenuItem upMi = new MenuItem { Header = "↑ 上移本页" };
                    upMi.Click += delegate { MovePage(pageIndex, pageIndex - 1); };
                    cm.Items.Add(upMi);
                }
                if (pageIndex < total - 1)
                {
                    MenuItem downMi = new MenuItem { Header = "↓ 下移本页" };
                    downMi.Click += delegate { MovePage(pageIndex, pageIndex + 1); };
                    cm.Items.Add(downMi);
                }
                if (total > 1)
                {
                    cm.Items.Add(new Separator());
                    MenuItem delMi = new MenuItem { Header = "🗑 删除本页" };
                    delMi.Click += delegate { DeletePageAt(pageIndex); };
                    cm.Items.Add(delMi);
                }
            }
            return cm;
        }

        private void SetActivePage(int pageIndex)
        {
            if (pageIndex < 0 || pageIndex >= _pageEditors.Count) return;
            bool changed = (_currentPageIndex != pageIndex || _editor != _pageEditors[pageIndex]);
            _currentPageIndex = pageIndex;
            ActiveSection.CurrentPageIndex = _currentPageIndex;
            if (string.IsNullOrEmpty(ActiveSection.Id)) Note.CurrentPageIndex = _currentPageIndex;
            _editor = _pageEditors[pageIndex];

            // Clear stale selections on other pages so formatting always targets the active page
            if (changed)
            {
                for (int i = 0; i < _pageEditors.Count; i++)
                {
                    if (i != pageIndex && !_pageEditors[i].Selection.IsEmpty)
                    {
                        try { _pageEditors[i].Selection.Select(_pageEditors[i].CaretPosition, _pageEditors[i].CaretPosition); }
                        catch { }
                    }
                }
                RefreshActivePageVisuals();
            }
        }

        private RichTextBox GetTargetEditor()
        {
            if (_editor != null && _editor.Selection != null && !_editor.Selection.IsEmpty)
                return _editor;
            for (int i = 0; i < _pageEditors.Count; i++)
            {
                if (_pageEditors[i].Selection != null && !_pageEditors[i].Selection.IsEmpty)
                {
                    SetActivePage(i);
                    return _pageEditors[i];
                }
            }
            for (int i = 0; i < _pageEditors.Count; i++)
            {
                if (_pageEditors[i].IsKeyboardFocusWithin)
                {
                    SetActivePage(i);
                    return _pageEditors[i];
                }
            }
            return _editor;
        }

        private void RefreshActivePageVisuals()
        {
            NoteColorPreset preset = NoteColorPreset.GetById(Note.ColorId);
            for (int i = 0; i < _pageNavPills.Count; i++)
            {
                bool active = (i == _currentPageIndex);
                Button pill = _pageNavPills[i];
                pill.FontWeight = active ? FontWeights.Bold : FontWeights.Normal;
                pill.Style = UiStyles.CreatePillButtonStyle(
                    active ? UiStyles.Brush(225, 255, 255, 255) : UiStyles.Brush(16, 0, 0, 0),
                    active ? UiStyles.Brush(240, 255, 255, 255) : UiStyles.Brush(32, 0, 0, 0),
                    active ? UiStyles.Brush("#111827") : UiStyles.Brush(175, 30, 30, 30),
                    active ? BrushFromHex(preset.BorderHex) : null,
                    7);
                if (active)
                {
                    try { pill.BringIntoView(); } catch { }
                }
            }

            ApplyPageCardsTheme();
        }

        private void ApplyPageCardsTheme()
        {
            if (_pageCards.Count == 0) return;
            NoteColorPreset preset = NoteColorPreset.GetById(Note.ColorId);
            for (int i = 0; i < _pageCards.Count; i++)
            {
                bool active = (i == _currentPageIndex);
                _pageCards[i].Background = UiStyles.Brush(135, 255, 255, 255);
                _pageCards[i].BorderBrush = active
                    ? UiStyles.BrushWithAlpha(preset.BorderHex, 1.0)
                    : UiStyles.BrushWithAlpha(preset.BorderHex, 0.55);
                _pageCards[i].BorderThickness = new Thickness(active ? 1.5 : 1.0);
            }
        }

        private void ScrollToPage(int pageIdx, bool focusEditor)
        {
            if (_pageCards.Count == 0 || _pageEditors.Count == 0) return;
            if (pageIdx < 0) pageIdx = 0;
            if (pageIdx >= _pageCards.Count) pageIdx = _pageCards.Count - 1;

            SetActivePage(pageIdx);
            _suppressScrollSpy = true;
            try
            {
                _pagesStack.UpdateLayout();
                double targetY = 0;
                if (pageIdx > 0)
                {
                    Point pt = _pageCards[pageIdx].TranslatePoint(new Point(0, 0), _pagesStack);
                    targetY = Math.Max(0, pt.Y - 6);
                }
                _pagesScrollViewer.ScrollToVerticalOffset(targetY);
            }
            catch { }

            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate
            {
                _suppressScrollSpy = false;
            }));

            if (focusEditor && pageIdx >= 0 && pageIdx < _pageEditors.Count)
            {
                _pageEditors[pageIdx].Focus();
            }
        }

        private void OnPagesPreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (_pagesScrollViewer == null) return;
            if (Keyboard.Modifiers == ModifierKeys.Control) return;
            double nextOffset = _pagesScrollViewer.VerticalOffset - (e.Delta * 0.45);
            if (nextOffset < 0) nextOffset = 0;
            if (nextOffset > _pagesScrollViewer.ScrollableHeight) nextOffset = _pagesScrollViewer.ScrollableHeight;
            _pagesScrollViewer.ScrollToVerticalOffset(nextOffset);
            e.Handled = true;
        }

        private void OnPagesScrollChanged(object sender, ScrollChangedEventArgs e)
        {
            if (_isLoading || _suppressScrollSpy || _pageCards.Count <= 1) return;
            // Only update active page on actual vertical scrolling (never on layout/selection/focus changes!)
            if (Math.Abs(e.VerticalChange) < 1.0) return;

            // Never hijack active editor while user has an active selection or focus inside a page
            for (int i = 0; i < _pageEditors.Count; i++)
            {
                if (_pageEditors[i].Selection != null && !_pageEditors[i].Selection.IsEmpty) return;
                if (_pageEditors[i].IsKeyboardFocusWithin) return;
            }

            double probeY = _pagesScrollViewer.ViewportHeight * 0.35;
            int bestIdx = _currentPageIndex;
            for (int i = 0; i < _pageCards.Count; i++)
            {
                try
                {
                    Point topPt = _pageCards[i].TranslatePoint(new Point(0, 0), _pagesScrollViewer);
                    double botY = topPt.Y + _pageCards[i].ActualHeight;
                    if (topPt.Y <= probeY && botY >= probeY)
                    {
                        bestIdx = i;
                        break;
                    }
                    if (topPt.Y <= probeY) bestIdx = i;
                }
                catch { }
            }
            if (bestIdx != _currentPageIndex && bestIdx >= 0 && bestIdx < _pageEditors.Count)
            {
                _currentPageIndex = bestIdx;
                ActiveSection.CurrentPageIndex = bestIdx;
                if (string.IsNullOrEmpty(ActiveSection.Id)) Note.CurrentPageIndex = bestIdx;
                _editor = _pageEditors[bestIdx];
                RefreshActivePageVisuals();
            }
        }

        private void EnsureCaretVisibleInScrollViewer(RichTextBox ed)
        {
            if (ed == null || _pagesScrollViewer == null || !ed.Selection.IsEmpty) return;
            try
            {
                Rect r = ed.CaretPosition.GetCharacterRect(LogicalDirection.Forward);
                if (r.IsEmpty || double.IsNaN(r.Top) || double.IsInfinity(r.Top)) return;
                Point topPt = ed.TranslatePoint(new Point(0, r.Top), _pagesScrollViewer);
                Point botPt = ed.TranslatePoint(new Point(0, r.Bottom), _pagesScrollViewer);
                double vh = _pagesScrollViewer.ViewportHeight;
                if (vh <= 40) return;

                if (botPt.Y > vh - 20)
                {
                    _pagesScrollViewer.ScrollToVerticalOffset(_pagesScrollViewer.VerticalOffset + (botPt.Y - (vh - 24)));
                }
                else if (topPt.Y < 10)
                {
                    _pagesScrollViewer.ScrollToVerticalOffset(Math.Max(0, _pagesScrollViewer.VerticalOffset + (topPt.Y - 14)));
                }
            }
            catch { }
        }

        private static byte[] SerializeDocumentToBytes(FlowDocument doc)
        {
            if (doc == null) return new byte[0];
            TextRange range = new TextRange(doc.ContentStart, doc.ContentEnd);
            using (MemoryStream ms = new MemoryStream())
            {
                range.Save(ms, DataFormats.XamlPackage);
                return ms.ToArray();
            }
        }

        private List<PageSnapshot> CaptureAllPageSnapshots()
        {
            NoteSectionInfo sec = ActiveSection;
            List<PageSnapshot> list = new List<PageSnapshot>();
            for (int i = 0; i < _pageEditors.Count; i++)
            {
                FlowDocument doc = _pageEditors[i].Document;
                List<HeadingToggleState> collapsedBackup = TemporarilyExpandAllHeadings(doc);
                try
                {
                    list.Add(new PageSnapshot
                    {
                        XamlBytes = SerializeDocumentToBytes(doc),
                        CustomTitle = sec.GetPageCustomTitle(i),
                        TodoStates = ExtractParagraphTodoStates(doc),
                        Attachments = ExtractPageAttachments(doc),
                        Headings = ExtractPageHeadings(doc, collapsedBackup)
                    });
                }
                finally
                {
                    RestoreTemporarilyCollapsedHeadings(doc, collapsedBackup);
                }
            }
            return list;
        }

        private void ApplySnapshotsAndRebuild(List<PageSnapshot> snaps, int targetActiveIdx)
        {
            if (snaps == null || snaps.Count == 0) return;
            _saveTimer.Stop();

            NoteSectionInfo sec = ActiveSection;
            sec.PageCount = snaps.Count;
            sec.PageTitles = new List<string>();
            sec.PageTodoStates = new List<List<int>>();
            sec.PageAttachments = new List<List<string>>();
            sec.PageHeadings = new List<List<string>>();

            for (int i = 0; i < snaps.Count; i++)
            {
                _storage.SaveRawXamlPackage(Note.Id, sec.Id, i, snaps[i].XamlBytes);
                sec.PageTitles.Add(snaps[i].CustomTitle ?? "");
                sec.SetTodoStatesForPage(i, snaps[i].TodoStates ?? new List<int>());
                sec.SetAttachmentsForPage(i, snaps[i].Attachments ?? new List<string>());
                sec.SetHeadingsForPage(i, snaps[i].Headings ?? new List<string>());
            }
            _storage.TrimExtraPageFiles(Note.Id, sec.Id, snaps.Count);

            if (targetActiveIdx < 0) targetActiveIdx = 0;
            if (targetActiveIdx >= snaps.Count) targetActiveIdx = snaps.Count - 1;
            _currentPageIndex = targetActiveIdx;
            sec.CurrentPageIndex = targetActiveIdx;

            if (string.IsNullOrEmpty(sec.Id))
            {
                Note.PageCount = sec.PageCount;
                Note.CurrentPageIndex = sec.CurrentPageIndex;
                Note.PageTitles = new List<string>(sec.PageTitles);
                Note.ParagraphTodoStates = sec.GetTodoStatesForPage(0) ?? new List<int>();
            }

            _isLoading = true;
            try
            {
                RebuildSectionTabsUI();
                RebuildPagesUI();
                UpdateNotePlainTextSummary();
            }
            finally
            {
                _isLoading = false;
            }

            SaveMetadataImmediate();
            int focusIdx = targetActiveIdx;
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(delegate
            {
                ScrollToPage(focusIdx, true);
            }));
        }

        private void AddNewPageAtEnd()
        {
            if (Note.IsLocked) return;
            List<PageSnapshot> snaps = CaptureAllPageSnapshots();
            snaps.Add(new PageSnapshot { XamlBytes = new byte[0], CustomTitle = "", TodoStates = new List<int>() });
            ApplySnapshotsAndRebuild(snaps, snaps.Count - 1);
        }

        private void InsertPageAfter(int pageIndex)
        {
            if (Note.IsLocked) return;
            List<PageSnapshot> snaps = CaptureAllPageSnapshots();
            int insertAt = Math.Max(0, Math.Min(snaps.Count, pageIndex + 1));
            snaps.Insert(insertAt, new PageSnapshot { XamlBytes = new byte[0], CustomTitle = "", TodoStates = new List<int>() });
            ApplySnapshotsAndRebuild(snaps, insertAt);
        }

        private void MovePage(int fromIdx, int toIdx)
        {
            if (Note.IsLocked) return;
            List<PageSnapshot> snaps = CaptureAllPageSnapshots();
            if (fromIdx < 0 || fromIdx >= snaps.Count || toIdx < 0 || toIdx >= snaps.Count || fromIdx == toIdx) return;
            PageSnapshot tmp = snaps[fromIdx];
            snaps[fromIdx] = snaps[toIdx];
            snaps[toIdx] = tmp;
            ApplySnapshotsAndRebuild(snaps, toIdx);
        }

        private void DeletePageAt(int delIdx)
        {
            if (Note.IsLocked) return;
            List<PageSnapshot> snaps = CaptureAllPageSnapshots();
            if (snaps.Count <= 1 || delIdx < 0 || delIdx >= snaps.Count) return;

            if (MessageBox.Show(
                string.Format("确定删除第 {0} 页吗？该页内容将被永久移除。", delIdx + 1),
                "删除此页",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question) != MessageBoxResult.Yes)
            {
                return;
            }

            snaps.RemoveAt(delIdx);
            int nextActive = Math.Min(delIdx, snaps.Count - 1);
            ApplySnapshotsAndRebuild(snaps, nextActive);
        }

        private void PromptRenamePageTitle(int pageIndex)
        {
            if (Note.IsLocked) return;
            Window dlg = new SafeDialogWindow
            {
                Title = string.Format("设置第 {0} 页标题", pageIndex + 1),
                Width = 280,
                Height = 148,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = this,
                ResizeMode = ResizeMode.NoResize,
                Background = UiStyles.Brush("#F9FAFB")
            };
            StackPanel sp = new StackPanel { Margin = new Thickness(16) };
            sp.Children.Add(new TextBlock
            {
                Text = "页标题（留空则自动显示首行摘要）：",
                FontSize = 11.5,
                Foreground = UiStyles.Brush("#4B5563"),
                Margin = new Thickness(0, 0, 0, 6)
            });
            TextBox tb = new TextBox
            {
                Text = ActiveSection.GetPageCustomTitle(pageIndex),
                Height = 28,
                FontSize = 13,
                Margin = new Thickness(0, 0, 0, 10),
                VerticalContentAlignment = VerticalAlignment.Center
            };
            Button ok = new Button
            {
                Content = "确定",
                Padding = new Thickness(14, 4, 14, 4),
                HorizontalAlignment = HorizontalAlignment.Right,
                Style = UiStyles.CreatePillButtonStyle(UiStyles.Brush("#D97706"), UiStyles.Brush("#B45309"), Brushes.White, null, 7)
            };
            ok.Click += delegate { dlg.DialogResult = true; dlg.Close(); };
            tb.KeyDown += delegate(object s, KeyEventArgs ke) { if (ke.Key == Key.Enter) { dlg.DialogResult = true; dlg.Close(); } };
            sp.Children.Add(tb);
            sp.Children.Add(ok);
            dlg.Content = sp;
            dlg.Loaded += delegate { tb.Focus(); tb.SelectAll(); };

            if (dlg.ShowDialog() == true)
            {
                ActiveSection.SetPageCustomTitle(pageIndex, tb.Text);
                if (string.IsNullOrEmpty(ActiveSection.Id)) Note.SetPageCustomTitle(pageIndex, tb.Text);
                if (pageIndex >= 0 && pageIndex < _pageHeaderTitles.Count)
                    _pageHeaderTitles[pageIndex].Text = GetSheetHeaderText(pageIndex);
                UpdateNavPillLabel(pageIndex);
                SaveMetadataImmediate();
            }
        }

        private List<int> GetSavedTodoStatesForPage(int pageIndex)
        {
            return ActiveSection.GetTodoStatesForPage(pageIndex);
        }

        private void SetSavedTodoStatesForPage(int pageIndex, List<int> states)
        {
            ActiveSection.SetTodoStatesForPage(pageIndex, states);
            if (string.IsNullOrEmpty(ActiveSection.Id) && pageIndex == 0)
            {
                Note.ParagraphTodoStates = states;
            }
        }

        private void UpdateNotePlainTextSummary()
        {
            if (_currentSectionIndex != 0 && !string.IsNullOrWhiteSpace(Note.PlainText)) return;
            string summary = "";
            for (int i = 0; i < _pageEditors.Count; i++)
            {
                string txt = ExtractPlainText(_pageEditors[i].Document);
                if (!string.IsNullOrWhiteSpace(txt))
                {
                    summary = txt;
                    break;
                }
            }
            if (_currentSectionIndex == 0 || !string.IsNullOrWhiteSpace(summary))
            {
                Note.PlainText = summary;
            }
        }

        private bool ParagraphHasCheckBox(Paragraph p)
        {
            if (p == null) return false;
            foreach (Inline inl in p.Inlines)
            {
                InlineUIContainer uic = inl as InlineUIContainer;
                if (uic != null && uic.Child is CheckBox) return true;
            }
            return false;
        }

        private void RestoreSavedCheckBoxesForEditor(RichTextBox editor, int pageIndex)
        {
            List<int> states = GetSavedTodoStatesForPage(pageIndex);
            if (states == null || states.Count == 0 || editor == null) return;

            // Snapshot paragraphs first because mutating p.Inlines increments FlowDocument's TextContainer generation
            List<Paragraph> paras = new List<Paragraph>();
            foreach (Block block in editor.Document.Blocks)
            {
                Paragraph p = block as Paragraph;
                if (p != null) paras.Add(p);
            }

            for (int idx = 0; idx < paras.Count && idx < states.Count; idx++)
            {
                Paragraph p = paras[idx];
                int state = states[idx];
                if ((state == 0 || state == 1) && !ParagraphHasCheckBox(p))
                {
                    Run firstRun = p.Inlines.FirstInline as Run;
                    if (firstRun != null && firstRun.Text == " ")
                    {
                        p.Inlines.Remove(firstRun);
                    }

                    CheckBox cb = new CheckBox
                    {
                        IsChecked = (state == 1),
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(0, 0, 5, 0),
                        Cursor = Cursors.Hand
                    };
                    InlineUIContainer uic = new InlineUIContainer(cb);
                    uic.BaselineAlignment = BaselineAlignment.Center;
                    if (p.Inlines.FirstInline != null)
                        p.Inlines.InsertBefore(p.Inlines.FirstInline, uic);
                    else
                        p.Inlines.Add(uic);
                }
            }
        }

        private List<string> ExtractPageAttachments(FlowDocument doc)
        {
            List<string> list = new List<string>();
            if (doc == null) return list;
            int pIdx = 0;
            foreach (Block block in doc.Blocks)
            {
                Paragraph p = block as Paragraph;
                if (p == null) continue;
                foreach (Inline inline in p.Inlines)
                {
                    InlineUIContainer uic = inline as InlineUIContainer;
                    if (uic != null)
                    {
                        Border b = uic.Child as Border;
                        if (b != null && b.Tag is string && ((string)b.Tag).StartsWith("ATTACHMENT|"))
                        {
                            list.Add(pIdx + "|" + (string)b.Tag);
                        }
                    }
                }
                pIdx++;
            }
            return list;
        }

        private static bool ParagraphHasAttachmentTag(Paragraph p, string fullTag)
        {
            if (p == null) return false;
            foreach (Inline inl in p.Inlines)
            {
                InlineUIContainer uic = inl as InlineUIContainer;
                if (uic != null)
                {
                    Border b = uic.Child as Border;
                    if (b != null && string.Equals(b.Tag as string, fullTag, StringComparison.Ordinal))
                        return true;
                }
            }
            return false;
        }

        private void RestoreSavedAttachmentsForEditor(RichTextBox editor, int pageIndex)
        {
            List<string> items = ActiveSection.GetAttachmentsForPage(pageIndex);
            if (items == null || items.Count == 0 || editor == null) return;

            List<Paragraph> paras = new List<Paragraph>();
            foreach (Block block in editor.Document.Blocks)
            {
                Paragraph p = block as Paragraph;
                if (p != null) paras.Add(p);
            }

            for (int i = 0; i < items.Count; i++)
            {
                string raw = items[i];
                if (string.IsNullOrEmpty(raw)) continue;
                int firstBar = raw.IndexOf('|');
                if (firstBar <= 0) continue;
                int targetParaIdx;
                if (!int.TryParse(raw.Substring(0, firstBar), out targetParaIdx)) continue;
                string fullTag = raw.Substring(firstBar + 1);
                if (!fullTag.StartsWith("ATTACHMENT|")) continue;

                string[] parts = fullTag.Split('|');
                if (parts.Length < 4) continue;
                string relPath = parts[1];
                string origName = parts[2];
                long fileSize = 0;
                long.TryParse(parts[3], out fileSize);

                while (paras.Count <= targetParaIdx)
                {
                    Paragraph np = new Paragraph();
                    editor.Document.Blocks.Add(np);
                    paras.Add(np);
                }

                Paragraph targetP = paras[targetParaIdx];
                if (!ParagraphHasAttachmentTag(targetP, fullTag))
                {
                    Border card = CreateAttachmentCard(relPath, origName, fileSize);
                    InlineUIContainer uic = new InlineUIContainer(card);
                    uic.BaselineAlignment = BaselineAlignment.Center;
                    targetP.Inlines.Add(uic);
                }
            }
        }

        private void RewireCheckBoxesAndImages()
        {
            for (int i = 0; i < _pageEditors.Count; i++)
            {
                RewireCheckBoxesAndImagesForEditor(_pageEditors[i]);
            }
        }

        private void RewireCheckBoxesAndImagesForEditor(RichTextBox editor)
        {
            if (editor == null) return;
            foreach (Block block in editor.Document.Blocks)
            {
                Paragraph p = block as Paragraph;
                if (p == null) continue;
                foreach (Inline inline in p.Inlines)
                {
                    InlineUIContainer uic = inline as InlineUIContainer;
                    if (uic == null) continue;

                    CheckBox cb = uic.Child as CheckBox;
                    if (cb != null)
                    {
                        WireCheckBoxEvents(cb, p);
                        cb.IsEnabled = !Note.IsLocked;
                    }

                    Image img = uic.Child as Image;
                    if (img != null)
                    {
                        img.Stretch = Stretch.Uniform;
                        img.MaxWidth = Math.Max(160, Width - 50);
                        img.Margin = new Thickness(0, 4, 0, 4);
                        AttachImageContextMenu(img, uic);
                    }

                    Border attCard = uic.Child as Border;
                    if (attCard != null && attCard.Tag is string && ((string)attCard.Tag).StartsWith("ATTACHMENT|"))
                    {
                        RewireAttachmentCard(attCard, uic);
                    }
                }
            }
        }

        private void WireCheckBoxEvents(CheckBox cb, Paragraph p)
        {
            cb.Checked -= OnTodoCheckChanged;
            cb.Unchecked -= OnTodoCheckChanged;
            cb.Tag = p;
            cb.Checked += OnTodoCheckChanged;
            cb.Unchecked += OnTodoCheckChanged;
            ApplyTodoParagraphStyle(p, cb.IsChecked == true);
        }

        private void OnTodoCheckChanged(object sender, RoutedEventArgs e)
        {
            CheckBox cb = sender as CheckBox;
            if (cb == null) return;
            Paragraph p = cb.Tag as Paragraph;
            if (p != null)
            {
                ApplyTodoParagraphStyle(p, cb.IsChecked == true);
            }
            ScheduleSave();
        }

        private void ApplyTodoParagraphStyle(Paragraph p, bool isChecked)
        {
            foreach (Inline inline in p.Inlines)
            {
                Run run = inline as Run;
                if (run != null)
                {
                    run.TextDecorations = isChecked ? TextDecorations.Strikethrough : null;
                    run.Foreground = isChecked
                        ? new SolidColorBrush(Color.FromRgb(140, 140, 140))
                        : BrushFromHex(NoteColorPreset.GetById(Note.ColorId).TextHex);
                }
            }
        }

        public void ApplyTheme()
        {
            NoteColorPreset preset = NoteColorPreset.GetById(Note.ColorId);
            double bgAlpha = Math.Max(0.20, Math.Min(1.0, Note.Opacity <= 0 ? 1.0 : Note.Opacity));
            _outerBorder.Background = UiStyles.BrushWithAlpha(preset.BodyHex, bgAlpha);
            _outerBorder.BorderBrush = UiStyles.BrushWithAlpha(preset.BorderHex, Math.Min(1.0, bgAlpha + 0.15));
            _headerBorder.Background = UiStyles.BrushWithAlpha(preset.HeaderHex, Math.Min(1.0, bgAlpha + 0.06));
            SolidColorBrush textBrush = BrushFromHex(preset.TextHex);
            for (int i = 0; i < _pageEditors.Count; i++)
            {
                _pageEditors[i].Foreground = textBrush;
            }
            ApplyPageCardsTheme();
            RebuildSectionTabsUI();
        }

        private void ApplyOpacity()
        {
            double op = Math.Max(0.20, Math.Min(1.0, Note.Opacity <= 0 ? 1.0 : Note.Opacity));
            Note.Opacity = op;
            Opacity = 1.0; // Keep text & icons 100% opaque; only background uses alpha
            ApplyTheme();
            if (_opacitySlider != null && Math.Abs(_opacitySlider.Value - op) > 0.005)
            {
                bool prev = _isLoading;
                _isLoading = true;
                _opacitySlider.Value = op;
                _isLoading = prev;
            }
            if (_opacityLabel != null) _opacityLabel.Text = ((int)Math.Round(op * 100)) + "%";
        }

        private void ApplyFont(bool updateExistingDocument = false)
        {
            string ff = string.IsNullOrEmpty(Note.FontFamily) ? "Microsoft YaHei UI" : Note.FontFamily;
            double fs = Note.FontSize < 10 ? 14 : Note.FontSize;
            FontFamily family = new FontFamily(ff);
            for (int i = 0; i < _pageEditors.Count; i++)
            {
                RichTextBox ed = _pageEditors[i];
                ed.FontFamily = family;
                ed.FontSize = fs;
                ed.Document.FontFamily = family;
                ed.Document.FontSize = fs;
                if (updateExistingDocument)
                {
                    bool prevDoc = _isLoading;
                    _isLoading = true;
                    try
                    {
                        TextRange all = new TextRange(ed.Document.ContentStart, ed.Document.ContentEnd);
                        all.ApplyPropertyValue(TextElement.FontSizeProperty, fs);
                        all.ApplyPropertyValue(TextElement.FontFamilyProperty, family);
                    }
                    finally
                    {
                        _isLoading = prevDoc;
                    }
                }
            }
            ApplyLineSpacing();
            if (_fontCombo != null && (_fontCombo.SelectedItem == null || _fontCombo.SelectedItem.ToString() != ff))
            {
                bool prevCombo = _isLoading;
                _isLoading = true;
                _fontCombo.SelectedItem = ff;
                _isLoading = prevCombo;
            }
            if (_fontSizeLabel != null) _fontSizeLabel.Text = ((int)fs).ToString();
            if (_typoFontSizeLabel != null) _typoFontSizeLabel.Text = ((int)fs) + " px";
            if (_fontSizeSlider != null && Math.Abs(_fontSizeSlider.Value - fs) > 0.1)
            {
                bool prev = _isLoading;
                _isLoading = true;
                _fontSizeSlider.Value = fs;
                _isLoading = prev;
            }
        }

        private void ApplyLineSpacing()
        {
            double ls = (Note.LineSpacing < 1.0 || Note.LineSpacing > 2.6) ? 1.5 : Note.LineSpacing;
            Note.LineSpacing = Math.Round(ls, 1);
            for (int i = 0; i < _pageEditors.Count; i++)
            {
                ApplyLineSpacingToEditor(_pageEditors[i]);
            }
            if (_lineSpacingLabel != null) _lineSpacingLabel.Text = ls.ToString("0.0") + "x";
        }

        private void ApplyLineSpacingToEditor(RichTextBox ed)
        {
            if (ed == null) return;
            double ls = (Note.LineSpacing < 1.0 || Note.LineSpacing > 2.6) ? 1.5 : Note.LineSpacing;
            double fs = Note.FontSize < 10 ? 14 : Note.FontSize;
            double lh = Math.Round(fs * ls, 1);
            double paraBottom = Math.Max(0, Math.Round((ls - 1.0) * 6.0, 1));

            ed.Document.LineHeight = lh;
            ed.Document.LineStackingStrategy = LineStackingStrategy.MaxHeight;

            List<Block> blocks = new List<Block>(ed.Document.Blocks);
            for (int i = 0; i < blocks.Count; i++)
            {
                Paragraph p = blocks[i] as Paragraph;
                if (p != null)
                {
                    p.LineHeight = lh;
                    p.Margin = new Thickness(0, 0, 0, paraBottom);
                }
            }
        }

        private void CollectRunsFromInlines(InlineCollection inlines, List<Run> runs)
        {
            if (inlines == null) return;
            foreach (Inline inline in inlines)
            {
                Span span = inline as Span;
                if (span != null)
                {
                    CollectRunsFromInlines(span.Inlines, runs);
                    continue;
                }
                Run r = inline as Run;
                if (r != null && !string.IsNullOrEmpty(r.Text))
                {
                    runs.Add(r);
                }
            }
        }

        private void ApplyLetterSpacing()
        {
            int level = Math.Max(0, Math.Min(4, Note.LetterSpacing));
            Note.LetterSpacing = level;

            string spacer = "";
            if (level == 1) spacer = "\u200A";
            else if (level == 2) spacer = "\u2009";
            else if (level == 3) spacer = "\u2009\u200A";
            else if (level == 4) spacer = "\u2009\u2009";

            bool prevLoading = _isLoading;
            _isLoading = true;
            try
            {
                // Snapshot all Run nodes across all pages first before mutating any Run.Text (prevents TextElementEnumerator invalidation)
                List<Run> runs = new List<Run>();
                for (int eIdx = 0; eIdx < _pageEditors.Count; eIdx++)
                {
                    foreach (Block block in _pageEditors[eIdx].Document.Blocks)
                    {
                        Paragraph p = block as Paragraph;
                        if (p == null) continue;
                        CollectRunsFromInlines(p.Inlines, runs);
                    }
                }

                for (int rIdx = 0; rIdx < runs.Count; rIdx++)
                {
                    Run r = runs[rIdx];
                    string text = r.Text;
                    if (string.IsNullOrEmpty(text)) continue;
                    string clean = text.Replace("\u200A", "").Replace("\u2009", "");
                    if (level == 0)
                    {
                        if (text != clean) r.Text = clean;
                    }
                    else if (clean.Length > 1)
                    {
                        StringBuilder sb = new StringBuilder(clean.Length * 2);
                        for (int i = 0; i < clean.Length; i++)
                        {
                            sb.Append(clean[i]);
                            if (i < clean.Length - 1 && clean[i] != '\r' && clean[i] != '\n')
                                sb.Append(spacer);
                        }
                        string updated = sb.ToString();
                        if (text != updated) r.Text = updated;
                    }
                }
            }
            finally
            {
                _isLoading = prevLoading;
            }

            UpdateLetterSpacingLabel(level);
        }

        private void UpdateLetterSpacingLabel(int level)
        {
            if (_letterSpacingLabel == null) return;
            string[] names = { "默认 (0)", "微宽 (1)", "适中 (2)", "宽松 (3)", "超宽 (4)" };
            _letterSpacingLabel.Text = names[Math.Max(0, Math.Min(4, level))];
        }

        private void SyncTypographySliders()
        {
            bool prev = _isLoading;
            _isLoading = true;
            try
            {
                bool hasSelection = (_editor != null && _editor.Selection != null && !_editor.Selection.IsEmpty);
                double fs = Note.FontSize < 10 ? 14 : Note.FontSize;
                if (hasSelection)
                {
                    object selFs = _editor.Selection.GetPropertyValue(TextElement.FontSizeProperty);
                    if (selFs is double)
                    {
                        double sfs = Math.Round((double)selFs);
                        if (sfs >= 10 && sfs <= 36) fs = sfs;
                    }
                }

                if (_typoScopeLabel != null)
                {
                    if (hasSelection)
                    {
                        _typoScopeLabel.Text = "🎯 当前仅调整选中文字（字号 / 行距）";
                        _typoScopeLabel.Foreground = UiStyles.Brush("#D97706");
                    }
                    else
                    {
                        _typoScopeLabel.Text = "📄 调整整篇（选中文字可局部调字号）";
                        _typoScopeLabel.Foreground = UiStyles.Brush("#6B7280");
                    }
                }

                double ls = (Note.LineSpacing < 1.0 || Note.LineSpacing > 2.6) ? 1.5 : Note.LineSpacing;
                int cs = Math.Max(0, Math.Min(4, Note.LetterSpacing));

                if (_fontSizeSlider != null) _fontSizeSlider.Value = fs;
                if (_typoFontSizeLabel != null) _typoFontSizeLabel.Text = ((int)fs) + " px";
                if (_lineSpacingSlider != null) _lineSpacingSlider.Value = ls;
                if (_lineSpacingLabel != null) _lineSpacingLabel.Text = ls.ToString("0.0") + "x";
                if (_letterSpacingSlider != null) _letterSpacingSlider.Value = cs;
                UpdateLetterSpacingLabel(cs);
            }
            finally
            {
                _isLoading = prev;
            }
        }

        private List<Paragraph> GetParagraphsInSelection()
        {
            List<Paragraph> result = new List<Paragraph>();
            if (_editor == null || _editor.Selection == null || _editor.Selection.IsEmpty) return result;
            TextPointer selStart = _editor.Selection.Start;
            TextPointer selEnd = _editor.Selection.End;
            List<Block> blocks = new List<Block>(_editor.Document.Blocks);
            for (int i = 0; i < blocks.Count; i++)
            {
                Paragraph p = blocks[i] as Paragraph;
                if (p == null) continue;
                if (p.ContentEnd.CompareTo(selStart) >= 0 && p.ContentStart.CompareTo(selEnd) <= 0)
                {
                    result.Add(p);
                }
            }
            return result;
        }

        private void AddNumberRowToPopup(StackPanel parent, string label, string mode)
        {
            parent.Children.Add(new TextBlock
            {
                Text = label,
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = UiStyles.Brush("#4B5563"),
                Margin = new Thickness(0, 1, 0, 3)
            });
            WrapPanel wp = new WrapPanel { Margin = new Thickness(0, 0, 0, 5) };
            for (int k = 1; k <= 10; k++)
            {
                int capturedNum = k;
                string txt = FormatNumberPrefix(mode, k).TrimEnd();
                Button b = CreateSmallActionBtn(txt, delegate
                {
                    ApplyListStyle(mode, null, capturedNum);
                    _listSymbolPopup.IsOpen = false;
                });
                b.FontSize = 11;
                b.MinWidth = (mode == "cn_paren") ? 32 : 24;
                b.Padding = new Thickness(4, 2, 4, 2);
                b.Margin = new Thickness(0, 0, 3, 3);
                wp.Children.Add(b);
            }
            parent.Children.Add(wp);
        }

        private void OnOpenHeadingPopup(object sender, RoutedEventArgs e)
        {
            if (Note.IsLocked) return;
            GetTargetEditor();
            _headingPopup.IsOpen = !_headingPopup.IsOpen;
        }

        private static HeadingToggleState GetHeadingState(Paragraph p)
        {
            if (p == null) return null;
            foreach (Inline inl in p.Inlines)
            {
                InlineUIContainer uic = inl as InlineUIContainer;
                if (uic != null)
                {
                    Button btn = uic.Child as Button;
                    if (btn != null && btn.Tag is HeadingToggleState)
                        return (HeadingToggleState)btn.Tag;
                }
            }
            return null;
        }

        private static InlineUIContainer GetHeadingToggleContainer(Paragraph p)
        {
            if (p == null) return null;
            foreach (Inline inl in p.Inlines)
            {
                InlineUIContainer uic = inl as InlineUIContainer;
                if (uic != null)
                {
                    Button btn = uic.Child as Button;
                    if (btn != null && btn.Tag is HeadingToggleState)
                        return uic;
                }
            }
            return null;
        }

        private HeadingToggleState AttachHeadingToggleToParagraph(RichTextBox editor, Paragraph p, int level)
        {
            if (editor == null || p == null || level < 1 || level > 3) return null;
            HeadingToggleState existing = GetHeadingState(p);
            if (existing != null)
            {
                existing.Level = level;
                ApplyHeadingTypography(p, level);
                return existing;
            }

            HeadingToggleState state = new HeadingToggleState
            {
                Level = level,
                IsCollapsed = false,
                HostParagraph = p,
                HostEditor = editor
            };

            Button toggleBtn = new Button
            {
                Content = "▾",
                Tag = state,
                Focusable = false,
                Width = 18,
                Height = 18,
                FontSize = 12,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0, 0, 4, 0),
                Padding = new Thickness(0),
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = string.Format("标题 {0}（点击折叠/展开下方内容）", level),
                Style = UiStyles.CreatePillButtonStyle(
                    UiStyles.Brush(18, 0, 0, 0),
                    UiStyles.Brush(38, 0, 0, 0),
                    UiStyles.Brush("#374151"),
                    null,
                    5)
            };
            state.ToggleButton = toggleBtn;
            toggleBtn.Click += delegate
            {
                ToggleHeadingCollapse(state);
            };

            InlineUIContainer uic = new InlineUIContainer(toggleBtn);
            uic.BaselineAlignment = BaselineAlignment.Center;
            if (p.Inlines.FirstInline != null)
                p.Inlines.InsertBefore(p.Inlines.FirstInline, uic);
            else
                p.Inlines.Add(uic);

            ApplyHeadingTypography(p, level);
            return state;
        }

        private void ApplyHeadingTypography(Paragraph p, int level)
        {
            if (p == null) return;
            double fs = (level == 1) ? 20 : ((level == 2) ? 17 : ((level == 3) ? 15 : (Note.FontSize < 10 ? 14 : Note.FontSize)));
            FontWeight fw = (level == 1 || level == 2) ? FontWeights.Bold : ((level == 3) ? FontWeights.SemiBold : FontWeights.Normal);
            double topMargin = (level == 1) ? 8 : ((level == 2) ? 6 : ((level == 3) ? 4 : 0));

            bool prev = _isLoading;
            _isLoading = true;
            try
            {
                p.Margin = new Thickness(0, topMargin, 0, 4);
                TextRange pr = new TextRange(p.ContentStart, p.ContentEnd);
                pr.ApplyPropertyValue(TextElement.FontSizeProperty, fs);
                pr.ApplyPropertyValue(TextElement.FontWeightProperty, fw);
            }
            finally
            {
                _isLoading = prev;
            }
        }

        private void ToggleHeadingCollapse(HeadingToggleState state)
        {
            if (state == null || state.HostParagraph == null || state.HostEditor == null) return;
            FlowDocument doc = state.HostEditor.Document;
            if (doc == null) return;

            bool prev = _isLoading;
            _isLoading = true;
            try
            {
                if (!state.IsCollapsed)
                {
                    // Collapse: collect all following blocks until next heading with level <= state.Level
                    List<Block> toHide = new List<Block>();
                    Block cur = state.HostParagraph.NextBlock;
                    while (cur != null)
                    {
                        Paragraph cp = cur as Paragraph;
                        HeadingToggleState hs = GetHeadingState(cp);
                        if (hs != null && hs.Level <= state.Level) break;
                        toHide.Add(cur);
                        cur = cur.NextBlock;
                    }
                    state.HiddenBlocks.Clear();
                    for (int i = 0; i < toHide.Count; i++)
                    {
                        doc.Blocks.Remove(toHide[i]);
                        state.HiddenBlocks.Add(toHide[i]);
                    }
                    state.IsCollapsed = true;
                    if (state.ToggleButton != null)
                    {
                        state.ToggleButton.Content = "▸";
                        state.ToggleButton.ToolTip = string.Format("标题 {0}（已折叠 {1} 段 · 点击展开）", state.Level, state.HiddenBlocks.Count);
                    }
                }
                else
                {
                    // Expand: re-insert all hidden blocks right after HostParagraph
                    Block anchor = state.HostParagraph;
                    for (int i = 0; i < state.HiddenBlocks.Count; i++)
                    {
                        doc.Blocks.InsertAfter(anchor, state.HiddenBlocks[i]);
                        anchor = state.HiddenBlocks[i];
                    }
                    state.HiddenBlocks.Clear();
                    state.IsCollapsed = false;
                    if (state.ToggleButton != null)
                    {
                        state.ToggleButton.Content = "▾";
                        state.ToggleButton.ToolTip = string.Format("标题 {0}（点击折叠/展开下方内容）", state.Level);
                    }
                }
            }
            finally
            {
                _isLoading = prev;
            }
            ScheduleSave();
        }

        private void ApplyHeadingLevel(int level)
        {
            if (Note.IsLocked) return;
            RichTextBox ed = GetTargetEditor();
            if (ed == null) return;

            Paragraph p = ed.CaretPosition.Paragraph;
            if (p == null)
            {
                p = new Paragraph();
                ed.Document.Blocks.Add(p);
            }

            if (level == 0)
            {
                HeadingToggleState existing = GetHeadingState(p);
                if (existing != null && existing.IsCollapsed)
                {
                    ToggleHeadingCollapse(existing);
                }
                InlineUIContainer uic = GetHeadingToggleContainer(p);
                if (uic != null) p.Inlines.Remove(uic);
                ApplyHeadingTypography(p, 0);
            }
            else
            {
                AttachHeadingToggleToParagraph(ed, p, level);
            }

            ed.Focus();
            ScheduleSave();
        }

        private void SetAllHeadingsCollapsed(bool collapse)
        {
            RichTextBox ed = GetTargetEditor();
            if (ed == null) return;

            // Snapshot paragraphs first; expand bottom-up or collapse top-down
            List<Paragraph> paras = new List<Paragraph>();
            foreach (Block b in ed.Document.Blocks)
            {
                Paragraph p = b as Paragraph;
                if (p != null) paras.Add(p);
            }

            if (collapse)
            {
                for (int i = 0; i < paras.Count; i++)
                {
                    if (paras[i].Parent != ed.Document) continue;
                    HeadingToggleState st = GetHeadingState(paras[i]);
                    if (st != null && !st.IsCollapsed) ToggleHeadingCollapse(st);
                }
            }
            else
            {
                // Repeatedly expand until no collapsed headings remain (handles nested H1 > H2 > H3)
                bool expandedAny = true;
                int guard = 0;
                while (expandedAny && guard++ < 10)
                {
                    expandedAny = false;
                    List<Block> blks = new List<Block>(ed.Document.Blocks);
                    for (int i = 0; i < blks.Count; i++)
                    {
                        HeadingToggleState st = GetHeadingState(blks[i] as Paragraph);
                        if (st != null && st.IsCollapsed)
                        {
                            ToggleHeadingCollapse(st);
                            expandedAny = true;
                        }
                    }
                }
            }
        }

        private List<HeadingToggleState> TemporarilyExpandAllHeadings(FlowDocument doc)
        {
            List<HeadingToggleState> collapsedList = new List<HeadingToggleState>();
            if (doc == null) return collapsedList;

            bool prev = _isLoading;
            _isLoading = true;
            try
            {
                bool found = true;
                int guard = 0;
                while (found && guard++ < 10)
                {
                    found = false;
                    List<Block> blks = new List<Block>(doc.Blocks);
                    for (int i = 0; i < blks.Count; i++)
                    {
                        HeadingToggleState st = GetHeadingState(blks[i] as Paragraph);
                        if (st != null && st.IsCollapsed)
                        {
                            collapsedList.Add(st);
                            Block anchor = st.HostParagraph;
                            for (int k = 0; k < st.HiddenBlocks.Count; k++)
                            {
                                doc.Blocks.InsertAfter(anchor, st.HiddenBlocks[k]);
                                anchor = st.HiddenBlocks[k];
                            }
                            st.HiddenBlocks.Clear();
                            st.IsCollapsed = false;
                            found = true;
                        }
                    }
                }
            }
            finally
            {
                _isLoading = prev;
            }
            return collapsedList;
        }

        private void RestoreTemporarilyCollapsedHeadings(FlowDocument doc, List<HeadingToggleState> collapsedList)
        {
            if (doc == null || collapsedList == null || collapsedList.Count == 0) return;
            bool prev = _isLoading;
            _isLoading = true;
            try
            {
                // Re-collapse in reverse order so nested headings fold cleanly back inside outer headings
                for (int idx = collapsedList.Count - 1; idx >= 0; idx--)
                {
                    HeadingToggleState st = collapsedList[idx];
                    if (st.HostParagraph == null || st.HostParagraph.Parent != doc) continue;
                    List<Block> toHide = new List<Block>();
                    Block cur = st.HostParagraph.NextBlock;
                    while (cur != null)
                    {
                        HeadingToggleState hs = GetHeadingState(cur as Paragraph);
                        if (hs != null && hs.Level <= st.Level) break;
                        toHide.Add(cur);
                        cur = cur.NextBlock;
                    }
                    st.HiddenBlocks.Clear();
                    for (int k = 0; k < toHide.Count; k++)
                    {
                        doc.Blocks.Remove(toHide[k]);
                        st.HiddenBlocks.Add(toHide[k]);
                    }
                    st.IsCollapsed = true;
                }
            }
            finally
            {
                _isLoading = prev;
            }
        }

        private List<string> ExtractPageHeadings(FlowDocument doc, List<HeadingToggleState> wasCollapsed)
        {
            List<string> list = new List<string>();
            if (doc == null) return list;
            int pIdx = 0;
            foreach (Block block in doc.Blocks)
            {
                Paragraph p = block as Paragraph;
                if (p == null) continue;
                HeadingToggleState st = GetHeadingState(p);
                if (st != null && st.Level >= 1 && st.Level <= 3)
                {
                    bool collapsed = st.IsCollapsed || (wasCollapsed != null && wasCollapsed.Contains(st));
                    list.Add(string.Format("{0}|{1}|{2}", pIdx, st.Level, collapsed ? 1 : 0));
                }
                pIdx++;
            }
            return list;
        }

        private void RestoreSavedHeadingsForEditor(RichTextBox editor, int pageIndex)
        {
            List<string> items = ActiveSection.GetHeadingsForPage(pageIndex);
            if (items == null || items.Count == 0 || editor == null) return;

            List<Paragraph> paras = new List<Paragraph>();
            foreach (Block block in editor.Document.Blocks)
            {
                Paragraph p = block as Paragraph;
                if (p != null) paras.Add(p);
            }

            List<HeadingToggleState> toCollapseAfter = new List<HeadingToggleState>();
            for (int i = 0; i < items.Count; i++)
            {
                string raw = items[i];
                if (string.IsNullOrEmpty(raw)) continue;
                string[] parts = raw.Split('|');
                if (parts.Length < 3) continue;
                int pIdx, lvl, col;
                if (!int.TryParse(parts[0], out pIdx) || !int.TryParse(parts[1], out lvl) || !int.TryParse(parts[2], out col))
                    continue;
                if (pIdx < 0 || pIdx >= paras.Count || lvl < 1 || lvl > 3) continue;

                HeadingToggleState st = AttachHeadingToggleToParagraph(editor, paras[pIdx], lvl);
                if (st != null && col == 1) toCollapseAfter.Add(st);
            }

            // Collapse bottom-up so nested headings fold properly
            for (int i = toCollapseAfter.Count - 1; i >= 0; i--)
            {
                if (!toCollapseAfter[i].IsCollapsed)
                    ToggleHeadingCollapse(toCollapseAfter[i]);
            }
        }

        private void OnOpenListSymbolPopup(object sender, RoutedEventArgs e)
        {
            if (Note.IsLocked) return;
            GetTargetEditor();
            _listSymbolPopup.IsOpen = !_listSymbolPopup.IsOpen;
        }

        private static string ToChineseNumeral(int n)
        {
            string[] digits = { "零", "一", "二", "三", "四", "五", "六", "七", "八", "九" };
            if (n <= 0) return "一";
            if (n < 10) return digits[n];
            if (n == 10) return "十";
            if (n < 20) return "十" + digits[n - 10];
            if (n < 100)
            {
                int tens = n / 10;
                int ones = n % 10;
                return digits[tens] + "十" + (ones == 0 ? "" : digits[ones]);
            }
            return n.ToString();
        }

        private static string FormatNumberPrefix(string mode, int num)
        {
            if (mode == "cn") return ToChineseNumeral(num) + "、";
            if (mode == "cn_paren") return "（" + ToChineseNumeral(num) + "）";
            if (mode == "num_dot") return num + ". ";
            if (mode == "num_paren") return "(" + num + ") ";
            if (mode == "circle")
            {
                string circles = "①②③④⑤⑥⑦⑧⑨⑩⑪⑫⑬⑭⑮⑯⑰⑱⑲⑳";
                if (num >= 1 && num <= circles.Length) return circles[num - 1] + " ";
                return "(" + num + ") ";
            }
            return num + ". ";
        }

        private static int GetLeadingPrefixLength(string text)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            // Bullet symbols
            string[] bullets = { "• ", "▪ ", "▸ ", "★ ", "◆ ", "✓ ", "→ ", "⚡ ", "•", "▪", "▸", "★", "◆", "✓", "→", "⚡" };
            for (int i = 0; i < bullets.Length; i++)
            {
                if (text.StartsWith(bullets[i])) return bullets[i].Length;
            }
            // Circle numbers ①..⑳
            string circles = "①②③④⑤⑥⑦⑧⑨⑩⑪⑫⑬⑭⑮⑯⑰⑱⑲⑳";
            if (circles.IndexOf(text[0]) >= 0)
            {
                return (text.Length > 1 && text[1] == ' ') ? 2 : 1;
            }
            // (1) or （1） or （一）
            if (text[0] == '(' || text[0] == '（')
            {
                int closeIdx = text.IndexOf(text[0] == '(' ? ')' : '）');
                if (closeIdx > 1 && closeIdx <= 5)
                {
                    int len = closeIdx + 1;
                    if (len < text.Length && text[len] == ' ') len++;
                    return len;
                }
            }
            // 1. or 1、
            int d = 0;
            while (d < text.Length && d < 3 && char.IsDigit(text[d])) d++;
            if (d > 0 && d < text.Length && (text[d] == '.' || text[d] == '、' || text[d] == '．'))
            {
                int len = d + 1;
                if (len < text.Length && text[len] == ' ') len++;
                return len;
            }
            // 一、二、十、...
            string cnChars = "一二三四五六七八九十零";
            int c = 0;
            while (c < text.Length && c < 4 && cnChars.IndexOf(text[c]) >= 0) c++;
            if (c > 0 && c < text.Length && text[c] == '、')
            {
                int len = c + 1;
                if (len < text.Length && text[len] == ' ') len++;
                return len;
            }
            return 0;
        }

        private static void StripLeadingListPrefix(Paragraph p)
        {
            if (p == null) return;
            Run firstRun = null;
            foreach (Inline inl in p.Inlines)
            {
                Run r = inl as Run;
                if (r != null && !string.IsNullOrEmpty(r.Text))
                {
                    firstRun = r;
                    break;
                }
            }
            if (firstRun == null) return;
            int plen = GetLeadingPrefixLength(firstRun.Text);
            if (plen > 0)
            {
                firstRun.Text = firstRun.Text.Substring(plen);
            }
        }

        private void ApplyListStyle(string mode, string bulletSymbol, int explicitStartNum)
        {
            if (Note.IsLocked) return;
            RichTextBox ed = GetTargetEditor();
            if (ed == null) return;

            List<Paragraph> targets = new List<Paragraph>();
            if (ed.Selection != null && !ed.Selection.IsEmpty)
            {
                TextPointer selStart = ed.Selection.Start;
                TextPointer selEnd = ed.Selection.End;
                List<Block> blocks = new List<Block>(ed.Document.Blocks);
                for (int i = 0; i < blocks.Count; i++)
                {
                    Paragraph p = blocks[i] as Paragraph;
                    if (p != null && p.ContentEnd.CompareTo(selStart) >= 0 && p.ContentStart.CompareTo(selEnd) <= 0)
                        targets.Add(p);
                }
            }
            if (targets.Count == 0)
            {
                Paragraph curP = ed.CaretPosition.Paragraph;
                if (curP == null)
                {
                    curP = new Paragraph();
                    ed.Document.Blocks.Add(curP);
                }
                targets.Add(curP);
            }

            int startNum = Math.Max(1, explicitStartNum);

            for (int i = 0; i < targets.Count; i++)
            {
                Paragraph p = targets[i];
                StripLeadingListPrefix(p);
                if (mode == "clear") continue;

                string prefix = (mode == "bullet")
                    ? ((bulletSymbol ?? "•") + " ")
                    : FormatNumberPrefix(mode, startNum + i);

                Run firstRun = null;
                foreach (Inline inl in p.Inlines)
                {
                    Run r = inl as Run;
                    if (r != null) { firstRun = r; break; }
                }
                if (firstRun != null)
                {
                    firstRun.Text = prefix + firstRun.Text;
                }
                else
                {
                    Run nr = new Run(prefix);
                    p.Inlines.Add(nr);
                    if (targets.Count == 1) ed.CaretPosition = nr.ContentEnd;
                }
            }

            ed.Focus();
            ScheduleSave();
        }

        private void OnOpenTypographyPopup(object sender, RoutedEventArgs e)
        {
            if (Note.IsLocked) return;
            SyncTypographySliders();
            _typographyPopup.IsOpen = !_typographyPopup.IsOpen;
        }

        private void OnFontSizeSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_isLoading) return;
            double newFs = Math.Round(_fontSizeSlider.Value);
            if (_typoFontSizeLabel != null) _typoFontSizeLabel.Text = ((int)newFs) + " px";

            if (_editor != null && _editor.Selection != null && !_editor.Selection.IsEmpty)
            {
                bool prevLoading = _isLoading;
                _isLoading = true;
                try
                {
                    _editor.Document.LineStackingStrategy = LineStackingStrategy.MaxHeight;
                    _editor.Selection.ApplyPropertyValue(TextElement.FontSizeProperty, newFs);
                    double ls = (Note.LineSpacing < 1.0 || Note.LineSpacing > 2.6) ? 1.5 : Note.LineSpacing;
                    double minLh = Math.Round(newFs * ls, 1);
                    List<Paragraph> paras = GetParagraphsInSelection();
                    for (int i = 0; i < paras.Count; i++)
                    {
                        if (double.IsNaN(paras[i].LineHeight) || paras[i].LineHeight < minLh)
                        {
                            paras[i].LineHeight = minLh;
                        }
                    }
                }
                finally
                {
                    _isLoading = prevLoading;
                }
                ScheduleSave();
                return;
            }

            Note.FontSize = newFs;
            ApplyFont(true);
            ScheduleSave();
        }

        private void OnLineSpacingSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_isLoading) return;
            double newLs = Math.Round(_lineSpacingSlider.Value, 1);
            if (_lineSpacingLabel != null) _lineSpacingLabel.Text = newLs.ToString("0.0") + "x";

            if (_editor != null && _editor.Selection != null && !_editor.Selection.IsEmpty)
            {
                double baseFs = Note.FontSize < 10 ? 14 : Note.FontSize;
                object selFs = _editor.Selection.GetPropertyValue(TextElement.FontSizeProperty);
                if (selFs is double) baseFs = (double)selFs;
                double lh = Math.Round(baseFs * newLs, 1);
                double paraBottom = Math.Max(0, Math.Round((newLs - 1.0) * 6.0, 1));
                List<Paragraph> paras = GetParagraphsInSelection();
                for (int i = 0; i < paras.Count; i++)
                {
                    paras[i].LineHeight = lh;
                    paras[i].Margin = new Thickness(0, 0, 0, paraBottom);
                }
                ScheduleSave();
                return;
            }

            Note.LineSpacing = newLs;
            ApplyLineSpacing();
            ScheduleSave();
        }

        private void OnLetterSpacingSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_isLoading) return;
            Note.LetterSpacing = (int)Math.Round(_letterSpacingSlider.Value);
            ApplyLetterSpacing();
            ScheduleSave();
        }

        private void OnEditorCopying(object sender, DataObjectCopyingEventArgs e)
        {
            if (Note.LetterSpacing <= 0) return;
            try
            {
                if (e.DataObject.GetDataPresent(DataFormats.UnicodeText))
                {
                    string txt = e.DataObject.GetData(DataFormats.UnicodeText) as string;
                    if (!string.IsNullOrEmpty(txt))
                    {
                        string clean = txt.Replace("\u200A", "").Replace("\u2009", "");
                        e.DataObject.SetData(DataFormats.UnicodeText, clean);
                        e.DataObject.SetData(DataFormats.Text, clean);
                    }
                }
            }
            catch { }
        }

        private void ApplyLockState()
        {
            for (int i = 0; i < _pageEditors.Count; i++)
            {
                _pageEditors[i].IsReadOnly = Note.IsLocked;
            }
            if (_toolbarBorder != null)
                _toolbarBorder.Visibility = Note.IsLocked ? Visibility.Collapsed : Visibility.Visible;
            _lockButton.Content = Note.IsLocked ? "🔒" : "🔓";
            _lockBadge.Visibility = Note.IsLocked ? Visibility.Visible : Visibility.Collapsed;
            RewireCheckBoxesAndImages();
        }

        public void ApplyLayerMode()
        {
            NoteLayerMode mode = Note.GetLayerMode();
            if (mode == NoteLayerMode.Topmost)
            {
                Topmost = true;
                _pinButton.Content = "📌";
                _pinButton.Foreground = new SolidColorBrush(Color.FromRgb(210, 40, 40));
                _pinButton.ToolTip = "当前：置顶显示（点击切换为固定桌面）";
            }
            else if (mode == NoteLayerMode.DesktopPinned)
            {
                Topmost = false;
                _pinButton.Content = "🖥";
                _pinButton.Foreground = new SolidColorBrush(Color.FromRgb(26, 115, 232));
                _pinButton.ToolTip = "当前：固定在桌面底层（点击切换为普通跟随）";
                Win32Interop.SendToBottom(this);
            }
            else
            {
                Topmost = false;
                _pinButton.Content = "📍";
                _pinButton.Foreground = new SolidColorBrush(Color.FromRgb(90, 90, 90));
                _pinButton.ToolTip = "当前：普通跟随窗口（点击切换为置顶）";
            }
        }

        public void UpdateCategoryUI()
        {
            Note.EnsureSectionsInitialized();
            if (Note.IsLinkedDoc)
            {
                string docName = string.IsNullOrEmpty(Note.Title) ? "关联笔记" : Note.Title;
                Title = docName;
                if (Note.Sections.Count > 0 && string.IsNullOrEmpty(Note.Sections[0].Id))
                {
                    Note.Sections[0].Title = docName;
                }
                RebuildSectionTabsUI();
                return;
            }
            string cat = string.IsNullOrEmpty(Note.Category) ? "日常" : Note.Category;
            if (Note.Sections.Count == 1 && string.IsNullOrEmpty(Note.Sections[0].Id))
            {
                Note.Sections[0].Title = cat;
            }
            RebuildSectionTabsUI();
            if (_categoryCombo != null)
            {
                bool prevLoading = _isLoading;
                _isLoading = true;
                _categoryCombo.Items.Clear();
                List<string> cats = _controller.GetCategories();
                for (int i = 0; i < cats.Count; i++) _categoryCombo.Items.Add(cats[i]);
                _categoryCombo.Text = cat;
                _isLoading = prevLoading;
            }
        }

        public void UpdateReminderBadge()
        {
            DateTime? rt = Note.GetReminderTime();
            if (rt.HasValue)
            {
                _reminderBadge.Text = "⏰ " + rt.Value.ToString("MM-dd HH:mm");
                _reminderBadge.Visibility = Visibility.Visible;
                _reminderBadge.Foreground = rt.Value <= DateTime.Now
                    ? new SolidColorBrush(Color.FromRgb(210, 30, 30))
                    : new SolidColorBrush(Color.FromRgb(180, 90, 20));
            }
            else
            {
                _reminderBadge.Visibility = Visibility.Collapsed;
            }
        }

        private void PromptRenameDocTitle()
        {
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
            TextBox tb = new TextBox { Text = Note.Title ?? "", Height = 28, FontSize = 13, Margin = new Thickness(0, 0, 0, 12), VerticalContentAlignment = VerticalAlignment.Center };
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
                    _controller.RenameLinkedDoc(Note.Id, name);
                }
            }
        }

        private void OnHeaderMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.LeftButton == MouseButtonState.Pressed)
            {
                Keyboard.ClearFocus();
                try { DragMove(); }
                catch { }

                if (Note.IsLinkedDoc)
                {
                    Note.Left = Left;
                    Note.Top = Top;
                    ScheduleSave();
                    return;
                }

                EdgeDockSide edge = Win32Interop.DetectPhysicalEdge(this, 70);
                if (edge == EdgeDockSide.Left || edge == EdgeDockSide.Right)
                {
                    Rect wa = SystemParameters.WorkArea;
                    if (edge == EdgeDockSide.Right)
                        Left = Math.Max(wa.Left + 20, wa.Right - Width - 150);
                    else
                        Left = wa.Left + 150;
                    Note.Left = Left;
                    Note.Top = Top;
                    SaveNow();
                    _controller.TuckNoteIntoQueue(Note.Id, edge, Top + 24);
                }
            }
        }

        private void OnTuckNoteNowClick(object sender, RoutedEventArgs e)
        {
            Keyboard.ClearFocus();
            SaveNow();
            Rect wa = SystemParameters.WorkArea;
            double distLeft = Math.Abs(Left - wa.Left);
            double distRight = Math.Abs((Left + Width) - wa.Right);
            EdgeDockSide side = (distLeft < distRight) ? EdgeDockSide.Left : EdgeDockSide.Right;
            _controller.TuckNoteIntoQueue(Note.Id, side, Top + 24);
        }

        private void OnGeometryChanged(object sender, EventArgs e)
        {
            if (_isLoading) return;
            if (WindowState == WindowState.Normal)
            {
                Note.Left = Left;
                Note.Top = Top;
                Note.Width = Width;
                Note.Height = Height;
                ScheduleSave();
            }
        }

        private void OnEditorTextChanged(object sender, TextChangedEventArgs e)
        {
            if (_isLoading) return;
            ScheduleSave();
        }

        private static bool IsImageFilePath(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            string ext = Path.GetExtension(path);
            if (string.IsNullOrEmpty(ext)) return false;
            ext = ext.ToLowerInvariant();
            return ext == ".png" || ext == ".jpg" || ext == ".jpeg" || ext == ".bmp" || ext == ".gif" || ext == ".tif" || ext == ".tiff";
        }

        private static bool HasDroppableFiles(IDataObject data)
        {
            if (data == null || !data.GetDataPresent(DataFormats.FileDrop)) return false;
            string[] files = data.GetData(DataFormats.FileDrop) as string[];
            if (files == null) return false;
            for (int i = 0; i < files.Length; i++)
            {
                if (!string.IsNullOrEmpty(files[i]) && File.Exists(files[i])) return true;
            }
            return false;
        }

        private void OnEditorPreviewDragOver(object sender, DragEventArgs e)
        {
            if (!Note.IsLocked && HasDroppableFiles(e.Data))
            {
                e.Effects = DragDropEffects.Copy;
                e.Handled = true;
            }
        }

        private void OnEditorPreviewDrop(RichTextBox ed, int pageIdx, DragEventArgs e)
        {
            if (Note.IsLocked) return;
            if (HasDroppableFiles(e.Data))
            {
                e.Handled = true;
                SetActivePage(pageIdx);
                string[] files = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (files != null)
                {
                    for (int i = 0; i < files.Length; i++)
                    {
                        if (string.IsNullOrEmpty(files[i]) || !File.Exists(files[i])) continue;
                        if (IsImageFilePath(files[i]))
                            InsertImageFileIntoEditor(files[i], ed);
                        else
                            InsertAttachmentFileIntoEditor(files[i], ed);
                    }
                }
                ed.Focus();
            }
        }

        private static string GetFileTypeIcon(string fileName)
        {
            string ext = (Path.GetExtension(fileName) ?? "").ToLowerInvariant();
            if (ext == ".doc" || ext == ".docx") return "📘";
            if (ext == ".pdf") return "📕";
            if (ext == ".xls" || ext == ".xlsx" || ext == ".csv") return "📗";
            if (ext == ".ppt" || ext == ".pptx") return "📙";
            if (ext == ".md" || ext == ".txt") return "📝";
            if (ext == ".zip" || ext == ".rar" || ext == ".7z") return "🗜";
            if (ext == ".mp4" || ext == ".mov" || ext == ".avi" || ext == ".mkv") return "🎬";
            if (ext == ".mp3" || ext == ".wav" || ext == ".flac") return "🎵";
            return "📄";
        }

        private static string FormatFileSize(long bytes)
        {
            if (bytes < 1024) return bytes + " B";
            if (bytes < 1024 * 1024) return (bytes / 1024.0).ToString("0.0") + " KB";
            return (bytes / (1024.0 * 1024.0)).ToString("0.1") + " MB";
        }

        private Border CreateAttachmentCard(string relPath, string origName, long fileSize)
        {
            string extLabel = (Path.GetExtension(origName) ?? "").TrimStart('.').ToUpperInvariant();
            if (string.IsNullOrEmpty(extLabel)) extLabel = "文件";

            Border card = new Border
            {
                Tag = string.Format("ATTACHMENT|{0}|{1}|{2}", relPath, origName.Replace("|", "_"), fileSize),
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                Background = UiStyles.Brush(225, 255, 255, 255),
                BorderBrush = UiStyles.Brush("#CBD5E1"),
                Padding = new Thickness(9, 6, 10, 6),
                Margin = new Thickness(0, 4, 0, 4),
                Cursor = Cursors.Hand
            };

            StackPanel row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            row.Children.Add(new TextBlock
            {
                Text = GetFileTypeIcon(origName),
                FontSize = 17,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            });

            StackPanel info = new StackPanel { Orientation = Orientation.Vertical, VerticalAlignment = VerticalAlignment.Center };
            info.Children.Add(new TextBlock
            {
                Text = origName,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = UiStyles.Brush("#0F172A"),
                MaxWidth = 220,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            info.Children.Add(new TextBlock
            {
                Text = string.Format("{0} · {1} · 单击打开", extLabel, FormatFileSize(fileSize)),
                FontSize = 10,
                Foreground = UiStyles.Brush("#64748B"),
                Margin = new Thickness(0, 1, 0, 0)
            });
            row.Children.Add(info);
            card.Child = row;
            return card;
        }

        private void RewireAttachmentCard(Border card, InlineUIContainer uic)
        {
            if (card == null || uic == null) return;
            string tag = card.Tag as string;
            if (string.IsNullOrEmpty(tag) || !tag.StartsWith("ATTACHMENT|")) return;
            string[] parts = tag.Split('|');
            if (parts.Length < 3) return;
            string relPath = parts[1];
            string origName = parts[2];

            card.Cursor = Cursors.Hand;
            card.ToolTip = origName + "\n单击直接打开 · 右键另存为 / 定位文件夹 / 删除";

            if (_wiredUiElements.Add(card))
            {
                card.MouseEnter += delegate
                {
                    card.Background = UiStyles.Brush("#F1F5F9");
                    card.BorderBrush = UiStyles.Brush("#94A3B8");
                };
                card.MouseLeave += delegate
                {
                    card.Background = UiStyles.Brush(225, 255, 255, 255);
                    card.BorderBrush = UiStyles.Brush("#CBD5E1");
                };
                card.PreviewMouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
                {
                    e.Handled = true;
                    OpenAttachmentFile(relPath, origName);
                };
            }

            ContextMenu cm = new ContextMenu();
            MenuItem openMi = new MenuItem { Header = "📂 打开文件" };
            openMi.Click += delegate { OpenAttachmentFile(relPath, origName); };
            cm.Items.Add(openMi);

            MenuItem saveAsMi = new MenuItem { Header = "💾 另存为..." };
            saveAsMi.Click += delegate
            {
                string full = _storage.ResolveAttachmentPath(relPath);
                if (!File.Exists(full))
                {
                    MessageBox.Show("附件文件不存在或已被移除。", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                SaveFileDialog sfd = new SaveFileDialog { FileName = origName, Title = "将附件另存为" };
                if (sfd.ShowDialog(this) == true)
                {
                    try { File.Copy(full, sfd.FileName, true); }
                    catch (Exception ex) { MessageBox.Show("另存失败：" + ex.Message, "提示", MessageBoxButton.OK, MessageBoxImage.Warning); }
                }
            };
            cm.Items.Add(saveAsMi);

            MenuItem locateMi = new MenuItem { Header = "📁 打开所在目录" };
            locateMi.Click += delegate
            {
                string full = _storage.ResolveAttachmentPath(relPath);
                if (File.Exists(full))
                {
                    try { Process.Start("explorer.exe", "/select,\"" + full + "\""); } catch { }
                }
            };
            cm.Items.Add(locateMi);

            if (!Note.IsLocked)
            {
                cm.Items.Add(new Separator());
                MenuItem delMi = new MenuItem { Header = "🗑 删除此附件" };
                delMi.Click += delegate
                {
                    if (Note.IsLocked) return;
                    Paragraph parentP = uic.Parent as Paragraph;
                    if (parentP != null)
                    {
                        parentP.Inlines.Remove(uic);
                        _storage.DeleteAttachmentFile(relPath);
                        ScheduleSave();
                    }
                };
                cm.Items.Add(delMi);
            }
            card.ContextMenu = cm;
        }

        private void OpenAttachmentFile(string relPath, string origName)
        {
            string full = _storage.ResolveAttachmentPath(relPath);
            if (string.IsNullOrEmpty(full) || !File.Exists(full))
            {
                MessageBox.Show("找不到附件文件「" + origName + "」，可能已被手动移除。", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            try
            {
                Process.Start(new ProcessStartInfo(full) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show("无法打开该文件：" + ex.Message, "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void InsertAttachmentFileIntoEditor(string sourceFilePath, RichTextBox targetEditor = null)
        {
            if (Note.IsLocked || string.IsNullOrEmpty(sourceFilePath) || !File.Exists(sourceFilePath)) return;
            try
            {
                FileInfo fi = new FileInfo(sourceFilePath);
                if (fi.Length > 50L * 1024L * 1024L)
                {
                    if (MessageBox.Show(
                        string.Format("文件「{0}」较大（{1}），确定复制一份保存到便签本地附件库吗？", fi.Name, FormatFileSize(fi.Length)),
                        "大文件确认",
                        MessageBoxButton.YesNo,
                        MessageBoxImage.Question) != MessageBoxResult.Yes)
                    {
                        return;
                    }
                }

                string origName;
                long fileSize;
                string relPath = _storage.SaveAttachmentFile(Note.Id, sourceFilePath, out origName, out fileSize);
                Border card = CreateAttachmentCard(relPath, origName, fileSize);

                RichTextBox ed = targetEditor ?? GetTargetEditor();
                if (ed == null) return;
                TextPointer caret = ed.CaretPosition;
                InlineUIContainer uic = new InlineUIContainer(card, caret);
                uic.BaselineAlignment = BaselineAlignment.Center;
                RewireAttachmentCard(card, uic);
                ed.CaretPosition = uic.ContentEnd;
                ScheduleSave();
            }
            catch (Exception ex)
            {
                MessageBox.Show("添加附件失败：" + ex.Message, "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void OnInsertAttachment(object sender, RoutedEventArgs e)
        {
            if (Note.IsLocked) return;
            OpenFileDialog dlg = new OpenFileDialog();
            dlg.Title = "选择要添加的文档或文件附件";
            dlg.Filter = "常用文档|*.doc;*.docx;*.pdf;*.xls;*.xlsx;*.ppt;*.pptx;*.md;*.txt;*.zip;*.rar;*.7z|所有文件|*.*";
            dlg.Multiselect = true;
            if (dlg.ShowDialog(this) == true)
            {
                RichTextBox ed = GetTargetEditor();
                for (int i = 0; i < dlg.FileNames.Length; i++)
                {
                    if (IsImageFilePath(dlg.FileNames[i]))
                        InsertImageFileIntoEditor(dlg.FileNames[i], ed);
                    else
                        InsertAttachmentFileIntoEditor(dlg.FileNames[i], ed);
                }
            }
        }

        private void InsertImageFileIntoEditor(string filePath, RichTextBox targetEditor)
        {
            try
            {
                BitmapImage bi = new BitmapImage();
                bi.BeginInit();
                bi.CacheOption = BitmapCacheOption.OnLoad;
                bi.UriSource = new Uri(filePath, UriKind.Absolute);
                bi.EndInit();
                bi.Freeze();
                InsertBitmapIntoEditor(bi, targetEditor, false);
            }
            catch { }
        }

        private void OnEditorPasting(object sender, DataObjectPastingEventArgs e)
        {
            if (Note.IsLocked)
            {
                e.CancelCommand();
                return;
            }
            RichTextBox targetEd = sender as RichTextBox;
            if (Clipboard.ContainsImage())
            {
                BitmapSource bmp = Clipboard.GetImage();
                if (bmp != null)
                {
                    e.CancelCommand();
                    // Force opaque Bgr32 to fix Windows/WeChat/Snipaste 32-bit DIB zero-alpha blank white paste bug!
                    InsertBitmapIntoEditor(bmp, targetEd, true);
                    return;
                }
            }
            if (Clipboard.ContainsFileDropList())
            {
                System.Collections.Specialized.StringCollection files = Clipboard.GetFileDropList();
                bool hasAnyFile = false;
                for (int i = 0; i < files.Count; i++)
                {
                    if (!string.IsNullOrEmpty(files[i]) && File.Exists(files[i])) { hasAnyFile = true; break; }
                }
                if (hasAnyFile)
                {
                    e.CancelCommand();
                    for (int i = 0; i < files.Count; i++)
                    {
                        if (string.IsNullOrEmpty(files[i]) || !File.Exists(files[i])) continue;
                        if (IsImageFilePath(files[i]))
                            InsertImageFileIntoEditor(files[i], targetEd);
                        else
                            InsertAttachmentFileIntoEditor(files[i], targetEd);
                    }
                }
            }
        }

        private static bool IsPointOnImageResizeZone(Image img, Point pt)
        {
            if (img == null || img.ActualWidth < 20 || img.ActualHeight < 20) return false;
            bool nearRight = (img.ActualWidth - pt.X) <= 18;
            bool nearBottom = (img.ActualHeight - pt.Y) <= 18;
            return nearRight || nearBottom;
        }

        private void OnWindowPreviewMouseMoveForImageResize(object sender, MouseEventArgs e)
        {
            if (_resizingImage == null) return;
            if (e.LeftButton != MouseButtonState.Pressed)
            {
                EndImageResize();
                return;
            }

            Point cur = e.GetPosition(this);
            double dx = cur.X - _imgResizeStartPt.X;
            double dy = cur.Y - _imgResizeStartPt.Y;
            double delta = (Math.Abs(dx) >= Math.Abs(dy)) ? dx : (dy * _imgResizeAspect);

            double maxW = Math.Max(180, ActualWidth - 62);
            double newW = Math.Max(48, Math.Min(maxW, _imgResizeStartW + delta));
            _resizingImage.MaxWidth = maxW;
            _resizingImage.Width = Math.Round(newW);
            _resizingImage.Height = double.NaN;
        }

        private void EndImageResize()
        {
            if (_resizingImage == null) return;
            _resizingImage = null;
            ScheduleSave();
        }

        private void ScaleImageWidth(Image img, double targetWidth)
        {
            if (img == null || Note.IsLocked) return;
            double maxW = Math.Max(180, ActualWidth - 62);
            double clamped = Math.Max(48, Math.Min(maxW, targetWidth));
            img.MaxWidth = maxW;
            img.Width = Math.Round(clamped);
            img.Height = double.NaN;
            ScheduleSave();
        }

        private void AttachImageContextMenu(Image img, InlineUIContainer uic)
        {
            if (img == null || uic == null) return;
            img.ToolTip = "拖动右边/下边或右下角可缩放大小 · Ctrl+滚轮缩放 · 右键更多选项";
            img.Cursor = Cursors.Hand;

            if (_wiredUiElements.Add(img))
            {
                img.MouseMove += delegate(object s, MouseEventArgs e)
                {
                    if (Note.IsLocked || _resizingImage != null) return;
                    Point pt = e.GetPosition(img);
                    bool nearRight = (img.ActualWidth - pt.X) <= 18;
                    bool nearBottom = (img.ActualHeight - pt.Y) <= 18;
                    if (nearRight && nearBottom) img.Cursor = Cursors.SizeNWSE;
                    else if (nearRight) img.Cursor = Cursors.SizeWE;
                    else if (nearBottom) img.Cursor = Cursors.SizeNS;
                    else img.Cursor = Cursors.Hand;
                };

                img.PreviewMouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
                {
                    if (Note.IsLocked) return;
                    Point pt = e.GetPosition(img);
                    if (IsPointOnImageResizeZone(img, pt))
                    {
                        _resizingImage = img;
                        _imgResizeStartPt = e.GetPosition(this);
                        _imgResizeStartW = img.ActualWidth > 20 ? img.ActualWidth : 220;
                        double h = img.ActualHeight > 20 ? img.ActualHeight : 160;
                        _imgResizeAspect = _imgResizeStartW / h;
                        e.Handled = true;
                    }
                };

                img.PreviewMouseWheel += delegate(object s, MouseWheelEventArgs e)
                {
                    if (Note.IsLocked) return;
                    if (Keyboard.Modifiers == ModifierKeys.Control)
                    {
                        double curW = img.ActualWidth > 20 ? img.ActualWidth : 220;
                        double factor = e.Delta > 0 ? 1.12 : 0.88;
                        ScaleImageWidth(img, curW * factor);
                        e.Handled = true;
                    }
                };
            }

            ContextMenu cm = new ContextMenu();

            MenuItem zoomIn = new MenuItem { Header = "🔍 放大 (+20%)" };
            zoomIn.Click += delegate
            {
                double curW = img.ActualWidth > 20 ? img.ActualWidth : 220;
                ScaleImageWidth(img, curW * 1.2);
            };
            cm.Items.Add(zoomIn);

            MenuItem zoomOut = new MenuItem { Header = "🔎 缩小 (-20%)" };
            zoomOut.Click += delegate
            {
                double curW = img.ActualWidth > 20 ? img.ActualWidth : 220;
                ScaleImageWidth(img, curW * 0.8);
            };
            cm.Items.Add(zoomOut);

            MenuItem fitW = new MenuItem { Header = "↔ 适应窗口宽度" };
            fitW.Click += delegate
            {
                ScaleImageWidth(img, Math.Max(180, ActualWidth - 62));
            };
            cm.Items.Add(fitW);

            MenuItem resetOrig = new MenuItem { Header = "1:1 恢复默认大小" };
            resetOrig.Click += delegate
            {
                if (Note.IsLocked) return;
                img.Width = double.NaN;
                img.Height = double.NaN;
                img.MaxWidth = Math.Max(160, ActualWidth - 62);
                ScheduleSave();
            };
            cm.Items.Add(resetOrig);

            cm.Items.Add(new Separator());

            MenuItem delImg = new MenuItem { Header = "🗑 删除此图片" };
            delImg.Click += delegate
            {
                if (Note.IsLocked) return;
                Paragraph parentP = uic.Parent as Paragraph;
                if (parentP != null)
                {
                    parentP.Inlines.Remove(uic);
                    ScheduleSave();
                }
            };
            cm.Items.Add(delImg);
            img.ContextMenu = cm;
        }

        private void InsertBitmapIntoEditor(BitmapSource source, RichTextBox targetEditor = null, bool forceOpaque = false)
        {
            BitmapSource finalSrc = source;
            if (forceOpaque)
            {
                try
                {
                    FormatConvertedBitmap conv = new FormatConvertedBitmap();
                    conv.BeginInit();
                    conv.Source = source;
                    conv.DestinationFormat = PixelFormats.Bgr32;
                    conv.EndInit();
                    conv.Freeze();
                    finalSrc = conv;
                }
                catch { }
            }

            // Encode to PNG in memory so XamlPackage saves cleanly with small footprint
            PngBitmapEncoder encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(finalSrc));
            byte[] pngBytes;
            using (MemoryStream ms = new MemoryStream())
            {
                encoder.Save(ms);
                pngBytes = ms.ToArray();
            }

            BitmapImage bi = new BitmapImage();
            bi.BeginInit();
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.StreamSource = new MemoryStream(pngBytes);
            bi.EndInit();
            bi.Freeze();

            Image img = new Image
            {
                Source = bi,
                Stretch = Stretch.Uniform,
                MaxWidth = Math.Max(160, Width - 50),
                Margin = new Thickness(0, 4, 0, 4)
            };

            RichTextBox ed = targetEditor ?? GetTargetEditor();
            if (ed == null) return;
            TextPointer caret = ed.CaretPosition;
            InlineUIContainer uic = new InlineUIContainer(img, caret);
            AttachImageContextMenu(img, uic);
            ed.CaretPosition = uic.ContentEnd;
            ScheduleSave();
        }

        private void OnToggleBold(object sender, RoutedEventArgs e)
        {
            if (Note.IsLocked) return;
            RichTextBox ed = GetTargetEditor();
            if (ed == null) return;
            EditingCommands.ToggleBold.Execute(null, ed);
            ed.Focus();
            ScheduleSave();
        }

        private void OnOpenTextColorPopup(object sender, RoutedEventArgs e)
        {
            if (Note.IsLocked) return;
            GetTargetEditor();
            _colorTextPopup.IsOpen = !_colorTextPopup.IsOpen;
        }

        private void OnOpenHighlightPopup(object sender, RoutedEventArgs e)
        {
            if (Note.IsLocked) return;
            GetTargetEditor();
            _highlightPopup.IsOpen = !_highlightPopup.IsOpen;
        }

        private void ApplyForegroundColor(string hex)
        {
            if (Note.IsLocked) return;
            RichTextBox ed = GetTargetEditor();
            if (ed == null) return;
            TextSelection sel = ed.Selection;
            if (!sel.IsEmpty)
            {
                sel.ApplyPropertyValue(TextElement.ForegroundProperty, BrushFromHex(hex));
            }
            ed.Focus();
            ScheduleSave();
        }

        private void ApplyHighlightColor(string hex)
        {
            if (Note.IsLocked) return;
            RichTextBox ed = GetTargetEditor();
            if (ed == null) return;
            TextSelection sel = ed.Selection;
            if (!sel.IsEmpty)
            {
                Brush val = string.IsNullOrEmpty(hex) ? (Brush)Brushes.Transparent : BrushFromHex(hex);
                sel.ApplyPropertyValue(TextElement.BackgroundProperty, val);
            }
            ed.Focus();
            ScheduleSave();
        }

        private void OnInsertCheckbox(object sender, RoutedEventArgs e)
        {
            if (Note.IsLocked) return;
            RichTextBox ed = GetTargetEditor();
            if (ed == null) return;
            Paragraph p = ed.CaretPosition.Paragraph;
            if (p == null)
            {
                p = new Paragraph();
                ed.Document.Blocks.Add(p);
            }
            else if (ParagraphHasCheckBox(p))
            {
                // Current line already has a checkbox -> create a new todo line right below it!
                Paragraph nextP = new Paragraph();
                ed.Document.Blocks.InsertAfter(p, nextP);
                p = nextP;
            }

            CheckBox cb = new CheckBox
            {
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 5, 0),
                Cursor = Cursors.Hand
            };
            WireCheckBoxEvents(cb, p);

            InlineUIContainer container = new InlineUIContainer(cb);
            container.BaselineAlignment = BaselineAlignment.Center;

            if (p.Inlines.FirstInline != null)
            {
                p.Inlines.InsertBefore(p.Inlines.FirstInline, container);
            }
            else
            {
                Run trailing = new Run("");
                p.Inlines.Add(container);
                p.Inlines.Add(trailing);
                ed.CaretPosition = trailing.ContentEnd;
            }
            ed.Focus();
            ScheduleSave();
        }

        private void OnInsertImage(object sender, RoutedEventArgs e)
        {
            if (Note.IsLocked) return;
            OpenFileDialog dlg = new OpenFileDialog();
            dlg.Title = "选择要插入的图片";
            dlg.Filter = "图片文件|*.png;*.jpg;*.jpeg;*.bmp;*.gif";
            if (dlg.ShowDialog(this) == true)
            {
                try
                {
                    BitmapImage bi = new BitmapImage();
                    bi.BeginInit();
                    bi.CacheOption = BitmapCacheOption.OnLoad;
                    bi.UriSource = new Uri(dlg.FileName, UriKind.Absolute);
                    bi.EndInit();
                    InsertBitmapIntoEditor(bi);
                }
                catch (Exception ex)
                {
                    MessageBox.Show("插入图片失败：" + ex.Message, "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
        }

        private void OnCycleLayerMode(object sender, RoutedEventArgs e)
        {
            NoteLayerMode cur = Note.GetLayerMode();
            if (cur == NoteLayerMode.Normal) SetLayerMode(NoteLayerMode.Topmost);
            else if (cur == NoteLayerMode.Topmost) SetLayerMode(NoteLayerMode.DesktopPinned);
            else SetLayerMode(NoteLayerMode.Normal);
        }

        private void SetLayerMode(NoteLayerMode mode)
        {
            Note.LayerMode = (int)mode;
            ApplyLayerMode();
            SaveMetadataImmediate();
        }

        private void OnToggleLock(object sender, RoutedEventArgs e)
        {
            SaveNow();
            Note.IsLocked = !Note.IsLocked;
            _isLoading = true;
            try
            {
                RebuildSectionTabsUI();
                RebuildPagesUI();
                ApplyLockState();
            }
            finally
            {
                _isLoading = false;
            }
            SaveMetadataImmediate();
        }

        private void OnOpenReminder(object sender, RoutedEventArgs e)
        {
            ReminderDialog dlg = new ReminderDialog(
                Note.GetReminderTime(),
                Note.GetRepeatMode(),
                Note.ReminderSoundId,
                Note.ReminderCustomSoundPath);
            dlg.Owner = this;
            if (dlg.ShowDialog() == true)
            {
                if (dlg.Cleared)
                {
                    Note.ReminderTimeIso = null;
                    Note.ReminderRepeat = (int)ReminderRepeatMode.None;
                    Note.ReminderTriggered = false;
                }
                else if (dlg.SelectedTime.HasValue)
                {
                    Note.ReminderTimeIso = dlg.SelectedTime.Value.ToString("o");
                    Note.ReminderRepeat = (int)dlg.SelectedRepeat;
                    Note.ReminderSoundId = dlg.SelectedSoundId;
                    Note.ReminderCustomSoundPath = dlg.SelectedCustomSoundPath;
                    Note.ReminderTriggered = false;
                }
                UpdateReminderBadge();
                SaveMetadataImmediate();
            }
        }

        private void OnToggleSettings(object sender, RoutedEventArgs e)
        {
            UpdateCategoryUI();
            _settingsPopup.IsOpen = !_settingsPopup.IsOpen;
        }

        private void OnCategoryChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isLoading || _categoryCombo.SelectedItem == null) return;
            CommitCategory(_categoryCombo.SelectedItem.ToString());
        }

        private void OnCategoryTextCommitted(object sender, RoutedEventArgs e)
        {
            if (_isLoading) return;
            CommitCategory(_categoryCombo.Text);
        }

        private void CommitCategory(string raw)
        {
            string cat = (raw ?? "").Trim();
            if (string.IsNullOrEmpty(cat)) cat = "日常";
            if (Note.Category != cat)
            {
                Note.Category = cat;
                _controller.EnsureCategoryExists(cat);
                UpdateCategoryUI();
                SaveMetadataImmediate();
            }
        }

        private void OnOpacitySliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_isLoading) return;
            Note.Opacity = Math.Round(_opacitySlider.Value, 2);
            ApplyOpacity();
            ScheduleSave();
        }

        private void OnFontFamilyChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isLoading || _fontCombo.SelectedItem == null) return;
            Note.FontFamily = _fontCombo.SelectedItem.ToString();
            ApplyFont(true);
            ScheduleSave();
        }

        private void ChangeFontSize(int delta)
        {
            double next = Math.Max(10, Math.Min(36, Note.FontSize + delta));
            Note.FontSize = next;
            ApplyFont(true);
            ScheduleSave();
        }

        private void OnNewNoteClick(object sender, RoutedEventArgs e)
        {
            _controller.CreateNewNote(Note.Left + 30, Note.Top + 30, Note.Category, Note.ColorId);
        }

        private void OnHideNote(object sender, RoutedEventArgs e)
        {
            SaveNow();
            _controller.HideSingleNote(Note.Id);
        }

        private void OnDeleteNote(object sender, RoutedEventArgs e)
        {
            // Smart delete: if the user selected an image or text inside the note, delete ONLY the selection!
            RichTextBox ed = GetTargetEditor();
            if (!Note.IsLocked && ed != null && ed.Selection != null && !ed.Selection.IsEmpty)
            {
                ed.Selection.Text = "";
                ed.Focus();
                ScheduleSave();
                return;
            }

            string title = Note.IsLinkedDoc
                ? (string.IsNullOrEmpty(Note.Title) ? "关联笔记" : Note.Title)
                : Note.GetDisplaySnippet();
            if (MessageBox.Show(
                "确定删除【整篇便签】「" + title + "」吗？（删除后可在回收站恢复）\n\n提示：如果只想删除图片或文字，请先选中后点击此按钮 / 按 Delete 键，或在图片上右键删除。",
                "删除整篇便签确认",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question) != MessageBoxResult.Yes)
            {
                return;
            }
            SaveNow();
            _controller.SoftDeleteNote(Note.Id);
        }

        private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape && (_settingsPopup.IsOpen || _colorTextPopup.IsOpen || _highlightPopup.IsOpen || _typographyPopup.IsOpen || _listSymbolPopup.IsOpen || _headingPopup.IsOpen))
            {
                _settingsPopup.IsOpen = false;
                _colorTextPopup.IsOpen = false;
                _highlightPopup.IsOpen = false;
                _typographyPopup.IsOpen = false;
                _listSymbolPopup.IsOpen = false;
                _headingPopup.IsOpen = false;
                e.Handled = true;
            }
        }

        private void ScheduleSave()
        {
            _saveTimer.Stop();
            _saveTimer.Start();
        }

        private void OnSaveTimerTick(object sender, EventArgs e)
        {
            _saveTimer.Stop();
            SaveNow();
        }

        public void SaveNow()
        {
            if (_isLoading || _pageEditors.Count == 0) return;
            try
            {
                NoteSectionInfo sec = ActiveSection;
                for (int i = 0; i < _pageEditors.Count; i++)
                {
                    FlowDocument doc = _pageEditors[i].Document;
                    List<HeadingToggleState> collapsedBackup = TemporarilyExpandAllHeadings(doc);
                    try
                    {
                        SetSavedTodoStatesForPage(i, ExtractParagraphTodoStates(doc));
                        sec.SetAttachmentsForPage(i, ExtractPageAttachments(doc));
                        sec.SetHeadingsForPage(i, ExtractPageHeadings(doc, collapsedBackup));
                        _storage.SaveFlowDocument(Note.Id, sec.Id, i, doc);
                    }
                    finally
                    {
                        RestoreTemporarilyCollapsedHeadings(doc, collapsedBackup);
                    }
                }
                sec.PageCount = _pageEditors.Count;
                sec.CurrentPageIndex = _currentPageIndex;
                if (string.IsNullOrEmpty(sec.Id))
                {
                    Note.PageCount = sec.PageCount;
                    Note.CurrentPageIndex = sec.CurrentPageIndex;
                }
                Note.CurrentSectionIndex = _currentSectionIndex;
                UpdateNotePlainTextSummary();
                Note.UpdatedAtIso = DateTime.Now.ToString("o");
                _controller.NotifyNoteUpdated(Note);
            }
            catch { }
        }

        private List<int> ExtractParagraphTodoStates(FlowDocument doc)
        {
            List<int> states = new List<int>();
            foreach (Block block in doc.Blocks)
            {
                Paragraph p = block as Paragraph;
                if (p == null) continue;
                int st = -1;
                foreach (Inline inline in p.Inlines)
                {
                    InlineUIContainer uic = inline as InlineUIContainer;
                    if (uic != null)
                    {
                        CheckBox cb = uic.Child as CheckBox;
                        if (cb != null)
                        {
                            st = (cb.IsChecked == true) ? 1 : 0;
                            break;
                        }
                    }
                }
                states.Add(st);
            }
            return states;
        }

        private void SaveMetadataImmediate()
        {
            Note.UpdatedAtIso = DateTime.Now.ToString("o");
            _controller.NotifyNoteUpdated(Note);
        }

        private string ExtractPlainText(FlowDocument doc)
        {
            StringBuilder sb = new StringBuilder();
            foreach (Block block in doc.Blocks)
            {
                Paragraph p = block as Paragraph;
                if (p == null) continue;
                foreach (Inline inline in p.Inlines)
                {
                    InlineUIContainer uic = inline as InlineUIContainer;
                    if (uic != null)
                    {
                        CheckBox cb = uic.Child as CheckBox;
                        if (cb != null)
                        {
                            sb.Append(cb.IsChecked == true ? "[x] " : "[ ] ");
                        }
                        else if (uic.Child is Image)
                        {
                            sb.Append("[图片]");
                        }
                        else if (uic.Child is Border && ((Border)uic.Child).Tag is string && ((string)((Border)uic.Child).Tag).StartsWith("ATTACHMENT|"))
                        {
                            string[] ap = ((string)((Border)uic.Child).Tag).Split('|');
                            sb.Append(ap.Length >= 3 ? ("[附件:" + ap[2] + "]") : "[附件]");
                        }
                    }
                    else
                    {
                        Run r = inline as Run;
                        if (r != null) sb.Append(r.Text);
                    }
                }
                sb.AppendLine();
            }
            return sb.ToString().Replace("\u200A", "").Replace("\u2009", "").TrimEnd();
        }

        public void BringToFront()
        {
            if (!IsVisible) Show();
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            if (Note.GetLayerMode() == NoteLayerMode.DesktopPinned)
            {
                ApplyLayerMode();
                return;
            }
            bool wasTopmost = Topmost;
            Topmost = true;
            Activate();
            Topmost = wasTopmost;
            Program.Log(string.Format("NoteWindow BringToFront: Vis={0} Left={1} Top={2} W={3} H={4}", IsVisible, Left, Top, ActualWidth, ActualHeight));
        }

        public void ForceClose()
        {
            SaveNow();
            _allowClose = true;
            Close();
        }

        private void OnWindowClosing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (!_allowClose)
            {
                e.Cancel = true;
                OnHideNote(this, null);
                return;
            }
            if (_hwndSource != null)
            {
                _hwndSource.RemoveHook(WndProc);
            }
        }

        private static SolidColorBrush BrushFromHex(string hex)
        {
            Color c = (Color)ColorConverter.ConvertFromString(hex);
            return new SolidColorBrush(c);
        }
    }
}
