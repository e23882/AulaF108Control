using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using AulaF108.Core;
using AulaF108.Hardware;
using AulaF108.Macros;
using AulaF108.Onboard;
using AulaF108.Settings;
using Xunit;

namespace AulaF108.Tests;

// 全部使用假的鍵盤與原廠程式，不會碰到真實硬體
public class EngineAndWindowTests
{
    sealed class FakeVendor : IVendorDriver
    {
        public int Paused, Resumed;
        public bool Pause() { Paused++; return true; }
        public void Resume() => Resumed++;
    }

    sealed class FakeKeyboard(bool fail = false) : IKeyboard
    {
        public readonly TaskCompletionSource<byte[]> First = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly System.Collections.Concurrent.ConcurrentQueue<byte[]> Sent = [];
        public bool Disposed;
        public void Send(byte[] packet) { if (fail) throw new IOException("拔線"); Sent.Enqueue(packet); First.TrySetResult(packet); }
        public void Dispose() => Disposed = true;
    }

    sealed class FakeWatch : IDisposable
    {
        public Action<KeySpot>? Press;
        public Action<KeySpot, bool>? Change;
        public bool Disposed;
        public void Dispose() => Disposed = true;
    }

    [Fact]
    public async Task Sends_light_then_restores_vendor_once()
    {
        var (vendor, keyboard) = (new FakeVendor(), new FakeKeyboard());
        var engine = new LightEngine(() => keyboard, vendor);
        engine.Update(Lighting.Default.Paint([KeyLayout.Keys[0]], new Rgb(255, 0, 0)));
        await engine.StartAsync();
        await engine.StartAsync();
        Assert.Equal(255, (await keyboard.First.Task.WaitAsync(TimeSpan.FromSeconds(5)))[8]);
        await engine.StopAsync();
        await engine.StopAsync();
        Assert.True(keyboard.Disposed);
        Assert.Equal((1, 1), (vendor.Paused, vendor.Resumed));
    }

    [Fact]
    public async Task Restores_vendor_when_keyboard_cannot_open()
    {
        var vendor = new FakeVendor();
        await Assert.ThrowsAsync<IOException>(() => new LightEngine(() => throw new IOException("x"), vendor).StartAsync());
        Assert.Equal(1, vendor.Resumed);
    }

    [Fact]
    public async Task Reports_failure_and_can_still_stop()
    {
        var (vendor, keyboard) = (new FakeVendor(), new FakeKeyboard(fail: true));
        var opened = 0;
        var engine = new LightEngine(() => { opened++; return keyboard; }, vendor, reconnectMs: 5);
        var failed = new TaskCompletionSource<Exception>();
        engine.Failed += failed.SetResult;
        await engine.StartAsync();
        Assert.Contains("已停止播放以保護鍵盤", (await failed.Task.WaitAsync(TimeSpan.FromSeconds(5))).Message);
        Assert.Equal(4, opened); // 重新連線三次後放棄
        await engine.StopAsync();
        Assert.True(keyboard.Disposed);
        Assert.Equal(1, vendor.Resumed);
    }

    [Fact]
    public async Task Reconnects_after_a_drop()
    {
        var (broken, healthy, vendor) = (new FakeKeyboard(fail: true), new FakeKeyboard(), new FakeVendor());
        var opened = 0;
        var engine = new LightEngine(() => ++opened switch { 1 => broken, 2 => throw new IOException("還沒接上"), _ => healthy }, vendor, reconnectMs: 5);
        var states = new System.Collections.Concurrent.ConcurrentQueue<bool>();
        engine.Reconnecting += states.Enqueue;
        await engine.StartAsync();
        await healthy.First.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(broken.Disposed);
        Assert.Equal([true, false], states);
        await engine.StopAsync();
        Assert.Equal((1, 1), (vendor.Paused, vendor.Resumed));
    }

    [Fact]
    public async Task Can_stop_while_reconnecting()
    {
        var opened = 0;
        var engine = new LightEngine(() => ++opened == 1 ? new FakeKeyboard(fail: true) : throw new IOException("沒有鍵盤"), new FakeVendor(), reconnectMs: 5);
        var waiting = new TaskCompletionSource();
        engine.Reconnecting += _ => waiting.TrySetResult();
        await engine.StartAsync();
        await waiting.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await engine.StopAsync().WaitAsync(TimeSpan.FromSeconds(5));
    }

