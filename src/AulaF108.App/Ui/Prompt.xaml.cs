using System.Windows;
using System.Windows.Automation;

namespace AulaF108.Ui;

/// <summary>程式共用的提示視窗。須在 UI 執行緒使用。</summary>
public partial class Prompt : Window
{
    const string InfoGlyph = "\uE946", QuestionGlyph = "\uE9CE";

    /// <summary>測試時代替使用者回答，不顯示真正的視窗。</summary>
    internal static Func<string, bool>? Responder { get; set; }

    /// <param name="cancel">取消按鈕的文字；null 表示只有一個按鈕。</param>
    internal Prompt(string heading, string message, string accept, string? cancel)
    {
        InitializeComponent();
        Title = Heading.Text = heading;
        Message.Text = message;
        AutomationProperties.SetHelpText(this, message);
        AcceptButton.Content = accept;
        Glyph.Text = cancel is null ? InfoGlyph : QuestionGlyph;
        // 詢問時預設停在取消，避免誤按 Enter
        if (cancel is null) { CancelButton.Visibility = Visibility.Collapsed; AcceptButton.IsCancel = true; }
        else CancelButton.Content = cancel;
        var first = cancel is null ? AcceptButton : CancelButton;
        first.IsDefault = true;
        Loaded += (_, _) => first.Focus();
    }

    public static void Tell(string heading, string message, string accept = "知道了") => Open(heading, message, accept, null);

    /// <summary>使用者選擇 <paramref name="accept"/> 時傳回 true；取消、Esc 或關閉視窗都是 false。</summary>
    public static bool Ask(string heading, string message, string accept, string cancel = "取消") => Open(heading, message, accept, cancel);

    static bool Open(string heading, string message, string accept, string? cancel)
    {
        if (Responder is { } respond) return respond(message);
        var owner = Application.Current.MainWindow; // 建立提示視窗前先取得，否則可能取到自己
        var prompt = new Prompt(heading, message, accept, cancel);
        if (owner is { IsVisible: true })
        {
            prompt.Owner = owner;
            prompt.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        else
        {
            // 主視窗縮在系統匣時沒有依附的對象
            prompt.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            prompt.Topmost = true;
        }
        return prompt.ShowDialog() == true;
    }

    void Accept_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
