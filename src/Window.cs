using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

namespace UsbFocus;

static class Look
{
    public static readonly Color Back = Color.FromArgb(18, 17, 16), Card = Color.FromArgb(28, 26, 24), Line = Color.FromArgb(54, 49, 44), Ink = Color.FromArgb(236, 230, 223), Dim = Color.FromArgb(165, 155, 144),
        Hot = Color.FromArgb(224, 118, 58), Bad = Color.FromArgb(240, 163, 92), Field = Color.FromArgb(14, 13, 12), Key = Color.FromArgb(43, 39, 35), Stop = Color.FromArgb(141, 42, 29);
    /// How much larger than normal Windows shows everything.
    public static readonly float Zoom = Scale(); static float Scale() { using var g = Graphics.FromHwnd(IntPtr.Zero); return g.DpiX / 96f; }
    public static Font Font(float size, bool bold = false) => new("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular);
    public static GraphicsPath Round(Rectangle r, int d)
    {
        var p = new GraphicsPath(); p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90); p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90); p.CloseFigure(); return p;
    }
    public static Color Mix(Color a, Color b, double x) => Color.FromArgb((int)(a.R + (b.R - a.R) * x), (int)(a.G + (b.G - a.G) * x), (int)(a.B + (b.B - a.B) * x));
    public static Label Text(string t, int x, int y, Color? c = null, float size = 10, bool bold = false) => new() { Text = t, Location = new Point(x, y), AutoSize = true, ForeColor = c ?? Ink, Font = Font(size, bold), UseMnemonic = false };
    public static void Box(Control c, Graphics g, Color fill, Color line)
    {
        g.Clear(c.Parent?.BackColor ?? Back); g.SmoothingMode = SmoothingMode.AntiAlias;
        using var p = Round(new Rectangle(0, 0, c.Width - 1, c.Height - 1), 10); using var b = new SolidBrush(fill); using var l = new Pen(line); g.FillPath(b, p); g.DrawPath(l, p);
    }
}

