using System.Collections.Concurrent;

namespace UsbFocus;

/// Who is using the focuser: any number of imaging programs, and the user in the window. The first one in connects it, the last one out frees it.
public sealed class Users(Focuser f)
{
    public const string Version = "4.0", Info = "USB Focus Control, a replacement for the USB_Focus ASCOM driver 2.64";
    public const string NoTempComp = "Not offered: the controller would move by itself without knowing the limits. Use the autofocus triggers in your imaging software.";
    public static int Number(Err e) => e switch { Err.NotConnected => 0x407, Err.InvalidValue => 0x401, Err.InvalidOperation => 0x40B, _ => 0x500 };
    internal Focuser Focuser => f;
    readonly object _doors = new(); readonly ConcurrentDictionary<uint, long> _clients = new();

    // During a short dropout a connected program is told "still connected", while every reading and move honestly fails.
    // Some programs try to reconnect only once and then give up for the night.
    internal bool IsConnected(uint c) { if (!_clients.ContainsKey(c)) return false; _clients[c] = Environment.TickCount64; return f.Connected || f.Recovering; }
    internal void Need(uint c) { if (!IsConnected(c)) throw new FocuserException(Err.NotConnected, _clients.ContainsKey(c) ? f.Problem ?? "The focuser is not connected." : "Not connected."); }

    /// One at a time, so a program that is arriving can't be cut off by another that is leaving.
    internal void Enter(uint c)
    {
        lock (_doors) { bool had = _clients.ContainsKey(c); _clients[c] = Environment.TickCount64; try { if (!f.Recovering) f.Connect(); } catch { if (!had) _clients.TryRemove(c, out _); throw; } }
    }
    internal void Leave(uint c)
    {
        lock (_doors)
        {
            bool was = _clients.TryRemove(c, out _);
            foreach (var (k, seen) in _clients) if (Environment.TickCount64 - seen > 300_000) _clients.TryRemove(k, out _);   // crashed without saying goodbye
            if (was && _clients.IsEmpty && !WindowHolds) f.Disconnect();   // last one out frees the COM port
        }
    }
    public void WindowConnect() { lock (_doors) { f.Connect(); WindowHolds = true; } }
    public void WindowDisconnect() { lock (_doors) { WindowHolds = false; f.Disconnect(); } }
    internal bool Empty => _clients.IsEmpty;
    public int Programs => _clients.Count(k => Environment.TickCount64 - k.Value < 60_000);
    /// Set while the user has connected in the window, so another program leaving does not disconnect it.
    public volatile bool WindowHolds;
}
