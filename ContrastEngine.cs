using System.Runtime.InteropServices;

namespace DesktopClock;

/// <summary>
/// 截取时钟所在区域的真实屏幕背景像素，统计亮度分布，并给出文字颜色与底板方案。
/// 判断时同时参考平均亮度和最不利像素（亮暗两端），保证复杂/花哨壁纸下也能看清。
/// </summary>
public static class ContrastEngine
{
    public readonly struct RegionStats
    {
        public double Mean { get; }
        public double P10 { get; }
        public double P95 { get; }

        public RegionStats(double mean, double p10, double p95)
        {
            Mean = mean;
            P10 = p10;
            P95 = p95;
        }
    }

    public readonly struct Decision
    {
        public bool LightText { get; }
        public double BackdropAlpha { get; }   // 0 表示不加底板
        public bool BackdropIsBlack { get; }   // 浅色字配黑底，深色字配白底
        public double BackgroundLuminance { get; }
        public double ContrastRatio { get; }

        public Decision(bool lightText, double backdropAlpha, bool backdropIsBlack,
            double backgroundLuminance, double contrastRatio)
        {
            LightText = lightText;
            BackdropAlpha = backdropAlpha;
            BackdropIsBlack = backdropIsBlack;
            BackgroundLuminance = backgroundLuminance;
            ContrastRatio = contrastRatio;
        }
    }

    public static readonly System.Windows.Media.Color LightTextColor =
        System.Windows.Media.Color.FromRgb(0xF7, 0xF9, 0xFC);
    public static readonly System.Windows.Media.Color DarkTextColor =
        System.Windows.Media.Color.FromRgb(0x10, 0x14, 0x1A);

    private const double TargetContrast = 5.0;

    public static Decision Decide(RegionStats stats, TextColorMode colorMode, BackdropMode backdropMode,
        System.Windows.Media.Color lightColor, System.Windows.Media.Color darkColor)
    {
        if (colorMode == TextColorMode.Light)
            return Evaluate(true, stats, backdropMode, lightColor, darkColor);
        if (colorMode == TextColorMode.Dark)
            return Evaluate(false, stats, backdropMode, lightColor, darkColor);

        Decision light = Evaluate(true, stats, backdropMode, lightColor, darkColor);
        Decision dark = Evaluate(false, stats, backdropMode, lightColor, darkColor);

        // 优先选择底板更轻的方案；底板相同则选对比度更高的
        if (Math.Abs(light.BackdropAlpha - dark.BackdropAlpha) > 1e-6)
            return light.BackdropAlpha < dark.BackdropAlpha ? light : dark;
        return light.ContrastRatio >= dark.ContrastRatio ? light : dark;
    }

    private static Decision Evaluate(bool lightText, RegionStats stats, BackdropMode backdropMode,
        System.Windows.Media.Color lightColor, System.Windows.Media.Color darkColor)
    {
        double textLum = lightText ? RelativeLuminance(lightColor) : RelativeLuminance(darkColor);

        // 浅色字最怕亮背景（取 P95），深色字最怕暗背景（取 P10）
        double worstBg = lightText ? stats.P95 : stats.P10;
        bool blackBackdrop = lightText;

        double alpha = 0;
        double finalWorst = worstBg;

        if (backdropMode == BackdropMode.Always)
        {
            alpha = 0.58;
            finalWorst = CompositeLuminance(worstBg, blackBackdrop, alpha);
        }
        else if (backdropMode == BackdropMode.Auto)
        {
            if (ContrastRatio(worstBg, textLum) < TargetContrast)
            {
                for (double a = 0.10; a <= 0.90 + 1e-6; a += 0.05)
                {
                    double lum = CompositeLuminance(worstBg, blackBackdrop, a);
                    alpha = a;
                    finalWorst = lum;
                    if (ContrastRatio(lum, textLum) >= TargetContrast)
                        break;
                }
            }
        }

        double ratio = ContrastRatio(finalWorst, textLum);
        return new Decision(lightText, alpha, blackBackdrop, stats.Mean, ratio);
    }

