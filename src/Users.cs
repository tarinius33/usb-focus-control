using System.Collections.Concurrent;

namespace UsbFocus;

/// Who is using the focuser: any number of imaging programs, and the user in the window. The first one in connects it, the last one out frees it.
public sealed class Users(Focuser f)
{
    public const string Version = "4.5", Info = "USB Focus Control, a replacement for the USB_Focus ASCOM driver 2.64";
    public const string NoTempComp = "Not offered: the controller would move by itself without knowing the limits. Use the autofocus triggers in your imaging software.";
    public static int Number(Err e) => e switch { Err.NotConnected => 0x407, Err.InvalidValue => 0x401, Err.InvalidOperation => 0x40B, _ => 0x500 };
    internal Focuser Focuser => f;
    readonly object _doors = new(); readonly ConcurrentDictionary<uint, bool> _clients = new();

    // During a short dropout a connected program is told "still connected", while every reading and move honestly fails.
    // Some programs try to reconnect only once and then give up for the night.
    internal bool IsConnected(uint c) { if (!_clients.ContainsKey(c)) return false; return f.Connected || f.Recovering; }
    internal void Need(uint c) { if (!IsConnected(c)) throw new FocuserException(Err.NotConnected, _clients.ContainsKey(c) ? f.Problem ?? "The focuser is not connected." : "Not connected."); }

    /// One at a time, so a program that is arriving can't be cut off by another that is leaving.
    internal void Enter(uint c)
    {
        lock (_doors) { bool had = _clients.ContainsKey(c); _clients[c] = true; try { if (!f.Recovering) f.Connect(); } catch { if (!had) _clients.TryRemove(c, out _); throw; } }
    }
    /// 'all' also ends what the window connected. 'last' runs when nobody is left. Both belong to the same turn at the door:
    /// a program that arrives a moment later must find everything finished, and not be disconnected with the one before.
    internal void Leave(uint c, bool all = false, Action? last = null)
    {
        lock (_doors)
        {
            bool was = _clients.TryRemove(c, out _); if (!_clients.IsEmpty) return;
            if (all) WindowHolds = false;
            if ((was || all) && !WindowHolds) f.Disconnect();   // last one out frees the COM port
            last?.Invoke();
        }
    }
    public void WindowConnect() { lock (_doors) { f.Connect(); WindowHolds = true; } }
    public void WindowDisconnect() { lock (_doors) { WindowHolds = false; f.Disconnect(); } }
    internal bool Empty => _clients.IsEmpty;
    public int Programs => _clients.Count;
    /// Set while the user has connected in the window, so another program leaving does not disconnect it.
    public volatile bool WindowHolds;
}
