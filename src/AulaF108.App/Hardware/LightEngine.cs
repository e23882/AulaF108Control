using System.Runtime.InteropServices;
using AulaF108.Core;

namespace AulaF108.Hardware;

/// <summary>在背景持續傳送燈光；鍵盤一段時間沒收到資料就會恢復內建燈效。</summary>
public sealed class LightEngine(Func<IKeyboard> open, IVendorDriver vendor, PressLog? presses = null)
{
    static readonly TimeSpan AnimatedInterval = TimeSpan.FromMilliseconds(66);
    static readonly TimeSpan FishInterval = TimeSpan.FromMilliseconds(33); // 漸亮只有半秒，更新要夠密才平滑
    static readonly TimeSpan StaticInterval = TimeSpan.FromMilliseconds(250);
    readonly PressLog log = presses ?? new();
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
                loop = Task.Factory.StartNew(() => Run(keyboard, token), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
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

    void Run(IKeyboard keyboard, CancellationToken token)
    {
        TimeBeginPeriod(1); // 預設計時精度約 15 毫秒，不足以表現 10 毫秒的延遲
        try
        {
            using (keyboard)
                while (!token.IsCancellationRequested)
                {
                    var (lighting, presses, holds, now) = (current, log.Recent, log.Holds, log.NowMs);
                    var fish = lighting.Effect == Effect.Fish ? log.Fish.SceneAt(now, lighting.Speed) : null;
                    keyboard.Send(Protocol.Frame(key => lighting.ColorAt(key, now / 1000, presses, fish, holds)));
                    WaitHandle.WaitAny([token.WaitHandle, log.Pressed], WaitTime(lighting, presses, holds));
                }
        }
        catch (Exception ex) { Failed?.Invoke(ex); }
        finally { TimeEndPeriod(1); }
    }

    // 一觸即發與 Explosion 只在畫面改變的時間點傳送，其他時候維持最低頻率；水魚的波浪持續流動，魚移動時再提早傳送
    TimeSpan WaitTime(Lighting lighting, IEnumerable<KeyPress> presses, IEnumerable<KeyHold> holds) => lighting.Effect switch
    {
        Effect.Static => StaticInterval,
        Effect.Burst => Until(Burst.NextChangeMs(log.NowMs, presses)),
        Effect.Explosion => Until(Explosion.NextChangeMs(log.NowMs, holds)),
        Effect.Fish => TimeSpan.FromMilliseconds(Math.Clamp(Math.Ceiling(log.Fish.WaitMs(log.NowMs)), 1, FishInterval.TotalMilliseconds)),
        _ => AnimatedInterval,
    };

    static TimeSpan Until(double? nextMs) =>
        nextMs is { } next ? TimeSpan.FromMilliseconds(Math.Clamp(Math.Ceiling(next), 1, StaticInterval.TotalMilliseconds)) : StaticInterval;

    [DllImport("winmm.dll", EntryPoint = "timeBeginPeriod")] static extern uint TimeBeginPeriod(uint ms);
    [DllImport("winmm.dll", EntryPoint = "timeEndPeriod")] static extern uint TimeEndPeriod(uint ms);
}
