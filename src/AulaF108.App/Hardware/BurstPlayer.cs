using AulaF108.Core;

namespace AulaF108.Hardware;

/// <summary>播放須由程式即時控制的燈效，只在播放期間偵測按鍵。須在 UI 執行緒使用。</summary>
public sealed class BurstPlayer(LightEngine engine, PressLog log, Func<Action<KeySpot, bool>, IDisposable> watchKeys)
{
    IDisposable? watcher;

    /// <summary>正在播放的燈效；沒有播放時為 null。</summary>
    public Effect? PlayingEffect { get; private set; }
    public bool Playing => PlayingEffect is not null;
    public PressLog Log => log;

    /// <summary>播放意外中斷時觸發，來自背景執行緒。</summary>
    public event Action<Exception>? Failed { add => engine.Failed += value; remove => engine.Failed -= value; }

    /// <summary>斷線並開始重新連線時為 true，恢復播放時為 false；來自背景執行緒。</summary>
    public event Action<bool>? Reconnecting { add => engine.Reconnecting += value; remove => engine.Reconnecting -= value; }

    public void Update(Lighting lighting) => engine.Update(lighting);

    public async Task StartAsync(Lighting lighting)
    {
        if (Playing) return;
        log.Clear();
        engine.Update(lighting);
        await engine.StartAsync();
        try { watcher = watchKeys(HandlerFor(lighting.Effect)); }
        catch { await engine.StopAsync(); throw; }
        PlayingEffect = lighting.Effect;
    }

    /// <summary>第二個參數為 true 表示按下，false 表示放開。</summary>
    Action<KeySpot, bool> HandlerFor(Effect effect) => effect switch
    {
        Effect.Explosion => log.Hold,
        Effect.Fish => (key, down) => { if (down) log.Touch(key); },
        _ => (key, down) => { if (down) log.Add(key); },
    };

    /// <summary>停止後約一秒，鍵盤會恢復原本儲存的燈光。</summary>
    public Task StopAsync()
    {
        watcher?.Dispose();
        watcher = null;
        PlayingEffect = null;
        return engine.StopAsync();
    }
}