    sealed class TimedKeyboard : IKeyboard
    {
        public readonly System.Collections.Concurrent.ConcurrentQueue<TimeSpan> At = [];
        readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
        public void Send(byte[] packet) => At.Enqueue(clock.Elapsed);
        public void Dispose() { }
    }

    // 連續快速按鍵時，也不可比最短間隔更密
    [Theory]
    [InlineData(Effect.Burst)]
    [InlineData(Effect.Fish)]
    [InlineData(Effect.Explosion)]
    public async Task Never_floods_the_keyboard(Effect effect)
    {
        var (keyboard, presses) = (new TimedKeyboard(), new PressLog());
        var engine = new LightEngine(() => keyboard, new FakeVendor(), presses);
        engine.Update(Lighting.Default with { Effect = effect });
        await engine.StartAsync();
        for (var i = 0; i < 100; i++)
        {
            var key = KeyLayout.Keys[i % KeyLayout.Keys.Count];
            presses.Add(key); presses.Touch(key); presses.Hold(key, i % 2 == 0);
            await Task.Delay(10);
        }
        await engine.StopAsync();
        var gaps = keyboard.At.Zip(keyboard.At.Skip(1), (a, b) => (b - a).TotalMilliseconds).ToList();
        Assert.True(gaps.Count >= 5);
        Assert.True(gaps.Min() >= LightEngine.MinInterval.TotalMilliseconds - 1, $"最短間隔 {gaps.Min():0.0} ms");
    }

