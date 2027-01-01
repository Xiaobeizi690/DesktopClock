using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace DesktopClock;

/// <summary>
/// 基于 Win32 Shell_NotifyIcon 的托盘图标（替代 WinForms NotifyIcon，避免打包整套 WinForms 运行时）。
/// </summary>
public sealed class TrayIcon : IDisposable
{
    private const int WM_NULL = 0x0000;
    private const int WM_APP = 0x8000;
    private const int WM_TRAYICON = WM_APP + 1;
    private const int WM_LBUTTONDBLCLK = 0x0203;
    private const int WM_RBUTTONUP = 0x0205;
    private const int WM_CONTEXTMENU = 0x007B;

    private const uint NIM_ADD = 0;
    private const uint NIM_MODIFY = 1;
    private const uint NIM_DELETE = 2;
    private const uint NIF_MESSAGE = 0x1;
    private const uint NIF_ICON = 0x2;
    private const uint NIF_TIP = 0x4;
    private const uint NIF_INFO = 0x10;
    private const uint NIIF_INFO = 0x1;

    private const uint MF_STRING = 0x0;
    private const uint MF_SEPARATOR = 0x800;
    private const uint MF_CHECKED = 0x8;
    private const uint TPM_RIGHTBUTTON = 0x2;
    private const uint TPM_RETURNCMD = 0x100;

    private const int SM_CXSMICON = 49;
    private const int SM_CYSMICON = 50;
    private const int WS_EX_TOOLWINDOW = 0x80;

    private const int CmdToggle = 1;
    private const int CmdRefresh = 2;
    private const int CmdSettings = 3;
    private const int CmdAutoStart = 4;
    private const int CmdExit = 5;

    private HwndSource? _source;
    private IntPtr _hwnd;
    private IntPtr _hIcon;
    private bool _ownsIcon;
    private bool _iconAdded;
    private bool _disposed;
    private readonly uint _taskbarCreatedMessage;

    public string Tooltip { get; init; } = "桌面时钟（双击打开设置）";
    public Action? OnToggleClock { get; init; }
    public Action? OnRefresh { get; init; }
    public Action? OnSettings { get; init; }
    public Func<bool>? IsClockHidden { get; init; }
    public Func<bool>? IsAutoStartEnabled { get; init; }
    public Action<bool>? SetAutoStart { get; init; }
    public Action? OnExit { get; init; }

    public TrayIcon()
    {
        _taskbarCreatedMessage = RegisterWindowMessage("TaskbarCreated");
        var parameters = new HwndSourceParameters("DesktopClockTray")
        {
            Width = 0,
            Height = 0,
            WindowStyle = 0,
            ExtendedWindowStyle = WS_EX_TOOLWINDOW
        };
        _source = new HwndSource(parameters);
        _hwnd = _source.Handle;
        _source.AddHook(WndProc);
    }

    public void Show()
    {
        int cx = GetSystemMetrics(SM_CXSMICON);
        int cy = GetSystemMetrics(SM_CYSMICON);
        if (cx <= 0) cx = 16;
        if (cy <= 0) cy = 16;

        _hIcon = AppIcon.CreateTrayHIcon(cx);
        _ownsIcon = _hIcon != IntPtr.Zero;
        AddIcon();
    }

    private void AddIcon()
    {
        if (_hwnd == IntPtr.Zero || _hIcon == IntPtr.Zero) return;
        NOTIFYICONDATAW data = CreateData(NIF_MESSAGE | NIF_ICON | NIF_TIP);
        _iconAdded = Shell_NotifyIconW(NIM_ADD, ref data);
    }

    private NOTIFYICONDATAW CreateData(uint flags)
    {
        return new NOTIFYICONDATAW
        {
            cbSize = Marshal.SizeOf<NOTIFYICONDATAW>(),
            hWnd = _hwnd,
            uID = 1,
            uFlags = flags,
            uCallbackMessage = WM_TRAYICON,
            hIcon = _hIcon,
            szTip = Truncate(Tooltip, 127),
            szInfo = string.Empty,
            szInfoTitle = string.Empty,
            uTimeoutOrVersion = 0,
            dwInfoFlags = 0
        };
    }

