// Stick2Pad settings app. Edits %LOCALAPPDATA%\Stick2Pad\settings.json; the driver applies changes live.
// The same UI is also shown inside VR as a SteamVR dashboard overlay while SteamVR is running.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Timer = System.Windows.Forms.Timer;

[assembly: System.Reflection.AssemblyTitle("Stick2Pad")]

// ------------------------------------------------------------------------------------------------
// Look
// ------------------------------------------------------------------------------------------------
static class Theme
{
    // palette: #2A1E30 #37283D #45314E #86659E #BB9CD0 #E6BEEE
    public static readonly Color Bg = Color.FromArgb(0x2A, 0x1E, 0x30);
    public static readonly Color Card = Color.FromArgb(0x37, 0x28, 0x3D);
    public static readonly Color Field = Bg;
    public static readonly Color Line = Color.FromArgb(0x45, 0x31, 0x4E);
    public static readonly Color Track = Line;
    public static readonly Color Accent = Color.FromArgb(0x86, 0x65, 0x9E);
    public static readonly Color Muted = Color.FromArgb(0xBB, 0x9C, 0xD0);
    public static readonly Color Text = Color.FromArgb(0xE6, 0xBE, 0xEE);
    public static readonly Color Dim = Color.FromArgb(0x6A, 0x51, 0x7A);
    public static readonly Color Good = Text;
    public static readonly Color Warn = Accent;

    public static bool Overlay;
    public static bool Metro = true;   // square, flat blocks   // true while rendering for VR (no ClearType there)

    static readonly Dictionary<string, Font> fonts = new Dictionary<string, Font>();
    static Font Get(string fam, float size, FontStyle st)
    {
        string k = fam + size + st;
        Font f;
        if (!fonts.TryGetValue(k, out f)) fonts[k] = f = new Font(fam, size, st, GraphicsUnit.Point);
        return f;
    }
    public static Font F(float size) { return Get("Cascadia Mono", size, FontStyle.Regular); }
    public static Font Semi(float size) { return Get("Cascadia Mono SemiBold", size, FontStyle.Regular); }
    public static Font Light(float size) { return Get("Cascadia Mono Light", size, FontStyle.Regular); }
    public static Font Mono(float size) { return Get("Cascadia Mono", size, FontStyle.Regular); }

    public static void Smooth(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TextRenderingHint = Overlay ? TextRenderingHint.AntiAliasGridFit : TextRenderingHint.ClearTypeGridFit;
    }

    public static GraphicsPath Round(RectangleF r, float rad)
    {
        var p = new GraphicsPath();
        if (Metro) { p.AddRectangle(r); return p; }
        float d = rad * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    public static Color Mix(Color a, Color b, float t)
    {
        return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
    }

    public static void Draw(Graphics g, string s, Font f, Color c, float x, float y)
    {
        using (var b = new SolidBrush(c)) g.DrawString(s, f, b, x, y);
    }

    public static void TextRight(Graphics g, string s, Font f, Color c, float right, float y)
    {
        var sz = g.MeasureString(s, f);
        Draw(g, s, f, c, right - sz.Width, y);
    }
}

// ------------------------------------------------------------------------------------------------
// Controls. Everything is custom drawn so the whole UI can also be rendered off-screen for VR and
// driven by injected pointer events.
// ------------------------------------------------------------------------------------------------
class Painted : Control
{
    public Painted()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
                 ControlStyles.ResizeRedraw, true);
        BackColor = Theme.Bg;
        ForeColor = Theme.Text;
    }
    public void PaintTo(Graphics g)
    {
        using (var b = new SolidBrush(BackColor)) g.FillRectangle(b, 0, 0, Width, Height);
        OnPaint(new PaintEventArgs(g, new Rectangle(0, 0, Width, Height)));
    }
    public void VrMove(Point p) { OnMouseMove(new MouseEventArgs(MouseButtons.None, 0, p.X, p.Y, 0)); }
    public void VrDown(Point p) { OnMouseDown(new MouseEventArgs(MouseButtons.Left, 1, p.X, p.Y, 0)); }
    public void VrUp(Point p, bool click)
    {
        OnMouseUp(new MouseEventArgs(MouseButtons.Left, 1, p.X, p.Y, 0));
        if (click) OnClick(EventArgs.Empty);
    }
    public void VrEnter() { OnMouseEnter(EventArgs.Empty); }
    public void VrLeave() { OnMouseLeave(EventArgs.Empty); }
    public void VrWheel(Point p, int delta) { OnMouseWheel(new MouseEventArgs(MouseButtons.None, 0, p.X, p.Y, delta)); }
}

class Toggle : Painted
{
    bool on; float anim; readonly Timer t = new Timer { Interval = 15 };
    public event EventHandler Changed;
    public Toggle()
    {
        Size = new Size(44, 20);
        Cursor = Cursors.Hand;
        t.Tick += (s, e) =>
        {
            float target = on ? 1 : 0;
            anim += (target - anim) * 0.4f;
            if (Math.Abs(target - anim) < 0.02f) { anim = target; t.Stop(); }
            Invalidate();
        };
    }
    public bool Checked
    {
        get { return on; }
        set { if (on == value) return; on = value; t.Start(); if (Changed != null) Changed(this, EventArgs.Empty); }
    }
    public void SetSilently(bool v) { on = v; anim = v ? 1 : 0; Invalidate(); }
    protected override void OnClick(EventArgs e) { if (Enabled) Checked = !Checked; base.OnClick(e); }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; Theme.Smooth(g);
        var r = new RectangleF(0.5f, 0.5f, Width - 1, Height - 1);
        using (var p = Theme.Round(r, r.Height / 2)) using (var b = new SolidBrush(Theme.Mix(Theme.Bg, Theme.Accent, anim))) g.FillPath(b, p);
        float d = r.Height - 6, x = r.X + 3 + (r.Width - d - 6) * anim;
        using (var b = new SolidBrush(Theme.Mix(Theme.Muted, Theme.Text, anim))) g.FillRectangle(b, x, r.Y + 3, d, d);
    }
}

