using System.Drawing;
using System.Drawing.Drawing2D;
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
        icon = new Forms.NotifyIcon { Icon = Draw(), Text = Name, ContextMenuStrip = menu, Visible = true };
        icon.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) open(); };
    }

    // 簡單的鍵盤圖案；只建立一次，圖示資源在程式結束時由系統回收
    static Icon Draw()
    {
        using var bitmap = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bitmap))
        using (var pen = new Pen(Color.FromArgb(0x4C, 0xC2, 0xFF), 3))
        using (var keys = new SolidBrush(Color.White))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.FillRectangle(Brushes.Black, 2, 7, 28, 18);
            g.DrawRectangle(pen, 2, 7, 28, 18);
            for (var x = 7; x <= 22; x += 5) g.FillRectangle(keys, x, 12, 3, 3);
            g.FillRectangle(keys, 9, 18, 14, 3);
        }
        return Icon.FromHandle(bitmap.GetHicon());
    }

    public void Dispose()
    {
        icon.Visible = false; // 不先隱藏的話，圖示會殘留在系統匣
        icon.ContextMenuStrip?.Dispose();
        icon.Dispose();
    }
}
