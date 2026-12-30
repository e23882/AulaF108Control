using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

// AULA F108 (258A:010C, model 0xBA)：只使用「型號查詢」與「直接控色」兩種指令。
public sealed class Keyboard : IDisposable
{
    public const int LedCount = 126; // 0x17A bytes / 3
    const int Size = 520;
    const byte Model = 0xBA;
    IntPtr handle;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr CreateFile(string n, uint a, int s, IntPtr p, int c, int f, IntPtr t);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("hid.dll", SetLastError = true)] static extern bool HidD_SetFeature(IntPtr h, byte[] b, int n);
    [DllImport("hid.dll", SetLastError = true)] static extern bool HidD_GetFeature(IntPtr h, byte[] b, int n);

    public Keyboard(string path)
    {
        handle = CreateFile(path, 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        if (handle == new IntPtr(-1)) throw new IOException("無法開啟鍵盤，錯誤碼 " + Marshal.GetLastWin32Error());
        byte[] q = new byte[Size];
        q[0] = 6; q[1] = 0x82; q[2] = 1; q[4] = 1; q[6] = 6;
        byte[] r = new byte[Size];
        r[0] = 6;
        bool ok = HidD_SetFeature(handle, q, Size);
        System.Threading.Thread.Sleep(50);
        ok = ok && HidD_GetFeature(handle, r, Size);
        if (!ok || r[1] != 0x82 || r[13] != Model)
        {
            Dispose();
            throw new IOException("型號查詢失敗，或不是預期的 0xBA 鍵盤");
        }
    }

    public bool Light(int led)
    {
        byte[] b = new byte[Size];
        b[0] = 6; b[1] = 8; b[4] = 1; b[6] = 0x7A; b[7] = 1;
        for (int c = 0; c < 3; c++) b[8 + led * 3 + c] = 255;
        return HidD_SetFeature(handle, b, Size);
    }

    public void Dispose()
    {
        if (handle != IntPtr.Zero && handle != new IntPtr(-1)) CloseHandle(handle);
        handle = IntPtr.Zero;
    }
}

public sealed class Entry
{
    public readonly int Led; public readonly int Scan; public readonly string Name;
    public Entry(int led, int scan, string name) { Led = led; Scan = scan; Name = name; }
}