class Slider : Painted
{
    public string Label = "";
    public int Min, Max = 100;
    int val;
    public Func<int, string> Format = v => v.ToString();
    public event EventHandler Changed;
    bool drag, hover;
    public Slider() { Height = 40; Cursor = Cursors.Hand; }
    public int Value
    {
        get { return val; }
        set
        {
            int v = Math.Max(Min, Math.Min(Max, value));
            if (v == val) return;
            val = v; Invalidate();
            if (Changed != null) Changed(this, EventArgs.Empty);
        }
    }
    public void SetSilently(int v) { val = Math.Max(Min, Math.Min(Max, v)); Invalidate(); }
    RectangleF TrackRect { get { return new RectangleF(5, 27, Width - 10, 4); } }
    void SetFromX(int x)
    {
        var t = TrackRect;
        Value = Min + (int)Math.Round((Max - Min) * Math.Max(0, Math.Min(1, (x - t.X) / t.Width)));
    }
    protected override void OnMouseDown(MouseEventArgs e) { if (!Enabled) return; drag = true; SetFromX(e.X); }
    protected override void OnMouseMove(MouseEventArgs e) { if (drag) SetFromX(e.X); }
    protected override void OnMouseUp(MouseEventArgs e) { drag = false; Invalidate(); }
    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); }
    protected override void OnMouseWheel(MouseEventArgs e) { if (Enabled) Value += e.Delta > 0 ? 1 : -1; }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; Theme.Smooth(g);
        Theme.Draw(g, Label, Theme.F(9f), Enabled ? Theme.Text : Theme.Dim, 0, 0);
        Theme.TextRight(g, Format(val), Theme.Mono(9f), Enabled ? Theme.Muted : Theme.Dim, Width, 1);
        var t = TrackRect;
        using (var b = new SolidBrush(Theme.Bg)) g.FillRectangle(b, t);
        float frac = Max == Min ? 0 : (float)(val - Min) / (Max - Min), x = t.X + t.Width * frac;
        using (var b = new SolidBrush(Enabled ? Theme.Accent : Theme.Dim)) g.FillRectangle(b, t.X, t.Y, x - t.X, t.Height);
        float hw = (drag || hover) && Enabled ? 5 : 4, cy = t.Y + t.Height / 2;
        using (var b = new SolidBrush(Enabled ? Theme.Text : Theme.Dim)) g.FillRectangle(b, x - hw, cy - 9, hw * 2, 18);
    }
}

class Choice : Painted
{
    public string[] Items = new string[0];
    int sel, hot = -1;
    public event EventHandler Changed;
    public Choice() { Height = 26; Cursor = Cursors.Hand; }
    public int SelectedIndex
    {
        get { return sel; }
        set { if (sel == value) return; sel = value; Invalidate(); if (Changed != null) Changed(this, EventArgs.Empty); }
    }
    public void SetSilently(int v) { sel = v; Invalidate(); }
    int IndexAt(int x) { return Math.Max(0, Math.Min(Items.Length - 1, x * Items.Length / Math.Max(1, Width))); }
    protected override void OnMouseDown(MouseEventArgs e) { if (Enabled) SelectedIndex = IndexAt(e.X); }
    protected override void OnMouseMove(MouseEventArgs e) { int i = IndexAt(e.X); if (i != hot) { hot = i; Invalidate(); } }
    protected override void OnMouseLeave(EventArgs e) { hot = -1; Invalidate(); }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; Theme.Smooth(g);
        var r = new RectangleF(0.5f, 0.5f, Width - 1, Height - 1);
        float w = r.Width / Items.Length;
        using (var p = Theme.Round(r, 4))
        {
            using (var b = new SolidBrush(Theme.Field)) g.FillPath(b, p);
            var clip = g.Clip;
            g.SetClip(p);
            for (int i = 0; i < Items.Length; i++)
            {
                var cell = new RectangleF(r.X + w * i, r.Y, w, r.Height);
                Color fill = i == sel ? (Enabled ? Theme.Accent : Theme.Line) : (i == hot && Enabled ? Theme.Line : Theme.Field);
                using (var b = new SolidBrush(fill)) g.FillRectangle(b, cell);
                Color c = !Enabled ? Theme.Dim : i == sel ? Theme.Text : Theme.Muted;
                using (var b = new SolidBrush(c))
                using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    g.DrawString(Items[i], Theme.F(8.5f), b, cell, sf);
            }
            g.Clip = clip;
        }
    }
}

class CheckRow : Painted
{
    public string Label = "";
    bool on;
    public event EventHandler Changed;
    public CheckRow() { Height = 22; Cursor = Cursors.Hand; }
    public bool Checked
    {
        get { return on; }
        set { if (on == value) return; on = value; Invalidate(); if (Changed != null) Changed(this, EventArgs.Empty); }
    }
    public void SetSilently(bool v) { on = v; Invalidate(); }
    protected override void OnClick(EventArgs e) { if (Enabled) Checked = !Checked; }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; Theme.Smooth(g);
        var box = new RectangleF(0.5f, (Height - 14) / 2f, 14, 14);
        using (var p = Theme.Round(box, 3))
        {
            if (on) using (var b = new SolidBrush(Enabled ? Theme.Accent : Theme.Dim)) g.FillPath(b, p);
            else using (var pen = new Pen(Enabled ? Theme.Muted : Theme.Dim, 2f)) g.DrawRectangle(pen, box.X + 1, box.Y + 1, box.Width - 2, box.Height - 2);
        }
        if (on)
            using (var pen = new Pen(Theme.Text, 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                g.DrawLines(pen, new[] { new PointF(box.X + 3.5f, box.Y + 7.2f), new PointF(box.X + 6f, box.Y + 9.8f), new PointF(box.X + 10.6f, box.Y + 4.4f) });
        Theme.Draw(g, Label, Theme.F(9f), Enabled ? Theme.Text : Theme.Dim, 22, (Height - 16) / 2f);
    }
}

class Caption : Painted
{
    public Font LabelFont;
    public Color Color;
    public Color? HoverColor;
    bool hover;
    public Caption(string text, Font f, Color c)
    {
        Text = text; LabelFont = f; Color = c;
        Height = (int)Math.Ceiling(f.GetHeight() + 4);
    }
    protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }
    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; Theme.Smooth(g);
        Theme.Draw(g, Text, LabelFont, hover && HoverColor.HasValue ? HoverColor.Value : Color, 0, 0);
    }
}

// Live trackpad view plus numeric readout.
class PadMonitor : Painted
{
    public bool Live, HandOn, Touch, Click2;
    public PointF Pad, Out;
    public float Deadzone;
    public PadMonitor() { Size = new Size(336, 112); }

