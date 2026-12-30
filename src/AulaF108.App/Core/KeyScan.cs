using System.Collections.Frozen;

namespace AulaF108.Core;

/// <summary>把 Windows 原始輸入的按鍵對應到鍵盤上的位置。</summary>
public static class KeyScan
{
    const int Extended = 0x100, Pause = 69, NumLock = 325, FakeVk = 0xFF, NumLockVk = 0x90;

    /// <summary>（掃描碼, 燈號），來自 led-map 的實測結果；加 256 表示延伸鍵。</summary>
    static readonly (int Scan, int Led)[] Measured =
    [
        (1, 0), (2, 7), (3, 13), (4, 19), (5, 25), (6, 31), (7, 37), (8, 43), (9, 49), (10, 55), (11, 61), (12, 67),
        (13, 73), (14, 79), (15, 2), (16, 8), (17, 14), (18, 20), (19, 26), (20, 32), (21, 38), (22, 44), (23, 50), (24, 56),
        (25, 62), (26, 68), (27, 74), (28, 75), (29, 5), (30, 9), (31, 15), (32, 21), (33, 27), (34, 33), (35, 39), (36, 45),
        (37, 51), (38, 57), (39, 63), (40, 69), (41, 1), (42, 4), (43, 80), (44, 10), (45, 16), (46, 22), (47, 28), (48, 34),
        (49, 40), (50, 46), (51, 52), (52, 58), (53, 64), (54, 76), (55, 115), (56, 17), (57, 35), (58, 3), (59, 12), (60, 18),
        (61, 24), (62, 30), (63, 36), (64, 42), (65, 48), (66, 54), (67, 60), (68, 66), (69, 96), (70, 90), (71, 104), (72, 110),
        (73, 116), (74, 121), (75, 105), (76, 111), (77, 117), (78, 123), (79, 106), (80, 112), (81, 118), (82, 107), (83, 119), (87, 72),
        (88, 78), (284, 124), (285, 77), (309, 109), (311, 84), (312, 53), (325, 103), (327, 91), (328, 94), (329, 97), (331, 89), (333, 101),
        (335, 92), (336, 95), (337, 98), (338, 85), (339, 86), (347, 11), (349, 65),
    ];

    static readonly FrozenDictionary<int, KeySpot> ByLed = KeyLayout.Keys.ToFrozenDictionary(k => k.Id);
    static readonly FrozenDictionary<int, KeySpot> ByScan = Measured.ToFrozenDictionary(m => m.Scan, m => ByLed[m.Led]);

    /// <summary>右上角四顆鍵的原廠功能：計算機、靜音、音量減、音量加。</summary>
    static readonly FrozenDictionary<int, KeySpot> ByMedia =
        new Dictionary<int, KeySpot> { [0x192] = ByLed[102], [0xE2] = ByLed[108], [0xEA] = ByLed[114], [0xE9] = ByLed[120] }.ToFrozenDictionary();

    public static KeySpot? Find(int scan, bool e0, bool e1, int vk)
    {
        if (vk == FakeVk) return null; // PrtSc、Pause 等鍵附帶的假按鍵
        // 原始輸入的 Pause 是 E1 1D、Num 是沒有延伸的 45，和實測時的視窗訊息相反
        var code = e1 ? Pause : vk == NumLockVk ? NumLock : scan | (e0 ? Extended : 0);
        return ByScan.GetValueOrDefault(code);
    }

    public static KeySpot? FindMedia(int usage) => ByMedia.GetValueOrDefault(usage);
}
