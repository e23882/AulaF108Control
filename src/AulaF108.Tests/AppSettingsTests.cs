using System.IO;
using AulaF108.Settings;
using Xunit;

namespace AulaF108.Tests;

public class AppSettingsTests
{
    [Fact]
    public void Defaults_to_tray_and_remembers_choice()
    {
        var path = Path.Combine(Directory.CreateTempSubdirectory("aula-settings-").FullName, "sub", "settings.json");
        Assert.True(new AppSettings(path).CloseToTray);
        new AppSettings(path).SetCloseToTray(false);
        Assert.False(new AppSettings(path).CloseToTray);
        new AppSettings(path).SetCloseToTray(true);
        Assert.True(new AppSettings(path).CloseToTray);
        foreach (var bad in new[] { "{oops", "null", "{}" })
        {
            File.WriteAllText(path, bad);
            Assert.True(new AppSettings(path).CloseToTray);
        }
    }
}