    static string N(float v) { return v.ToString("+0.00;-0.00; 0.00", CultureInfo.InvariantCulture); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; Theme.Smooth(g);
        float d = Height - 1, rad = d / 2, cx = 0.5f + rad, cy = 0.5f + rad;
        var r = new RectangleF(0.5f, 0.5f, d - 1, d - 1);
        using (var b = new SolidBrush(Theme.Bg)) g.FillEllipse(b, r);
        using (var pen = new Pen(Theme.Line)) { g.DrawLine(pen, cx, r.Y + 6, cx, r.Bottom - 6); g.DrawLine(pen, r.X + 6, cy, r.Right - 6, cy); }
        if (HandOn && Deadzone > 0.005f)
        {
            float dz = rad * Deadzone;
            using (var pen = new Pen(Theme.Dim) { DashStyle = DashStyle.Dot }) g.DrawEllipse(pen, cx - dz, cy - dz, dz * 2, dz * 2);
        }
        using (var pen = new Pen(Click2 && Live ? Theme.Text : Theme.Line, Click2 && Live ? 3f : 2f)) g.DrawEllipse(pen, r);

        bool showTouch = Live && Touch;
        if (showTouch)
        {
            float px = cx + Pad.X * rad, py = cy - Pad.Y * rad;
            using (var pen = new Pen(Theme.Muted, 1.2f)) g.DrawEllipse(pen, px - 5, py - 5, 10, 10);
            if (HandOn)
            {
                float ox = cx + Out.X * rad, oy = cy - Out.Y * rad;
                using (var pen = new Pen(Theme.Accent, 2f)) g.DrawLine(pen, cx, cy, ox, oy);
                using (var b = new SolidBrush(Theme.Text)) g.FillRectangle(b, ox - 4.5f, oy - 4.5f, 9, 9);
            }
        }
        else using (var b = new SolidBrush(Theme.Dim)) g.FillEllipse(b, cx - 2.5f, cy - 2.5f, 5, 5);

        float lx = d + 20, vx = lx + 86, y = 8, step = 22;
        string[] labels = { "touch", "trackpad", "stick", "click" };
        string[] values;
        if (!Live) values = new[] { "-", "-", "-", "-" };
        else values = new[]
        {
            Touch ? "yes" : "no",
            Touch ? N(Pad.X) + "  " + N(Pad.Y) : "-",
            !HandOn ? "off" : Touch ? N(Out.X) + "  " + N(Out.Y) : "centred",
            Click2 ? "yes" : "no"
        };
        for (int i = 0; i < 4; i++)
        {
            Theme.Draw(g, labels[i], Theme.F(8.5f), Theme.Muted, lx, y + i * step);
            Theme.Draw(g, values[i], Theme.Mono(9f), Live ? Theme.Text : Theme.Dim, vx, y + i * step);
        }
        if (!Live) Theme.Draw(g, "start steamvr for live input", Theme.F(8.5f), Theme.Dim, lx, y + 4 * step + 2);
    }
}

// The Stick2Pad mark: trackpad ring with the stick pushed up-right (same as stick2pad.png).
class LogoMark : Painted
{
    public LogoMark() { Size = new Size(32, 32); }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; Theme.Smooth(g);
        using (var b = new SolidBrush(Theme.Accent)) g.FillRectangle(b, 0, 0, Width, Height);
        float c = Width / 2f, r = Width * 0.33f;
        using (var pen = new Pen(Theme.Text, 2f)) g.DrawEllipse(pen, c - r, c - r, r * 2, r * 2);
        float kd = r * 0.40f, kx = c + kd * 0.7071f, ky = c - kd * 0.7071f, kr = Width * 0.08f;
        using (var pen = new Pen(Theme.Text, 2f)) g.DrawLine(pen, c, c, kx, ky);
        using (var b = new SolidBrush(Theme.Text)) g.FillRectangle(b, kx - kr, ky - kr, kr * 2, kr * 2);
    }
}

class StatusLine : Painted
{
    public Color Dot = Theme.Dim;
    public StatusLine() { Height = 20; }
    protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; Theme.Smooth(g);
        var f = Theme.F(9f);
        var sz = g.MeasureString(Text, f);
        float x = Width - sz.Width;
        Theme.Draw(g, Text, f, Theme.Muted, x, (Height - sz.Height) / 2f);
        using (var b = new SolidBrush(Dot)) g.FillRectangle(b, x - 14, Height / 2f - 4, 8, 8);
    }
}

// ------------------------------------------------------------------------------------------------
// Layout
// ------------------------------------------------------------------------------------------------
class Settings
{
    readonly string text;
    public Settings(string t) { text = t ?? ""; }
    Match Find(string key) { return Regex.Match(text, "\"" + Regex.Escape(key) + "\"\\s*:\\s*(\"([^\"]*)\"|[^,}\\r\\n]+)"); }
    public string Str(string k, string d) { var m = Find(k); return m.Success ? (m.Groups[2].Success && m.Groups[2].Length > 0 ? m.Groups[2].Value : m.Groups[1].Value.Trim().Trim('"')) : d; }
    public bool Bool(string k, bool d) { var m = Find(k); return m.Success ? m.Groups[1].Value.Trim() == "true" : d; }
    public double Num(string k, double d) { double v; var m = Find(k); return m.Success && double.TryParse(m.Groups[1].Value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : d; }
}

class HandPanel : Painted
{
    public Toggle OnOff = new Toggle();
    public Choice Mode = new Choice { Items = new[] { "keep", "disable" } };
    public Slider Deadzone = new Slider { Label = "deadzone", Min = 0, Max = 60 };
    public Slider Sensitivity = new Slider { Label = "sensitivity", Min = 30, Max = 300 };
    public Slider ClickForce = new Slider { Label = "click pressure", Min = 10, Max = 100 };
    public CheckRow InvertX = new CheckRow { Label = "invert x" };
    public CheckRow InvertY = new CheckRow { Label = "invert y" };
    public CheckRow PassTrackpad = new CheckRow { Label = "also send trackpad to games" };
    public PadMonitor Monitor = new PadMonitor();
    readonly Caption state, modeLbl;
    readonly string side;
    public event EventHandler Changed;

    public HandPanel(string title, string side)
    {
        this.side = side;
        Size = new Size(380, 448);
        BackColor = Theme.Card;
        const int L = 22, W = 336;
        var t = new Caption(title, Theme.Semi(12f), Theme.Text) { Location = new Point(L, 18), Width = 260 };
        state = new Caption("", Theme.F(8.5f), Theme.Muted) { Location = new Point(L, 44), Width = 300 };
        OnOff.Location = new Point(L + W - OnOff.Width, 22);
        Monitor.Location = new Point(L, 78);
        modeLbl = new Caption("real stick", Theme.F(9f), Theme.Text) { Location = new Point(L, 218), Width = 150 };
        Mode.SetBounds(L + W - 196, 212, 196, 30);
        Deadzone.SetBounds(L, 262, W, 40);
        Sensitivity.SetBounds(L, 306, W, 40);
        ClickForce.SetBounds(L, 350, W, 40);
        InvertX.SetBounds(L, 398, 150, 22);
        InvertY.SetBounds(L + 150, 398, 150, 22);
        PassTrackpad.SetBounds(L, 422, W, 22);
        Deadzone.Format = v => v + "%";
        Sensitivity.Format = v => (v / 100.0).ToString("0.00", CultureInfo.InvariantCulture) + "x";
        ClickForce.Format = v => v + "%";
        Controls.AddRange(new Control[] { t, state, OnOff, Monitor, modeLbl, Mode, Deadzone, Sensitivity, ClickForce, InvertX, InvertY, PassTrackpad });
        foreach (Control c in Controls) c.BackColor = Theme.Card;

        EventHandler fire = (s, e) => { UpdateLook(); if (Changed != null) Changed(this, EventArgs.Empty); };
        OnOff.Changed += fire; Mode.Changed += fire; Deadzone.Changed += fire; Sensitivity.Changed += fire;
        ClickForce.Changed += fire; InvertX.Changed += fire; InvertY.Changed += fire; PassTrackpad.Changed += fire;
    }