/// A flat button that stays readable while it is disabled.
class Key : Button
{
    public Color Fill = Look.Key, Letters = Look.Ink; bool _over;
    public Key(string text, int x, int y, int w, int h = 32) { Text = text; Location = new Point(x, y); Size = new Size(w, h); Font = Look.Font(10); SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true); }
    protected override void OnMouseEnter(EventArgs e) { _over = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _over = false; Invalidate(); base.OnMouseLeave(e); }
    protected virtual string Shown => Text;
    protected override void OnPaint(PaintEventArgs e)
    {
        var under = Parent?.BackColor ?? Look.Back;
        Look.Box(this, e.Graphics, Enabled ? _over ? Look.Mix(Fill, Color.White, .08) : Fill : Look.Mix(Fill, under, .55), Focused && Enabled ? Look.Hot : Fill == Look.Key || Fill == Look.Field ? Look.Line : Look.Mix(Fill, under, Enabled ? 0 : .55));
        bool left = Fill == Look.Field; TextRenderer.DrawText(e.Graphics, Shown, Font, left ? new Rectangle(Height / 6, 0, Width - Height, Height) : ClientRectangle, Enabled ? Letters : Look.Mix(Letters, under, .55), (left ? TextFormatFlags.Left : TextFormatFlags.HorizontalCenter) | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
    }
}
/// A list to choose from.
class Pick : Key
{
    public (string Text, object Value)[] Items = []; public object? Value; public event Action? Picked; public Action? Refill;
    public Pick(int x, int y, int w) : base("", x, y, w, 30) { Fill = Look.Field; }
    protected override string Shown => (Items.Where(i => Equals(i.Value, Value)).Select(i => i.Text).FirstOrDefault() ?? Value?.ToString() ?? "\u2013");
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e); float x = Width - Height * .55f, y = Height * .43f, d = Height * .14f; using var b = new SolidBrush(Enabled ? Look.Dim : Look.Mix(Look.Dim, Look.Field, .55)); e.Graphics.FillPolygon(b, [new PointF(x - d, y), new PointF(x + d, y), new PointF(x, y + d * 1.2f)]);
    }
    protected override void OnClick(EventArgs e)
    {
        base.OnClick(e); Refill?.Invoke();
        var m = new ContextMenuStrip { ShowImageMargin = false, ShowCheckMargin = true, Font = Font };
        foreach (var i in Items) { var k = new ToolStripMenuItem(i.Text.Replace("&", "&&")) { Checked = Equals(i.Value, Value) }; k.Click += (_, _) => { if (Equals(i.Value, Value)) return; Value = i.Value; Invalidate(); Picked?.Invoke(); }; m.Items.Add(k); }
        m.Show(this, new Point(0, Height));
    }
}
class Tick : CheckBox
{
    public Tick(string text, int x, int y, int w) { Text = text; Location = new Point(x, y); Size = new Size(w, 24); Font = Look.Font(10); SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true); }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; var under = Parent?.BackColor ?? Look.Back; g.Clear(under); g.SmoothingMode = SmoothingMode.AntiAlias; int s = Height * 3 / 4, y = (Height - s) / 2; double off = Enabled ? 0 : .55;
        using (var p = Look.Round(new Rectangle(1, y, s - 1, s - 1), Math.Max(4, s / 3)))
        {
            using var b = new SolidBrush(Look.Mix(Checked ? Look.Hot : Look.Field, under, off)); using var l = new Pen(Focused ? Look.Hot : Look.Mix(Checked ? Look.Hot : Look.Dim, under, off)); g.FillPath(b, p); g.DrawPath(l, p);
        }
        if (Checked) { using var t = new Pen(Look.Mix(Look.Field, under, off), s / 8f); g.DrawLines(t, [new PointF(1 + s * .24f, y + s * .5f), new PointF(1 + s * .43f, y + s * .68f), new PointF(1 + s * .76f, y + s * .28f)]); }
        TextRenderer.DrawText(g, Text, Font, new Rectangle(s + 8, 0, Width - s - 8, Height), Look.Mix(Checked && Text.Length > 0 ? Look.Bad : Look.Ink, under, off), TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPrefix);
    }
}
/// A box to type a number in, with a hint while it is empty.
class Box : Panel
{
    readonly TextBox _t = new() { BorderStyle = BorderStyle.None, BackColor = Look.Field, ForeColor = Look.Ink, Font = Look.Font(10) }; readonly Label _hint;
    public event Action? Typed, Entered; bool _set;
    public Box(int x, int y, int w, string hint = "")
    {
        Location = new Point(x, y); Size = new Size(w, 30); BackColor = Look.Field; DoubleBuffered = true; Padding = new Padding(8, 6, 6, 4); _t.Dock = DockStyle.Fill;
        _hint = new Label { Text = hint, ForeColor = Look.Mix(Look.Dim, Look.Field, .35), BackColor = Look.Field, Font = Look.Font(10), AutoSize = true, Location = new Point(6, 5), Cursor = Cursors.IBeam }; _hint.Click += (_, _) => _t.Focus();
        Controls.Add(_hint); Controls.Add(_t); _hint.BringToFront();
        _t.TextChanged += (_, _) => { _hint.Visible = hint != "" && _t.TextLength == 0; if (!_set) Typed?.Invoke(); }; _t.GotFocus += (_, _) => Invalidate(); _t.LostFocus += (_, _) => Invalidate();
        _t.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Entered?.Invoke(); } }; Click += (_, _) => _t.Focus(); _hint.Visible = hint != "";
    }
    public string Value { get => _t.Text; set { if (_t.Text == value) return; _set = true; _t.Text = value; _set = false; } }
    public bool Open { set { if (_t.ReadOnly == !value) return; _t.ReadOnly = !value; _t.BackColor = Look.Field; _t.ForeColor = value ? Look.Ink : Look.Dim; } }
    public void Go() { _t.Focus(); _t.SelectAll(); }
    protected override void OnPaint(PaintEventArgs e) { using var l = new Pen(_t.Focused ? Look.Hot : Look.Line); e.Graphics.DrawRectangle(l, 0, 0, Width - 1, Height - 1); }
}
class Card : Panel
{
    public Card(int x, int y, int w, int h) { Location = new Point(x, y); Size = new Size(w, h); BackColor = Look.Card; DoubleBuffered = true; }
    protected override void OnPaint(PaintEventArgs e) { using var l = new Pen(Look.Line); e.Graphics.DrawRectangle(l, 0, 0, Width - 1, Height - 1); }
}

