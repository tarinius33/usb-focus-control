using System.Diagnostics;

namespace UsbFocus;

public sealed class Config
{
    public string Port { get; set; } = "auto";
    public int InnerLimit { get; set; } = 0;
    public int OuterLimit { get; set; } = 65535;
    public double StepMicrons { get; set; } = 0;          // 0 = never measured
    public bool StepMeasuredInHalfSteps { get; set; } = true;
    /// Backlash compensation on or off. The two values below are kept either way.
    public bool UseBacklash { get; set; } = false;
    /// Run-up in steps. It must be more than the slack between motor and drawtube, which is about 175 half steps with the USB_Focus gear motor.
    /// Too much only costs a moment, too little leaves an error, so the default is more than twice that.
    public int Backlash { get; set; } = 400;
    /// Which way every move ends: 1 = in, 2 = out.
    public int FinalMove { get; set; } = 1;
    // ----- kept by the program, never set by the user
    public int? LastPosition { get; set; }
    public bool? KnownReversed { get; set; }              // what the controller was set to when the limits were made
    public bool? KnownHalfSteps { get; set; }
    public int? KnownMax { get; set; }
    /// Why moves are not allowed. On disk, so restarting the program can't clear it. Only the user can.
    public string? Block { get; set; }

    public string? Problem() =>
        InnerLimit < 0 || OuterLimit > 65535 || InnerLimit >= OuterLimit ? "The inner limit must be below the outer limit, both between 0 and 65535." :
        !double.IsFinite(StepMicrons) || StepMicrons < 0 || StepMicrons > 20 ? "Step size must be between 0 and 20 microns." :
        Backlash is < 0 or > 2000 ? "Backlash must be between 0 and 2000 steps." : FinalMove is not (1 or 2) ? "The final movement must be in or out." : null;
    /// Limits are optional. Without them there is nothing a lost count could break, so nothing ever has to be confirmed.
    public bool Limited => InnerLimit > 0 || OuterLimit < 65535;
    public Config Copy() => (Config)MemberwiseClone();
}

/// Settings to change; anything left out stays as it is.
public sealed record ConfigPatch(string? Port = null, int? InnerLimit = null, int? OuterLimit = null, double? StepMicrons = null, bool? UseBacklash = null, int? Backlash = null, int? FinalMove = null);
public sealed record ControllerPatch(int? Speed = null, bool? Reversed = null, bool? HalfSteps = null, int? MaxPosition = null);

public sealed record State(bool Connected, bool Wanted, string? Port, int? Position, bool Moving, int? Target, int? Via, double? Temperature, int MaxStep, string? Block, string? Problem, bool Held, Config Config, ControllerSettings? Controller);

public enum Err { NotConnected, InvalidValue, InvalidOperation, Driver }
public sealed class FocuserException(Err code, string m) : Exception(m) { public Err Code => code; }

/// Tunable so the tests can run quickly.
public sealed record Timing(int PollMs = 300, int StallMs = 6000, int GraceMs = 500, int HaltGraceMs = 1500, int IdlePollMs = 500, int StaleMs = 15000, int DropMs = 60000,
    int ReconnectMs = 3000, int StopMs = 8000, int ResyncMs = 100, int SilentBaseMs = 30000, double SilentStepsPerSecond = 20, int RecoverMs = 60000, int NoProbeMs = 15000, int HoldMs = 15000, int TempMs = 15000, int AnswerMs = 2000);

public sealed class Focuser : IDisposable
{
    public const int MaxSection = 100;  // steps sent to the motor at a time
    const int Slack = 5;                // steps a reading may differ before it means something moved
    public const int MaxFreeJog = 100;  // steps per click when the limits are being ignored

    readonly Func<Config, (string name, ILink link)> _open;
    readonly Action<string> _log; readonly Action<Config> _store; readonly Timing _t;
    readonly object _gate = new();      // guards the connection, the settings and the start and end of every move
    readonly Thread _worker; volatile bool _disposed;
    Protocol? _p; ILink? _link; volatile bool _wanted, _up, _moving; long _holdUntil;
    double _rate;                       // fastest the motor has been seen to turn, in steps per ms
    bool _counts;                       // this controller has been seen counting during a move, so a still counter means a still motor
    int _asked;                         // 1 while a move from a program waits for the controller to answer
    int _halts, _moveHalts;             // every Halt counts up; a move ends as soon as the count differs from when it was asked for
    string? _fault, _saveError, _note;
    int _run;                           // steps moved in one direction since it last turned round (+ is out); 0 when not known
    Task _moveTask = Task.CompletedTask;
    int _pos; long _posAt = -1, _tempAt = -1, _downAt = -1, _tempNext, _setNext; double _temp;
    (int lo, int hi)? _expect;          // where the position must be when a lost connection comes back
    volatile Config _cfg;
    public Config Cfg => _cfg;
    public ControllerSettings? Controller { get; private set; }
    public string? PortName { get; private set; }
    public string? Warning { get; set; }
    public string? Block => _cfg.Block;
    public string? Problem => Block ?? _fault ?? _saveError ?? _note ?? Warning;
    public int? Target { get; private set; }
    int? _via;                          // where a move goes first, to take up the slack

