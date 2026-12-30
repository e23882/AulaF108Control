using System.IO;
using System.Text.Json;

namespace AulaF108.Settings;

/// <summary>程式本身的設定，存成一個 JSON 檔。</summary>
public sealed class AppSettings
{
    sealed record Dto(bool CloseToTray = true);

    readonly string path;
    Dto current;

    public AppSettings(string path)
    {
        this.path = path;
        current = Load(path);
    }

    /// <summary>關閉視窗時縮到系統匣；false 為直接結束程式。</summary>
    public bool CloseToTray => current.CloseToTray;

    /// <summary>存檔成功才會生效。</summary>
    public void SetCloseToTray(bool value)
    {
        var next = current with { CloseToTray = value };
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(next));
        File.Move(temp, path, overwrite: true);
        current = next;
    }

    // 檔案不存在或損壞時使用預設值，不影響程式啟動
    static Dto Load(string path)
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<Dto>(File.ReadAllText(path)) ?? new() : new(); }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return new(); }
    }
}