/// The program's one window.
public sealed class MainWindow : Form
{
    public const string Name_ = "USB Focus Control"; const int Wide = 860;
    [System.Runtime.InteropServices.DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int v, int size);
    static MainWindow? _it; static bool _early, _ending; static readonly object One = new();
    readonly Focuser f; readonly Users users; readonly Action<string> log; State s;

    readonly Label conn = Look.Text("", 172, 20, Look.Dim), pos = Look.Text("\u2013", 12, 6, null, 40, true), sub = Look.Text("", 18, 78, Look.Dim), temp = Look.Text("\u2013", 0, 14, null, 18), cfgHint = Look.Text("", 0, 0, Look.Dim, 9), ctlHint = Look.Text("", 0, 0, Look.Dim, 9), note = Look.Text("", 14, 11);
    readonly Pick port = new(478, 14, 196), final = new(300, 208, 100), speed = new(270, 42, 130);
    readonly Key link = new("Connect", 682, 13, 92), close = new("Close", 782, 13, 64), stop = new("Stop", 268, 108, 90) { Fill = Look.Stop, Font = Look.Font(10, true) }, go = new("Go", 758, 108, 58) { Fill = Look.Hot, Letters = Color.FromArgb(26, 13, 5), Font = Look.Font(10, true) },
        save = new("Save", 16, 250, 84) { Fill = Look.Hot, Letters = Color.FromArgb(26, 13, 5), Font = Look.Font(10, true) }, saveCtl = new("Save to focuser", 16, 250, 140) { Fill = Look.Hot, Letters = Color.FromArgb(26, 13, 5), Font = Look.Font(10, true) }, answer = new("", 0, 0, 10);
    readonly Key[] jog; readonly (Key Use, Box To)[] use; readonly Box to = new(646, 109, 104, "Position"), inner = new(300, 42, 100, "None"), outer = new(300, 76, 100, "None"), size = new(300, 110, 100, "Not set"), back = new(300, 174, 100), max = new(270, 144, 130);
    readonly Tick free = new("Ignore limits, to find the ends of travel. At most 100 steps a click.", 18, 148, 620), slack = new("", 376, 146, 24), rev = new("", 376, 78, 24), half = new("", 376, 111, 24);
    readonly Label none = Look.Text("Limits are optional. They only keep the drawtube from running into its ends.", 18, 151, Look.Dim, 9);
    readonly Card message = new(14, 58, Wide - 28, 46), main = new(14, 58, Wide - 28, 184), left = new(14, 254, 416, 296), right = new(438, 254, 408, 296); readonly Label foot = Look.Text($"Version {Users.Version}. New software for the USB_Focus controller, originally created by Vincent Auvray (usb-foc.us).", 14, 560, Look.Dim, 9);
    readonly HashSet<Control> cfgEdits = [], ctlEdits = []; readonly System.Windows.Forms.Timer timer = new() { Interval = 250 }; string? error; string shown = ""; long freeAt; bool busy;