    public Focuser(Config cfg, Func<Config, (string, ILink)> open, Action<Config> save, Action<string> log, Timing? t = null)
    {
        _cfg = cfg; _open = open; _store = save; _log = log; _t = t ?? new();
        _worker = new Thread(Work) { IsBackground = true, Name = "focuser" }; _worker.Start();
    }
    static long Now => Environment.TickCount64;

    // ---------- settings on disk
    /// True if it is safely on disk. Memory is updated either way.
    bool Save(Config c)
    {
        _cfg = c;
        try { _store(c); _saveError = null; return true; }
        catch (Exception e) { _saveError = "The settings could not be saved, so they will be lost when the program closes. " + e.Message; _log(_saveError); return false; }
    }
    bool SetBlock(string why) { _log("BLOCKED " + why); if (_cfg.Block == why) return _saveError == null; var c = _cfg.Copy(); c.Block = why; return Save(c); }

    /// Record the state the limits belong to. Never while blocked: that would turn a wrong state into the trusted one.
    void Remember()
    {
        var o = _cfg; if (o.Block != null) return;
        var c = o.Copy(); c.LastPosition = _pos;
        if (Controller is { } k) { c.KnownReversed = k.Reversed; c.KnownHalfSteps = k.HalfSteps; c.KnownMax = k.MaxPosition ?? o.KnownMax; }
        if ((c.LastPosition, c.KnownReversed, c.KnownHalfSteps, c.KnownMax) != (o.LastPosition, o.KnownReversed, o.KnownHalfSteps, o.KnownMax)) Save(c);
    }

    // ---------- connection
    public bool Connected => _wanted && _up;
    public bool Wanted => _wanted;
    /// A short dropout that is being repaired. Imaging programs can give up for the night if they are told about every one of these.
    public bool Recovering => _wanted && !_up && Volatile.Read(ref _downAt) is >= 0 and var at && Now - at < _t.RecoverMs;

    public void Connect()
    {
        lock (_gate)
        {
            bool before = _wanted; _wanted = true; if (_up) return;
            try { OpenNow(); }
            catch (Exception e) { _wanted = before; _note = e.Message; throw new FocuserException(Err.NotConnected, e.Message); }   // a running reconnect carries on
        }
    }

    void OpenNow()
    {
        ILink? link = null;
        try
        {
            (var name, link) = _open(_cfg);
            try { link.Open(); }
            catch (UnauthorizedAccessException) { throw new LinkLostException($"{name} is in use by another program. Close the old USB_Focus program, and disconnect the old driver in your imaging software."); }
            catch (Exception e) { throw new LinkLostException($"Could not open {name}: {e.Message}"); }
            var p = new Protocol(link, _log, _t.ResyncMs);
            try { p.Identify(); }
            catch (NoAnswerException) { throw new LinkLostException($"The device on {name} did not answer as a USB_Focus."); }
            string? note = null;
            for (int i = 0; i < 3 && !p.Quit(); i++) { }   // whatever was going on before, start from a standstill
            // In this mode the controller moves the motor by itself and knows nothing of the limits, so it is always off.
            try { p.CompensationOff(); } catch (NoAnswerException) { note = "The focuser did not confirm that its own temperature compensation is off."; }
            int pos = p.ConfirmedPosition();
            ControllerSettings? set = null;
            try { set = p.Settings(); } catch (NoAnswerException) { note = "The focuser did not report its stored settings, so moves have to wait."; }
            // Anything that can still fail comes before the link is taken over, or it would never be closed.
            double? temp = null; _tempNext = 0; try { temp = ReadTemp(p); } catch (NoAnswerException) { _tempNext = Now + _t.NoProbeMs; }
            CompareWithLastTime(pos, set);
            Controller = set; PortName = name; SetPos(pos); _tempAt = -1; if (temp is { } t) { _temp = t; _tempAt = Now; }
            _p = p; _link = link; link = null; _expect = null; _note = note; _run = 0;
            Volatile.Write(ref _downAt, -1); _up = true; Remember();
            _log($"connected on {name}, position {pos}, {set}");
        }
        finally { link?.Dispose(); }
    }

