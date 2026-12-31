using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("Last dictation")]
[assembly: AssemblyProduct("Last dictation")]
[assembly: AssemblyVersion("1.0.0.0")]

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        // The options exist for testing only.
        string db = History.DefaultPath, t3 = null, instance = "", check = null;
        int hold = 20;
        for (int i = 0; i + 1 < args.Length; i += 2)
        {
            if (args[i] == "--db") db = Path.GetFullPath(args[i + 1]);
            else if (args[i] == "--t3-exe") t3 = args[i + 1];
            else if (args[i] == "--instance") instance = "." + args[i + 1];
            else if (args[i] == "--seconds") hold = int.Parse(args[i + 1]);
            else if (args[i] == "--check") check = args[i + 1];
            else if (args[i] == "--make-icon") { Glyph.SaveIco(args[i + 1]); return; }
        }
        if (check != null) { File.WriteAllText(check, Check(t3)); return; }
        bool first;
        using (new Mutex(true, "Local\\LastDictation" + instance, out first))
        {
            if (!first) return;
            Application.EnableVisualStyles();
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += delegate { }; // stay in the tray whatever happens
            using (var tray = new Tray(db, t3, hold)) Application.Run(tray);
        }
    }

    /// "--check file.txt": only looks at the open T3 Code windows and writes down what it recognizes, never any text.
    static string Check(string t3)
    {
        var report = new StringBuilder();
        Win.EnumWindows(delegate(IntPtr h, IntPtr l)
        {
            if (!Tray.IsT3(h, t3)) return true;
            var finder = new MessageBoxFinder();
            bool empty = finder.FindEmpty(h);
            report.AppendLine(Win.ExeOf(h) + ": message boxes on screen: " + finder.Count + ", completely empty: " + (empty ? "yes" : "no or not sure"));
            return true;
        }, IntPtr.Zero);
        return report.Length == 0 ? "No open T3 Code window found.\r\n" : report.ToString();
    }
}

static class Win
{
    public delegate void EventProc(IntPtr hook, uint ev, IntPtr hwnd, int obj, int child, uint thread, uint time);
    [DllImport("user32.dll")] public static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr mod, EventProc proc, uint pid, uint tid, uint flags);
    [DllImport("user32.dll")] public static extern bool UnhookWinEvent(IntPtr hook);
    public delegate bool WindowProc(IntPtr hwnd, IntPtr arg);
    [DllImport("user32.dll")] public static extern bool EnumWindows(WindowProc proc, IntPtr arg);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] static extern uint SendInput(uint n, Input[] inputs, int size);
    [StructLayout(LayoutKind.Sequential)] public struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string cls, string title);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out Rect r);
    [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr h);
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr h, uint flags, StringBuilder s, ref int size);

    [StructLayout(LayoutKind.Sequential)] struct Key { public ushort Vk, Scan; public uint Flags, Time; public IntPtr Extra; }
    [StructLayout(LayoutKind.Sequential)] struct Mouse { public int X, Y; public uint Data, Flags, Time; public IntPtr Extra; }
    [StructLayout(LayoutKind.Explicit)] struct Both { [FieldOffset(0)] public Key Key; [FieldOffset(0)] public Mouse Mouse; }
    [StructLayout(LayoutKind.Sequential)] struct Input { public uint Type; public Both U; }

    public static string ClassOf(IntPtr h)
    {
        var s = new StringBuilder(256);
        GetClassName(h, s, s.Capacity);
        return s.ToString();
    }

    public static string ExeOf(IntPtr h)
    {
        uint pid;
        GetWindowThreadProcessId(h, out pid);
        IntPtr p = OpenProcess(0x1000 /* limited query */, false, pid);
        if (p == IntPtr.Zero) return "";
        var s = new StringBuilder(1024);
        int n = s.Capacity;
        bool ok = QueryFullProcessImageName(p, 0, s, ref n);
        CloseHandle(p);
        return ok ? Path.GetFileName(s.ToString()) : "";
    }

    public static bool ModifierHeld()
    {
        foreach (int k in new[] { 0x10, 0x11, 0x12, 0x5B, 0x5C }) if (GetAsyncKeyState(k) < 0) return true;
        return false;
    }

    /// Ctrl+Shift+V: T3 Code's "paste as text", so long dictations stay text and don't become an attachment.
    public static void SendPaste()
    {
        ushort[] keys = { 0x11, 0x10, 0x56, 0x56, 0x10, 0x11 };
        var inputs = new Input[6];
        for (int i = 0; i < 6; i++)
        {
            inputs[i].Type = 1;
            inputs[i].U.Key.Vk = keys[i];
            inputs[i].U.Key.Flags = i < 3 ? 0u : 2u;
        }
        SendInput(6, inputs, Marshal.SizeOf(typeof(Input)));
    }
}

