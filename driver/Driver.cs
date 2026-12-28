using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;

namespace UsbFocus;

/// The program could not be reached, or it went away in the middle of something.
sealed class GoneException(string m) : Exception(m);

/// The driver's side: opens lines to the program, and starts the program when it is not running.
sealed class Caller(Func<Stream?> dial, Action start, Func<bool> starting, Func<int, Func<int?>> watch, int patience = 60_000)
{
    sealed class Line(Stream s) : IDisposable { public readonly StreamReader In = new(s); public readonly StreamWriter Out = new(s) { AutoFlush = true, NewLine = "\n" }; public void Dispose() { try { s.Dispose(); } catch { } } }
    readonly object _l = new(); readonly string _me = Guid.NewGuid().ToString("N"); readonly Stack<Line> _free = new(); readonly HashSet<Line> _all = [];
    Func<int?>? _ended; long _closed = -1_000_000; int _round;
    static long Now => Stopwatch.GetTimestamp() * 1000 / Stopwatch.Frequency;

    /// True while a line is open. When the program goes away, so do its lines.
    public bool Open { get { lock (_l) return _all.Count > 0; } }

    Line? Try()
    {
        Stream? s = null;
        try
        {
            if ((s = dial()) == null) return null;
            var n = new Line(s); n.Out.WriteLine(Wire.Hello + "\t" + _me);
            if (n.In.ReadLine()?.Split('\t') is not { Length: >= 3 } hi || hi[0] != Wire.Hello) { n.Dispose(); return null; }
            lock (_l) { if (_all.Count == 0) _ended = watch(int.Parse(hi[1])); _all.Add(n); } return n;
        }
        catch (Exception e) when (e is IOException or TimeoutException or UnauthorizedAccessException or ObjectDisposedException) { try { s?.Dispose(); } catch { } return null; }
    }
    /// Only connecting and the settings button may start the program.
    Line Reach(bool mayStart)
    {
        lock (_l) while (_free.Count > 0) { var f = _free.Pop(); if (_all.Contains(f)) return f; }
        if (Try() is { } at) return at;
        if (!mayStart) throw new GoneException("USB Focus Control is not running.");
        lock (_l) if (Now - _closed < 15_000) throw new GoneException("USB Focus Control was closed.");
        long until = Now + patience, again = 0;
        while (Now < until)
        {
            // The one before may still be ending, so a start that came to nothing is tried again.
            if (!starting() && Now >= again) { start(); again = Now + 3000; }
            Thread.Sleep(60); if (Try() is { } up) return up;
        }
        throw new GoneException("USB Focus Control did not start. Open it from the Start menu, then connect again.");
    }
    public string Ask(string what, bool mayStart = false)
    {
        for (int turn = 0; ; turn++)
        {
            int round; lock (_l) round = _round;
            var n = Reach(mayStart && turn < 3); string? got = null;
            try { n.Out.WriteLine(what); got = n.In.ReadLine(); } catch (Exception e) when (e is IOException or ObjectDisposedException) { }
            if (got != null)
            {
                lock (_l) if (_all.Contains(n)) _free.Push(n);
                if (got.StartsWith("=", StringComparison.Ordinal)) return Wire.Unesc(got.Substring(1));
                int cut = got.IndexOf(' '); throw new COMException(Wire.Unesc(got.Substring(cut + 1)), unchecked((int)0x80040000) + int.Parse(got.Substring(1, cut - 1)));
            }
            bool mine; lock (_l) mine = round == _round; Lost(mine);
            // A move is never sent twice. Connecting is, because it does no harm.
            if (!mine || !mayStart || turn >= 2) throw new GoneException("The connection to USB Focus Control was lost.");
        }
    }
    void Lost(bool ask)
    {
        Func<int?>? ended; lock (_l) { ended = _ended; _ended = null; }
        for (int i = 0; ask && ended != null && i < 40; i++) { if (ended() is { } code) { if (code == Wire.ClosedByUser) lock (_l) _closed = Now; break; } Thread.Sleep(50); }
        HangUp();
    }
    /// Closing the lines is how the program learns that this software is done.
    public void HangUp() { Line[] all; lock (_l) { all = [.. _all]; _all.Clear(); _free.Clear(); _round++; } foreach (var x in all) x.Dispose(); }
}

/// The ASCOM focuser driver (interface version 3). Imaging software loads this file. The program with the window does the work.
[ComVisible(true), Guid(Clsid), ProgId(ProgId), ClassInterface(ClassInterfaceType.AutoDispatch)]
public sealed class AscomFocuser
{
    public const string Clsid = "AB53985B-133F-4911-A48E-AAADC3F5A901", ProgId = "ASCOM.USBFocusControl.Focuser", Version = "4.5";
    readonly Caller _to; readonly Action<Action> _modal; volatile bool _on;
#if NET48
    public AscomFocuser() : this(Windows.Caller(), Windows.Modal) { }
#endif
    internal AscomFocuser(Caller to, Action<Action> modal) { _to = to; _modal = modal; }
    ~AscomFocuser() { try { _to?.HangUp(); } catch { } }