    void CompareWithLastTime(int pos, ControllerSettings? set)
    {
        var c = _cfg; if (c.Block != null || !c.Limited) return;
        var diff = new List<string>();
        if (set != null)
        {
            if (c.KnownReversed is { } r && r != set.Reversed) diff.Add($"reverse rotation was {(r ? "on" : "off")} and is now {(r ? "off" : "on")}");
            if (c.KnownHalfSteps is { } h && h != set.HalfSteps) diff.Add($"half steps was {(h ? "on" : "off")} and is now {(h ? "off" : "on")}");
            if (c.KnownMax is { } m && set.MaxPosition is { } n && m != n) diff.Add($"max position was {m} and is now {n}");
        }
        if (diff.Count > 0) SetBlock($"The settings stored in the focuser have changed: {string.Join(", ", diff)}. In could now mean out, and the limits may be wrong. Put them back below, then check the drawtube.");
        else if (_expect is { } e ? pos < e.lo - Slack || pos > e.hi + Slack : c.LastPosition is { } l && Math.Abs(l - pos) > 50)
            SetBlock($"The position is now {pos}, but {(_expect is { } x ? x.lo == x.hi ? $"it was {x.lo}" : $"it should be between {x.lo} and {x.hi}" : $"it was {c.LastPosition}")} before. If you moved it yourself, that is fine. If not, the count was lost and the limits are wrong. Check the drawtube.");
    }

    public void Disconnect()
    {
        Interlocked.Increment(ref _halts);                 // cancels a move that is still waiting its turn
        lock (_gate) { _wanted = false; Interlocked.Increment(ref _halts); }
        if (!_moveTask.Wait(9000)) _log("the last move is still winding down");
        lock (_gate)
        {
            if (_wanted) return;                           // someone connected again meanwhile
            if (!_up && _expect is { } e && e.lo != e.hi)  // the link was lost during a move: one try at stopping it before letting go
            {
                ILink? l = null;
                try { (_, l) = _open(_cfg); l.Open(); var p = new Protocol(l, _log, _t.ResyncMs); p.Identify(); for (int i = 0; i < 3 && !p.Quit(); i++) { } } catch (Exception x) { _log("could not stop it on disconnect: " + x.Message); }
                finally { l?.Dispose(); }
            }
            Drop(null); Volatile.Write(ref _downAt, -1);
        }
    }
    /// Call with _gate held.
    void Drop(string? why)
    {
        if (_up || why != null) _log("disconnected" + (why == null ? "" : ": " + why));
        if (_up && _expect == null) _expect = (_pos, _pos);
        if (_up) Volatile.Write(ref _downAt, Now);
        _up = false; try { _link?.Dispose(); } catch { } _link = null; _p = null; if (why != null) _note = why;
    }
    Protocol Live() => _up && _p is { } p && _wanted ? p : throw new FocuserException(Err.NotConnected, Problem ?? "The focuser is not connected.");

    // ---------- background: keeps readings fresh, notices a pulled cable, reconnects
    void Work()
    {
        long last = 0; bool awake = false;
        while (!_disposed)
        {
            Thread.Sleep(Math.Min(100, _t.IdlePollMs));
            try
            {
                if (_wanted != awake) { awake = _wanted; Power.KeepAwake(awake); }
                bool fresh = !_up && _expect != null && Volatile.Read(ref _downAt) > last;   // just lost: try again at once, then every few seconds
                if (!_wanted || _moving || !fresh && Now - last < (_up ? _t.IdlePollMs : _t.ReconnectMs)) continue;
                if (fresh) last = Now;
                lock (_gate)
                {
                    if (!_wanted || _moving) continue;
                    if (!_up) { try { OpenNow(); } catch (Exception e) { _note = e.Message; } }
                    else
                    {
                        try { IdlePoll(_p!); }
                        // Quiet is survivable, for example while the hand controller is used. Only a long silence counts as lost.
                        catch (NoAnswerException) { if (Now - Volatile.Read(ref _posAt) > _t.DropMs) Drop("The focuser stopped answering. Trying to reconnect."); }
                        catch (LinkLostException e) { Drop(e.Message); }
                    }
                }
                if (!(!_up && Volatile.Read(ref _downAt) > last)) last = Now;
            }
            catch (Exception e) { _log("worker: " + e); }
        }
        Power.KeepAwake(false);
    }
    void IdlePoll(Protocol p)
    {
        p.Quiet = true;
        try
        {
            int pos = p.Position(1); if (Math.Abs(pos - _pos) > Slack) pos = p.ConfirmedPosition(1500);
            CheckJump(pos); if (pos != _pos) _run = 0; SetPos(pos);
            if (Controller == null && Now >= _setNext)
            {
                _setNext = Now + 3000;
                try { var set = p.Settings(1); CompareWithLastTime(pos, set); Controller = set; _note = null; Remember(); } catch (NoAnswerException) { }
            }
            // Without a probe every try costs a second or two, so a failure is not repeated at once: moves come first.
            if (Now >= _tempNext) try { _temp = ReadTemp(p); _tempAt = Now; _tempNext = Now + _t.TempMs; } catch (NoAnswerException) { _tempNext = Now + _t.NoProbeMs; }
        }
        finally { p.Quiet = false; }
    }
    /// The hand controller moves the motor by itself and the count is only reported when its button is let go, so a change of any size
    /// is normal and the new count is right. Only a count that falls to about nothing means the controller has forgotten it.
    void CheckJump(int pos)
    {
        if (pos != _pos) _log($"moved outside this program, from {_pos} to {pos}");
        if (Block == null && pos < 50 && _pos > 500)
        {
            if (_cfg.Limited) SetBlock($"The focuser's count went from {_pos} to {pos} by itself, so it has probably been reset. The limits can't be trusted. Check the drawtube.");
            else _note = $"The focuser's count went from {_pos} to {pos} by itself, so it has probably been reset. Positions from before no longer match.";
        }
    }
    /// A dropped character can turn 21.0 into 1.0, or -21 into 21, so a sudden change must be seen twice.
    double ReadTemp(Protocol p)
    {
        double t = p.Temperature(); if (_tempAt >= 0 && Math.Abs(t - _temp) <= 1) return t;
        for (int i = 0; i < 4; i++) { double again = p.Temperature(); if (Math.Abs(again - t) <= 0.5) return again; t = again; }
        throw new NoAnswerException("The temperature reading is not steady.");
    }
    void SetPos(int p) { _pos = p; Volatile.Write(ref _posAt, Now); }

