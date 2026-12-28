using System.Text;

namespace UsbFocus;

/// The settings file and the daily log.
public sealed class Store
{
    readonly string _dir, _file; readonly object _l = new(); StreamWriter? _w; DateTime _day;
    public Config Config { get; } = new(); public string? Warning { get; }

    public static string Text(Config c)
    {
        var s = new StringBuilder("{\r\n"); void Add(string k, object? v) => s.Append(s.Length > 3 ? ",\r\n" : "").Append("  ").Append(Json.Quote(k)).Append(": ").Append(Json.Write(v));
        Add("Port", c.Port); Add("InnerLimit", c.InnerLimit); Add("OuterLimit", c.OuterLimit); Add("StepMicrons", c.StepMicrons); Add("StepMeasuredInHalfSteps", c.StepMeasuredInHalfSteps);
        Add("UseBacklash", c.UseBacklash); Add("Backlash", c.Backlash); Add("FinalMove", c.FinalMove); Add("LastPosition", c.LastPosition);
        Add("KnownReversed", c.KnownReversed); Add("KnownHalfSteps", c.KnownHalfSteps); Add("KnownMax", c.KnownMax); Add("Block", c.Block);
        return s.Append("\r\n}").ToString();
    }
    /// A file without limits is a damaged file: the built-in values would mean "no limits".
    public static Config? Load(string f)
    {
        try
        {
            var j = Json.Object(File.ReadAllText(f)); if (!j.ContainsKey("InnerLimit") || !j.ContainsKey("OuterLimit")) return null;
            var c = new Config();
            // A value of the wrong kind means the file is damaged. One that is missing keeps the built-in value.
            void S(string k, Action<string> to) { if (j.TryGetValue(k, out var v)) to(v as string ?? throw new FormatException(k)); }
            void I(string k, Action<int> to) { if (j.TryGetValue(k, out var v)) to(Json.Int(v) ?? throw new FormatException(k)); }
            void B(string k, Action<bool> to) { if (j.TryGetValue(k, out var v)) to(v is bool b ? b : throw new FormatException(k)); }
            foreach (var k in new[] { "LastPosition", "KnownReversed", "KnownHalfSteps", "KnownMax", "Block" }) if (j.TryGetValue(k, out var v) && v == null) j.Remove(k);
            S("Port", x => c.Port = x); I("InnerLimit", x => c.InnerLimit = x); I("OuterLimit", x => c.OuterLimit = x);
            if (j.TryGetValue("StepMicrons", out var m)) c.StepMicrons = Json.Double(m) ?? throw new FormatException("StepMicrons");
            B("StepMeasuredInHalfSteps", x => c.StepMeasuredInHalfSteps = x); B("UseBacklash", x => c.UseBacklash = x); I("Backlash", x => c.Backlash = x); I("FinalMove", x => c.FinalMove = x);
            I("LastPosition", x => c.LastPosition = x); B("KnownReversed", x => c.KnownReversed = x); B("KnownHalfSteps", x => c.KnownHalfSteps = x); I("KnownMax", x => c.KnownMax = x); S("Block", x => c.Block = x);
            return c.Problem() == null ? c : null;
        }
        catch (Exception) { return null; }
    }
    public Store(string dir)
    {
        _dir = dir; _file = Path.Combine(dir, "settings.json");
        bool any = File.Exists(_file) || File.Exists(_file + ".bak");
        if (Load(_file) is { } c) Config = c;
        else if (Load(_file + ".bak") is { } old) { Config = old; Warning = "The settings file was damaged, so the previous copy is in use."; }
        else
        {
            Config = Upgrade.Defaults();
            if (any) Config.Block = "The settings file was damaged, so any limits are gone. Set them again now, or continue without limits.";
            if (any) Log("settings lost"); Save(Config);
        }
        if (Warning != null) { try { File.Copy(_file, _file + ".bad", true); } catch (IOException) { } Log(Warning); }
    }
    public void Save(Config c)
    {
        lock (_l) { var t = _file + ".new"; using (var o = new FileStream(t, FileMode.Create)) { var b = new UTF8Encoding(false).GetBytes(Text(c)); o.Write(b, 0, b.Length); o.Flush(true); } if (Load(_file) != null) File.Copy(_file, _file + ".bak", true);   // never a damaged file over the good copy
        Files.Replace(t, _file); }
    }
    public void Log(string m)
    {
        lock (_l)
        {
            try
            {
                if (_w == null || _day != DateTime.Today)
                {
                    var old = _w; _w = null; try { old?.Dispose(); } catch { } _day = DateTime.Today;
                    foreach (var f in Directory.GetFiles(_dir, "log *.txt").OrderByDescending(f => f).Skip(14)) try { File.Delete(f); } catch { }
                    _w = new StreamWriter(new FileStream(Path.Combine(_dir, $"log {_day:yyyy-MM-dd}.txt"), FileMode.Append, FileAccess.Write, FileShare.ReadWrite)) { AutoFlush = true };
                }
                _w.WriteLine($"{DateTime.Now:HH:mm:ss.fff} {m}");
            }
            catch { }
        }
    }
}
