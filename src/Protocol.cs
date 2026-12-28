using System.Diagnostics;
using System.Globalization;
using System.IO.Ports;
using System.Text;
using System.Text.RegularExpressions;

namespace UsbFocus;

/// Raw byte link to the controller. Any exception from it means the link is gone.
public interface ILink : IDisposable
{
    void Open();
    void Write(string text);
    /// Returns whatever has arrived, or "" at once if nothing has.
    string ReadAvailable();
}

public sealed class SerialLink(string portName) : ILink
{
    // The real controller goes deaf for a second or more about every half minute. A write then waits; giving up after one
    // second would turn every such pause into a lost connection. A cable that is out fails at once, not by timeout.
    public const int WriteWaitMs = 9000;
    readonly SerialPort _p = new(portName, 9600, Parity.None, 8, StopBits.One)
    { DtrEnable = true, WriteTimeout = WriteWaitMs, ReadTimeout = 500, Encoding = Encoding.Latin1 };
    // Without this, a cable pulled out could later end the whole program, when Windows cleans up the port that is gone.
    public void Open() { _p.Open(); GC.SuppressFinalize(_p.BaseStream); _p.DiscardInBuffer(); }
    public void Write(string text) { var b = Encoding.Latin1.GetBytes(text); _p.Write(b, 0, b.Length); }
    public string ReadAvailable()
    {
        int n = _p.BytesToRead; if (n <= 0) return "";
        var b = new byte[n]; int got = _p.Read(b, 0, n);
        return Encoding.Latin1.GetString(b, 0, got);
    }
    /// Closing a port whose device was pulled out can hang inside Windows, so it never holds up anything else.
    public void Dispose() => Task.Run(() => { try { _p.Dispose(); } catch { } }).Wait(2000);
}

public sealed class LinkLostException(string m, Exception? inner = null) : Exception(m, inner);
/// The controller did not answer, or did not answer sensibly.
public sealed class NoAnswerException(string m) : Exception(m);

public sealed record ControllerSettings(bool Reversed, bool HalfSteps, int Speed, int Coefficient,
    int? Threshold, string? Firmware, int? MaxPosition);

/// One command at a time, every reply checked against the shape it must have.
public sealed class Protocol(ILink link, Action<string> log, int resyncMs = 100)
{
    readonly object _lock = new();
    public bool Quiet { get; set; }   // leaves routine once-a-second polling out of the log
    int _slowest = 200;               // longest wait for a reply so far, in ms
    bool _done;                       // a '*' (move finished) has been seen

    static readonly Regex Pos = new(@"^P=(\d{5})$"), Temp = new(@"^T=\s*([+-]?\s*\d{1,3}(?:\.\d{1,4})?)$"),
        All = new(@"^C=([01])-([01])-(\d)-(\d{1,3})(?:-(\d{1,3}))?(?:-(\d{1,6}))?(?:-(\d{1,5}))?$"),
        Reject = new(@"^E?R?=?1?$"),   // "ER=1", also with a character missing
        Id = new(@"^UFO$"), Done = new(@"^DONE$"), Any = new(@"^(?![PTCA]=)\S.*$");

    void Raw(Action a)
    {
        var sw = Stopwatch.StartNew();
        try { a(); if (sw.ElapsedMilliseconds > 100) log($"USB held up for {sw.ElapsedMilliseconds} ms"); }
        catch (Exception e) when (e is not NoAnswerException) { throw new LinkLostException("Lost the USB connection to the focuser: " + e.Message, e); }
    }
    string Pull()
    {
        string s = ""; Raw(() => s = link.ReadAvailable());
        if (s.Contains('*')) { _done = true; s = s.Replace("*", ""); }
        return s;
    }

    /// True once if the controller has reported a finished move since the last call.
    public bool TakeDone() { lock (_lock) { var rest = Pull(); if (rest.Trim().Length > 0) log("unasked: " + Show(rest)); var d = _done; _done = false; return d; } }

