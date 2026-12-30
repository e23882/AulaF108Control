using Microsoft.Win32;

namespace AulaF108.Settings;

/// <summary>登入 Windows 時自動啟動，只設定目前的使用者，不需要系統管理員權限。</summary>
public sealed class AutoStart(string executable, string root = AutoStart.WindowsRoot)
{
    public const string TrayArgument = "--tray", ValueName = "AulaF108Tool";
    const string WindowsRoot = @"Software\Microsoft\Windows\CurrentVersion";

    readonly string runKey = root + @"\Run";
    /// <summary>使用者在工作管理員停用啟動項目時，Windows 記在這裡；第一個位元組為奇數代表停用。</summary>
    readonly string approvedKey = root + @"\Explorer\StartupApproved\Run";

    string Command => $"\"{executable}\" {TrayArgument}";

    public bool IsEnabled
    {
        get
        {
            using var run = Registry.CurrentUser.OpenSubKey(runKey);
            if (run?.GetValue(ValueName) is not string) return false;
            using var approved = Registry.CurrentUser.OpenSubKey(approvedKey);
            return approved?.GetValue(ValueName) is not byte[] { Length: > 0 } state || (state[0] & 1) == 0;
        }
    }

    public void Set(bool enabled)
    {
        using var run = Registry.CurrentUser.CreateSubKey(runKey);
        if (enabled) run.SetValue(ValueName, Command);
        else run.DeleteValue(ValueName, throwOnMissingValue: false);
        using var approved = Registry.CurrentUser.OpenSubKey(approvedKey, writable: true);
        approved?.DeleteValue(ValueName, throwOnMissingValue: false);
    }

    /// <summary>程式換了資料夾時，把已啟用的項目改指向目前這一份。</summary>
    public void Refresh()
    {
        if (!IsEnabled) return;
        using var run = Registry.CurrentUser.OpenSubKey(runKey, writable: true);
        if (run?.GetValue(ValueName) as string != Command) run?.SetValue(ValueName, Command);
    }
}
