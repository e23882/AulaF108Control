namespace AulaF108.Core;

/// <summary>一顆按鍵的燈號與位置，單位為一般按鍵的寬度。</summary>
public sealed record KeySpot(string Label, IReadOnlyList<int> Leds, double X, double Y, double Width = 1, double Height = 1)
{
    public int Id => Leds[0];
}

public static class KeyLayout
{
    /// <summary>來源為 led-map.csv 的實測結果；Fn 與右上角三顆功能鍵是由空缺燈號推測。</summary>
    public static IReadOnlyList<KeySpot> Keys { get; } = Build();

    static List<KeySpot> Build() =>
    [
        new("Esc", [0], 0, 0),
        .. Row(2, 0, 12, "F1", "F2", "F3", "F4"),
        .. Row(6.5, 0, 36, "F5", "F6", "F7", "F8"),
        .. Row(11, 0, 60, "F9", "F10", "F11", "F12"),
        .. Row(15.25, 0, 84, "PrtSc", "ScrLk", "Pause"),
        .. Row(18.5, 0, 102, "M1", "M2", "M3", "M4"),

        .. Row(0, 1.25, 1, "`", "1", "2", "3", "4", "5", "6", "7", "8", "9", "0", "-", "="),
        new("Back", [79], 13, 1.25, 2),
        .. Row(15.25, 1.25, 85, "Ins", "Home", "PgUp"),
        .. Row(18.5, 1.25, 103, "Num", "/", "*", "-"),

        new("Tab", [2], 0, 2.25, 1.5),
        .. Row(1.5, 2.25, 8, "Q", "W", "E", "R", "T", "Y", "U", "I", "O", "P", "[", "]"),
        new("\\", [80], 13.5, 2.25, 1.5),
        .. Row(15.25, 2.25, 86, "Del", "End", "PgDn"),
        .. Row(18.5, 2.25, 104, "7", "8", "9"),
        new("+", [123], 21.5, 2.25, 1, 2),

        new("Caps", [3], 0, 3.25, 1.75),
        .. Row(1.75, 3.25, 9, "A", "S", "D", "F", "G", "H", "J", "K", "L", ";", "'"),
        new("Enter", [75], 12.75, 3.25, 2.25),
        .. Row(18.5, 3.25, 105, "4", "5", "6"),

        new("Shift", [4], 0, 4.25, 2.25),
        .. Row(2.25, 4.25, 10, "Z", "X", "C", "V", "B", "N", "M", ",", ".", "/"),
        new("Shift", [76], 12.25, 4.25, 2.75),
        new("↑", [94], 16.25, 4.25),
        .. Row(18.5, 4.25, 106, "1", "2", "3"),
        new("Enter", [124], 21.5, 4.25, 1, 2),

        new("Ctrl", [5], 0, 5.25, 1.25),
        new("Win", [11], 1.25, 5.25, 1.25),
        new("Alt", [17], 2.5, 5.25, 1.25),
        new("Space", [35], 3.75, 5.25, 6.25),
        new("Alt", [53], 10, 5.25, 1.25),
        new("Fn", [59, 71], 11.25, 5.25, 1.25),
        new("Menu", [65], 12.5, 5.25, 1.25),
        new("Ctrl", [77], 13.75, 5.25, 1.25),
        .. Row(15.25, 5.25, 89, "←", "↓", "→"),
        new("0", [107], 18.5, 5.25, 2),
        new(".", [119], 20.5, 5.25),
    ];

    // 燈號依直行排列，往右一顆加 6
    static IEnumerable<KeySpot> Row(double x, double y, int firstLed, params string[] labels) =>
        labels.Select((label, i) => new KeySpot(label, [firstLed + i * 6], x + i, y));
}
