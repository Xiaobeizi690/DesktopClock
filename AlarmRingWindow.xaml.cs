using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace DesktopClock;

public partial class AlarmRingWindow : Window
{
    private const double TopMargin = 32;
    private readonly Action _onStop;

    public AlarmRingWindow(string title, string timeText, string remark, Action onStop)
    {
        InitializeComponent();
        AppIcon.Apply(this);
        _onStop = onStop;

        TitleText.Text = title;
        TimeText.Text = timeText;
        if (string.IsNullOrWhiteSpace(remark))
        {
            RemarkText.Visibility = Visibility.Collapsed;
        }
        else
        {
            RemarkText.Text = remark;
            RemarkText.Visibility = Visibility.Visible;
        }

        StopButton.Click += (_, _) => _onStop();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                _onStop();
            }
        };

        Loaded += (_, _) => MoveToTopCenter();
    }

    private void MoveToTopCenter()
    {
        UpdateLayout();
        Rect workArea = SystemParameters.WorkArea; // 主屏工作区（DIP）
        Left = Math.Round(workArea.Left + (workArea.Width - ActualWidth) / 2);
        Top = Math.Round(workArea.Top + TopMargin);
    }
}
