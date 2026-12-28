namespace UsbFocus;

/// What the ASCOM driver file, which imaging software loads, and this program say to each other: one line asks, one line answers.
/// It stays inside this PC and this Windows account.
public static class Wire
{
    public const string Hello = "USB Focus Control 1", Program = "USB Focus Control.exe";
    /// The simulator has a name of its own, so it never gets in the way of the real one.
    public static string Name(string more) => "USB Focus Control " + Environment.UserName.ToLowerInvariant() + more;
    /// How the program ends when the user closed it, so that nothing starts it again behind their back.
    public const int ClosedByUser = 7;
    public static string Esc(string s) => s.Replace("\\", "\\\\").Replace("\r", "\\r").Replace("\n", "\\n");
    public static string Unesc(string s)
    {
        var b = new System.Text.StringBuilder();
        for (int i = 0; i < s.Length; i++) b.Append(s[i] != '\\' || i + 1 == s.Length ? s[i] : s[++i] switch { 'r' => '\r', 'n' => '\n', var x => x });
        return b.ToString();
    }
    /// Where the driver file is, for the registry. Spaces stay spaces, as Microsoft's own RegAsm writes them: with %20 in their place, .NET does not find the file.
    public static string Address(string path) => "file:///" + path.Replace('\\', '/');
    public static string I(IFormattable v) => v.ToString(null, System.Globalization.CultureInfo.InvariantCulture);
}
