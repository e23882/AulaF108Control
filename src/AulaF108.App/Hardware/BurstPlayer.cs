using AulaF108.Core;

namespace AulaF108.Hardware;

/// <summary>播放「一觸即發」：只在播放期間偵測按鍵。須在 UI 執行緒使用。</summary>
public sealed class BurstPlayer(LightEngine engine, PressLog log, Func<Action<KeySpot>, IDisposable> watchKeys)
{
    IDisposable? watcher;

    public bool Playing => watcher is not null;
    public PressLog Log => log;

    /// <summary>播放意外中斷時觸發，來自背景執行緒。</summary>
    public event Action<Exception>? Failed { add => engine.Failed += value; remove => engine.Failed -= value; }

    public void Update(Lighting lighting) => engine.Update(lighting);

    public async Task StartAsync(Lighting lighting)
    {
        if (Playing) return;
        log.Clear();
        engine.Update(lighting);
        await engine.StartAsync();
        try { watcher = watchKeys(log.Add); }
        catch { await engine.StopAsync(); throw; }
    }

    /// <summary>停止後約一秒，鍵盤會恢復原本儲存的燈光。</summary>
    public Task StopAsync()
    {
        watcher?.Dispose();
        watcher = null;
        return engine.StopAsync();
    }
}
