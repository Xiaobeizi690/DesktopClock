using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media.Imaging;

namespace DesktopClock;

public static class AppIcon
{
    private const string ResourceName = "DesktopClock.app.ico";
    private const int AppIconResourceId = 32512;
    private const uint IMAGE_ICON = 1;
    private const uint LR_DEFAULTCOLOR = 0;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr LoadImage(IntPtr hinst, IntPtr name, uint type, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    private static extern IntPtr LoadIcon(IntPtr hinst, IntPtr name);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    /// <summary>为窗口设置程序图标（纯 WPF 解码内嵌 ico）。</summary>
    public static void Apply(Window window)
    {
        try
        {
            using Stream? s = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName);
            if (s == null) return;
            var decoder = new IconBitmapDecoder(s, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            BitmapFrame? best = null;
            foreach (BitmapFrame frame in decoder.Frames)
            {
                if (best == null || frame.PixelWidth > best.PixelWidth)
                    best = frame;
            }
            if (best != null)
                window.Icon = best;
        }
        catch
        {
            // 图标加载失败不影响功能
        }
    }

    /// <summary>加载托盘用的小图标 HICON（来自 exe 原生图标资源），调用方负责 DestroyIcon。</summary>
    public static IntPtr CreateTrayHIcon(int size)
    {
        IntPtr hIcon = LoadImage(GetModuleHandle(null), (IntPtr)AppIconResourceId, IMAGE_ICON, size, size, LR_DEFAULTCOLOR);
        if (hIcon != IntPtr.Zero) return hIcon;
        return LoadIcon(IntPtr.Zero, (IntPtr)AppIconResourceId);
    }
}
