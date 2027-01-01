using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace DesktopClock;

public partial class AlarmEditWindow : Window
{
    private readonly string _id;
    private readonly bool _enabled;
    private readonly List<ShiftDayTime> _shiftTimes = new List<ShiftDayTime>();
    private bool _suppressShiftEvents;

    public AlarmItem? Result { get; private set; }

    public AlarmEditWindow(AlarmItem? existing)
    {
        InitializeComponent();
        AppIcon.Apply(this);

        for (int i = 0; i <= 23; i++) HourCombo.Items.Add($"{i:00} 时");
        for (int i = 0; i <= 59; i++) MinuteCombo.Items.Add($"{i:00} 分");
        for (int i = 1; i <= 30; i++) ShiftCycleCombo.Items.Add($"{i} 天");

        AlarmItem src;
        if (existing == null)
        {
            DateTime now = DateTime.Now;
            src = new AlarmItem
            {
                Enabled = true,
                Hour = now.Hour,
                Minute = now.Minute,
                Repeat = RepeatMode.Once,
                WeekDaysMask = 0x1F,
                ShiftCycleDays = 4,
                ShiftStartDate = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            };
            Title = "添加闹钟";
        }
        else
        {
            src = existing.Clone();
            Title = "编辑闹钟";
        }

        _id = src.Id;
        _enabled = src.Enabled;

        HourCombo.SelectedIndex = MathCompat.Clamp(src.Hour, 0, 23);
        MinuteCombo.SelectedIndex = MathCompat.Clamp(src.Minute, 0, 59);
        RepeatCombo.SelectedIndex = MathCompat.Clamp((int)src.Repeat, 0, 4);

        int mask = src.Repeat == RepeatMode.Custom ? src.WeekDaysMask : 0x1F;
        if (mask == 0) mask = 0x1F;
        MonCheck.IsChecked = (mask & 1) != 0;
        TueCheck.IsChecked = (mask & 2) != 0;
        WedCheck.IsChecked = (mask & 4) != 0;
        ThuCheck.IsChecked = (mask & 8) != 0;
        FriCheck.IsChecked = (mask & 16) != 0;
        SatCheck.IsChecked = (mask & 32) != 0;
        SunCheck.IsChecked = (mask & 64) != 0;

        DeleteAfterRingCheck.IsChecked = src.DeleteAfterRing;
        RemarkBox.Text = src.Remark;

        // 初始化轮班数据
        _suppressShiftEvents = true;
        int cycle = MathCompat.Clamp(src.ShiftCycleDays, 1, 30);
        ShiftCycleCombo.SelectedIndex = cycle - 1;
        ShiftStartPicker.SelectedDate = AlarmSchedule.GetShiftStartDate(src);
        if (src.Repeat == RepeatMode.Shift && src.ShiftTimes != null && src.ShiftTimes.Count > 0)
        {
            foreach (ShiftDayTime t in src.ShiftTimes)
                _shiftTimes.Add(new ShiftDayTime { Hour = t.Hour, Minute = t.Minute });
        }
        EnsureShiftCount(cycle);
        _suppressShiftEvents = false;

        RepeatCombo.SelectionChanged += (_, _) => OnModeChanged();
        ShiftCycleCombo.SelectionChanged += (_, _) => OnShiftCycleChanged();
        ShiftStartPicker.SelectedDateChanged += (_, _) =>
        {
            if (!_suppressShiftEvents) RebuildShiftRows();
        };
        CancelButton.Click += (_, _) => { DialogResult = false; };
        SaveButton.Click += (_, _) => OnSave();

        OnModeChanged();
    }

    private void OnModeChanged()
    {
        RepeatMode mode = (RepeatMode)MathCompat.Clamp(RepeatCombo.SelectedIndex, 0, 4);
        TimeCard.Visibility = mode == RepeatMode.Shift ? Visibility.Collapsed : Visibility.Visible;
        WeekdayPanel.Visibility = mode == RepeatMode.Custom ? Visibility.Visible : Visibility.Collapsed;
        ShiftPanel.Visibility = mode == RepeatMode.Shift ? Visibility.Visible : Visibility.Collapsed;

        if (mode == RepeatMode.Shift)
        {
            int cycle = ShiftCycleCombo.SelectedIndex >= 0 ? ShiftCycleCombo.SelectedIndex + 1 : 4;
            EnsureShiftCount(cycle);
            RebuildShiftRows();
        }
    }

    private void EnsureShiftCount(int cycle)
    {
        if (_shiftTimes.Count == 0)
        {
            int h = MathCompat.Clamp(HourCombo.SelectedIndex, 0, 23);
            int m = MathCompat.Clamp(MinuteCombo.SelectedIndex, 0, 59);
            _shiftTimes.Add(new ShiftDayTime { Hour = h, Minute = m });
        }
        while (_shiftTimes.Count < cycle)
        {
            ShiftDayTime last = _shiftTimes[_shiftTimes.Count - 1];
            _shiftTimes.Add(new ShiftDayTime { Hour = last.Hour, Minute = last.Minute });
        }
        if (_shiftTimes.Count > cycle)
            _shiftTimes.RemoveRange(cycle, _shiftTimes.Count - cycle);
    }

    private void OnShiftCycleChanged()
    {
        if (_suppressShiftEvents) return;
        int cycle = ShiftCycleCombo.SelectedIndex >= 0 ? ShiftCycleCombo.SelectedIndex + 1 : 4;
        EnsureShiftCount(cycle);
        RebuildShiftRows();
    }

