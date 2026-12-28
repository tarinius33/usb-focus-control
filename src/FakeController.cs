using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace UsbFocus;

/// A stand-in for the real controller, with every fault the tests need.
public sealed class FakeController : ILink
{
    readonly object _l = new(); readonly StringBuilder _in = new(), _out = new();
    double _pos; int _target; bool _moving; long _t = Stopwatch.GetTimestamp();
    public double Speed = 900;                        // steps per second
    public int Rev = 1, Half = 1, Spd = 2, Coef = 15, Thr = 5, Max = 65535, Sign; public bool Auto;
    public bool QuitClaimsTarget; int _lie; public double DropRate; readonly Random _rnd = new(5); public string QuitReply = "*DONE"; public int CorruptFirst, ReplyDelayMs; public bool DeafInAuto, Backwards; public int ExtraSteps, UnplugAfterWrites; public string? FailAfter;
    /// Every EveryMs it goes deaf for ForMs: one command is swallowed, and further writes block until it listens again.
    public int[] SwallowMoves = []; public int MovesSeen;
    public int DeafEveryMs, DeafForMs; bool _swallowed; readonly Stopwatch _age = Stopwatch.StartNew(); public int Pauses;
    bool Deaf => DeafEveryMs > 0 && _age.ElapsedMilliseconds % DeafEveryMs >= DeafEveryMs - DeafForMs;
    public void Bump(int by) { lock (_l) { Tick(); _pos += by; } }
    public string Who = "UFO"; public double Temp = 19.5; public string? TempText;
    public bool Unplugged, Mute, DropStar, SilentWhileMoving, JumpsAtEnd, JumpsAtStart, IgnoreMoves, RefuseSets, ChopSettings, NoSettings;
    public int LoseReplies, CorruptReplies, LoseInputBytes, StallAt = -1; public Queue<string> Prefix = new();
    public readonly System.Collections.Concurrent.ConcurrentQueue<string> Received = new(); public int Opens, Closes;
    public int Pos { get { lock (_l) { Tick(); return (int)_pos; } } set { lock (_l) { _pos = _target = value; _moving = false; } } }
    public bool Moving { get { lock (_l) { Tick(); return _moving; } } }
    public void Replug() => Unplugged = false;
    public void Open() { if (Unplugged) throw new IOException("port not found"); Opens++; lock (_l) _out.Clear(); }
    public void Dispose() => Closes++;
    void Check() { if (Unplugged) throw new IOException("The device is not connected."); }

