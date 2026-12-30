using System.IO;
using AulaF108.Core;
using AulaF108.Hardware;

namespace AulaF108.Onboard;

/// <summary>
/// 把燈光存進鍵盤，關閉程式後仍會維持：固定顏色存每顆鍵的顏色，其他燈效使用鍵盤內建的燈效。
/// 流程：備份 → 寫入 → 讀回比對；失敗會自動寫回原本的內容。
/// </summary>
public sealed class LightMemory(Func<IConfigTransport> open, IVendorDriver vendor, string backupRoot, ProfileStore history, int delayMs = 20)
{
    public const int ConfigSize = 0x80, ColorSize = Protocol.LedCount * 3;
    const int CustomFlag = BuiltInEffect.CustomFlag, EffectId = BuiltInEffect.EffectId, CustomEffect = 21;
    const string LastApplied = "last-applied", LastLive = "last-live";

    public string BackupRoot => backupRoot;

    /// <summary>讀出鍵盤目前儲存的燈光；鍵盤使用本程式沒有的內建燈效時傳回 null。</summary>
    public Task<Lighting?> ReadAsync() => Run(link =>
    {
        var config = link.Read(ConfigLink.Light, 0, ConfigSize);
        CheckConfig(config);
        var effect = BuiltInEffect.EffectOf(config);
        if (effect is null && config[EffectId] != CustomEffect) return null;
        var colors = link.Read(ConfigLink.Colors, 0, ColorSize);
        Rgb Stored(int led) => new(colors[led], colors[led + Protocol.LedCount], colors[led + Protocol.LedCount * 2]);

        // 鍵盤只存換算後的結果；和上次套用的相同時，沿用當時的原始顏色與亮度
        var last = LoadLast();
        if (effect is { } builtIn)
            return last?.Effect == builtIn && BuiltInEffect.Encode(config, last).AsSpan().SequenceEqual(config) ? last
                : BuiltInEffect.Decode(config, builtIn, Painted());
        if (last?.Effect == Effect.Static && KeyLayout.Keys.All(k => last.ColorAt(k, 0) == Stored(k.Id))) return last;
        return Painted();

        Lighting Painted() => KeyLayout.Keys.Aggregate(Lighting.Default, (light, key) => light.Paint([key], Stored(key.Id)));
    });

    public Task SaveAsync(Lighting lighting) => Run(link =>
    {
        Save(link, lighting);
        try { history.Save(LastApplied, lighting); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* 鍵盤已寫入成功；只是下次啟動無法還原原始顏色與滑桿 */ }
        return true;
    });

    /// <summary>
    /// 記住由程式播放的燈效，供下次啟動時恢復；null 表示不再恢復。這類燈效無法存進鍵盤，只存在電腦上。
    /// 傳回是否成功。
    /// </summary>
    public bool RememberLive(Lighting? lighting)
    {
        try
        {
            if (lighting is null) history.Delete(LastLive);
            else history.Save(LastLive, lighting);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>上次關閉程式前播放的燈效；沒有時為 null。</summary>
    public Lighting? LoadLive() => Load(LastLive) is { } live && live.Effect.IsLive() ? live : null;

    Lighting? LoadLast() => Load(LastApplied);

    Lighting? Load(string name)
    {
        try { return history.Load(name); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { return null; } // 沒有紀錄時改用鍵盤的顏色
    }

    Task<T> Run<T>(Func<ConfigLink, T> work) => Task.Run(() =>
    {
        var paused = vendor.Pause();
        try
        {
            using var transport = open();
            return work(new ConfigLink(transport, delayMs));
        }
        finally { if (paused) vendor.Resume(); }
    });

    void Save(ConfigLink link, Lighting lighting)
    {
        var config = link.Read(ConfigLink.Light, 0, ConfigSize);
        CheckConfig(config);
        var colors = link.Read(ConfigLink.Colors, 0, ColorSize);
        var (nextConfig, nextColors) = lighting.Effect == Effect.Static
            ? (UseCustomEffect(config), WithColors(colors, key => lighting.ColorAt(key, 0)))
            : (BuiltInEffect.Encode(config, lighting), colors);
        if (config.AsSpan().SequenceEqual(nextConfig) && colors.AsSpan().SequenceEqual(nextColors)) return;

        var folder = Backup(config, colors);
        try
        {
            // 與原廠相同：先寫設定，再寫顏色；沒變的不寫，減少快閃記憶體耗損
            if (!config.AsSpan().SequenceEqual(nextConfig)) Write(link, ConfigLink.Light, nextConfig);
            if (!colors.AsSpan().SequenceEqual(nextColors)) Write(link, ConfigLink.Colors, nextColors);
        }
        catch (Exception ex)
        {
            try { Write(link, ConfigLink.Colors, colors); Write(link, ConfigLink.Light, config); }
            catch (Exception rollback)
            {
                throw new IOException($"寫入失敗，也無法自動復原。請重新插拔鍵盤；原本的設定備份在：{folder}（{ex.Message}；{rollback.Message}）", ex);
            }
            throw new IOException($"寫入失敗，已自動復原成原本的燈光。（{ex.Message}）", ex);
        }
    }

    static void Write(ConfigLink link, byte block, byte[] data)
    {
        link.Write(block, 0, data);
        if (!link.Read(block, 0, data.Length).AsSpan().SequenceEqual(data)) throw new IOException("燈光讀回的內容和寫入的不同");
    }

    /// <summary>格式與已知的不同時拒絕寫入。</summary>
    static void CheckConfig(byte[] config)
    {
        if (config[0x38] != 0xFF || config[0x39] != 0xFF || config[0x7E] != 0x5A || config[0x7F] != 0xA5 || config[EffectId] > CustomEffect)
            throw new InvalidDataException("鍵盤的燈光設定格式和已知的不同，為了安全不會寫入。");
    }

    static byte[] UseCustomEffect(byte[] config)
    {
        var next = config.ToArray();
        (next[CustomFlag], next[EffectId]) = (1, CustomEffect);
        return next;
    }

    // 顏色依序為全部的 R、全部的 G、全部的 B；沒有對應按鍵的燈號保留原值
    static byte[] WithColors(byte[] colors, Func<KeySpot, Rgb> colorOf)
    {
        var next = colors.ToArray();
        foreach (var key in KeyLayout.Keys)
        {
            var c = colorOf(key);
            foreach (var led in key.Leds)
                (next[led], next[led + Protocol.LedCount], next[led + Protocol.LedCount * 2]) = (c.R, c.G, c.B);
        }
        return next;
    }

    string Backup(byte[] config, byte[] colors)
    {
        var folder = Path.Combine(backupRoot, DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"));
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, "led.bin"), config);
        File.WriteAllBytes(Path.Combine(folder, "colors.bin"), colors);
        return folder;
    }
}
