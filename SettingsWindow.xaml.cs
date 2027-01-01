using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace DesktopClock;

public partial class SettingsWindow : Window
{
    private readonly Action<AppSettings> _onSave;
    private readonly AlarmManager _alarmManager;
    private readonly DispatcherTimer _countdownUiTimer;
    private readonly List<AlarmItem> _alarms = new List<AlarmItem>();

    public SettingsWindow(AppSettings current, AlarmManager alarmManager, Action<AppSettings> onSave)
    {
        InitializeComponent();
        AppIcon.Apply(this);
        Title = "桌面时钟 - 设置" + EditionInfo.Suffix;
        _onSave = onSave;
        _alarmManager = alarmManager;

        for (int i = 0; i <= 60; i++) CntMinutesCombo.Items.Add($"{i} 分钟");
        for (int i = 0; i <= 59; i++) CntSecondsCombo.Items.Add($"{i} 秒");

        LoadIntoControls(current);

        ResetButton.Click += (_, _) => LoadIntoControls(new AppSettings());
        CancelButton.Click += (_, _) => Close();
        SaveButton.Click += (_, _) => SaveAndApply();

        CntStartPauseButton.Click += (_, _) => OnStartPauseClicked();
        CntResetButton.Click += (_, _) => _alarmManager.ResetCountdown();

        Preset5Button.Click += (_, _) => ApplyCountdownPreset(5);
        Preset10Button.Click += (_, _) => ApplyCountdownPreset(10);
        Preset20Button.Click += (_, _) => ApplyCountdownPreset(20);
        Preset30Button.Click += (_, _) => ApplyCountdownPreset(30);
        Preset60Button.Click += (_, _) => ApplyCountdownPreset(60);

        AddAlarmButton.Click += (_, _) => AddAlarm();

        _alarmManager.AlarmStateChanged += OnAlarmStateChanged;
        Closed += (_, _) =>
        {
            _alarmManager.AlarmStateChanged -= OnAlarmStateChanged;
            _countdownUiTimer.Stop();
        };

        _countdownUiTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        _countdownUiTimer.Tick += (_, _) => UpdateCountdownUi();
        _countdownUiTimer.Start();
        UpdateCountdownUi();
    }

