using System.Drawing;
using System.Windows;
using Forms = System.Windows.Forms;

namespace AulaF108.Ui;

/// <summary>系統匣圖示：點一下開啟視窗，右鍵選單可結束程式。須在 UI 執行緒使用。</summary>
public sealed class TrayIcon : IDisposable
{
    const string Name = "AULA F108 控制工具";
    readonly Forms.NotifyIcon icon;

    public TrayIcon(Action open, Action exit)
    {
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("開啟", null, (_, _) => open());
        menu.Items.Add("結束程式", null, (_, _) => exit());
        icon = new Forms.NotifyIcon { Icon = Load(), Text = Name, ContextMenuStrip = menu, Visible = true };
        icon.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) open(); };
    }

    // 取符合系統匣大小的那一張，避免縮放後模糊
    static Icon Load()
    {
        using var stream = Application.GetResourceStream(new Uri("pack://application:,,,/AulaF108.App;component/Assets/app.ico")).Stream;
        return new Icon(stream, Forms.SystemInformation.SmallIconSize);
    }

    public void Dispose()
    {
        icon.Visible = false; // 不先隱藏的話，圖示會殘留在系統匣
        icon.ContextMenuStrip?.Dispose();
        icon.Icon?.Dispose();
        icon.Dispose();
    }
}