    void UpdateLook()
    {
        bool on = OnOff.Checked;
        foreach (Control c in new Control[] { Mode, Deadzone, Sensitivity, ClickForce, InvertX, InvertY, PassTrackpad }) c.Enabled = on;
        state.Text = on ? "trackpad is a thumbstick" : "off - trackpad works normally";
        modeLbl.Color = on ? Theme.Text : Theme.Dim;
        Monitor.HandOn = on;
        Monitor.Deadzone = Deadzone.Value / 100f;
        foreach (Control c in Controls) c.Invalidate();
    }

    public void Load(Settings s)
    {
        OnOff.SetSilently(s.Bool(side + "_enabled", side == "left"));
        Mode.SetSilently(s.Str(side + "_mode", "override") == "replace" ? 1 : 0);
        Deadzone.SetSilently((int)Math.Round(s.Num(side + "_deadzone", 0.10) * 100));
        Sensitivity.SetSilently((int)Math.Round(s.Num(side + "_sensitivity", 1.0) * 100));
        ClickForce.SetSilently((int)Math.Round(s.Num(side + "_clickForce", 0.50) * 100));
        InvertX.SetSilently(s.Bool(side + "_invertX", false));
        InvertY.SetSilently(s.Bool(side + "_invertY", false));
        PassTrackpad.SetSilently(s.Bool(side + "_passTrackpad", false));
        UpdateLook();
    }

    public void Save(StringBuilder sb, bool last)
    {
        var ci = CultureInfo.InvariantCulture;
        sb.AppendFormat(ci, "  \"{0}_enabled\": {1},\r\n", side, OnOff.Checked ? "true" : "false");
        sb.AppendFormat(ci, "  \"{0}_mode\": \"{1}\",\r\n", side, Mode.SelectedIndex == 1 ? "replace" : "override");
        sb.AppendFormat(ci, "  \"{0}_deadzone\": {1:0.00},\r\n", side, Deadzone.Value / 100.0);
        sb.AppendFormat(ci, "  \"{0}_sensitivity\": {1:0.00},\r\n", side, Sensitivity.Value / 100.0);
        sb.AppendFormat(ci, "  \"{0}_clickForce\": {1:0.00},\r\n", side, ClickForce.Value / 100.0);
        sb.AppendFormat(ci, "  \"{0}_invertX\": {1},\r\n", side, InvertX.Checked ? "true" : "false");
        sb.AppendFormat(ci, "  \"{0}_invertY\": {1},\r\n", side, InvertY.Checked ? "true" : "false");
        sb.AppendFormat(ci, "  \"{0}_passTrackpad\": {1}{2}\r\n", side, PassTrackpad.Checked ? "true" : "false", last ? "" : ",");
    }
}

// The whole UI. Hosted in the desktop window and rendered into the VR overlay.
class Root : Painted
{
    public HandPanel LeftHand = new HandPanel("left hand", "left");
    public HandPanel RightHand = new HandPanel("right hand", "right");
    public StatusLine Status = new StatusLine();
    public Caption Saved = new Caption("", Theme.F(8.5f), Theme.Dim);
    public Caption Reset = new Caption("reset", Theme.F(9f), Theme.Muted) { HoverColor = Theme.Text };
    const int TileTop = 76;

    public Root()
    {
        Size = new Size(822, 576);
        var mark = new LogoMark { Location = new Point(24, 24) };
        var title = new Caption("stick2pad", Theme.Light(20f), Theme.Text) { Location = new Point(64, 18), Width = 300 };
        Status.SetBounds(400, 30, 398, 20);
        LeftHand.Location = new Point(24, TileTop);
        RightHand.Location = new Point(418, TileTop);
        Saved.SetBounds(24, TileTop + 448 + 22, 300, 18);
        Reset.SetBounds(Width - 24 - 44, TileTop + 448 + 22, 44, 18);
        Reset.Cursor = Cursors.Hand;
        Controls.AddRange(new Control[] { mark, title, Status, LeftHand, RightHand, Saved, Reset });
    }



    // ---- off-screen rendering ----
    public Bitmap Render(float scale)
    {
        var bmp = new Bitmap((int)Math.Round(Width * scale), (int)Math.Round(Height * scale), PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.ScaleTransform(scale, scale);
            Theme.Overlay = true;
            try { RenderTree(this, g); }
            finally { Theme.Overlay = false; }
        }
        return bmp;
    }

    static void RenderTree(Control c, Graphics g)
    {
        var p = c as Painted;
        if (p != null) p.PaintTo(g);
        for (int i = c.Controls.Count - 1; i >= 0; i--)
        {
            var child = c.Controls[i];
            var st = g.Save();
            g.TranslateTransform(child.Left, child.Top);
            g.IntersectClip(new Rectangle(0, 0, child.Width, child.Height));
            RenderTree(child, g);
            g.Restore(st);
        }
    }

    // ---- injected pointer input ----
    Painted hover, captured;

    Painted HitTest(Point p)
    {
        Control c = this;
        for (;;)
        {
            Control next = null;
            foreach (Control child in c.Controls)
                if (child.Bounds.Contains(p)) { next = child; break; }
            if (next == null) break;
            p.Offset(-next.Left, -next.Top);
            c = next;
        }
        return c as Painted;
    }

    Point ToLocal(Control c, Point p)
    {
        while (c != null && c != this) { p.Offset(-c.Left, -c.Top); c = c.Parent; }
        return p;
    }

    public void PointerMove(Point p)
    {
        if (captured != null) { captured.VrMove(ToLocal(captured, p)); return; }
        var t = HitTest(p);
        if (t != hover)
        {
            if (hover != null) hover.VrLeave();
            if (t != null) t.VrEnter();
            hover = t;
        }
        if (t != null) t.VrMove(ToLocal(t, p));
    }

    public void PointerDown(Point p)
    {
        var t = HitTest(p);
        captured = t;
        if (t != null) t.VrDown(ToLocal(t, p));
    }

    public void PointerUp(Point p)
    {
        var c = captured;
        captured = null;
        if (c != null) c.VrUp(ToLocal(c, p), HitTest(p) == c);
    }