    public void ShowBalloon(string title, string message)
    {
        if (_disposed || !_iconAdded) return;
        NOTIFYICONDATAW data = CreateData(NIF_INFO);
        data.szInfoTitle = Truncate(title, 63);
        data.szInfo = Truncate(message, 255);
        data.dwInfoFlags = NIIF_INFO;
        data.uTimeoutOrVersion = 5000;
        Shell_NotifyIconW(NIM_MODIFY, ref data);
    }

    private static string Truncate(string text, int maxLength)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        return text.Length <= maxLength ? text : text.Substring(0, maxLength);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (_taskbarCreatedMessage != 0 && msg == (int)_taskbarCreatedMessage)
        {
            // 资源管理器重启后重新添加托盘图标
            _iconAdded = false;
            AddIcon();
            handled = true;
            return IntPtr.Zero;
        }

        if (msg == WM_TRAYICON)
        {
            int ev = (int)(lParam.ToInt64() & 0xFFFF);
            if (ev == WM_LBUTTONDBLCLK)
            {
                OnSettings?.Invoke();
                handled = true;
            }
            else if (ev == WM_RBUTTONUP || ev == WM_CONTEXTMENU)
            {
                ShowContextMenu();
                handled = true;
            }
        }

        return IntPtr.Zero;
    }

    private void ShowContextMenu()
    {
        IntPtr menu = CreatePopupMenu();
        if (menu == IntPtr.Zero) return;
        try
        {
            string toggleText = (IsClockHidden?.Invoke() ?? false) ? "显示时钟" : "隐藏时钟";
            AppendMenuW(menu, MF_STRING, (UIntPtr)CmdToggle, toggleText);
            AppendMenuW(menu, MF_STRING, (UIntPtr)CmdRefresh, "立即刷新对比度");
            AppendMenuW(menu, MF_STRING, (UIntPtr)CmdSettings, "设置...");
            AppendMenuW(menu, MF_SEPARATOR, UIntPtr.Zero, null);

            uint autoStartFlags = MF_STRING | ((IsAutoStartEnabled?.Invoke() ?? false) ? MF_CHECKED : 0);
            AppendMenuW(menu, autoStartFlags, (UIntPtr)CmdAutoStart, "开机自启");
            AppendMenuW(menu, MF_SEPARATOR, UIntPtr.Zero, null);
            AppendMenuW(menu, MF_STRING, (UIntPtr)CmdExit, "退出");

            GetCursorPos(out POINT pt);
            SetForegroundWindow(_hwnd);
            int cmd = TrackPopupMenuEx(menu, TPM_RIGHTBUTTON | TPM_RETURNCMD, pt.X, pt.Y, _hwnd, IntPtr.Zero);
            PostMessage(_hwnd, WM_NULL, IntPtr.Zero, IntPtr.Zero);

            switch (cmd)
            {
                case CmdToggle:
                    OnToggleClock?.Invoke();
                    break;
                case CmdRefresh:
                    OnRefresh?.Invoke();
                    break;
                case CmdSettings:
                    OnSettings?.Invoke();
                    break;
                case CmdAutoStart:
                    bool enable = !(IsAutoStartEnabled?.Invoke() ?? false);
                    SetAutoStart?.Invoke(enable);
                    break;
                case CmdExit:
                    OnExit?.Invoke();
                    break;
            }
        }
        finally
        {
            DestroyMenu(menu);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        if (_iconAdded)
        {
            NOTIFYICONDATAW data = CreateData(0);
            Shell_NotifyIconW(NIM_DELETE, ref data);
            _iconAdded = false;
        }

        if (_source != null)
        {
            _source.RemoveHook(WndProc);
            _source.Dispose();
            _source = null;
        }

        if (_hIcon != IntPtr.Zero)
        {
            if (_ownsIcon) DestroyIcon(_hIcon);
            _hIcon = IntPtr.Zero;
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATAW
    {
        public int cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public uint dwState;
        public uint dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public uint uTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Shell_NotifyIconW(uint dwMessage, ref NOTIFYICONDATAW lpData);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string lpString);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr LoadImage(IntPtr hinst, IntPtr name, uint type, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    [DllImport("user32.dll")]
    private static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll")]
    private static extern bool DestroyMenu(IntPtr hMenu);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool AppendMenuW(IntPtr hMenu, uint uFlags, UIntPtr uIDNewItem, string? lpNewItem);

    [DllImport("user32.dll")]
    private static extern int TrackPopupMenuEx(IntPtr hMenu, uint uFlags, int x, int y, IntPtr hwnd, IntPtr lptpm);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
}