    /// <summary>
    /// 截取时钟窗口外围一圈（物理像素，不含窗口自身区域）的屏幕内容，
    /// 统计相对亮度的平均值与 P10/P90 分位数。
    /// 无需隐藏窗口，因此不会产生闪烁。
    /// </summary>
    public static RegionStats SampleSurroundingStats(int left, int top, int width, int height, int ringThickness)
    {
        RegionStats fallback = new(0.02, 0.01, 0.04);
        if (width <= 0 || height <= 0) return fallback;

        int outerLeft = left - ringThickness;
        int outerTop = top - ringThickness;
        int outerRight = left + width + ringThickness;
        int outerBottom = top + height + ringThickness;

        int vsLeft = GetSystemMetrics(SM_XVIRTUALSCREEN);
        int vsTop = GetSystemMetrics(SM_YVIRTUALSCREEN);
        int vsWidth = GetSystemMetrics(SM_CXVIRTUALSCREEN);
        int vsHeight = GetSystemMetrics(SM_CYVIRTUALSCREEN);
        if (vsWidth > 0 && vsHeight > 0)
        {
            outerLeft = Math.Max(outerLeft, vsLeft);
            outerTop = Math.Max(outerTop, vsTop);
            outerRight = Math.Min(outerRight, vsLeft + vsWidth);
            outerBottom = Math.Min(outerBottom, vsTop + vsHeight);
        }

        int w = outerRight - outerLeft;
        int h = outerBottom - outerTop;
        if (w <= 2 || h <= 2) return fallback;

        IntPtr screenDc = IntPtr.Zero;
        IntPtr memDc = IntPtr.Zero;
        IntPtr hBitmap = IntPtr.Zero;
        IntPtr oldBitmap = IntPtr.Zero;
        try
        {
            screenDc = GetDC(IntPtr.Zero);
            if (screenDc == IntPtr.Zero) return fallback;
            memDc = CreateCompatibleDC(screenDc);
            if (memDc == IntPtr.Zero) return fallback;
            hBitmap = CreateCompatibleBitmap(screenDc, w, h);
            if (hBitmap == IntPtr.Zero) return fallback;
            oldBitmap = SelectObject(memDc, hBitmap);

            if (!BitBlt(memDc, 0, 0, w, h, screenDc, outerLeft, outerTop, SRCCOPY))
                return fallback;

            // GetDIBits 要求位图未被选入设备上下文
            SelectObject(memDc, oldBitmap);
            oldBitmap = IntPtr.Zero;

            int stride = ((w * 3 + 3) / 4) * 4;
            byte[] pixels = new byte[stride * h];
            var bmi = new BITMAPINFOHEADER
            {
                biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                biWidth = w,
                biHeight = -h, // 负数表示自上而下的行序
                biPlanes = 1,
                biBitCount = 24,
                biCompression = 0 // BI_RGB
            };
            if (GetDIBits(memDc, hBitmap, 0, (uint)h, pixels, ref bmi, DIB_RGB_COLORS) == 0)
                return fallback;

            const int bins = 200;
            long[] hist = new long[bins];
            double sum = 0;
            long count = 0;

            int innerLeft = left - outerLeft;
            int innerTop = top - outerTop;
            int innerRight = innerLeft + width;
            int innerBottom = innerTop + height;

            // 每 3 像素取样一次，跳过时钟窗口自身区域
            for (int y = 0; y < h; y += 3)
            {
                int rowOffset = y * stride;
                bool insideRow = y >= innerTop && y < innerBottom;
                for (int x = 0; x < w; x += 3)
                {
                    if (insideRow && x >= innerLeft && x < innerRight) continue;
                    int off = rowOffset + x * 3;
                    byte b = pixels[off];
                    byte g = pixels[off + 1];
                    byte r = pixels[off + 2];
                    double lum = 0.2126 * SrgbToLinear(r / 255.0)
                               + 0.7152 * SrgbToLinear(g / 255.0)
                               + 0.0722 * SrgbToLinear(b / 255.0);
                    sum += lum;
                    count++;
                    int idx = (int)(lum * (bins - 1));
                    if (idx < 0) idx = 0;
                    if (idx >= bins) idx = bins - 1;
                    hist[idx]++;
                }
            }

            if (count == 0) return fallback;

            double mean = sum / count;
            double p10 = Percentile(hist, count, 0.10);
            double p95 = Percentile(hist, count, 0.95);
            return new RegionStats(mean, p10, p95);
        }
        catch
        {
            return fallback;
        }
        finally
        {
            if (oldBitmap != IntPtr.Zero && memDc != IntPtr.Zero)
                SelectObject(memDc, oldBitmap);
            if (hBitmap != IntPtr.Zero) DeleteObject(hBitmap);
            if (memDc != IntPtr.Zero) DeleteDC(memDc);
            if (screenDc != IntPtr.Zero) ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    private const int SM_XVIRTUALSCREEN = 76;
    private const int SM_YVIRTUALSCREEN = 77;
    private const int SM_CXVIRTUALSCREEN = 78;
    private const int SM_CYVIRTUALSCREEN = 79;
    private const uint SRCCOPY = 0x00CC0020;
    private const uint DIB_RGB_COLORS = 0;

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleBitmap(IntPtr hdc, int nWidth, int nHeight);

    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr hdc, IntPtr hObject);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern bool BitBlt(IntPtr hdcDest, int x, int y, int cx, int cy, IntPtr hdcSrc, int xSrc, int ySrc, uint rop);

    [DllImport("gdi32.dll")]
    private static extern int GetDIBits(IntPtr hdc, IntPtr hbm, uint start, uint cLines, byte[] lpvBits, ref BITMAPINFOHEADER lpbmi, uint usage);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    private static double Percentile(long[] hist, long total, double percentile)
    {
        long target = (long)Math.Ceiling(total * percentile);
        long acc = 0;
        for (int i = 0; i < hist.Length; i++)
        {
            acc += hist[i];
            if (acc >= target)
                return i / (double)(hist.Length - 1);
        }
        return 1.0;
    }

    public static double SrgbToLinear(double c) =>
        c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);

    public static double RelativeLuminance(System.Windows.Media.Color c) =>
        0.2126 * SrgbToLinear(c.R / 255.0)
        + 0.7152 * SrgbToLinear(c.G / 255.0)
        + 0.0722 * SrgbToLinear(c.B / 255.0);

    public static double ContrastRatio(double l1, double l2)
    {
        double hi = Math.Max(l1, l2);
        double lo = Math.Min(l1, l2);
        return (hi + 0.05) / (lo + 0.05);
    }

    /// <summary>
    /// 模拟半透明纯黑/纯白底板叠加在背景上的结果（在 sRGB 空间混合后求相对亮度）。
    /// </summary>
    private static double CompositeLuminance(double bgLuminance, bool backdropBlack, double alpha)
    {
        double bgGray = LinearToSrgb(bgLuminance);
        double backGray = backdropBlack ? 0.0 : 1.0;
        double mixed = bgGray * (1 - alpha) + backGray * alpha;
        return SrgbToLinear(mixed);
    }

    private static double LinearToSrgb(double c) =>
        c <= 0.0031308 ? c * 12.92 : 1.055 * Math.Pow(c, 1 / 2.4) - 0.055;
}
