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
    public void Born() { lock (_l) { _objects++; _used = true; } }
    public void Died() { lock (_l) _objects--; }
    public void Show() => show();
    public void LastLeft() { if (Ascoms) hide(); }
    /// Returns when the box has been closed, as imaging software expects.
    public void Setup() => setup();
    public void UserOpened() { lock (_l) _ascoms = false; show(); }
    /// Now and then. Imaging software may still hold the driver after disconnecting, to connect again.
    public void Tick()
    {
        lock (_l) { if (_ended || !_ascoms || _objects > 0 || !_used && _now() - _born < 60_000) return; _ended = true; }
        quit();
    }
}

/// The ASCOM focuser driver (interface version 3) that imaging software creates through Windows. Each one is a separate client of the
/// same focuser.
[ComVisible(true), Guid(Clsid), ProgId(ProgId), ClassInterface(ClassInterfaceType.AutoDispatch)]
public sealed class AscomFocuser
{
    public const string Clsid = "7B1E6A54-3C0D-4F0B-9B1C-5E2D8A6F4C37", ProgId = "ASCOM.USBFocusControl.Focuser";
    static Users Core = null!; static Life Life = null!; static int _last;
    public static void Serve(Users core, Life life) { Core = core; Life = life; }
    readonly uint _me = 0x8000_0000u + (uint)Interlocked.Increment(ref _last); int _gone;

    public AscomFocuser() => Life.Born();
    ~AscomFocuser() { Let(); Life.Died(); }      // also runs when the imaging software has crashed, once Windows notices
    void Let() { if (Interlocked.Exchange(ref _gone, 1) == 0) try { Leave(); } catch { } }
    void Leave() { Core.Leave(_me); if (Core.Empty) { if (Life.Ascoms) Core.WindowDisconnect(); Life.LastLeft(); } }

    static T Do<T>(Func<T> f)
    {
        try { return f(); }
        catch (FocuserException e) { throw new COMException(e.Message, unchecked((int)0x80040000) + Users.Number(e.Code)); }
    }
    T Up<T>(Func<Focuser, T> f) => Do(() => { Core.Need(_me); return f(Core.Focuser); });
    static COMException No(string m, int n = 0x400) => new(m, unchecked((int)0x80040000) + n);

    public bool Connected { get => Core.IsConnected(_me); set => Do(() => { if (!value) Leave(); else { bool was = Core.IsConnected(_me); _gone = 0; Core.Enter(_me); if (!was) Life.Show(); } return 0; }); }
    public bool Link { get => Connected; set => Connected = value; }
    public string Description => "USB_Focus controller";
    public string DriverInfo => Users.Info;
    public string DriverVersion => Users.Version;
    public short InterfaceVersion => 3;
    public string Name => "USB Focus Control";
    public string[] SupportedActions => [];
    public string Action(string actionName, string actionParameters) => throw No("No custom actions.", 0x40C);
    public void CommandBlind(string command, bool raw = false) => throw No("Not implemented.");
    public bool CommandBool(string command, bool raw = false) => throw No("Not implemented.");
    public string CommandString(string command, bool raw = false) => throw No("Not implemented.");
    public void SetupDialog() => Life.Setup();
    public void Dispose() => Let();

    public bool Absolute => Up(_ => true);
    public bool IsMoving => Up(f => f.IsMoving);
    public int MaxIncrement => Up(f => f.MaxStep);
    public int MaxStep => Up(f => f.MaxStep);
    public int Position => Up(f => f.Position);
    public double StepSize => Up(f => f.StepSize);
    public bool TempComp { get => Up(_ => false); set => throw No(Users.NoTempComp); }
    public bool TempCompAvailable => Up(_ => false);
    public double Temperature => Up(f => f.Temperature);
    public void Halt() => Up(f => { f.Halt(); return 0; });
    public void Move(int position) => Up(f => { f.MoveFromProgram(position); return 0; });
}