    public void PointerLeave()
    {
        if (hover != null) hover.VrLeave();
        hover = null;
    }

    public void PointerWheel(Point p, int delta)
    {
        var t = HitTest(p);
        if (t != null) t.VrWheel(ToLocal(t, p), delta);
    }
}

// ------------------------------------------------------------------------------------------------
// SteamVR dashboard overlay (OpenVR via the runtime's openvr_api.dll and its C function tables)
// ------------------------------------------------------------------------------------------------
static class OpenVRNative
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr LoadLibraryW(string path);

    [DllImport("openvr_api.dll", CallingConvention = CallingConvention.Cdecl)]
    public static extern uint VR_InitInternal2(ref int err, int appType, [MarshalAs(UnmanagedType.LPStr)] string startupInfo);
    [DllImport("openvr_api.dll", CallingConvention = CallingConvention.Cdecl)]
    public static extern void VR_ShutdownInternal();
    [DllImport("openvr_api.dll", CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr VR_GetGenericInterface([MarshalAs(UnmanagedType.LPStr)] string version, ref int err);

    static bool loaded;
    public static bool Load()
    {
        if (loaded) return true;
        var candidates = new List<string>();
        try
        {
            string paths = File.ReadAllText(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "openvr\\openvrpaths.vrpath"));
            var m = Regex.Match(paths, "\"runtime\"\\s*:\\s*\\[\\s*\"([^\"]+)\"");
            if (m.Success) candidates.Add(Path.Combine(m.Groups[1].Value.Replace("\\\\", "\\"), "bin\\win64\\openvr_api.dll"));
        }
        catch { }
        candidates.Add(@"C:\Program Files (x86)\Steam\steamapps\common\SteamVR\bin\win64\openvr_api.dll");
        foreach (var c in candidates)
            if (File.Exists(c) && LoadLibraryW(c) != IntPtr.Zero) { loaded = true; return true; }
        return false;
    }
}

[StructLayout(LayoutKind.Explicit, Size = 64)]
struct VREvent
{
    [FieldOffset(0)] public uint eventType;
    [FieldOffset(4)] public uint trackedDeviceIndex;
    [FieldOffset(8)] public float eventAgeSeconds;
    [FieldOffset(16)] public float x;        // mouse x / scroll xdelta
    [FieldOffset(20)] public float y;        // mouse y / scroll ydelta
    [FieldOffset(24)] public uint button;
}

[StructLayout(LayoutKind.Sequential)]
struct HmdVector2 { public float x, y; }

[StructLayout(LayoutKind.Sequential)]
struct Texture_t { public IntPtr handle; public int eType; public int eColorSpace; }

// Two persistent D3D11 textures. Each frame is written into the one SteamVR is not showing and then
// handed over, so the overlay never shows a missing or half-written frame (SetOverlayRaw flickers).
class GpuFrames : IDisposable
{
    [DllImport("d3d11.dll")]
    static extern int D3D11CreateDevice(IntPtr adapter, int driverType, IntPtr software, uint flags, IntPtr levels,
                                        uint numLevels, uint sdkVersion, out IntPtr device, out int level, out IntPtr context);

    [StructLayout(LayoutKind.Sequential)]
    struct TexDesc
    {
        public uint Width, Height, MipLevels, ArraySize, Format, SampleCount, SampleQuality, Usage, BindFlags, CPUAccessFlags, MiscFlags;
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int D_CreateTex(IntPtr self, ref TexDesc desc, IntPtr init, out IntPtr tex);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void D_Update(IntPtr self, IntPtr dst, uint sub, IntPtr box, IntPtr src, uint rowPitch, uint depthPitch);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void D_Flush(IntPtr self);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate uint D_Release(IntPtr self);

    IntPtr dev, ctx;
    readonly IntPtr[] tex = new IntPtr[2];
    int texW, texH, next;
    D_CreateTex createTex; D_Update update; D_Flush flush;

    static T V<T>(IntPtr obj, int slot) where T : class
    {
        IntPtr vt = Marshal.ReadIntPtr(obj);
        return Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(vt, slot * IntPtr.Size), typeof(T)) as T;
    }

    public static GpuFrames Create()
    {
        try
        {
            var g = new GpuFrames();
            int level;
            // hardware driver, BGRA support, SDK version 7
            if (D3D11CreateDevice(IntPtr.Zero, 1, IntPtr.Zero, 0x20, IntPtr.Zero, 0, 7, out g.dev, out level, out g.ctx) < 0) return null;
            g.createTex = V<D_CreateTex>(g.dev, 5);     // ID3D11Device::CreateTexture2D
            g.update = V<D_Update>(g.ctx, 48);          // ID3D11DeviceContext::UpdateSubresource
            g.flush = V<D_Flush>(g.ctx, 111);           // ID3D11DeviceContext::Flush
            return g;
        }
        catch { return null; }
    }

    // Copies a BGRA frame into the back texture and returns it (zero on failure).
    public IntPtr Upload(IntPtr pixels, int w, int h, int pitch)
    {
        if (w != texW || h != texH)
        {
            ReleaseTextures();
            var d = new TexDesc
            {
                Width = (uint)w, Height = (uint)h, MipLevels = 1, ArraySize = 1,
                Format = 87,            // DXGI_FORMAT_B8G8R8A8_UNORM
                SampleCount = 1, Usage = 0,
                BindFlags = 0x8 | 0x20, // shader resource | render target
                MiscFlags = 0x2         // shared, so the compositor can open it
            };
            for (int i = 0; i < 2; i++)
                if (createTex(dev, ref d, IntPtr.Zero, out tex[i]) < 0) { ReleaseTextures(); return IntPtr.Zero; }
            texW = w; texH = h;
        }
        IntPtr t = tex[next];
        next ^= 1;
        update(ctx, t, 0, IntPtr.Zero, pixels, (uint)pitch, 0);
        flush(ctx);
        return t;
    }

    void ReleaseTextures()
    {
        for (int i = 0; i < 2; i++)
            if (tex[i] != IntPtr.Zero) { V<D_Release>(tex[i], 2)(tex[i]); tex[i] = IntPtr.Zero; }
        texW = texH = 0;
    }

    public void Dispose()
    {
        try
        {
            ReleaseTextures();
            if (ctx != IntPtr.Zero) { V<D_Release>(ctx, 2)(ctx); ctx = IntPtr.Zero; }
            if (dev != IntPtr.Zero) { V<D_Release>(dev, 2)(dev); dev = IntPtr.Zero; }
        }
        catch { }
    }
}

class VrOverlay
{
    // IVROverlay_019 / IVRSystem_019 / IVRApplications_006 function-table indices
    const int O_DestroyOverlay = 2, O_SetOverlayFlag = 12, O_SetOverlayWidthInMeters = 22, O_IsOverlayVisible = 43,
              O_PollNextOverlayEvent = 45, O_SetOverlayInputMethod = 47, O_SetOverlayMouseScale = 49, O_SetOverlayRaw = 60, O_SetOverlayTexture = 58,
              O_SetOverlayFromFile = 61, O_CreateDashboardOverlay = 65;
    const int S_PollNextEvent = 30, S_AcknowledgeQuit_Exiting = 45;
    const int A_AddApplicationManifest = 0, A_SetApplicationAutoLaunch = 17;

