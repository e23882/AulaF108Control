using System.IO;
using System.Security;
using System.Windows;
using AulaF108.Core;
using AulaF108.Hardware;
using AulaF108.Macros;
using AulaF108.Onboard;
using AulaF108.Settings;
using AulaF108.Ui;

namespace AulaF108;

public partial class App : Application
{
    const string ShowSignal = @"Local\AulaF108.Show";
    Mutex? single;
    EventWaitHandle? showRequested;
    TrayIcon? tray;
    MainWindow? window;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnExplicitShutdown; // 視窗縮到系統匣後仍繼續執行
        var inTray = e.Args.Contains(AutoStart.TrayArgument);
        single = new Mutex(true, @"Local\AulaF108.App", out var first);
        if (!first)
        {
            if (!inTray) ShowRunningInstance();
            Shutdown();
            return;
        }
        window = CreateWindow();
        window.Closed += (_, _) => Shutdown();
        tray = new TrayIcon(window.ShowFromTray, window.Exit);
        var explained = false;
        window.HiddenToTray += () =>
        {
            if (explained) return;
            explained = true;
            Toast.Notify("已縮到系統匣繼續執行，巨集已停用。要結束程式，請在圖示上按右鍵。");
        };
        showRequested = new EventWaitHandle(false, EventResetMode.AutoReset, ShowSignal);
        ThreadPool.RegisterWaitForSingleObject(showRequested, (_, _) => Dispatcher.BeginInvoke(window.ShowFromTray), null, Timeout.Infinite, executeOnlyOnce: false);

        if (!inTray) window.Show();
        else if (!await window.StartInTrayAsync()) Toast.Notify("無法載入鍵盤的燈光，請開啟視窗查看原因。");
    }

    static MainWindow CreateWindow()
    {
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AulaF108Tool");
        var vendor = new VendorDriver();
        var presses = new PressLog();
        var player = new BurstPlayer(new LightEngine(HidKeyboard.Open, vendor, presses), presses, pressed => new KeyWatcher(pressed));
        var autoStart = new AutoStart(Environment.ProcessPath!);
        try { autoStart.Refresh(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException) { /* 設定分頁會顯示無法存取的原因 */ }
        return new MainWindow(player, new ProfileStore(Path.Combine(folder, "profiles")),
            new MacroStore(Path.Combine(folder, "macros.json")),
            new OnboardService(HidKeyboard.Open, vendor, Path.Combine(folder, "backup")),
            new LightMemory(HidKeyboard.Open, vendor, Path.Combine(folder, "backup-light"), new ProfileStore(Path.Combine(folder, "state"))),
            autoStart, new AppSettings(Path.Combine(folder, "settings.json")));
    }

    /// <summary>程式已在執行時，請它顯示視窗；舊版沒有這個功能，改顯示訊息。</summary>
    static void ShowRunningInstance()
    {
        if (EventWaitHandle.TryOpenExisting(ShowSignal, out var signal)) using (signal) signal.Set();
        else Prompt.Tell("已經開啟", "AULA F108 控制工具已經在執行。");
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        window?.PrepareForSessionEnd();
        base.OnSessionEnding(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        tray?.Dispose();
        base.OnExit(e);
    }
}