    void Tick()
    {
        long n = Stopwatch.GetTimestamp(); double dt = (n - _t) / (double)Stopwatch.Frequency; _t = n;
        if (!_moving) return;
        double d = _target - _pos, s = Speed * dt; double next = Math.Abs(d) <= s ? _target : _pos + Math.Sign(d) * s;
        if (StallAt >= 0 && (_pos - StallAt) * (next - StallAt) <= 0) { _pos = StallAt; _moving = false; return; }
        _pos = next; if (_pos == _target) { _moving = false; if (!DropStar) _out.Append('*'); }
    }
    public void Write(string s)
    {
        Check(); if (UnplugAfterWrites > 0 && --UnplugAfterWrites == 0) { Unplugged = true; Check(); } if (ReplyDelayMs > 0) Thread.Sleep(ReplyDelayMs);
        if (!Deaf) _swallowed = false;
        else if (!_swallowed) { _swallowed = true; Pauses++; return; }
        else
        {
            var w = Stopwatch.StartNew();
            while (Deaf) { if (w.ElapsedMilliseconds > SerialLink.WriteWaitMs) throw new IOException("The semaphore timeout period has expired."); Thread.Sleep(5); }
        }
        lock (_l)
        {
            Tick();
            foreach (var ch in s)
            {
                if (LoseInputBytes > 0) { LoseInputBytes--; continue; }
                _in.Append(ch); if (_in.Length < 6) continue;
                var c = _in.ToString(); _in.Clear(); Received.Enqueue(c); if (!Mute) Do(c);
            }
        }
    }
    int _starts;
    void Do(string c)
    {
        int N(int from) => int.TryParse(c[from..], NumberStyles.None, CultureInfo.InvariantCulture, out var v) ? v : -1;
        void Say(string r, bool end = true)
        {
            if (SilentWhileMoving && _moving) return;
            if (LoseReplies > 0) { LoseReplies--; return; }
            if (Prefix.Count > 0) _out.Append(Prefix.Dequeue());
            if (CorruptReplies > 0) { CorruptReplies--; var a = r.ToCharArray(); a[^1] = a[^1] == '9' ? '1' : '9'; r = new string(a); }
            if (CorruptFirst > 0 && r.StartsWith("P=")) { CorruptFirst--; r = "P=5" + r[3..]; }
            var all = r + (end ? "\n\r" : ""); if (DropRate > 0) all = string.Concat(all.Where(_ => _rnd.NextDouble() >= DropRate));   // what the real one does
            _out.Append(all);
        }
        void Set(Action a) { if (!RefuseSets) a(); Say("DONE"); }
        int shown = JumpsAtEnd && _moving ? _starts : JumpsAtStart && _moving ? _target : (int)_pos + _lie;
        if (DeafInAuto && Auto && c != "FMMODE") return;
        if (c == "SWHOIS") Say(Who);
        else if (c == "FPOSRO") Say($"P={shown:00000}");
        else if (c == "FTMPRO") Say(TempText ?? "T=" + Temp.ToString("0.00", CultureInfo.InvariantCulture));
        else if (c == "SGETAL" && NoSettings) { }
        else if (c == "SGETAL") Say(ChopSettings ? $"C={Rev}-{Half}-{Spd}-{Coef:000}" : $"C={Rev}-{Half}-{Spd}-{Coef:000}-{Thr:000}-1505-{Max:00000}");
        else if (c == "FTAXXA") Say("A=" + Sign, false);
        else if (c == "FAMODE") { Auto = true; Say("AP"); }
        else if (c == "FMMODE") { Auto = false; Say("DONE"); }
        else if (c == "FQUITx") { bool m = _moving; _moving = false; if (m && QuitClaimsTarget) _lie = _target - (int)_pos; _target = (int)_pos; _pos = _target; if (m && QuitReply.StartsWith('*')) _out.Append('*'); if (QuitReply.TrimStart('*').Length > 0) Say(QuitReply.TrimStart('*')); }
        else if (Regex.IsMatch(c, @"^[OI]\d{5}$")) { MovesSeen++; if (IgnoreMoves || SwallowMoves.Contains(MovesSeen)) return; _starts = (int)_pos; _target = Math.Clamp((int)_pos + (N(1) + ExtraSteps) * (c[0] == 'O' != Backwards ? 1 : -1), 0, Math.Max(Max, 1)); _moving = true; _t = Stopwatch.GetTimestamp(); }
        else if (Regex.IsMatch(c, @"^M\d{5}$")) Set(() => Max = N(1));
        else if (Regex.IsMatch(c, @"^SMO00[234]$")) Set(() => Spd = N(3));
        else if (c is "SMROTT" or "SMROTH") Set(() => Rev = c == "SMROTT" ? 1 : 0);
        else if (c is "SMSTPD" or "SMSTPF") Set(() => Half = c == "SMSTPD" ? 1 : 0);
        else if (Regex.IsMatch(c, @"^FLA\d{3}$")) Set(() => Coef = N(3));
        else if (Regex.IsMatch(c, @"^SMA\d{3}$")) Set(() => Thr = N(3));
        else if (Regex.IsMatch(c, @"^FZAXX[01]$")) Set(() => Sign = N(5));
        else Say("ER=1");
        if (c == FailAfter) { _out.Clear(); LoseReplies = 3; Mute = true; }
    }
    public string ReadAvailable() { Check(); lock (_l) { Tick(); var s = _out.ToString(); _out.Clear(); return s; } }
}
