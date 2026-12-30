using System.Buffers.Binary;
using System.Collections.Immutable;
using System.IO;
using System.Text;
using AulaF108.Macros;

namespace AulaF108.Onboard;

/// <summary>鍵盤裡的一個巨集，Raw 保留原始資料，未修改的巨集會原樣寫回。</summary>
public sealed record OnboardMacro(string Name, ImmutableArray<byte> Raw)
{
    const int EventSize = 4, MaxNameChars = 20, MinDelayMs = 10;

    public int EventCount => (Raw.Length - 1 - Raw[0]) / EventSize;

    public static OnboardMacro Parse(ReadOnlySpan<byte> raw)
    {
        if (raw.Length < 1 || raw[0] % 2 != 0 || raw.Length < 1 + raw[0] || (raw.Length - 1 - raw[0]) % EventSize != 0)
            throw new InvalidDataException("鍵盤裡的巨集格式無法辨識。");
        return new(Encoding.Unicode.GetString(raw.Slice(1, raw[0])), [.. raw]);
    }

    public static OnboardMacro From(Macro macro)
    {
        var name = macro.Name.Length > MaxNameChars ? macro.Name[..MaxNameChars] : macro.Name;
        var bytes = ImmutableArray.CreateBuilder<byte>();
        bytes.Add((byte)(name.Length * 2));
        bytes.AddRange(Encoding.Unicode.GetBytes(name));
        foreach (var step in macro.Steps)
        {
            var usage = HidUsage.Of(step) ?? throw new InvalidDataException($"「{NativeInput.NameOf(step)}」無法存進鍵盤，請刪除這個動作。");
            var kind = usage is >= 0xE0 and <= 0xE7 ? 1 : 0;
            var delay = Math.Clamp(step.DelayMs, MinDelayMs, 0xFFFFF);
            bytes.AddRange((byte)((step.Down ? 0 : 0x80) | kind << 4 | delay >> 16), (byte)(delay >> 8), (byte)delay, usage);
        }
        return new(name, bytes.ToImmutable());
    }
}

/// <summary>巨集區：開頭是目錄，每筆為位移與長度，後面接內容。</summary>
public static class MacroArea
{
    public const int Capacity = 0x1000, MaxMacros = 30;
    /// <summary>有資料指出位移 126～127 是保留區，因此內容一律從 128 開始。</summary>
    const int DataStart = 128;

    public static ImmutableList<OnboardMacro> Parse(ReadOnlySpan<byte> area)
    {
        if (area.Length != Capacity) throw new InvalidDataException("巨集區長度不正確。");
        if (area.IndexOfAnyExcept((byte)0) < 0 || area.IndexOfAnyExcept((byte)0xFF) < 0) return [];
        // 目錄沒有記錄筆數，由最前面的內容位置與空白記錄判斷結尾
        var result = ImmutableList.CreateBuilder<OnboardMacro>();
        for (int at = 0, end = Capacity; at + 4 <= end; at += 4)
        {
            int offset = BinaryPrimitives.ReadUInt16LittleEndian(area[at..]), size = BinaryPrimitives.ReadUInt16LittleEndian(area[(at + 2)..]);
            if (offset == 0 && size == 0) break;
            if (size == 0 || offset < at + 4 || offset + size > Capacity) throw new InvalidDataException("鍵盤的巨集目錄無法辨識。");
            result.Add(OnboardMacro.Parse(area.Slice(offset, size)));
            end = Math.Min(end, offset);
        }
        return result.ToImmutable();
    }

    public static byte[] Build(IReadOnlyList<OnboardMacro> macros)
    {
        if (macros.Count > MaxMacros) throw new InvalidDataException($"鍵盤最多存 {MaxMacros} 個巨集。");
        var area = new byte[Capacity];
        var offset = DataStart;
        for (var i = 0; i < macros.Count; i++)
        {
            var raw = macros[i].Raw;
            if (offset + raw.Length > Capacity) throw new InvalidDataException("鍵盤的巨集空間不足，請縮短或移除其他巨集。");
            BinaryPrimitives.WriteUInt16LittleEndian(area.AsSpan(i * 4), (ushort)offset);
            BinaryPrimitives.WriteUInt16LittleEndian(area.AsSpan(i * 4 + 2), (ushort)raw.Length);
            raw.CopyTo(area, offset);
            offset += raw.Length;
        }
        return area;
    }
}