    /// Complete lines only.
    static IEnumerable<string> Lines(string s) { var l = s.Split('\n', '\r'); return l.Take(l.Length - 1); }
    static string Show(string s) => s.Replace("\n", "\\n").Replace("\r", "\\r");

    /// On silence both ends are brought back into step here, so no caller can forget to.
    Match Ask(string cmd, Regex want, int timeoutMs, Func<bool>? cancel = null)
    {
        lock (_lock)
        {
            Pull();
            Raw(() => link.Write(cmd));
            var sw = Stopwatch.StartNew(); var buf = ""; long until = timeoutMs; bool garbled = false;
            while (sw.ElapsedMilliseconds < until)
            {
                buf += Pull();
                int cr;
                // The real controller now and then drops a character, so either end-of-line sign will do.
                while ((cr = buf.IndexOfAny(['\n', '\r'])) >= 0)
                {
                    var line = buf[..cr].Trim('\n', '\r', ' ', '\0'); buf = buf[(cr + 1)..];
                    if (line.Length == 0) continue;
                    if (line.StartsWith("ER")) { log($"{cmd} -> {line}"); Resync(); throw new NoAnswerException($"The focuser rejected the command {cmd}."); }
                    var m = want.Match(line);
                    if (m.Success) { _slowest = Math.Max((int)sw.ElapsedMilliseconds, _slowest - _slowest / 8); if (!Quiet) log($"{cmd} -> {line}"); else if (sw.ElapsedMilliseconds > 100) log($"{cmd} answered after {sw.ElapsedMilliseconds} ms"); Thread.Sleep(10); return m; }
                    log($"{cmd} -> ignored \"{Show(line)}\"");
                    garbled = true; until = Math.Min(until, sw.ElapsedMilliseconds + 150);   // it did answer, only badly: ask again soon
                }
                if (cancel?.Invoke() == true) throw new NoAnswerException("Interrupted.");
                Thread.Sleep(5);
            }
            log($"{cmd} -> no valid reply in {timeoutMs} ms, had \"{Show(buf)}\"");
            if (!garbled) Resync();
            throw new NoAnswerException($"The focuser did not answer {cmd}.");
        }
    }

    T Retry<T>(int tries, Func<T> f)
    {
        for (int i = 1; ; i++)
        {
            try { return f(); }
            catch (NoAnswerException) when (i < tries) { Thread.Sleep(30); }
        }
    }

    /// Commands are exactly six characters. If a byte was ever lost, the controller sits waiting for the rest of a command.
    /// Spaces, one at a time, complete it, and "ER=1" is the sign that it did. If no such sign comes, all six are sent: a whole
    /// (empty) command, which leaves a controller that was merely busy exactly in step. Stopping early on anything else would not.
    void Resync()
    {
        Pull(); var got = ""; int wait = Math.Clamp(_slowest * 3, resyncMs, 600);   // generous on a controller that has been seen to be slow
        for (int i = 0; i < 6; i++)
        {
            Raw(() => link.Write(" "));
            for (var sw = Stopwatch.StartNew(); sw.ElapsedMilliseconds < wait;)
            {
                got += Pull();
                if (got.Split('\n', '\r').Any(l => l.Length >= 2 && Reject.IsMatch(l))) { log("back in step after " + (i + 1)); Thread.Sleep(20); Pull(); return; }
                Thread.Sleep(5);
            }
        }
    }

