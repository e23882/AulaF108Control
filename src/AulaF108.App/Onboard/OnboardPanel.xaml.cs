using System.IO;
using System.Windows;
using System.Windows.Controls;
using AulaF108.Macros;
using Microsoft.Win32;

namespace AulaF108.Onboard;

public partial class OnboardPanel : UserControl
{
    sealed record Row(MacroKey Key, OnboardMacro Macro)
    {
        // 只顯示名稱與數量，不顯示內容，避免露出敏感資料
        public override string ToString() => $"{Key}　→　{(Macro.Name.Length > 0 ? Macro.Name : "（未命名）")}（{Macro.EventCount} 個動作）";
    }

    readonly TriggerMap map;
    OnboardService? service;
    MacroStore? store;
    Func<bool> lightsRunning = () => false;
    Func<Task> pauseLights = () => Task.CompletedTask, resumeLights = () => Task.CompletedTask;
    OnboardState? state;

    public bool Busy { get; private set; }

    public OnboardPanel()
    {
        InitializeComponent();
        map = new TriggerMap(KeyMap, PickKey);
        TargetKeyBox.ItemsSource = MacroKey.All;
        TargetKeyBox.SelectedItem = MacroKey.All.Single(k => k.Name == "Pause");
    }

    public void Initialize(OnboardService onboard, MacroStore macros, Func<bool> isLightRunning, Func<Task> pause, Func<Task> resume)
    {
        (service, store, lightsRunning, pauseLights, resumeLights) = (onboard, macros, isLightRunning, pause, resume);
        LoadMacros();
    }

    void TargetKey_Changed(object sender, SelectionChangedEventArgs e) => RenderMap();
    void RenderMap() => map.Render(state, TargetKeyBox.SelectedItem as MacroKey);

    void PickKey(MacroKey key)
    {
        TargetKeyBox.SelectedItem = key;
        // 清單同步到同一顆鍵；沒有巨集時取消選取，避免移除到別顆鍵的巨集
        KeyList.SelectedItem = KeyList.Items.OfType<Row>().FirstOrDefault(r => r.Key == key);
    }

    void Macros_Opened(object? sender, EventArgs e) => LoadMacros();

    void LoadMacros()
    {
        var selected = (MacroBox.SelectedItem as Macro)?.Id;
        try { MacroBox.ItemsSource = store?.Load(); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { Status.Text = ex.Message; }
        MacroBox.SelectedItem = MacroBox.Items.OfType<Macro>().FirstOrDefault(m => m.Id == selected);
    }

    void Show(OnboardState next)
    {
        state = next;
        KeyList.ItemsSource = MacroKey.All.Select(k => (Key: k, Macro: next.MacroOn(k))).Where(x => x.Macro is not null)
            .Select(x => new Row(x.Key, x.Macro!)).ToList();
        RenderMap();
    }

    async Task Run(string verb, string working, Func<OnboardService, Task<OnboardState>> work, Func<OnboardState, string> done)
    {
        if (service is null || Busy) return;
        if (lightsRunning()) { Status.Text = "正在讀寫鍵盤的燈光，請稍後再按「重新讀取」。"; return; }
        SetBusy(true, verb);
        LoadingText.Text = working;
        Status.Text = working;
        try
        {
            await pauseLights();
            var next = await work(service);
            Show(next);
            Status.Text = done(next);
        }
        catch (Exception ex)
        {
            state = null; // 狀態不確定時，必須重新讀取才能再寫入
            KeyList.ItemsSource = null;
            RenderMap();
            Status.Text = "操作失敗：" + ex.Message;
        }
        finally
        {
            await resumeLights(); // 恢復完成前維持忙碌，避免同時操作鍵盤
            SetBusy(false, verb);
        }
    }

    void SetBusy(bool busy, string verb)
    {
        Busy = busy;
        LoadingMask.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        LoadingBar.IsIndeterminate = busy; // 隱藏時不持續播放動畫
        StateBadge.Content = busy ? verb + "中" : state is null ? "待命" : verb + "完成";
        StateBadge.Tag = busy ? "Busy" : state is null ? null : "Active";
        ReadButton.IsEnabled = RestoreButton.IsEnabled = !busy;
        WriteButton.IsEnabled = RemoveButton.IsEnabled = !busy && state is not null;
    }

    static bool Confirm(string text) =>
        MessageBox.Show(text, "AULA F108", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;

    async void Read_Click(object sender, RoutedEventArgs e) => await ReadAsync();

    /// <summary>讀取鍵盤並更新清單。每次進入分頁時呼叫；讀寫進行中會略過。</summary>
    public Task ReadAsync() => Run("讀取", "載入中…", s => s.ReadAsync(),
        s => s.Macros.IsEmpty ? "讀取完成，鍵盤裡沒有巨集。" : $"讀取完成，鍵盤裡有 {s.Macros.Count} 個巨集。");

    async void Write_Click(object sender, RoutedEventArgs e)
    {
        if (MacroBox.SelectedItem is not Macro macro || TargetKeyBox.SelectedItem is not MacroKey key) { Status.Text = "請選擇巨集和觸發按鍵。"; return; }
        OnboardMacro encoded;
        try { encoded = OnboardMacro.From(macro); }
        catch (InvalidDataException ex) { Status.Text = ex.Message; return; }
        var old = state?.MacroOn(key);
        if (!Confirm($"要把「{macro.Name}」寫入鍵盤的 {key} 鍵嗎？\n" + (old is null ? $"{key} 原本的功能會被取代。" : $"{key} 現有的巨集「{old.Name}」會被取代。")
            + "\n寫入期間請勿拔除鍵盤。")) return;
        await Run("寫入", "正在備份並寫入，請勿拔除鍵盤…", s => s.ApplyAsync(x => x.Assign(key, encoded, macro.Repeat)), _ => $"已寫入 {key} 鍵，讀回比對相符。");
    }

    // 確保移除的是開啟選單的那一列
    void RowMenu_Opened(object sender, RoutedEventArgs e)
    {
        if (sender is ContextMenu { PlacementTarget: ListBoxItem row }) KeyList.SelectedItem = row.Content;
    }

    async void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (KeyList.SelectedItem is not Row row) { Status.Text = "請先在清單選擇要移除的巨集。"; return; }
        if (!Confirm($"要移除 {row.Key} 鍵的巨集「{row.Macro.Name}」，並恢復原本的按鍵功能嗎？")) return;
        await Run("寫入", "正在備份並移除，請勿拔除鍵盤…", s => s.ApplyAsync(x => x.Clear(row.Key)),
            _ => $"已移除 {row.Key} 鍵的巨集。備份檔仍保留它的內容：{service!.BackupRoot}");
    }

    async void Restore_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "選擇備份資料夾" };
        if (Directory.Exists(service?.BackupRoot)) dialog.InitialDirectory = service.BackupRoot;
        if (dialog.ShowDialog() != true || !Confirm($"要用這份備份取代鍵盤目前的按鍵設定與巨集嗎？\n{dialog.FolderName}")) return;
        await Run("寫入", "正在還原，請勿拔除鍵盤…", s => s.RestoreAsync(dialog.FolderName), _ => "還原完成，讀回比對相符。");
    }
}
