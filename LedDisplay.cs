using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace DesktopClock;

/// <summary>
/// 七段数码管风格的 LED 时间显示控件，按数字字符绘制点亮的 a-g 段。
/// </summary>
public class LedDisplay : FrameworkElement
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(LedDisplay),
        new FrameworkPropertyMetadata(string.Empty,
            FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty DigitHeightProperty = DependencyProperty.Register(
        nameof(DigitHeight), typeof(double), typeof(LedDisplay),
        new FrameworkPropertyMetadata(80.0,
            FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ForegroundProperty = DependencyProperty.Register(
        nameof(Foreground), typeof(Brush), typeof(LedDisplay),
        new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public double DigitHeight
    {
        get => (double)GetValue(DigitHeightProperty);
        set => SetValue(DigitHeightProperty, value);
    }

    public Brush Foreground
    {
        get => (Brush)GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    // 段索引：0=a 上横，1=b 右上竖，2=c 右下竖，3=d 下横，4=e 左下竖，5=f 左上竖，6=g 中横
    private static readonly int[][] DigitSegments =
    {
        new[] { 0, 1, 2, 3, 4, 5 },    // 0
        new[] { 1, 2 },                // 1
        new[] { 0, 1, 6, 4, 3 },       // 2
        new[] { 0, 1, 6, 2, 3 },       // 3
        new[] { 5, 6, 1, 2 },          // 4
        new[] { 0, 5, 6, 2, 3 },       // 5
        new[] { 0, 5, 6, 4, 2, 3 },    // 6
        new[] { 0, 1, 2 },             // 7
        new[] { 0, 1, 2, 3, 4, 5, 6 }, // 8
        new[] { 0, 1, 2, 3, 5, 6 },    // 9
    };

    private double _cachedH = -1;
    private Geometry[]? _segments;

    private const double DigitAspect = 0.56;
    private const double ColonWidthFactor = 0.30;
    private const double GapFactor = 0.08;
    private const double ThicknessFactor = 0.105;

    protected override Size MeasureOverride(Size availableSize)
    {
        double h = DigitHeight;
        if (h <= 0 || string.IsNullOrEmpty(Text)) return new Size(0, Math.Max(0, h));

        double total = 0;
        foreach (char c in Text)
        {
            if (c >= '0' && c <= '9') total += h * DigitAspect + h * GapFactor;
            else if (c == ':') total += h * ColonWidthFactor;
            else if (c == ' ') total += h * 0.12;
            else total += h * 0.24;
        }
        total -= h * GapFactor;
        return new Size(Math.Max(0, total), h);
    }

    protected override void OnRender(DrawingContext dc)
    {
        double h = DigitHeight;
        if (h <= 0 || string.IsNullOrEmpty(Text)) return;

        if (_segments == null || Math.Abs(_cachedH - h) > 0.01)
        {
            _segments = BuildSegments(h);
            _cachedH = h;
        }

        Brush fg = Foreground;
        double x = 0;

        foreach (char c in Text)
        {
            if (c >= '0' && c <= '9')
            {
                bool[] lit = new bool[7];
                foreach (int s in DigitSegments[c - '0']) lit[s] = true;

                dc.PushTransform(new TranslateTransform(x, 0));
                for (int s = 0; s < 7; s++)
                {
                    if (lit[s])
                    {
                        dc.DrawGeometry(fg, null, _segments[s]);
                    }
                }
                dc.Pop();
                x += h * DigitAspect + h * GapFactor;
            }
            else if (c == ':')
            {
                double w = h * ColonWidthFactor;
                double d = h * ThicknessFactor * 1.25;
                double cx = x + w / 2 - d / 2;
                double r = d * 0.25;
                dc.DrawRoundedRectangle(fg, null, new Rect(cx, h * 0.32 - d / 2, d, d), r, r);
                dc.DrawRoundedRectangle(fg, null, new Rect(cx, h * 0.68 - d / 2, d, d), r, r);
                x += w;
            }
            else if (c == ' ')
            {
                x += h * 0.12;
            }
            else
            {
                var ft = new FormattedText(
                    c.ToString(),
                    CultureInfo.InvariantCulture,
                    FlowDirection.LeftToRight,
                    new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal),
                    h * 0.34,
                    fg,
                    VisualTreeHelper.GetDpi(this).PixelsPerDip);
                dc.DrawText(ft, new Point(x, h * 0.5 - ft.Height / 2));
                x += h * 0.24;
            }
        }
    }

    private static Geometry[] BuildSegments(double h)
    {
        double w = h * DigitAspect;
        double t = h * ThicknessFactor;
        double m = t * 0.38;

        Geometry HBar(double cx, double cy, double len)
        {
            var g = new StreamGeometry();
            using (StreamGeometryContext ctx = g.Open())
            {
                double half = len / 2;
                double ht = t / 2;
                ctx.BeginFigure(new Point(cx - half, cy), true, true);
                ctx.LineTo(new Point(cx - half + ht, cy - ht), true, false);
                ctx.LineTo(new Point(cx + half - ht, cy - ht), true, false);
                ctx.LineTo(new Point(cx + half, cy), true, false);
                ctx.LineTo(new Point(cx + half - ht, cy + ht), true, false);
                ctx.LineTo(new Point(cx - half + ht, cy + ht), true, false);
            }
            g.Freeze();
            return g;
        }

        Geometry VBar(double cx, double cy, double len)
        {
            var g = new StreamGeometry();
            using (StreamGeometryContext ctx = g.Open())
            {
                double half = len / 2;
                double ht = t / 2;
                ctx.BeginFigure(new Point(cx, cy - half), true, true);
                ctx.LineTo(new Point(cx + ht, cy - half + ht), true, false);
                ctx.LineTo(new Point(cx + ht, cy + half - ht), true, false);
                ctx.LineTo(new Point(cx, cy + half), true, false);
                ctx.LineTo(new Point(cx - ht, cy + half - ht), true, false);
                ctx.LineTo(new Point(cx - ht, cy - half + ht), true, false);
            }
            g.Freeze();
            return g;
        }

        double lh = w - 2 * m;
        double lv = h / 2 - 2 * m;

        var segs = new Geometry[7];
        segs[0] = HBar(w / 2, t / 2, lh);
        segs[1] = VBar(w - t / 2, h / 4, lv);
        segs[2] = VBar(w - t / 2, h * 3 / 4, lv);
        segs[3] = HBar(w / 2, h - t / 2, lh);
        segs[4] = VBar(t / 2, h * 3 / 4, lv);
        segs[5] = VBar(t / 2, h / 4, lv);
        segs[6] = HBar(w / 2, h / 2, lh);
        return segs;
    }
}