    static COMException No(string m, int n = 0x400) => new(m, unchecked((int)0x80040000) + n);
    string Ask(string what)
    {
        if (!_on) throw No("Not connected.", 0x407);
        try { return _to.Ask(what); } catch (GoneException e) { throw No(e.Message, 0x407); }
    }
    static int Int(string s) => int.Parse(s, System.Globalization.CultureInfo.InvariantCulture);
    static double Num(string s) => double.Parse(s, System.Globalization.CultureInfo.InvariantCulture);

    public bool Connected
    {
        get { if (!_on) return false; try { return _to.Ask("Connected") == "1"; } catch (GoneException) { return false; } }
        set
        {
            if (!value) { _on = false; _to.HangUp(); return; }
            try { _to.Ask("Connect", true); _on = true; }
            catch (GoneException e) { _on = false; throw No(e.Message, 0x500); }
            catch (COMException) { if (!_on) _to.HangUp(); throw; }
        }
    }
    public bool Link { get => Connected; set => Connected = value; }
    public string Description => "USB_Focus controller";
    public string DriverInfo => "USB Focus Control, a replacement for the USB_Focus ASCOM driver 2.64";
    public string DriverVersion => Version;
    public short InterfaceVersion => 3;
    public string Name => "USB Focus Control";
    public string[] SupportedActions => [];
    public string Action(string actionName, string actionParameters) => throw No("No custom actions.", 0x40C);
    public void CommandBlind(string command, bool raw = false) => throw No("Not implemented.");
    public bool CommandBool(string command, bool raw = false) => throw No("Not implemented.");
    public string CommandString(string command, bool raw = false) => throw No("Not implemented.");
    /// Returns when the box has been closed, as imaging software expects.
    public void SetupDialog() { try { _modal(() => _to.Ask("Setup", true)); } catch (GoneException e) { throw No(e.Message, 0x500); } finally { if (!_on) _to.HangUp(); } }
    public void Dispose() { _on = false; _to.HangUp(); }

    public bool Absolute { get { Ask("MaxStep"); return true; } }
    public bool IsMoving => Ask("IsMoving") == "1";
    public int MaxIncrement => MaxStep;
    public int MaxStep => Int(Ask("MaxStep"));
    public int Position => Int(Ask("Position"));
    public double StepSize => Num(Ask("StepSize"));
    public bool TempComp { get { Ask("MaxStep"); return false; } set => throw No("Not offered: the controller would move by itself without knowing the limits. Use the autofocus triggers in your imaging software."); }
    public bool TempCompAvailable { get { Ask("MaxStep"); return false; } }
    public double Temperature => Num(Ask("Temperature"));
    public void Halt() => Ask("Halt");
    public void Move(int position) => Ask("Move " + position.ToString(System.Globalization.CultureInfo.InvariantCulture));
}

#if NET48
[ComVisible(false)] static class Windows
{
    [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int pid);
    [DllImport("user32.dll")] static extern IntPtr GetActiveWindow();
    [DllImport("user32.dll")] static extern bool EnableWindow(IntPtr w, bool on);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr w);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool WaitNamedPipe(string name, int ms);
    [DllImport("kernel32.dll")] static extern bool GetExitCodeProcess(IntPtr p, out int code);

    static string Here => Path.GetDirectoryName(typeof(Windows).Assembly.Location)!;
    internal static Caller Caller()
    {
        // Only for tests: works the built-in simulator instead of a real focuser.
        string more = Environment.GetEnvironmentVariable("USB_FOCUS_CONTROL_SIMULATE") is { Length: > 0 } dir ? $"--simulate --data \"{dir}\" " : "", name = Wire.Name(more == "" ? "" : " simulator"); Process? started = null;
        return new(
            () =>
            {
                if (!WaitNamedPipe(@"\\.\pipe\" + name, 1)) return null;
                var p = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
                try { p.Connect(500); return p; } catch { p.Dispose(); throw; }
            },
            () =>
            {
                AllowSetForegroundWindow(-1); started?.Dispose();
                try { started = Process.Start(new ProcessStartInfo(Path.Combine(Here, Wire.Program), more + "-Embedding") { WorkingDirectory = Here, UseShellExecute = false }); }
                catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException) { throw new GoneException("USB Focus Control can't be started: " + e.Message); }
            },
            () => { try { return started is { HasExited: false }; } catch (Exception) { return false; } },
            pid =>
            {
                try { var p = Process.GetProcessById(pid); var h = p.Handle; return () => p.WaitForExit(0) && GetExitCodeProcess(h, out int code) ? code : null; }
                catch (Exception) { return () => null; }
            });
    }
    /// The software's own window waits, but stays drawn, while the box is open.
    internal static void Modal(Action a)
    {
        AllowSetForegroundWindow(-1);
        if (Thread.CurrentThread.GetApartmentState() != ApartmentState.STA) { a(); return; }
        Exception? bad = null; var t = new Thread(() => { try { a(); } catch (Exception e) { bad = e; } }) { IsBackground = true };
        var w = GetActiveWindow(); if (w != IntPtr.Zero) EnableWindow(w, false);
        try { t.Start(); while (!t.Join(15)) System.Windows.Forms.Application.DoEvents(); }
        finally { if (w != IntPtr.Zero) { EnableWindow(w, true); SetForegroundWindow(w); } }
        if (bad != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(bad).Throw();
    }
}
#endif
