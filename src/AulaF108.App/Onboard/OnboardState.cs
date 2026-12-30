using System.Collections.Immutable;
using System.IO;
using AulaF108.Core;

namespace AulaF108.Onboard;

/// <summary>可以設成巨集的按鍵與它的原廠功能；打字鍵與修飾鍵不開放，避免鍵盤無法正常使用。</summary>
public sealed record MacroKey(int Led, string Name, uint DefaultCode)
{
    public override string ToString() => Name;

    public static ImmutableList<MacroKey> All { get; } = Build();

    static ImmutableList<MacroKey> Build()
    {
        (int Led, uint Code)[] keys =
        [
            // M2 的原廠功能由相鄰按鍵推測為靜音
            (102, 0x92010002), (108, 0xE2000002), (114, 0xEA000002), (120, 0xE9000002),
            .. Enumerable.Range(0, 12).Select(i => (12 + i * 6, Usage(0x3A + i))),
            (84, Usage(0x46)), (90, Usage(0x47)), (96, Usage(0x48)), (85, Usage(0x49)), (91, Usage(0x4A)), (97, Usage(0x4B)),
            (86, Usage(0x4C)), (92, Usage(0x4D)), (98, Usage(0x4E)), (65, Usage(0x65)),
        ];
        return [.. keys.Select(k => new MacroKey(k.Led, KeyLayout.Keys.Single(x => x.Id == k.Led).Label, k.Code))];
    }

    static uint Usage(int hid) => (uint)hid << 24;
}

/// <summary>鍵盤目前的按鍵表與巨集。所有修改都傳回新物件。</summary>
public sealed record OnboardState(ImmutableArray<ImmutableArray<uint>> Layers, ImmutableList<OnboardMacro> Macros)
{
    public const int LayerCount = 2, LayerSize = 512;
    const int Slots = LayerSize / 4;
    const uint Trailer = 0xA55A0000;

    public static OnboardState Parse(IReadOnlyList<byte[]> layers, byte[] macroArea)
    {
        var tables = layers.Select(ParseLayer).ToImmutableArray();
        if (tables.Length != LayerCount) throw new InvalidDataException("按鍵表層數不正確。");
        var state = new OnboardState(tables, MacroArea.Parse(macroArea));
        if (tables.SelectMany(t => t).Any(c => IndexOf(c) >= state.Macros.Count)) throw new InvalidDataException("有按鍵指向不存在的巨集。");
        return state;
    }

    static ImmutableArray<uint> ParseLayer(byte[] bytes)
    {
        if (bytes.Length != LayerSize) throw new InvalidDataException("按鍵表長度不正確。");
        var codes = Enumerable.Range(0, Slots).Select(i => BitConverter.ToUInt32(bytes, i * 4)).ToImmutableArray();
        return codes[^1] == Trailer ? codes : throw new InvalidDataException("按鍵表的檢查碼不正確。");
    }

    public byte[] LayerBytes(int layer) => [.. Layers[layer].SelectMany(BitConverter.GetBytes)];

    // [03, 模式 1 = 執行指定次數, 次數, 巨集索引]
    static uint Code(int index, int repeat) => (uint)(index << 24 | repeat << 16 | 1 << 8 | 3);
    static int IndexOf(uint code) => (code & 0xFF) == 3 ? (int)(code >> 24) : -1;

    public OnboardMacro? MacroOn(MacroKey key) => IndexOf(Layers[0][key.Led]) is >= 0 and var i ? Macros[i] : null;

    public OnboardState Assign(MacroKey key, OnboardMacro macro, int repeat)
    {
        if (repeat is < 1 or > 100) throw new InvalidDataException("重複次數須為 1 到 100。");
        var cleared = Clear(key);
        var next = cleared with { Macros = cleared.Macros.Add(macro) };
        return next.WithKey(key.Led, Code(next.Macros.Count - 1, repeat));
    }

    /// <summary>按鍵恢復原廠功能；巨集沒有其他按鍵使用時一併移除。</summary>
    public OnboardState Clear(MacroKey key)
    {
        var index = IndexOf(Layers[0][key.Led]);
        if (index < 0) return this;
        var next = WithKey(key.Led, key.DefaultCode);
        if (next.Layers.Any(t => t.Any(c => IndexOf(c) == index))) return next;
        // 後面的巨集往前移，指向它們的按鍵要一起更新
        return new([.. next.Layers.Select(t => t.Select(c => IndexOf(c) > index ? c - (1u << 24) : c).ToImmutableArray())], next.Macros.RemoveAt(index));
    }

    OnboardState WithKey(int led, uint code) => this with { Layers = Layers.SetItem(0, Layers[0].SetItem(led, code)) };
}
