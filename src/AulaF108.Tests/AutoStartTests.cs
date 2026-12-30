using AulaF108.Settings;
using Microsoft.Win32;
using Xunit;

namespace AulaF108.Tests;

/// <summary>測試專用的登錄檔位置，不會碰到真正的開機啟動項目。</summary>
public sealed class TestRegistry : IDisposable
{
    public string Root { get; } = @"Software\AulaF108.Tests-" + Guid.NewGuid();
    public void Dispose() => Registry.CurrentUser.DeleteSubKeyTree(Root, throwOnMissingSubKey: false);
}

public class AutoStartTests
{
    static string? Command(string root)
    {
        using var run = Registry.CurrentUser.OpenSubKey(root + @"\Run");
        return run?.GetValue(AutoStart.ValueName) as string;
    }

    [Fact]
    public void Turns_on_and_off()
    {
        using var registry = new TestRegistry();
        var setting = new AutoStart(@"C:\a b\x.exe", registry.Root);
        Assert.False(setting.IsEnabled);
        setting.Set(true);
        Assert.Equal((true, "\"C:\\a b\\x.exe\" --tray"), (setting.IsEnabled, Command(registry.Root)));
        setting.Set(false);
        setting.Set(false);
        Assert.Equal((false, null), (setting.IsEnabled, Command(registry.Root)));
    }

    [Fact]
    public void Follows_moved_program_only_when_enabled()
    {
        using var registry = new TestRegistry();
        var moved = new AutoStart(@"C:\new.exe", registry.Root);
        moved.Refresh();
        Assert.Null(Command(registry.Root));
        new AutoStart(@"C:\old.exe", registry.Root).Set(true);
        moved.Refresh();
        Assert.Equal("\"C:\\new.exe\" --tray", Command(registry.Root));
    }

    [Fact]
    public void Respects_task_manager_until_enabled_again()
    {
        using var registry = new TestRegistry();
        var setting = new AutoStart(@"C:\x.exe", registry.Root);
        setting.Set(true);
        using (var approved = Registry.CurrentUser.CreateSubKey(registry.Root + @"\Explorer\StartupApproved\Run"))
            approved.SetValue(AutoStart.ValueName, new byte[] { 3, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 });
        Assert.False(setting.IsEnabled);
        setting.Set(true);
        Assert.True(setting.IsEnabled);
    }
}
