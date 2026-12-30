using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using AulaF108.Core;

namespace AulaF108.Hardware;

/// <summary>
/// 得知 AULA F108 哪顆鍵被按下或放開，供由程式播放的燈效使用。使用 Windows 原始輸入，不是全域鍵盤 hook，不會攔截或延遲按鍵；
/// 只看這把鍵盤的實體按鍵，只傳出按鍵位置，不保存內容。須在 UI 執行緒建立與釋放。
/// </summary>
public sealed class KeyWatcher : IDisposable
{
    const int WmInput = 0xFF, InputSink = 0x100, Remove = 1, ReadInput = 0x10000003, DeviceName = 0x20000007;
    const int TypeKeyboard = 1, TypeHid = 2, KeyUp = 1, E0 = 2, E1 = 4;
    static readonly int HeaderSize = 8 + nint.Size * 2;
    static readonly (ushort Page, ushort Usage)[] Sources = [(1, 6), (0x0C, 1)]; // 鍵盤、多媒體鍵

    readonly Action<KeySpot, bool> changed;
    readonly HwndSource source;
    readonly Dictionary<nint, bool> devices = [];
    readonly HashSet<int> held = [];

    /// <param name="changed">第二個參數為 true 表示按下，false 表示放開。</param>
    public KeyWatcher(Action<KeySpot, bool> changed)
    {
        this.changed = changed;
        source = new HwndSource(new HwndSourceParameters("AulaF108.Keys") { ParentWindow = -3, WindowStyle = 0 });
        source.AddHook(OnMessage);
        if (Register(InputSink, source.Handle)) return;
        var error = new Win32Exception(Marshal.GetLastPInvokeError());
        source.Dispose();
        throw error;
    }

    static bool Register(int flags, nint window)
    {
        var list = Sources.Select(s => new RawDevice { Page = s.Page, Usage = s.Usage, Flags = flags, Window = window }).ToArray();
        return RegisterRawInputDevices(list, list.Length, Marshal.SizeOf<RawDevice>());
    }

    nint OnMessage(nint window, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message != WmInput) return 0;
        var size = 0;
        if (GetRawInputData(lParam, ReadInput, null, ref size, HeaderSize) != 0 || size <= HeaderSize) return 0;
        var data = new byte[size];
        if (GetRawInputData(lParam, ReadInput, data, ref size, HeaderSize) != data.Length) return 0;
        if (IsAula((nint)BitConverter.ToInt64(data, 8))) Read(data);
        return 0; // 不設 handled：系統需要收尾清除這則訊息
    }

    void Read(byte[] data)
    {
        var type = BitConverter.ToInt32(data, 0);
        if (type == TypeKeyboard)
        {
            int scan = BitConverter.ToUInt16(data, HeaderSize), flags = BitConverter.ToUInt16(data, HeaderSize + 2), vk = BitConverter.ToUInt16(data, HeaderSize + 6);
            if (KeyScan.Find(scan, (flags & E0) != 0, (flags & E1) != 0, vk) is not { } key) return;
            // 按住不放會一直重複，只算第一次
            if ((flags & KeyUp) != 0) { if (held.Remove(key.Id)) changed(key, false); }
            else if (held.Add(key.Id)) changed(key, true);
        }
        // 多媒體鍵：[報告編號, 代碼低, 代碼高]，放開時代碼為 0
        else if (type == TypeHid && data.Length >= HeaderSize + 11
            && KeyScan.FindMedia(BitConverter.ToUInt16(data, HeaderSize + 9)) is { } media)
        {
            changed(media, true);
            changed(media, false); // 放開時沒有說明是哪顆鍵，視為按一下
        }
    }

    // 程式送出的按鍵沒有裝置代碼，會被排除
    bool IsAula(nint device)
    {
        if (device == 0) return false;
        if (devices.TryGetValue(device, out var known)) return known;
        var length = 0;
        GetRawInputDeviceInfo(device, DeviceName, null, ref length);
        var name = new char[length];
        var ok = length > 0 && GetRawInputDeviceInfo(device, DeviceName, name, ref length) > 0
            && new string(name).Contains("vid_258a&pid_010c", StringComparison.OrdinalIgnoreCase);
        return devices[device] = ok;
    }

    public void Dispose()
    {
        Register(Remove, 0);
        source.Dispose();
    }

    [StructLayout(LayoutKind.Sequential)]
    struct RawDevice { public ushort Page, Usage; public int Flags; public nint Window; }

    [DllImport("user32.dll", SetLastError = true)] static extern bool RegisterRawInputDevices(RawDevice[] devices, int count, int size);
    [DllImport("user32.dll")] static extern int GetRawInputData(nint input, int command, byte[]? data, ref int size, int headerSize);
    [DllImport("user32.dll", EntryPoint = "GetRawInputDeviceInfoW", CharSet = CharSet.Unicode)]
    static extern int GetRawInputDeviceInfo(nint device, int command, [Out] char[]? data, ref int size);
}
