using System.Globalization;
using System.Text;

namespace UsbFocus;

/// Just enough JSON for the settings file. Numbers are kept as written.
public static class Json
{
    public sealed record Num(string Text);
    public static int? Int(object? v) => v is Num n && int.TryParse(n.Text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var i) ? i : null;
    public static double? Double(object? v) => v is Num n && double.TryParse(n.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null;

    /// Names are not case sensitive. Throws if the text is not one complete object.
    public static Dictionary<string, object?> Object(string t)
    {
        int i = 0; if (t.Length > 0 && t[0] == '\uFEFF') i++;
        var v = Value(t, ref i, 0) as Dictionary<string, object?> ?? throw new FormatException("not an object"); Skip(t, ref i); return i == t.Length ? v : throw new FormatException("more text follows");
    }
    static void Skip(string t, ref int i) { while (i < t.Length && t[i] is ' ' or '\t' or '\r' or '\n') i++; }
    static char At(string t, int i) => i < t.Length ? t[i] : throw new FormatException("ends too early");
    static object? Value(string t, ref int i, int deep)
    {
        if (deep > 32) throw new FormatException("too deep"); Skip(t, ref i); char c = At(t, i);
        if (c == '"') return Str(t, ref i);
        if (c == '{')
        {
            var o = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase); i++; Skip(t, ref i); if (At(t, i) == '}') { i++; return o; }
            while (true)
            {
                Skip(t, ref i); if (At(t, i) != '"') throw new FormatException("name expected"); var k = Str(t, ref i); Skip(t, ref i); if (At(t, i++) != ':') throw new FormatException(": expected");
                o[k] = Value(t, ref i, deep + 1); Skip(t, ref i); c = At(t, i++); if (c == '}') return o; if (c != ',') throw new FormatException(", expected");
            }
        }
        if (c == '[')
        {
            var l = new List<object?>(); i++; Skip(t, ref i); if (At(t, i) == ']') { i++; return l; }
            while (true) { l.Add(Value(t, ref i, deep + 1)); Skip(t, ref i); c = At(t, i++); if (c == ']') return l; if (c != ',') throw new FormatException(", expected"); }
        }
        int from = i; while (i < t.Length && (char.IsLetterOrDigit(t[i]) || t[i] is '+' or '-' or '.')) i++;
        var w = t.Substring(from, i - from);
        return w switch { "true" => true, "false" => false, "null" => null, _ => w.Length > 0 && (char.IsDigit(w[0]) || w[0] == '-') && double.TryParse(w, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent, CultureInfo.InvariantCulture, out _) ? new Num(w) : throw new FormatException("not a value: " + w) };
    }
    static string Str(string t, ref int i)
    {
        var s = new StringBuilder(); i++;
        while (true)
        {
            char c = At(t, i++); if (c == '"') return s.ToString(); if (c < ' ') throw new FormatException("control character");
            if (c != '\\') { s.Append(c); continue; }
            c = At(t, i++);
            if (c == 'u') { if (i + 4 > t.Length) throw new FormatException("ends too early"); s.Append((char)ushort.Parse(t.Substring(i, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture)); i += 4; }
            else s.Append(c switch { 'n' => '\n', 'r' => '\r', 't' => '\t', 'b' => '\b', 'f' => '\f', '"' or '\\' or '/' => c, _ => throw new FormatException("unknown escape") });
        }
    }
    public static string Quote(string s)
    {
        var b = new StringBuilder("\"");
        foreach (var c in s) if (c is '"' or '\\') b.Append('\\').Append(c); else if (c < ' ') b.Append("\\u").Append(((int)c).ToString("x4")); else b.Append(c);
        return b.Append('"').ToString();
    }
    public static string Write(object? v) => v switch
    {
        null => "null", string s => Quote(s), bool b => b ? "true" : "false", int i => i.ToString(CultureInfo.InvariantCulture), double d => d.ToString("R", CultureInfo.InvariantCulture), Num n => n.Text,
        List<object?> l => "[" + string.Join(", ", l.Select(Write)) + "]", Dictionary<string, object?> o => "{" + string.Join(", ", o.Select(x => Quote(x.Key) + ": " + Write(x.Value))) + "}", _ => throw new ArgumentException()
    };
}
public static class Files
{
    /// Puts the finished file in place in one go, so there is always a whole one.
    public static void Replace(string from, string to) { if (!File.Exists(to)) { File.Move(from, to); return; } try { File.Replace(from, to, null); } catch (IOException) { File.Copy(from, to, true); File.Delete(from); } }
}
