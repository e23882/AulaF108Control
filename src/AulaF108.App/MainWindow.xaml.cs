using System.ComponentModel;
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
using AulaF108.Ui;
using LightEffect = AulaF108.Core.Effect;

namespace AulaF108;

public partial class MainWindow : Window
{
    const double PaddedBorder = 4; // PaddedBorder 對應 SM_CXPADDEDBORDER
    static readonly string[] Palette = ["#FF0000", "#FF7A00", "#FFD500", "#00FF00", "#00FFD5", "#0066FF", "#8000FF", "#FF00A8", "#FFFFFF", "#000000"];
    static readonly Brush InvalidText = ToBrush(new Rgb(0xFF, 0x8A, 0x8A));
    static readonly (LightEffect Effect, string Name)[] Effects =
        [(LightEffect.Static, "固定顏色"), (LightEffect.Breathing, "呼吸"), (LightEffect.RainbowWave, "彩虹波浪"), (LightEffect.ColorCycle, "整體變色"), (LightEffect.Burst, "一觸即發")];

    static readonly TimeSpan PreviewInterval = TimeSpan.FromMilliseconds(66), BurstPreviewInterval = TimeSpan.FromMilliseconds(16);
    const string NotApplied = "有變更尚未套用，鍵盤維持上次儲存的燈光。";
    readonly BurstPlayer player;
    readonly ProfileStore profiles;
    readonly LightMemory lightMemory;
    readonly IReadOnlyDictionary<KeySpot, Border> caps;
    readonly DispatcherTimer preview = new() { Interval = PreviewInterval };
    Lighting lighting = Lighting.Default.Paint(KeyLayout.Keys, new Rgb(0, 0x66, 0xFF));
    Rgb brush = new(255, 0, 0);
    bool loading, saving, applied, resumeLights;

    public MainWindow(BurstPlayer player, ProfileStore profiles, MacroStore macros, OnboardService onboard, LightMemory lightMemory)
    {
        loading = true;
        InitializeComponent();
        this.player = player;
        this.profiles = profiles;
        this.lightMemory = lightMemory;
        caps = KeyBoardView.Build(Board);
        EnablePainting();
        BuildSwatches();
        EffectBox.ItemsSource = Effects.Select(e => e.Name).ToList();
        HexBox.Text = brush.ToHex();
        ShowColor();
        RefreshProfiles();
        Apply(lighting);
        MacroTab.Initialize(macros);
        OnboardTab.Initialize(onboard, macros, () => saving, PauseLightsAsync, ResumeLightsAsync);
        Deactivated += (_, _) => MacroTab.WindowDeactivated();
        player.Failed += ex => Dispatcher.BeginInvoke(() => HandleFailure(ex));
        preview.Tick += (_, _) => RenderKeys();
        preview.Start();
        Loaded += async (_, _) => await LoadFromKeyboardAsync();
    }

    void EnablePainting()
    {
        foreach (var (key, cap) in caps)
        {
            cap.Cursor = Cursors.Hand;
            cap.MouseLeftButtonDown += (_, _) => Paint(key);
            cap.MouseEnter += (_, e) => { if (e.LeftButton == MouseButtonState.Pressed) Paint(key); };
        }
    }

    void BuildSwatches()
    {
        foreach (var hex in Palette)
        {
            Rgb.TryParse(hex, out var color);
            var button = new Button { Style = (Style)FindResource("SwatchButton"), Background = ToBrush(color), ToolTip = hex };
            AutomationProperties.SetName(button, "顏色 " + hex);
            button.Click += (_, _) => HexBox.Text = hex;
            Swatches.Children.Add(button);
        }
    }

    void Paint(KeySpot key)
    {
        if (lighting.Effect == LightEffect.Burst) player.Log.Add(key); // 只預覽發光，不改按鍵塗的顏色
        else Change(lighting.Paint([key], brush));
    }

    void Change(Lighting next)
    {
        lighting = next;
        var live = Streaming; // 播放中的顏色與亮度立即生效
        if (applied && !live) Status.Text = NotApplied;
        applied = live;
        if (live) player.Update(next);
        var burst = next.Effect == LightEffect.Burst;
        preview.Interval = burst ? BurstPreviewInterval : PreviewInterval;
        SpeedSlider.IsEnabled = !burst; // 時間固定，沒有速度可調
        SpeedLabel.Opacity = burst ? 0.4 : 1;
        FillButton.IsEnabled = !burst;
        ColorHint.Text = burst ? "選擇的顏色就是發光的顏色。點按鍵可預覽。" : "點按鍵上色，按住可連續塗。選黑色可關燈。";
        ShowState();
        RenderKeys();
    }