    const uint EV_MouseMove = 300, EV_MouseDown = 301, EV_MouseUp = 302, EV_ScrollDiscrete = 305,
               EV_OverlayHidden = 501, EV_Quit = 700;
    public const string AppKey = "stick2pad.settings";
    const float Scale = 1.25f;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    delegate int D_CreateDash([MarshalAs(UnmanagedType.LPStr)] string key, [MarshalAs(UnmanagedType.LPStr)] string name, ref ulong main, ref ulong thumb);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int D_Handle(ulong h);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int D_SetFlag(ulong h, int flag, [MarshalAs(UnmanagedType.I1)] bool on);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int D_SetFloat(ulong h, float v);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int D_SetInt(ulong h, int v);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] [return: MarshalAs(UnmanagedType.I1)] delegate bool D_IsVisible(ulong h);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] [return: MarshalAs(UnmanagedType.I1)] delegate bool D_PollOverlay(ulong h, ref VREvent ev, uint size);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int D_SetMouseScale(ulong h, ref HmdVector2 v);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int D_SetTexture(ulong h, ref Texture_t tex);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int D_SetRaw(ulong h, IntPtr buf, uint w, uint hgt, uint depth);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int D_SetFromFile(ulong h, [MarshalAs(UnmanagedType.LPStr)] string path);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] [return: MarshalAs(UnmanagedType.I1)] delegate bool D_PollSys(ref VREvent ev, uint size);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void D_Void();
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int D_AddManifest([MarshalAs(UnmanagedType.LPStr)] string path, [MarshalAs(UnmanagedType.I1)] bool temporary);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int D_SetAutoLaunch([MarshalAs(UnmanagedType.LPStr)] string key, [MarshalAs(UnmanagedType.I1)] bool on);

    D_CreateDash createDash; D_Handle destroy; D_SetFlag setFlag; D_SetFloat setWidth; D_SetInt setInput;
    D_IsVisible isVisible; D_PollOverlay pollOverlay; D_SetMouseScale setMouseScale; D_SetRaw setRaw; D_SetTexture setTexture; D_SetFromFile setFromFile;
    GpuFrames gpu;
    D_PollSys pollSys; D_Void ackQuit; D_AddManifest addManifest; D_SetAutoLaunch setAutoLaunch;

    readonly Root root;
    readonly string dataDir;
    readonly Timer frame = new Timer { Interval = 25 };
    ulong main, thumb;
    byte[] buf, last;
    int tick;
    bool dirty = true;

    public bool Connected { get; private set; }
    public string LastError = "";
    public event EventHandler Disconnected;

    public VrOverlay(Root root, string dataDir)
    {
        this.root = root;
        this.dataDir = dataDir;
        frame.Tick += (s, e) => Frame();
    }

    static T Fn<T>(IntPtr table, int index) where T : class
    {
        return Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(table, index * IntPtr.Size), typeof(T)) as T;
    }

    public static bool SteamVRRunning() { return Process.GetProcessesByName("vrserver").Length > 0; }

    public void TryConnect()
    {
        if (Connected || !SteamVRRunning()) return;
        if (!OpenVRNative.Load()) { LastError = "SteamVR runtime not found"; return; }
        int err = 0;
        try { OpenVRNative.VR_InitInternal2(ref err, 2 /* VRApplication_Overlay */, ""); }
        catch (Exception ex) { LastError = ex.Message; return; }
        if (err != 0) { LastError = "OpenVR init error " + err; return; }

        IntPtr ovl = OpenVRNative.VR_GetGenericInterface("FnTable:IVROverlay_019", ref err);
        IntPtr sys = OpenVRNative.VR_GetGenericInterface("FnTable:IVRSystem_019", ref err);
        IntPtr apps = OpenVRNative.VR_GetGenericInterface("FnTable:IVRApplications_006", ref err);
        if (ovl == IntPtr.Zero || sys == IntPtr.Zero || apps == IntPtr.Zero)
        {
            LastError = "OpenVR interfaces unavailable";
            OpenVRNative.VR_ShutdownInternal();
            return;
        }
        createDash = Fn<D_CreateDash>(ovl, O_CreateDashboardOverlay);
        destroy = Fn<D_Handle>(ovl, O_DestroyOverlay);
        setFlag = Fn<D_SetFlag>(ovl, O_SetOverlayFlag);
        setWidth = Fn<D_SetFloat>(ovl, O_SetOverlayWidthInMeters);
        setInput = Fn<D_SetInt>(ovl, O_SetOverlayInputMethod);
        isVisible = Fn<D_IsVisible>(ovl, O_IsOverlayVisible);
        pollOverlay = Fn<D_PollOverlay>(ovl, O_PollNextOverlayEvent);
        setMouseScale = Fn<D_SetMouseScale>(ovl, O_SetOverlayMouseScale);
        setRaw = Fn<D_SetRaw>(ovl, O_SetOverlayRaw);
        setTexture = Fn<D_SetTexture>(ovl, O_SetOverlayTexture);
        setFromFile = Fn<D_SetFromFile>(ovl, O_SetOverlayFromFile);
        pollSys = Fn<D_PollSys>(sys, S_PollNextEvent);
        ackQuit = Fn<D_Void>(sys, S_AcknowledgeQuit_Exiting);
        addManifest = Fn<D_AddManifest>(apps, A_AddApplicationManifest);
        setAutoLaunch = Fn<D_SetAutoLaunch>(apps, A_SetApplicationAutoLaunch);

        main = thumb = 0;
        int oe = createDash(AppKey, "Stick2Pad", ref main, ref thumb);
        if (oe != 0)
        {
            LastError = oe == 17 ? "Already open in another Stick2Pad window" : "Overlay error " + oe;
            OpenVRNative.VR_ShutdownInternal();
            return;
        }
        setWidth(main, 2.2f);
        setInput(main, 1 /* Mouse */);
        var ms = new HmdVector2 { x = root.Width, y = root.Height };
        setMouseScale(main, ref ms);
        setFlag(main, 6 /* SendVRDiscreteScrollEvents */, true);
        try { setFromFile(thumb, WriteThumbnail()); } catch { }
        Register();

        if (gpu == null) gpu = GpuFrames.Create();
        last = null; dirty = true;
        Connected = true;
        LastError = "";
        frame.Start();
    }

    public void Disconnect()
    {
        if (!Connected) return;
        frame.Stop();
        Connected = false;
        try { destroy(main); } catch { }
        if (gpu != null) { gpu.Dispose(); gpu = null; }
        try { OpenVRNative.VR_ShutdownInternal(); } catch { }
        root.PointerLeave();
        if (Disconnected != null) Disconnected(this, EventArgs.Empty);
    }

    // Shows up under SteamVR's add-ons / startup overlay apps and starts with SteamVR.
    void Register()
    {
        try
        {
            string exe = Application.ExecutablePath;
            string manifest = Path.Combine(Path.GetDirectoryName(exe), "stick2pad.vrmanifest");
            string json =
                "{\r\n  \"source\": \"builtin\",\r\n  \"applications\": [{\r\n" +
                "    \"app_key\": \"" + AppKey + "\",\r\n" +
                "    \"launch_type\": \"binary\",\r\n" +
                "    \"binary_path_windows\": \"" + Path.GetFileName(exe) + "\",\r\n" +
                "    \"arguments\": \"--vr\",\r\n" +
                "    \"is_dashboard_overlay\": true,\r\n" +
                "    \"image_path\": \"stick2pad.png\",\r\n" +
                "    \"strings\": { \"en_us\": { \"name\": \"Stick2Pad\", \"description\": \"Use Index trackpads as thumbsticks\" } }\r\n" +
                "  }]\r\n}\r\n";
            if (!File.Exists(manifest) || File.ReadAllText(manifest) != json) File.WriteAllText(manifest, json);
            addManifest(manifest, false);
            string flag = Path.Combine(dataDir, "autolaunch.set");
            if (!File.Exists(flag))
            {
                setAutoLaunch(AppKey, true);
                File.WriteAllText(flag, "1");
            }
        }
        catch { }
    }

    string WriteThumbnail()
    {
        string logo = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "stick2pad.png");
        if (File.Exists(logo)) return logo;
        string path = Path.Combine(dataDir, "thumb.png");
        using (var bmp = new Bitmap(256, 256, PixelFormat.Format32bppArgb))
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            using (var b = new SolidBrush(Theme.Bg)) g.FillEllipse(b, 16, 16, 224, 224);
            using (var pen = new Pen(Theme.Muted, 6)) g.DrawEllipse(pen, 40, 40, 176, 176);
            using (var pen = new Pen(Theme.Accent, 8) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawLine(pen, 128, 128, 172, 92);
            using (var b = new SolidBrush(Theme.Accent)) g.FillEllipse(b, 154, 74, 36, 36);
            bmp.Save(path, ImageFormat.Png);
        }
        return path;
    }

    Point Map(VREvent ev)
    {
        // overlay mouse coordinates have their origin at the bottom-left
        return new Point((int)ev.x, (int)(root.Height - ev.y));
    }

    void Frame()
    {
        if (!Connected) return;
        if (++tick % 80 == 0 && !SteamVRRunning()) { Disconnect(); return; }

        var ev = new VREvent();
        uint size = (uint)Marshal.SizeOf(typeof(VREvent));
        while (pollSys(ref ev, size))
        {
            if (ev.eventType == EV_Quit)
            {
                try { ackQuit(); } catch { }
                Disconnect();
                return;
            }
        }
        while (pollOverlay(main, ref ev, size))
        {
            switch (ev.eventType)
            {
                case EV_MouseMove: root.PointerMove(Map(ev)); dirty = true; break;
                case EV_MouseDown: root.PointerDown(Map(ev)); dirty = true; break;
                case EV_MouseUp: root.PointerUp(Map(ev)); dirty = true; break;
                case EV_ScrollDiscrete: if (ev.y != 0) root.PointerWheel(Map(ev), ev.y > 0 ? 120 : -120); dirty = true; break;
                case EV_OverlayHidden: root.PointerLeave(); break;
            }
        }
        if ((dirty || tick % 2 == 0) && isVisible(main))
        {
            dirty = false;
            Upload();
        }
    }

    void Upload()
    {
        int w, h;
        using (var bmp = root.Render(Scale))
        {
            w = bmp.Width; h = bmp.Height;
            var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            int n = data.Stride * h;
            if (buf == null || buf.Length != n) { buf = new byte[n]; last = null; }
            Marshal.Copy(data.Scan0, buf, 0, n);
            bmp.UnlockBits(data);
        }
        if (last != null && Same(buf, last)) return;
        if (last == null || last.Length != buf.Length) last = new byte[buf.Length];
        Buffer.BlockCopy(buf, 0, last, 0, buf.Length);
        if (gpu != null)
        {
            var gp = GCHandle.Alloc(buf, GCHandleType.Pinned);
            try
            {
                IntPtr tex = gpu.Upload(gp.AddrOfPinnedObject(), w, h, w * 4);
                if (tex != IntPtr.Zero)
                {
                    var t = new Texture_t { handle = tex, eType = 0 /* DirectX */, eColorSpace = 0 /* Auto */ };
                    if (setTexture(main, ref t) == 0) return;
                }
            }
            finally { gp.Free(); }
            gpu.Dispose(); gpu = null;   // D3D path failed; fall back to raw uploads
        }
        for (int i = 0; i < buf.Length; i += 4) { byte b = buf[i]; buf[i] = buf[i + 2]; buf[i + 2] = b; } // BGRA -> RGBA
        var pin = GCHandle.Alloc(buf, GCHandleType.Pinned);
        try { setRaw(main, pin.AddrOfPinnedObject(), (uint)w, (uint)h, 4); }
        finally { pin.Free(); }
    }

    static bool Same(byte[] a, byte[] b)
    {
        if (a.Length != b.Length) return false;
        for (int i = 0; i < a.Length; i += 4)
            if (a[i] != b[i] || a[i + 1] != b[i + 1] || a[i + 2] != b[i + 2]) return false;
        return true;
    }
}