#if NET48
/// Makes the driver known to Windows and ASCOM, and hands it out while the program runs.
public static class AscomServer
{
    [ComImport, Guid("00000001-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IClassFactory { [PreserveSig] int CreateInstance(IntPtr outer, ref Guid iid, out IntPtr made); [PreserveSig] int LockServer(bool on); }
    [ComVisible(true)] sealed class Factory : IClassFactory
    {
        public int CreateInstance(IntPtr outer, ref Guid iid, out IntPtr made)
        {
            made = IntPtr.Zero; if (outer != IntPtr.Zero) return unchecked((int)0x80040110);
            var u = Marshal.GetIUnknownForObject(new AscomFocuser());
            try { return Marshal.QueryInterface(u, ref iid, out made); } finally { Marshal.Release(u); }
        }
        public int LockServer(bool on) => 0;
    }
    [DllImport("ole32.dll")] static extern int CoRegisterClassObject(in Guid clsid, [MarshalAs(UnmanagedType.IUnknown)] object factory, uint context, uint flags, out uint cookie);
    [DllImport("ole32.dll")] static extern int CoRevokeClassObject(uint cookie);
    static uint _cookie;
    public static void Offer(Action<string> log) { int r = CoRegisterClassObject(new Guid(AscomFocuser.Clsid), new Factory(), 4, 1, out _cookie); if (r != 0) log($"ASCOM: could not offer the driver, 0x{r:X8}"); }
    public static void Withdraw() { if (_cookie != 0) CoRevokeClassObject(_cookie); _cookie = 0; }

    const string Classes = @"Software\Classes\", Drivers = @"SOFTWARE\ASCOM\Focuser Drivers";
    static string Id => "{" + AscomFocuser.Clsid + "}";
    /// 0 = done, 10 = the ASCOM Platform is not on this PC, 11 = its list can't be written.
    public static int Register(string more)
    {
        foreach (var view in new[] { Microsoft.Win32.RegistryView.Registry64, Microsoft.Win32.RegistryView.Registry32 })   // for 64 and 32 bit imaging software
        {
            using var hive = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.CurrentUser, view);
            using (var k = hive.CreateSubKey(Classes + AscomFocuser.ProgId)) k.SetValue("", "USB Focus Control");
            using (var k = hive.CreateSubKey(Classes + AscomFocuser.ProgId + @"\CLSID")) k.SetValue("", Id);
            using (var k = hive.CreateSubKey(Classes + @"CLSID\" + Id)) k.SetValue("", "USB Focus Control");
            using (var k = hive.CreateSubKey(Classes + @"CLSID\" + Id + @"\ProgId")) k.SetValue("", AscomFocuser.ProgId);
            using (var k = hive.CreateSubKey(Classes + @"CLSID\" + Id + @"\LocalServer32")) k.SetValue("", $"\"{System.Windows.Forms.Application.ExecutablePath}\"{more}");
        }
        if (Profile("Register", AscomFocuser.ProgId, "USB Focus Control")) return 0;
        using var hklm = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine, Microsoft.Win32.RegistryView.Registry32);
        using (var ascom = hklm.OpenSubKey(@"SOFTWARE\ASCOM")) if (ascom == null) return 10;
        try { using var k = hklm.CreateSubKey(Drivers + @"\" + AscomFocuser.ProgId); k.SetValue("", "USB Focus Control"); return 0; }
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
    public static void Unregister()
    {
        foreach (var view in new[] { Microsoft.Win32.RegistryView.Registry64, Microsoft.Win32.RegistryView.Registry32 })
        {
            using var hive = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.CurrentUser, view);
            hive.DeleteSubKeyTree(Classes + AscomFocuser.ProgId, false); hive.DeleteSubKeyTree(Classes + @"CLSID\" + Id, false);
        }
        Profile("Unregister", AscomFocuser.ProgId);
        using var hklm = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine, Microsoft.Win32.RegistryView.Registry32);
        try { hklm.DeleteSubKeyTree(Drivers + @"\" + AscomFocuser.ProgId, false); } catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException) { }
    }
}
#endif
