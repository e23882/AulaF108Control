using System.Collections.Immutable;

namespace AulaF108.Macros;

/// <summary>把按鍵事件累積成巨集動作，略過長按造成的重複。</summary>
public sealed record Recording(ImmutableList<MacroStep> Steps, long LastMs)
{
    const int PrintScreen = 0x2C;

    public static Recording Start(long nowMs) => new([], nowMs);

    public Recording Add(int vk, int scan, bool extended, bool down, long nowMs)
    {
        if (Steps.Count >= MacroRules.MaxSteps - 1) return this;
        var held = Held(Steps).Any(s => s.Vk == vk);
        if (down && held) return this;
        var delay = Steps.IsEmpty ? 0 : (int)Math.Clamp(nowMs - LastMs, 0, MacroRules.MaxDelayMs);
        var step = new MacroStep(vk, scan, extended, down, delay);
        if (down || held) return new(Steps.Add(step), nowMs);
        // PrintScreen 只會收到放開事件，補上按下
        return vk == PrintScreen ? new(Steps.Add(step with { Down = true }).Add(step with { DelayMs = 0 }), nowMs) : this;
    }

    /// <summary>補上還沒放開的按鍵。</summary>
    public ImmutableList<MacroStep> Finish() => Steps.AddRange(Releases(Steps));

    public static IEnumerable<MacroStep> Releases(IEnumerable<MacroStep> sent) =>
        Held(sent).Reverse().Select(s => s with { Down = false, DelayMs = 0 });

    static ImmutableList<MacroStep> Held(IEnumerable<MacroStep> steps) =>
        steps.Aggregate(ImmutableList<MacroStep>.Empty, (held, s) =>
        {
            var rest = held.RemoveAll(h => h.Vk == s.Vk);
            return s.Down ? rest.Add(s) : rest;
        });
}
