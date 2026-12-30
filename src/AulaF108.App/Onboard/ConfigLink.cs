using System.IO;

namespace AulaF108.Onboard;

public interface IConfigTransport : IDisposable
{
    void Send(byte[] packet);
    byte[] Receive();
}

/// <summary>讀寫鍵盤設定的封包。只開放按鍵表、燈光設定、巨集與自訂顏色。</summary>
public sealed class ConfigLink(IConfigTransport transport, int delayMs = 20)
{
    const int Chunk = 512, Header = 8, PacketSize = 520;
    public const byte Keys = 3, Light = 4, Macros = 5, Colors = 6;

    static byte[] Frame(int command, int sub, int total, int index, int length)
    {
        var p = new byte[PacketSize];
        (p[0], p[1], p[2], p[4], p[5], p[6], p[7]) = (6, (byte)command, (byte)sub, (byte)total, (byte)index, (byte)length, (byte)(length >> 8));
        return p;
    }

    static void Check(byte block) { if (block is not (Keys or Light or Macros or Colors)) throw new ArgumentOutOfRangeException(nameof(block)); }
    void Wait(int factor = 1) { if (delayMs > 0) Thread.Sleep(delayMs * factor); }

    /// <summary>讀兩次，內容一致才採用。</summary>
    public byte[] Read(byte block, int sub, int length)
    {
        Check(block);
        var first = ReadOnce(block, sub, length);
        return first.AsSpan().SequenceEqual(ReadOnce(block, sub, length)) ? first : throw new IOException("兩次讀取的結果不同，請重新插拔鍵盤後再試。");
    }

    byte[] ReadOnce(byte block, int sub, int length)
    {
        var result = new byte[length];
        var total = (length + Chunk - 1) / Chunk;
        for (var i = 0; i < total; i++)
        {
            var size = Math.Min(Chunk, length - i * Chunk);
            Wait();
            transport.Send(Frame(block | 0x80, sub, total, i, size));
            Wait(2);
            var reply = transport.Receive();
            if (reply.Length != PacketSize || reply[0] != 6 || reply[1] != (block | 0x80)) throw new IOException("鍵盤的回應不符合預期。");
            Array.Copy(reply, Header, result, i * Chunk, size);
        }
        return result;
    }

    public void Write(byte block, int sub, byte[] data)
    {
        Check(block);
        var total = (data.Length + Chunk - 1) / Chunk;
        for (var i = 0; i < total; i++)
        {
            var size = Math.Min(Chunk, data.Length - i * Chunk);
            var packet = Frame(block, sub, total, i, size);
            Array.Copy(data, i * Chunk, packet, Header, size);
            Wait();
            transport.Send(packet);
        }
        Wait(10); // 原廠等 50 ms，這裡多留時間讓快閃記憶體寫完
    }
}
