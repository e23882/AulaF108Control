using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AulaF108.Core;
using AulaF108.Hardware;
using AulaF108.Macros;
using AulaF108.Onboard;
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
        public bool Disposed;
        public void Send(byte[] packet) { if (fail) throw new IOException("拔線"); First.TrySetResult(packet); }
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
        var engine = new LightEngine(() => keyboard, vendor);
        var failed = new TaskCompletionSource<Exception>();
        engine.Failed += failed.SetResult;
        await engine.StartAsync();
        Assert.Equal("拔線", (await failed.Task.WaitAsync(TimeSpan.FromSeconds(5))).Message);
        await engine.StopAsync();
        Assert.True(keyboard.Disposed);
        Assert.Equal(1, vendor.Resumed);
    }

    [Fact]
    public void Window_renders_without_touching_hardware()
    {
        Exception? error = null;
        var vendor = new FakeVendor();
        var thread = new Thread(() =>
        {
            try
            {
                var store = new ProfileStore(Path.Combine(Path.GetTempPath(), "aula-none-" + Guid.NewGuid()));
                var window = new MainWindow(new LightEngine(() => throw new InvalidOperationException(), vendor), store, SampleMacros(),
                    new OnboardService(() => throw new InvalidOperationException(), vendor, Path.GetTempPath()));
                ((ComboBox)window.FindName("EffectBox")).SelectedIndex = 2;
                var root = (FrameworkElement)window.Content;
                window.Content = null;
                System.Windows.Documents.TextElement.SetFontFamily(root, window.FontFamily);
                System.Windows.Documents.TextElement.SetFontSize(root, window.FontSize);
                root.Measure(new Size(1104, 601));
                root.Arrange(new Rect(0, 0, 1104, 601));
                root.UpdateLayout();
                Capture(root, "window.png");
                ((TabControl)window.FindName("Tabs")).SelectedIndex = 1;
                root.UpdateLayout();
                Capture(root, "macro.png");
                ((TabControl)window.FindName("Tabs")).SelectedIndex = 2;
                root.UpdateLayout();
                Capture(root, "onboard.png");
                ((MacroPanel)window.FindName("MacroTab")).Shutdown();
            }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(error);
        Assert.Equal(0, vendor.Paused);
    }

    static MacroStore SampleMacros()
    {
        var store = new MacroStore(Path.Combine(Directory.CreateTempSubdirectory("aula-ui-").FullName, "macros.json"));
        store.Save([Macro.Create() with { Name = "範例", Hotkey = new(true, true, false, 0x31), Target = "notepad",
            Steps = [new(0x41, 30, false, true, 0), new(0x41, 30, false, false, 50)] }]);
        return store;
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