    [Fact]
    public async Task Window_renders_without_touching_hardware()
    {
        Exception? error = null;
        var vendor = new FakeVendor();
        var reads = 0;
        var lights = new LightMemoryTests.FakeLights();
        var lightBackup = Directory.CreateTempSubdirectory("aula-light-ui-").FullName;
        var board = new OnboardTests.FakeBoard();
        var pause = MacroKey.All.Single(k => k.Name == "Pause");
        await new OnboardService(() => board, new FakeVendor(), lightBackup, 0)
            .ApplyAsync(s => s.Assign(pause, OnboardMacro.From(SampleMacros().Load()[0]), 1));
        using var gate = new SemaphoreSlim(0);
        var presses = new PressLog();
        var (light, lightVendor, watch) = (new FakeKeyboard(), new FakeVendor(), new FakeWatch());
        var player = new BurstPlayer(new LightEngine(() => light, lightVendor, presses), presses, change => watch = new FakeWatch { Press = key => change(key, true), Change = change });
        using var registry = new TestRegistry();
        var autoStart = new AutoStart(@"C:\x\a.exe", registry.Root);
        var settings = new AppSettings(Path.Combine(lightBackup, "settings.json"));
        var prompts = new List<string>();
        var accept = true;
        var thread = new Thread(() =>
        {
            try
            {
                Ui.Prompt.Responder = text => { prompts.Add(text); return accept; }; // 測試不可在桌面跳出視窗
                // 不可 new App()，會排入真正的啟動流程；改用一般 Application 載入同一份主題
#pragma warning disable WPF0001
                var app = new Application { ThemeMode = ThemeMode.Dark };
#pragma warning restore WPF0001
                app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/AulaF108.App;component/Ui/Theme.xaml") });
                var store = new ProfileStore(Path.Combine(Path.GetTempPath(), "aula-none-" + Guid.NewGuid()));
                var window = new MainWindow(player, store, SampleMacros(),
                    new OnboardService(() => { var visit = Interlocked.Increment(ref reads); gate.Wait(TimeSpan.FromSeconds(10)); return visit == 1 ? throw new IOException("測試") : board; }, new FakeVendor(), Path.GetTempPath(), 0), new LightMemory(() => lights, vendor, lightBackup, new ProfileStore(Path.Combine(lightBackup, "state")), 0), autoStart, settings);
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
                var apply = (Button)window.FindName("ApplyButton");
                var badge = (Label)window.FindName("StateBadge");
                apply.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                PumpUntil(() => apply.IsEnabled);
                Assert.Equal("已套用", badge.Content);
                Assert.Equal((21, 0x66, 0xFF), (lights.Config[0x0A], lights.Colors[126], lights.Colors[252]));

                // 模擬重新啟動：畫面先改掉，再從鍵盤載入
                ((Slider)window.FindName("BrightnessSlider")).Value = 0.2;
                var load = window.LoadFromKeyboardAsync();
                Assert.Equal(Visibility.Visible, ((UIElement)window.FindName("LoadingMask")).Visibility);
                PumpUntil(() => load.IsCompleted);
                Assert.Equal(Visibility.Collapsed, ((UIElement)window.FindName("LoadingMask")).Visibility);
                Assert.Equal(1, ((Slider)window.FindName("BrightnessSlider")).Value);
                Assert.Equal(("已套用", "#0066FF"), (badge.Content, ((TextBox)window.FindName("HexBox")).Text));
                ((ComboBox)window.FindName("EffectBox")).SelectedIndex = 2;
                Assert.Equal("未套用", badge.Content);
                Assert.StartsWith("有變更尚未套用", ((TextBlock)window.FindName("Status")).Text);

                // 每種燈效都存進鍵盤，按鈕維持「套用」
                foreach (var (effect, id) in new[] { (1, 2), (2, 11), (3, 3), (0, 21) })
                {
                    ((ComboBox)window.FindName("EffectBox")).SelectedIndex = effect;
                    apply.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                    PumpUntil(() => apply.IsEnabled);
                    Assert.Equal(("套用", "已套用", id), (apply.Content, badge.Content, (int)lights.Config[0x0A]));
                }
                // 一觸即發：由程式播放，不寫入鍵盤；停止後不再偵測按鍵
                var config = lights.Config.ToArray();
                ((ComboBox)window.FindName("EffectBox")).SelectedIndex = 4;
                Assert.False(((Slider)window.FindName("SpeedSlider")).IsEnabled);
                Assert.Null(watch.Press); // 套用前不偵測按鍵
                Assert.Empty(prompts); // 存進鍵盤的燈效不會提示
                PumpUntil(() => prompts.Count > 0);
                Assert.StartsWith("一觸即發由本程式即時播放", Assert.Single(prompts));
                apply.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                PumpUntil(() => apply.IsEnabled);
                Assert.Equal(("套用", "播放中"), (apply.Content, badge.Content)); // 按鈕固定為「套用」
                watch.Press!(KeyLayout.Keys.Single(k => k.Label == "G"));
                PumpUntil(() => light.Sent.Any(p => p[8 + 33 * 3 + 2] == 0xFF)); // G 的燈號 33，藍色

                // 播放中改選顏色立即生效；儲存後再載入仍是同一個顏色，也不影響按鍵塗的顏色
                var hex = (TextBox)window.FindName("HexBox");
                var profile = (ComboBox)window.FindName("ProfileBox");
                void Click(string content) => Descendants(((FrameworkElement)profile.Parent)).OfType<Button>().Single(b => (string)b.Content == content)
                    .RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                hex.Text = "#00FF00";
                Assert.Equal("播放中", badge.Content);
                watch.Press!(KeyLayout.Keys.Single(k => k.Label == "G"));
                PumpUntil(() => light.Sent.Any(p => p[8 + 33 * 3 + 1] == 0xFF && p[8 + 33 * 3 + 2] == 0));
                profile.Text = "綠";
                Click("儲存");
                hex.Text = "#FF0000";
                profile.Text = "綠";
                Click("載入");
                Assert.Equal("#00FF00", hex.Text);
                Assert.Equal((new Rgb(0, 255, 0), new Rgb(0, 0x66, 0xFF)), (store.Load("綠").BurstColor, store.Load("綠").ColorOf(KeyLayout.Keys[0])));
                Assert.Equal(config, lights.Config);
                var root = (FrameworkElement)window.Content;
                window.Content = null;
                System.Windows.Documents.TextElement.SetFontFamily(root, window.FontFamily);
                System.Windows.Documents.TextElement.SetFontSize(root, window.FontSize);
                root.Measure(new Size(1200, 760));
                root.Arrange(new Rect(0, 0, 1200, 760));
                root.UpdateLayout();
                Capture(root, "window.png");
                ((TabControl)window.FindName("Tabs")).SelectedIndex = 1;
                root.UpdateLayout();
                Capture(root, "macro.png");
                CheckDelayEditing((MacroPanel)window.FindName("MacroTab"), root);
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
                var tabs = (TabControl)window.FindName("Tabs");
                var panel = (OnboardPanel)window.FindName("OnboardTab");
                var mask = (UIElement)panel.FindName("LoadingMask");
                Assert.Equal(0, Volatile.Read(ref reads)); // 還沒進入分頁，不可讀取鍵盤
                for (var visit = 1; visit <= 2; visit++)
                {
                    tabs.SelectedIndex = 2;
                    Assert.Equal(Visibility.Visible, mask.Visibility);
                    PumpUntil(() => Volatile.Read(ref reads) == visit);
                    var state = (Label)panel.FindName("StateBadge");
                    Assert.Equal(("讀取中", "Busy"), (state.Content, state.Tag));
                    root.UpdateLayout();
                    Capture(root, "loading.png");
                    gate.Release();
                    PumpUntil(() => !panel.Busy);
                    Assert.StartsWith(visit == 1 ? "操作失敗" : "讀取完成", ((TextBlock)panel.FindName("Status")).Text);
                    Assert.Equal(Visibility.Collapsed, mask.Visibility); // 讀取失敗也要移除遮罩
                    Assert.Equal(visit == 1 ? "待命/" : "讀取完成/Active", $"{state.Content}/{state.Tag}");
                    CheckKeyMap(panel, assigned: visit == 2);
                    ((ComboBox)panel.FindName("TargetKeyBox")).SelectedIndex = visit; // 分頁內的選取不可觸發讀取
                    Assert.False(panel.Busy);
                    root.UpdateLayout();
                    Capture(root, "onboard.png");
                    if (visit == 2) CheckRowMenu(panel);
                    tabs.SelectedIndex = 1;
                    Assert.False(panel.Busy);
                }
                // 讀寫鍵盤巨集時自動暫停，成功或失敗都會恢復播放
                Assert.Equal((2, "播放中", "套用"), (lightVendor.Resumed, badge.Content, apply.Content));
                Assert.Equal(3, lightVendor.Paused);
                // 套用其他燈效就結束播放並停止偵測按鍵
                ((ComboBox)window.FindName("EffectBox")).SelectedIndex = 0;
                apply.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                PumpUntil(() => apply.IsEnabled);
                Assert.Equal(("套用", "已套用", true, 3), (apply.Content, badge.Content, watch.Disposed, lightVendor.Resumed));
                // 水魚：由程式播放，不寫入鍵盤；按到魚時會逃走
                config = lights.Config.ToArray();
                var lastWatch = watch;
                light.Sent.Clear();
                ((ComboBox)window.FindName("EffectBox")).SelectedIndex = 5;
                var burstNotice = Assert.Single(prompts); // 播放中調整、載入設定檔都不會再提示
                PumpUntil(() => prompts.Count > 1);
                var fishNotice = prompts[1];
                Assert.StartsWith("水魚由本程式即時播放", fishNotice);
                ((Slider)window.FindName("SpeedSlider")).Value = 0.6; // 調整設定不會再提示
                hex.Text = "#FF0000";
                Assert.Equal("未套用", badge.Content);
                Assert.True(((Slider)window.FindName("SpeedSlider")).IsEnabled);
                apply.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                PumpUntil(() => apply.IsEnabled);
                Assert.Equal(("套用", "播放中"), (apply.Content, badge.Content));
                PumpUntil(() => light.Sent.Select(p => Convert.ToHexString([.. Enumerable.Range(0, Protocol.LedCount).Select(led => p[8 + led * 3])])).Distinct().Count() >= 4); // 只看紅色（魚），確認魚有在移動
                Assert.NotSame(lastWatch, watch);
                PumpUntil(() =>
                {
                    var fish = presses.Fish.At(presses.NowMs, 0.6);
                    if (KeyLayout.Keys.FirstOrDefault(fish.Covers) is { } key) watch.Press!(key);
                    return presses.Fish.Fleeing;
                });
                Assert.Empty(presses.Recent); // 水魚不記錄按鍵
                Assert.Equal(config, lights.Config);
                tabs.SelectedIndex = 0;
                root.UpdateLayout();
                Capture(root, "fish.png");
                // 播放水魚時改選一觸即發，未套用前不算播放中的燈效
                ((ComboBox)window.FindName("EffectBox")).SelectedIndex = 4;
                Assert.Equal(Effect.Fish, player.PlayingEffect);
                Assert.StartsWith("有變更尚未套用", ((TextBlock)window.FindName("Status")).Text);
                // 重新啟動：自動恢復水魚，不讀取也不寫入鍵盤設定
                player.StopAsync().GetAwaiter().GetResult();
                hex.Text = "#0000FF";
                var restart = window.LoadFromKeyboardAsync();
                PumpUntil(() => restart.IsCompleted);
                Assert.Equal((5, "#FF0000", "播放中"), (((ComboBox)window.FindName("EffectBox")).SelectedIndex, hex.Text, badge.Content));
                Assert.Equal(Effect.Fish, player.PlayingEffect);
                Assert.Equal(config, lights.Config);
                // 改套用存進鍵盤的燈效後，重新啟動不再恢復水魚
                ((ComboBox)window.FindName("EffectBox")).SelectedIndex = 0;
                apply.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                PumpUntil(() => apply.IsEnabled);
                restart = window.LoadFromKeyboardAsync();
                PumpUntil(() => restart.IsCompleted);
                Assert.Equal((false, 0, "已套用"), (player.Playing, ((ComboBox)window.FindName("EffectBox")).SelectedIndex, badge.Content));
                // Explosion：由程式播放；按下亮紅光，未滿三秒放開就熄滅；選色不影響它
                var picked = hex.Text;
                ((ComboBox)window.FindName("EffectBox")).SelectedIndex = 6;
                PumpUntil(() => prompts[^1].StartsWith("Explosion"));
                Assert.False(((Slider)window.FindName("SpeedSlider")).IsEnabled);
                apply.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                PumpUntil(() => apply.IsEnabled);
                Assert.Equal((Effect.Explosion, "播放中"), (player.PlayingEffect!.Value, badge.Content));
                var w = KeyLayout.Keys.Single(k => k.Label == "W");
                light.Sent.Clear();
                watch.Change!(w, true);
                PumpUntil(() => light.Sent.Any(p => p[8 + w.Id * 3] == 0xFF));
                watch.Change!(w, false);
                light.Sent.Clear();
                PumpUntil(() => light.Sent.Any(p => p.Skip(8).Take(Protocol.LedCount * 3).All(b => b == 0)));
                Assert.Equal(picked, hex.Text);
                // 設定分頁：勾選才寫入開機啟動
                tabs.SelectedIndex = 3;
                var box = (CheckBox)((SettingsPanel)window.FindName("SettingsTab")).FindName("AutoStartBox");
                Assert.False(box.IsChecked);
                foreach (var enabled in new[] { true, false, true })
                {
                    box.IsChecked = enabled; // 模擬點擊：先切換勾選，再觸發 Click
                    box.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                    Assert.Equal((enabled, enabled), (box.IsChecked, autoStart.IsEnabled));
                }
                root.UpdateLayout();
                Capture(root, "settings.png");
                CaptureShown(new Ui.Prompt("水魚模式", fishNotice, "知道了", null), "prompt-info.png");
                CaptureShown(new Ui.Prompt("一觸即發模式", burstNotice, "知道了", null), "prompt-burst.png");
                CaptureShown(new Ui.Prompt("尚未儲存", "這個巨集有未儲存的變更，要捨棄嗎？", "捨棄變更", "繼續編輯"), "prompt-ask.png");
                CaptureContent(new Ui.Toast("已縮到系統匣繼續執行，巨集已停用。要結束程式，請在圖示上按右鍵。"), "toast.png");
                // 關閉視窗只縮到系統匣，水魚繼續播放；結束程式才停止
                ((ComboBox)window.FindName("EffectBox")).SelectedIndex = 5;
                apply.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                PumpUntil(() => apply.IsEnabled);
                var (hidden, closed) = (0, 0);
                window.HiddenToTray += () => hidden++;
                window.Closed += (_, _) => closed++;
                window.Close();
                Assert.Equal((1, 0, true), (hidden, closed, player.Playing));
                // 從系統匣啟動：不顯示視窗，直接恢復水魚
                player.StopAsync().GetAwaiter().GetResult();
                var tray = window.StartInTrayAsync();
                PumpUntil(() => tray.IsCompleted);
                Assert.Equal((true, false, Effect.Fish), (tray.Result, window.IsVisible, player.PlayingEffect));
                using (new Ui.TrayIcon(() => { }, () => { })) { } // 圖示可以建立與移除
                // 前面的測試留有未儲存的巨集：選擇繼續編輯就不結束
                prompts.Clear();
                accept = false;
                window.Exit();
                Assert.Equal((0, true), (closed, player.Playing));
                // 設定改成結束程式：關閉視窗就真正結束，不再縮到系統匣；未儲存時一樣會詢問
                var panelSettings = (SettingsPanel)window.FindName("SettingsTab");
                var status = (TextBlock)window.FindName("Status");
                void Choose(string name) => ((RadioButton)panelSettings.FindName(name)).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Assert.Equal((true, false), (((RadioButton)panelSettings.FindName("CloseToTrayButton")).IsChecked, ((RadioButton)panelSettings.FindName("CloseToExitButton")).IsChecked));
                Choose("CloseToExitButton");
                Assert.Equal((false, true), (settings.CloseToTray, ((RadioButton)panelSettings.FindName("CloseToExitButton")).IsChecked));
                Assert.Contains("關閉視窗就會停止", status.Text);
                window.Close();
                Assert.Equal((0, true), (closed, player.Playing));
                Choose("CloseToTrayButton");
                Assert.Contains("在系統匣繼續播放", status.Text);
                window.Close();
                Assert.Equal((2, 0), (hidden, closed));
                Choose("CloseToExitButton");
                accept = true;
                window.Close();
                Assert.Equal(3, prompts.Count(p => p.Contains("未儲存的變更")));
                Assert.Equal((2, 1, false), (hidden, closed, player.Playing));
            }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(error);
        Assert.Equal((9, 9), (vendor.Paused, vendor.Resumed)); // 套用七次、載入兩次
    }

    static void CheckKeyMap(OnboardPanel panel, bool assigned)
    {
        var caps = ((Canvas)panel.FindName("KeyMap")).Children.OfType<Border>().ToList();
        Assert.Equal(AulaF108.Core.KeyLayout.Keys.Count, caps.Count);
        Assert.Equal(MacroKey.All.Count, caps.Count(c => c.ToolTip is not null));
        Border Cap(string name) => caps.Single(c => c.ToolTip is string tip && tip.StartsWith(name + "："));
        void Click(Border cap) => cap.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0,
            System.Windows.Input.MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonDownEvent });
        var target = (ComboBox)panel.FindName("TargetKeyBox");
        var list = (ListBox)panel.FindName("KeyList");

        Assert.Equal(assigned ? "Pause：範例" : "Pause：尚未讀取", Cap("Pause").ToolTip);
        Click(Cap("Pause"));
        Assert.Equal("Pause", target.SelectedItem.ToString());
        Assert.Equal(assigned, list.SelectedItem is not null);
        Click(Cap("F5"));
        Assert.Equal("F5", target.SelectedItem.ToString());
        Assert.Null(list.SelectedItem);
        Assert.Equal((2, 1), (Cap("F5").BorderThickness.Left, Cap("Pause").BorderThickness.Left));
        Click(caps.First(c => c.ToolTip is null)); // 不開放的按鍵沒有反應
        Assert.Equal("F5", target.SelectedItem.ToString());
    }