    // ---------- readings: a real recent value, or an error. Never an old one passed off as new.
    public int Position
    {
        get
        {
            // While a short dropout is repaired with the motor known to be still, the last count stays true for as long as it would anyway.
            if (!Resting) Live();
            if (!_moving && Volatile.Read(ref _asked) == 0 && Now - Volatile.Read(ref _posAt) > _t.StaleMs) throw new FocuserException(Err.Driver, "The focuser is not answering position requests.");
            return _pos;
        }
    }
    public double Temperature
    {
        get
        {
            if (!Resting) Live(); var at = Volatile.Read(ref _tempAt);
            if (at < 0 || !_moving && Now - at > 60000) throw new FocuserException(Err.Driver, "No valid temperature reading. Is the probe plugged in?");
            return _temp;
        }
    }
    bool Resting => Recovering && !_moving && _expect is { } e && e.lo == e.hi;
    /// Asked first, then moving: a move that has just begun is always one of the two.
    public bool IsMoving { get { if (Volatile.Read(ref _asked) == 1 || _moving) return true; if (!Resting) Live(); return _moving; } }
    int ControllerMax => Controller?.MaxPosition is > 0 and var m ? m : 65535;
    public int MaxStep => Math.Min(_cfg.OuterLimit, ControllerMax);
    /// Follows the controller's half/full setting, whichever mode it was measured in.
    public double StepSize
    {
        get
        {
            var c = _cfg; if (c.StepMicrons <= 0) throw new FocuserException(Err.Driver, "Step size has not been measured yet. Set it in the USB Focus Control window.");
            var half = Controller?.HalfSteps ?? c.StepMeasuredInHalfSteps;
            return half == c.StepMeasuredInHalfSteps ? c.StepMicrons : half ? c.StepMicrons / 2 : c.StepMicrons * 2;
        }
    }