class Tray : ApplicationContext
{
    // The taskbar, the hidden-icons flyout and Windows' own switching screens are not "the last used window".
    static readonly string[] Ignored = { "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "NotifyIconOverflowWindow",
        "TopLevelWindowForOverflowXamlIsland", "XamlExplorerHostIslandWindow", "ForegroundStaging", "" };

    readonly string db, t3Exe;
    readonly NotifyIcon icon = new NotifyIcon();
    readonly Form owner = new Form();   // never shown; owns the clipboard while our text is on it
    readonly Clip clip;
    readonly System.Windows.Forms.Timer giveBack = new System.Windows.Forms.Timer();
    readonly int hold;
    readonly Note note = new Note();
    readonly Win.EventProc onForeground;
    readonly IntPtr hook;
    IntPtr last;
    bool busy;
    readonly Stopwatch sinceClick = new Stopwatch();

    public Tray(string db, string t3Exe, int holdSeconds)
    {
        this.db = db;
        this.t3Exe = t3Exe;
        hold = holdSeconds;
        clip = new Clip(owner.Handle);
        giveBack.Tick += delegate { giveBack.Interval = 500; if (clip.Restore()) giveBack.Stop(); };

        onForeground = delegate(IntPtr k, uint e, IntPtr h, int o, int c, uint t, uint m) { Remember(h); };
        Remember(Win.GetForegroundWindow());
        hook = Win.SetWinEventHook(3, 3, IntPtr.Zero, onForeground, 0, 0, 2 /* skip our own windows */);

        icon.Text = "Last dictation";
        var menu = new ContextMenuStrip();
        menu.Items.Add("Quit", null, delegate { ExitThread(); });
        icon.ContextMenuStrip = menu;
        icon.MouseUp += delegate(object s, MouseEventArgs e) { if (e.Button == MouseButtons.Left) Click(); };
        Redraw();
        icon.Visible = true;
        SystemEvents.UserPreferenceChanged += OnPreference;
        SystemEvents.DisplaySettingsChanged += OnDisplay;
    }

    void Remember(IntPtr h)
    {
        if (h == IntPtr.Zero || Array.IndexOf(Ignored, Win.ClassOf(h)) >= 0) return;
        last = h;
    }

    void OnPreference(object s, UserPreferenceChangedEventArgs e) { Redraw(); }
    void OnDisplay(object s, EventArgs e) { Redraw(); }

    void Redraw()
    {
        Icon old = icon.Icon;
        icon.Icon = Glyph.Make(SystemInformation.SmallIconSize.Width, Glyph.LightTaskbar ? Color.Black : Color.White);
        if (old != null) { Win.DestroyIcon(old.Handle); old.Dispose(); }
    }

    async void Click()
    {
        // The second half of a double click, or a click while still working on the last one.
        if (busy || (sinceClick.IsRunning && sinceClick.ElapsedMilliseconds < SystemInformation.DoubleClickTime + 100)) return;
        busy = true;
        sinceClick.Restart();
        try { note.Show(await Run()); }
        catch (Exception) { note.Show("Something went wrong. Try again"); }
        finally
        {
            busy = false;
            if (clip.OnLoan && !giveBack.Enabled) StartGiveBack();
        }
    }

