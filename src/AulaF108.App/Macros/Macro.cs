using System.Collections.Immutable;

namespace AulaF108.Macros;

/// <summary>一個按鍵動作；DelayMs 是送出前的等待時間。</summary>
public sealed record MacroStep(int Vk, int Scan, bool Extended, bool Down, int DelayMs);

public sealed record Hotkey(bool Ctrl, bool Alt, bool Shift, int Vk)
{
    /// <summary>只允許不影響平常打字與功能鍵的組合。</summary>
    public bool IsAllowed => Vk is > 0 and < 255 && !IsModifier(Vk) && this != MacroRules.Stop
        && (Ctrl || Alt || Vk is >= 0x7C and <= 0x87 or >= 0xA6 and <= 0xB7);

    public static bool IsModifier(int vk) => vk is >= 0x10 and <= 0x12 or 0x5B or 0x5C or >= 0xA0 and <= 0xA5;
}

public sealed record Macro(Guid Id, string Name, Hotkey? Hotkey, string Target, int Repeat, ImmutableList<MacroStep> Steps)
{
    public static Macro Create() => new(Guid.NewGuid(), "新巨集", null, "", 1, []);
    public override string ToString() => Name;
}

public static class MacroRules
{
    public const string AnyProgram = "*";
    public const int MaxDelayMs = 10_000, MaxSteps = 1000, MaxRepeat = 100;
    /// <summary>緊急停止：Ctrl+Alt+Backspace。</summary>
    public static readonly Hotkey Stop = new(true, true, false, 0x08);

    /// <summary>傳回錯誤說明；沒有問題時為 null。</summary>
    public static string? Validate(Macro macro, IEnumerable<Macro> all)
    {
        if (string.IsNullOrWhiteSpace(macro.Name) || macro.Name.Length > 60) return "名稱須為 1 到 60 個字。";
        if (macro.Hotkey is { IsAllowed: false }) return "快捷鍵須包含 Ctrl 或 Alt，或使用 F13 到 F24、多媒體鍵；Ctrl+Alt+Backspace 保留給緊急停止。";
        if (macro.Hotkey is not null && string.IsNullOrWhiteSpace(macro.Target)) return "請選擇適用程式。";
        if (macro.Repeat is < 1 or > MaxRepeat) return $"重複次數須為 1 到 {MaxRepeat}。";
        if (macro.Steps.Count is 0 or > MaxSteps) return $"請先錄製按鍵（最多 {MaxSteps} 個動作）。";
        if (macro.Steps.Any(s => s.Vk is < 1 or > 254 || s.Scan is < 0 or > 255 || s.DelayMs is < 0 or > MaxDelayMs))
            return $"按鍵內容無效，或延遲不在 0 到 {MaxDelayMs} 毫秒之間。";
        var other = all.FirstOrDefault(m => m.Id != macro.Id && m.Hotkey is not null && m.Hotkey == macro.Hotkey);
        return other is null ? null : $"快捷鍵已被「{other.Name}」使用。";
    }

    public static bool AppliesTo(Macro macro, string process) =>
        macro.Target == AnyProgram || string.Equals(macro.Target, process, StringComparison.OrdinalIgnoreCase);

    public static ImmutableList<MacroStep> WithDelay(IEnumerable<MacroStep> steps, int delayMs) =>
        [.. steps.Select(s => s with { DelayMs = Math.Clamp(delayMs, 0, MaxDelayMs) })];
}
