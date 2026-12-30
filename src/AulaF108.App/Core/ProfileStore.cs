using System.Collections.Immutable;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AulaF108.Core;

/// <summary>每個設定檔存成一個 JSON 檔。</summary>
public sealed class ProfileStore(string folder)
{
    sealed record Dto(Effect Effect, double Brightness, double Speed, Dictionary<int, string> Colors, string? BurstColor = null);

    static readonly JsonSerializerOptions Options = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

    public IReadOnlyList<string> Names() => !Directory.Exists(folder) ? [] :
        [.. Directory.GetFiles(folder, "*.json").Select(f => Path.GetFileNameWithoutExtension(f)).Order(StringComparer.CurrentCulture)];

    public void Save(string name, Lighting lighting)
    {
        var path = PathOf(name);
        Directory.CreateDirectory(folder);
        var dto = new Dto(lighting.Effect, lighting.Brightness, lighting.Speed,
            lighting.Colors.ToDictionary(c => c.Key, c => c.Value.ToHex()), lighting.BurstColor.ToHex());
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(dto, Options));
        File.Move(temp, path, overwrite: true);
    }

    public Lighting Load(string name)
    {
        Dto? dto;
        try { dto = JsonSerializer.Deserialize<Dto>(File.ReadAllText(PathOf(name)), Options); }
        catch (JsonException ex) { throw new InvalidDataException($"設定檔「{name}」格式錯誤", ex); }
        if (dto?.Colors is null || !Enum.IsDefined(dto.Effect)) throw new InvalidDataException($"設定檔「{name}」內容不完整");

        var ids = KeyLayout.Keys.Select(k => k.Id).ToHashSet();
        var colors = dto.Colors.Where(c => ids.Contains(c.Key)).ToImmutableDictionary(c => c.Key, c =>
            Rgb.TryParse(c.Value, out var rgb) ? rgb : throw new InvalidDataException($"設定檔「{name}」有無效的顏色"));
        return new Lighting(dto.Effect, Math.Clamp(dto.Brightness, 0, 1), Math.Clamp(dto.Speed, 0, 1), colors)
        {
            // 舊的設定檔沒有這個欄位，使用預設值
            BurstColor = dto.BurstColor is null ? Lighting.Default.BurstColor
                : Rgb.TryParse(dto.BurstColor, out var burst) ? burst : throw new InvalidDataException($"設定檔「{name}」有無效的顏色"),
        };
    }

    /// <summary>刪除設定檔；不存在時不做任何事。</summary>
    public void Delete(string name)
    {
        var path = PathOf(name);
        if (File.Exists(path)) File.Delete(path);
    }

    string PathOf(string name)
    {
        var clean = name.Trim();
        if (clean.Length is 0 or > 60 || clean.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || clean.EndsWith('.'))
            throw new ArgumentException("設定檔名稱須為 1 到 60 個字，且不可包含 \\ / : * ? \" < > | 或以句點結尾");
        return Path.Combine(folder, clean + ".json");
    }
}
