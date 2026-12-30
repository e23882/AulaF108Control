using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using AulaF108.Ui;

namespace AulaF108.Macros;

public partial class MacroPanel : UserControl
{
    enum Capture { None, Hotkey, Steps }

    /// <summary>動作清單的一列；ToString 供螢幕閱讀器朗讀。</summary>
    sealed record StepRow(string Number, string Text, int Delay)
    {
        public static StepRow Of(MacroStep step, int index) =>
            new($"{index + 1}. ", $"{(step.Down ? "按下" : "放開")} {NativeInput.NameOf(step)}　等待 ", step.DelayMs);
        public override string ToString() => $"{Number}{Text}{Delay} 毫秒";
    }

    /// <summary>正在編輯等待時間的那一列；LastText 是最後一次合法的輸入。</summary>
    sealed record DelayEdit(int Index, TextBox Box, UIElement Frame, UIElement Label, string LastText);

    const string AnyLabel = "（所有程式）";
    readonly Stopwatch clock = Stopwatch.StartNew();
    MacroStore? store;
    MacroRunner? runner;
    ImmutableList<Macro> macros = [];
    Macro draft = Macro.Create();
    Recording recording = Recording.Start(0);
    Capture capture;
    ObservableCollection<StepRow> rows = [];
    DelayEdit? edit;
    bool loading, dirty;

    public MacroPanel()
    {
        loading = true;
        InitializeComponent();
        loading = false;
        Show(draft);
    }

    public void Initialize(MacroStore macroStore)
    {
        store = macroStore;
        try { macros = store.Load(); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { Status.Text = ex.Message; }
        RefreshList(macros.FirstOrDefault());
        // 只處理本程式自己的視窗訊息，不是全域鍵盤攔截
        ComponentDispatcher.ThreadFilterMessage += OnThreadMessage;
    }

    public void Shutdown()
    {
        ComponentDispatcher.ThreadFilterMessage -= OnThreadMessage;
        runner?.Dispose();
        runner = null;
    }

    /// <summary>停用巨集；視窗縮到系統匣時呼叫，避免看不到狀態時誤觸。</summary>
    public void DisableMacros()
    {
        if (runner is null) return;
        runner.Dispose();
        runner = null;
        Status.Text = "巨集已停用。";
        ShowEnabled();
    }

    public void WindowDeactivated() => EndCapture();

    public bool ConfirmDiscard() => !dirty ||
        Prompt.Ask("尚未儲存", "這個巨集有未儲存的變更，要捨棄嗎？", "捨棄變更", "繼續編輯");

    void Show(Macro macro)
    {
        EndCapture();
        loading = true;
        draft = macro;
        NameBox.Text = macro.Name;
        RepeatBox.Text = macro.Repeat.ToString();
        TargetBox.Text = macro.Target == MacroRules.AnyProgram ? AnyLabel : macro.Target;
        HotkeyButton.Content = NativeInput.NameOf(macro.Hotkey);
        ShowSteps(macro.Steps);
        loading = false;
        dirty = false;
    }

    void ShowSteps(IEnumerable<MacroStep> steps)
    {
        edit = null;
        rows = new(steps.Select(StepRow.Of));
        StepList.ItemsSource = rows;
        if (StepList.Items.Count > 0) StepList.ScrollIntoView(StepList.Items[^1]);
    }

    void RefreshList(Macro? selected)
    {
        loading = true;
        MacroList.ItemsSource = macros;
        MacroList.SelectedItem = selected;
        loading = false;
        Show(selected ?? Macro.Create());
    }

    void List_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (loading || MacroList.SelectedItem is not Macro next) return;
        if (ConfirmDiscard()) { Show(next); return; }
        loading = true;
        MacroList.SelectedItem = macros.FirstOrDefault(m => m.Id == draft.Id);
        loading = false;
    }

    void New_Click(object sender, RoutedEventArgs e)
    {
        if (ConfirmDiscard()) RefreshList(null);
    }

