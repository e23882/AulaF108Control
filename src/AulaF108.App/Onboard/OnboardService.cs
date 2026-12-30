using System.IO;
using AulaF108.Hardware;

namespace AulaF108.Onboard;

/// <summary>寫入流程：備份 → 寫入 → 讀回比對；比對失敗會自動寫回原本的內容。</summary>
public sealed class OnboardService(Func<IConfigTransport> open, IVendorDriver vendor, string backupRoot, int delayMs = 20)
{
    const string MacroFile = "macro.bin";
    static string LayerFile(int layer) => $"keys-layer{layer}.bin";

    sealed record Image(byte[][] Layers, byte[] Macros)
    {
        public OnboardState Parse() => OnboardState.Parse(Layers, Macros);
    }

    public string BackupRoot => backupRoot;

    public Task<OnboardState> ReadAsync() => Run(link => ReadImage(link).Parse());

    public Task<OnboardState> ApplyAsync(Func<OnboardState, OnboardState> change) => Run(link =>
    {
        var before = ReadImage(link);
        var state = before.Parse();
        var next = change(state);
        if (next == state) return state;
        return Commit(link, before, new Image([.. Enumerable.Range(0, OnboardState.LayerCount).Select(next.LayerBytes)], MacroArea.Build(next.Macros)));
    });

    /// <summary>還原備份；備份檔會先通過格式檢查。</summary>
    public Task<OnboardState> RestoreAsync(string folder) => Run(link =>
    {
        var image = new Image([.. Enumerable.Range(0, OnboardState.LayerCount).Select(i => File.ReadAllBytes(Path.Combine(folder, LayerFile(i))))],
            File.ReadAllBytes(Path.Combine(folder, MacroFile)));
        image.Parse();
        return Commit(link, ReadImage(link), image);
    });

    static Image ReadImage(ConfigLink link) => new(
        [.. Enumerable.Range(0, OnboardState.LayerCount).Select(i => link.Read(ConfigLink.Keys, i, OnboardState.LayerSize))],
        link.Read(ConfigLink.Macros, 0, MacroArea.Capacity));

    OnboardState Commit(ConfigLink link, Image before, Image after)
    {
        var expected = after.Parse(); // 寫入前確認要寫的內容本身可以正確解讀
        var folder = Backup(before);
        try { WriteChanges(link, before, after); }
        catch (Exception ex)
        {
            try { WriteChanges(link, null, before); }
            catch (Exception rollback)
            {
                throw new IOException($"寫入失敗，也無法自動復原。請重新插拔鍵盤，再從備份還原：{folder}（{ex.Message}；{rollback.Message}）", ex);
            }
            throw new IOException($"寫入失敗，已自動復原成原本的設定。（{ex.Message}）", ex);
        }
        return expected;
    }

    static void WriteChanges(ConfigLink link, Image? current, Image target)
    {
        if (current is null || !current.Macros.AsSpan().SequenceEqual(target.Macros))
        {
            // 舊內容占用的範圍也要覆寫，避免移除的巨集殘留在鍵盤裡
            var used = Math.Max(Used(target.Macros), current is null ? MacroArea.Capacity : Used(current.Macros));
            link.Write(ConfigLink.Macros, 0, target.Macros[..used]);
            Verify(link.Read(ConfigLink.Macros, 0, MacroArea.Capacity), target.Macros, "巨集");
        }
        for (var i = 0; i < target.Layers.Length; i++)
        {
            if (current is not null && current.Layers[i].AsSpan().SequenceEqual(target.Layers[i])) continue;
            link.Write(ConfigLink.Keys, i, target.Layers[i]);
            Verify(link.Read(ConfigLink.Keys, i, OnboardState.LayerSize), target.Layers[i], "按鍵表");
        }
    }

    // 以 512 bytes 為單位，至少寫一段
    static int Used(byte[] area) => Math.Max(1, (area.AsSpan().LastIndexOfAnyExcept((byte)0) + 512) / 512) * 512;

    static void Verify(byte[] actual, byte[] expected, string what)
    {
        if (!actual.AsSpan().SequenceEqual(expected)) throw new IOException(what + "讀回的內容和寫入的不同");
    }

    string Backup(Image image)
    {
        var folder = Path.Combine(backupRoot, DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"));
        Directory.CreateDirectory(folder);
        for (var i = 0; i < image.Layers.Length; i++) File.WriteAllBytes(Path.Combine(folder, LayerFile(i)), image.Layers[i]);
        File.WriteAllBytes(Path.Combine(folder, MacroFile), image.Macros);
        return folder;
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
}
