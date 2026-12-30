using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using AulaF108.Core;
using AulaF108.Onboard;
using Microsoft.Win32.SafeHandles;

namespace AulaF108.Hardware;

public interface IKeyboard : IDisposable
{
    void Send(byte[] packet);
}

public sealed class HidKeyboard : IKeyboard, IConfigTransport
{
    const string DeviceId = "hid#vid_258a&pid_010c&mi_01&col06#";
    static readonly Guid HidInterface = new("4d1e55b2-f16f-11cf-88cb-001111000030");
    readonly SafeFileHandle handle;

    HidKeyboard(SafeFileHandle handle) => this.handle = handle;

    public static HidKeyboard Open()
    {
        var paths = FindPaths();
        if (paths.Count != 1)
            throw new IOException(paths.Count == 0 ? "找不到 AULA F108，請確認已用 USB 線連接。" : "找到多把 AULA F108，請只保留一把。");

        var handle = CreateFile(paths[0], 0xC0000000, 3, 0, 3, 0, 0);
        if (handle.IsInvalid)
        {
            var error = new Win32Exception(Marshal.GetLastPInvokeError());
            handle.Dispose();
            throw new IOException("無法開啟鍵盤：" + error.Message, error);
        }
        var keyboard = new HidKeyboard(handle);
        try { keyboard.VerifyModel(); return keyboard; }
        catch { keyboard.Dispose(); throw; }
    }

    void VerifyModel()
    {
        Send(Protocol.ModelQuery());
        Thread.Sleep(50);
        if (!Protocol.IsExpectedModel(Receive()))
            throw new IOException("鍵盤型號不符，為了安全不會傳送燈光指令。");
    }

    public void Send(byte[] packet)
    {
        if (!HidD_SetFeature(handle, packet, packet.Length))
            throw new IOException("鍵盤沒有回應：" + new Win32Exception(Marshal.GetLastPInvokeError()).Message);
    }

    public byte[] Receive()
    {
        var reply = Protocol.ReplyBuffer();
        if (!HidD_GetFeature(handle, reply, reply.Length))
            throw new IOException("讀取鍵盤失敗：" + new Win32Exception(Marshal.GetLastPInvokeError()).Message);
        return reply;
    }

    public void Dispose() => handle.Dispose();

    static List<string> FindPaths()
    {
        var guid = HidInterface;
        if (CM_Get_Device_Interface_List_Size(out var length, ref guid, null, 0) != 0) throw new IOException("無法列出 HID 裝置。");
        var buffer = new char[length];
        if (CM_Get_Device_Interface_List(ref guid, null, buffer, length, 0) != 0) throw new IOException("無法列出 HID 裝置。");
        return [.. new string(buffer).Split('\0').Where(p => p.Contains(DeviceId, StringComparison.OrdinalIgnoreCase))];
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern SafeFileHandle CreateFile(string name, uint access, int share, nint security, int mode, int flags, nint template);
    [DllImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.U1)]
    static extern bool HidD_SetFeature(SafeFileHandle handle, byte[] buffer, int length);
    [DllImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.U1)]
    static extern bool HidD_GetFeature(SafeFileHandle handle, [In, Out] byte[] buffer, int length);
    [DllImport("cfgmgr32.dll", EntryPoint = "CM_Get_Device_Interface_List_SizeW", CharSet = CharSet.Unicode)]
    static extern int CM_Get_Device_Interface_List_Size(out int length, ref Guid guid, string? deviceId, int flags);
    [DllImport("cfgmgr32.dll", EntryPoint = "CM_Get_Device_Interface_ListW", CharSet = CharSet.Unicode)]
    static extern int CM_Get_Device_Interface_List(ref Guid guid, string? deviceId, [Out] char[] buffer, int length, int flags);
}