    void StartGiveBack()
    {
        giveBack.Stop();
        giveBack.Interval = hold * 1000;
        giveBack.Start();
    }

    async Task<string> Run()
    {
        IntPtr target = last;
        string text = null;
        HistoryStatus status = await Task.Run(() => History.Latest(db, out text));
        if (status == HistoryStatus.Nothing) return "No dictation found";
        if (status == HistoryStatus.Error) return "Couldn't read Handy's history";

        MessageBoxFinder box = null;
        if (IsT3(target, t3Exe) && await BringBack(target))
        {
            var finder = new Task<MessageBoxFinder>(() =>
            {
                var f = new MessageBoxFinder();
                return f.FindEmpty(target) && f.Focus() ? f : null;
            });
            finder.Start(TaskScheduler.Default);
            if (await Task.WhenAny(finder, Task.Delay(4000)) == finder) box = finder.Result;
        }

        giveBack.Stop();
        if (!clip.Lend(text))
        {
            if (clip.OnLoan) StartGiveBack();
            return "Clipboard is busy. Try again";
        }

        if (box != null)
        {
            for (int i = 0; i < 20 && Win.ModifierHeld(); i++) await Task.Delay(50);
            if (!Win.ModifierHeld() && Win.GetForegroundWindow() == target)
            {
                Win.SendPaste();
                if (await Task.Run(() => box.WaitForText()))
                {
                    await Task.Delay(150);
                    if (!clip.Restore()) { giveBack.Interval = 500; giveBack.Start(); }
                    return "Pasted";
                }
            }
        }
        StartGiveBack();
        return "Copied for " + hold + " seconds";
    }

    public static bool IsT3(IntPtr h, string t3Exe)
    {
        if (h == IntPtr.Zero || !Win.IsWindowVisible(h) || Win.IsIconic(h)) return false;
        string exe = Win.ExeOf(h);
        return t3Exe != null ? exe.Equals(t3Exe, StringComparison.OrdinalIgnoreCase)
            : Regex.IsMatch(exe, @"^T3 Code( \([^)]*\))?\.exe$", RegexOptions.IgnoreCase); // also "(Beta)" and "(Nightly)"
    }

    static async Task<bool> BringBack(IntPtr h)
    {
        for (int i = 0; i < 15; i++)
        {
            if (Win.GetForegroundWindow() == h) return true;
            Win.SetForegroundWindow(h);
            await Task.Delay(40);
        }
        return false;
    }

    protected override void ExitThreadCore()
    {
        giveBack.Stop();
        for (int i = 0; i < 10 && !clip.Restore(); i++) Thread.Sleep(50);
        SystemEvents.UserPreferenceChanged -= OnPreference;
        SystemEvents.DisplaySettingsChanged -= OnDisplay;
        Win.UnhookWinEvent(hook);
        icon.Visible = false;
        icon.Dispose();
        base.ExitThreadCore();
    }
}

/// The small message above the taskbar. It never takes focus and clicks go through it.
class Note : Form
{
    readonly System.Windows.Forms.Timer hide = new System.Windows.Forms.Timer { Interval = 1800 };
    string message = "";

