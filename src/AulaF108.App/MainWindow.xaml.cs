using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using AulaF108.Core;
using AulaF108.Hardware;
using AulaF108.Macros;
using AulaF108.Onboard;
using LightEffect = AulaF108.Core.Effect;

namespace AulaF108;

public partial class MainWindow : Window
{
    const double Unit = 46, Gap = 4;
    static readonly string[] Palette = ["#FF0000", "#FF7A00", "#FFD500", "#00FF00", "#00FFD5", "#0066FF", "#8000FF", "#FF00A8", "#FFFFFF", "#000000"];
    static readonly (LightEffect Effect, string Name)[] Effects =
        [(LightEffect.Static, "固定顏色"), (LightEffect.Breathing, "呼吸"), (LightEffect.RainbowWave, "彩虹波浪"), (LightEffect.ColorCycle, "整體變色")];

    readonly LightEngine engine;
    readonly ProfileStore profiles;
    readonly Dictionary<KeySpot, Border> caps = [];
    readonly DispatcherTimer preview = new() { Interval = TimeSpan.FromMilliseconds(66) };
    readonly Stopwatch clock = Stopwatch.StartNew();
    Lighting lighting = Lighting.Default.Paint(KeyLayout.Keys, new Rgb(0, 0x66, 0xFF));
    Rgb brush = new(255, 0, 0);
    bool loading, running, closing;

    public MainWindow(LightEngine engine, ProfileStore profiles, MacroStore macros, OnboardService onboard)
    {
        loading = true;
        InitializeComponent();
        this.engine = engine;
        this.profiles = profiles;
        BuildBoard();
        BuildSwatches();
        EffectBox.ItemsSource = Effects.Select(e => e.Name).ToList();
        HexBox.Text = brush.ToHex();
        ShowColor();
        RefreshProfiles();
        Apply(lighting);
        MacroTab.Initialize(macros);
        OnboardTab.Initialize(onboard, macros, () => running || !PowerButton.IsEnabled);
        Deactivated += (_, _) => MacroTab.WindowDeactivated();
        engine.Failed += ex => Dispatcher.BeginInvoke(() => HandleFailure(ex));
        preview.Tick += (_, _) => RenderKeys();
        preview.Start();
    }