public sealed class MapperForm : Form, IMessageFilter
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetKeyNameText(int l, StringBuilder b, int n);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, int m, IntPtr w, IntPtr l);

    readonly Keyboard keyboard; readonly string csv;
    readonly Label title = new Label(); readonly Label info = new Label();
    readonly Timer timer = new Timer();
    List<Entry> entries;

    public MapperForm(Keyboard keyboard, string csv)
    {
        this.keyboard = keyboard; this.csv = csv; entries = ReadMap(csv);
        Text = "AULA F108 燈號對照工具"; ClientSize = new Size(620, 300);
        StartPosition = FormStartPosition.CenterScreen; TopMost = true;
        Font = new Font("Microsoft JhengHei UI", 12);
        title.SetBounds(20, 15, 580, 45); title.Font = new Font(Font.FontFamily, 20, FontStyle.Bold);
        info.SetBounds(20, 65, 580, 150);
        Controls.Add(title); Controls.Add(info);
        AddButton("沒有燈亮／無法按", 20, delegate { Record(-1, ""); });
        AddButton("回上一顆", 220, delegate { Undo(); });
        AddButton("儲存並關閉", 420, delegate { Close(); });
        timer.Interval = 500; timer.Tick += delegate { Send(); };
        Shown += delegate { Application.AddMessageFilter(this); Activate(); timer.Start(); Render(""); };
        FormClosed += delegate { timer.Stop(); Application.RemoveMessageFilter(this); };
    }

    void AddButton(string text, int x, EventHandler click)
    {
        Button b = new Button(); b.Text = text; b.SetBounds(x, 230, 180, 45); b.TabStop = false;
        b.Click += click; Controls.Add(b);
    }

    int Current { get { return entries.Count; } }

    void Send()
    {
        if (Current < Keyboard.LedCount && !keyboard.Light(Current)) info.Text = "燈光指令失敗，請確認鍵盤仍以 USB 線連接。";
    }

    void Render(string note)
    {
        bool done = Current >= Keyboard.LedCount;
        title.Text = done ? "完成！可以關閉視窗" : "燈號 " + Current + " / " + (Keyboard.LedCount - 1);
        info.Text = "請按下鍵盤上亮白燈的那顆鍵。\n沒有燈亮，或亮的是 Win、Fn 鍵，請用滑鼠按左下方按鈕。\n已對應 "
            + entries.Count(e => e.Scan >= 0) + " 顆鍵\n" + note;
        if (!done) Send();
    }

    void Record(int scan, string name)
    {
        if (Current >= Keyboard.LedCount) return;
        Entry old = scan < 0 ? null : entries.FirstOrDefault(e => e.Scan == scan);
        if (old != null) { Render("「" + name + "」已對應燈號 " + old.Led + "，這次未記錄。"); return; }
        int led = Current;
        Replace(entries.Concat(new[] { new Entry(led, scan, name) }).ToList());
        Render(scan < 0 ? "燈號 " + led + "：略過" : "燈號 " + led + " = " + name);
    }

    void Undo()
    {
        if (entries.Count > 0) Replace(entries.Take(entries.Count - 1).ToList());
        Render("已退回上一顆");
    }

    void Replace(List<Entry> next)
    {
        try { File.WriteAllLines(csv, new[] { "led,scancode,name" }.Concat(next.Select(e => e.Led + "," + e.Scan + ",\"" + e.Name.Replace("\"", "\"\"") + "\"")), new UTF8Encoding(true)); entries = next; }
        catch (IOException ex) { MessageBox.Show(this, "無法儲存對照表：" + ex.Message); }
    }

    static List<Entry> ReadMap(string path)
    {
        if (!File.Exists(path)) return new List<Entry>();
        return File.ReadAllLines(path).Skip(1).Where(l => l.Length > 0).Select(l => l.Split(new[] { ',' }, 3))
            .Select(p => new Entry(int.Parse(p[0]), int.Parse(p[1]), p[2].Substring(1, p[2].Length - 2).Replace("\"\"", "\""))).ToList();
    }

    public bool PreFilterMessage(ref Message m)
    {
        if (m.Msg < 0x100 || m.Msg > 0x109) return false;
        long l = m.LParam.ToInt64();
        bool down = (m.Msg == 0x100 || m.Msg == 0x104) && (l & 0x40000000) == 0;
        bool printScreen = (m.Msg == 0x101 || m.Msg == 0x105) && m.WParam.ToInt64() == 0x2C; // 只會收到放開事件
        if (down || printScreen)
        {
            int scan = (int)((l >> 16) & 0x1FF); // 含 extended bit，可分辨數字鍵盤
            StringBuilder name = new StringBuilder(64);
            GetKeyNameText((int)(l & 0x01FF0000), name, 64);
            Record(scan, name.Length > 0 ? name.ToString() : "scan " + scan);
        }
        return true;
    }

    // 自動測試：Esc、重複的 Esc、Home、數字鍵盤 7、長按重複、PrintScreen
    public void RunCheck()
    {
        Timer t = new Timer(); t.Interval = 700; int step = 0;
        t.Tick += delegate
        {
            if (step++ == 0)
            {
                int[][] k = { new[]{0x100,0x1B,0x00010001}, new[]{0x100,0x1B,0x00010001}, new[]{0x100,0x24,0x01470001},
                              new[]{0x100,0x67,0x00470001}, new[]{0x100,0x41,0x401E0001}, new[]{0x101,0x2C,0x01370001} };
                foreach (int[] x in k) PostMessage(Handle, x[0], new IntPtr(x[1]), new IntPtr(x[2]));
            }
            else { t.Stop(); Close(); }
        };
        Shown += delegate { t.Start(); };
    }
}
