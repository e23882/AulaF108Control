using System.Collections.Immutable;
using System.Diagnostics;

namespace AulaF108.Core;

/// <summary>一次按鍵；AtMs 是按下的時間。</summary>
public readonly record struct KeyPress(KeySpot Key, double AtMs);

/// <summary>「一觸即發」：平時全暗，按下後從該鍵往上下左右擴散。</summary>
public static class Burst
{
    /// <summary>距離幾個單位、按下後多久開始亮、多久熄滅、亮度。</summary>
    readonly record struct Ring(double StartMs, double EndMs, double Level);

    // 中心鍵與第一圈同時熄滅
    static readonly Ring[] Rings = [new(0, 210, 1), new(10, 210, 0.6), new(50, 150, 0.2)];
    public const double DurationMs = 210;

    static readonly ImmutableDictionary<int, ImmutableDictionary<int, int>> Distances =
        KeyLayout.Keys.ToImmutableDictionary(k => k.Id, Reach);

    // 從按鍵邊緣往四個方向各量 1、2 個單位；寬鍵可能同時涵蓋兩個距離，取較近的
    static ImmutableDictionary<int, int> Reach(KeySpot key)
    {
        var (x, y) = (key.X + key.Width / 2, key.Y + key.Height / 2);
        var found = new Dictionary<int, int> { [key.Id] = 0 };
        for (var distance = 1; distance < Rings.Length; distance++)
        {
            var offset = distance - 0.5;
            (double X, double Y)[] points = [(key.X - offset, y), (key.X + key.Width + offset, y), (x, key.Y - offset), (x, key.Y + key.Height + offset)];
            foreach (var p in points)
                if (KeyLayout.Keys.FirstOrDefault(k => p.X >= k.X && p.X < k.X + k.Width && p.Y >= k.Y && p.Y < k.Y + k.Height) is { } hit)
                    found.TryAdd(hit.Id, distance);
        }
        return found.ToImmutableDictionary();
    }

    /// <summary>某顆鍵此刻的顏色；多次按鍵重疊時取最亮的。</summary>
    public static Rgb ColorAt(KeySpot key, double nowMs, IEnumerable<KeyPress> presses, Rgb color)
    {
        var level = 0.0;
        foreach (var press in presses)
        {
            if (!Distances[press.Key.Id].TryGetValue(key.Id, out var distance)) continue;
            var ring = Rings[distance];
            var age = nowMs - press.AtMs;
            if (age >= ring.StartMs && age < ring.EndMs) level = Math.Max(level, ring.Level);
        }
        return color.Scale(level);
    }

    /// <summary>距離下一次畫面改變還有幾毫秒；沒有進行中的按鍵時為 null。</summary>
    public static double? NextChangeMs(double nowMs, IEnumerable<KeyPress> presses) =>
        presses.SelectMany(p => Rings.SelectMany(r => new[] { p.AtMs + r.StartMs, p.AtMs + r.EndMs }))
            .Where(t => t > nowMs).Select(t => (double?)(t - nowMs)).Min();
}

/// <summary>最近的按鍵與水魚的位置，供畫面預覽與鍵盤播放共用。只保留還在發光的按鍵（不到一秒），不寫入任何檔案。</summary>
public sealed class PressLog
{
    readonly Stopwatch clock = Stopwatch.StartNew();
    ImmutableList<KeyPress> recent = [];
    ImmutableList<KeyHold> holds = [];

    public double NowMs => clock.Elapsed.TotalMilliseconds;
    public FishTank Fish { get; } = new();
    /// <summary>「Explosion」進行中的按鍵。</summary>
    public ImmutableList<KeyHold> Holds => Volatile.Read(ref holds);
    public ImmutableList<KeyPress> Recent => Volatile.Read(ref recent);
    /// <summary>有新按鍵時立刻喚醒播放執行緒。</summary>
    public AutoResetEvent Pressed { get; } = new(false);

    public void Add(KeySpot key)
    {
        var now = NowMs;
        ImmutableInterlocked.Update(ref recent, list => list.RemoveAll(p => now - p.AtMs >= Burst.DurationMs).Add(new KeyPress(key, now)));
        Pressed.Set();
    }

    /// <summary>「水魚」播放或預覽時按下按鍵；按到魚就立刻喚醒播放執行緒。</summary>
    public void Touch(KeySpot key)
    {
        if (Fish.Startle(key, NowMs)) Pressed.Set();
    }

    /// <summary>「Explosion」播放或預覽時按下或放開按鍵。</summary>
    public void Hold(KeySpot key, bool down)
    {
        if (!Explosion.CanCast(key)) return;
        var now = NowMs;
        ImmutableInterlocked.Update(ref holds, list =>
        {
            var active = list.RemoveAll(h => now >= Explosion.EndOf(h));
            if (down) return active.Add(new KeyHold(key, now));
            var index = active.FindLastIndex(h => h.Key.Id == key.Id && h.UpMs is null);
            return index < 0 ? active : active.SetItem(index, active[index] with { UpMs = now });
        });
        Pressed.Set();
    }

    public void Clear()
    {
        Volatile.Write(ref recent, []);
        Volatile.Write(ref holds, []);
    }
}
