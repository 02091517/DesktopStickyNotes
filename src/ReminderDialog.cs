using System;
using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace DesktopStickyNotes
{
    public class ReminderDialog : Window
    {
        public DateTime? SelectedTime { get; private set; }
        public ReminderRepeatMode SelectedRepeat { get; private set; }
        public string SelectedSoundId { get; private set; }
        public string SelectedCustomSoundPath { get; private set; }
        public bool Cleared { get; private set; }

        private DatePicker _datePicker;
        private ComboBox _hourCombo;
        private ComboBox _minCombo;
        private ComboBox _repeatCombo;
        private ComboBox _soundCombo;
        private StackPanel _customFileRow;
        private TextBlock _customFileText;
        private string _customPath;

        protected override AutomationPeer OnCreateAutomationPeer()
        {
            return new SafeWindowAutomationPeer(this);
        }

        public ReminderDialog(
            DateTime? current,
            ReminderRepeatMode currentRepeat = ReminderRepeatMode.None,
            string currentSoundId = "chime",
            string currentCustomSoundPath = null)
        {
            Title = "设置提醒闹钟";
            Width = 385;
            Height = 365;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ResizeMode = ResizeMode.NoResize;
            Background = UiStyles.Brush("#F9FAFB");

            _customPath = currentCustomSoundPath;

            DateTime init = current.HasValue && current.Value > DateTime.Now
                ? current.Value
                : DateTime.Now.AddMinutes(30);

            StackPanel root = new StackPanel { Margin = new Thickness(18) };

            root.Children.Add(new TextBlock
            {
                Text = "快捷设置：",
                FontSize = 12,
                Foreground = UiStyles.Brush("#6B7280"),
                Margin = new Thickness(0, 0, 0, 6)
            });

            WrapPanel quickRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
            quickRow.Children.Add(CreateQuickBtn("+10分钟", delegate { SetDateTime(DateTime.Now.AddMinutes(10)); }));
            quickRow.Children.Add(CreateQuickBtn("+30分钟", delegate { SetDateTime(DateTime.Now.AddMinutes(30)); }));
            quickRow.Children.Add(CreateQuickBtn("+1小时", delegate { SetDateTime(DateTime.Now.AddHours(1)); }));
            quickRow.Children.Add(CreateQuickBtn("明天 9:00", delegate
            {
                SetDateTime(DateTime.Today.AddDays(1).AddHours(9));
            }));
            root.Children.Add(quickRow);

            root.Children.Add(new TextBlock
            {
                Text = "日期与时间：",
                FontSize = 12,
                Foreground = UiStyles.Brush("#6B7280"),
                Margin = new Thickness(0, 0, 0, 6)
            });

            StackPanel dtRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
            _datePicker = new DatePicker { Width = 152, SelectedDate = init.Date, Margin = new Thickness(0, 0, 8, 0) };
            _hourCombo = new ComboBox { Width = 66, Margin = new Thickness(0, 0, 4, 0) };
            _minCombo = new ComboBox { Width = 66 };

            for (int h = 0; h < 24; h++) _hourCombo.Items.Add(h.ToString("00"));
            for (int m = 0; m < 60; m++) _minCombo.Items.Add(m.ToString("00"));

            _hourCombo.SelectedIndex = init.Hour;
            _minCombo.SelectedIndex = init.Minute;

            dtRow.Children.Add(_datePicker);
            dtRow.Children.Add(_hourCombo);
            dtRow.Children.Add(new TextBlock { Text = ":", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) });
            dtRow.Children.Add(_minCombo);
            root.Children.Add(dtRow);

            DockPanel repRow = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
            repRow.Children.Add(new TextBlock
            {
                Text = "重复周期：",
                FontSize = 12,
                Foreground = UiStyles.Brush("#6B7280"),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            });
            _repeatCombo = new ComboBox { Width = 170, Height = 26, HorizontalAlignment = HorizontalAlignment.Left };
            _repeatCombo.Items.Add("仅提醒一次");
            _repeatCombo.Items.Add("每天重复");
            _repeatCombo.Items.Add("每周重复");
            _repeatCombo.Items.Add("每月重复");
            _repeatCombo.SelectedIndex = (int)currentRepeat;
            repRow.Children.Add(_repeatCombo);
            root.Children.Add(repRow);

            // Alarm Sound Row
            DockPanel soundRow = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            soundRow.Children.Add(new TextBlock
            {
                Text = "提醒铃声：",
                FontSize = 12,
                Foreground = UiStyles.Brush("#6B7280"),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            });

            Button previewBtn = new Button
            {
                Content = "🔊 试听",
                Padding = new Thickness(10, 4, 10, 4),
                Margin = new Thickness(8, 0, 0, 0),
                FontSize = 11.5,
                Style = UiStyles.CreatePillButtonStyle(UiStyles.Brush("#FEF3C7"), UiStyles.Brush("#FDE68A"), UiStyles.Brush("#92400E"), UiStyles.Brush("#FCD34D"), 7)
            };
            previewBtn.Click += OnPreviewSound;
            DockPanel.SetDock(previewBtn, Dock.Right);
            soundRow.Children.Add(previewBtn);

            _soundCombo = new ComboBox { Height = 26 };
            int selSoundIdx = 0;
            string initSound = string.IsNullOrEmpty(currentSoundId) ? "chime" : currentSoundId;
            for (int i = 0; i < SoundService.BuiltinOptions.Length; i++)
            {
                _soundCombo.Items.Add(SoundService.BuiltinOptions[i].Name);
                if (SoundService.BuiltinOptions[i].Id == initSound) selSoundIdx = i;
            }
            _soundCombo.SelectedIndex = selSoundIdx;
            _soundCombo.SelectionChanged += OnSoundSelectionChanged;
            soundRow.Children.Add(_soundCombo);
            root.Children.Add(soundRow);

            // Custom audio file picker row
            _customFileRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(68, 0, 0, 12),
                Visibility = (initSound == "custom") ? Visibility.Visible : Visibility.Collapsed
            };
            Button browseBtn = new Button
            {
                Content = "选择音频文件...",
                Padding = new Thickness(9, 3, 9, 3),
                FontSize = 11.5,
                Style = UiStyles.CreatePillButtonStyle(Brushes.White, UiStyles.Brush("#F3F4F6"), UiStyles.Brush("#374151"), UiStyles.Brush("#D1D5DB"), 7)
            };
            browseBtn.Click += OnBrowseAudioFile;
            _customFileText = new TextBlock
            {
                Text = string.IsNullOrEmpty(_customPath) ? "未选择文件" : Path.GetFileName(_customPath),
                FontSize = 11.5,
                Foreground = UiStyles.Brush("#6B7280"),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 0, 0),
                MaxWidth = 170,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            _customFileRow.Children.Add(browseBtn);
            _customFileRow.Children.Add(_customFileText);
            root.Children.Add(_customFileRow);

            DockPanel btnRow = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
            Button clearBtn = new Button
            {
                Content = "清除提醒",
                Padding = new Thickness(12, 6, 12, 6),
                FontSize = 12,
                Style = UiStyles.CreatePillButtonStyle(Brushes.White, UiStyles.Brush("#FEE2E2"), UiStyles.Brush("#DC2626"), UiStyles.Brush("#FECACA"), 8)
            };
            clearBtn.Click += delegate
            {
                SoundService.Stop();
                Cleared = true;
                SelectedTime = null;
                SelectedRepeat = ReminderRepeatMode.None;
                DialogResult = true;
                Close();
            };
            DockPanel.SetDock(clearBtn, Dock.Left);
            btnRow.Children.Add(clearBtn);

            StackPanel okCancel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            Button cancelBtn = new Button
            {
                Content = "取消",
                Padding = new Thickness(14, 6, 14, 6),
                Margin = new Thickness(0, 0, 8, 0),
                FontSize = 12,
                Style = UiStyles.CreatePillButtonStyle(Brushes.White, UiStyles.Brush("#F3F4F6"), UiStyles.Brush("#374151"), UiStyles.Brush("#D1D5DB"), 8)
            };
            cancelBtn.Click += delegate { SoundService.Stop(); DialogResult = false; Close(); };

            Button okBtn = new Button
            {
                Content = "确定",
                Padding = new Thickness(16, 6, 16, 6),
                FontSize = 12,
                Style = UiStyles.CreatePillButtonStyle(UiStyles.Brush("#D97706"), UiStyles.Brush("#B45309"), Brushes.White, null, 8)
            };
            okBtn.Click += OnConfirm;

            okCancel.Children.Add(cancelBtn);
            okCancel.Children.Add(okBtn);
            btnRow.Children.Add(okCancel);

            root.Children.Add(btnRow);
            Content = root;

            Closing += delegate { SoundService.Stop(); };
        }

        private string GetCurrentSoundId()
        {
            int idx = _soundCombo.SelectedIndex;
            if (idx < 0 || idx >= SoundService.BuiltinOptions.Length) return "chime";
            return SoundService.BuiltinOptions[idx].Id;
        }

        private void OnSoundSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            string id = GetCurrentSoundId();
            _customFileRow.Visibility = (id == "custom") ? Visibility.Visible : Visibility.Collapsed;
        }

        private void OnBrowseAudioFile(object sender, RoutedEventArgs e)
        {
            OpenFileDialog dlg = new OpenFileDialog
            {
                Title = "选择自定义提醒音频",
                Filter = "音频文件 (*.mp3;*.wav;*.wma)|*.mp3;*.wav;*.wma|所有文件|*.*"
            };
            if (dlg.ShowDialog(this) == true)
            {
                _customPath = dlg.FileName;
                _customFileText.Text = Path.GetFileName(_customPath);
            }
        }

        private void OnPreviewSound(object sender, RoutedEventArgs e)
        {
            string id = GetCurrentSoundId();
            if (id == "custom" && (string.IsNullOrEmpty(_customPath) || !File.Exists(_customPath)))
            {
                MessageBox.Show("请先选择一个本地 .mp3 或 .wav 音频文件。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            SoundService.Play(id, _customPath);
        }

        private Button CreateQuickBtn(string text, Action onClick)
        {
            Button b = new Button
            {
                Content = text,
                Padding = new Thickness(9, 4, 9, 4),
                Margin = new Thickness(0, 0, 6, 4),
                FontSize = 11.5,
                Style = UiStyles.CreatePillButtonStyle(UiStyles.Brush("#FEF3C7"), UiStyles.Brush("#FDE68A"), UiStyles.Brush("#92400E"), UiStyles.Brush("#FCD34D"), 10)
            };
            b.Click += delegate { onClick(); };
            return b;
        }

        private void SetDateTime(DateTime dt)
        {
            _datePicker.SelectedDate = dt.Date;
            _hourCombo.SelectedIndex = dt.Hour;
            _minCombo.SelectedIndex = dt.Minute;
        }

        private void OnConfirm(object sender, RoutedEventArgs e)
        {
            if (!_datePicker.SelectedDate.HasValue)
            {
                MessageBox.Show("请选择日期。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            string soundId = GetCurrentSoundId();
            if (soundId == "custom" && (string.IsNullOrEmpty(_customPath) || !File.Exists(_customPath)))
            {
                MessageBox.Show("已选择「自定义音频」，请先点击「选择音频文件...」挑选一个音频。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            SoundService.Stop();
            DateTime d = _datePicker.SelectedDate.Value.Date;
            int h = Math.Max(0, _hourCombo.SelectedIndex);
            int m = Math.Max(0, _minCombo.SelectedIndex);
            SelectedTime = new DateTime(d.Year, d.Month, d.Day, h, m, 0);
            SelectedRepeat = (ReminderRepeatMode)Math.Max(0, _repeatCombo.SelectedIndex);
            SelectedSoundId = soundId;
            SelectedCustomSoundPath = _customPath;
            Cleared = false;
            DialogResult = true;
            Close();
        }
    }

    public class AlarmPopupWindow : Window
    {
        protected override AutomationPeer OnCreateAutomationPeer()
        {
            return new SafeWindowAutomationPeer(this);
        }

        public AlarmPopupWindow(NoteItem note, Action<int> onSnoozeMinutes, Action onOpenNote, Action onDismiss)
        {
            Title = "便签提醒";
            Width = 380;
            Height = 210;
            Topmost = true;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = UiStyles.Brush("#FFFBEB");

            StackPanel root = new StackPanel { Margin = new Thickness(18) };
            string rep = note.GetRepeatLabel();
            string repText = string.IsNullOrEmpty(rep) ? "" : " · 🔁" + rep;
            root.Children.Add(new TextBlock
            {
                Text = "⏰ 便签时间到了！ [" + (note.Category ?? "日常") + "]" + repText,
                FontSize = 14.5,
                FontWeight = FontWeights.Bold,
                Foreground = UiStyles.Brush("#B45309"),
                Margin = new Thickness(0, 0, 0, 10)
            });

            Border previewBox = new Border
            {
                Background = Brushes.White,
                BorderBrush = UiStyles.Brush("#FDE68A"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(12),
                Height = 76,
                Margin = new Thickness(0, 0, 0, 14)
            };
            previewBox.Child = new TextBlock
            {
                Text = note.GetDisplaySnippet(),
                TextWrapping = TextWrapping.Wrap,
                FontSize = 13,
                Foreground = UiStyles.Brush("#1F2937")
            };
            root.Children.Add(previewBox);

            WrapPanel btns = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
            btns.Children.Add(MakeBtn("稍后5分钟", false, delegate { SoundService.Stop(); onSnoozeMinutes(5); Close(); }));
            btns.Children.Add(MakeBtn("稍后15分钟", false, delegate { SoundService.Stop(); onSnoozeMinutes(15); Close(); }));
            btns.Children.Add(MakeBtn("打开便签", false, delegate { SoundService.Stop(); onOpenNote(); Close(); }));
            btns.Children.Add(MakeBtn("开始进行", true, delegate { SoundService.Stop(); onDismiss(); Close(); }));
            root.Children.Add(btns);

            Content = root;
            Loaded += delegate
            {
                SoundService.Play(note.ReminderSoundId, note.ReminderCustomSoundPath);
            };
            Closing += delegate { SoundService.Stop(); };
        }

        private Button MakeBtn(string text, bool primary, Action onClick)
        {
            Button b = new Button
            {
                Content = text,
                Padding = new Thickness(11, 5, 11, 5),
                Margin = new Thickness(6, 0, 0, 0),
                FontSize = 12,
                Style = UiStyles.CreatePillButtonStyle(
                    primary ? UiStyles.Brush("#D97706") : Brushes.White,
                    primary ? UiStyles.Brush("#B45309") : UiStyles.Brush("#F3F4F6"),
                    primary ? Brushes.White : UiStyles.Brush("#374151"),
                    primary ? null : UiStyles.Brush("#D1D5DB"),
                    8)
            };
            b.Click += delegate { onClick(); };
            return b;
        }
    }
}