    void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (MacroList.SelectedItem is not Macro macro) return;
        if (!Prompt.Ask("刪除巨集", $"要刪除「{macro.Name}」嗎？", "刪除")) return;
        var next = macros.RemoveAll(m => m.Id == macro.Id);
        if (Commit(next, $"已刪除「{macro.Name}」。")) RefreshList(next.FirstOrDefault());
    }

    void Save_Click(object sender, RoutedEventArgs e)
    {
        EndCapture();
        var target = TargetBox.Text.Trim();
        var macro = draft with
        {
            Name = NameBox.Text.Trim(),
            Repeat = int.TryParse(RepeatBox.Text, out var n) ? n : 0,
            Target = target == AnyLabel ? MacroRules.AnyProgram
                : target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? target[..^4] : target,
        };
        if (MacroRules.Validate(macro, macros) is { } error) { Status.Text = error; return; }
        var index = macros.FindIndex(m => m.Id == macro.Id);
        var next = index < 0 ? macros.Add(macro) : macros.SetItem(index, macro);
        if (Commit(next, $"已儲存「{macro.Name}」。" + (runner is null ? "巨集尚未啟用。" : ""))) RefreshList(macro);
    }

    bool Commit(ImmutableList<Macro> next, string message)
    {
        try { store?.Save(next); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Status.Text = "無法儲存：" + ex.Message; return false; }
        macros = next;
        Status.Text = message;
        runner?.Update(next);
        return true;
    }

    void Enable_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (runner is null)
            {
                runner = new MacroRunner(macros);
                runner.Message += text => Status.Text = text;
                Status.Text = "巨集已啟用，只在適用程式的視窗中觸發。Ctrl+Alt+Backspace 可緊急停止。";
            }
            else DisableMacros();
        }
        catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception) { Status.Text = ex.Message; }
        ShowEnabled();
    }

    void ShowEnabled()
    {
        EnableButton.Content = runner is null ? "啟用巨集" : "停用巨集";
        StateBadge.Content = runner is null ? "未啟用" : "已啟用";
        StateBadge.Tag = runner is null ? null : "Active";
    }

    void Field_Changed(object sender, TextChangedEventArgs e) { if (!loading) dirty = true; }

    void Target_Opened(object? sender, EventArgs e)
    {
        var text = TargetBox.Text;
        var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Process.GetProcesses())
            using (p)
                try { if (p.MainWindowHandle != 0 && p.Id != Environment.ProcessId) names.Add(p.ProcessName); }
                catch (InvalidOperationException) { /* 程式剛好結束，不用列出 */ }
        loading = true;
        TargetBox.ItemsSource = names.Append(AnyLabel).ToList();
        TargetBox.Text = text;
        loading = false;
    }

    void Hotkey_Click(object sender, RoutedEventArgs e)
    {
        var start = capture != Capture.Hotkey;
        EndCapture();
        if (!start) return;
        capture = Capture.Hotkey;
        HotkeyButton.Content = "請按快捷鍵…（Esc 取消）";
    }

    void Record_Click(object sender, RoutedEventArgs e)
    {
        var start = capture != Capture.Steps;
        EndCapture();
        if (!start) return;
        capture = Capture.Steps;
        recording = Recording.Start(clock.ElapsedMilliseconds);
        RecordButton.Content = "停止錄製";
        Status.Text = "錄製中，請按鍵；完成後用滑鼠按「停止錄製」。切換視窗也會停止。";
        StepList.ItemsSource = null;
        StepList.Focus();
    }

    void EndCapture()
    {
        var ended = capture;
        capture = Capture.None;
        if (ended == Capture.Hotkey) HotkeyButton.Content = NativeInput.NameOf(draft.Hotkey);
        if (ended != Capture.Steps) return;
        RecordButton.Content = "開始錄製";
        var steps = recording.Finish();
        if (steps.IsEmpty) { ShowSteps(draft.Steps); Status.Text = "沒有錄到按鍵，保留原本的動作。"; }
        else { SetSteps(steps); Status.Text = $"已錄製 {steps.Count} 個動作，記得儲存。"; }
    }

    void OnThreadMessage(ref MSG message, ref bool handled)
    {
        if (capture == Capture.None || message.message is < 0x100 or > 0x109) return;
        handled = true;
        if (message.message is not (0x100 or 0x101 or 0x104 or 0x105)) return;
        var down = message.message is 0x100 or 0x104;
        var (vk, scan, extended) = NativeInput.Decode(message.wParam, message.lParam);
        if (capture == Capture.Steps)
        {
            recording = recording.Add(vk, scan, extended, down, clock.ElapsedMilliseconds);
            ShowSteps(recording.Steps);
        }
        else if (down && !Hotkey.IsModifier(vk)) SetHotkey(NativeInput.CurrentHotkey(vk));
    }

    void SetHotkey(Hotkey hotkey)
    {
        var cancelled = hotkey == new Hotkey(false, false, false, 0x1B);
        if (!cancelled && !hotkey.IsAllowed) { Status.Text = MacroRules.Validate(draft with { Name = "x", Hotkey = hotkey }, []); return; }
        if (!cancelled) { draft = draft with { Hotkey = hotkey }; dirty = true; }
        EndCapture();
    }

    void SetSteps(ImmutableList<MacroStep> steps)
    {
        draft = draft with { Steps = steps };
        dirty = true;
        ShowSteps(steps);
    }

    HashSet<int> SelectedSteps() => [.. Enumerable.Range(0, StepList.Items.Count)
        .Where(i => StepList.SelectedItems.Contains(StepList.Items[i]))];

    void Steps_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || e.OriginalSource is not DependencyObject source
            || ItemsControl.ContainerFromElement(StepList, source) is not { } row) return;
        BeginDelayEdit(StepList.ItemContainerGenerator.IndexFromContainer(row));
        e.Handled = true;
    }

    internal void BeginDelayEdit(int index)
    {
        // 錄製中的清單還不是 draft 的內容，不可編輯
        if (capture != Capture.None || edit?.Index == index) return;
        EndDelayEdit(save: true);
        if (StepList.ItemContainerGenerator.ContainerFromIndex(index) is not { } row || FindEditor(row) is not { } box) return;
        var frame = (Border)box.Parent;
        var panel = (Panel)frame.Parent;
        var text = draft.Steps[index].DelayMs.ToString();
        edit = new DelayEdit(index, box, frame, panel.Children[panel.Children.IndexOf(frame) - 1], text);
        edit.Label.Visibility = Visibility.Collapsed;
        box.Text = text;
        frame.Visibility = Visibility.Visible;
        box.UpdateLayout();
        box.Focus();
        box.SelectAll();
    }

    /// <summary>結束編輯；內容無效時保留原本的時間。</summary>
    internal void EndDelayEdit(bool save)
    {
        if (edit is not { } ending) return;
        edit = null; // 先清除，收起輸入框時會再觸發 LostFocus
        ending.Frame.Visibility = Visibility.Collapsed;
        ending.Label.Visibility = Visibility.Visible;
        if (!save) return;
        if (!int.TryParse(ending.Box.Text, out var delay) || delay is < 0 or > MacroRules.MaxDelayMs)
        {
            Status.Text = $"等待時間須為 0 到 {MacroRules.MaxDelayMs} 的整數（毫秒），已保留原本的設定。";
            return;
        }
        var step = draft.Steps[ending.Index];
        if (step.DelayMs == delay) return;
        var changed = step with { DelayMs = delay };
        draft = draft with { Steps = draft.Steps.SetItem(ending.Index, changed) };
        dirty = true;
        // 只換這一列，保留捲動位置與其他列的選取
        var selected = StepList.SelectedItems.Contains(rows[ending.Index]);
        rows[ending.Index] = StepRow.Of(changed, ending.Index);
        if (selected) StepList.SelectedItems.Add(rows[ending.Index]);
        Status.Text = $"第 {ending.Index + 1} 個動作的等待時間已改為 {delay} 毫秒，記得儲存。";
    }

    void StepDelay_Changed(object sender, TextChangedEventArgs e)
    {
        if (edit is not { } current || sender != current.Box) return;
        // 打字、空白鍵、貼上與拖放都會經過這裡；含有非數字就還原
        if (current.Box.Text.All(char.IsAsciiDigit)) { edit = current with { LastText = current.Box.Text }; return; }
        var caret = current.Box.CaretIndex;
        current.Box.Text = current.LastText;
        current.Box.CaretIndex = Math.Clamp(caret - 1, 0, current.LastText.Length);
    }

    void StepDelay_KeyDown(object sender, KeyEventArgs e)
    {
        if (edit is not { } current || e.Key is not (Key.Enter or Key.Escape)) return;
        e.Handled = true;
        EndDelayEdit(save: e.Key == Key.Enter);
        StepList.UpdateLayout();
        (StepList.ItemContainerGenerator.ContainerFromIndex(current.Index) as UIElement)?.Focus();
    }

    void StepDelay_LostFocus(object sender, RoutedEventArgs e)
    {
        if (sender == edit?.Box) EndDelayEdit(save: true);
    }

    static TextBox? FindEditor(DependencyObject parent)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if ((child as TextBox ?? FindEditor(child)) is { } found) return found;
        }
        return null;
    }

    void RemoveSteps_Click(object sender, RoutedEventArgs e)
    {
        EndCapture();
        var selected = SelectedSteps();
        if (selected.Count > 0) SetSteps([.. draft.Steps.Where((_, i) => !selected.Contains(i))]);
    }

    void Delay_Click(object sender, RoutedEventArgs e)
    {
        EndCapture();
        if (!int.TryParse(DelayBox.Text, out var delay) || delay is < 0 or > MacroRules.MaxDelayMs)
        {
            Status.Text = $"延遲須為 0 到 {MacroRules.MaxDelayMs} 毫秒。";
            return;
        }
        var selected = SelectedSteps();
        SetSteps([.. draft.Steps.Select((s, i) => selected.Count == 0 || selected.Contains(i) ? s with { DelayMs = delay } : s)]);
    }
}
