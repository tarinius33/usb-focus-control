using System.Globalization;
using System.Text;

namespace UsbFocus;

/// Used by the installer: what is in the settings on this PC, can this version use it, and if not, what has to change.
/// Looking never changes anything. Applying first puts a copy of the old file beside it.
public static class Upgrade
{
    /// Limits and step size differ from telescope to telescope, so they start out unset.
    public static Config Defaults() => new() { UseBacklash = true };

    /// Now is null for a setting the old version did not have. Must: the old value can't be used.
    public sealed record Row(string Name, string? Now, string Will, string Default, bool Must);
    /// State: none = no settings here, ok = all usable as they are, conflict = some must change.
    public sealed record Report(string State, List<Row> Rows, List<string> Dropped, Config Keep, string? Note);

    static readonly string[] Own = ["LastPosition", "KnownReversed", "KnownHalfSteps", "KnownMax", "Block", "StepMeasuredInHalfSteps"];
    static Dictionary<string, object?>? Root(string f) { try { return Json.Object(File.ReadAllText(f)); } catch (Exception) { return null; } }

    public static Report Check(string dir)
    {
        var file = Path.Combine(dir, "settings.json"); var d = Defaults();
        if (!File.Exists(file) && !File.Exists(file + ".bak")) return new("none", [], [], d, null);
        string? note = null; var root = Root(file);
        if (root == null) { root = Root(file + ".bak"); note = root != null ? "The settings file is damaged, so the previous copy is used." : "The settings file is damaged and can't be read."; }
        var rows = new List<Row>(); var old = root ?? new Dictionary<string, object?>();
        var keep = new Config(); bool limits = false;

        // One setting: use the old value if it is good, the new version's own value if there was none, the default if it can't be used.
        T Take<T>(string key, string name, T fresh, T def, Func<object?, T?> read, Func<T, string> show, bool needed = false) where T : struct
        {
            bool had = Pull(key, out var e); T? v = had ? read(e) : null; T will = v ?? (had || needed ? def : fresh);
            rows.Add(new(name, v is { } g ? show(g) : had ? Short(e) : null, show(will), show(def), v == null && (had || needed)));
            return will;
        }
        bool Pull(string key, out object? e) => old.TryGetValue(key, out e) && old.Remove(key);
        static string Short(object? e) { var s = e as string ?? Json.Write(e); s = new string(s.Select(ch => char.IsControl(ch) ? ' ' : ch).ToArray()); return s.Length == 0 ? "empty" : s.Length > 24 ? s[..24] + "…" : s; }
        static Func<object?, int?> Int(int lo, int hi) => e => Json.Int(e) is { } i && i >= lo && i <= hi ? i : null;
        static string N(int i) => i.ToString(CultureInfo.InvariantCulture);

        string? port = Pull("Port", out var pe) ? (pe as string)?.Trim() is { Length: > 0 and < 32 } ps ? ps : null : "auto";
        static string P(string p) => p == "auto" ? "Find it for me" : p;
        rows.Add(new("Port", port != null ? P(port) : Short(pe), P(port ?? "auto"), P("auto"), port == null)); keep.Port = port ?? "auto";
        keep.InnerLimit = Take("InnerLimit", "Inner limit", 0, d.InnerLimit, Int(0, 65535), v => v == 0 ? "None" : N(v), true);
        keep.OuterLimit = Take("OuterLimit", "Outer limit", 0, d.OuterLimit, Int(0, 65535), v => v == 65535 ? "None" : N(v), true);
        if (rows[1].Must || rows[2].Must || keep.InnerLimit >= keep.OuterLimit)
        {
            // One good limit on its own would look like a complete set, and if they contradict each other there is no telling which is wrong.
            (keep.InnerLimit, keep.OuterLimit) = (d.InnerLimit, d.OuterLimit);
            for (int i = 1; i < 3; i++) { var will = "None"; rows[i] = rows[i] with { Will = will, Must = rows[i].Must || rows[i].Now != will }; }
        }
        limits = rows[1].Must || rows[2].Must;
        keep.StepMicrons = Take("StepMicrons", "Step size", 0d, d.StepMicrons, e => Json.Double(e) is { } v && v >= 0 && v <= 20 ? v : null, v => v == 0 ? "not measured" : v.ToString("0.###", CultureInfo.InvariantCulture) + " microns");
        keep.UseBacklash = Take("UseBacklash", "Backlash compensation", false, d.UseBacklash, e => e as bool?, v => v ? "On" : "Off");
        keep.Backlash = Take("Backlash", "Backlash", d.Backlash, d.Backlash, Int(0, 2000), v => N(v) + " steps");
        keep.FinalMove = Take("FinalMove", "Final movement", 1, d.FinalMove, Int(1, 2), v => v == 2 ? "Out" : "In");

        // What the program noted for itself. Anything unreadable is simply noted again at the next connection.
        int? I(string k) => old.TryGetValue(k, out var e) ? Int(0, 65535)(e) : null;
        bool? B(string k) => old.TryGetValue(k, out var e) ? e as bool? : null;
        keep.LastPosition = I("LastPosition"); keep.KnownReversed = B("KnownReversed"); keep.KnownHalfSteps = B("KnownHalfSteps"); keep.KnownMax = I("KnownMax"); keep.StepMeasuredInHalfSteps = B("StepMeasuredInHalfSteps") ?? true;
        keep.Block = keep.Limited && old.TryGetValue("Block", out var be) ? be as string : null;
        if (limits) keep.LastPosition = null;
        if (limits) keep.Block = "The update had to clear your limits. Set them again now, or continue without limits.";
        foreach (var k in Own) old.Remove(k);
        return new(note != null || old.Count > 0 || rows.Any(x => x.Must) ? "conflict" : "ok", rows, old.Keys.ToList(), keep, note);
    }

    /// Returns the name of the copy made of the old settings, or null if nothing had to be written over.
    public static string? Apply(string dir, bool keep)
    {
        var r = Check(dir); if (keep && r.State == "ok") return null;
        Directory.CreateDirectory(dir); var file = Path.Combine(dir, "settings.json"); string? copy = null;
        if (File.Exists(file)) { copy = Path.Combine(dir, $"settings before {DateTime.Now:yyyy-MM-dd HHmmss}.json"); File.Copy(file, copy, true); }
        var c = keep && r.State != "none" ? r.Keep : Defaults(); if (c.Problem() is { } bad) throw new InvalidDataException(bad);
        File.WriteAllText(file + ".new", Store.Text(c), new UTF8Encoding(false)); Files.Replace(file + ".new", file);
        File.Delete(file + ".bak");      // it belongs to the old settings, and would bring them back if the new file were damaged
        return copy;
    }

    /// For the installer, which reads INI files in UTF-16.
    public static void Write(Report r, string to)
    {
        var s = new StringBuilder("[settings]\r\n"); void K(string k, string v) => s.Append(k).Append('=').Append(v).Append("\r\n");
        K("state", r.State); K("note", r.Note ?? ""); K("dropped", string.Join(", ", r.Dropped.Take(6)));
        var show = r.State == "conflict" ? r.Rows.Where(x => x.Must || x.Now == null).ToList() : r.Rows; K("count", show.Count.ToString());
        for (int i = 0; i < show.Count; i++) { var x = show[i]; K("name" + i, x.Name); K("now" + i, x.Now ?? "not set"); K("will" + i, x.Will); K("default" + i, x.Default); }
        File.WriteAllText(to, s.ToString(), Encoding.Unicode);
    }
}
