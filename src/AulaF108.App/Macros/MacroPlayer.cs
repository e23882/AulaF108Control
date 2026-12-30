namespace AulaF108.Macros;

public interface IInput
{
    nint ForegroundWindow { get; }
    bool ModifiersDown { get; }
    void Send(MacroStep step);
}

public enum PlayResult { Completed, Stopped, WindowChanged, ModifiersHeld }

public sealed class MacroPlayer(IInput input)
{
    const int PollMs = 15, ModifierTimeoutMs = 2000, MinDelayMs = 5;

    /// <summary>只對觸發當下的視窗播放；視窗一換就中止，結束時一定放開所有按鍵。</summary>
    public async Task<PlayResult> PlayAsync(Macro macro, nint window, CancellationToken token)
    {
        var sent = new List<MacroStep>();
        try
        {
            // 等快捷鍵的 Ctrl / Alt 放開，否則會和巨集按鍵混在一起
            for (var waited = 0; input.ModifiersDown; waited += PollMs)
            {
                if (waited >= ModifierTimeoutMs) return PlayResult.ModifiersHeld;
                await Task.Delay(PollMs, token);
            }
            for (var round = 0; round < macro.Repeat; round++)
                foreach (var step in macro.Steps)
                {
                    await Task.Delay(Math.Max(step.DelayMs, MinDelayMs), token);
                    if (input.ForegroundWindow != window) return PlayResult.WindowChanged;
                    input.Send(step);
                    sent.Add(step);
                }
            return PlayResult.Completed;
        }
        catch (OperationCanceledException) { return PlayResult.Stopped; }
        finally { foreach (var release in Recording.Releases(sent)) input.Send(release); }
    }
}