    public Note()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        DoubleBuffered = true;
        Text = "Last dictation";
        hide.Tick += delegate { hide.Stop(); Hide(); };
    }

    protected override bool ShowWithoutActivation { get { return true; } }

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams p = base.CreateParams;
            p.ExStyle |= 0x08000000 | 0x80 | 0x8 | 0x20 | 0x80000; // no activate, tool window, topmost, click-through
            return p;
        }
    }

    public void Show(string text)
    {
        message = Text = text;
        bool light = Glyph.LightTaskbar;
        BackColor = light ? Color.FromArgb(249, 249, 249) : Color.FromArgb(44, 44, 44);
        ForeColor = light ? Color.FromArgb(26, 26, 26) : Color.White;
        Point mouse = Cursor.Position;
        Rectangle area = Screen.FromPoint(mouse).WorkingArea;
        Location = area.Location; // so the size below fits that screen
        float scale = Win.GetDpiForWindow(Handle) / 96f;
        Font = new Font("Segoe UI", 12 * scale, GraphicsUnit.Pixel);
        Size t = TextRenderer.MeasureText(message, Font);
        Size = new Size(t.Width + (int)(20 * scale), t.Height + (int)(14 * scale));
        int gap = (int)(10 * scale);
        Left = Math.Max(area.Left + gap, Math.Min(mouse.X - Width / 2, area.Right - Width - gap));
        int floor = area.Bottom;
        IntPtr flyout = Win.FindWindow("TopLevelWindowForOverflowXamlIsland", null);
        Win.Rect r;
        if (flyout != IntPtr.Zero && Win.IsWindowVisible(flyout) && Win.GetWindowRect(flyout, out r) && r.Top > area.Top + Height + gap)
            floor = Math.Min(floor, r.Top); // hidden-icons flyout still open: stay above it
        Top = floor - Height - gap;
        Opacity = 0.97;
        Invalidate();
        hide.Stop();
        Show();
        hide.Start();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        using (var pen = new Pen(Color.FromArgb(128, 128, 128))) e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        TextRenderer.DrawText(e.Graphics, message, Font, ClientRectangle, ForeColor,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }
}

/// The icon: a clipboard with a sound wave on it.
static class Glyph
{
    public static bool LightTaskbar
    {
        get
        {
            object v = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "SystemUsesLightTheme", 0);
            return v is int && (int)v == 1;
        }
    }

    static Bitmap Draw(int size, Color color)
    {
        var bmp = new Bitmap(size, size);
        using (Graphics g = Graphics.FromImage(bmp))
        using (var pen = new Pen(color, 1.3f))
        using (var bar = new Pen(color, 1.5f))
        using (var fill = new SolidBrush(color))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.ScaleTransform(size / 16f, size / 16f);
            pen.LineJoin = LineJoin.Round;
            bar.StartCap = bar.EndCap = LineCap.Round;
            using (var p = new GraphicsPath())
            {
                p.AddArc(2, 2.5f, 3, 3, 180, 90);
                p.AddArc(11, 2.5f, 3, 3, 270, 90);
                p.AddArc(11, 12, 3, 3, 0, 90);
                p.AddArc(2, 12, 3, 3, 90, 90);
                p.CloseFigure();
                g.DrawPath(pen, p);
            }
            g.FillRectangle(fill, 5, 0.8f, 6, 3.2f);
            g.DrawLine(bar, 5, 8.2f, 5, 10.3f);
            g.DrawLine(bar, 8, 6.6f, 8, 12);
            g.DrawLine(bar, 11, 8.2f, 11, 10.3f);
        }
        return bmp;
    }

    public static Icon Make(int size, Color color)
    {
        using (Bitmap b = Draw(size, color)) return Icon.FromHandle(b.GetHicon());
    }

    /// Used once by the build script for the icon of the exe file itself.
    public static void SaveIco(string path)
    {
        int[] sizes = { 16, 24, 32, 48, 256 };
        using (var w = new BinaryWriter(File.Create(path)))
        {
            w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
            int offset = 6 + 16 * sizes.Length;
            var images = new byte[sizes.Length][];
            for (int i = 0; i < sizes.Length; i++)
            {
                using (Bitmap b = Draw(sizes[i], Color.FromArgb(60, 130, 230)))
                using (var m = new MemoryStream()) { b.Save(m, System.Drawing.Imaging.ImageFormat.Png); images[i] = m.ToArray(); }
                w.Write((byte)sizes[i]); w.Write((byte)sizes[i]); w.Write((short)0);
                w.Write((short)1); w.Write((short)32); w.Write(images[i].Length); w.Write(offset);
                offset += images[i].Length;
            }
            foreach (byte[] b in images) w.Write(b);
        }
    }
}