    private void OnAlarmStateChanged()
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            AppSettings latest = _alarmManager.CurrentSettings;
            _alarms.Clear();
            foreach (AlarmItem a in latest.Alarms) _alarms.Add(a.Clone());
            RefreshAlarmList();
        }));
    }

    private void ApplyCountdownPreset(int minutes)
    {
        CntMinutesCombo.SelectedIndex = MathCompat.Clamp(minutes, 0, 60);
        CntSecondsCombo.SelectedIndex = 0;
    }

    private void LoadIntoControls(AppSettings s)
    {
        MarginBox.Text = s.RightMargin.ToString("0");
        OffsetBox.Text = s.VerticalOffset.ToString("0");
        IntervalBox.Text = s.RefreshIntervalSeconds.ToString();
        AutoStartCheck.IsChecked = AutoStart.IsEnabled();

        CntMinutesCombo.SelectedIndex = MathCompat.Clamp(s.CountdownMinutes, 0, 60);
        CntSecondsCombo.SelectedIndex = MathCompat.Clamp(s.CountdownSeconds, 0, 59);
        CntRemarkBox.Text = s.CountdownRemark;

        _alarms.Clear();
        foreach (AlarmItem a in s.Alarms) _alarms.Add(a.Clone());
        RefreshAlarmList();
    }

    private void RefreshAlarmList()
    {
        AlarmListPanel.Children.Clear();
        foreach (AlarmItem alarm in _alarms)
        {
            AlarmListPanel.Children.Add(BuildAlarmRow(alarm));
        }

        EmptyAlarmText.Visibility = _alarms.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        DateTime now = DateTime.Now;
        AlarmItem? next = AlarmSchedule.GetNextAlarm(_alarms, now);
        if (next == null)
        {
            NextAlarmSummaryText.Text = "暂无启用的闹钟";
        }
        else
        {
            DateTime nextTime = AlarmSchedule.GetNextRing(next, now)!.Value;
            string extra = AlarmSchedule.RepeatSummary(next);
            if (!string.IsNullOrWhiteSpace(next.Remark)) extra += " · " + next.Remark;
            NextAlarmSummaryText.Text =
                $"下次响铃：{AlarmSchedule.FormatNextRingDuration(now, nextTime)}（{nextTime:HH:mm} · {extra}）";
        }
    }

    private Border BuildAlarmRow(AlarmItem alarm)
    {
        var row = new Border
        {
            Background = Brushes.Transparent,
            BorderBrush = new SolidColorBrush(Color.FromRgb(0xF1, 0xF5, 0xF9)),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Height = 32,
            Padding = new Thickness(2, 0, 2, 0),
            Cursor = Cursors.Hand
        };

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(46) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var timeText = new TextBlock
        {
            Text = alarm.Repeat == RepeatMode.Shift ? "轮班" : $"{alarm.Hour:00}:{alarm.Minute:00}",
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            Foreground = alarm.Enabled
                ? new SolidColorBrush(Color.FromRgb(0x1E, 0x29, 0x3B))
                : new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8)),
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(timeText, 0);

        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) };
        info.Children.Add(new TextBlock
        {
            Text = AlarmSchedule.RepeatSummary(alarm),
            FontSize = 11.5,
            Foreground = alarm.Enabled
                ? new SolidColorBrush(Color.FromRgb(0x47, 0x55, 0x69))
                : new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8)),
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        if (!string.IsNullOrWhiteSpace(alarm.Remark))
        {
            info.Children.Add(new TextBlock
            {
                Text = alarm.Remark,
                FontSize = 10.5,
                Foreground = new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8)),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
        }
        Grid.SetColumn(info, 1);

        var toggle = new CheckBox
        {
            Style = (Style)FindResource("ToggleSwitch"),
            IsChecked = alarm.Enabled,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(4, 0, 4, 0),
            ToolTip = "启用 / 停用"
        };
        toggle.Checked += (_, _) =>
        {
            alarm.Enabled = true;
            if (alarm.Repeat == RepeatMode.Once)
                alarm.OnceDate = AlarmSchedule.ComputeOnceDate(alarm.Hour, alarm.Minute, DateTime.Now);
            RefreshAlarmList();
        };
        toggle.Unchecked += (_, _) => { alarm.Enabled = false; RefreshAlarmList(); };
        Grid.SetColumn(toggle, 2);

        var editButton = new Button
        {
            Content = "编辑",
            Style = (Style)FindResource("LinkButton"),
            Height = 22,
            Margin = new Thickness(4, 0, 0, 0)
        };
        editButton.Click += (_, _) => EditAlarm(alarm);
        Grid.SetColumn(editButton, 3);

        var deleteButton = new Button
        {
            Content = "删除",
            Style = (Style)FindResource("LinkDangerButton"),
            Height = 22,
            Margin = new Thickness(2, 0, 0, 0)
        };
        deleteButton.Click += (_, _) => DeleteAlarm(alarm);
        Grid.SetColumn(deleteButton, 4);

        grid.Children.Add(timeText);
        grid.Children.Add(info);
        grid.Children.Add(toggle);
        grid.Children.Add(editButton);
        grid.Children.Add(deleteButton);
        row.Child = grid;

        var hoverBrush = new SolidColorBrush(Color.FromRgb(0xF8, 0xFA, 0xFC));
        row.MouseEnter += (_, _) => row.Background = hoverBrush;
        row.MouseLeave += (_, _) => row.Background = Brushes.Transparent;

        row.MouseLeftButtonUp += (_, e) =>
        {
            if (IsInsideInteractive(e.OriginalSource as DependencyObject)) return;
            EditAlarm(alarm);
        };

        return row;
    }

    private static bool IsInsideInteractive(DependencyObject? source)
    {
        while (source != null)
        {
            if (source is ButtonBase) return true;
            source = VisualTreeHelper.GetParent(source);
        }
        return false;
    }

    private void AddAlarm()
    {
        if (_alarms.Count >= 20)
        {
            MessageBox.Show("最多添加 20 个闹钟。", "桌面时钟",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var dialog = new AlarmEditWindow(null) { Owner = this };
        if (dialog.ShowDialog() == true && dialog.Result != null)
        {
            _alarms.Add(dialog.Result);
            RefreshAlarmList();
        }
    }

    private void EditAlarm(AlarmItem alarm)
    {
        var dialog = new AlarmEditWindow(alarm) { Owner = this };
        if (dialog.ShowDialog() == true && dialog.Result != null)
        {
            int index = _alarms.FindIndex(a => a.Id == alarm.Id);
            if (index >= 0) _alarms[index] = dialog.Result;
            RefreshAlarmList();
        }
    }

    private void DeleteAlarm(AlarmItem alarm)
    {
        MessageBoxResult result = MessageBox.Show(
            $"确定删除 {alarm.Hour:00}:{alarm.Minute:00} 的闹钟吗？", "桌面时钟",
            MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (result != MessageBoxResult.Yes) return;
        _alarms.RemoveAll(a => a.Id == alarm.Id);
        RefreshAlarmList();
    }

    private void OnStartPauseClicked()
    {
        (bool running, bool paused, _) = _alarmManager.GetCountdownState();

        if (running)
        {
            _alarmManager.PauseCountdown();
            return;
        }
        if (paused)
        {
            _alarmManager.ResumeCountdown();
            return;
        }

        int minutes = MathCompat.Clamp(CntMinutesCombo.SelectedIndex, 0, 60);
        int seconds = MathCompat.Clamp(CntSecondsCombo.SelectedIndex, 0, 59);

        int totalSeconds = minutes * 60 + seconds;
        if (totalSeconds <= 0 || totalSeconds > 3600)
        {
            MessageBox.Show("倒计时时间需在 1 秒到 60 分钟之间。", "桌面时钟",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _alarmManager.StartCountdown(TimeSpan.FromSeconds(totalSeconds));
        UpdateCountdownUi();
    }

    private void UpdateCountdownUi()
    {
        (bool running, bool paused, TimeSpan remaining) = _alarmManager.GetCountdownState();
        int totalSec = (int)Math.Ceiling(remaining.TotalSeconds);
        if (totalSec < 0) totalSec = 0;
        string text = $"{totalSec / 60:00}:{totalSec % 60:00}";

        if (running)
        {
            CntStatusText.Text = "剩余 " + text;
            CntStatusText.Foreground = new SolidColorBrush(Color.FromRgb(0x16, 0xA3, 0x4A));
            CntStatusDot.Fill = new SolidColorBrush(Color.FromRgb(0x16, 0xA3, 0x4A));
            CntStartPauseButton.Content = "暂停";
        }
        else if (paused)
        {
            CntStatusText.Text = "已暂停，剩余 " + text;
            CntStatusText.Foreground = new SolidColorBrush(Color.FromRgb(0xD9, 0x77, 0x06));
            CntStatusDot.Fill = new SolidColorBrush(Color.FromRgb(0xD9, 0x77, 0x06));
            CntStartPauseButton.Content = "继续";
        }
        else
        {
            CntStatusText.Text = "未开始";
            CntStatusText.Foreground = new SolidColorBrush(Color.FromRgb(0x47, 0x55, 0x69));
            CntStatusDot.Fill = new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8));
            CntStartPauseButton.Content = "开始";
        }
    }

    private void SaveAndApply()
    {
        var s = new AppSettings
        {
            RightMargin = ParseDouble(MarginBox.Text, 56),
            VerticalOffset = ParseDouble(OffsetBox.Text, 0),
            RefreshIntervalSeconds = (int)Math.Round(ParseDouble(IntervalBox.Text, 10)),
            CountdownMinutes = MathCompat.Clamp(CntMinutesCombo.SelectedIndex, 0, 60),
            CountdownSeconds = MathCompat.Clamp(CntSecondsCombo.SelectedIndex, 0, 59),
            CountdownRemark = (CntRemarkBox.Text ?? string.Empty).Trim(),
            Alarms = _alarms.Select(a => a.Clone()).ToList()
        };

        s.Normalize();
        s.Save();
        AutoStart.SetEnabled(AutoStartCheck.IsChecked == true);
        _onSave(s);
        Close();
    }

    private static double ParseDouble(string? text, double fallback)
    {
        return double.TryParse((text ?? string.Empty).Trim(), out double v) ? v : fallback;
    }
}