using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace DesktopClock;

public partial class MainClockWindow : Window
{
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TRANSPARENT = 0x00000020;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_LAYERED = 0x00080000;
    private const int WS_EX_NOACTIVATE = 0x08000000;

    private const int WM_SETTINGCHANGE = 0x001A;
    private const int WM_DISPLAYCHANGE = 0x007E;
    private const int WM_NCHITTEST = 0x0084;
    private const int WM_MOUSEACTIVATE = 0x0021;
    private const int WM_WINDOWPOSCHANGING = 0x0046;
    private const int WM_SYSCOMMAND = 0x0112;
    private const int SC_MINIMIZE = 0xF020;
    private const int HTTRANSPARENT = -1;
    private const int MA_NOACTIVATE = 3;
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;

    private AppSettings _settings;
    private readonly DispatcherTimer _clockTimer;
    private readonly DispatcherTimer _refreshTimer;
    private readonly DispatcherTimer _debounceTimer;
    private readonly DispatcherTimer _zOrderTimer;

    private string _lastTimeText = string.Empty;
    private string _lastDateText = string.Empty;
    private bool _hiddenByTray;
    private bool _wasExposed;

    public MainClockWindow(AppSettings settings)
    {
        _settings = settings;
        InitializeComponent();
        AppIcon.Apply(this);

        // 采样完成前的初始安全配色：浅色字 + 半透明黑底，保证首次露出桌面时也能看清
        ApplyDecision(new ContrastEngine.Decision(true, 0.35, true, 0.02, 4.6));

        _clockTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        _clockTimer.Tick += (_, _) => UpdateTime();

        _refreshTimer = new DispatcherTimer();
        _refreshTimer.Tick += (_, _) => RefreshContrast();

        _debounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
        _debounceTimer.Tick += (_, _) =>
        {
            _debounceTimer.Stop();
            UpdatePosition();
            RefreshContrast();
        };

        // 层级守护：Win+D / 显示桌面等操作会临时抬高桌面窗口，这里及时把时钟放回桌面正上方
        _zOrderTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _zOrderTimer.Tick += (_, _) => EnsureAboveDesktop();

        SourceInitialized += OnSourceInitialized;
        Loaded += OnLoaded;
        SizeChanged += (_, _) => RepositionAndRefresh();
    }

    public bool IsHiddenByTray => _hiddenByTray;

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        int ex = GetWindowLong(hwnd, GWL_EXSTYLE);
        SetWindowLong(hwnd, GWL_EXSTYLE, ex | WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW);

