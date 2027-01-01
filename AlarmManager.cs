using System.IO;
using System.Media;
using System.Reflection;
using System.Windows.Threading;

namespace DesktopClock;

/// <summary>
/// 管理倒计时与定时闹钟，到点时弹出置顶提醒窗口并循环播放内置提示音。
/// </summary>
public class AlarmManager : IDisposable
{
    private readonly Action<string, string> _notify;
    private AppSettings _settings;

    private readonly DispatcherTimer _tickTimer;
    private readonly DispatcherTimer _autoStopTimer;

    // 倒计时状态（仅程序运行期间有效）
    private TimeSpan _countdownRemaining = TimeSpan.Zero;
    private DateTime _countdownEnd;
    private bool _countdownRunning;
    private bool _countdownPaused;

    // 定时闹钟：按分钟变化触发，避免同一分钟重复响铃
    private string _lastMinuteKey = string.Empty;
    private readonly List<string> _pendingDeleteIds = new List<string>();

    public AppSettings CurrentSettings => _settings;

    // 响铃资源
    private readonly byte[] _wavBytes;
    private SoundPlayer? _alarmPlayer;
    private Stream? _alarmStream;
    private SoundPlayer? _previewPlayer;
    private Stream? _previewStream;
    private AlarmRingWindow? _ringWindow;

    public event Action? AlarmStateChanged;

    public bool IsRinging => _ringWindow != null;