    // ---------- moving
    /// From another program. Beyond the scale it goes to the end, as the ASCOM standard asks; short of the inner limit it is refused.
    public void MoveFromProgram(int target)
    {
        if (Held) throw new FocuserException(Err.InvalidOperation, "Just stopped from the USB Focus Control window. Try again in a few seconds.");
        // The controller goes quiet for a few seconds now and then, and a program must not be kept waiting that long, nor be refused for it:
        // one refusal ends a whole autofocus run. So the move is accepted, counts as moving, and starts as soon as the controller answers.
        if (Interlocked.Exchange(ref _asked, 1) == 1) throw new FocuserException(Err.InvalidOperation, "The focuser is already moving.");
        int halts = Volatile.Read(ref _halts);
        bool late = false;
        var t = Task.Factory.StartNew(() =>
        {
            try { Start(_ => target > MaxStep ? MaxStep : target < 0 && _cfg.InnerLimit == 0 ? 0 : target, false, true, halts); }
            catch (Exception e) when (Volatile.Read(ref late)) { _fault = $"The move to {target} was not made. " + e.Message; _log("PROBLEM " + _fault); }
            finally { Volatile.Write(ref _asked, 0); }
        }, TaskCreationOptions.LongRunning);
        try { if (t.Wait(_t.AnswerMs)) return; Volatile.Write(ref late, true); if (t.IsFaulted) t.Wait(); }
        catch (AggregateException e) { System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e.InnerException!).Throw(); }
        _log($"the controller is quiet, the move to {target} starts when it answers");
    }
    public void Move(int target) => Start(_ => target, false, false);
    /// Relative, from the window. 'seen' is the position the user was looking at; if that is no longer true, nothing moves.
    public void Jog(int by, int seen, bool ignoreLimits = false)
    {
        if (ignoreLimits && Math.Abs((long)by) > MaxFreeJog) throw new FocuserException(Err.InvalidValue, $"At most {MaxFreeJog} steps at a time while the limits are ignored.");
        if (Math.Abs((long)by) > 65535) throw new FocuserException(Err.InvalidValue, "That is too far.");
        Start(from => Math.Abs(from - seen) <= Slack ? from + by : throw new FocuserException(Err.InvalidOperation, $"It had already moved to {from}, so nothing was done. Look at the new position and try again."), ignoreLimits, false);
    }

    void Start(Func<int, int> aim, bool ignoreLimits, bool program, int? asOf = null)
    {
        int halts = asOf ?? Volatile.Read(ref _halts);
        if (!Monitor.TryEnter(_gate, program ? 20_000 : 2200)) throw new FocuserException(Err.InvalidOperation, "The focuser is busy. Try again.");
        try
        {
            var p = Live();
            if (_moving) throw new FocuserException(Err.InvalidOperation, "The focuser is already moving.");
            // Small watched steps stay possible, or the limits could never be found again.
            if (Block is { } b && !ignoreLimits) throw new FocuserException(Err.InvalidOperation, b);
            int lo = ignoreLimits ? 0 : _cfg.InnerLimit, hi = ignoreLimits ? ControllerMax : MaxStep;
            if (Controller == null && !ignoreLimits) throw new FocuserException(Err.InvalidOperation, "The focuser has not reported its stored settings yet, so which way is in is not certain. Trying again.");
            if (lo >= hi) throw new FocuserException(Err.InvalidOperation, $"The inner limit {lo} is not below the highest position {hi}. Fix the limits first.");
            int from;
            // Moves are sent as a distance, so the start must be known for certain before anything is sent.
            try { from = p.ConfirmedPosition(program ? 12_000 : 2500); }
            catch (NoAnswerException e) { throw new FocuserException(Err.Driver, "Did not move: " + e.Message); }
            catch (LinkLostException e) { Drop(e.Message); throw new FocuserException(Err.NotConnected, e.Message); }
            CheckJump(from); if (from != _pos) _run = 0; SetPos(from); if (Block is { } b2 && !ignoreLimits) throw new FocuserException(Err.InvalidOperation, b2);
            int target = aim(from);
            _log($"{(program ? "program" : "window")} asks for {target}, now at {from}");
            if (target < lo || target > hi) throw new FocuserException(Err.InvalidValue, $"{target} is outside the allowed range {lo} to {hi}.");
            _fault = null; _note = null; Target = target;
            if (from == target) return;
            int? via = ignoreLimits ? null : Overshoot(from, target, lo, hi);
            _moveHalts = halts; _moving = true; Interlocked.MemoryBarrier();
            if (Halted || program && Held) { _moving = false; return; }       // stopped while still getting ready
            _moveTask = Task.Factory.StartNew(() => RunMove(p, from, via, target), TaskCreationOptions.LongRunning);
        }
        finally { Monitor.Exit(_gate); }
    }
    /// With backlash set, every move ends in the chosen direction with at least that many steps of run-up, so the gears always
    /// push the same way. Returns the place to go to first, or null if going straight there already does that.
    int? Overshoot(int from, int target, int lo, int hi)
    {
        int slack = _cfg.UseBacklash ? _cfg.Backlash : 0, way = _cfg.FinalMove == 2 ? 1 : -1, d = (target - from) * way;
        if (slack == 0 || d > 0 && d + Math.Max(0, _run * way) >= slack) return null;
        int via = Math.Clamp(target - way * slack, lo, hi);
        if (Math.Abs(target - via) < slack) _note = $"{target} is only {Math.Abs(target - via)} steps from the {(way > 0 ? "inner" : "outer")} limit, so the backlash of {slack} could not be taken up fully.";
        return via == target ? null : via;
    }
    void Ran(int d) { if (d != 0) _run = Math.Sign(d) == Math.Sign(_run) ? _run + d : d; }
    bool Halted => Volatile.Read(ref _halts) != _moveHalts;

    void RunMove(Protocol p, int from, int? via, int target)
    {
        string? bad = null, block = null; bool lost = false; int at = from, step = from, again = 0; _via = via;
        try
        {
            // The real controller only updates its count when a move ends (seen in its log). So a long move is
            // done in short sections: each one is checked before the next is sent, and Stop, a pulled cable or a wrong
            // direction can never cost more than one section.
            while ((_via != null || at != target) && block == null && !Halted)
            {
                int goal = _via ?? target; if (at == goal) { _via = null; continue; }
                int most = _rate > 0 ? (int)Math.Clamp(_rate * 600, 20, MaxSection) : 50, next = at + Math.Clamp(goal - at, -most, most);
                step = next; block = Drive(p, at, next); Ran(_pos - at);
                if (_pos != next)
                {
                    // A command sent into one of the controller's silences can vanish. Send it again only if the motor was told to stop
                    // and the count, read twice, has not changed by a single step.
                    if (block != null || Halted || _pos != at || again >= 2 || p.ConfirmedPosition() != at) break;
                    again++; _log($"section to {next} did not start, sending it again"); continue;
                }
                at = next; again = 0;
            }
            int end = p.ConfirmedPosition(); if (end != _pos) _run = 0; SetPos(end); int far = via ?? from;
            // However the move ended, also by Stop, it must have ended somewhere on its own path.
            if (block == null && (end < Math.Min(far, Math.Min(from, target)) - Slack || end > Math.Max(far, Math.Max(from, target)) + Slack)) block = OffPath(end, from, target);
            if (block == null && !Halted && end != target) bad = $"The focuser stopped at {end} instead of {target}.";
        }
        catch (LinkLostException e) { lost = true; bad = "The connection was lost during a move. " + e.Message; }
        catch (Exception e)
        {
            // Not certain what the motor is doing: tell it to stop, then start over with a fresh, checked connection.
            lost = true; bad = "A move could not be confirmed. " + e.Message; if (e is not NoAnswerException) _log(e.ToString());
            try { for (int i = 0; i < 3 && !p.Quit(); i++) { } } catch (LinkLostException) { }
        }
        lock (_gate)
        {
            if (bad != null) { _fault = bad; _log("PROBLEM " + bad); }
            if (block != null && _cfg.Limited) SetBlock(block); else if (block != null) { _fault = block; _log("PROBLEM " + block); }
            if (!ReferenceEquals(_p, p)) { }               // this connection has already been replaced
            else if (lost) { _expect = (Math.Min(at, step), Math.Max(at, step)); Drop(null); }
            else Remember();
            _via = null; _moving = false;
        }
    }

    static string OffPath(int at, int from, int target) => $"The position went to {at} during a move from {from} to {target}, so it was stopped. Either the hand controller was used, or the focuser lost count or turned the wrong way. Check the drawtube.";

    /// Runs one move and returns only when the motor is known to have stopped. Returns a reason to block further moves, or null.
    string? Drive(Protocol p, int from, int target)
    {
        int lo = Math.Min(from, target) - Slack, hi = Math.Max(from, target) + Slack, prev = from, dir = Math.Sign(target - from);
        if (Halted) return null;
        p.StartMove(target - from);
        var sw = Stopwatch.StartNew(); long lastPoll = Math.Min(0, 100 - _t.PollMs), lastChange = 0, reached = -1, answered = -1; bool underway = false, star = false; int gap = _t.PollMs;
        // The long limit is only for a controller whose counter might not move until the end.
        double silentLimit = _rate > 0 ? _t.StallMs + Math.Abs(target - from) / _rate * 4 : _t.SilentBaseMs + Math.Abs(target - from) / _t.SilentStepsPerSecond * 1000;
        while (true)
        {
            Thread.Sleep(10);
            long now = sw.ElapsedMilliseconds;
            // Let a section that is nearly done finish: then the count is certain. Only force it if that takes too long.
            if (Halted && now > _t.HaltGraceMs) { StopNow(p); return null; }
            bool doneNow = p.TakeDone(); star |= doneNow;
            if (!doneNow && now - lastPoll < gap) continue;
            int pos;
            try { pos = p.Position(1, 1000, () => Halted && sw.ElapsedMilliseconds > _t.HaltGraceMs); gap = _t.PollMs; answered = sw.ElapsedMilliseconds; }
            catch (NoAnswerException)
            {
                lastPoll = sw.ElapsedMilliseconds; gap = Math.Min(gap * 2, 1500);
                if (!Halted && lastPoll - Math.Max(0, answered) > (star || answered >= 0 ? _t.StallMs * 2 : silentLimit)) throw;   // it was answering and went quiet
                continue;
            }
            // The position must stay between start and target. Anything else means a wrong direction, a wrong distance,
            // the hand controller, or a controller that restarted: stop first, then find out.
            // It must also never go back: a controller that restarts may return with the count it had when the move began.
            bool Wrong(int x) => x < lo || x > hi || (x - prev) * dir < -Slack;
            if (Wrong(pos))
            {
                p.Quit(); int again; try { again = p.Position(2, 1000); } catch (NoAnswerException) { again = pos; }
                if (Wrong(again))
                {
                    StopNow(p); _log($"outside the path: {pos}, {again}, path {lo}..{hi}, now {_pos}");
                    return OffPath(_pos, from, target);
                }
                pos = again;                               // one misread digit; the stop has been sent, so the move ends short and is reported
            }
            lastPoll = now = sw.ElapsedMilliseconds; star |= p.TakeDone();
            if (pos != prev) lastChange = now;
            if (pos != target) { underway = true; if (pos != from) _counts = true; }
            prev = pos; SetPos(pos);
            if (pos == target)
            {
                if (star) { if (Math.Abs(target - from) >= 20) _rate = Math.Max(_rate, Math.Min(Math.Abs(target - from) / (double)Math.Max(now, 1), 20)); return null; }
                if (reached < 0) reached = now;
                // '*' is the controller's own word that it has finished. If that got lost, believe the count only if it was
                // seen to be different while the motor was running.
                if (underway && now - reached >= _t.GraceMs) return null;
                if (now - reached >= silentLimit) { StopNow(p); return null; }
            }
            else
            {
                reached = -1;
                // A counter that has not moved yet may be one that only updates at the end, so give it the long limit.
                if (now - lastChange > (star ? Math.Min(1500, _t.StallMs) : _counts ? _t.StallMs : silentLimit)) { StopNow(p); return null; }
            }
        }
    }

    /// Keeps telling the motor to stop until it has acknowledged and the position has held still.
    void StopNow(Protocol p)
    {
        var sw = Stopwatch.StartNew(); int same = 0, last = -1; bool ack = p.Quit();
        while (sw.ElapsedMilliseconds < _t.StopMs)
        {
            Thread.Sleep(100);
            int pos; try { pos = p.Position(1, 1000); } catch (NoAnswerException) { ack |= p.Quit(); continue; }
            same = pos == last ? same + 1 : 0; last = pos; SetPos(pos);
            if (ack && same >= 2 || _counts && same >= 3 || same >= 10) { _log("stopped at " + pos); return; }
            if (!ack || same == 0) ack |= p.Quit();
        }
        throw new NoAnswerException("The focuser did not confirm that it stopped.");
    }

    /// Returns once the motor is confirmed stopped, or after a few seconds (IsMoving then stays true until it is).
    public void Halt()
    {
        Interlocked.Increment(ref _halts);                 // also cancels a move that is still getting ready
        if (!_moving)
        {
            var p = Live();
            try { for (int i = 0; i < 3; i++) if (p.Quit()) return; p.ConfirmedPosition(2000); }   // no acknowledgement, but it is standing still
            catch (NoAnswerException e) { throw new FocuserException(Err.Driver, "It could not be confirmed that the focuser stopped. " + e.Message); }
            catch (LinkLostException e) { throw new FocuserException(Err.NotConnected, e.Message); }
            return;
        }
        for (var sw = Stopwatch.StartNew(); _moving && sw.ElapsedMilliseconds < 4000;) Thread.Sleep(10);
    }
    /// Stop, and stay stopped: a program may repeat a move until it arrives or is refused, so for a while it is refused.
    public void StopAndHold() { Volatile.Write(ref _holdUntil, Now + _t.HoldMs); try { Halt(); } finally { Volatile.Write(ref _holdUntil, Now + _t.HoldMs); } }
    public bool Held => Now < Volatile.Read(ref _holdUntil);

    /// The user has looked at the drawtube and accepts the position and settings the focuser reports.
    /// 'seen' is the message they were shown, so an answer to one question can't clear another.
    public void Confirm(string seen)
    {
        lock (_gate)
        {
            var p = Live(); if (_moving) throw new FocuserException(Err.InvalidOperation, "Wait for the move to finish.");
            if (Block == null) return;
            if (Block != seen) throw new FocuserException(Err.InvalidOperation, "The warning has changed. Read it again.");
            Guard(() => { SetPos(p.ConfirmedPosition()); Controller = p.Settings(); });
            if (_pos < _cfg.InnerLimit - Slack || _pos > _cfg.OuterLimit + Slack)
                throw new FocuserException(Err.InvalidOperation, $"The position {_pos} is outside your limits, so they belong to an old count. Tick Ignore limits, find both ends again in small steps, and save new limits first.");
            var c = _cfg.Copy(); c.Block = null; _cfg = c; _fault = _note = null; _saveError = null;
            var before = c.LastPosition; Remember(); if (ReferenceEquals(_cfg, c)) Save(c);
            _log($"confirmed by the user at {_pos}");
        }
    }
    void Guard(Action a)
    {
        try { a(); }
        catch (NoAnswerException e) { throw new FocuserException(Err.Driver, e.Message); }
        catch (LinkLostException e) { Drop(e.Message); throw new FocuserException(Err.NotConnected, e.Message); }
    }

    // ---------- settings
    public void Update(ConfigPatch w)
    {
        lock (_gate)
        {
            if (_moving) throw new FocuserException(Err.InvalidOperation, "Wait for the move to finish.");
            var c = _cfg.Copy();
            if (w.Port != null) { if (_wanted && w.Port != c.Port) throw new FocuserException(Err.InvalidOperation, "Disconnect before changing the port."); c.Port = w.Port.Trim() is { Length: > 0 } s ? s : "auto"; }
            c.InnerLimit = w.InnerLimit ?? c.InnerLimit; c.OuterLimit = w.OuterLimit ?? c.OuterLimit;
            if (_cfg.Limited && !c.Limited) c.Block = null;                                              // nothing left to protect
            if (!_cfg.Limited && c.Limited && Connected) c.LastPosition = _pos;                          // the count that these limits belong to
            if (w.StepMicrons is { } m) { c.StepMicrons = m; c.StepMeasuredInHalfSteps = Controller?.HalfSteps ?? c.StepMeasuredInHalfSteps; }
            c.UseBacklash = w.UseBacklash ?? c.UseBacklash; c.Backlash = w.Backlash ?? c.Backlash; if (w.FinalMove is { } fm) c.FinalMove = fm;
            if (c.Problem() is { } bad) throw new FocuserException(Err.InvalidValue, bad);
            if (!Save(c)) throw new FocuserException(Err.Driver, _saveError!);
        }
    }

    /// Sends only what changes, checks each answer, then reads everything back to prove it.
    public void ApplyController(ControllerPatch w)
    {
        if (w.Speed is < 2 or > 4) throw new FocuserException(Err.InvalidValue, "Speed must be 2, 3 or 4.");
        if (w.MaxPosition is < 1 or > 65535) throw new FocuserException(Err.InvalidValue, "Max position must be 1 to 65535.");
        lock (_gate)
        {
            var p = Live(); if (_moving) throw new FocuserException(Err.InvalidOperation, "Wait for the move to finish.");
            Guard(() =>
            {
                var now = p.Settings(); Controller = now;
                bool turn = w.Reversed is { } r && r != now.Reversed, step = w.HalfSteps is { } h && h != now.HalfSteps, max = w.MaxPosition is { } m && m != now.MaxPosition;
                if (max && w.MaxPosition < p.ConfirmedPosition()) throw new FocuserException(Err.InvalidValue, "Max position is below where the focuser is now.");
                // On disk before the command goes out, so nothing that goes wrong afterwards can leave moves allowed.
                if ((turn || step) && Block == null && _cfg.Limited && !SetBlock($"You changed the {(turn && step ? "direction and step mode" : turn ? "direction" : "step mode")}, so the limits no longer match the drawtube. Set them again below, then check the drawtube."))
                    throw new FocuserException(Err.Driver, "Nothing was changed. " + _saveError);
                try
                {
                    if (w.Speed is { } s && s != now.Speed) { _rate = 0; p.Set($"SMO{s:000}"); }
                    if (max) p.Set($"M{w.MaxPosition:00000}");
                    if (step) p.Set(w.HalfSteps == true ? "SMSTPD" : "SMSTPF", false);
                    if (turn) p.Set(w.Reversed == true ? "SMROTT" : "SMROTH", false);
                }
                finally { Controller = null; Controller = p.Settings(); _log("controller settings now " + Controller); }
            });
            var got = Controller!; Remember();
            if (w.Speed is { } a && a != got.Speed || w.Reversed is { } b && b != got.Reversed || w.HalfSteps is { } d && d != got.HalfSteps || w.MaxPosition is { } e && got.MaxPosition != null && e != got.MaxPosition)
                throw new FocuserException(Err.Driver, "The focuser did not keep every setting. The values now shown are what it reports.");
        }
    }

    /// Everything the window shows, taken at one moment. Null means there is no valid reading.
    public State Status()
    {
        double? temp = null; int? pos = null;
        try { pos = Position; } catch (FocuserException) { }
        try { temp = Temperature; } catch (FocuserException) { }
        return new(Connected, _wanted, PortName, pos, _moving, Target, _via, temp, MaxStep, Block, _fault ?? _saveError ?? _note ?? Warning, Held, _cfg, Controller);
    }
    public void Dispose() { if (_disposed) return; _disposed = true; Disconnect(); }
}

/// Stops Windows going to sleep while a focuser is connected.
static class Power
{
    [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern uint SetThreadExecutionState(uint flags);
    public static void KeepAwake(bool on) { if (OperatingSystem.IsWindows()) try { SetThreadExecutionState(on ? 0x80000001u : 0x80000000u); } catch { } }
}
