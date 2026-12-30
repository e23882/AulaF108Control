using System.Collections.Immutable;
using System.IO;
using System.Text.Json;

namespace AulaF108.Macros;

public sealed class MacroStore(string path)
{
    static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public ImmutableList<Macro> Load()
    {
        if (!File.Exists(path)) return [];
        try
        {
            var macros = JsonSerializer.Deserialize<ImmutableList<Macro>>(File.ReadAllText(path), Options) ?? throw new JsonException("空白內容");
            foreach (var m in macros)
                if (m?.Steps is null || m.Steps.Contains(null!) || MacroRules.Validate(m, macros) is not null) throw new JsonException("巨集內容無效");
            return macros;
        }
        catch (JsonException ex)
        {
            var backup = $"{path}.{DateTime.Now:yyyyMMddHHmmss}.bad";
            File.Copy(path, backup, overwrite: true);
            throw new InvalidDataException("巨集檔案格式錯誤，已另存備份：" + backup, ex);
        }
    }

    public void Save(ImmutableList<Macro> macros)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(macros, Options));
        File.Move(temp, path, overwrite: true);
    }
}
