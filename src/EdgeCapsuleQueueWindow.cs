using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;

namespace DesktopStickyNotes
{
    public enum EdgeDockSide
    {
        None = 0,
        Left = 1,
        Right = 2,
        Top = 3
    }

    public class EdgeCapsuleQueueWindow : Window
    {
        private readonly AppController _controller;
        private EdgeDockSide _side = EdgeDockSide.Right;
        private bool _isExpanded = false;
        private bool _isClosed = false;
        private double _anchorTop = 140;

        public bool IsClosed { get { return _isClosed; } }

        private Grid _rootGrid;
        private StackPanel _queueStack;
        private ScrollViewer _queueScroll;

        public bool IsExpanded
        {
            get { return _isExpanded; }
        }

        public EdgeDockSide Side
        {
            get { return _side; }
        }

        protected override AutomationPeer OnCreateAutomationPeer()
        {
            return new SafeWindowAutomationPeer(this);
        }

        public EdgeCapsuleQueueWindow(AppController controller)
        {
            _controller = controller;

            Title = "便签胶囊队列";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            ResizeMode = ResizeMode.NoResize;
            Topmost = true;
            ShowActivated = false;
            Width = 185;
            SizeToContent = SizeToContent.Height;
            WindowStartupLocation = WindowStartupLocation.Manual;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            TextOptions.SetTextRenderingMode(this, TextRenderingMode.ClearType);

            Resources.Add(typeof(ScrollBar), UiStyles.CreateThinScrollBarStyle());

            _rootGrid = new Grid { Margin = new Thickness(8, 6, 0, 6) };
            _queueStack = new StackPanel
            {
                Orientation = Orientation.Vertical,
                HorizontalAlignment = HorizontalAlignment.Right
            };

            _queueScroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                MaxHeight = Math.Max(360, SystemParameters.WorkArea.Height - 120),
                Content = _queueStack
            };

            _rootGrid.Children.Add(_queueScroll);
            Content = _rootGrid;

            SourceInitialized += delegate { Win32Interop.HideFromAltTab(this); };
            Closed += delegate { _isClosed = true; };
        }

        public void SetSide(EdgeDockSide side, double? preferredTop = null)
        {
            if (side == EdgeDockSide.Left || side == EdgeDockSide.Right)
            {
                _side = side;
            }
            if (preferredTop.HasValue)
            {
                Rect wa = SystemParameters.WorkArea;
                _anchorTop = Math.Max(wa.Top + 20, Math.Min(wa.Bottom - 80, preferredTop.Value));
            }
            RebuildUI();
        }

        public void CollapseQueue()
        {
            _isExpanded = false;
            RebuildUI();
        }

        public void ExpandQueue()
        {
            _isExpanded = true;
            RebuildUI();
        }

        public void ShowAndRefresh()
        {
            if (_isClosed) return;
            if (!IsVisible)
            {
                Opacity = 0;
                Show();
            }
            RebuildUI();
            Opacity = 1;
        }

        public void RebuildUI()
        {
            _queueStack.Children.Clear();
            bool isRight = (_side != EdgeDockSide.Left);

            _rootGrid.Margin = isRight ? new Thickness(10, 6, 0, 6) : new Thickness(0, 6, 10, 6);
            _queueStack.HorizontalAlignment = isRight ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            _queueScroll.MaxHeight = Math.Max(360, SystemParameters.WorkArea.Height - 100);

            List<NoteItem> inProgressNotes = _controller.GetActiveQueueNotes();

            if (!_isExpanded)
            {
                // Single Master Capsule: "▶ 便签" or "▶ N个" (when there are in-progress tasks)
                Border master = CreateMasterCapsule(inProgressNotes.Count, isRight);
                _queueStack.Children.Add(master);
            }
            else
            {
                // 1. Top "▼ 收起" capsule (draggable vertically + click to collapse)
                Border collapsePill = CreateActionCapsule("▼", "收起", "收起胶囊", isRight, true, delegate
                {
                    CollapseQueue();
                });
                _queueStack.Children.Add(collapsePill);

                // 2. "✦ 总面板" & "📅 日历"
                Border boardPill = CreateActionCapsule("✦", "总面板", "打开/切换主管理面板", isRight, false, delegate
                {
                    _controller.ToggleMainBoardFromQueue(_side, Top);
                });
                _queueStack.Children.Add(boardPill);

                Border calPill = CreateActionCapsule("📅", "日历", "打开日历月视图（农历与日程）", isRight, false, delegate
                {
                    _controller.ShowCalendarWindow();
                });
                _queueStack.Children.Add(calPill);

                // 3. Only in-progress tasks
                for (int i = 0; i < inProgressNotes.Count; i++)
                {
                    NoteItem note = inProgressNotes[i];
                    _queueStack.Children.Add(CreateNoteSubCapsule(note, isRight));
                }
            }

            RepositionAtEdge();
        }

