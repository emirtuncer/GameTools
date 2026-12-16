using System.Diagnostics;
using GameTools.Core;

namespace GameTools.UI;

// Small always-on-top, click-through panel showing FPS, GPU and system stats over the active window.
// It is an ordinary layered window, so it shows over windowed and borderless games; an
// exclusive-fullscreen game draws over everything and will hide it.
public sealed class PerfOverlay : Form
{
    const int Pad = 10, Gap = 2, Margin_ = 12;
    static readonly Font LabelFont = new("Segoe UI Semibold", 8.5f);
    static readonly Font ValueFont = new("Segoe UI Semibold", 10f);
    static readonly Font FpsFont = new("Segoe UI Semibold", 18f);

    readonly System.Windows.Forms.Timer timer = new() { Interval = 500 };
    readonly bool nvml;
    List<Row> rows = [];
    string title = "";

    record Row(string Label, string Value, Color Color, bool Big = false);

    public PerfOverlay()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        BackColor = Theme.Crust;
        Opacity = 0.86;
        TopMost = true;
        DoubleBuffered = true;
        AutoScaleMode = AutoScaleMode.None;
        Size = new Size(200, 120);

        nvml = Nvml.Init();
        PresentCounter.Start();
        SystemStats.CpuPercent(); // prime the delta
        timer.Tick += (_, _) => Tick();
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            // layered + transparent = clicks fall through to the game; toolwindow = no Alt+Tab entry
            cp.ExStyle |= 0x00080000 | 0x00000020 | 0x00000080 | 0x08000000 | 0x00000008;
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int round = 2; // DWMWCP_ROUND
        Win32.DwmSetWindowAttribute(Handle, Win32.DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible) { Tick(); timer.Start(); } else timer.Stop();
    }

    void Tick()
    {
        IntPtr fg = Win32.GetForegroundWindow();
        uint pid = 0;
        if (fg != IntPtr.Zero && fg != Handle) Win32.GetWindowThreadProcessId(fg, out pid);

        var r = new List<Row>();
        var fps = pid != 0 && pid != Environment.ProcessId ? PresentCounter.Get(pid) : null;
        if (fps is { } f)
        {
            r.Add(new Row("FPS", $"{f.Fps:0}", FpsColor(f.Fps), Big: true));
            r.Add(new Row("", $"{f.FrameMs:0.0} ms  ·  1% {f.Low1Fps:0}", Theme.Subtext));
        }
        else r.Add(new Row("FPS", PresentCounter.Error ?? "—", Theme.Dim, Big: PresentCounter.Error == null));

        if (nvml)
        {
            var g = Nvml.Read();
            if (g.Util is int u)
                r.Add(new Row("GPU", $"{u}%" + (g.ClockMhz is int c ? $"  {c} MHz" : "") + (g.TempC is int t ? $"  {t}°C" : ""), LoadColor(u)));
            if (g.PowerW is double p)
                r.Add(new Row("PWR", $"{p:0} W" + (g.PowerLimitW is double l ? $" / {l:0} W" : ""), Theme.FG));
            if (g.VramUsedGb is double vu && g.VramTotalGb is double vt)
                r.Add(new Row("VRAM", $"{vu:0.0} / {vt:0} GB", vu / vt > 0.9 ? Theme.Red : Theme.FG));
        }
        var game = pid != 0 && pid != Environment.ProcessId ? SystemStats.Process((int)pid) : null;
        if (SystemStats.CpuPercent() is int cpu)
            r.Add(new Row("CPU", $"{cpu}%" + (game?.CpuPercent is int gc ? $"  ·  game {gc}%" : ""), LoadColor(cpu)));
        if (SystemStats.Ram() is var (ru, rt))
            r.Add(new Row("RAM", $"{ru:0.0} / {rt:0} GB" + (game is { } gm ? $"  ·  game {gm.MemGb:0.0} GB" : ""), ru / rt > 0.9 ? Theme.Red : Theme.FG));

        rows = r;
        title = pid != 0 ? ProcessName(pid) : "";
        Relayout(fg);
        Invalidate();
    }

    static Color FpsColor(double fps) => fps >= 60 ? Theme.Green : fps >= 30 ? Theme.Yellow : Theme.Red;
    static Color LoadColor(int pct) => pct >= 95 ? Theme.Orange : Theme.FG;

    static string ProcessName(uint pid)
    {
        try { using var p = Process.GetProcessById((int)pid); return p.ProcessName; }
        catch { return ""; }
    }

    int LabelWidth => TextRenderer.MeasureText("VRAM", LabelFont).Width + 6;

    void Relayout(IntPtr fg)
    {
        int w = 0, h = Pad;
        if (title != "") { var s = TextRenderer.MeasureText(title, LabelFont); w = s.Width; h += s.Height + Gap; }
        foreach (var row in rows)
        {
            var s = TextRenderer.MeasureText(row.Value, row.Big ? FpsFont : ValueFont);
            w = Math.Max(w, LabelWidth + s.Width);
            h += s.Height + Gap;
        }
        var size = new Size(w + Pad * 2, h + Pad - Gap);

        // Pin to the top-left of the active window's client area (or its monitor when it has none).
        var origin = Screen.PrimaryScreen!.WorkingArea.Location;
        if (fg != IntPtr.Zero && fg != Handle && Win32.GetClientRect(fg, out var cr) && cr.Right > 0)
        {
            var pt = new Win32.POINT();
            if (Win32.ClientToScreen(fg, ref pt)) origin = new Point(pt.X, pt.Y);
        }
        var loc = new Point(origin.X + Margin_, origin.Y + Margin_);

        // Re-assert topmost every tick: GameTools itself can make the game window topmost.
        Win32.SetWindowPos(Handle, new IntPtr(-1), loc.X, loc.Y, size.Width, size.Height, 0x0010 /* NOACTIVATE */);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        int y = Pad, lw = LabelWidth;
        if (title != "")
        {
            TextRenderer.DrawText(g, title, LabelFont, new Point(Pad, y), Theme.Dim);
            y += TextRenderer.MeasureText(title, LabelFont).Height + Gap;
        }
        foreach (var row in rows)
        {
            var font = row.Big ? FpsFont : ValueFont;
            var vs = TextRenderer.MeasureText(row.Value, font);
            if (row.Label != "")
            {
                var ls = TextRenderer.MeasureText(row.Label, LabelFont);
                TextRenderer.DrawText(g, row.Label, LabelFont, new Point(Pad, y + (vs.Height - ls.Height) / 2), Theme.Accent);
            }
            TextRenderer.DrawText(g, row.Value, font, new Point(Pad + lw, y), row.Color);
            y += vs.Height + Gap;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            timer.Dispose();
            PresentCounter.Stop();
            Nvml.Shutdown();
        }
        base.Dispose(disposing);
    }
}
