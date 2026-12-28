using System.IO.Pipes;

namespace UsbFocus;

/// One imaging program that uses the focuser. It may have several lines open, so that Stop never waits behind anything else.
public sealed class Desk(Users core, Life life)
{
    readonly Dictionary<string, (uint Id, int Lines)> _in = []; uint _last = 0x8000_0000u;

    /// False when this program is just ending. The driver then starts a new one.
    public bool Arrive(string who)
    {
        lock (_in)
        {
            if (_in.TryGetValue(who, out var h)) { _in[who] = (h.Id, h.Lines + 1); return true; }
            if (!life.Born()) return false;
            _in[who] = (++_last, 1); return true;
        }
    }
    /// The last line closes when the software disconnects, and also when it crashes.
    public void Depart(string who)
    {
        uint id;
        lock (_in) { var h = _in[who]; if (h.Lines > 1) { _in[who] = (h.Id, h.Lines - 1); return; } _in.Remove(who); id = h.Id; }
        try { core.Leave(id, life.Ascoms, life.LastLeft); } finally { life.Died(); }
    }

    /// "=value", or "!number message".
    public string Answer(string who, string ask)
    {
        uint id; lock (_in) id = _in[who].Id;
        try { return "=" + Wire.Esc(Do(id, ask)); }
        catch (FocuserException e) { return $"!{Users.Number(e.Code)} {Wire.Esc(e.Message)}"; }
        catch (Exception e) { return $"!{0x500} {Wire.Esc(e.Message)}"; }
    }
    string Do(uint id, string ask)
    {
        int cut = ask.IndexOf(' '); string what = cut < 0 ? ask : ask[..cut], with = cut < 0 ? "" : ask[(cut + 1)..];
        Focuser F() { core.Need(id); return core.Focuser; }
        switch (what)
        {
            case "Connect": bool was = core.IsConnected(id); core.Enter(id); if (!was) life.Show(); return "";
            case "Connected": return core.IsConnected(id) ? "1" : "0";
            case "Setup": life.Setup(); return "";
            case "IsMoving": return F().IsMoving ? "1" : "0";
            case "MaxStep": return Wire.I(F().MaxStep);
            case "Position": return Wire.I(F().Position);
            case "StepSize": return F().StepSize.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
            case "Temperature": return F().Temperature.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
            case "Halt": F().Halt(); return "";
            case "Move": F().MoveFromProgram(int.Parse(with, System.Globalization.CultureInfo.InvariantCulture)); return "";
            default: throw new FocuserException(Err.InvalidOperation, "Not known: " + what);
        }
    }
    /// One line, from hello to hang-up.
    public void Talk(Stream s)
    {
        using var r = new StreamReader(s); using var w = new StreamWriter(s) { AutoFlush = true, NewLine = "\n" };
        var hi = r.ReadLine()?.Split('\t'); if (hi is not [Wire.Hello, var who] || !Arrive(who)) return;
        try
        {
            int pid; using (var me = System.Diagnostics.Process.GetCurrentProcess()) pid = me.Id;
            w.WriteLine($"{Wire.Hello}\t{pid}\t{Users.Version}");
            while (r.ReadLine() is { } ask) w.WriteLine(Answer(who, ask));
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException) { }
        finally { Depart(who); }
    }
#if NET48
    /// Always one line free for the next caller.
    public void Open(string name, Action<string> log)
    {
        NamedPipeServerStream New()
        {
            var may = new PipeSecurity();
            may.AddAccessRule(new(System.Security.Principal.WindowsIdentity.GetCurrent().User, PipeAccessRights.FullControl, System.Security.AccessControl.AccessControlType.Allow));
            may.AddAccessRule(new(new System.Security.Principal.SecurityIdentifier(System.Security.Principal.WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, System.Security.AccessControl.AccessControlType.Deny));
            return new(name, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 0, may);
        }
        void Wait()
        {
            bool said = false;
            while (true)
                try
                {
                    var p = New();
                    try { p.WaitForConnection(); } catch { p.Dispose(); throw; }
                    new Thread(() => { using (p) try { Talk(p); } catch (Exception e) when (e is IOException or ObjectDisposedException) { } catch (Exception e) { log("driver: " + e); } }) { IsBackground = true }.Start();
                }
                catch (Exception e) { if (!said) log("driver: " + e.Message); said = true; Thread.Sleep(500); }
        }
        for (int i = 0; i < 2; i++) new Thread(Wait) { IsBackground = true }.Start();
    }
#endif
}
