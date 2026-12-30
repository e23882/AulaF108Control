using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Navigation;

namespace AulaF108.Settings;

public partial class SettingsPanel : UserControl
{
    AutoStart? autoStart;
    AppSettings? settings;

    public SettingsPanel()
    {
        InitializeComponent();
        VersionText.Text = "版本 " + typeof(SettingsPanel).Assembly.GetName().Version?.ToString(3);
    }

    void Link_Click(object sender, RequestNavigateEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true }); }
        catch (Win32Exception ex) { Status.Text = "無法開啟瀏覽器：" + ex.Message; }
    }

    /// <summary>「關閉視窗時」的選擇改變後觸發。</summary>
    public event Action? CloseActionChanged;

    public void Initialize(AutoStart startup, AppSettings appSettings)
    {
        (autoStart, settings) = (startup, appSettings);
        ShowCloseAction();
    }

    void ShowCloseAction()
    {
        var toTray = settings?.CloseToTray != false;
        (CloseToTrayButton.IsChecked, CloseToExitButton.IsChecked) = (toTray, !toTray);
    }

    void Close_Click(object sender, RoutedEventArgs e)
    {
        var toTray = sender == CloseToTrayButton;
        TryAccess("無法儲存設定：", () =>
        {
            settings?.SetCloseToTray(toTray);
            Status.Text = toTray ? "已儲存，關閉視窗時會縮到系統匣。" : "已儲存，關閉視窗時會結束程式。";
        });
        ShowCloseAction(); // 儲存失敗時恢復原本的選擇
        CloseActionChanged?.Invoke();
    }

    /// <summary>重新讀取設定；使用者可能在工作管理員改過。</summary>
    public void Reload()
    {
        Status.Text = "";
        TryAccess(StartupError, () => AutoStartBox.IsChecked = autoStart?.IsEnabled == true);
    }

    void AutoStart_Click(object sender, RoutedEventArgs e)
    {
        var enable = AutoStartBox.IsChecked == true;
        AutoStartBox.IsChecked = !enable; // 寫入成功才改變勾選
        TryAccess(StartupError, () =>
        {
            autoStart?.Set(enable);
            AutoStartBox.IsChecked = autoStart?.IsEnabled == true;
            Status.Text = enable ? "已開啟，下次登入 Windows 時會自動啟動。" : "已關閉開機自動啟動。";
        });
    }

    const string StartupError = "無法存取開機啟動設定：";

    void TryAccess(string failure, Action action)
    {
        try { action(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        { Status.Text = failure + ex.Message; }
    }
}
