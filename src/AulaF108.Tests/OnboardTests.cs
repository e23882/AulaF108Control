using System.IO;
using AulaF108.Hardware;
using AulaF108.Macros;
using AulaF108.Onboard;
using Xunit;

namespace AulaF108.Tests;

// 全部使用模擬鍵盤，不會碰到真實硬體
public sealed class OnboardTests : IDisposable
{
    readonly string root = Directory.CreateTempSubdirectory("aula-onboard-").FullName;
    readonly FakeVendor vendor = new();
    readonly FakeBoard board = new();
    OnboardService Service => new(() => board, vendor, root, 0);

    public void Dispose() => Directory.Delete(root, true);

    sealed class FakeVendor : IVendorDriver
    {
        public int Paused, Resumed;
        public bool Pause() { Paused++; return true; }
        public void Resume() => Resumed++;
    }

    internal sealed class FakeBoard : IConfigTransport
    {
        public readonly byte[][] Layers = [NewLayer(), NewLayer()];
        public readonly byte[] Area = new byte[4096];
        public readonly List<byte[]> Writes = [];
        public Action<byte[]>? AfterWrite;
        byte[] reply = new byte[520];

        static byte[] NewLayer()
        {
            var layer = new byte[512];
            foreach (var key in MacroKey.All) BitConverter.GetBytes(key.DefaultCode).CopyTo(layer, key.Led * 4);
            (layer[510], layer[511]) = (0x5A, 0xA5);
            return layer;
        }

        public void Send(byte[] p)
        {
            Assert.Equal((520, 6, 0), (p.Length, p[0], p[3]));
            var block = (p[1] & 0x7F) == 3 ? Layers[p[2]] : (p[1] & 0x7F) == 5 ? Area : throw new InvalidOperationException("不允許的指令");
            var (at, size) = (p[5] * 512, p[6] | p[7] << 8);
            Assert.True(p[5] < p[4]);
            if (p[1] >= 0x80)
            {
                reply = new byte[520];
                p.AsSpan(0, 8).CopyTo(reply);
                block.AsSpan(at, size).CopyTo(reply.AsSpan(8));
                return;
            }
            Writes.Add(p);
            p.AsSpan(8, size).CopyTo(block.AsSpan(at));
            AfterWrite?.Invoke(p);
        }

        public byte[] Receive() => reply;
        public void Dispose() { }
    }

    static MacroKey Key(string name) => MacroKey.All.Single(k => k.Name == name);
    static Macro Abc(string name = "abc") => Macro.Create() with
    {
        Name = name,
        Steps = [new(0xA0, 0x2A, false, true, 0), new(0x41, 0x1E, false, true, 300), new(0x41, 0x1E, false, false, 20), new(0xA0, 0x2A, false, false, 70000)],
    };

    [Fact]
    public void Encodes_events_like_vendor()
    {
        var m = OnboardMacro.From(Abc("A"));
        Assert.Equal([2, 0x41, 0, 0x10, 0, 10, 0xE1, 0, 1, 0x2C, 4, 0x80, 0, 20, 4, 0x91, 0x11, 0x70, 0xE1], m.Raw.ToArray());
        Assert.Equal(("A", 4), (OnboardMacro.Parse(m.Raw.AsSpan()).Name, m.EventCount));
    }

    [Fact]
    public void Rejects_unsupported_key() => Assert.Throws<InvalidDataException>(() =>
        OnboardMacro.From(Abc() with { Steps = [new(0xAD, 0x20, true, true, 0)] }));

    [Fact]
    public void Scan_codes_match_every_typing_key_on_measured_map()
    {
        // 實測的 Windows 掃描碼應能全部轉成 HID 代碼，且不重複；M1 是多媒體鍵所以除外
        var scans = File.ReadAllLines("led-map.csv").Skip(1).Select(l => int.Parse(l.Split(',')[1])).Where(s => s is >= 0 and not 256).ToList();
        var usages = scans.Select(s => HidUsage.Of(new MacroStep(1, s & 0xFF, s > 0xFF, true, 0))).ToList();
        Assert.DoesNotContain(null, usages);
        Assert.Equal(103, usages.Distinct().Count());
    }

    [Fact]
    public void Area_round_trips_and_avoids_reserved_bytes()
    {
        var macros = new[] { OnboardMacro.From(Abc("一")), OnboardMacro.From(Abc("二")) };
        var area = MacroArea.Build(macros);
        Assert.Equal([128, 0], area[..2]);
        Assert.Equal([0, 0], area[126..128]);
        Assert.Equal(["一", "二"], MacroArea.Parse(area).Select(m => m.Name));
        Assert.Empty(MacroArea.Parse(new byte[4096]));
        var big = Abc() with { Steps = [.. Enumerable.Repeat(Abc().Steps[1], 1000)] };
        Assert.Throws<InvalidDataException>(() => MacroArea.Build([OnboardMacro.From(big)]));
        area[2] = 0xFF; area[3] = 0xFF;
        Assert.Throws<InvalidDataException>(() => MacroArea.Parse(area));
    }

