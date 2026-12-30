using System.Collections.Immutable;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;

namespace AulaF108.Macros;

/// <summary>只在適用程式位於前景時註冊快捷鍵，其他時候按鍵完全不受影響。須在 UI 執行緒使用。</summary>
public sealed class MacroRunner : IDisposable
{
    const int WmHotkey = 0x312, StopId = 1, FirstId = 100;
    readonly IInput input = new NativeInput();
    readonly HwndSource source;
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(150) };
    ImmutableList<Macro> macros;
    ImmutableDictionary<int, Macro> active = ImmutableDictionary<int, Macro>.Empty;
    string? process;
    CancellationTokenSource? playing;
    Guid playingId;

    public event Action<string>? Message;

    public MacroRunner(ImmutableList<Macro> macros)
    {
        this.macros = macros;
        source = new HwndSource(new HwndSourceParameters("AulaF108.Macros") { ParentWindow = -3, WindowStyle = 0 });
        source.AddHook(OnMessage);
        if (!Register(StopId, MacroRules.Stop))
        {
            source.Dispose();
            throw new IOException("緊急停止鍵 Ctrl+Alt+Backspace 已被其他程式使用，巨集不會啟用。");
        }
        timer.Tick += (_, _) => Refresh(false);
        timer.Start();
    }

    public void Update(ImmutableList<Macro> next)
    {
        playing?.Cancel();
        macros = next;
        Refresh(true);
    }

    void Refresh(bool force)
    {
        var now = NativeInput.ProcessOf(input.ForegroundWindow);
        if (!force && now == process) return;
        process = now;
        Unregister();
        if (now is null || now == Path.GetFileNameWithoutExtension(Environment.ProcessPath)) return;
        var wanted = macros.Where(m => m.Hotkey is not null && MacroRules.AppliesTo(m, now)).Select((m, i) => (Id: FirstId + i, Macro: m)).ToList();
        active = wanted.Where(w => Register(w.Id, w.Macro.Hotkey!)).ToImmutableDictionary(w => w.Id, w => w.Macro);
        var failed = wanted.Where(w => !active.ContainsKey(w.Id)).Select(w => w.Macro.Name).ToList();
        if (failed.Count > 0) Message?.Invoke("快捷鍵已被其他程式使用，無法觸發：" + string.Join("、", failed));
    }

    bool Register(int id, Hotkey key)
    {
        const uint noRepeat = 0x4000;
        return RegisterHotKey(source.Handle, id, noRepeat | (key.Alt ? 1u : 0) | (key.Ctrl ? 2u : 0) | (key.Shift ? 4u : 0), (uint)key.Vk);
    }

    void Unregister()
    {
        foreach (var id in active.Keys) UnregisterHotKey(source.Handle, id);
        active = active.Clear();
    }

    nint OnMessage(nint window, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message != WmHotkey) return 0;
        handled = true;
        if ((int)wParam == StopId) playing?.Cancel();
        else if (active.TryGetValue((int)wParam, out var macro)) Trigger(macro);
        return 0;
    }

    async void Trigger(Macro macro)
    {
        if (playing is not null)
        {
            if (playingId == macro.Id) playing.Cancel(); // 再按一次同一個快捷鍵就停止
            return;
        }
        var window = input.ForegroundWindow;
        // 前景可能剛切換，計時器還沒更新，所以觸發時再確認一次
        if (NativeInput.ProcessOf(window) is not { } name || !MacroRules.AppliesTo(macro, name)) return;
        using var cancel = new CancellationTokenSource();
        (playing, playingId) = (cancel, macro.Id);
        try
        {
            Message?.Invoke($"正在執行「{macro.Name}」…");
            var result = await new MacroPlayer(input).PlayAsync(macro, window, cancel.Token);
            Message?.Invoke($"「{macro.Name}」" + result switch
            {
                PlayResult.Completed => "執行完成。",
                PlayResult.Stopped => "已停止。",
                PlayResult.WindowChanged => "已中止，因為切換了視窗。",
                _ => "未執行，因為 Ctrl、Alt、Shift 或 Win 一直按著。",
            });
        }
        catch (Exception ex) { Message?.Invoke($"「{macro.Name}」執行失敗：{ex.Message}"); }
        finally { playing = null; }
    }

    public void Dispose()
    {
        timer.Stop();
        playing?.Cancel();
        Unregister();
        UnregisterHotKey(source.Handle, StopId);
        source.Dispose();
    }

    [DllImport("user32.dll", SetLastError = true)] static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint vk);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(nint window, int id);
}