    public AlarmManager(AppSettings settings, Action<string, string> notify)
    {
        _settings = settings;
        _notify = notify;

        using (Stream? s = Assembly.GetExecutingAssembly().GetManifestResourceStream("DesktopClock.alarm.wav"))
        {
            if (s != null)
            {
                using var ms = new MemoryStream();
                s.CopyTo(ms);
                _wavBytes = ms.ToArray();
            }
            else
            {
                _wavBytes = Array.Empty<byte>();
            }
        }

        // 启动时清理已过期的一次性闹钟（关机/未运行期间错过的）
        if (AlarmSchedule.CleanupExpiredOneShot(_settings.Alarms, DateTime.Now))
        {
            _settings.Save();
            AlarmStateChanged?.Invoke();
        }

        _lastMinuteKey = DateTime.Now.ToString("HH:mm");

        _tickTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        _tickTimer.Tick += (_, _) => OnTick();
        _tickTimer.Start();

        _autoStopTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(2) };
        _autoStopTimer.Tick += (_, _) =>
        {
            _autoStopTimer.Stop();
            StopAlarm();
        };
    }

    public void UpdateSettings(AppSettings settings)
    {
        _settings = settings;
        // 保存设置时重置分钟基准，避免刚保存就立即触发
        _lastMinuteKey = DateTime.Now.ToString("HH:mm");
    }

    private void OnTick()
    {
        DateTime now = DateTime.Now;

        // 倒计时
        if (_countdownRunning && !_countdownPaused)
        {
            TimeSpan remaining = _countdownEnd - now;
            if (remaining <= TimeSpan.Zero)
            {
                _countdownRemaining = TimeSpan.Zero;
                _countdownRunning = false;
                _countdownPaused = false;
                TriggerAlarm("倒计时结束", FormatChineseTime(now), _settings.CountdownRemark);
            }
            else
            {
                _countdownRemaining = remaining;
            }
        }

        // 定时闹钟（支持多个闹钟同时到点）
        string key = now.ToString("HH:mm");
        if (key != _lastMinuteKey)
        {
            _lastMinuteKey = key;
            var due = new List<AlarmItem>();
            foreach (AlarmItem alarm in _settings.Alarms)
            {
                if (!AlarmSchedule.OccursAt(alarm, now)) continue;
                due.Add(alarm);
            }

            if (due.Count > 0)
            {
                var remarks = new List<string>();
                foreach (AlarmItem alarm in due)
                {
                    if (!string.IsNullOrWhiteSpace(alarm.Remark)) remarks.Add(alarm.Remark);
                }
                string combinedRemark = string.Join("；", remarks);
                TriggerAlarm("时间到", FormatChineseTime(now), combinedRemark);

                bool changed = false;
                foreach (AlarmItem alarm in due)
                {
                    if (alarm.DeleteAfterRing)
                    {
                        if (!_pendingDeleteIds.Contains(alarm.Id))
                            _pendingDeleteIds.Add(alarm.Id);
                    }
                    else if (alarm.Repeat == RepeatMode.Once)
                    {
                        alarm.Enabled = false;
                        changed = true;
                    }
                }
                if (changed)
                {
                    _settings.Save();
                    AlarmStateChanged?.Invoke();
                }
            }
        }
    }

    public (bool Running, bool Paused, TimeSpan Remaining) GetCountdownState()
    {
        if (_countdownPaused)
            return (false, true, _countdownRemaining);
        if (_countdownRunning)
        {
            TimeSpan rem = _countdownEnd - DateTime.Now;
            if (rem < TimeSpan.Zero) rem = TimeSpan.Zero;
            return (true, false, rem);
        }
        return (false, false, TimeSpan.Zero);
    }

    public void StartCountdown(TimeSpan duration)
    {
        if (duration <= TimeSpan.Zero) return;
        _countdownEnd = DateTime.Now + duration;
        _countdownRemaining = duration;
        _countdownRunning = true;
        _countdownPaused = false;
    }

    public void PauseCountdown()
    {
        if (!_countdownRunning || _countdownPaused) return;
        TimeSpan rem = _countdownEnd - DateTime.Now;
        _countdownRemaining = rem > TimeSpan.Zero ? rem : TimeSpan.Zero;
        _countdownPaused = true;
    }

    public void ResumeCountdown()
    {
        if (!_countdownPaused) return;
        _countdownEnd = DateTime.Now + _countdownRemaining;
        _countdownPaused = false;
    }

    public void ResetCountdown()
    {
        _countdownRunning = false;
        _countdownPaused = false;
        _countdownRemaining = TimeSpan.Zero;
    }

    public void PlayPreview()
    {
        if (_wavBytes.Length == 0) return;
        try
        {
            _previewPlayer?.Stop();
            _previewStream?.Dispose();
            _previewStream = new MemoryStream(_wavBytes);
            _previewPlayer = new SoundPlayer(_previewStream);
            _previewPlayer.Play();
        }
        catch
        {
            // 忽略音频播放异常
        }
    }

    private static string FormatChineseTime(DateTime t) => $"{t.Hour}时{t.Minute:00}分";

    private void TriggerAlarm(string title, string timeText, string remark)
    {
        if (_ringWindow != null)
        {
            _ringWindow.Activate();
            return;
        }

        try
        {
            _previewPlayer?.Stop();
            if (_wavBytes.Length > 0)
            {
                _alarmPlayer?.Stop();
                _alarmStream?.Dispose();
                _alarmStream = new MemoryStream(_wavBytes);
                _alarmPlayer = new SoundPlayer(_alarmStream);
                _alarmPlayer.PlayLooping();
            }
        }
        catch
        {
            // 音频设备不可用时仍显示弹窗提醒
        }

        _ringWindow = new AlarmRingWindow(title, timeText, remark, StopAlarm);
        _ringWindow.Closed += (_, _) =>
        {
            if (_ringWindow != null)
            {
                // 用户点了窗口关闭按钮
                _ringWindow = null;
                StopSound();
                _autoStopTimer.Stop();
                ProcessPendingDeletions();
            }
        };
        _ringWindow.Show();
        _ringWindow.Activate();

        string balloonMessage = string.IsNullOrWhiteSpace(remark) ? timeText : timeText + "  " + remark;
        _notify(title, balloonMessage);
        _autoStopTimer.Stop();
        _autoStopTimer.Start();
    }

    public void StopAlarm()
    {
        StopSound();
        _autoStopTimer.Stop();
        if (_ringWindow != null)
        {
            AlarmRingWindow w = _ringWindow;
            _ringWindow = null;
            w.Close();
        }
        ProcessPendingDeletions();
    }

    private void ProcessPendingDeletions()
    {
        if (_pendingDeleteIds.Count == 0) return;
        bool changed = false;
        foreach (string id in _pendingDeleteIds)
        {
            if (_settings.Alarms.RemoveAll(a => a.Id == id) > 0) changed = true;
        }
        _pendingDeleteIds.Clear();
        if (changed)
        {
            _settings.Save();
            AlarmStateChanged?.Invoke();
        }
    }

    private void StopSound()
    {
        try
        {
            _alarmPlayer?.Stop();
            _alarmStream?.Dispose();
            _alarmPlayer = null;
            _alarmStream = null;
        }
        catch
        {
            // 忽略
        }
    }

    public void Dispose()
    {
        _tickTimer.Stop();
        _autoStopTimer.Stop();
        try { _previewPlayer?.Stop(); } catch { }
        _previewStream?.Dispose();
        StopSound();
        if (_ringWindow != null)
        {
            AlarmRingWindow w = _ringWindow;
            _ringWindow = null;
            w.Close();
        }
    }
}