    /// <summary>開啟巨集列的選單會選取該列，並提供移除項目。</summary>
    static void CheckRowMenu(OnboardPanel panel)
    {
        var list = (ListBox)panel.FindName("KeyList");
        var row = (ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(0);
        list.SelectedItem = null;
        var menu = row.ContextMenu!;
        menu.PlacementTarget = row;
        menu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
        Assert.Same(row.Content, list.SelectedItem);
        Assert.Equal("移除並恢復原按鍵", Assert.IsType<MenuItem>(Assert.Single(menu.Items)).Header);
        Assert.Null(list.ContextMenu); // 空白處沒有選單
    }

    static void CheckDelayEditing(MacroPanel panel, FrameworkElement root)
    {
        var list = (ListBox)panel.FindName("StepList");
        string Row(int i) => list.Items[i].ToString()!;
        TextBox Editor(int i) => Descendants(list.ItemContainerGenerator.ContainerFromIndex(i)).OfType<TextBox>().Single();
        Visibility Shown(int i) => ((UIElement)Editor(i).Parent).Visibility;
        TextBox Begin(int i) { panel.BeginDelayEdit(i); root.UpdateLayout(); return Editor(i); }

        // 從列內文字送出滑鼠事件，走 WPF 真正的按兩下路徑（ClickCount 沒有公開的 setter）
        void Press(int clicks)
        {
            var args = new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, System.Windows.Input.MouseButton.Left)
                { RoutedEvent = System.Windows.Input.Mouse.MouseDownEvent };
            typeof(System.Windows.Input.MouseButtonEventArgs).GetProperty("ClickCount")!.SetValue(args, clicks);
            Descendants(list.ItemContainerGenerator.ContainerFromIndex(1)).OfType<TextBlock>().First().RaiseEvent(args);
        }
        Press(1);
        Assert.Equal(Visibility.Collapsed, Shown(1));
        Press(2);
        Assert.Equal(Visibility.Visible, Shown(1));

        var box = Begin(1);
        Assert.Equal((Visibility.Visible, "50"), (Shown(1), box.Text));
        Capture(root, "macro-edit.png");
        foreach (var bad in new[] { "5a", "1.5", "-3", "5 0", "５" })
        {
            box.Text = bad;
            Assert.Equal("50", box.Text);
        }
        box.Text = "120";
        panel.EndDelayEdit(save: true);
        root.UpdateLayout();
        Assert.EndsWith("等待 120 毫秒", Row(1));
        Assert.EndsWith("等待 0 毫秒", Row(0));

        foreach (var (text, save) in new[] { ("300", false), ("", true), ("10001", true) })
        {
            Begin(1).Text = text;
            panel.EndDelayEdit(save);
            root.UpdateLayout();
            Assert.EndsWith("等待 120 毫秒", Row(1));
            Assert.Equal(Visibility.Collapsed, Shown(1));
        }
    }

