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
using AulaF108.Settings;
using AulaF108.Ui;
using LightEffect = AulaF108.Core.Effect;

namespace AulaF108;

public partial class MainWindow : Window
{
    const double PaddedBorder = 4; // PaddedBorder 對應 SM_CXPADDEDBORDER
    static readonly string[] Palette = ["#FF0000", "#FF7A00", "#FFD500", "#00FF00", "#00FFD5", "#0066FF", "#8000FF", "#FF00A8", "#FFFFFF", "#000000"];
    static readonly Brush InvalidText = ToBrush(new Rgb(0xFF, 0x8A, 0x8A));
    static readonly (LightEffect Effect, string Name)[] Effects =
        [(LightEffect.Static, "固定顏色"), (LightEffect.Breathing, "呼吸"), (LightEffect.RainbowWave, "彩虹波浪"), (LightEffect.ColorCycle, "整體變色"), (LightEffect.Burst, "一觸即發"), (LightEffect.Fish, "水魚"), (LightEffect.Explosion, "Explosion")];

    static readonly TimeSpan PreviewInterval = TimeSpan.FromMilliseconds(66), BurstPreviewInterval = TimeSpan.FromMilliseconds(16), FishPreviewInterval = TimeSpan.FromMilliseconds(33);
    const int TrayStartAttempts = 5;
    static readonly TimeSpan TrayRetryDelay = TimeSpan.FromSeconds(3);
    static readonly TimeSpan SessionEndWait = TimeSpan.FromSeconds(5);
    const string NotApplied = "有變更尚未套用，鍵盤維持上次儲存的燈光。";
    readonly BurstPlayer player;
    readonly ProfileStore profiles;
    readonly LightMemory lightMemory;
    readonly AppSettings settings;
    readonly IReadOnlyDictionary<KeySpot, Border> caps;
    readonly DispatcherTimer preview = new() { Interval = PreviewInterval };
    Lighting lighting = Lighting.Default.Paint(KeyLayout.Keys, new Rgb(0, 0x66, 0xFF));
    Rgb brush = new(255, 0, 0);
    bool loading, saving, applied, startedInTray, exiting, sessionEnding;
    LightEffect? resumeEffect;
    KeySpot? heldInPreview;

    /// <summary>視窗已縮到系統匣，程式繼續執行。</summary>
    public event Action? HiddenToTray;

    public MainWindow(BurstPlayer player, ProfileStore profiles, MacroStore macros, OnboardService onboard, LightMemory lightMemory, AutoStart autoStart, AppSettings settings)
    {
        loading = true;
        InitializeComponent();
        this.player = player;
        this.profiles = profiles;
        this.lightMemory = lightMemory;
        this.settings = settings;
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
        SettingsTab.Initialize(autoStart, settings);
        SettingsTab.CloseActionChanged += ShowCloseAction;
        ShowCloseAction();
        Deactivated += (_, _) => MacroTab.WindowDeactivated();
        player.Failed += ex => Dispatcher.BeginInvoke(() => HandleFailure(ex));
        player.Reconnecting += waiting => Dispatcher.BeginInvoke(() =>
        {
            if (player.Playing) Status.Text = waiting ? "鍵盤斷線了，正在自動重新連線…" : "鍵盤剛才斷線，已自動恢復播放。";
        });
        preview.Tick += (_, _) => RenderKeys();
        preview.Start();
        IsVisibleChanged += (_, _) => { if (IsVisible) preview.Start(); else preview.Stop(); }; // 看不到時不更新預覽
        Loaded += async (_, _) => { if (!startedInTray) await LoadFromKeyboardAsync(); };
    }

    void ShowCloseAction()
    {
        var action = settings.CloseToTray ? "關閉（縮到系統匣）" : "關閉（結束程式）";
        CloseButton.ToolTip = action;
        AutomationProperties.SetName(CloseButton, action);
        if (Streaming) Status.Text = PlayingMessage(lighting.Effect);
    }

