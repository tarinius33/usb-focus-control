using System.Runtime.InteropServices;

namespace UsbFocus;

/// Decides when the window shows and when the program ends. The settings button opens a small box for the port. Connecting opens the
/// window. Started by imaging software, disconnecting there closes the window, and the program ends once that software lets go of the driver.
/// Started by the user, it stays until the user closes it with the Close button.
public sealed class Life(bool byAscom, Action show, Action hide, Action setup, Action quit, Func<long>? clock = null)
{
    readonly object _l = new(); readonly Func<long> _now = clock ?? (() => Environment.TickCount64); readonly long _born = (clock ?? (() => Environment.TickCount64))();
    bool _ascoms = byAscom, _used, _ended; int _objects;
    /// True while imaging software started the program and so also ends it.
    public bool Ascoms { get { lock (_l) return _ascoms; } }
    /// False once the end has begun, so nobody is served by a program that is leaving.
    public bool Born() { lock (_l) { if (_ended) return false; _objects++; _used = true; return true; } }
    public void Died() { lock (_l) _objects--; }
    public void Show() => show();
    public void LastLeft() { if (Ascoms) hide(); }
    /// Returns when the box has been closed, as imaging software expects.
    public void Setup() => setup();
    public void UserOpened() { lock (_l) _ascoms = false; show(); }
    /// Now and then.
    public void Tick()
    {
        lock (_l) { if (_ended || !_ascoms || _objects > 0 || !_used && _now() - _born < 60_000) return; _ended = true; }
        quit();
    }
}

#if NET48
/// Makes the driver file known to Windows and ASCOM. Imaging software finds it by its name, ProgId. Before is a number that is no
/// longer used. It is only removed.
public static class AscomServer
{
    public const string Clsid = "AB53985B-133F-4911-A48E-AAADC3F5A901", Before = "7B1E6A54-3C0D-4F0B-9B1C-5E2D8A6F4C37", ProgId = "ASCOM.USBFocusControl.Focuser", File = "USB Focus Control ASCOM.dll";
    const string Classes = @"Software\Classes\", Drivers = @"SOFTWARE\ASCOM\Focuser Drivers";
    static string Id => "{" + Clsid + "}";
    /// 0 = done, 10 = the ASCOM Platform is not on this PC, 11 = its list can't be written.
    /// Needs administrator rights. It is for the whole PC, because .NET passes over drivers registered for one Windows account
    /// when the imaging software has administrator rights, or when Windows' account control is turned down.
    public static int Register()
    {
        var at = Path.Combine(Path.GetDirectoryName(System.Windows.Forms.Application.ExecutablePath)!, File);
        Forget();   // also what may be there for one account
        foreach (var view in new[] { Microsoft.Win32.RegistryView.Registry64, Microsoft.Win32.RegistryView.Registry32 })   // for 64 and 32 bit imaging software
        {
            using var hive = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine, view);
            using (var k = hive.CreateSubKey(Classes + ProgId)) k.SetValue("", "USB Focus Control");
            using (var k = hive.CreateSubKey(Classes + ProgId + @"\CLSID")) k.SetValue("", Id);
            using (var k = hive.CreateSubKey(Classes + @"CLSID\" + Id)) k.SetValue("", "USB Focus Control");
            using (var k = hive.CreateSubKey(Classes + @"CLSID\" + Id + @"\ProgId")) k.SetValue("", ProgId);
            using (var k = hive.CreateSubKey(Classes + @"CLSID\" + Id + @"\InprocServer32"))
            {
                k.SetValue("", "mscoree.dll"); k.SetValue("ThreadingModel", "Both"); k.SetValue("RuntimeVersion", "v4.0.30319"); k.SetValue("Class", "UsbFocus.AscomFocuser");
                k.SetValue("Assembly", System.Reflection.AssemblyName.GetAssemblyName(at).FullName); k.SetValue("CodeBase", Wire.Address(at));
            }
        }
        if (Profile("Register", ProgId, "USB Focus Control")) return 0;
        using var hklm = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine, Microsoft.Win32.RegistryView.Registry32);
        using (var ascom = hklm.OpenSubKey(@"SOFTWARE\ASCOM")) if (ascom == null) return 10;
        try { using var k = hklm.CreateSubKey(Drivers + @"\" + ProgId); k.SetValue("", "USB Focus Control"); return 0; }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException) { return 11; }
    }
    /// ASCOM's own way to add a driver to its list. Where it does not answer, the same entry is written directly.
    static bool Profile(string what, params object[] with)
    {
        try
        {
            if (Type.GetTypeFromProgID("ASCOM.Utilities.Profile") is not { } t || Activator.CreateInstance(t) is not { } p) return false;
            t.InvokeMember("DeviceType", System.Reflection.BindingFlags.SetProperty, null, p, ["Focuser"]);
            t.InvokeMember(what, System.Reflection.BindingFlags.InvokeMethod, null, p, with); return true;
        }
        catch (Exception) { return false; }
    }
    static void Forget()
    {
        foreach (var whose in new[] { Microsoft.Win32.RegistryHive.CurrentUser, Microsoft.Win32.RegistryHive.LocalMachine })
        foreach (var view in new[] { Microsoft.Win32.RegistryView.Registry64, Microsoft.Win32.RegistryView.Registry32 })
        {
            using var hive = Microsoft.Win32.RegistryKey.OpenBaseKey(whose, view);
            hive.DeleteSubKeyTree(Classes + ProgId, false); hive.DeleteSubKeyTree(Classes + @"CLSID\" + Id, false); hive.DeleteSubKeyTree(Classes + @"CLSID\{" + Before + "}", false);
        }
    }
    public static void Unregister()
    {
        Forget();
        Profile("Unregister", ProgId);
        using var hklm = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine, Microsoft.Win32.RegistryView.Registry32);
        try { hklm.DeleteSubKeyTree(Drivers + @"\" + ProgId, false); } catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException) { }
    }
}
#endif