    void Apply(Lighting next)
    {
        loading = true;
        EffectBox.SelectedIndex = Array.FindIndex(Effects, e => e.Effect == next.Effect);
        BrightnessSlider.Value = next.Brightness;
        SpeedSlider.Value = next.Speed;
        if (next.Effect == LightEffect.Burst) HexBox.Text = next.BurstColor.ToHex();
        loading = false;
        Change(next);
    }

    void RenderKeys()
    {
        var (now, presses) = (player.Log.NowMs, player.Log.Recent);
        foreach (var (key, cap) in caps)
        {
            var c = lighting.ColorAt(key, now / 1000, presses);
            if (cap.Background is SolidColorBrush shown && shown.Color == Color.FromRgb(c.R, c.G, c.B)) continue; // 沒變就不重畫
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
        if (ok) HexBox.SetResourceReference(ForegroundProperty, "TextFillColorPrimaryBrush");
        else HexBox.Foreground = InvalidText;
        if (!ok) return;
        brush = color;
        ShowColor();
        if (!loading && lighting.Effect == LightEffect.Burst) Change(lighting with { BurstColor = color });
    }

    void Fill_Click(object sender, RoutedEventArgs e) => Change(lighting.Paint(KeyLayout.Keys, brush));
    void Slider_Changed(object sender, RoutedPropertyChangedEventArgs<double> e) => ReadSettings();
    void Settings_Changed(object sender, SelectionChangedEventArgs e) => ReadSettings();

    void ReadSettings()
    {
        if (loading) return;
        var effect = Effects[EffectBox.SelectedIndex].Effect;
        Change(lighting with
        {
            Effect = effect, Brightness = BrightnessSlider.Value, Speed = SpeedSlider.Value,
            BurstColor = effect == LightEffect.Burst ? brush : lighting.BurstColor, // 畫面上選的顏色就是發光的顏色
        });
    }

    async void Tabs_Changed(object sender, SelectionChangedEventArgs e)
    {
        // 分頁內的清單與下拉選單也會冒泡這個事件，只處理分頁本身的切換
        if (e.OriginalSource == Tabs && OnboardPage.IsSelected) await OnboardTab.ReadAsync();
    }

    /// <summary>啟動時讀取鍵盤目前的燈光並顯示在燈光分頁。期間蓋上遮罩，避免編輯內容被覆蓋。</summary>
    public async Task LoadFromKeyboardAsync()
    {
        saving = true;
        Tabs.IsEnabled = false;
        LoadingMask.Visibility = Visibility.Visible;
        LoadingBar.IsIndeterminate = true;
        try
        {
            if (await lightMemory.ReadAsync() is { } stored)
            {
                Apply(stored);
                PickMainColor(stored);
                applied = true;
                Status.Text = "已載入鍵盤目前的燈光設定。";
            }
            else Status.Text = "鍵盤目前使用內建燈效，無法顯示每顆鍵的顏色；下方為預設顏色，按「套用」才會改變鍵盤。";
        }
        catch (Exception ex) { Status.Text = "無法讀取鍵盤的燈光設定：" + ex.Message; }
        finally
        {
            saving = false;
            Tabs.IsEnabled = true;
            LoadingMask.Visibility = Visibility.Collapsed;
            LoadingBar.IsIndeterminate = false; // 隱藏時不持續播放動畫
            ShowState();
        }
    }

    // 目前顏色選為鍵盤上最多按鍵使用的顏色
    void PickMainColor(Lighting stored) =>
        HexBox.Text = KeyLayout.Keys.GroupBy(stored.ColorOf).MaxBy(g => g.Count())!.Key.ToHex();

    /// <summary>「一觸即發」要即時回應按鍵，鍵盤內建燈效做不到，所以由本程式播放，不寫入鍵盤。</summary>
    bool Streaming => player.Playing && lighting.Effect == LightEffect.Burst;

    async void Apply_Click(object sender, RoutedEventArgs e)
    {
        if (OnboardTab.Busy) { Status.Text = "正在讀寫鍵盤巨集，請稍後再試。"; return; }
        var wanted = lighting;
        ApplyButton.IsEnabled = false;
        saving = true;
        try
        {
            if (player.Playing) await player.StopAsync();
            if (wanted.Effect == LightEffect.Burst)
            {
                Status.Text = "正在連接鍵盤…";
                await player.StartAsync(wanted);
                applied = Streaming;
                if (applied) player.Update(lighting); // 連接期間可能又改了顏色
                Status.Text = applied ? "播放中，按鍵盤上的鍵就會發光。由本程式播放；套用其他燈效或關閉程式就會結束。" : NotApplied;
                return;
            }
            Status.Text = "正在備份並寫入鍵盤，請勿拔除…";
            await lightMemory.SaveAsync(wanted);
            applied = lighting == wanted;
            Status.Text = applied ? SavedMessage(wanted.Effect) : NotApplied;
        }
        catch (Exception ex) { applied = false; Status.Text = "套用失敗：" + ex.Message; }
        finally { saving = false; ApplyButton.IsEnabled = true; ShowState(); }
    }

    // 播放中的傳送會打亂鍵盤巨集的讀寫，所以讀寫前暫停，完成後自動恢復
    async Task PauseLightsAsync()
    {
        if (!player.Playing) return;
        resumeLights = true;
        await player.StopAsync();
    }

    async Task ResumeLightsAsync()
    {
        if (!resumeLights) return;
        resumeLights = false;
        if (lighting.Effect != LightEffect.Burst) { applied = false; ShowState(); return; } // 暫停期間改選了其他燈效
        try { await player.StartAsync(lighting); applied = Streaming; ShowState(); }
        catch (Exception ex) { HandleFailure(ex); }
    }

    async void HandleFailure(Exception ex)
    {
        applied = false;
        try { await player.StopAsync(); Status.Text = "燈光中斷：" + ex.Message; }
        catch (Exception stop) { Status.Text = $"燈光中斷：{ex.Message}　原廠程式無法恢復：{stop.Message}"; }
        ShowState();
    }

    // 內建燈效由鍵盤自己執行，細節會和畫面預覽略有不同
    static string SavedMessage(LightEffect effect) => effect switch
    {
        LightEffect.Static => "已存進鍵盤，關閉程式後也會維持這個顏色。",
        LightEffect.Breathing => "已存進鍵盤，關閉程式後也會維持。呼吸只能使用一種顏色，會採用最接近的鍵盤內建色。",
        _ => "已存進鍵盤，關閉程式後也會維持。實際效果由鍵盤執行，會和預覽略有不同。",
    };

    void ShowState()
    {
        StateBadge.Content = player.Playing ? "播放中" : applied ? "已套用" : "未套用";
        StateBadge.Tag = applied || player.Playing ? "Active" : "Pending";
    }

    void RefreshProfiles() => ProfileBox.ItemsSource = profiles.Names();

    void Save_Click(object sender, RoutedEventArgs e) => TryProfile("已儲存", name => { profiles.Save(name, lighting); RefreshProfiles(); ProfileBox.Text = name; });
    void Load_Click(object sender, RoutedEventArgs e) => TryProfile("已載入", name => Apply(profiles.Load(name)));

    void TryProfile(string done, Action<string> action)
    {
        var name = ProfileBox.Text.Trim();
        try { action(name); Status.Text = $"{done}「{name}」。按「套用」才會改變鍵盤。"; }
        catch (Exception ex) when (ex is IOException or ArgumentException or InvalidDataException or UnauthorizedAccessException)
        { Status.Text = "設定檔操作失敗：" + ex.Message; }
    }

    /// <summary>自訂標題列的視窗最大化時，邊緣會超出螢幕，需內縮補回。</summary>
    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);
        var maximized = WindowState == WindowState.Maximized;
        MaximizeButton.Content = maximized ? "\uE923" : "\uE922";
        MaximizeButton.ToolTip = maximized ? "還原" : "最大化";
        AutomationProperties.SetName(MaximizeButton, maximized ? "還原" : "最大化");
        var edge = SystemParameters.WindowResizeBorderThickness;
        Root.Margin = maximized
            ? new Thickness(edge.Left + PaddedBorder, edge.Top + PaddedBorder, edge.Right + PaddedBorder, edge.Bottom + PaddedBorder)
            : default;
    }

    void Window_MouseMoved(object sender, MouseEventArgs e) => Backdrop.MoveGlow(e.GetPosition(Backdrop));
    void Window_MouseLeft(object sender, MouseEventArgs e) => Backdrop.HideGlow();
    void Minimize_Click(object sender, RoutedEventArgs e) => SystemCommands.MinimizeWindow(this);
    void Close_Click(object sender, RoutedEventArgs e) => SystemCommands.CloseWindow(this);

    void Maximize_Click(object sender, RoutedEventArgs e)
    {
        if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this);
        else SystemCommands.MaximizeWindow(this);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (OnboardTab.Busy || saving)
        {
            e.Cancel = true;
            MessageBox.Show(this, "正在讀寫鍵盤，請等完成後再關閉。", Title);
            return;
        }
        if (!MacroTab.ConfirmDiscard()) { e.Cancel = true; return; }
        MacroTab.Shutdown();
        preview.Stop();
        try { player.StopAsync().GetAwaiter().GetResult(); } // 播放引擎不會回到 UI 執行緒，等待不會卡死
        catch (Exception ex) when (ex is IOException or Win32Exception) { MessageBox.Show(this, "原廠程式無法自動恢復：" + ex.Message, Title); }
    }
}