        private Border CreateMasterCapsule(int inProgressCount, bool isRight)
        {
            CornerRadius radius = isRight ? new CornerRadius(12, 0, 0, 12) : new CornerRadius(0, 12, 12, 0);
            Thickness borderTh = isRight ? new Thickness(1, 1, 0, 1) : new Thickness(0, 1, 1, 1);
            Thickness basePad = isRight ? new Thickness(8, 4, 7, 4) : new Thickness(7, 4, 8, 4);
            Thickness hoverPad = isRight ? new Thickness(12, 4, 10, 4) : new Thickness(10, 4, 12, 4);

            Border pill = new Border
            {
                Background = UiStyles.BrushWithAlpha("#F6F8F5", 0.96),
                BorderBrush = UiStyles.Brush("#BCC9B8"),
                BorderThickness = borderTh,
                CornerRadius = radius,
                Padding = basePad,
                Margin = new Thickness(0, 0, 0, 4),
                HorizontalAlignment = isRight ? HorizontalAlignment.Right : HorizontalAlignment.Left,
                Cursor = Cursors.Hand,
                ToolTip = "点击展开（总面板 / 日历 / 进行中），按住可上下拖动位置",
                UseLayoutRounding = true,
                SnapsToDevicePixels = true
            };

            StackPanel sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            TextBlock arrow = new TextBlock
            {
                Text = isRight ? "▶" : "◀",
                FontSize = 8,
                Foreground = UiStyles.Brush("#2F3E34"),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = isRight ? new Thickness(0, 0, 4, 0) : new Thickness(4, 0, 0, 0)
            };
            TextBlock lbl = new TextBlock
            {
                Text = inProgressCount > 0 ? (inProgressCount + "个") : "便签",
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = UiStyles.Brush("#26352B"),
                VerticalAlignment = VerticalAlignment.Center
            };

            if (isRight)
            {
                sp.Children.Add(arrow);
                sp.Children.Add(lbl);
            }
            else
            {
                sp.Children.Add(lbl);
                sp.Children.Add(arrow);
            }
            pill.Child = sp;

            // Hover only gently protrudes the pill — NEVER pops open a giant window!
            pill.MouseEnter += delegate
            {
                pill.Background = UiStyles.Brush("#FFFFFF");
                AnimatePadding(pill, hoverPad);
            };
            pill.MouseLeave += delegate
            {
                pill.Background = UiStyles.BrushWithAlpha("#F4F7F2", 0.96);
                AnimatePadding(pill, basePad);
            };

            AttachDragOrClick(pill, delegate
            {
                ExpandQueue();
            });

            return pill;
        }

        private Border CreateActionCapsule(string icon, string text, string tooltip, bool isRight, bool allowDragMove, Action onClick)
        {
            CornerRadius radius = isRight ? new CornerRadius(11, 0, 0, 11) : new CornerRadius(0, 11, 11, 0);
            Thickness borderTh = isRight ? new Thickness(1, 1, 0, 1) : new Thickness(0, 1, 1, 1);
            Thickness basePad = isRight ? new Thickness(8, 3.5, 7, 3.5) : new Thickness(7, 3.5, 8, 3.5);
            Thickness hoverPad = isRight ? new Thickness(13, 3.5, 10, 3.5) : new Thickness(10, 3.5, 13, 3.5);

            Border pill = new Border
            {
                Background = UiStyles.BrushWithAlpha("#F6F8F5", 0.96),
                BorderBrush = UiStyles.Brush("#BCC9B8"),
                BorderThickness = borderTh,
                CornerRadius = radius,
                Padding = basePad,
                Margin = new Thickness(0, 0, 0, 4.5),
                HorizontalAlignment = isRight ? HorizontalAlignment.Right : HorizontalAlignment.Left,
                Cursor = Cursors.Hand,
                ToolTip = tooltip,
                UseLayoutRounding = true,
                SnapsToDevicePixels = true
            };

            StackPanel sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            TextBlock ic = new TextBlock
            {
                Text = icon,
                FontSize = 9,
                Foreground = UiStyles.Brush("#3B4D41"),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 4, 0)
            };
            TextBlock tb = new TextBlock
            {
                Text = text,
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = UiStyles.Brush("#26352B"),
                VerticalAlignment = VerticalAlignment.Center
            };
            sp.Children.Add(ic);
            sp.Children.Add(tb);
            pill.Child = sp;

