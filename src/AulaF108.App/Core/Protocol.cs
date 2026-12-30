namespace AulaF108.Core;

/// <summary>AULA F108（258A:010C）的封包。只有型號查詢與直接控色，兩者都已實測，不寫入鍵盤設定。</summary>
public static class Protocol
{
    public const int PacketSize = 520;
    public const int LedCount = 126;
    public const byte Model = 0xBA;
    const byte ReportId = 6;
    const int HeaderSize = 8;

    public static byte[] ModelQuery()
    {
        var p = new byte[PacketSize];
        p[0] = ReportId; p[1] = 0x82; p[2] = 1; p[4] = 1; p[6] = 6;
        return p;
    }

    public static byte[] ReplyBuffer()
    {
        var p = new byte[PacketSize];
        p[0] = ReportId;
        return p;
    }

    public static bool IsExpectedModel(byte[] reply) =>
        reply.Length > 13 && reply[0] == ReportId && reply[1] == 0x82 && reply[13] == Model;

    public static byte[] Frame(Func<KeySpot, Rgb> colorOf)
    {
        var p = new byte[PacketSize];
        p[0] = ReportId; p[1] = 8; p[4] = 1; p[6] = 0x7A; p[7] = 1;
        foreach (var key in KeyLayout.Keys)
        {
            var c = colorOf(key);
            foreach (var led in key.Leds)
            {
                var at = HeaderSize + led * 3;
                p[at] = c.R; p[at + 1] = c.G; p[at + 2] = c.B;
            }
        }
        return p;
    }
}
