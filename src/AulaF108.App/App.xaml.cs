using System.IO;
using System.Windows;
using AulaF108.Core;
using AulaF108.Hardware;
using AulaF108.Macros;
using AulaF108.Onboard;

namespace AulaF108;

public partial class App : Application
{
    Mutex? single;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        single = new Mutex(true, @"Local\AulaF108.App", out var first);
        if (!first)
        {
            MessageBox.Show("AULA F108 控制工具已經開啟。", "AULA F108");
            Shutdown();
            return;
        }
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AulaF108Tool");
        var vendor = new VendorDriver();
        new MainWindow(new ProfileStore(Path.Combine(folder, "profiles")),
            new MacroStore(Path.Combine(folder, "macros.json")),
            new OnboardService(HidKeyboard.Open, vendor, Path.Combine(folder, "backup")),
            new LightMemory(HidKeyboard.Open, vendor, Path.Combine(folder, "backup-light"), new ProfileStore(Path.Combine(folder, "state")))).Show();
    }
}