            pill.MouseEnter += delegate
            {
                pill.Background = UiStyles.Brush("#FFFFFF");
                AnimatePadding(pill, hoverPad);
            };
            pill.MouseLeave += delegate
            {
                pill.Background = UiStyles.BrushWithAlpha("#F4F7F2", 0.95);
                AnimatePadding(pill, basePad);
            };

            if (allowDragMove)
            {
                AttachDragOrClick(pill, onClick);
            }
            else
            {
                pill.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
                {
                    e.Handled = true;
                    onClick();
                };
            }

            return pill;
        }

        private Border CreateNoteSubCapsule(NoteItem note, bool isRight)
        {
            bool isOpen = _controller.IsNoteWindowOpenAndVisible(note.Id);
            NoteColorPreset preset = NoteColorPreset.GetById(note.ColorId);

            CornerRadius radius = isRight ? new CornerRadius(11, 0, 0, 11) : new CornerRadius(0, 11, 11, 0);
            Thickness borderTh = isRight ? new Thickness(1, 1, 0, 1) : new Thickness(0, 1, 1, 1);
            Thickness basePad = isRight ? new Thickness(8, 3.5, 7, 3.5) : new Thickness(7, 3.5, 8, 3.5);
            Thickness hoverPad = isRight ? new Thickness(14, 3.5, 9, 3.5) : new Thickness(9, 3.5, 14, 3.5);

            Brush normalBg = isOpen ? UiStyles.BrushWithAlpha(preset.HeaderHex, 0.95) : UiStyles.BrushWithAlpha("#F4F7F2", 0.94);
            Brush hoverBg = UiStyles.Brush("#FFFFFF");
            Brush normalBorder = isOpen ? UiStyles.Brush(preset.BorderHex) : UiStyles.Brush("#C8D3C5");

            Border pill = new Border
            {
                Background = normalBg,
                BorderBrush = normalBorder,
                BorderThickness = borderTh,
                CornerRadius = radius,
                Padding = basePad,
                Margin = new Thickness(0, 0, 0, 4.5),
                HorizontalAlignment = isRight ? HorizontalAlignment.Right : HorizontalAlignment.Left,
                Cursor = Cursors.Hand,
                UseLayoutRounding = true,
                SnapsToDevicePixels = true
            };

            StackPanel sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

            // Icon: "✓" if todo-style note, else "✎" (matching the video!)
            bool hasTodo = (note.PlainText != null && (note.PlainText.Contains("[ ]") || note.PlainText.Contains("[x]")));
            TextBlock prefixIcon = new TextBlock
            {
                Text = hasTodo ? "✓" : "✎",
                FontSize = 10,
                FontWeight = FontWeights.Bold,
                Foreground = UiStyles.Brush("#4A6352"),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 4, 0)
            };

            string title = GetNoteShortTitle(note);
            TextBlock titleBlock = new TextBlock
            {
                Text = title,
                FontSize = 11,
                FontWeight = FontWeights.Medium,
                Foreground = UiStyles.Brush("#1F2D24"),
                VerticalAlignment = VerticalAlignment.Center,
                MaxWidth = 66,
                TextTrimming = TextTrimming.CharacterEllipsis
            };

            // Hover-only quick action button: tuck if open, or mark completed if tucked in-progress task
            Border closeBtn = new Border
            {
                Width = 15,
                Height = 15,
                CornerRadius = new CornerRadius(7.5),
                Background = Brushes.Transparent,
                Margin = new Thickness(5, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Visibility = Visibility.Collapsed,
                ToolTip = isOpen ? "收起该便签窗口" : "标记完成（直接移入已完成）"
            };
            TextBlock closeTxt = new TextBlock
            {
                Text = isOpen ? "×" : "✓",
                FontSize = isOpen ? 10.5 : 9.5,
                FontWeight = FontWeights.Bold,
                Foreground = isOpen ? UiStyles.Brush("#6B7280") : UiStyles.Brush("#059669"),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, isOpen ? -1 : 0, 0, 0)
            };
            closeBtn.Child = closeTxt;
            closeBtn.MouseEnter += delegate
            {
                closeBtn.Background = isOpen ? UiStyles.Brush("#FEE2E2") : UiStyles.Brush("#D1FAE5");
                closeTxt.Foreground = isOpen ? UiStyles.Brush("#DC2626") : UiStyles.Brush("#047857");
            };
            closeBtn.MouseLeave += delegate
            {
                closeBtn.Background = Brushes.Transparent;
                closeTxt.Foreground = isOpen ? UiStyles.Brush("#6B7280") : UiStyles.Brush("#059669");
            };
            closeBtn.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
            };
            closeBtn.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                if (_controller.IsNoteWindowOpenAndVisible(note.Id))
                {
                    _controller.TuckNoteIntoQueue(note.Id);
                }
                else
                {
                    _controller.AdvanceNoteStage(note.Id);
                }
                RebuildUI();
            };

            sp.Children.Add(prefixIcon);
            sp.Children.Add(titleBlock);
            sp.Children.Add(closeBtn);
            pill.Child = sp;

            // Hover: smoothly protrude outward ("凸出来") + show more text + reveal "×" button!
            pill.MouseEnter += delegate
            {
                pill.Background = hoverBg;
                titleBlock.MaxWidth = 112;
                closeBtn.Visibility = Visibility.Visible;
                AnimatePadding(pill, hoverPad);
            };
            pill.MouseLeave += delegate
            {
                pill.Background = normalBg;
                titleBlock.MaxWidth = 66;
                closeBtn.Visibility = Visibility.Collapsed;
                AnimatePadding(pill, basePad);
            };

            // Click: open (or toggle) that specific note window beside the queue!
            pill.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                _controller.OpenOrToggleNoteFromQueue(note.Id, _side, Top);
                RebuildUI();
            };

            return pill;
        }

        private string GetNoteShortTitle(NoteItem n)
        {
            if (!string.IsNullOrWhiteSpace(n.Title)) return n.Title.Trim();
            string raw = (n.PlainText ?? "").Replace("[ ]", "").Replace("[x]", "").Trim();
            if (!string.IsNullOrEmpty(raw))
            {
                string[] lines = raw.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                if (lines.Length > 0 && !string.IsNullOrWhiteSpace(lines[0]))
                {
                    return lines[0].Trim();
                }
            }
            return "[" + (string.IsNullOrEmpty(n.Category) ? "日常" : n.Category) + "] 空白便签";
        }

        private void AnimatePadding(Border target, Thickness toPadding)
        {
            ThicknessAnimation anim = new ThicknessAnimation(toPadding, TimeSpan.FromMilliseconds(130));
            target.BeginAnimation(Border.PaddingProperty, anim);
        }

        private void AttachDragOrClick(UIElement el, Action onClick)
        {
            el.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.LeftButton != MouseButtonState.Pressed) return;
                e.Handled = true;
                double startTop = Top;
                double startLeft = Left;

                // Use Windows native DragMove (guaranteed kernel-level release; never leaks MouseCapture to lock taskbar)
                try { DragMove(); }
                catch { }

                bool moved = Math.Abs(Top - startTop) > 4 || Math.Abs(Left - startLeft) > 4;
                if (moved)
                {
                    Rect wa = SystemParameters.WorkArea;
                    double h = ActualHeight > 20 ? ActualHeight : 44;
                    _anchorTop = Math.Max(wa.Top + 12, Math.Min(wa.Bottom - h - 12, Top));
                    Top = _anchorTop;
                    Left = (_side == EdgeDockSide.Left) ? wa.Left : (wa.Right - Width);
                }
                else if (onClick != null)
                {
                    onClick();
                }
            };
        }

        public void RepositionAtEdge()
        {
            if (!IsVisible) return;
            Dispatcher.BeginInvoke(new Action(delegate
            {
                UpdateLayout();
                Rect wa = SystemParameters.WorkArea;
                double h = ActualHeight > 10 ? ActualHeight : 40;

                Top = Math.Max(wa.Top + 12, Math.Min(wa.Bottom - Math.Min(h, wa.Height - 24) - 12, _anchorTop));
                if (_side == EdgeDockSide.Left)
                {
                    Left = wa.Left;
                }
                else
                {
                    Left = wa.Right - Width;
                }
            }), System.Windows.Threading.DispatcherPriority.Loaded);
        }
    }
}