    void BuildBoard()
    {
        Board.Width = KeyLayout.Keys.Max(k => k.X + k.Width) * Unit;
        Board.Height = KeyLayout.Keys.Max(k => k.Y + k.Height) * Unit;
        foreach (var key in KeyLayout.Keys)
        {
            var cap = new Border
            {
                Width = key.Width * Unit - Gap, Height = key.Height * Unit - Gap, CornerRadius = new CornerRadius(5),
                BorderBrush = Brushes.DimGray, BorderThickness = new Thickness(1), Cursor = Cursors.Hand,
                Child = new TextBlock { Text = key.Label, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            };
            cap.MouseLeftButtonDown += (_, _) => Paint(key);
            cap.MouseEnter += (_, e) => { if (e.LeftButton == MouseButtonState.Pressed) Paint(key); };
            Canvas.SetLeft(cap, key.X * Unit);
            Canvas.SetTop(cap, key.Y * Unit);
            Board.Children.Add(cap);
            caps.Add(key, cap);
        }
    }

    void BuildSwatches()
    {
        foreach (var hex in Palette)
        {
            Rgb.TryParse(hex, out var color);
            var button = new Button { Width = 32, Height = 32, Margin = new Thickness(0, 0, 4, 0), Padding = new Thickness(3), ToolTip = hex,
                Content = new Border { Width = 24, Height = 24, Background = ToBrush(color) } };
            AutomationProperties.SetName(button, "顏色 " + hex);
            button.Click += (_, _) => HexBox.Text = hex;
            Swatches.Children.Add(button);
        }
    }

    void Paint(KeySpot key) => Change(lighting.Paint([key], brush));

    void Change(Lighting next)
    {
        lighting = next;
        engine.Update(next);
        RenderKeys();
    }

    void Apply(Lighting next)
    {
        loading = true;
        EffectBox.SelectedIndex = Array.FindIndex(Effects, e => e.Effect == next.Effect);
        BrightnessSlider.Value = next.Brightness;
        SpeedSlider.Value = next.Speed;
        loading = false;
        Change(next);
    }

    void RenderKeys()
    {
        var seconds = clock.Elapsed.TotalSeconds;
        foreach (var (key, cap) in caps)
        {
            var c = lighting.ColorAt(key, seconds);
            cap.Background = ToBrush(c);
            ((TextBlock)cap.Child).Foreground = 0.299 * c.R + 0.587 * c.G + 0.114 * c.B > 140 ? Brushes.Black : Brushes.White;
        }
    }

    static SolidColorBrush ToBrush(Rgb c)
    {
        var b = new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B));
        b.Freeze();
        return b;
    }

    void ShowColor() => CurrentColor.Background = ToBrush(brush);

    void Hex_Changed(object sender, TextChangedEventArgs e)
    {
        var ok = Rgb.TryParse(HexBox.Text, out var color);
        HexBox.Foreground = ok ? Brushes.Black : Brushes.Firebrick;
        if (!ok) return;
        brush = color;
        ShowColor();
    }

    void Fill_Click(object sender, RoutedEventArgs e) => Change(lighting.Paint(KeyLayout.Keys, brush));
    void Slider_Changed(object sender, RoutedPropertyChangedEventArgs<double> e) => ReadSettings();
    void Settings_Changed(object sender, SelectionChangedEventArgs e) => ReadSettings();

    void ReadSettings()
    {
        if (loading) return;
        Change(lighting with { Effect = Effects[EffectBox.SelectedIndex].Effect, Brightness = BrightnessSlider.Value, Speed = SpeedSlider.Value });
    }

    async void Power_Click(object sender, RoutedEventArgs e)
    {
        if (OnboardTab.Busy) { Status.Text = "正在讀寫鍵盤巨集，請稍後再試。"; return; }
        PowerButton.IsEnabled = false;
        try
        {
            if (running) { await engine.StopAsync(); SetRunning(false, "已停止，原廠程式已恢復。"); }
            else
            {
                Status.Text = "正在連接鍵盤…";
                await engine.StartAsync();
                SetRunning(true, "控制中。關閉視窗或按「停止控制」就會恢復原廠程式。");
            }
        }
        catch (Exception ex) { SetRunning(false, "操作失敗：" + ex.Message); }
        finally { PowerButton.IsEnabled = true; }
    }

    void SetRunning(bool value, string message)
    {
        running = value;
        PowerButton.Content = value ? "停止控制" : "開始控制鍵盤";
        Status.Text = message;
    }

    async void HandleFailure(Exception ex)
    {
        try { await engine.StopAsync(); SetRunning(false, "燈光中斷：" + ex.Message); }
        catch (Exception stop) { SetRunning(false, $"燈光中斷：{ex.Message}　原廠程式無法恢復：{stop.Message}"); }
    }

    void RefreshProfiles() => ProfileBox.ItemsSource = profiles.Names();

    void Save_Click(object sender, RoutedEventArgs e) => TryProfile("已儲存", name => { profiles.Save(name, lighting); RefreshProfiles(); ProfileBox.Text = name; });
    void Load_Click(object sender, RoutedEventArgs e) => TryProfile("已載入", name => Apply(profiles.Load(name)));

    void TryProfile(string done, Action<string> action)
    {
        var name = ProfileBox.Text.Trim();
        try { action(name); Status.Text = $"{done}「{name}」。" + (running ? "" : "鍵盤目前未由本程式控制。"); }
        catch (Exception ex) when (ex is IOException or ArgumentException or InvalidDataException or UnauthorizedAccessException)
        { Status.Text = "設定檔操作失敗：" + ex.Message; }
    }

    protected override async void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (closing) return;
        e.Cancel = true;
        if (OnboardTab.Busy) { MessageBox.Show(this, "正在讀寫鍵盤，請等完成後再關閉。", Title); return; }
        if (!MacroTab.ConfirmDiscard()) return;
        MacroTab.Shutdown();
        closing = true;
        IsEnabled = false;
        preview.Stop();
        try { await engine.StopAsync(); }
        catch (Exception ex) { MessageBox.Show(this, "原廠程式無法自動恢復，請手動開啟 OemDrv.exe。\n" + ex.Message, Title); }
        _ = Dispatcher.BeginInvoke(Close);
    }
}
