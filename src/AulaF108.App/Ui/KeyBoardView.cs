using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AulaF108.Core;

namespace AulaF108.Ui;

/// <summary>依鍵盤實際排列畫出按鍵，供燈光與鍵盤巨集分頁共用；顏色與點擊行為由各分頁決定。</summary>
public static class KeyBoardView
{
    const double Unit = 46, Gap = 4;
    public static readonly Brush CapEdge = Frozen(0x5A, 0x6B, 0x88);

    public static IReadOnlyDictionary<KeySpot, Border> Build(Canvas board)
    {
        board.Width = KeyLayout.Keys.Max(k => k.X + k.Width) * Unit;
        board.Height = KeyLayout.Keys.Max(k => k.Y + k.Height) * Unit;
        var caps = KeyLayout.Keys.ToDictionary(k => k, CreateCap);
        foreach (var (key, cap) in caps)
        {
            Canvas.SetLeft(cap, key.X * Unit);
            Canvas.SetTop(cap, key.Y * Unit);
            board.Children.Add(cap);
        }
        return caps;
    }

    static Border CreateCap(KeySpot key) => new()
    {
        Width = key.Width * Unit - Gap, Height = key.Height * Unit - Gap, CornerRadius = new CornerRadius(5),
        BorderBrush = CapEdge, BorderThickness = new Thickness(1),
        Child = new TextBlock
        {
            Text = key.Label, FontSize = 12, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        },
    };

    public static SolidColorBrush Frozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}
