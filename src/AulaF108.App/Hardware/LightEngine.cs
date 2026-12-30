using System.Diagnostics;
using AulaF108.Core;

namespace AulaF108.Hardware;

/// <summary>在背景持續傳送燈光；鍵盤一段時間沒收到資料就會恢復內建燈效。</summary>
public sealed class LightEngine(Func<IKeyboard> open, IVendorDriver vendor)
{
    static readonly TimeSpan AnimatedInterval = TimeSpan.FromMilliseconds(66);
    static readonly TimeSpan StaticInterval = TimeSpan.FromMilliseconds(250);
    readonly SemaphoreSlim gate = new(1, 1);
    volatile Lighting current = Lighting.Default;
    CancellationTokenSource? cancel;
    Task loop = Task.CompletedTask;
    bool vendorPaused;

    /// <summary>燈光意外中斷時觸發，來自背景執行緒。</summary>
    public event Action<Exception>? Failed;

    public void Update(Lighting lighting) => current = lighting;

    public async Task StartAsync()
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (cancel is not null) return;
            await Task.Run(() => vendorPaused = vendor.Pause()).ConfigureAwait(false);
            try
            {
                var keyboard = await Task.Run(open).ConfigureAwait(false);
                cancel = new CancellationTokenSource();
                var token = cancel.Token;
                loop = Task.Run(() => RunAsync(keyboard, token));
            }
            catch { ResumeVendor(); throw; }
        }
        finally { gate.Release(); }
    }

    public async Task StopAsync()
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (cancel is null) return;
            cancel.Cancel();
            await loop.ConfigureAwait(false);
            cancel.Dispose();
            cancel = null;
            ResumeVendor();
        }
        finally { gate.Release(); }
    }

    void ResumeVendor()
    {
        if (!vendorPaused) return;
        vendorPaused = false;
        vendor.Resume();
    }

    async Task RunAsync(IKeyboard keyboard, CancellationToken token)
    {
        var clock = Stopwatch.StartNew();
        try
        {
            using (keyboard)
                while (!token.IsCancellationRequested)
                {
                    var lighting = current;
                    var seconds = clock.Elapsed.TotalSeconds;
                    keyboard.Send(Protocol.Frame(key => lighting.ColorAt(key, seconds)));
                    await Task.Delay(lighting.Effect == Effect.Static ? StaticInterval : AnimatedInterval, token).ConfigureAwait(false);
                }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Failed?.Invoke(ex); }
    }
}