    public void Identify()
    {
        try { Retry(2, () => Ask("SWHOIS", Id, 1000)); return; } catch (NoAnswerException) { }
        // In its own compensation mode it may listen to nothing but the command that ends that mode. The maker's program does the same.
        try { Ask("FMMODE", Any, 1000); } catch (NoAnswerException) { }
        try { Ask("SWHOIS", Id, 1000); } catch (NoAnswerException) { Position(1); }   // a valid position is proof enough
    }
    public int Position(int tries = 3, int timeoutMs = 1000, Func<bool>? cancel = null) =>
        Retry(tries, () => { var v = int.Parse(Ask("FPOSRO", Pos, timeoutMs, cancel).Groups[1].Value, CultureInfo.InvariantCulture); return v <= 65535 ? v : throw new NoAnswerException("Impossible position " + v); });
    /// Two reads in a row must agree. Replies carry no checksum, so this is what catches a corrupted digit.
    public int ConfirmedPosition(int limitMs = 6000)
    {
        var sw = Stopwatch.StartNew(); int? last = null;
        while (true)
        {
            try { int now = Position(1); if (now == last) return now; last = now; Thread.Sleep(150); }
            catch (NoAnswerException) when (sw.ElapsedMilliseconds < limitMs) { last = null; }
            if (sw.ElapsedMilliseconds >= limitMs) throw new NoAnswerException("The focuser's position keeps changing. Is the hand controller being used?");
        }
    }
    public double Temperature()
    {
        var t = double.Parse(Ask("FTMPRO", Temp, 1500).Groups[1].Value.Replace(" ", ""), NumberStyles.Float, CultureInfo.InvariantCulture);
        return t is >= -55 and < 85 ? t : throw new NoAnswerException("Impossible temperature " + t);
    }
    public ControllerSettings Settings(int tries = 3)
    {
        ControllerSettings Read()
        {
            var g = Ask("SGETAL", All, 1200).Groups; int N(int i) => int.Parse(g[i].Value, CultureInfo.InvariantCulture);
            return new ControllerSettings(N(1) == 1, N(2) == 1, N(3), N(4), g[5].Success ? N(5) : null, g[6].Success ? g[6].Value : null, g[7].Success ? N(7) : null);
        }
        // Twice the same, so one bad digit can't flip the direction or the step size. A reply cut short is asked for again.
        var s = Retry(tries, Read);
        for (int i = 0; i < 4; i++) { var again = Retry(tries, Read); if (again == s && (s.MaxPosition != null || i >= 2)) break; s = again; }
        return s;
    }
    /// steps > 0 moves out, < 0 moves in. There is no reply until '*' at the end. Never retried blindly.
    public void StartMove(int steps)
    {
        if (steps == 0 || Math.Abs(steps) > 65535) throw new ArgumentOutOfRangeException(nameof(steps));
        lock (_lock)
        {
            Pull(); _done = false;
            var cmd = (steps > 0 ? "O" : "I") + Math.Abs(steps).ToString("00000", CultureInfo.InvariantCulture);
            log(cmd); Raw(() => link.Write(cmd));
        }
    }
    /// True if the controller acknowledged it, with any reply or with its "move finished" sign.
    /// Always sent whole and in step: a shifted one contains "ITx", which a careless controller could take for a move.
    public bool Quit()
    {
        lock (_lock)
        {
            for (int i = 0; i < 2; i++)
            {
                Pull(); _done = false; Raw(() => link.Write("FQUITx")); var got = "";
                for (var sw = Stopwatch.StartNew(); sw.ElapsedMilliseconds < Math.Clamp(_slowest * 2, 400, 1000);)
                {
                    got += Pull();
                    if (got.Contains("ER=")) { log("FQUITx -> ER"); Resync(); break; }
                    if (_done || Lines(got).Any(l => Any.IsMatch(l.Trim('\n', ' ', '\0')))) { log("FQUITx -> " + (_done ? "*" : "") + Show(got)); return true; }
                    Thread.Sleep(5);
                }
                if (!got.Contains("ER=")) { log("FQUITx -> no reply"); return false; }
            }
            return false;
        }
    }
    public void Set(string cmd, bool strict = true)
    {
        if (cmd.Length != 6) throw new ArgumentException("Commands are six characters: " + cmd);
        Retry(3, () => Ask(cmd, strict ? Done : Any, 1200));
    }
    public void CompensationOff() => Set("FMMODE", false);
}