    MainWindow(Focuser f, Users users, Action<string> log)
    {
        this.f = f; this.users = users; this.log = log; s = f.Status(); SuspendLayout();
        Text = Name_; BackColor = Look.Back; ForeColor = Look.Ink; Font = Look.Font(10); AutoScaleDimensions = new SizeF(96, 96); AutoScaleMode = AutoScaleMode.Dpi;
        FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false; StartPosition = FormStartPosition.CenterScreen; ClientSize = new Size(Wide, 590); DoubleBuffered = true;
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
        HandleCreated += (_, _) => { try { int on = 1; DwmSetWindowAttribute(Handle, 20, ref on, 4); } catch { } };

        jog = [J(-1000, 16, 84), J(-100, 106, 78), J(-10, 190, 70), J(10, 366, 74), J(100, 446, 82), J(1000, 534, 90)];
        temp.AutoSize = false; temp.SetBounds(600, 12, 216, 40); temp.TextAlign = ContentAlignment.MiddleRight;
        var th = Look.Text("Temperature", 600, 52, Look.Dim, 9); th.AutoSize = false; th.Size = new Size(214, 20); th.TextAlign = ContentAlignment.MiddleRight;
        main.Controls.AddRange([pos, sub, temp, th, stop, to, go, free, none]); main.Controls.AddRange(jog);

        Row(left, "Inner limit", "optional", 42); Row(left, "Outer limit", "optional", 76); Row(left, "Step size", "microns", 110); Row(left, "Backlash compensation", "", 144); Row(left, "Backlash", "steps", 174); Row(left, "Final movement", "", 208);
        var ui = new Key("Use current", 200, 42, 94, 30); var uo = new Key("Use current", 200, 76, 94, 30); use = [(ui, inner), (uo, outer)];
        left.Controls.AddRange([Look.Text("Limits and movement", 14, 12, null, 10, true), ui, uo, inner, outer, size, slack, back, final, save, cfgHint]); cfgHint.Location = new Point(110, 257);
        Row(right, "Speed", "", 42); Row(right, "Reverse rotation", "", 76); Row(right, "Half steps", "", 110); Row(right, "Max position", "", 144);
        right.Controls.AddRange([Look.Text("Stored in the focuser", 14, 12, null, 10, true), speed, rev, half, max, saveCtl, ctlHint]); ctlHint.Location = new Point(166, 257);
        final.Items = [("In", 1), ("Out", 2)]; speed.Items = [("Average", 2), ("Slow", 3), ("Ultra slow", 4)];
        note.AutoSize = false; message.Controls.AddRange([note, answer]); message.Visible = false;
        Controls.AddRange([Look.Text(Name_, 12, 17, null, 12, true), conn, port, link, close, message, main, left, right, foot]);
        foreach (var (c, n) in new (Control, string)[] { (port, "COM port"), (to, "Go to position"), (inner, "Inner limit"), (outer, "Outer limit"), (size, "Step size in microns"), (slack, "Backlash compensation"), (back, "Backlash in steps"), (final, "Final movement"), (speed, "Speed"), (rev, "Reverse rotation"), (half, "Half steps"), (max, "Max position") }) c.AccessibleName = n;

        port.Refill = FillPorts; FillPorts(); port.Value = s.Config.Port; port.Picked += () => Do(() => f.Update(new ConfigPatch(Port: (string)port.Value!)));
        link.Click += (_, _) =>
        {
            if (!s.Wanted) Do(users.WindowConnect);
            else if (users.Programs == 0 || Ask("Your imaging software is using the focuser. Disconnect it anyway?")) Do(users.WindowDisconnect);
        };
        close.Click += (_, _) =>
        {
            if (users.Programs > 0) MessageBox.Show(this, "Your imaging software is using the focuser. Disconnect it there first.", Name_, MessageBoxButtons.OK, MessageBoxIcon.Information);
            else if (Ask("Close USB Focus Control? This disconnects the focuser.")) { log("closed by the user"); ByUser = true; End(); }
        };
        stop.Click += (_, _) => Task.Run(() => { try { f.StopAndHold(); } catch (FocuserException e) { Say(e.Message); } });   // never waits for anything else
        go.Click += (_, _) => { if (Whole(to.Value) is { } n) Do(() => f.Move(n)); else Fail("Type a whole number to go to."); }; to.Entered += () => { if (go.Enabled) go.PerformClick(); };
        free.CheckedChanged += (_, _) => { freeAt = Environment.TickCount64; Draw(); };
        foreach (var (k, box) in use) k.Click += (_, _) => { if (s.Position is { } p) { box.Value = p.ToString(); Mark(cfgEdits, box, cfgHint); } };
        foreach (var x in new[] { inner, outer, size, back }) { x.Typed += () => Mark(cfgEdits, x, cfgHint); x.Entered += () => { if (save.Enabled) save.PerformClick(); }; }
        max.Typed += () => Mark(ctlEdits, max, ctlHint); slack.Click += (_, _) => Mark(cfgEdits, slack, cfgHint); final.Picked += () => Mark(cfgEdits, final, cfgHint);
        rev.Click += (_, _) => Mark(ctlEdits, rev, ctlHint); half.Click += (_, _) => Mark(ctlEdits, half, ctlHint); speed.Picked += () => Mark(ctlEdits, speed, ctlHint);
        save.Click += (_, _) => Save(); saveCtl.Click += (_, _) => SaveCtl();
        answer.Click += (_, _) => { if (error != null) { error = null; Draw(); } else if (s.Block is { } b) Do(() => f.Confirm(b)); };
        // The X only minimizes, so an accidental click never ends a session. The Close button, or disconnecting in the imaging software, does.
        FormClosing += (_, e) => { if (e.CloseReason == CloseReason.UserClosing && !_ending) { e.Cancel = true; WindowState = FormWindowState.Minimized; } };
        FormClosed += (_, _) => Application.ExitThread();
        timer.Tick += (_, _) => { if (Visible && WindowState != FormWindowState.Minimized) Draw(); }; timer.Start(); Draw(); ActiveControl = link; ResumeLayout();
    }
    Key J(int by, int x, int w)
    {
        var k = new Key($"{(by < 0 ? "In" : "Out")} {Math.Abs(by)}", x, 108, w);
        k.Click += (_, _) => { freeAt = Environment.TickCount64; if (s.Position is { } p) { bool ign = free.Checked && Limited; Do(() => f.Jog(by, p, ign)); } }; return k;
    }
    static void Row(Card c, string name, string unit, int y) { var l = Look.Text(name, 14, y + 5); c.Controls.Add(l); if (unit != "") c.Controls.Add(Look.Text(unit, 14 + (int)(TextRenderer.MeasureText(name, l.Font).Width / Look.Zoom), y + 7, Look.Dim, 9)); }
    bool Limited => s.Config.Limited;
    bool Ask(string q) => MessageBox.Show(this, q, Name_, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
    void FillPorts() { var found = Ports.FindUsbFocus(); var l = Ports.List().Select(p => (p, (object)p)).ToList(); if (s.Config.Port != "auto" && l.All(p => p.Item1 != s.Config.Port)) l.Add((s.Config.Port, s.Config.Port)); l.Insert(0, ("Automatic" + (found != null ? $" ({found})" : ""), "auto")); port.Items = l.ToArray(); }
    void Mark(HashSet<Control> edits, Control c, Label hint) { edits.Add(c); hint.Text = "Not saved yet"; Draw(); }
    void Fail(string m) { error = m; Draw(); }
    void Say(string m) { try { BeginInvoke(() => Fail(m)); } catch (InvalidOperationException) { } }
    /// Anything that talks to the focuser can take seconds, so it never runs on the window's own thread.
    async void Do(Action a, Action<bool>? then = null)
    {
        if (busy) return; busy = true; error = null; Draw(); bool ok = false;
        try { await Task.Run(a); ok = true; } catch (FocuserException e) { error = e.Message; } catch (Exception e) { log("window: " + e); error = e.Message; }
        busy = false; then?.Invoke(ok); if (!IsDisposed) Draw();
    }
    static int? Whole(string t) => int.TryParse(t.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n <= 99999 ? n : null;
    void Save()
    {
        int? Num(Box b, int empty, string name, out bool bad) { bad = false; if (!cfgEdits.Contains(b)) return null; if (empty >= 0 && b.Value.Trim() == "") return empty; var n = Whole(b.Value); if (n == null) { bad = true; Fail($"\u201C{name}\u201D is not a valid number."); b.Go(); } return n; }
        var lo = Num(inner, 0, "Inner limit", out bool x); if (x) return; var hi = Num(outer, 65535, "Outer limit", out x); if (x) return; var steps = Num(back, -1, "Backlash", out x); if (x) return;
        double? um = null;
        if (cfgEdits.Contains(size))
        {
            var t = size.Value.Trim().Replace(',', '.');      // a comma is a decimal sign here, never something to skip over
            if (t == "") um = 0; else if (double.TryParse(t, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v)) um = v; else { Fail("\u201CStep size\u201D is not a valid number."); size.Go(); return; }
        }
        var w = new ConfigPatch(null, lo, hi, um, cfgEdits.Contains(slack) ? slack.Checked : null, steps, cfgEdits.Contains(final) ? (int)final.Value! : null);
        var sent = cfgEdits.ToArray();      // what was typed stays until it is saved
        Do(() => f.Update(w), ok => { cfgHint.Text = ok ? "Saved" : "Not saved"; if (ok) cfgEdits.ExceptWith(sent); });
    }
    void SaveCtl()
    {
        int? m = null; if (ctlEdits.Contains(max)) { m = Whole(max.Value); if (m == null) { Fail("\u201CMax position\u201D is not a valid number."); max.Go(); return; } }
        var w = new ControllerPatch(ctlEdits.Contains(speed) ? (int)speed.Value! : null, ctlEdits.Contains(rev) ? rev.Checked : null, ctlEdits.Contains(half) ? half.Checked : null, m);
        if ((w.Reversed != null || w.HalfSteps != null) && !Ask("This changes which way or how far the motor turns." + (Limited ? " You will have to set the limits again." : "") + " Continue?")) return;
        var sent = ctlEdits.ToArray(); Do(() => f.ApplyController(w), ok => { ctlHint.Text = ok ? "Saved" : "Not saved"; ctlEdits.ExceptWith(sent); });   // the focuser may have kept only some, so show what it reports
    }

    void Draw()
    {
        s = f.Status(); var c = s.Config; bool up = s.Connected, mv = up && s.Moving, here = up && s.Position != null, idle = here && !mv && !busy;
        if (free.Checked && (!Limited || !up || Environment.TickCount64 - freeAt > 60000)) free.Checked = false;
        bool ign = free.Checked, can = idle && s.Block == null;
        Put(pos, s.Position?.ToString() ?? "\u2013"); Put(temp, s.Temperature is { } t ? t.ToString("0.0", CultureInfo.InvariantCulture) + " \u00B0C" : "\u2013");
        Put(sub, mv ? (s.Via is { } via ? $"Moving to {via} first, then back to {s.Target}" : $"Moving to {s.Target}") : !here ? "" : ign ? "Limits ignored. Nothing stops it at the ends." : Limited ? $"Allowed range {c.InnerLimit} to {s.MaxStep}" : "No limits set");
        Put(conn, up ? $"Connected on {s.Port}{(users.Programs > 0 ? ", imaging software too" : "")}" : s.Wanted ? "Reconnecting" : busy ? "Connecting" : "Not connected");
        Put(link, s.Wanted ? "Disconnect" : "Connect"); On(link, !busy || s.Wanted); On(port, !s.Wanted && !busy); if (!busy && !Equals(port.Value, c.Port)) { port.Value = c.Port; port.Invalidate(); }
        for (int i = 0; i < jog.Length; i++) On(jog[i], ign ? idle && i is not (0 or 5) : can);
        On(stop, up); On(go, can); On(free, up); foreach (var (k, _) in use) On(k, idle); free.Visible = Limited; none.Visible = !Limited;
        On(save, !mv && !busy && cfgEdits.Count > 0); On(saveCtl, idle && ctlEdits.Count > 0);
        Fill(cfgEdits, inner, c.InnerLimit == 0 ? "" : c.InnerLimit.ToString()); Fill(cfgEdits, outer, c.OuterLimit == 65535 ? "" : c.OuterLimit.ToString()); Fill(cfgEdits, size, c.StepMicrons == 0 ? "" : c.StepMicrons.ToString("0.###", CultureInfo.InvariantCulture)); Fill(cfgEdits, back, c.Backlash.ToString());
        if (!cfgEdits.Contains(slack)) slack.Checked = c.UseBacklash; if (!cfgEdits.Contains(final)) Pickd(final, c.FinalMove);
        var k2 = s.Controller; bool known = up && k2 != null; if (!known) ctlEdits.Clear(); On(speed, known); On(rev, known); On(half, known); max.Open = known;
        if (!ctlEdits.Contains(speed)) Pickd(speed, known ? k2!.Speed : null); if (!ctlEdits.Contains(rev)) rev.Checked = known && k2!.Reversed; if (!ctlEdits.Contains(half)) half.Checked = known && k2!.HalfSteps; Fill(ctlEdits, max, known ? k2!.MaxPosition?.ToString() ?? "" : "");
        Message(up, mv);
    }
    static void Put(Control c, string t) { if (c.Text != t) c.Text = t; }
    static void On(Control c, bool on) { if (c.Enabled != on) c.Enabled = on; }
    static void Fill(HashSet<Control> edits, Box b, string v) { if (!edits.Contains(b)) b.Value = v; }
    static void Pickd(Pick p, object? v) { if (!Equals(p.Value, v)) { p.Value = v; p.Invalidate(); } }

    /// One line of news at a time, the most important first. The rest moves down to make room.
    void Message(bool up, bool mv)
    {
        bool off = up && s.Block != null && s.Position is { } p && (p < s.Config.InnerLimit - 5 || p > s.Config.OuterLimit + 5);
        var (text, button) = error != null ? (error, "OK") : s.Block != null ? (s.Block + (off ? $" The position {s.Position} is outside the limits {s.Config.InnerLimit} to {s.Config.OuterLimit}. Correct the limits below and save them first, then confirm." : ""), "I checked the drawtube, allow moves")
            : s.Held ? ("Stopped. Moves from imaging software are refused for a few seconds.", "") : (s.Problem ?? "", "");
        On(answer, error != null || up && !mv && !off && !busy); if (text + button == shown) return; shown = text + button;
        SuspendLayout(); int Z(int v) => (int)Math.Round(v * Look.Zoom);
        int down = 0; message.Visible = text != "";
        if (text != "")
        {
            int bw = button == "" ? 0 : TextRenderer.MeasureText(button, answer.Font).Width + Z(26), w = message.Width - Z(28) - (bw > 0 ? bw + Z(12) : 0);
            int h = Math.Max(TextRenderer.MeasureText(text, note.Font, new Size(w, 9999), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height, bw > 0 ? Z(32) : 0);
            note.Text = text; note.ForeColor = s.Block != null && error == null ? Look.Bad : Look.Ink; note.SetBounds(Z(14), Z(9), w, h); note.TextAlign = ContentAlignment.MiddleLeft;
            answer.Visible = bw > 0; answer.Text = button; answer.SetBounds(message.Width - bw - Z(12), Z(9) + (h - Z(32)) / 2, bw, Z(32)); message.Height = h + Z(18); down = message.Height + Z(12);
        }
        main.Top = Z(58) + down; left.Top = right.Top = main.Bottom + Z(12); foot.Top = left.Bottom + Z(10); ClientSize = new Size(ClientSize.Width, foot.Top + Z(30)); ResumeLayout();
    }

    /// Returns when the program is to end. The window can start out hidden, for when imaging software only looks at the driver.
    public static void Run(Focuser f, Users users, bool visible, Action<string> log)
    {
        var t = new Thread(() =>
        {
            Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException); Application.ThreadException += (_, e) => log("window: " + e.Exception);
            var w = new MainWindow(f, users, log); _ = w.Handle; lock (One) { _it = w; visible |= _early; }
            if (visible) w.Front(); if (!_ending) Application.Run();
        });
        t.SetApartmentState(ApartmentState.STA); t.Start(); t.Join();
    }
    static void On(Action<MainWindow> a) { MainWindow? w; lock (One) w = _it; if (w == null) return; try { w.BeginInvoke(() => a(w)); } catch (InvalidOperationException) { } }
    void Front() { Show(); if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal; Draw(); TopMost = true; TopMost = false; Activate(); }
    public static void Open() { lock (One) if (_it == null) { _early = true; return; } On(w => w.Front()); }
    public static void PutAway() => On(w => w.Hide());
    /// True once the user has closed the program with the Close button.
    public static bool ByUser;
    public static void End() => On(w => { _ending = true; w.Close(); Application.ExitThread(); });
}

/// What the settings button in imaging software opens: only the port, found automatically or chosen by hand.
sealed class PortBox : Form
{
    static readonly object One = new();
    PortBox(Focuser f)
    {
        Text = MainWindow.Name_; AutoScaleDimensions = new SizeF(96, 96); AutoScaleMode = AutoScaleMode.Dpi; Font = Look.Font(10); ClientSize = new Size(340, 132);
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; StartPosition = FormStartPosition.CenterScreen; TopMost = true;
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
        var now = f.Cfg.Port; var found = Ports.FindUsbFocus(); var ports = Ports.List().ToList();
        if (now != "auto" && !ports.Contains(now)) ports.Add(now);
        var pick = new ComboBox { Location = new Point(98, 18), Width = 226, DropDownStyle = ComboBoxStyle.DropDownList };
        pick.Items.Add("Automatic" + (found != null ? $" (found on {found})" : "")); pick.Items.AddRange(ports.ToArray<object>());
        pick.SelectedIndex = now == "auto" ? 0 : ports.IndexOf(now) + 1; pick.Enabled = !f.Wanted;
        var hint = new Label { Text = f.Wanted ? "Disconnect the focuser to change the port." : "", Location = new Point(16, 54), AutoSize = true };
        var ok = new Button { Text = "OK", Location = new Point(142, 86), Size = new Size(86, 30), DialogResult = DialogResult.OK };
        var no = new Button { Text = "Cancel", Location = new Point(236, 86), Size = new Size(86, 30), DialogResult = DialogResult.Cancel };
        Controls.AddRange([new Label { Text = "COM port", Location = new Point(16, 21), AutoSize = true }, pick, hint, ok, no]); AcceptButton = ok; CancelButton = no;
        FormClosing += (_, e) =>
        {
            if (DialogResult != DialogResult.OK || !pick.Enabled) return;
            try { f.Update(new ConfigPatch(Port: pick.SelectedIndex == 0 ? "auto" : (string)pick.SelectedItem!)); }
            catch (FocuserException x) { e.Cancel = true; hint.Text = x.Message; }
        };
    }
    public static void Choose(Focuser f)
    {
        lock (One)
        {
            var t = new Thread(() => { using var b = new PortBox(f); b.Shown += (_, _) => b.Activate(); b.ShowDialog(); });
            t.SetApartmentState(ApartmentState.STA); t.Start(); t.Join();
        }
    }
}
