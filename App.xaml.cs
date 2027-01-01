using System.Windows;

namespace DesktopClock;

public partial class App : Application
{
    private Mutex? _mutex;
    private MainClockWindow? _clockWindow;
    private TrayIcon? _tray;
    private SettingsWindow? _settingsWindow;
    private AlarmManager? _alarmManager;
    private AppSettings _settings = null!;

    public App()
    {
        // .NET Framework 4.8 WPF 启用 PerMonitorV2 DPI 支持
        AppContext.SetSwitch("Switch.System.Windows.DoNotScaleForDpiChanges", false);
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _mutex = new Mutex(true, "DesktopClock_SingleInstance_9F3A7C2D", out bool createdNew);
        if (!createdNew)
        {
            MessageBox.Show("桌面时钟已在运行，请在系统托盘（任务栏右下角）中查看。",
                "桌面时钟", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }

        _settings = AppSettings.Load();

        _clockWindow = new MainClockWindow(_settings);
        _clockWindow.Show();

        CreateTray();

        _alarmManager = new AlarmManager(_settings, (title, message) => _tray?.ShowBalloon(title, message));
    }

    private void CreateTray()
    {
        _tray = new TrayIcon
        {
            Tooltip = "桌面时钟" + EditionInfo.Suffix + "（双击打开设置）",
            OnToggleClock = () => _clockWindow?.ToggleVisibility(),
            OnRefresh = () => _clockWindow?.RefreshContrast(),
            OnSettings = OpenSettings,
            IsClockHidden = () => _clockWindow?.IsHiddenByTray == true,
            IsAutoStartEnabled = AutoStart.IsEnabled,
            SetAutoStart = enabled => AutoStart.SetEnabled(enabled),
            OnExit = ExitApp
        };
        _tray.Show();
    }

    private void OpenSettings()
    {
        if (_clockWindow == null) return;

        if (_settingsWindow != null)
        {
            _settingsWindow.Activate();
            return;
        }

        if (_alarmManager == null) return;
        _settingsWindow = new SettingsWindow(_settings, _alarmManager, ApplyNewSettings);
        _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    private void ApplyNewSettings(AppSettings settings)
    {
        _settings = settings;
        _clockWindow?.UpdateSettings(settings);
        _alarmManager?.UpdateSettings(settings);
    }

    private void ExitApp()
    {
        _alarmManager?.Dispose();
        _tray?.Dispose();
        _tray = null;
        _clockWindow?.Close();
        _mutex?.ReleaseMutex();
        Shutdown();
    }
}