// ------------------------------------------------------------------------------------------------
// Window
// ------------------------------------------------------------------------------------------------
class MainForm : Form
{
    static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Stick2Pad");
    static readonly string SettingsFile = Path.Combine(Dir, "settings.json");
    static readonly string StatusFile = Path.Combine(Dir, "status.txt");

    readonly Root root = new Root();
    readonly VrOverlay vr;
    readonly Timer saveTimer = new Timer { Interval = 150 }, statusTimer = new Timer { Interval = 50 }, vrTimer = new Timer { Interval = 3000 };
    DateTime lastStatusWrite;
    int vrCheck;
    bool vrRunning, quitting;

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int val, int size);

    public MainForm()
    {
        Text = "Stick2Pad";
        BackColor = Theme.Bg;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        AutoScaleMode = AutoScaleMode.None;
        ClientSize = root.Size;
        StartPosition = FormStartPosition.CenterScreen;
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
        Controls.Add(root);

        Directory.CreateDirectory(Dir);
        string curText = "";
        try { if (File.Exists(SettingsFile)) curText = File.ReadAllText(SettingsFile); } catch { }
        var cur = new Settings(curText);
        root.LeftHand.Load(cur); root.RightHand.Load(cur);
        if (!File.Exists(SettingsFile)) Save();

        root.Reset.Click += (s, e) => { var d = new Settings(""); root.LeftHand.Load(d); root.RightHand.Load(d); Save(); };
        root.LeftHand.Changed += (s, e) => { saveTimer.Stop(); saveTimer.Start(); };
        root.RightHand.Changed += (s, e) => { saveTimer.Stop(); saveTimer.Start(); };
        saveTimer.Tick += (s, e) => { saveTimer.Stop(); Save(); };
        statusTimer.Tick += (s, e) => RefreshStatus();
        statusTimer.Start();

        vr = new VrOverlay(root, Dir);
        vr.Disconnected += (s, e) => { if (!Visible) ExitApp(); };
        vrTimer.Tick += (s, e) => vr.TryConnect();
        vrTimer.Start();
        RefreshStatus();
    }

    public void StartVr() { vr.TryConnect(); }

    public void ShowWindow()
    {
        if (!Visible) Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
    }

    void ExitApp()
    {
        quitting = true;
        vr.Disconnect();
        Application.Exit();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        // While SteamVR is up the app keeps serving the in-VR panel; the window just hides.
        if (!quitting && e.CloseReason == CloseReason.UserClosing && vr.Connected)
        {
            e.Cancel = true;
            Hide();
            return;
        }
        quitting = true;
        vr.Disconnect();
        base.OnFormClosing(e);
    }

    protected override void OnFormClosed(FormClosedEventArgs e) { base.OnFormClosed(e); Application.Exit(); }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int on = 1; DwmSetWindowAttribute(Handle, 20, ref on, 4);
        int cap = ColorTranslator.ToWin32(Theme.Bg); DwmSetWindowAttribute(Handle, 35, ref cap, 4);
        int border = ColorTranslator.ToWin32(Theme.Accent); DwmSetWindowAttribute(Handle, 34, ref border, 4);
    }

    void Save()
    {
        var sb = new StringBuilder("{\r\n");
        root.LeftHand.Save(sb, false);
        root.RightHand.Save(sb, true);
        sb.Append("}\r\n");
        var bytes = new UTF8Encoding(false).GetBytes(sb.ToString());
        for (int attempt = 0; attempt < 10; attempt++)
        {
            try
            {
                using (var fs = new FileStream(SettingsFile, FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
                    fs.Write(bytes, 0, bytes.Length);
                root.Saved.Text = "saved " + DateTime.Now.ToString("HH:mm:ss");
                return;
            }
            catch (IOException) { Thread.Sleep(25); }
            catch (UnauthorizedAccessException) { break; }
        }
        root.Saved.Text = "Could not save settings";
    }

    void RefreshStatus()
    {
        if (vrCheck-- <= 0) { vrCheck = 20; vrRunning = VrOverlay.SteamVRRunning(); }
        bool live = false;
        if (vrRunning && File.Exists(StatusFile))
        {
            DateTime w;
            try { w = File.GetLastWriteTime(StatusFile); } catch { return; }
            live = (DateTime.Now - w).TotalSeconds < 6;
            if (live && w != lastStatusWrite)
            {
                lastStatusWrite = w;
                string[] lines;
                try { lines = File.ReadAllLines(StatusFile); } catch { return; }
                var rows = new Dictionary<string, string>();
                foreach (var line in lines)
                    if (line.StartsWith("controller=")) rows[line.Substring(11).Split(' ')[0]] = line.Substring(11);
                int count = 0;
                foreach (var hand in new[] { "left", "right" })
                {
                    string row;
                    bool has = rows.TryGetValue(hand, out row);
                    if (has) count++;
                    Apply((hand == "left" ? root.LeftHand : root.RightHand).Monitor, has ? row : null);
                }
                SetStatus(count == 0 ? "steamvr on / no controllers" : count == 1 ? "steamvr on / 1 controller" : "steamvr on / 2 controllers",
                          count > 0 ? Theme.Good : Theme.Warn);
            }
        }
        if (!vrRunning || !live)
        {
            SetStatus(!vrRunning ? "steamvr not running" : "driver not responding", !vrRunning ? Theme.Dim : Theme.Warn);
            foreach (var p in new[] { root.LeftHand, root.RightHand })
                if (p.Monitor.Live) { p.Monitor.Live = false; p.Monitor.Invalidate(); }
        }
    }

    void SetStatus(string text, Color dot)
    {
        if (root.Status.Text == text && root.Status.Dot == dot) return;
        root.Status.Dot = dot;
        root.Status.Text = text;
        root.Status.Invalidate();
    }

    static void Apply(PadMonitor m, string row)
    {
        m.Live = row != null;
        if (row != null)
        {
            m.Touch = Field(row, "touch") == "1";
            m.Click2 = Field(row, "click") == "1";
            m.Pad = Pair(Field(row, "tp"));
            m.Out = Pair(Field(row, "out"));
        }
        m.Invalidate();
    }

    static string Field(string row, string name)
    {
        foreach (var part in row.Split(' ')) if (part.StartsWith(name + "=")) return part.Substring(name.Length + 1);
        return "";
    }

    static PointF Pair(string s)
    {
        var a = s.Split(',');
        float x, y;
        if (a.Length == 2 && float.TryParse(a[0], NumberStyles.Float, CultureInfo.InvariantCulture, out x) &&
            float.TryParse(a[1], NumberStyles.Float, CultureInfo.InvariantCulture, out y)) return new PointF(x, y);
        return PointF.Empty;
    }

    [STAThread]
    static void Main(string[] args)
    {
        bool vrMode = Array.IndexOf(args, "--vr") >= 0;
        bool created;
        var mutex = new Mutex(true, "Local\\Stick2PadSettings", out created);
        if (!created)
        {
            // Already running (e.g. started by SteamVR): bring its window up instead.
            if (!vrMode) try { EventWaitHandle.OpenExisting("Local\\Stick2PadShow").Set(); } catch { }
            return;
        }
        var showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\Stick2PadShow");

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        var form = new MainForm();
        var unused = form.Handle;
        var t = new Thread(() =>
        {
            for (;;)
            {
                showEvent.WaitOne();
                try { form.BeginInvoke((MethodInvoker)form.ShowWindow); } catch { return; }
            }
        }) { IsBackground = true };
        t.Start();

        form.StartVr();
        if (vrMode) Application.Run();
        else Application.Run(form);
        GC.KeepAlive(mutex);
    }
}
