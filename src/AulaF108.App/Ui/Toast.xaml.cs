using System.Windows;
using System.Windows.Threading;

namespace AulaF108.Ui;

/// <summary>右下角的通知，幾秒後自動消失。</summary>
public partial class Toast : Window
{
    const double EdgeGap = 16;
    static readonly TimeSpan Duration = TimeSpan.FromSeconds(6);

    internal Toast(string message)
    {
        InitializeComponent();
        Message.Text = message;
        var timer = new DispatcherTimer { Interval = Duration };
        timer.Tick += (_, _) => Close();
        Closed += (_, _) => timer.Stop();
        MouseLeftButtonUp += (_, _) => Close();
        // 高度依內容決定，排版完成後才能靠齊右下角
        SizeChanged += (_, _) => (Left, Top) = (SystemParameters.WorkArea.Right - ActualWidth - EdgeGap, SystemParameters.WorkArea.Bottom - ActualHeight - EdgeGap);
        timer.Start();
    }

    public static void Notify(string message) => new Toast(message).Show();
}
