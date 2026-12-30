using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Input;

namespace AulaF108.Macros;

public sealed class NativeInput : IInput
{
    [StructLayout(LayoutKind.Explicit, Size = 40)]
    public struct KeyInput
    {
        [FieldOffset(0)] public int Type;
        [FieldOffset(8)] public ushort Vk;
        [FieldOffset(10)] public ushort Scan;
        [FieldOffset(12)] public uint Flags;
    }

    public nint ForegroundWindow => GetForegroundWindow();
    public bool ModifiersDown => new[] { 0x10, 0x11, 0x12, 0x5B, 0x5C }.Any(vk => GetAsyncKeyState(vk) < 0);

    public void Send(MacroStep step)
    {
        var flags = (step.Extended ? 1u : 0) | (step.Down ? 0 : 2u);
        KeyInput[] keys = [new() { Type = 1, Vk = (ushort)step.Vk, Scan = (ushort)step.Scan, Flags = flags }];
        if (SendInput(1, keys, Marshal.SizeOf<KeyInput>()) != 1) throw new IOException("Windows 拒絕送出按鍵，目標程式可能以系統管理員身分執行。");
    }

    /// <summary>前景程式名稱；無法判斷時為 null。</summary>
    public static string? ProcessOf(nint window)
    {
        if (window == 0 || GetWindowThreadProcessId(window, out var id) == 0) return null;
        try { using var p = Process.GetProcessById(id); return p.ProcessName; }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { return null; }
    }

    /// <summary>把視窗訊息還原成按鍵，處理輸入法與左右修飾鍵。</summary>
    public static (int Vk, int Scan, bool Extended) Decode(nint wParam, nint lParam)
    {
        var (vk, scan, extended) = ((int)wParam, (int)(lParam >> 16) & 0xFF, ((lParam >> 24) & 1) != 0);
        if (vk is 229 or >= 0x10 and <= 0x12)
        {
            var mapped = MapVirtualKey((uint)(scan | (extended ? 0xE000 : 0)), 3);
            if (mapped != 0) vk = (int)mapped;
        }
        return (vk, scan, extended);
    }

    public static Hotkey CurrentHotkey(int vk) => new(GetKeyState(0x11) < 0, GetKeyState(0x12) < 0, GetKeyState(0x10) < 0, vk);

    public static string NameOf(MacroStep step)
    {
        var text = new StringBuilder(64);
        return step.Scan != 0 && GetKeyNameText(step.Scan << 16 | (step.Extended ? 1 << 24 : 0), text, 64) > 0
            ? text.ToString() : KeyInterop.KeyFromVirtualKey(step.Vk).ToString();
    }

    public static string NameOf(Hotkey? hotkey)
    {
        if (hotkey is null) return "（未設定）";
        var scan = (int)MapVirtualKey((uint)hotkey.Vk, 4);
        var key = hotkey.Vk >= 0x7C ? KeyInterop.KeyFromVirtualKey(hotkey.Vk).ToString()
            : NameOf(new MacroStep(hotkey.Vk, scan & 0xFF, scan >> 8 == 0xE0, true, 0));
        return (hotkey.Ctrl ? "Ctrl+" : "") + (hotkey.Alt ? "Alt+" : "") + (hotkey.Shift ? "Shift+" : "") + key;
    }

    [DllImport("user32.dll")] static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(nint window, out int processId);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll")] static extern short GetKeyState(int vk);
    [DllImport("user32.dll", EntryPoint = "MapVirtualKeyW")] static extern uint MapVirtualKey(uint code, uint type);
    [DllImport("user32.dll", EntryPoint = "GetKeyNameTextW", CharSet = CharSet.Unicode)] static extern int GetKeyNameText(int lParam, StringBuilder text, int size);
    [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint count, KeyInput[] inputs, int size);
}