    private void RebuildShiftRows()
    {
        ShiftTimesPanel.Children.Clear();
        int cycle = _shiftTimes.Count;
        if (cycle == 0) return;

        DateTime start = (ShiftStartPicker.SelectedDate ?? DateTime.Today).Date;
        int diff = (DateTime.Today - start).Days;
        int todayIndex = (int)((((long)diff % cycle) + cycle) % cycle);

        for (int i = 0; i < cycle; i++)
        {
            int idx = i;
            var row = new Grid { Margin = new Thickness(0, 0, 0, 4) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            bool isToday = idx == todayIndex;
            var label = new TextBlock
            {
                Text = isToday ? $"第{idx + 1}天 | 今天" : $"第{idx + 1}天",
                VerticalAlignment = VerticalAlignment.Center,
                FontSize = 11.5,
                Foreground = isToday
                    ? new SolidColorBrush(Color.FromRgb(0x25, 0x63, 0xEB))
                    : new SolidColorBrush(Color.FromRgb(0x64, 0x74, 0x8B))
            };
            Grid.SetColumn(label, 0);

            var controls = new StackPanel { Orientation = Orientation.Horizontal };
            var hourCombo = new ComboBox
            {
                Style = (Style)FindResource("ModernCombo"),
                Width = 68,
                Height = 26
            };
            for (int h = 0; h <= 23; h++) hourCombo.Items.Add($"{h:00} 时");
            hourCombo.SelectedIndex = MathCompat.Clamp(_shiftTimes[idx].Hour, 0, 23);
            hourCombo.SelectionChanged += (_, _) =>
            {
                if (idx < _shiftTimes.Count && hourCombo.SelectedIndex >= 0)
                    _shiftTimes[idx].Hour = hourCombo.SelectedIndex;
            };

            var colon = new TextBlock
            {
                Text = ":",
                VerticalAlignment = VerticalAlignment.Center,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(6, 0, 6, 0),
                Foreground = new SolidColorBrush(Color.FromRgb(0x64, 0x74, 0x8B))
            };

            var minuteCombo = new ComboBox
            {
                Style = (Style)FindResource("ModernCombo"),
                Width = 68,
                Height = 26
            };
            for (int m = 0; m <= 59; m++) minuteCombo.Items.Add($"{m:00} 分");
            minuteCombo.SelectedIndex = MathCompat.Clamp(_shiftTimes[idx].Minute, 0, 59);
            minuteCombo.SelectionChanged += (_, _) =>
            {
                if (idx < _shiftTimes.Count && minuteCombo.SelectedIndex >= 0)
                    _shiftTimes[idx].Minute = minuteCombo.SelectedIndex;
            };

            controls.Children.Add(hourCombo);
            controls.Children.Add(colon);
            controls.Children.Add(minuteCombo);
            Grid.SetColumn(controls, 1);

            row.Children.Add(label);
            row.Children.Add(controls);
            ShiftTimesPanel.Children.Add(row);
        }
    }

    private void OnSave()
    {
        int mask = 0;
        if (MonCheck.IsChecked == true) mask |= 1;
        if (TueCheck.IsChecked == true) mask |= 2;
        if (WedCheck.IsChecked == true) mask |= 4;
        if (ThuCheck.IsChecked == true) mask |= 8;
        if (FriCheck.IsChecked == true) mask |= 16;
        if (SatCheck.IsChecked == true) mask |= 32;
        if (SunCheck.IsChecked == true) mask |= 64;

        RepeatMode repeat = (RepeatMode)MathCompat.Clamp(RepeatCombo.SelectedIndex, 0, 4);
        if (repeat == RepeatMode.Custom && mask == 0)
        {
            MessageBox.Show("请至少选择一天重复。", "桌面时钟",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        int hour = MathCompat.Clamp(HourCombo.SelectedIndex, 0, 23);
        int minute = MathCompat.Clamp(MinuteCombo.SelectedIndex, 0, 59);
        int cycleDays = 4;
        string startDate = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var shiftTimes = new List<ShiftDayTime>();

        if (repeat == RepeatMode.Shift)
        {
            cycleDays = ShiftCycleCombo.SelectedIndex >= 0 ? ShiftCycleCombo.SelectedIndex + 1 : 4;
            EnsureShiftCount(cycleDays);
            startDate = (ShiftStartPicker.SelectedDate ?? DateTime.Today).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            shiftTimes = _shiftTimes.Select(t => new ShiftDayTime { Hour = t.Hour, Minute = t.Minute }).ToList();
            if (shiftTimes.Count > 0)
            {
                hour = shiftTimes[0].Hour;
                minute = shiftTimes[0].Minute;
            }
        }

        var item = new AlarmItem
        {
            Id = _id,
            Enabled = _enabled,
            Hour = hour,
            Minute = minute,
            Repeat = repeat,
            WeekDaysMask = repeat == RepeatMode.Custom ? mask : 0x1F,
            DeleteAfterRing = DeleteAfterRingCheck.IsChecked == true,
            OnceDate = repeat == RepeatMode.Once
                ? AlarmSchedule.ComputeOnceDate(hour, minute, DateTime.Now)
                : "",
            ShiftCycleDays = cycleDays,
            ShiftStartDate = startDate,
            ShiftTimes = shiftTimes,
            Remark = (RemarkBox.Text ?? string.Empty).Trim()
        };
        item.Normalize();
        Result = item;
        DialogResult = true;
    }
}
