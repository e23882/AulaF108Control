using System.IO;
using System.Runtime.InteropServices;
using AulaF108.Macros;
using Xunit;

namespace AulaF108.Tests;

// 使用假的輸入裝置，不會真的送出按鍵
public class MacroTests
{
    sealed class FakeInput : IInput
    {
        public List<MacroStep> Sent { get; } = [];
        public Action<int>? AfterSend;
        public nint ForegroundWindow { get; set; } = 1;
        public bool ModifiersDown { get; set; }
        public void Send(MacroStep step) { Sent.Add(step); AfterSend?.Invoke(Sent.Count); }
    }

    static MacroStep Key(int vk, bool down, int delay = 0) => new(vk, 30, false, down, delay);
    static Macro Sample => Macro.Create() with
    { Name = "測試", Hotkey = new(true, true, false, 0x31), Target = "notepad", Steps = [Key(0x41, true), Key(0x41, false)] };

    [Fact]
    public void Recording_skips_repeats_keeps_delay_and_releases_held()
    {
        var r = Recording.Start(0).Add(0xA0, 42, false, true, 500).Add(0xA0, 42, false, true, 530)
            .Add(0x41, 30, false, true, 600).Add(0x41, 30, false, false, 650).Add(0x42, 48, false, false, 660);
        Assert.Equal([(0xA0, true, 0), (0x41, true, 100), (0x41, false, 50), (0xA0, false, 0)],
            r.Finish().Select(s => (s.Vk, s.Down, s.DelayMs)));
    }

    [Fact]
    public void Recording_completes_print_screen() =>
        Assert.Equal([true, false], Recording.Start(0).Add(0x2C, 55, true, false, 10).Finish().Select(s => s.Down));

    [Theory]
    [InlineData(true, false, 0x41, true)]
    [InlineData(false, false, 0x7C, true)]   // F13
    [InlineData(false, false, 0xAD, true)]   // 靜音鍵
    [InlineData(false, false, 0x41, false)]
    [InlineData(false, false, 0x74, false)]  // F5
    [InlineData(true, false, 0xA2, false)]   // 只有 Ctrl
    [InlineData(true, true, 0x08, false)]    // 緊急停止鍵
    public void Hotkey_rules(bool ctrl, bool alt, int vk, bool ok) => Assert.Equal(ok, new Hotkey(ctrl, alt, false, vk).IsAllowed);

    [Fact]
    public void Validation_requires_target_steps_and_unique_hotkey()
    {
        var m = Sample;
        Assert.Null(MacroRules.Validate(m, [m]));
        Assert.NotNull(MacroRules.Validate(m with { Target = "" }, []));
        var onboardOnly = m with { Id = Guid.NewGuid(), Target = "", Hotkey = null };
        Assert.Null(MacroRules.Validate(onboardOnly, [m, onboardOnly with { Id = Guid.NewGuid() }]));
        Assert.NotNull(MacroRules.Validate(m with { Steps = [] }, []));
        Assert.NotNull(MacroRules.Validate(m with { Repeat = 101 }, []));
        Assert.Contains("測試", MacroRules.Validate(Sample, [m]));
        Assert.True(MacroRules.AppliesTo(m, "Notepad"));
        Assert.False(MacroRules.AppliesTo(m, "order"));
    }

    [Fact]
    public async Task Plays_all_repeats()
    {
        var input = new FakeInput();
        Assert.Equal(PlayResult.Completed, await new MacroPlayer(input).PlayAsync(Sample with { Repeat = 3 }, 1, default));
        Assert.Equal(6, input.Sent.Count);
    }

    [Fact]
    public async Task Aborts_on_window_change_and_releases_key()
    {
        var input = new FakeInput();
        input.AfterSend = _ => input.ForegroundWindow = 2;
        Assert.Equal(PlayResult.WindowChanged, await new MacroPlayer(input).PlayAsync(Sample, 1, default));
        Assert.Equal([true, false], input.Sent.Select(s => s.Down));
    }

    [Fact]
    public async Task Cancel_stops_and_releases_key()
    {
        var input = new FakeInput();
        using var cancel = new CancellationTokenSource();
        input.AfterSend = n => { if (n == 1) cancel.Cancel(); };
        var macro = Sample with { Steps = [Key(0x41, true), Key(0x41, false, 5000)] };
        Assert.Equal(PlayResult.Stopped, await new MacroPlayer(input).PlayAsync(macro, 1, cancel.Token));
        Assert.Equal([true, false], input.Sent.Select(s => s.Down));
    }

    [Fact]
    public async Task Does_not_send_while_modifiers_are_held()
    {
        var input = new FakeInput { ModifiersDown = true };
        Assert.Equal(PlayResult.ModifiersHeld, await new MacroPlayer(input).PlayAsync(Sample, 1, default));
        Assert.Empty(input.Sent);
    }

    [Fact]
    public void Store_round_trips_and_backs_up_corrupt_file()
    {
        var dir = Directory.CreateTempSubdirectory("aula-macro-").FullName;
        try
        {
            var path = Path.Combine(dir, "macros.json");
            var store = new MacroStore(path);
            Assert.Empty(store.Load());
            var m = Sample;
            store.Save([m]);
            var loaded = Assert.Single(store.Load());
            Assert.Equal((m.Id, m.Name, m.Hotkey, m.Target), (loaded.Id, loaded.Name, loaded.Hotkey, loaded.Target));
            Assert.Equal(m.Steps.ToList(), loaded.Steps.ToList());
            File.WriteAllText(path, "[{}]");
            Assert.Throws<InvalidDataException>(() => store.Load());
            Assert.Single(Directory.GetFiles(dir, "*.bad"));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Native_input_struct_matches_windows_size() => Assert.Equal(40, Marshal.SizeOf<NativeInput.KeyInput>());

    [Fact]
    public void Decodes_ime_and_right_side_keys()
    {
        Assert.Equal(0x41, NativeInput.Decode(229, 0x001E0001).Vk);
        Assert.Equal((0xA3, 0x1D, true), NativeInput.Decode(0x11, 0x011D0001));
    }

    // 只短暫註冊緊急停止鍵再釋放，不會送出按鍵
    [Fact]
    public void Runner_registers_stop_key_and_releases_it()
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try { for (var i = 0; i < 2; i++) new MacroRunner([]).Dispose(); }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        // 控制工具正開著並啟用巨集時，按鍵由它占用，屬於正常情況
        if (error is IOException && System.Diagnostics.Process.GetProcessesByName("AulaF108.App").Length > 0) return;
        Assert.Null(error);
    }
}
