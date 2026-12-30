using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using AulaF108.Core;
using AulaF108.Ui;

namespace AulaF108.Onboard;

/// <summary>觸發按鍵對照表：標示哪些按鍵可設巨集、哪些已有巨集，以及目前選擇的按鍵。</summary>
sealed class TriggerMap
{
    static readonly Brush Available = KeyBoardView.Frozen(0x24, 0x3B, 0x5E), Assigned = KeyBoardView.Frozen(0x00, 0x66, 0xCC),
        Unavailable = KeyBoardView.Frozen(0x1A, 0x20, 0x2C);

    readonly IReadOnlyDictionary<KeySpot, Border> caps;

    public TriggerMap(Canvas board, Action<MacroKey> pick)
    {
        caps = KeyBoardView.Build(board);
        foreach (var (spot, cap) in caps)
        {
            if (KeyOf(spot) is not { } key) continue;
            cap.Cursor = Cursors.Hand;
            cap.MouseLeftButtonDown += (_, _) => pick(key);
        }
    }

    static MacroKey? KeyOf(KeySpot spot) => MacroKey.All.FirstOrDefault(k => k.Led == spot.Id);

    /// <summary>state 為 null 表示尚未讀到鍵盤內容，只標示可用的按鍵。</summary>
    public void Render(OnboardState? state, MacroKey? selected)
    {
        foreach (var (spot, cap) in caps)
        {
            var key = KeyOf(spot);
            var macro = key is null ? null : state?.MacroOn(key);
            var name = macro is null ? null : macro.Name.Length > 0 ? macro.Name : "（未命名）";
            var picked = key is not null && key == selected;
            cap.Background = key is null ? Unavailable : macro is null ? Available : Assigned;
            cap.Opacity = key is null ? 0.45 : 1;
            cap.BorderBrush = picked ? Brushes.White : KeyBoardView.CapEdge;
            cap.BorderThickness = new Thickness(picked ? 2 : 1);
            cap.ToolTip = key is null ? null : $"{key}：{name ?? (state is null ? "尚未讀取" : "未設定巨集")}";
            ShowLabel((TextBlock)cap.Child, spot.Label, name);
        }
    }

    static void ShowLabel(TextBlock text, string label, string? macro)
    {
        text.Foreground = Brushes.White;
        text.Inlines.Clear();
        text.Inlines.Add(new Run(label));
        if (macro is null) return;
        text.Inlines.Add(new LineBreak());
        text.Inlines.Add(new Run(macro) { FontSize = 10 });
    }
}