        var source = HwndSource.FromHwnd(hwnd);
        source?.AddHook(WndProc);
        SendAboveDesktop();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        switch (msg)
        {
            case WM_NCHITTEST:
                handled = true;
                return new IntPtr(HTTRANSPARENT);
            case WM_MOUSEACTIVATE:
                handled = true;
                return new IntPtr(MA_NOACTIVATE);
            case WM_WINDOWPOSCHANGING:
            {
                // 始终紧贴在桌面窗口之上、所有普通窗口之下
                if (lParam != IntPtr.Zero)
                {
                    IntPtr target = GetInsertAfterTarget(hwnd);
                    if (target != hwnd)
                    {
                        var wp = Marshal.PtrToStructure<WINDOWPOS>(lParam);
                        wp.hwndInsertAfter = target;
                        wp.flags &= ~SWP_NOZORDER;
                        Marshal.StructureToPtr(wp, lParam, false);
                    }
                }
                break;
            }
            case WM_SYSCOMMAND:
            {
                // 拦截最小化，保证 Win+D / “显示桌面” 时时钟仍留在桌面
                if ((wParam.ToInt64() & 0xFFF0) == SC_MINIMIZE)
                {
                    handled = true;
                    return IntPtr.Zero;
                }
                break;
            }
            case WM_SETTINGCHANGE:
            {
                string? area = lParam != IntPtr.Zero ? Marshal.PtrToStringAuto(lParam) : null;
                if (wParam.ToInt64() == 20 /* SPI_SETDESKWALLPAPER */ ||
                    string.Equals(area, "Wallpaper", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(area, "Desktop", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(area, "WorkArea", StringComparison.OrdinalIgnoreCase))
                {
                    ScheduleRefresh();
                }
                break;
            }
            case WM_DISPLAYCHANGE:
                ScheduleRefresh();
                break;
        }
        return IntPtr.Zero;
    }

    private void ScheduleRefresh()
    {
        _debounceTimer.Stop();
        _debounceTimer.Start();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        ApplySettings();
        _clockTimer.Start();
        _refreshTimer.Start();
        _zOrderTimer.Start();
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            UpdatePosition();
            SendAboveDesktop();
            RefreshContrast();
        }));
    }

    /// <summary>
    /// 将时钟放到桌面窗口的正上方（所有普通窗口之下），实现“只在桌面可见”。
    /// </summary>
    private void SendAboveDesktop()
    {
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;
        IntPtr target = GetInsertAfterTarget(hwnd);
        if (target == hwnd) return;
        SetWindowPos(hwnd, target, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }

    /// <summary>
    /// 若时钟不在桌面窗口正上方（例如 Win+D 后桌面被抬高），重新插回桌面之上。
    /// </summary>
    private void EnsureAboveDesktop()
    {
        if (!IsLoaded || _hiddenByTray || !IsVisible) return;
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;
        IntPtr anchor = FindDesktopAnchor();
        if (anchor == IntPtr.Zero) return;
        if (GetWindow(anchor, GW_HWNDPREV) != hwnd)
        {
            SendAboveDesktop();
        }

        // 桌面刚从被遮挡变为可见（如 Win+D、关闭全屏程序、最小化窗口）时立即重算对比度
        if (GetWindowRect(hwnd, out RECT rect))
        {
            int cx = (rect.Left + rect.Right) / 2;
            int cy = (rect.Top + rect.Bottom) / 2;
            bool exposed = IsExposedOnDesktop(cx, cy);
            if (exposed && !_wasExposed)
            {
                RefreshContrast();
            }
            _wasExposed = exposed;
        }
    }

    /// <summary>
    /// 计算应插入在哪个窗口之后：桌面窗口在 z-order 中紧邻上方的那个窗口。
    /// 这样时钟会恰好位于桌面之上、所有普通窗口之下。
    /// 返回值等于 selfHwnd 表示当前已在桌面正上方，无需调整。
    /// </summary>
    private static IntPtr GetInsertAfterTarget(IntPtr selfHwnd)
    {
        IntPtr anchor = FindDesktopAnchor();
        if (anchor == IntPtr.Zero) return selfHwnd;
        IntPtr above = GetWindow(anchor, GW_HWNDPREV);
        return above;
    }

    /// <summary>
    /// 找到承载桌面图标（SHELLDLL_DefView）的桌面窗口（Progman 或 WorkerW）。
    /// </summary>
    private static IntPtr FindDesktopAnchor()
    {
        IntPtr progman = FindWindow("Progman", null);
        IntPtr candidate = IntPtr.Zero;
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h)) return true;
            var sb = new System.Text.StringBuilder(32);
            if (GetClassName(h, sb, sb.Capacity) == 0) return true;
            string cls = sb.ToString();
            if (!cls.Equals("Progman", StringComparison.OrdinalIgnoreCase) &&
                !cls.Equals("WorkerW", StringComparison.OrdinalIgnoreCase))
                return true;
            if (FindWindowEx(h, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero)
            {
                candidate = h;
                return false;
            }
            return true;
        }, IntPtr.Zero);

        return candidate != IntPtr.Zero ? candidate : progman;
    }

    /// <summary>
    /// 判断时钟当前是否处于桌面可见状态（没有被其他窗口遮挡）。
    /// 若被普通窗口或全屏程序遮挡，则跳过对比度采样，保持原配色。
    /// </summary>
    private bool IsExposedOnDesktop(int screenX, int screenY)
    {
        IntPtr under = WindowFromPoint(new POINT { X = screenX, Y = screenY });
        if (under == IntPtr.Zero) return false;

        IntPtr root = GetAncestor(under, GA_ROOT);
        if (root == IntPtr.Zero) root = under;

        var sb = new System.Text.StringBuilder(64);
        if (GetClassName(root, sb, sb.Capacity) == 0) return false;

        string cls = sb.ToString();
        return cls.Equals("Progman", StringComparison.OrdinalIgnoreCase)
            || cls.Equals("WorkerW", StringComparison.OrdinalIgnoreCase)
            || cls.Equals("SysListView32", StringComparison.OrdinalIgnoreCase)
            || cls.Equals("SHELLDLL_DefView", StringComparison.OrdinalIgnoreCase);
    }

    public void UpdateSettings(AppSettings settings)
    {
        _settings = settings;
        ApplySettings();
    }

    private void ApplySettings()
    {
        FontFamily family;
        try
        {
            family = new FontFamily(_settings.FontFamily);
        }
        catch
        {
            family = new FontFamily("Segoe UI");
        }

        bool isLed = _settings.DisplayStyle == DisplayStyle.Led;

        TimeText.FontFamily = family;
        TimeText.FontSize = _settings.TimeFontSize;
        TimeText.Visibility = isLed ? Visibility.Collapsed : Visibility.Visible;

        LedTime.DigitHeight = _settings.TimeFontSize * 0.92;
        LedTime.Visibility = isLed ? Visibility.Visible : Visibility.Collapsed;

        DateText.FontFamily = family;
        DateText.FontSize = Math.Max(16, _settings.TimeFontSize * 0.26);
        DateText.FontWeight = FontWeights.SemiBold;
        DateText.Visibility = _settings.ShowDate ? Visibility.Visible : Visibility.Collapsed;
        Opacity = _settings.WindowOpacity;

        _refreshTimer.Interval = TimeSpan.FromSeconds(_settings.RefreshIntervalSeconds);

        _lastTimeText = string.Empty;
        _lastDateText = string.Empty;
        UpdateTime();
        UpdatePosition();
        RefreshContrast();
    }

    private void UpdateTime()
    {
        DateTime now = DateTime.Now;

        string timeFormat;
        if (_settings.Use24Hour)
            timeFormat = _settings.ShowSeconds ? "HH:mm:ss" : "HH:mm";
        else
            timeFormat = _settings.ShowSeconds ? "h:mm:ss tt" : "h:mm tt";

        string timeText = now.ToString(timeFormat, CultureInfo.InvariantCulture);
        if (timeText != _lastTimeText)
        {
            TimeText.Text = timeText;
            LedTime.Text = timeText;
            _lastTimeText = timeText;
        }

        if (_settings.ShowDate)
        {
            string dateText = now.ToString("yyyy-MM-dd dddd", new CultureInfo("zh-CN"));
            if (dateText != _lastDateText)
            {
                DateText.Text = dateText;
                _lastDateText = dateText;
            }
        }
    }

    private void RepositionAndRefresh()
    {
        if (!IsLoaded) return;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            UpdatePosition();
            RefreshContrast();
        }));
    }

    private void UpdatePosition()
    {
        if (!IsLoaded) return;
        UpdateLayout();

        Rect workArea = SystemParameters.WorkArea; // 主屏工作区（DIP）

        double left = workArea.Left + workArea.Width - _settings.RightMargin - ActualWidth;
        double top = _settings.VerticalAlign switch
        {
            VerticalAlign.Top => workArea.Top + _settings.VerticalOffset,
            VerticalAlign.Bottom => workArea.Top + workArea.Height - ActualHeight - _settings.VerticalOffset,
            _ => workArea.Top + (workArea.Height - ActualHeight) / 2 + _settings.VerticalOffset
        };

        Left = Math.Round(left);
        Top = Math.Round(top);
    }

    public void RefreshContrast()
    {
        if (!IsLoaded || _hiddenByTray) return;

        try
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero || !GetWindowRect(hwnd, out RECT rect)) return;

            int width = rect.Right - rect.Left;
            int height = rect.Bottom - rect.Top;
            if (width <= 0 || height <= 0) return;

            // 被其他窗口/全屏程序挡住时不必采样
            int centerX = (rect.Left + rect.Right) / 2;
            int centerY = (rect.Top + rect.Bottom) / 2;
            if (!IsExposedOnDesktop(centerX, centerY)) return;

            // 直接采样窗口外围一圈壁纸像素，不隐藏窗口，因此不会闪烁
            DpiScale dpi = VisualTreeHelper.GetDpi(this);
            int ring = (int)Math.Round(36 * dpi.DpiScaleX);

            ContrastEngine.RegionStats stats = ContrastEngine.SampleSurroundingStats(
                rect.Left, rect.Top, width, height, ring);
            ContrastEngine.Decision decision =
                ContrastEngine.Decide(stats, _settings.TextColor, _settings.Backdrop,
                    ContrastEngine.LightTextColor, ContrastEngine.DarkTextColor);
            ApplyDecision(decision);
        }
        catch
        {
            // 忽略采样异常，保持上一次配色
        }
    }

    private void ApplyDecision(ContrastEngine.Decision decision)
    {
        Color textColor = decision.LightText
            ? ContrastEngine.LightTextColor
            : ContrastEngine.DarkTextColor;
        var textBrush = new SolidColorBrush(textColor);
        textBrush.Freeze();

        TimeText.Foreground = textBrush;
        LedTime.Foreground = textBrush;
        DateText.Foreground = textBrush;

        Color shadowColor = decision.LightText
            ? Color.FromRgb(0, 0, 0)
            : Color.FromRgb(255, 255, 255);
        double shadowOpacity = decision.BackdropAlpha > 0 ? 0.35 : 0.6;

        var timeShadow = new DropShadowEffect
        {
            Color = shadowColor,
            BlurRadius = 10,
            ShadowDepth = 0,
            Opacity = shadowOpacity
        };
        TimeText.Effect = timeShadow;
        LedTime.Effect = timeShadow;

        // 日期字号较小，用更实的描边阴影保证在花哨壁纸上也清晰
        var dateShadow = new DropShadowEffect
        {
            Color = shadowColor,
            BlurRadius = 5,
            ShadowDepth = 0,
            Opacity = Math.Min(0.92, shadowOpacity + 0.3)
        };
        DateText.Effect = dateShadow;

        byte alpha = (byte)Math.Round(MathCompat.Clamp(decision.BackdropAlpha, 0, 1) * 255);
        if (alpha == 0)
        {
            Backdrop.Background = Brushes.Transparent;
        }
        else
        {
            byte channel = decision.BackdropIsBlack ? (byte)0 : (byte)255;
            var backdropBrush = new SolidColorBrush(Color.FromArgb(alpha, channel, channel, channel));
            backdropBrush.Freeze();
            Backdrop.Background = backdropBrush;
        }
    }

    public void ToggleVisibility()
    {
        if (IsVisible && !_hiddenByTray)
        {
            _hiddenByTray = true;
            Hide();
        }
        else
        {
            _hiddenByTray = false;
            Show();
            UpdatePosition();
            SendAboveDesktop();
            RefreshContrast();
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WINDOWPOS
    {
        public IntPtr hwnd;
        public IntPtr hwndInsertAfter;
        public int x;
        public int y;
        public int cx;
        public int cy;
        public uint flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    private const uint GA_ROOT = 2;
    private const uint GW_HWNDPREV = 3;

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter,
        int X, int Y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(POINT point);

    [DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr hwnd, uint gaFlags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, System.Text.StringBuilder lpClassName, int nMaxCount);

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string? lpClassName, string? lpWindowName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr hwndParent, IntPtr hwndChildAfter,
        string? lpszClass, string? lpszWindow);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
}