    void EnablePainting()
    {
        foreach (var (key, cap) in caps)
        {
            cap.Cursor = Cursors.Hand;
            cap.MouseLeftButtonDown += (_, _) => { if (lighting.Effect == LightEffect.Explosion) HoldInPreview(key); else Paint(key); };
            cap.MouseEnter += (_, e) => { if (e.LeftButton == MouseButtonState.Pressed && lighting.Effect != LightEffect.Explosion) Paint(key); };
        }
        PreviewMouseLeftButtonUp += (_, _) => HoldInPreview(null);
        Board.MouseLeave += (_, _) => HoldInPreview(null);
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

    // 用滑鼠按住畫面上的按鍵，效果和按住鍵盤相同；null 表示放開
    void HoldInPreview(KeySpot? key)
    {
        if (heldInPreview is { } previous) player.Log.Hold(previous, false);
        heldInPreview = key;
        if (key is not null) player.Log.Hold(key, true);
    }

    void Paint(KeySpot key)
    {
        if (lighting.Effect == LightEffect.Burst) player.Log.Add(key); // 只預覽發光，不改按鍵塗的顏色
        else if (lighting.Effect == LightEffect.Fish) player.Log.Touch(key);
        else Change(lighting.Paint([key], brush));
    }

    void Change(Lighting next)
    {
        lighting = next;
        var live = Streaming; // 播放中的顏色與亮度立即生效
        if (applied && !live) Status.Text = NotApplied;
        applied = live;
        if (live) player.Update(next);
        var fixedSpeed = next.Effect is LightEffect.Burst or LightEffect.Explosion; // 時間固定，沒有速度可調
        preview.Interval = fixedSpeed ? BurstPreviewInterval : next.Effect == LightEffect.Fish ? FishPreviewInterval : PreviewInterval;
        SpeedSlider.IsEnabled = !fixedSpeed;
        SpeedLabel.Opacity = fixedSpeed ? 0.4 : 1;
        FillButton.IsEnabled = !next.Effect.IsLive();
        ColorHint.Text = next.Effect switch
        {
            LightEffect.Burst => "選擇的顏色就是發光的顏色。點按鍵可預覽。",
            LightEffect.Fish => "選擇的顏色就是魚的顏色，速度可調整游動快慢。點魚會嚇跑牠。",
            LightEffect.Explosion => "顏色固定為紅色與橘色。按住按鍵三秒可預覽。",
            _ => "點按鍵上色，按住可連續塗。選黑色可關燈。",
        };
        ShowState();
        RenderKeys();
    }

    void Apply(Lighting next)
    {
        loading = true;
        EffectBox.SelectedIndex = Array.FindIndex(Effects, e => e.Effect == next.Effect);
        BrightnessSlider.Value = next.Brightness;
        SpeedSlider.Value = next.Speed;
        if (next.Effect.UsesOneColor()) HexBox.Text = next.BurstColor.ToHex();
        loading = false;
        Change(next);
    }

    void RenderKeys()
    {
        var (now, presses, holds) = (player.Log.NowMs, player.Log.Recent, player.Log.Holds);
        var fish = lighting.Effect == LightEffect.Fish ? player.Log.Fish.SceneAt(now, lighting.Speed) : null;
        foreach (var (key, cap) in caps)
        {
            var c = lighting.ColorAt(key, now / 1000, presses, fish, holds);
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
        if (!loading && lighting.Effect.UsesOneColor()) Change(lighting with { BurstColor = color });
    }

    void Fill_Click(object sender, RoutedEventArgs e) => Change(lighting.Paint(KeyLayout.Keys, brush));
    void Slider_Changed(object sender, RoutedPropertyChangedEventArgs<double> e) => ReadSettings();
    void Settings_Changed(object sender, SelectionChangedEventArgs e) => ReadSettings();

    void ReadSettings()
    {
        if (loading) return;
        var effect = Effects[EffectBox.SelectedIndex].Effect;
        var liveChosen = effect.IsLive() && lighting.Effect != effect;
        Change(lighting with
        {
            Effect = effect, Brightness = BrightnessSlider.Value, Speed = SpeedSlider.Value,
            BurstColor = effect.UsesOneColor() ? brush : lighting.BurstColor, // 畫面上選的顏色就是發光的顏色
        });
        // 等下拉選單收起後再顯示
        if (liveChosen) Dispatcher.BeginInvoke(() => ShowLiveNotice(effect), DispatcherPriority.Background);
    }

    async void Tabs_Changed(object sender, SelectionChangedEventArgs e)
    {
        // 分頁內的清單與下拉選單也會冒泡這個事件，只處理分頁本身的切換
        if (e.OriginalSource != Tabs) return;
        if (SettingsPage.IsSelected) SettingsTab.Reload();
        else if (OnboardPage.IsSelected) await OnboardTab.ReadAsync();
    }

    /// <summary>啟動時恢復上次由程式播放的燈效；沒有時讀取鍵盤目前的燈光並顯示在燈光分頁。期間蓋上遮罩，避免編輯內容被覆蓋。傳回是否成功。</summary>
    public async Task<bool> LoadFromKeyboardAsync()
    {
        saving = true;
        Tabs.IsEnabled = false;
        LoadingMask.Visibility = Visibility.Visible;
        LoadingBar.IsIndeterminate = true;
        try
        {
            if (lightMemory.LoadLive() is { } live)
            {
                Apply(live);
                await player.StartAsync(live);
                applied = Streaming;
                Status.Text = "已恢復上次的燈效。" + PlayingMessage(live.Effect);
            }
            else if (await lightMemory.ReadAsync() is { } stored)
            {
                Apply(stored);
                PickMainColor(stored);
                applied = true;
                Status.Text = "已載入鍵盤目前的燈光設定。";
            }
            else Status.Text = "鍵盤目前使用內建燈效，無法顯示每顆鍵的顏色；下方為預設顏色，按「套用」才會改變鍵盤。";
            return true;
        }
        catch (Exception ex) { Status.Text = "無法載入燈光：" + ex.Message; return false; }
        finally
        {
            saving = false;
            Tabs.IsEnabled = true;
            LoadingMask.Visibility = Visibility.Collapsed;
            LoadingBar.IsIndeterminate = false; // 隱藏時不持續播放動畫
            ShowState();
        }
    }

    /// <summary>不顯示視窗，直接在系統匣執行。剛登入時鍵盤可能還沒就緒，失敗會重試；傳回是否成功。</summary>
    public async Task<bool> StartInTrayAsync()
    {
        startedInTray = true;
        preview.Stop();
        for (var attempt = 1; ; attempt++)
        {
            if (await LoadFromKeyboardAsync()) return true;
            if (attempt == TrayStartAttempts) return false;
            await Task.Delay(TrayRetryDelay);
            if (IsVisible) return true; // 使用者已開啟視窗，畫面上會顯示原因，不再覆蓋操作
        }
    }

    public void ShowFromTray()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    /// <summary>真正結束程式；使用者取消或正在讀寫鍵盤時不會結束。</summary>
    public void Exit()
    {
        if (exiting) return; // 正在詢問是否結束
        exiting = true;
        try { Close(); }
        finally { exiting = false; }
    }

    /// <summary>Windows 正在登出或關機，接下來的關閉不可縮到系統匣或等待使用者回答。</summary>
    public void PrepareForSessionEnd()
    {
        exiting = sessionEnding = true;
        // 寫到一半就結束可能損壞鍵盤設定，先等讀寫完成
        var limit = DateTime.UtcNow + SessionEndWait;
        while ((OnboardTab.Busy || saving) && DateTime.UtcNow < limit)
        {
            Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
            Thread.Sleep(10);
        }
    }

    // 目前顏色選為鍵盤上最多按鍵使用的顏色
    void PickMainColor(Lighting stored) =>
        HexBox.Text = KeyLayout.Keys.GroupBy(stored.ColorOf).MaxBy(g => g.Count())!.Key.ToHex();

    /// <summary>畫面上選的燈效正由本程式播放中。</summary>
    bool Streaming => player.PlayingEffect == lighting.Effect;

    async void Apply_Click(object sender, RoutedEventArgs e)
    {
        if (OnboardTab.Busy) { Status.Text = "正在讀寫鍵盤巨集，請稍後再試。"; return; }
        var wanted = lighting;
        ApplyButton.IsEnabled = false;
        saving = true;
        try
        {
            if (player.Playing) await player.StopAsync();
            if (wanted.Effect.IsLive())
            {
                Status.Text = "正在連接鍵盤…";
                await player.StartAsync(wanted);
                applied = Streaming;
                if (applied) player.Update(lighting); // 連接期間可能又改了顏色
                Status.Text = !applied ? NotApplied : PlayingMessage(wanted.Effect)
                    + (lightMemory.RememberLive(lighting) ? "" : "（無法記住這個燈效，下次開啟不會自動恢復。）");
                return;
            }
            Status.Text = "正在備份並寫入鍵盤，請勿拔除…";
            await lightMemory.SaveAsync(wanted);
            applied = lighting == wanted;
            Status.Text = (applied ? SavedMessage(wanted.Effect) : NotApplied)
                + (lightMemory.RememberLive(null) ? "" : "（無法清除先前記住的燈效，下次開啟仍會播放它。）");
        }
        catch (Exception ex) { applied = false; Status.Text = "套用失敗：" + ex.Message; }
        finally { saving = false; ApplyButton.IsEnabled = true; ShowState(); }
    }

    // 播放中的傳送會打亂鍵盤巨集的讀寫，所以讀寫前暫停，完成後自動恢復
    async Task PauseLightsAsync()
    {
        if (!player.Playing) return;
        resumeEffect = player.PlayingEffect;
        await player.StopAsync();
    }

    async Task ResumeLightsAsync()
    {
        if (resumeEffect is not { } effect) return;
        resumeEffect = null;
        if (lighting.Effect != effect) { applied = false; ShowState(); return; } // 暫停期間改選了其他燈效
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

    /// <summary>說明由程式播放的燈效和存進鍵盤的有什麼不同。</summary>
    void ShowLiveNotice(LightEffect effect)
    {
        var (name, usage) = effect switch
        {
            LightEffect.Fish => ("水魚", "按「套用」後，魚才會在鍵盤上游動；按到魚所在的鍵，魚會快速游走。"),
            LightEffect.Explosion => ("Explosion ", "按「套用」後，按住一顆鍵三秒，周圍會出現魔法陣，五秒後往鍵盤另一側發射爆裂魔法；提早放開就取消。\n・靠近鍵盤正中間的少數按鍵不會觸發。"),
            _ => ("一觸即發", "按「套用」後，按鍵盤上的鍵才會發光。"),
        };
        var closing = settings.CloseToTray
            ? "關閉視窗會縮到系統匣，繼續播放。\n・結束程式後會停止，下次開啟時自動恢復。"
            : "關閉視窗會結束程式並停止播放，下次開啟時自動恢復。\n・想繼續播放，可在「設定」改成縮到系統匣。";
        Prompt.Tell(name + "模式", $"{name}由本程式即時播放，不會存進鍵盤。\n\n・{usage}\n・播放期間會偵測這把鍵盤的按鍵位置，不會儲存按鍵內容。\n・{closing}");
    }

    string PlayingMessage(LightEffect effect) =>
        effect switch
        {
            LightEffect.Fish => "播放中，按到魚時牠會快速游走。",
            LightEffect.Explosion => "播放中，按住一顆鍵三秒就能詠唱爆裂魔法。",
            _ => "播放中，按鍵盤上的鍵就會發光。",
        } + (settings.CloseToTray ? "由本程式播放；關閉視窗後會在系統匣繼續播放。" : "由本程式播放；關閉視窗就會停止，下次開啟時自動恢復。");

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
        if (!exiting && settings.CloseToTray)
        {
            e.Cancel = true;
            MacroTab.DisableMacros();
            Hide();
            HiddenToTray?.Invoke();
            return;
        }
        exiting = true; // 詢問期間不可再次結束
        StopBeforeExit(e);
        if (e.Cancel && !sessionEnding) exiting = false;
    }

    void StopBeforeExit(CancelEventArgs e)
    {
        if (OnboardTab.Busy || saving)
        {
            e.Cancel = true;
            if (!sessionEnding) Prompt.Tell("請稍候", "正在讀寫鍵盤，請等完成後再結束程式。");
            return;
        }
        if (!sessionEnding && !MacroTab.ConfirmDiscard()) { e.Cancel = true; return; }
        MacroTab.Shutdown();
        preview.Stop();
        if (Streaming) lightMemory.RememberLive(lighting); // 播放中調整過的顏色、亮度與速度
        try { player.StopAsync().GetAwaiter().GetResult(); } // 播放引擎不會回到 UI 執行緒，等待不會卡死
        catch (Exception ex) when (ex is IOException or Win32Exception) { if (!sessionEnding) Prompt.Tell("原廠程式無法自動恢復", ex.Message); }
    }
}
