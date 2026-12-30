using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using AulaF108.Core;

namespace AulaF108.Hardware;

/// <summary>在背景持續傳送燈光；鍵盤一段時間沒收到資料就會恢復內建燈效。</summary>
public sealed class LightEngine(Func<IKeyboard> open, IVendorDriver vendor, PressLog? presses = null, int reconnectMs = 2000)
{
    /// <summary>任何燈效都不會傳送得比這更密；實機在密集傳送時會從 USB 斷線。</summary>
    public static readonly TimeSpan MinInterval = TimeSpan.FromMilliseconds(66);
    const int MaxDrops = 3; // 這段時間內斷線超過次數就停止播放，避免反覆刺激鍵盤
    static readonly TimeSpan DropWindow = TimeSpan.FromMinutes(10);
    static readonly TimeSpan StaticInterval = TimeSpan.FromMilliseconds(250);
    readonly PressLog log = presses ?? new();
    readonly SemaphoreSlim gate = new(1, 1);
    volatile Lighting current = Lighting.Default;
    CancellationTokenSource? cancel;
    Task loop = Task.CompletedTask;
    bool vendorPaused;

    /// <summary>燈光意外中斷時觸發，來自背景執行緒。</summary>
    public event Action<Exception>? Failed;
    /// <summary>斷線並開始重新連線時為 true，恢復播放時為 false；來自背景執行緒。</summary>
    public event Action<bool>? Reconnecting;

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
            DateTime[] drops = [];
            for (var active = keyboard; active is not null; active = Reopen(token))
            {
                try { using (active) Play(active, token); return; }
                catch (IOException ex)
                {
                    var now = DateTime.UtcNow;
                    drops = [.. drops.Where(d => now - d < DropWindow), now];
                    if (drops.Length > MaxDrops)
                        throw new IOException($"鍵盤在 {DropWindow.TotalMinutes:0} 分鐘內斷線超過 {MaxDrops} 次，已停止播放以保護鍵盤。（{ex.Message}）", ex);
                    Reconnecting?.Invoke(true);
                }
            }
        }
        catch (Exception ex) { Failed?.Invoke(ex); }
        finally { TimeEndPeriod(1); }
    }

    void Play(IKeyboard keyboard, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            var (lighting, presses, holds, now) = (current, log.Recent, log.Holds, log.NowMs);
            var fish = lighting.Effect == Effect.Fish ? log.Fish.SceneAt(now, lighting.Speed) : null;
            keyboard.Send(Protocol.Frame(key => lighting.ColorAt(key, now / 1000, presses, fish, holds)));
            var sent = Stopwatch.StartNew(); // 從傳送完成起算，鍵盤處理得慢時也留有空檔
            WaitHandle.WaitAny([token.WaitHandle, log.Pressed], WaitTime(lighting, presses, holds));
            var rest = MinInterval - sent.Elapsed;
            if (rest > TimeSpan.Zero) token.WaitHandle.WaitOne(TimeSpan.FromMilliseconds(Math.Ceiling(rest.TotalMilliseconds)));
        }
    }

    /// <summary>等鍵盤重新接上；停止播放時傳回 null。</summary>
    IKeyboard? Reopen(CancellationToken token)
    {
        while (!token.WaitHandle.WaitOne(reconnectMs))
        {
            try
            {
                var keyboard = open();
                Reconnecting?.Invoke(false);
                return keyboard;
            }
            catch (IOException) { /* 還沒接上，稍後再試 */ }
        }
        return null;
    }

    // 一觸即發與 Explosion 只在畫面改變的時間點傳送，其他時候維持最低頻率；水魚的波浪持續流動
    TimeSpan WaitTime(Lighting lighting, IEnumerable<KeyPress> presses, IEnumerable<KeyHold> holds) => lighting.Effect switch
    {
        Effect.Static => StaticInterval,
        Effect.Burst => Until(Burst.NextChangeMs(log.NowMs, presses)),
        Effect.Explosion => Until(Explosion.NextChangeMs(log.NowMs, holds)),
        _ => MinInterval,
    };

    static TimeSpan Until(double? nextMs) =>
        nextMs is { } next ? TimeSpan.FromMilliseconds(Math.Clamp(Math.Ceiling(next), 1, StaticInterval.TotalMilliseconds)) : StaticInterval;

    [DllImport("winmm.dll", EntryPoint = "timeBeginPeriod")] static extern uint TimeBeginPeriod(uint ms);
    [DllImport("winmm.dll", EntryPoint = "timeEndPeriod")] static extern uint TimeEndPeriod(uint ms);
}
