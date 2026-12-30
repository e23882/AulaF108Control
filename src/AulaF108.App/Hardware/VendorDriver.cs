using System.Diagnostics;
using System.IO;

namespace AulaF108.Hardware;

public interface IVendorDriver
{
    /// <summary>暫停原廠程式，傳回是否真的有暫停。</summary>
    bool Pause();
    void Resume();
}

public sealed class VendorDriver : IVendorDriver
{
    const string Exe = @"C:\Program Files (x86)\AULA F108\OemDrv.exe";

    public bool Pause()
    {
        var paused = false;
        foreach (var process in Process.GetProcessesByName("OemDrv"))
            using (process)
            {
                if (!string.Equals(process.MainModule?.FileName, Exe, StringComparison.OrdinalIgnoreCase)) continue;
                process.Kill();
                process.WaitForExit(3000);
                paused = true;
            }
        if (paused) Thread.Sleep(1000);
        return paused;
    }

    public void Resume() =>
        Process.Start(new ProcessStartInfo(Exe) { WorkingDirectory = Path.GetDirectoryName(Exe)!, UseShellExecute = true })?.Dispose();
}