    [Fact]
    public async Task Writes_macro_and_changes_only_the_chosen_key()
    {
        var before = board.Layers[0].ToArray();
        var state = await Service.ApplyAsync(s => s.Assign(Key("Pause"), OnboardMacro.From(Abc()), 2));
        Assert.Equal("abc", state.MacroOn(Key("Pause"))!.Name);
        Assert.Equal([3, 1, 2, 0], board.Layers[0][(96 * 4)..(96 * 4 + 4)]);
        Assert.All(Enumerable.Range(0, 512).Where(i => i / 4 != 96), i => Assert.Equal(before[i], board.Layers[0][i]));
        Assert.Equal([5, 3], board.Writes.Select(w => (int)w[1])); // 巨集先寫，按鍵後寫；沒變的 Fn 層不寫
        Assert.Equal((1, 1), (vendor.Paused, vendor.Resumed));
        Assert.Single(Directory.GetDirectories(root));
    }

    [Fact]
    public async Task Clearing_a_key_erases_macro_and_keeps_others()
    {
        await Service.ApplyAsync(s => s.Assign(Key("M2"), OnboardMacro.From(Abc("舊") with { Steps = [.. Enumerable.Repeat(Abc().Steps[1], 300)] }), 1)
            .Assign(Key("Pause"), OnboardMacro.From(Abc("新")), 1));
        var state = await Service.ApplyAsync(s => s.Clear(Key("M2")));
        Assert.Null(state.MacroOn(Key("M2")));
        Assert.Equal("新", state.MacroOn(Key("Pause"))!.Name);
        Assert.Equal(BitConverter.GetBytes(Key("M2").DefaultCode), board.Layers[0][(108 * 4)..(108 * 4 + 4)]);
        Assert.Equal(MacroArea.Build(state.Macros), board.Area); // 沒有殘留
    }

    [Fact]
    public async Task Rolls_back_when_verification_fails()
    {
        await Service.ApplyAsync(s => s.Assign(Key("M2"), OnboardMacro.From(Abc("原")), 1));
        var (keys, area) = (board.Layers[0].ToArray(), board.Area.ToArray());
        var broken = false;
        board.AfterWrite = p => { if (p[1] == 3 && !broken) { broken = true; board.Layers[0][0] ^= 1; } };
        var error = await Assert.ThrowsAsync<IOException>(() => Service.ApplyAsync(s => s.Assign(Key("Pause"), OnboardMacro.From(Abc()), 1)));
        Assert.Contains("已自動復原", error.Message);
        Assert.Equal(keys, board.Layers[0]);
        Assert.Equal(area, board.Area);
        Assert.Equal(vendor.Paused, vendor.Resumed);
    }

    [Fact]
    public async Task Refuses_to_write_when_current_data_is_unknown()
    {
        board.Layers[0][511] = 0;
        await Assert.ThrowsAsync<InvalidDataException>(() => Service.ApplyAsync(s => s.Assign(Key("Pause"), OnboardMacro.From(Abc()), 1)));
        Assert.Empty(board.Writes);
    }

    [Fact]
    public async Task Restores_backup_exactly()
    {
        var (keys, area) = (board.Layers[0].ToArray(), board.Area.ToArray());
        await Service.ApplyAsync(s => s.Assign(Key("F12"), OnboardMacro.From(Abc()), 1));
        await Service.RestoreAsync(Directory.GetDirectories(root).Single());
        Assert.Equal(keys, board.Layers[0]);
        Assert.Equal(area, board.Area);
    }

    // 用本機的真實備份驗證；內容可能含敏感資料，因此只檢查結構，失敗訊息也不含內容
    [Fact]
    public async Task Real_backup_parses_and_existing_macro_is_preserved()
    {
        var folder = Environment.GetEnvironmentVariable("AULA_BACKUP");
        if (string.IsNullOrEmpty(folder)) return;
        for (var i = 0; i < 2; i++) File.ReadAllBytes(Path.Combine(folder, $"keys-layer{i}.bin")).CopyTo(board.Layers[i], 0);
        File.ReadAllBytes(Path.Combine(folder, "macro.bin")).CopyTo(board.Area, 0);
        var fn = board.Layers[1].ToArray();

        var before = await Service.ReadAsync();
        Assert.True(before.Macros.Count == 1);
        var original = before.MacroOn(Key("M2"))!;
        Assert.True(original.EventCount == 22);
        Assert.True(MacroKey.All.Where(k => k.Name != "M2").All(k => before.Layers[0][k.Led] == k.DefaultCode), "預設按鍵代碼不符");

        var after = await Service.ApplyAsync(s => s.Assign(Key("Pause"), OnboardMacro.From(Abc()), 1));
        Assert.True(after.MacroOn(Key("M2"))!.Raw.SequenceEqual(original.Raw), "原有巨集被改動");
        Assert.True(fn.SequenceEqual(board.Layers[1]), "Fn 層被改動");
    }
}