    static IEnumerable<DependencyObject> Descendants(DependencyObject parent) =>
        Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(parent)).Select(i => VisualTreeHelper.GetChild(parent, i))
            .SelectMany(child => Descendants(child).Prepend(child));

    static void PumpUntil(Func<bool> done)
    {
        var limit = DateTime.UtcNow.AddSeconds(15); // 魚可能剛好停下來休息
        while (!done())
        {
            Assert.True(DateTime.UtcNow < limit, "等待逾時");
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
            Thread.Sleep(5);
        }
    }

    static MacroStore SampleMacros()
    {
        var store = new MacroStore(Path.Combine(Directory.CreateTempSubdirectory("aula-ui-").FullName, "macros.json"));
        store.Save([Macro.Create() with { Name = "範例", Hotkey = new(true, true, false, 0x31), Target = "notepad",
            Steps = [new(0x41, 30, false, true, 0), new(0x41, 30, false, false, 50)] }]);
        return store;
    }

    // 在螢幕範圍外真正顯示，確認視窗高度剛好容納內容
    static void CaptureShown(Window window, string path)
    {
        (window.WindowStartupLocation, window.Left, window.Top, window.ShowActivated) = (WindowStartupLocation.Manual, -10000, -10000, false);
        window.Show();
        window.UpdateLayout();
        var content = (FrameworkElement)window.Content;
        Assert.InRange(window.ActualHeight, 150, 400);
        Assert.InRange(window.ActualHeight - content.ActualHeight, -1, 1);
        Assert.InRange(window.ActualWidth - content.ActualWidth, -1, 1);
        Capture(content, path);
        window.Close();
    }

    // 不顯示視窗，只繪製內容
    static void CaptureContent(Window window, string path)
    {
        var content = (FrameworkElement)window.Content;
        window.Content = null;
        System.Windows.Documents.TextElement.SetFontSize(content, window.FontSize);
        content.Measure(new Size(window.Width, double.PositiveInfinity));
        content.Arrange(new Rect(0, 0, window.Width, content.DesiredSize.Height));
        content.UpdateLayout();
        Capture(content, path);
        window.Close();
    }

    static void Capture(FrameworkElement root, string path)
    {
        var image = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        image.Render(root);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(image));
        using var file = File.Create(path);
        png.Save(file);
    }
}
