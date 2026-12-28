using System.IO.Pipes;
using System.Diagnostics;
using UsbFocus;
using Xunit;

[assembly: CollectionBehavior(MaxParallelThreads = 10)]
public abstract class Base : IDisposable
{
    protected readonly FakeController c = new() { Pos = 8350, Speed = 4000 };
    protected readonly List<Config> saved = []; protected Focuser? f; readonly List<string> log = []; protected Func<bool> failSave = () => false;
    protected static readonly Timing Fast = new(PollMs: 40, StallMs: 1000, GraceMs: 150, HaltGraceMs: 800, IdlePollMs: 100, StaleMs: 1500, DropMs: 2500, ReconnectMs: 200, StopMs: 8000, ResyncMs: 40, SilentBaseMs: 1500, SilentStepsPerSecond: 2000, RecoverMs: 2000, HoldMs: 1500, TempMs: 100);
    protected Focuser New(Config? cfg = null, Timing? t = null) => f = new Focuser(cfg ?? new Config(), _ => ("COM6", c), x => { if (failSave()) throw new IOException("disk full"); lock (saved) saved.Add(x); }, m => { lock (log) log.Add(m); }, t ?? Fast);
    protected Focuser Start(Config? cfg = null, Timing? t = null) { New(cfg, t).Connect(); return f!; }
    /// What a restart of the program sees: only what was saved.
    protected Focuser Restart() { f!.Dispose(); Config last; lock (saved) last = saved[^1].Copy(); return Start(last); }
    public void Dispose() { c.Unplugged = false; c.Mute = false; f?.Dispose(); }
    protected static void Until(Func<bool> ok, int ms = 8000) { var sw = Stopwatch.StartNew(); while (!ok()) { Assert.True(sw.ElapsedMilliseconds < ms, "timed out"); Thread.Sleep(5); } }
    protected bool Mv() { try { return f!.IsMoving; } catch (FocuserException) { return false; } }
    protected void Finish(int ms = 25000) => Until(() => !Mv(), ms);
    protected static FocuserException Fails(Err code, Action a) { var e = Assert.Throws<FocuserException>(a); Assert.Equal(code, e.Code); return e; }
    protected int Net() => Mvs().Sum(m => int.Parse(m[1..]) * (m[0] == 'O' ? 1 : -1));
    protected string[] Mvs() => c.Received.ToArray().Where(r => r[0] is 'O' or 'I').ToArray();
    protected static Config L(int lo = 4200, int hi = 20000) => new() { InnerLimit = lo, OuterLimit = hi };
    /// One wide limit, so everything that guards the limits is awake.
    protected static Config W(int? last = null) => new() { OuterLimit = 60000, LastPosition = last };
    protected string Tail() { lock (log) return "\n" + string.Join("\n", log.TakeLast(25)); }
    protected void Ok() => f!.Confirm(f.Block!);
}

public class PlainMoves : Base
{
    [Fact] public void Reads_position_and_settings() { Start(); Assert.Equal(8350, f!.Position); Assert.Equal("1505", f.Controller!.Firmware); Assert.True(f.Controller.HalfSteps); }
    [Fact] public void Moves_out() { Start().Move(9350); Assert.True(f!.IsMoving); Finish(); Assert.Equal(9350, c.Pos); Assert.Equal(9350, f.Position); Assert.Null(f.Problem); Assert.Equal(1000, Net()); Assert.All(Mvs(), m => Assert.InRange(int.Parse(m[1..]), 1, Focuser.MaxSection)); }
    [Fact] public void Moves_in() { Start().Move(8000); Finish(); Assert.Equal(8000, c.Pos); Assert.Equal(-350, Net()); }
    [Fact] public void Move_to_same_place_sends_nothing() { Start().Move(8350); Assert.False(f!.IsMoving); Assert.Empty(Mvs()); }
    [Fact] public void Second_move_goes_the_right_distance() { Start().Move(8500); Finish(); f!.Move(8350); Finish(); Assert.Equal(8350, c.Pos); }
    [Fact] public void Small_hand_moves_are_noticed_before_a_move() { Start(); c.Pos = 7000; f!.Move(7100); Finish(); Assert.Equal(7100, c.Pos); Assert.Equal(100, Net()); }
    [Fact] public void Hand_moves_show_up_by_themselves() { Start(); c.Pos = 7000; Until(() => f!.Position == 7000); Assert.Null(f!.Block); }
}

public class PlainMoves1 : Base
{
    [Fact] public void Cannot_start_a_move_during_a_move() { Start().Move(12000); Fails(Err.InvalidOperation, () => f!.Move(8000)); Finish(); Assert.Equal(12000, c.Pos); }
}

public class Limits : Base
{
    [Theory] [InlineData(4199)] [InlineData(-1)] [InlineData(20001)] [InlineData(70000)] [InlineData(int.MaxValue)] [InlineData(int.MinValue)]
    public void Outside_limits_is_refused(int to) { Start(L()); Fails(Err.InvalidValue, () => f!.Move(to)); Assert.Empty(Mvs()); }
    [Theory] [InlineData(4200)] [InlineData(20000)]
    public void Limits_themselves_are_allowed(int to) { Start(L()).Move(to); Finish(); Assert.Equal(to, c.Pos); }
    [Fact] public void Controller_max_also_counts() { c.Max = 9000; Start(); Assert.Equal(9000, f!.MaxStep); Fails(Err.InvalidValue, () => f.Move(9001)); }
    [Fact] public void Controller_max_zero_is_ignored() { c.Max = 0; Start(L()); Assert.Equal(20000, f!.MaxStep); }
    [Theory] [InlineData(65000)] [InlineData(int.MaxValue)] public void Programs_are_held_at_the_outer_limit(int ask) { Start(L(4200, 9000)).MoveFromProgram(ask); Finish(); Assert.Equal(9000, c.Pos); }
    [Fact] public void Programs_are_refused_below_the_inner_limit() { Start(L()); Fails(Err.InvalidValue, () => f!.MoveFromProgram(4100)); Fails(Err.InvalidValue, () => f!.MoveFromProgram(-10)); Assert.Empty(Mvs()); }
    [Fact] public void Programs_asking_below_zero_go_to_zero() { c.Pos = 500; Start().MoveFromProgram(-10); Finish(); Assert.Equal(0, c.Pos); }
}

public class Limits1 : Base
{
    [Fact] public void Limits_above_the_controllers_max_are_explained() { c.Max = 9000; Start(new Config { InnerLimit = 9500 }); Fails(Err.InvalidOperation, () => f!.Move(9600)); }
    [Fact] public void Lowering_the_outer_limit_still_lets_it_come_back_in() { Start(L(4200, 8000)); Fails(Err.InvalidValue, () => f!.Move(8340)); f!.Move(7900); Finish(); Assert.Equal(7900, c.Pos); }
}

public class JoggingFromThePanel : Base
{
    [Fact] public void Jog_moves_by_the_steps_shown() { Start(L()).Jog(-100, 8350); Finish(); Assert.Equal(8250, c.Pos); }
    [Theory] [InlineData(-100)] [InlineData(10)] public void Jog_from_an_old_position_does_nothing(int by) { Start(L()); c.Pos = 5400; Assert.Contains("5400", Fails(Err.InvalidOperation, () => f!.Jog(by, 8350)).Message); Assert.Empty(Mvs()); }
    [Fact] public void Jog_respects_limits() { Start(L(4200, 8400)); Fails(Err.InvalidValue, () => f!.Jog(100, 8350)); Assert.Empty(Mvs()); }
    [Fact] public void Ignoring_limits_is_small_steps_only() { Start(L(4200, 8400)); Fails(Err.InvalidValue, () => f!.Jog(101, 8350, true)); Fails(Err.InvalidValue, () => f!.Jog(int.MinValue, 8350, true)); f!.Jog(100, 8350, true); Finish(); Assert.Equal(100, Net()); }
    [Fact] public void Ignoring_limits_still_ends_at_zero_and_the_controllers_max() { c.Max = 8400; Start(W()); Fails(Err.InvalidValue, () => f!.Jog(100, 8350, true)); c.Pos = 40; Until(() => f!.Block != null || f.Position == 40); Assert.NotNull(f!.Block); Ok(); Fails(Err.InvalidValue, () => f.Jog(-100, 40, true)); Assert.Empty(Mvs()); }
}

public class TheWatchOnEveryMove : Base
{
    [Theory] [InlineData(9000)] [InlineData(8000)]
    public void Turning_the_wrong_way_is_stopped_and_blocks(int to) { Start(L()); c.Backwards = true; c.Speed = 1500; f!.Move(to); Finish(); Assert.False(c.Moving); Assert.InRange(c.Pos, 8350 - 330, 8350 + 330); Assert.Contains("wrong way", f.Block); Fails(Err.InvalidOperation, () => f.Move(8100)); }
    [Fact] public void Running_past_an_inward_target_is_stopped() { Start(L()); c.Speed = 1500; c.ExtraSteps = 9000; f!.Move(8250); Finish(); Assert.False(c.Moving); Assert.InRange(c.Pos, 7800, 8330); Assert.NotNull(f.Block); }
    [Fact] public void Running_past_the_target_is_stopped() { Start(L()); c.Speed = 1500; c.ExtraSteps = 9000; f!.Move(8450); Finish(); Assert.False(c.Moving); Assert.InRange(c.Pos, 8360, 8900); Assert.NotNull(f.Block); }
    [Theory] [InlineData(12000)] [InlineData(5000)]
    public void Controller_that_restarts_with_the_count_from_before_the_move_blocks(int to) { Start(L()).Move(to); Until(() => Math.Abs(c.Pos - 8350) > 600); c.Pos = 8350; Finish(); Assert.NotNull(f!.Block); int n = Mvs().Length; Fails(Err.InvalidOperation, () => f.Move(9000)); Assert.Equal(n, Mvs().Length); }
    [Fact] public void One_misread_does_not_disarm_the_jump_check() { c.Speed = 1500; Start(L()).Move(11000); Until(() => c.Pos > 8900); Finish(); Thread.Sleep(300); c.Pos = 5; Until(() => f!.Block != null); }
    [Fact] public void Hand_controller_during_a_move_stops_it() { Start(L()).Move(12000); Until(() => c.Pos > 8800); c.Bump(-2000); Finish(); Assert.False(c.Moving); Assert.NotNull(f!.Block); }
    [Theory] [InlineData(12000)] [InlineData(5000)]
    public void Controller_restart_during_a_move_blocks_even_after_a_restart(int to) { Start(L()).Move(to); Until(() => Math.Abs(c.Pos - 8350) > 400); c.Pos = 0; Finish(); Assert.NotNull(f!.Block); int n = Mvs().Length; Fails(Err.InvalidOperation, () => f.Move(9000)); Restart(); Assert.NotNull(f!.Block); Fails(Err.InvalidOperation, () => f!.Move(9000)); Assert.Equal(n, Mvs().Length); }
    [Fact] public void One_misread_digit_during_a_move_does_not_block() { Start(L()).Move(12000); Until(() => c.Pos > 8800); c.CorruptFirst = 1; Finish(); Assert.Null(f!.Block); Assert.False(c.Moving); }
}

public class BadReplies : Base
{
    [Fact] public void Position_unknown_means_no_move() { Start(); c.LoseReplies = 100; Assert.Throws<FocuserException>(() => f!.Move(9000)); Assert.Empty(Mvs()); }
    [Fact] public void One_lost_reply_is_harmless() { Start(); c.LoseReplies = 1; f!.Move(9000); Finish(); Assert.Equal(9000, c.Pos); }
    [Fact] public void One_corrupt_digit_is_caught() { Start(); c.CorruptReplies = 1; f!.Move(9000); Finish(); Assert.Equal(9000, c.Pos); }
    [Fact] public void Junk_before_a_reply_is_skipped() { Start(); c.Prefix.Enqueue("P=1\n\r"); c.Prefix.Enqueue("@@\n\r"); f!.Move(9000); Finish(); Assert.Equal(9000, c.Pos); }
    [Fact] public void Stays_in_step_after_lost_bytes() { Start(); for (int i = 1; i < 6; i++) { c.LoseInputBytes = i; Thread.Sleep(900); f!.Move(8350 + i * 10); Finish(); Assert.Equal(8350 + i * 10, c.Pos); } Assert.Equal(1, c.Opens); }
    [Fact] public void Silence_gives_errors_not_old_numbers() { Start(null, Fast with { DropMs = 60000 }); c.Mute = true; Until(() => { try { _ = f!.Position; return false; } catch (FocuserException e) { return e.Code == Err.Driver && f!.Connected; } }); }
    [Fact] public void Long_silence_reconnects_by_itself() { Start(); c.Mute = true; Until(() => !f!.Connected, 15000); c.Mute = false; Until(() => f!.Connected, 15000); Assert.Equal(8350, f!.Position); Assert.Null(f.Block); }
}

public class BadReplies1 : Base
{
    [Fact] public void Short_silence_does_not_disconnect() { Start(); c.Mute = true; Thread.Sleep(1000); Assert.True(f!.Connected); }
    [Fact] public void One_bad_digit_never_shows_as_a_position() { Start(); for (int n = 0; n < 4; n++) { c.CorruptFirst = 1; for (int i = 0; i < 120; i++) { Assert.Equal(8350, f!.Position); Thread.Sleep(5); } } Assert.Null(f!.Block); }
    [Fact] public void Cut_short_settings_reply_leaves_blanks_not_zeros() { c.ChopSettings = true; Start(); Assert.Null(f!.Controller!.MaxPosition); Assert.Equal(65535, f.MaxStep); f.ApplyController(new(Speed: 3)); Assert.Equal((65535, 5, 3), (c.Max, c.Thr, c.Spd)); }
    [Fact] public void Slow_controller_still_works() { c.ReplyDelayMs = 120; Start(L()).Move(9000); Finish(); Assert.Equal(9000, c.Pos); f!.Move(20000); Until(() => c.Pos > 9500); f.Halt(); Finish(); Assert.False(c.Moving); Assert.Null(f.Block); }
    [Fact] public void Nothing_that_looks_like_a_move_is_ever_sent_by_stopping_or_resync() { Start().Move(60000); Until(() => c.Pos > 9000); c.Mute = true; try { f!.Halt(); } catch (FocuserException) { } Thread.Sleep(3000); c.Mute = false; Finish(); Until(() => f!.Connected, 15000); Assert.All(c.Received.ToArray(), m => Assert.True(m[0] is not ('O' or 'I') || System.Text.RegularExpressions.Regex.IsMatch(m, "^O00[01][0-9][0-9]$"), m)); }
}

public class EndOfMove : Base
{
    [Fact] public void Missing_finished_sign_does_not_hang() { Start(); c.Speed = 170; c.JumpsAtEnd = true; f!.Move(8550); Finish(); c.DropStar = true; var sw = Stopwatch.StartNew(); f!.Move(9050); Finish(); Assert.Equal(9050, f.Position); Assert.True(sw.ElapsedMilliseconds < 9000); Assert.Null(f.Problem); }
    [Fact] public void Controller_silent_while_moving() { Start(); c.SilentWhileMoving = true; f!.Move(10350); Finish(); Assert.Equal(10350, c.Pos); Assert.Null(f.Problem); }
    [Fact] public void Counter_that_only_changes_at_the_end_of_a_long_move() { Start(); c.JumpsAtEnd = true; f!.Move(16350); Thread.Sleep(1200); Assert.True(f.IsMoving); Finish(); Assert.False(c.Moving); Assert.Equal(16350, f.Position); Assert.Null(f.Problem); }
    [Fact] public void Counter_that_jumps_at_the_start_is_not_taken_as_finished() { Start(); c.JumpsAtStart = true; f!.Move(12350); Thread.Sleep(400); Assert.True(f.IsMoving); Finish(); Assert.False(c.Moving); Assert.Equal(12350, c.Pos); }
    [Fact] public void Stopping_short_is_reported() { Start(); c.StallAt = 8600; f!.Move(9350); Finish(); Assert.Equal(8600, f.Position); Assert.Contains("8600 instead of 9350", f.Problem); Assert.Null(f.Block); }
    [Fact] public void Ignored_move_command_is_reported_soon_once_the_controller_is_known() { Start().Move(9000); Finish(); c.IgnoreMoves = true; var sw = Stopwatch.StartNew(); f!.Move(60000); Finish(); Assert.Contains("9000 instead of 60000", f.Problem); Assert.True(sw.ElapsedMilliseconds < 12000); }
    [Fact] public void Unconfirmed_move_shows_as_an_error_then_recovers() { Start().Move(60000); Until(() => c.Pos > 9000); c.Mute = true; Until(() => !Mv(), 20000); Assert.False(f!.Connected); c.Mute = false; Until(() => f.Connected, 20000); Assert.False(c.Moving); Assert.Contains("could not be confirmed", f.Problem); Assert.Null(f.Block); }
}

public class Halt : Base
{
    [Fact] public void Halt_returns_only_once_stopped() { Start().Move(40000); Until(() => c.Pos > 9000); f!.Halt(); Assert.False(f.IsMoving); Assert.False(c.Moving); int p = c.Pos; Assert.Equal(p, f.Position); Thread.Sleep(200); Assert.Equal(p, c.Pos); Assert.Null(f.Problem); }
    [Fact] public void Move_after_halt_lands_exactly() { Start().Move(20000); Until(() => c.Pos > 8900); f!.Halt(); Finish(); f.Move(8350); Finish(); Assert.Equal(8350, c.Pos); }
    [Theory] [InlineData("*DONE")] [InlineData("*")] [InlineData("")] [InlineData("DONE")] [InlineData("OK")]
    public void Halt_works_whatever_the_controller_answers(string reply) { c.QuitReply = reply; Start().Move(60000); Until(() => c.Pos > 9000); f!.Halt(); Assert.False(f.IsMoving); Assert.False(c.Moving); Assert.Null(f.Problem); Assert.True(f.Connected); }
    [Theory] [InlineData(1)] [InlineData(3)] [InlineData(5)]
    public void Halt_survives_lost_bytes(int n) { Start().Move(60000); Until(() => c.Pos > 9000); c.LoseInputBytes = n; f!.Halt(); Finish(); Assert.False(c.Moving); }
    [Fact] public void Halt_works_when_out_of_step() { c.Speed = 1500; Start().Move(60000); Until(() => c.Pos > 8700); c.Write("abc"); f!.Halt(); Finish(); Assert.False(c.Moving); }
    [Fact] public void Halt_survives_lost_replies() { Start().Move(40000); Until(() => c.Pos > 9000); c.LoseReplies = 3; f!.Halt(); Finish(); Assert.False(c.Moving); }
    [Fact] public void Lost_byte_while_watching_a_move_is_harmless() { Start().Move(14000); Until(() => c.Pos > 9000); c.LoseInputBytes = 1; Finish(); Assert.Equal(14000, c.Pos); Assert.Null(f!.Problem); }
}

public class Halt1 : Base
{
    [Theory] [InlineData(60)] [InlineData(300)] [InlineData(800)]
    public void Halt_while_a_move_is_getting_ready_cancels_it(int wait) { Start(null, Fast with { IdlePollMs = 60000 }); c.LoseReplies = 1; using var go = new ManualResetEventSlim(); var t = Task.Factory.StartNew(() => { go.Set(); try { f!.Move(12000); } catch (FocuserException) { } }, TaskCreationOptions.LongRunning); go.Wait(); Thread.Sleep(wait); f!.Halt(); t.Wait(); Finish(); Assert.Empty(Mvs()); }
    [Fact] public void Halt_that_nothing_answers_is_an_error() { Start(); c.Mute = true; Assert.Throws<FocuserException>(() => f!.Halt()); }
    [Fact] public void Late_reply_is_not_taken_for_a_stop() { Start().Move(60000); Until(() => c.Pos > 9000); c.QuitReply = ""; c.Prefix.Enqueue("P=09000\n\r"); f!.Halt(); Finish(); Assert.False(c.Moving); }
    [Fact] public void Halt_always_sends_a_stop() { Start(); int n = c.Received.Count(r => r == "FQUITx"); f!.Halt(); Assert.True(c.Received.Count(r => r == "FQUITx") > n); }
    [Fact] public void Panel_stop_holds_off_programs_until_allowed() { Start(L()).MoveFromProgram(20000); Until(() => c.Pos > 9000); f!.StopAndHold(); Assert.False(c.Moving); int n = Mvs().Length; for (int i = 0; i < 5; i++) Fails(Err.InvalidOperation, () => f.MoveFromProgram(20000)); Assert.Equal(n, Mvs().Length); f.Jog(-10, f.Position); Finish(); Until(() => !f.Held); f.MoveFromProgram(9000); Finish(); Assert.Equal(9000, c.Pos); }
    [Fact] public void A_programs_own_halt_does_not_hold() { Start(L()).MoveFromProgram(20000); Until(() => c.Pos > 9000); f!.Halt(); f.MoveFromProgram(8400); Finish(); Assert.Equal(8400, c.Pos); }
    [Fact] public void Disconnecting_mid_move_stops_the_motor_and_saves() { Start().Move(60000); Until(() => c.Pos > 9000); f!.Disconnect(); Assert.False(c.Moving); lock (saved) Assert.Equal(c.Pos, saved[^1].LastPosition); }
}

public class Halt2 : Base
{
    [Fact] public void Closing_after_the_cable_dropped_mid_move_still_tries_to_stop_it() { c.Speed = 1500; Start(null, Fast with { ReconnectMs = 60000 }).Move(60000); Until(() => c.Pos > 9000); c.Unplugged = true; Until(() => !Mv()); c.Unplugged = false; Assert.True(c.Moving); f!.Dispose(); Assert.False(c.Moving); }
}

public class CableAndWrongDevice : Base
{
    [Fact] public void Pulled_cable_recovers_and_programs_are_told_it_is_recovering() { Start(); c.Unplugged = true; Until(() => !f!.Connected); Assert.True(f!.Recovering); Assert.Equal(8350, f.Position); Assert.False(f.IsMoving); Fails(Err.NotConnected, () => f!.Move(8400)); Until(() => { try { _ = f!.Position; return false; } catch (FocuserException) { return true; } }); c.Unplugged = false; Until(() => f!.Connected); Assert.False(f.Recovering); Assert.Null(f.Block); f.Move(8400); Finish(); Assert.Equal(8400, c.Pos); }
    [Fact] public void Recovering_does_not_last_for_ever() { Start(); c.Unplugged = true; Until(() => !f!.Connected); Until(() => !f!.Recovering, 4000); Assert.True(f!.Wanted); c.Unplugged = false; Until(() => f!.Connected); }
    [Fact] public void Pulled_cable_mid_move_is_reported_not_resumed_and_stopped_on_return() { c.Speed = 2000; Start().Move(60000); Until(() => c.Pos > 8900); c.Unplugged = true; Until(() => !Mv()); c.Unplugged = false; Until(() => f!.Connected); Assert.False(c.Moving); Assert.Contains("lost during a move", f!.Problem); Assert.Null(f.Block); int p = c.Pos; Thread.Sleep(300); Assert.Equal(p, c.Pos); }
    [Fact] public void Count_lost_while_the_cable_was_out_blocks() { Start(W()); c.Unplugged = true; Until(() => !f!.Connected); c.Pos = 8300; c.Unplugged = false; Until(() => f!.Connected); Assert.Contains("8350", f!.Block); }
    [Fact] public void Failed_connect_during_an_outage_does_not_cancel_the_reconnect() { Start(); c.Unplugged = true; Until(() => !f!.Connected); Fails(Err.NotConnected, () => f!.Connect()); c.Unplugged = false; Until(() => f!.Connected); }
    [Fact] public void Wrong_device_is_refused_and_port_released() { c.Who = "MOUNT"; c.Mute = true; New(); var e = Fails(Err.NotConnected, () => f!.Connect()); Assert.Contains("COM6", e.Message); Assert.Equal(c.Opens, c.Closes); Assert.Empty(Mvs()); Thread.Sleep(500); Assert.Equal(1, c.Opens); }
    [Fact] public void Every_failed_connect_releases_the_port() { New(); for (int i = 1; i < 60; i++) { c.UnplugAfterWrites = i; try { f!.Connect(); f.Disconnect(); } catch (FocuserException) { } c.UnplugAfterWrites = 0; c.Unplugged = false; Assert.Equal(c.Opens, c.Closes); } }
}

public class CableAndWrongDevice1 : Base
{
    [Fact] public void Reconnecting_after_disconnect_works() { Start().Disconnect(); Assert.False(f!.Connected); Fails(Err.NotConnected, () => f.Move(1)); f.Connect(); Assert.Equal(8350, f.Position); }
    [Fact] public void A_move_waiting_its_turn_dies_with_the_connection() { Start(); c.LoseReplies = 2; using var go = new ManualResetEventSlim(); var t = Task.Factory.StartNew(() => { go.Set(); try { f!.Move(20000); } catch (FocuserException) { } }, TaskCreationOptions.LongRunning); go.Wait(); Thread.Sleep(50); f!.Disconnect(); f.Connect(); t.Wait(); Thread.Sleep(300); Assert.False(c.Moving); Assert.Equal(8350, c.Pos); }
    [Fact] public void Controller_stuck_in_its_own_mode_is_woken() { c.Auto = true; c.DeafInAuto = true; Start(); Assert.False(c.Auto); Assert.Equal(8350, f!.Position); }
    [Fact] public void Its_own_compensation_is_always_switched_off() { c.Auto = true; Start(); Assert.False(c.Auto); }
    [Fact] public void Missing_settings_reply_still_connects() { c.NoSettings = true; Start(); Assert.True(f!.Connected); Assert.Contains("stored settings", f.Problem); Until(() => Assert.Throws<FocuserException>(() => f.Move(9000)).Message.Contains("which way")); Assert.Empty(Mvs()); c.NoSettings = false; Until(() => f.Controller != null, 15000); f.Move(9000); Finish(); Assert.Equal(9000, c.Pos); }
    [Fact] public void Erased_memory_is_caught_even_when_the_first_settings_reply_is_missing() { c.Rev = 0; c.NoSettings = true; var k = L(); k.KnownReversed = true; Start(k); Fails(Err.InvalidOperation, () => f!.Move(8500)); c.NoSettings = false; Until(() => f!.Block != null, 15000); Fails(Err.InvalidOperation, () => f!.Move(8500)); Assert.Empty(Mvs()); }
}

public class TheLockOnMoves : Base
{
    [Fact] public void A_count_outside_the_limits_cannot_just_be_confirmed() { c.Pos = 0; var k = L(); k.LastPosition = 8350; Start(k); Assert.Contains("outside your limits", Fails(Err.InvalidOperation, Ok).Message); Assert.NotNull(f!.Block); f.Jog(100, 0, true); Finish(); Assert.Equal(100, c.Pos); f.Update(new(InnerLimit: 50, OuterLimit: 4000)); Ok(); f.Move(300); Finish(); Assert.Equal(300, c.Pos); }
    [Theory] [InlineData(6000)] [InlineData(9000)] public void Count_lost_just_as_it_is_stopped_blocks(int to) { Start(L(), Fast with { PollMs = 5000 }).Move(to); Until(() => Math.Abs(c.Pos - 8350) > 100); c.Pos = 0; f!.Halt(); Finish(); Assert.NotNull(f.Block); }
    [Theory] [InlineData(6500)] [InlineData(5500)] [InlineData(9000)] public void Hand_controller_move_of_any_size_is_accepted(int to) { Start(L()); f!.Move(6000); Finish(); c.Pos = to; Until(() => f!.Position == to); Assert.Null(f!.Block); Assert.Null(f.Problem); f.Move(7000); Finish(); Assert.Equal(7000, c.Pos); Assert.Null(f.Problem); }
    [Fact] public void Hand_controller_move_past_a_limit_can_be_brought_back() { Start(L()); c.Pos = 12600; Until(() => f!.Position == 12600); Assert.Null(f!.Block); f.Move(9000); Finish(); Assert.Equal(9000, c.Pos); }
    [Theory] [InlineData(0)] [InlineData(40)] public void Count_that_falls_to_nothing_blocks(int to) { Start(L()); c.Pos = to; Until(() => f!.Block != null); Fails(Err.InvalidOperation, () => f!.Move(9000)); Assert.Contains("reset", f!.Block); }
    [Theory] [InlineData(0)] [InlineData(12000)] [InlineData(8299)]
    public void Different_position_at_connect_blocks_until_confirmed(int now) { c.Pos = now; Start(W(8350)); Assert.NotNull(f!.Block); Fails(Err.InvalidOperation, () => f.Move(now + 100)); Ok(); Assert.Null(f.Block); f.Move(now + 100); Finish(); Assert.Equal(now + 100, c.Pos); Restart(); Assert.Null(f.Block); }
    [Fact] public void Same_position_at_connect_does_not_block() { Start(new Config { LastPosition = 8340 }); Assert.Null(f!.Block); }
    [Fact] public void Position_dropping_to_zero_while_connected_blocks() { Start(W()); c.Pos = 0; Until(() => f!.Block != null); Fails(Err.InvalidOperation, () => f!.Move(9000)); Assert.Empty(Mvs()); Restart(); Assert.NotNull(f!.Block); }
    [Fact] public void Dropping_to_zero_is_seen_by_the_move_itself() { Start(W(), Fast with { IdlePollMs = 60000 }); c.Pos = 0; Fails(Err.InvalidOperation, () => f!.Move(9000)); Assert.Empty(Mvs()); }
}

public class TheLockOnMoves1 : Base
{
    [Theory] [InlineData("rev")] [InlineData("half")] [InlineData("max")]
    public void Changed_controller_memory_blocks_and_says_what(string what) { Start(W()).Move(8400); Finish(); f!.Disconnect(); if (what == "rev") c.Rev = 0; else if (what == "half") c.Half = 0; else c.Max = 55000; f.Connect(); Assert.Contains(what == "rev" ? "reverse rotation was on and is now off" : what == "half" ? "half steps was on" : "55000", f.Block); Fails(Err.InvalidOperation, () => f.Move(8500)); Restart(); Assert.NotNull(f!.Block); Ok(); f.Move(8500); Finish(); Restart(); Assert.Null(f!.Block); }
    [Fact] public void A_reset_before_the_first_move_is_caught_too() { Start(W()).Disconnect(); c.Rev = 0; Restart(); Assert.NotNull(f!.Block); }
    [Fact] public void Saving_other_settings_does_not_launder_a_block() { Start(L()); c.Pos = 0; Until(() => f!.Block != null); f!.ApplyController(new(Speed: 3)); f.Update(new(InnerLimit: 4300)); Restart(); Assert.NotNull(f!.Block); lock (saved) Assert.Equal(8350, saved[^1].LastPosition); }
    [Fact] public void Only_the_warning_that_was_read_can_be_confirmed() { Start(W()); c.Pos = 0; Until(() => f!.Block != null); Fails(Err.InvalidOperation, () => f!.Confirm("something older")); Assert.NotNull(f!.Block); }
}

public class ChangingWhatTheControllerStores : Base
{
    [Theory] [InlineData(true)] [InlineData(false)]
    public void Direction_and_step_mode_block_moves_even_after_a_restart(bool turn) { Start(L()); f!.ApplyController(turn ? new(Reversed: false) : new(HalfSteps: false)); Assert.Equal(turn ? (0, 1) : (1, 0), (c.Rev, c.Half)); Assert.NotNull(f.Block); Restart(); Assert.NotNull(f!.Block); Fails(Err.InvalidOperation, () => f!.Move(8400)); }
    [Fact] public void A_direction_change_that_half_fails_still_blocks() { Start(L()); c.FailAfter = "SMROTH"; Fails(Err.Driver, () => f!.ApplyController(new(Reversed: false))); c.FailAfter = null; c.Mute = false; Assert.NotNull(f!.Block); Assert.Equal(0, c.Rev); Until(() => { try { f.Move(8400); Assert.Fail("moved"); } catch (FocuserException e) { return e.Code == Err.InvalidOperation; } return false; }, 20000); Assert.Empty(Mvs()); }
    [Fact] public void Nothing_is_sent_if_the_block_cannot_be_saved() { Start(L()); failSave = () => true; Fails(Err.Driver, () => f!.ApplyController(new(Reversed: false))); Assert.Equal(1, c.Rev); }
    [Fact] public void Only_changed_settings_are_sent() { Start(); int n = c.Received.Count; f!.ApplyController(new(Speed: 4)); Assert.Equal(["SMO004"], c.Received.Skip(n).Where(r => r is not ("SGETAL" or "FPOSRO" or "FTMPRO"))); Assert.Null(f.Block); }
    [Fact] public void Setting_that_did_not_stick_is_reported() { Start(); c.RefuseSets = true; Assert.Contains("did not keep", Fails(Err.Driver, () => f!.ApplyController(new(Speed: 4))).Message); Assert.Equal(2, f!.Controller!.Speed); }
    [Theory] [InlineData(0)] [InlineData(65536)] [InlineData(100)] public void Bad_max_position_is_refused(int m) { Start(); Fails(Err.InvalidValue, () => f!.ApplyController(new(MaxPosition: m))); Assert.Equal(65535, c.Max); }
    [Theory] [InlineData(1)] [InlineData(5)] public void Bad_speed_is_refused(int s) { Start(); Fails(Err.InvalidValue, () => f!.ApplyController(new(Speed: s))); Assert.Equal(2, c.Spd); }
}

public class ChangingWhatTheControllerStores1 : Base
{
    [Fact] public void No_settings_during_a_move() { Start().Move(20000); Fails(Err.InvalidOperation, () => f!.Update(new(InnerLimit: 5))); Fails(Err.InvalidOperation, () => f!.ApplyController(new(Speed: 3))); Finish(); }
}

public class LimitsAndStepSizeOnDisk : Base
{
    [Fact] public void Unedited_fields_are_left_alone() { Start(L()); f!.Update(new(OuterLimit: 9000)); f.Update(new(StepMicrons: 2.5)); Assert.Equal((4200, 9000, 2.5), (f.Cfg.InnerLimit, f.Cfg.OuterLimit, f.Cfg.StepMicrons)); }
    [Fact] public void Bad_config_is_refused() { Start(L()); foreach (var w in new ConfigPatch[] { new(InnerLimit: 20000), new(InnerLimit: -1), new(OuterLimit: 65536), new(OuterLimit: 100), new(StepMicrons: 24), new(StepMicrons: double.NaN), new(StepMicrons: -1) }) Fails(Err.InvalidValue, () => f!.Update(w)); Assert.Equal((4200, 20000), (f!.Cfg.InnerLimit, f.Cfg.OuterLimit)); }
    [Fact] public void Port_cannot_change_while_connected() { Start(); Fails(Err.InvalidOperation, () => f!.Update(new(Port: "COM5"))); }
    [Fact] public void Unsaved_settings_are_reported() { failSave = () => true; Start(); Fails(Err.Driver, () => f!.Update(new(InnerLimit: 10))); f!.Move(8400); Finish(); Assert.Equal(8400, c.Pos); Assert.Contains("disk full", f.Problem); }
    [Fact] public void Position_is_saved_after_each_move() { Start().Move(9000); Finish(); f!.Move(9100); Finish(); lock (saved) Assert.Equal(9100, saved[^1].LastPosition); }
    [Fact] public void Step_size() { Start(); Fails(Err.Driver, () => { _ = f!.StepSize; }); f!.Update(new(StepMicrons: 2.4)); Assert.Equal(2.4, f.StepSize, 6); f.ApplyController(new(HalfSteps: false)); Assert.Equal(4.8, f.StepSize, 6); }
    [Fact] public void Damaged_settings_fall_back_to_the_last_good_copy_or_block()
    {
        var d = Directory.CreateTempSubdirectory().FullName; var s = new Store(d); Assert.Equal((0, 65535), (s.Config.InnerLimit, s.Config.OuterLimit)); Assert.Null(s.Config.Block);
        s.Save(new Config { InnerLimit = 10, OuterLimit = 900 }); s.Save(new Config { InnerLimit = 11, OuterLimit = 900 });
        File.WriteAllText(Path.Combine(d, "settings.json"), ""); s = new Store(d); Assert.Equal(10, s.Config.InnerLimit); Assert.NotNull(s.Warning);
        s.Save(s.Config); Assert.Equal(10, new Store(d).Config.InnerLimit); File.WriteAllText(Path.Combine(d, "settings.json"), "{\"Port\":\"COM6\"}"); Assert.Equal(10, new Store(d).Config.InnerLimit);
        foreach (var n in new[] { "settings.json", "settings.json.bak" }) File.WriteAllText(Path.Combine(d, n), "{\"InnerLimit\":-5}");
        s = new Store(d); Assert.Contains("damaged", s.Config.Block); Assert.Contains("damaged", new Store(d).Config.Block);
    }
}

public class Temperature : Base
{
    [Theory] [InlineData(-32.44)] [InlineData(-20.5)] [InlineData(0)] [InlineData(19.86)]
    public void Real_temperatures_come_through(double t) { c.Temp = t; Start(); Assert.Equal(t, f!.Temperature); }
    [Theory] [InlineData("T=85.00")] [InlineData("T=-127.00")] [InlineData("T=abc")] public void Impossible_temperature_is_an_error(string t) { c.TempText = t; Start(); Fails(Err.Driver, () => { _ = f!.Temperature; }); Assert.Equal(8350, f!.Position); }
    [Fact] public void Missing_probe_does_not_get_in_the_way_of_moves() { c.TempText = "ER=2"; Start(null, Fast with { ResyncMs = 100 }); for (int i = 1; i < 8; i++) { f!.Move(8350 + i * 20); Finish(); Assert.Equal(8350 + i * 20, c.Pos); Thread.Sleep(150); } }
    [Fact] public void Temperature_comes_back_after_a_bad_reading() { Start(null, Fast with { NoProbeMs = 300 }); c.TempText = "T=x"; Thread.Sleep(1500); c.TempText = null; c.Temp = -7; Until(() => { try { return f!.Temperature == -7; } catch (FocuserException) { return false; } }); }
    [Fact] public void Hammered_from_many_threads()
    {
        Start(); var stop = false; Exception? bad = null;
        var ts = Enumerable.Range(0, 6).Select(i => Task.Run(() => { while (!Volatile.Read(ref stop)) try { _ = f!.Position; _ = f.IsMoving; f.Status(); } catch (Exception e) { bad = e; } })).ToArray();
        var r = new Random(1); int at = 8350;
        for (int k = 0; k < 25; k++) { at = r.Next(8000, 9000); f!.Move(at); Finish(); Assert.Equal(at, c.Pos); }
        stop = true; Task.WaitAll(ts); Assert.Null(bad);
    }
    [Fact] public void Connect_and_disconnect_from_many_threads_ends_clean()
    {
        New(); var ts = Enumerable.Range(0, 6).Select(i => Task.Run(() => { for (int k = 0; k < 8; k++) try { switch ((i + k) % 3) { case 0: f!.Connect(); break; case 1: f!.Disconnect(); break; default: f!.Move(8000 + 100 * k); break; } } catch (FocuserException) { } })).ToArray();
        Assert.True(Task.WaitAll(ts, 90000)); f!.Disconnect(); Assert.False(c.Moving); Assert.Equal(c.Opens, c.Closes); f.Connect(); Assert.True(f.Connected);
    }
}

/// The communication layer on its own, against a link that says exactly what the test wants.
public class RealControllerHabits : Base
{
    // The count stands still until a move ends, and after a forced stop it may show the target instead of the truth.
    [Fact] public void Stop_never_loses_the_count_even_if_the_controller_reports_the_target() { c.JumpsAtEnd = true; c.QuitClaimsTarget = true; c.Speed = 170; Start(L()).Move(12000); Thread.Sleep(2500); f!.Halt(); Finish(); Assert.False(c.Moving); Assert.InRange(c.Pos, 8500, 9200); Assert.Equal(c.Pos, f.Position); Assert.Null(f.Block); f.Move(8350); Finish(); Assert.Equal(8350, c.Pos); Assert.DoesNotContain("FQUITx", c.Received.Skip(3)); }
    [Fact] public void Pulled_cable_costs_at_most_one_section() { c.JumpsAtEnd = true; c.Speed = 170; Start(L(), Fast with { ReconnectMs = 60000 }).Move(12000); Thread.Sleep(2000); int at = c.Pos; c.Unplugged = true; Thread.Sleep(2500); Assert.False(c.Moving); Assert.InRange(c.Pos, at, at + Focuser.MaxSection); }
    [Theory] [InlineData(9000)] [InlineData(8000)] public void Wrong_way_costs_at_most_one_section(int to) { c.JumpsAtEnd = true; c.Backwards = true; Start(L()).Move(to); Finish(); Assert.NotNull(f!.Block); Assert.InRange(c.Pos, 8350 - Focuser.MaxSection, 8350 + Focuser.MaxSection); }
    // Seen with real controllers: replies now and then miss a character.
    [Fact] public void Dropped_characters_never_give_a_wrong_position_temperature_or_lock()
    {
        c.QuitReply = "*"; c.Temp = -21.37; Start(L()); c.DropRate = 0.02; int at = 8350; var r = new Random(3); bool stop = false; string? bad = null;
        var watch = Task.Run(() => { while (!Volatile.Read(ref stop)) { try { double t = f!.Temperature; if (Math.Abs(t + 21.37) > 1) bad = "temperature " + t; } catch (FocuserException) { } Thread.Sleep(5); } });
        for (int i = 0; i < 40; i++) { at = r.Next(7000, 9500); f!.Move(at); Finish(); Assert.Equal(at, c.Pos); Assert.Equal(at, f.Position); Assert.Null(f.Block); Assert.Null(f.Problem); }
        for (int i = 0; i < 8; i++) { f!.Move(i % 2 == 0 ? 19000 : 5000); Thread.Sleep(300); f.Halt(); Finish(); Assert.False(c.Moving); Assert.Equal(c.Pos, f.Position); Assert.Null(f.Block); }
        stop = true; watch.Wait(); Assert.Null(bad); Assert.Equal(1, c.Opens);
    }
}
/// Its silences: about every 30 s it is deaf for one to three seconds, moving or not. Squeezed here to every 8 s, with the real timings.
public class Silences : Base
{
    [Theory] [InlineData(900)] [InlineData(1600)] [InlineData(3000)] public void Are_waited_out_without_losing_the_connection_or_the_count(int deaf)
    {
        c.JumpsAtEnd = true; c.QuitReply = "*"; c.DropRate = 0.01; c.Speed = 170; Start(L(), new Timing()); c.DeafEveryMs = 8000 + deaf; c.DeafForMs = deaf; var r = new Random(deaf);
        for (int i = 0; i < 8; i++) { int at = r.Next(8000, 8700); f!.Move(at); Finish(90000); Assert.True(f.Problem == null, f.Problem + Tail()); Assert.Null(f.Block); Assert.Equal(at, c.Pos); Assert.Equal(at, f.Position); }
        var sw = Stopwatch.StartNew(); while (sw.ElapsedMilliseconds < 12000) { Assert.True(f!.Connected); _ = f.Position; Thread.Sleep(20); }
        Assert.True(c.Pauses >= 3); Assert.Equal(1, c.Opens);
    }
}
/// Backlash: a gear model with real slack behind the counter shows where the drawtube truly ends up.
public class BacklashControl : Base
{
    Config B(int slack = 300, int way = 1, int lo = 3000, int hi = 15000) { var x = L(lo, hi); x.UseBacklash = true; x.Backlash = slack; x.FinalMove = way; return x; }
    void Go(int to) { f!.Move(to); Finish(); Assert.Equal(to, f.Position); Assert.Equal(to, c.Pos); }
    /// The path of the counter, turned into the path of a drawtube that follows only once the slack is used up.
    double Tube(int start, int slack) { double t = start, p = start; foreach (var m in Mvs()) { p += int.Parse(m[1..]) * (m[0] == 'O' ? 1 : -1); t = Math.Clamp(t, p, p + slack); } return t; }
    (int top, int bottom) Reach() { int p = 8350, a = p, z = p; foreach (var m in Mvs()) { p += int.Parse(m[1..]) * (m[0] == 'O' ? 1 : -1); a = Math.Max(a, p); z = Math.Min(z, p); } return (a, z); }

    [Fact] public void Off_goes_straight_there() { Start(L()); Go(9350); Assert.Equal((9350, 8350), Reach()); Go(8500); Assert.Equal(9350, Reach().top); }
    [Fact] public void Final_in_goes_past_an_outward_target_and_comes_back() { Start(B()); Go(9350); Assert.Equal((9650, 8350), Reach()); Assert.StartsWith("I", Mvs()[^1]); }
    [Fact] public void Final_out_goes_past_an_inward_target_and_comes_back() { Start(B(way: 2)); Go(7350); Assert.Equal((8350, 7050), Reach()); Assert.StartsWith("O", Mvs()[^1]); }
    [Fact] public void Long_move_the_right_way_goes_straight() { Start(B()); Go(7350); Assert.Equal((8350, 7350), Reach()); }
    [Fact] public void Small_steps_the_right_way_need_no_run_up_once_the_slack_is_out() { Start(B()); Go(9000); int n = Net(); int top = Reach().top; for (int i = 1; i <= 8; i++) Go(9000 - 40 * i); Assert.Equal(top, Reach().top); Assert.Equal(n - 320, Net()); }
    [Fact] public void First_small_step_after_connecting_gets_a_run_up() { Start(B()); Go(8340); Assert.Equal((8640, 8340), Reach()); }
    [Theory] [InlineData(1)] [InlineData(2)] public void Drawtube_returns_to_the_same_place_from_both_sides(int way)
    {
        Start(B(way: way)); var seen = new Dictionary<int, double>(); var r = new Random(way);
        for (int i = 0; i < 40; i++) { int to = 7000 + 250 * r.Next(9); if (to == f!.Position) continue; Go(to); double t = Tube(8350, 173); if (!seen.TryAdd(to, t)) Assert.Equal(seen[to], t); }
        Assert.All(seen, x => Assert.Equal(way == 1 ? 173 : 0, x.Value - x.Key));
    }
    [Fact] public void Run_up_never_passes_the_outer_limit_and_says_so() { Start(B(hi: 9000)); Go(8900); Assert.Equal(9000, Reach().top); Assert.Contains("only 100 steps from the outer limit", f!.Problem); Go(8000); Assert.Null(f.Problem); }
    [Fact] public void Run_up_never_passes_the_inner_limit() { Start(B(way: 2, lo: 8000)); Go(8100); Assert.Equal(8000, Reach().bottom); Assert.Contains("inner limit", f!.Problem); }
    [Fact] public void Target_on_the_limit_still_works() { Start(B(hi: 9000)); Go(9000); Assert.Equal(9000, Reach().top); }
    [Fact] public void Moves_from_programs_get_it_too() { Start(B()).MoveFromProgram(9350); Finish(); Assert.Equal(9350, c.Pos); Assert.Equal(9650, Reach().top); }
    [Fact] public void Ignoring_limits_moves_exactly_what_was_clicked() { Start(B()).Jog(50, 8350, true); Finish(); Assert.Equal((8400, 8350), Reach()); }
    [Fact] public void Stop_during_the_run_up_stops_there() { c.Speed = 900; Start(B()).Move(11000); Until(() => c.Pos > 8700); f!.Halt(); Finish(); int at = c.Pos; Thread.Sleep(300); Assert.Equal(at, c.Pos); Assert.Equal(at, f.Position); Assert.Null(f.Block); Assert.Null(f.Problem); }
    [Fact] public void Stop_on_the_way_back_is_no_wrong_position() { c.Speed = 900; Start(B()).Move(8400); Until(() => c.Pos > 8690); Until(() => c.Pos < 8690); f!.Halt(); Finish(); Assert.Null(f.Block); Assert.Equal(c.Pos, f.Position); }
    [Fact] public void Hand_controller_use_brings_the_run_up_back() { Start(B()); Go(8000); c.Bump(30); Until(() => f!.Position == 8030); Go(8020); Assert.Contains(Mvs().TakeLast(8), m => m[0] == 'O'); }
    [Theory] [InlineData(-1, null)] [InlineData(2001, null)] [InlineData(null, 0)] [InlineData(null, 3)] public void Bad_values_are_refused(int? slack, int? way) { Start(L()); Fails(Err.InvalidValue, () => f!.Update(new ConfigPatch(Backlash: slack, FinalMove: way))); Assert.Equal((400, 1), (f!.Cfg.Backlash, f.Cfg.FinalMove)); }
    [Fact] public void Is_saved_and_survives_a_restart() { Start(L()); f!.Update(new ConfigPatch(UseBacklash: true, Backlash: 250, FinalMove: 2)); Restart(); Assert.Equal((true, 250, 2), (f!.Cfg.UseBacklash, f.Cfg.Backlash, f.Cfg.FinalMove)); }
    [Fact] public void Switching_off_keeps_the_values_and_goes_straight() { Start(B(way: 2)); f!.Update(new ConfigPatch(UseBacklash: false)); Assert.Equal((false, 300, 2), (f.Cfg.UseBacklash, f.Cfg.Backlash, f.Cfg.FinalMove)); Go(7350); Assert.Equal((8350, 7350), Reach()); f.Update(new ConfigPatch(UseBacklash: true)); Go(7000); Assert.Equal(6700, Reach().bottom); }
    static Config? Read(string t) { var f = Path.GetTempFileName(); File.WriteAllText(f, t); try { return Store.Load(f); } finally { File.Delete(f); } }
    [Fact] public void Settings_saved_by_an_older_version_come_up_switched_off() { var x = Read("{\"InnerLimit\":3000,\"OuterLimit\":15000,\"StepMicrons\":2.4}")!; Assert.Equal((3000, 15000, 2.4), (x.InnerLimit, x.OuterLimit, x.StepMicrons)); Assert.Equal((false, 400, 1), (x.UseBacklash, x.Backlash, x.FinalMove)); }
    [Fact] public void Everything_written_is_read_back()
    {
        var c = new Config { Port = "COM12", InnerLimit = 100, OuterLimit = 9000, StepMicrons = 2.345, StepMeasuredInHalfSteps = false, UseBacklash = true, Backlash = 7, FinalMove = 2, LastPosition = 300, KnownReversed = false, KnownHalfSteps = true, KnownMax = 60000, Block = "a \"quoted\" \\ line\n\u00e9" };
        var r = Read(Store.Text(c))!; foreach (var p in typeof(Config).GetProperties()) Assert.Equal(p.GetValue(c), p.GetValue(r)); var e = Read(Store.Text(new Config()))!; foreach (var p in typeof(Config).GetProperties()) Assert.Equal(p.GetValue(new Config()), p.GetValue(e));
        using var other = System.Text.Json.JsonDocument.Parse(Store.Text(c)); Assert.Equal(c.Block, other.RootElement.GetProperty("Block").GetString()); Assert.Equal(2.345, other.RootElement.GetProperty("StepMicrons").GetDouble());
    }
    [Fact] public void Files_from_the_previous_program_are_read() { var t = System.Text.Json.JsonSerializer.Serialize(new Config { InnerLimit = 5, OuterLimit = 6000, Block = "It's 5 > 4 & \u00fc" }, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }); Assert.Contains("\\u0027", t); var r = Read(t)!; Assert.Equal((5, 6000, "It's 5 > 4 & \u00fc"), (r.InnerLimit, r.OuterLimit, r.Block)); }
    [Theory] [InlineData("")] [InlineData("{")] [InlineData("[]")] [InlineData("{}")] [InlineData("null")] [InlineData("{\"InnerLimit\":1,\"OuterLimit\":2")] [InlineData("{\"InnerLimit\":1,\"OuterLimit\":2}x")] [InlineData("{\"InnerLimit\":\"1\",\"OuterLimit\":2}")] [InlineData("{\"InnerLimit\":1.5,\"OuterLimit\":2}")] [InlineData("{\"InnerLimit\":9,\"OuterLimit\":2}")] [InlineData("{\"InnerLimit\":1 \"OuterLimit\":2}")] [InlineData("{\"InnerLimit\":1,\"OuterLimit\":2,\"UseBacklash\":1}")] [InlineData("{\"InnerLimit\":1,\"OuterLimit\":2,\"Port\":null}")] [InlineData("{\"InnerLimit\":1,\"OuterLimit\":99999999999}")] [InlineData("{\"InnerLimit\":1,\"OuterLimit\":2,\"StepMicrons\":1e999}")] [InlineData("\0\0\0")]
    public void Damaged_files_are_never_half_read(string t) => Assert.Null(Read(t));
}
/// The door imaging software uses, without Windows in between.
/// The real controller answers nothing at all for a few seconds, about twice a minute. No imaging run may end because of that.
public class QuietController : Base
{
    static readonly Timing T = Fast with { AnswerMs = 300, StaleMs = 1000, DropMs = 60000 };
    void QuietFor(int ms) { c.Mute = true; new Thread(() => { Thread.Sleep(ms); c.Mute = false; }) { IsBackground = true }.Start(); Thread.Sleep(200); }
    [Theory] [InlineData(1000)] [InlineData(3500)] [InlineData(6000)] public void A_program_move_waits_for_the_answer(int ms)
    {
        Start(L(), T); QuietFor(ms); var t = Stopwatch.StartNew(); f!.MoveFromProgram(9000); Assert.InRange(t.ElapsedMilliseconds, 250, 900);
        while (c.Mute) { Assert.True(f.IsMoving); _ = f.Position; Thread.Sleep(20); }
        Finish(); Assert.Equal(9000, f.Position); Assert.Equal(9000, c.Pos); Assert.Equal(650, Net()); Assert.Null(f.Problem);
    }
    [Fact] public void It_never_looks_finished_before_it_has_moved() { Start(L(), T); for (int i = 0; i < 12; i++) { int to = i % 2 == 0 ? 8450 : 8350; if (i % 3 == 0) QuietFor(700); f!.MoveFromProgram(to); while (f.IsMoving) { } Assert.Equal(to, f.Position); } }
    [Fact] public void Stop_cancels_a_waiting_move() { Start(L(), T); QuietFor(2500); f!.MoveFromProgram(9000); try { f.Halt(); } catch (FocuserException) { } Finish(); Thread.Sleep(500); Assert.Equal(8350, c.Pos); Assert.Empty(Mvs()); f.MoveFromProgram(8400); Finish(); Assert.Equal(8400, c.Pos); }
    [Fact] public void Disconnecting_cancels_a_waiting_move() { Start(L(), T); QuietFor(2000); f!.MoveFromProgram(9000); f.Disconnect(); Thread.Sleep(2500); Assert.Equal(8350, c.Pos); Assert.Empty(Mvs()); f.Connect(); f.MoveFromProgram(8400); Finish(); Assert.Equal(8400, c.Pos); }
    [Fact] public void A_second_move_while_one_waits_is_refused() { Start(L(), T); QuietFor(1500); f!.MoveFromProgram(9000); Assert.Contains("already moving", Fails(Err.InvalidOperation, () => f.MoveFromProgram(8000)).Message); Finish(); Assert.Equal(9000, c.Pos); }
    [Fact] public void Errors_that_are_known_at_once_are_still_reported_at_once() { Start(L(), T); Fails(Err.InvalidValue, () => f!.MoveFromProgram(100)); Assert.False(f!.IsMoving); f.MoveFromProgram(8400); Finish(); Assert.Equal(8400, c.Pos); }
    [Fact] public void Silence_that_never_ends_is_reported_and_nothing_moves() { Start(L(), T); c.Mute = true; Thread.Sleep(200); f!.MoveFromProgram(9000); Assert.True(f.IsMoving); Finish(40000); Assert.Contains("was not made", f.Problem); c.Mute = false; Thread.Sleep(500); Assert.Empty(Mvs()); Until(() => { try { f.MoveFromProgram(8400); return true; } catch (FocuserException) { return false; } }); Finish(); Assert.Equal(8400, c.Pos); }
}
/// The driver file and the program, talking over a real pipe. "Starting the program" opens the pipe.
public class AscomDriver : Base
{
    [Fact] public void The_program_registers_the_number_the_driver_file_has()
    {
        string root = AppContext.BaseDirectory; while (!File.Exists(Path.Combine(root, "src", "Ascom.cs"))) root = Path.GetDirectoryName(root)!;
        Assert.Contains($"Clsid = \"{AscomFocuser.Clsid}\"", File.ReadAllText(Path.Combine(root, "src", "Ascom.cs"))); Assert.Contains($"ProgId = \"{AscomFocuser.ProgId}\"", File.ReadAllText(Path.Combine(root, "src", "Ascom.cs")));
    }
    int shown, hidden, asked, starts; volatile int ended; long now; Life life = null!; Users core = null!; bool byAscom = true; volatile bool serving; volatile object run = new(); int? exit; volatile NamedPipeServerStream? waiting; readonly List<Stream> open = []; Action onStart = () => { };
    readonly string pipe = "ufc" + Guid.NewGuid().ToString("N")[..12]; readonly List<AscomFocuser> all = [];
    Life New(bool byAscom) => new(byAscom, () => shown++, () => hidden++, () => asked++, () => ended++, () => now);
    void Serve()
    {
        life = New(byAscom); core = new Users(f!); var desk = new Desk(core, life); serving = true; exit = null; var mine = run = new object();
        new Thread(() =>
        {
            while (serving && run == mine)
            {
                var p = new NamedPipeServerStream(pipe, PipeDirection.InOut, -1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous); waiting = p; if (run != mine) { p.Dispose(); return; }
                try { p.WaitForConnection(); } catch { return; }
                lock (open) open.Add(p); new Thread(() => { using (p) try { desk.Talk(p); } catch { } }) { IsBackground = true }.Start();
            }
        }) { IsBackground = true }.Start();
    }
    /// The program goes away, all at once.
    void Dies(int? code) { run = new(); exit = code; serving = false; try { waiting?.Dispose(); } catch { } lock (open) { foreach (var s in open) try { s.Dispose(); } catch { } open.Clear(); } var old = core; Until(() => old.Programs == 0); old.WindowDisconnect(); }   // a real one takes everything with it
    AscomFocuser Another(int patience = 6000)
    {
        var d = new AscomFocuser(new Caller(() => { if (!serving) return null; var p = new NamedPipeClientStream(".", pipe, PipeDirection.InOut, PipeOptions.Asynchronous); try { p.Connect(300); return p; } catch { p.Dispose(); throw; } },
            () => { starts++; onStart(); }, () => false, _ => () => exit, patience), a => a());
        all.Add(d); return d;
    }
    AscomFocuser Driver(bool running = false) { Start(L()); f!.Disconnect(); byAscom = !running; onStart = Serve; if (running) Serve(); return Another(); }
    static System.Runtime.InteropServices.COMException Err_(Action a) => Assert.Throws<System.Runtime.InteropServices.COMException>(a);
    static int Code(Action a) => Err_(a).HResult & 0xFFFF;

    [Fact] public void Works_like_any_focuser_driver()
    {
        var d = Driver(); Assert.False(d.Connected); Assert.Equal(3, d.InterfaceVersion); Assert.Equal("USB Focus Control", d.Name); Assert.Empty(d.SupportedActions);
        Assert.Equal(0x407, Code(() => _ = d.Position)); Assert.Equal(0x407, Code(() => d.Move(9000))); Assert.Equal(0x407, Code(d.Halt)); Assert.Equal(0, starts);
        d.Connected = true; Assert.Equal(1, starts); Assert.True(d.Connected); Assert.True(d.Link); Assert.Equal(1, shown); d.Connected = true; Assert.Equal((1, 1), (shown, starts)); Assert.Equal(8350, d.Position); Assert.True(d.Absolute); Assert.Equal(f!.MaxStep, d.MaxStep); Assert.Equal(d.MaxStep, d.MaxIncrement); Assert.Equal(19.5, d.Temperature);
        d.Move(9000); Finish(); Assert.False(d.IsMoving); Assert.Equal(9000, d.Position); d.Halt();
        Assert.Equal(0x401, Code(() => d.Move(10))); Assert.False(d.TempComp); Assert.False(d.TempCompAvailable); Assert.Equal(0x400, Code(() => d.TempComp = true)); Assert.Equal(0x40C, Code(() => d.Action("x", ""))); Assert.Equal(0x400, Code(() => d.CommandBlind("x")));
        d.Connected = false; Assert.False(d.Connected); Until(() => hidden == 1); Assert.False(f.Connected); Assert.Equal(0x407, Code(() => _ = d.Position)); Until(() => { life.Tick(); return ended == 1; });
    }
    [Fact] public void Both_files_carry_the_same_name_and_version() { Assert.Equal(Users.Version, AscomFocuser.Version); var d = Driver(); Assert.Equal(Users.Info, d.DriverInfo); Assert.Equal(Users.NoTempComp, Err_(() => d.TempComp = true).Message); }
    [Fact] public void One_that_leaves_never_takes_the_next_one_with_it()
    {
        Start(L()); f!.Disconnect(); core = new Users(f); core.Enter(1); Task? next = null;
        core.Leave(1, true, () => { Assert.False(f.Connected); next = Task.Run(() => core.Enter(2)); Assert.False(next.Wait(400)); });   // the next one waits until the first has gone completely
        next!.Wait(); Assert.True(core.IsConnected(2)); Assert.True(f.Connected); core.Leave(2, true); Assert.False(f.Connected);
    }
    [Fact] public void Quick_changes_of_program_all_connect() { Driver(); for (int i = 0; i < 25; i++) { var d = Another(); d.Connected = true; Assert.True(d.Connected); Assert.Equal(8350, d.Position); d.Dispose(); } }
    [Fact] public void The_registered_address_keeps_its_spaces() => Assert.Equal("file:///C:/Program Files/USB Focus Control/USB Focus Control ASCOM.dll", Wire.Address(@"C:\Program Files\USB Focus Control\USB Focus Control ASCOM.dll"));
    [Fact] public void Messages_arrive_whole() { foreach (var s in new[] { "", "a\\nb", "two\r\nlines \\ and\\\\", "\\", "µ 5" }) { Assert.Equal(s, Wire.Unesc(Wire.Esc(s))); Assert.DoesNotContain('\n', Wire.Esc(s)); } var d = Driver(); d.Connected = true; Assert.Equal(Fails(Err.InvalidValue, () => f!.MoveFromProgram(10)).Message, Err_(() => d.Move(10)).Message); }
    [Fact] public void Two_programs_share_it_and_the_last_one_out_closes_the_window() { var a = Driver(); var b = Another(); a.Connected = true; b.Connected = true; Assert.Equal((1, 2), (starts, core.Programs)); a.Connected = false; Until(() => core.Programs == 1); Assert.Equal(0, hidden); Assert.True(f!.Connected); Assert.Equal(8350, b.Position); b.Dispose(); Until(() => hidden == 1); Assert.False(f.Connected); }
    [Fact] public void The_settings_button_only_asks_for_the_port() { var d = Driver(); d.SetupDialog(); Assert.Equal((1, 0, 1), (asked, shown, starts)); Assert.False(f!.Connected); Assert.False(d.Connected); Until(() => { life.Tick(); return ended == 1; }); }
    [Fact] public void The_settings_button_keeps_a_connection() { var d = Driver(); d.Connected = true; d.SetupDialog(); Assert.True(d.Connected); Assert.Equal((1, 1), (asked, starts)); }
    [Fact] public void Disconnecting_there_also_ends_what_the_window_connected() { var d = Driver(); d.Connected = true; core.WindowConnect(); d.Connected = false; Until(() => !f!.Connected); }
    [Fact] public void Opened_by_the_user_it_is_not_started_again_and_stays() { var d = Driver(true); core.WindowConnect(); d.Connected = true; Assert.Equal(0, starts); d.Connected = false; Until(() => core.Programs == 0); life.Tick(); Assert.Equal((0, 0), (hidden, ended)); Assert.True(f!.Connected); }
    [Fact] public void A_failed_connect_opens_nothing_and_says_why() { var d = Driver(); c.Unplugged = true; Assert.NotEmpty(Err_(() => d.Connected = true).Message); Assert.Equal(0, shown); Assert.False(d.Connected); Until(() => { life.Tick(); return ended == 1; }); }
    [Fact] public void A_program_that_will_not_start_gives_an_error_and_no_endless_wait() { var d = Driver(); onStart = () => { }; d = Another(800); var t = Stopwatch.StartNew(); Assert.Contains("did not start", Err_(() => d.Connected = true).Message); Assert.InRange(t.ElapsedMilliseconds, 700, 3000); Assert.False(d.Connected); }
    [Fact] public void A_start_that_comes_to_nothing_is_tried_again() { var d = Driver(); onStart = () => { if (starts == 2) Serve(); }; d.Connected = true; Assert.Equal(2, starts); Assert.Equal(8350, d.Position); }
    [Fact] public void One_that_is_just_ending_is_replaced() { var d = Driver(true); byAscom = true; Dies(0); Serve(); now = 61_000; life.Tick(); Assert.Equal(1, ended); onStart = () => { Dies(0); now = 0; Serve(); }; d.Connected = true; Assert.Equal(1, starts); Assert.Equal(8350, d.Position); }
    [Fact] public void After_a_crash_the_software_can_connect_again() { var d = Driver(); d.Connected = true; Dies(-1); Assert.False(d.Connected); Assert.Equal(0x407, Code(() => _ = d.Position)); Assert.Equal(1, starts); d.Connected = true; Assert.Equal(2, starts); Assert.Equal(8350, d.Position); }
    [Fact] public void Closed_by_the_user_it_does_not_come_back_by_itself() { var d = Driver(); d.Connected = true; Dies(Wire.ClosedByUser); Assert.False(d.Connected); Assert.Contains("was closed", Err_(() => d.Connected = true).Message); Assert.Equal(1, starts); Serve(); d.Connected = true; Assert.True(d.Connected); Assert.Equal(1, starts); }
    [Fact] public void Software_that_crashes_frees_the_focuser() { var d = Driver(); d.Connected = true; lock (open) foreach (var s in open) s.Dispose(); Until(() => core.Programs == 0 && !f!.Connected); }
    [Fact] public void Stop_never_waits_behind_a_slow_answer()
    {
        var d = Driver(); d.Connected = true; d.Move(20000); using var hold = new ManualResetEventSlim(); var l = new Life(true, () => { }, () => { }, () => hold.Wait(), () => { });
        var desk = new Desk(core, l); Assert.True(desk.Arrive("x")); var slow = Task.Run(() => desk.Answer("x", "Setup")); var t = Stopwatch.StartNew(); d.Halt(); Assert.InRange(t.ElapsedMilliseconds, 0, 3000); Assert.False(slow.IsCompleted); hold.Set(); Assert.Equal("=", slow.Result);
    }
    [Fact] public void Many_calls_at_once_each_get_their_own_answer() { var d = Driver(); d.Connected = true; Parallel.For(0, 200, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i => { if (i % 2 == 0) Assert.Equal(8350, d.Position); else Assert.Equal(f!.MaxStep, d.MaxStep); }); Assert.Equal(1, core.Programs); }
    [Fact] public void Strangers_and_nonsense_are_turned_away() { Driver(true); foreach (var junk in new[] { "GET / HTTP/1.1\n", "\n", Wire.Hello + "\n" }) { using var p = new NamedPipeClientStream(".", pipe, PipeDirection.InOut); p.Connect(2000); p.Write(System.Text.Encoding.ASCII.GetBytes(junk)); Assert.Equal(-1, p.ReadByte()); } var k = new Desk(core, life); Assert.True(k.Arrive("a")); Assert.StartsWith("!1035 ", k.Answer("a", "Format C:")); Assert.StartsWith("!1031 ", k.Answer("a", "Move 9000")); k.Depart("a"); }
    [Fact] public void Started_by_software_it_ends_only_when_let_go() { var l = New(true); l.Tick(); Assert.Equal(0, ended); Assert.True(l.Born()); l.Tick(); Assert.Equal(0, ended); l.Died(); l.Tick(); l.Tick(); Assert.Equal((0, 1), (shown, ended)); Assert.False(l.Born()); }
    [Fact] public void Started_by_software_that_never_came_it_ends() { var l = New(true); now = 59_000; l.Tick(); Assert.Equal(0, ended); now = 61_000; l.Tick(); Assert.Equal(1, ended); }
    [Fact] public void Started_by_the_user_it_never_ends_by_itself() { var l = New(false); l.Born(); l.Died(); l.LastLeft(); now = 1_000_000; l.Tick(); Assert.Equal((0, 0), (hidden, ended)); }
    [Fact] public void Opened_by_the_user_later_it_becomes_theirs() { var l = New(true); l.Born(); l.UserOpened(); l.LastLeft(); l.Died(); l.Tick(); Assert.Equal((0, 0), (hidden, ended)); Assert.False(l.Ascoms); }
}
public class FirstUse : Base
{
    [Fact] public void Limits_are_optional()
    {
        Start(Upgrade.Defaults()); Assert.Null(f!.Block); f.Move(9000); Finish(); Assert.Equal(9000, c.Pos); f.MoveFromProgram(200); Finish(); Assert.Equal(200, c.Pos);
        f.Update(new ConfigPatch(InnerLimit: 100, OuterLimit: 10000)); Fails(Err.InvalidValue, () => f.Move(11000)); f.Update(new ConfigPatch(InnerLimit: 0, OuterLimit: 65535)); f.Move(11000); Finish(); Assert.Equal(11000, c.Pos);
    }
    [Fact] public void Without_limits_nothing_has_to_be_confirmed()
    {
        Start(new Config { LastPosition = 3000, KnownReversed = false }); Assert.Null(f!.Block); f.ApplyController(new ControllerPatch(HalfSteps: false)); Assert.Null(f.Block);
        c.Pos = 5; Until(() => f.Position == 5); Assert.Null(f.Block); Assert.Contains("reset", f.Problem); f.Move(500); Finish(); Assert.Equal(500, c.Pos);
    }
    [Fact] public void Taking_the_limits_away_takes_the_warning_away() { Start(new Config { InnerLimit = 100, LastPosition = 3000 }); Assert.NotNull(f!.Block); f.Update(new ConfigPatch(InnerLimit: 0)); Assert.Null(f.Block); f.Move(9000); Finish(); Assert.Equal(9000, c.Pos); }
    [Fact] public void One_limit_alone_works() { Start(new Config { OuterLimit = 9000 }); Fails(Err.InvalidValue, () => f!.Move(9001)); f!.Move(8900); Finish(); Assert.Equal(8900, c.Pos); }
}
public class UpgradingSettings
{
    readonly string d = Directory.CreateTempSubdirectory().FullName;
    string F => Path.Combine(d, "settings.json");
    Upgrade.Report With(string json) { File.WriteAllText(F, json); return Upgrade.Check(d); }
    const string Good = "{\"Port\":\"auto\",\"InnerLimit\":3000,\"OuterLimit\":15000,\"StepMicrons\":2.5,\"StepMeasuredInHalfSteps\":true,\"UseBacklash\":true,\"Backlash\":400,\"FinalMove\":1,\"LastPosition\":8000,\"KnownReversed\":true,\"KnownHalfSteps\":true,\"KnownMax\":60000,\"Block\":null}";
    static string[] Must(Upgrade.Report r) => r.Rows.Where(x => x.Must).Select(x => $"{x.Name}: {x.Now ?? "-"} > {x.Will}").ToArray();

    [Fact] public void Nothing_there_gives_defaults_ready_to_use() { Assert.Equal("none", Upgrade.Check(d).State); Assert.Null(Upgrade.Apply(d, true)); var c = new Store(d).Config; Assert.Equal((0, 65535, 0d, true, 400, 1), (c.InnerLimit, c.OuterLimit, c.StepMicrons, c.UseBacklash, c.Backlash, c.FinalMove)); Assert.Null(c.Block); }
    [Fact] public void Good_settings_are_kept_to_the_byte() { var r = With(Good); Assert.Equal("ok", r.State); Assert.Equal("2.5 microns", r.Rows[3].Now); Assert.Equal("not measured", r.Rows[3].Default); Assert.Null(Upgrade.Apply(d, true)); Assert.Equal(Good, File.ReadAllText(F)); }
    [Fact] public void Checking_changes_nothing() { With("{\"InnerLimit\":-5}"); Assert.Equal("{\"InnerLimit\":-5}", File.ReadAllText(F)); Assert.Single(Directory.GetFiles(d)); }
    [Fact] public void Settings_from_before_backlash_stay_ok_and_off() { var r = With("{\"InnerLimit\":3000,\"OuterLimit\":10000,\"StepMicrons\":2.4,\"LastPosition\":7000}"); Assert.Equal("ok", r.State); Assert.False(r.Keep.UseBacklash); Assert.Null(r.Rows[4].Now); Assert.Equal(7000, r.Keep.LastPosition); }
    [Theory]
    [InlineData("\"Backlash\":400", "\"Backlash\":5000", "Backlash: 5000 > 400 steps")] [InlineData("\"FinalMove\":1", "\"FinalMove\":\"inwards\"", "Final movement: inwards > In")]
    [InlineData("\"StepMicrons\":2.5", "\"StepMicrons\":-1", "Step size: -1 > not measured")] [InlineData("\"UseBacklash\":true", "\"UseBacklash\":\"\"", "Backlash compensation: empty > On")] [InlineData("\"Port\":\"auto\"", "\"Port\":7", "Port: 7 > Find it for me")]
    public void Only_the_setting_that_cannot_be_used_changes(string was, string now, string row)
    {
        var r = With(Good.Replace(was, now)); Assert.Equal("conflict", r.State); Assert.Equal([row], Must(r)); var copy = Upgrade.Apply(d, true); Assert.Contains(now, File.ReadAllText(copy!));
        var s = new Store(d); Assert.Null(s.Warning); Assert.Null(s.Config.Block); Assert.Equal((3000, 15000, 8000), (s.Config.InnerLimit, s.Config.OuterLimit, s.Config.LastPosition)); Assert.Equal("ok", Upgrade.Check(d).State);
    }
    [Theory] [InlineData("3000", "16000")] [InlineData("3000", "15000")] [InlineData("3000", "-3")] public void Limits_that_cannot_be_used_are_replaced_and_block(string a, string b)
    {
        var r = With(Good.Replace("\"InnerLimit\":" + a, "\"InnerLimit\":" + b)); Assert.Equal("conflict", r.State); Assert.NotEmpty(Must(r)); Upgrade.Apply(d, true); var c = new Store(d).Config;
        Assert.Equal((0, 65535), (c.InnerLimit, c.OuterLimit)); Assert.Contains("clear your limits", c.Block); Assert.Equal(400, c.Backlash);
    }
    [Fact] public void Settings_no_longer_used_are_named() { var r = With(Good.Replace("\"FinalMove\":1", "\"FinalMove\":1,\"Settle\":5")); Assert.Equal("conflict", r.State); Assert.Equal(["Settle"], r.Dropped); Assert.Empty(Must(r)); Upgrade.Apply(d, true); Assert.DoesNotContain("Settle", File.ReadAllText(F)); }
    [Theory] [InlineData("")] [InlineData("[1]")] [InlineData("{\"InnerLimit\":45")] public void Damaged_file_uses_the_previous_copy(string junk) { File.WriteAllText(F + ".bak", Good); var r = With(junk); Assert.Equal("conflict", r.State); Assert.Contains("previous copy", r.Note); Assert.Equal(15000, r.Keep.OuterLimit); Upgrade.Apply(d, true); Assert.Null(new Store(d).Warning); }
    [Fact] public void Damaged_with_no_copy_gives_limits_that_block() { var r = With("junk"); Assert.Contains("can't be read", r.Note); Upgrade.Apply(d, true); Assert.NotNull(new Store(d).Config.Block); }
    [Fact] public void Choosing_defaults_keeps_a_copy_of_the_old_ones() { With(Good); File.WriteAllText(F + ".bak", Good); var copy = Upgrade.Apply(d, false); Assert.Equal(Good, File.ReadAllText(copy!)); var c = new Store(d).Config; Assert.Equal(0, c.StepMicrons); Assert.Null(c.Block); Assert.Null(c.LastPosition); }
    [Fact] public void Kept_block_stays() { var r = With(Good.Replace("\"Block\":null", "\"Block\":\"Check it\"")); Assert.Equal("ok", r.State); Assert.Equal("Check it", r.Keep.Block); }
    [Fact] public void Report_for_the_installer() { var r = With(Good.Replace("400", "5000")); var t = Path.Combine(d, "r.ini"); Upgrade.Write(r, t); var x = File.ReadAllText(t); Assert.Contains("state=conflict\r\n", x); Assert.Contains("count=1\r\nname0=Backlash\r\nnow0=5000\r\nwill0=400 steps\r\n", x); Assert.Equal([0xFF, 0xFE], File.ReadAllBytes(t)[..2]); }
}
public class SwallowedMoves : Base
{
    [Fact] public void A_swallowed_section_is_sent_again_once_and_no_step_is_added() { c.JumpsAtEnd = true; c.Speed = 900; c.SwallowMoves = [3, 7, 8]; Start(L()).Move(9350); Finish(60000); Assert.Null(f!.Problem); Assert.Null(f.Block); Assert.Equal(9350, c.Pos); Assert.Equal(9350, f.Position); }
    [Fact] public void Three_in_a_row_ends_the_move_with_a_message() { c.JumpsAtEnd = true; c.SwallowMoves = [2, 3, 4]; Start(L()).Move(9350); Finish(60000); Assert.NotNull(f!.Problem); Assert.Equal(c.Pos, f.Position); Assert.InRange(c.Pos, 8350, 9349); }
    [Fact] public void Stop_during_a_swallowed_section_sends_nothing_more() { c.JumpsAtEnd = true; c.SwallowMoves = [2, 3, 4]; Start(L()).Move(9350); Until(() => c.MovesSeen >= 2); int n = c.MovesSeen; f!.Halt(); Finish(60000); Assert.Equal(n, c.MovesSeen); Assert.Equal(c.Pos, f.Position); }
}
public class ProtocolItself
{
    [Theory] [InlineData("P=08900\n")] [InlineData("P=08900\r")] public void One_end_of_line_sign_is_enough(string r) { var (p, _) = P(("FPOSRO", r)); Assert.Equal(8900, p.Position(1, 300)); }
    [Fact] public void Garbled_reply_is_asked_again_quickly_and_without_padding() { var (p, s) = P(("FPOSRO", "P=0900\n\r"), ("FPOSRO", "P=08900\n\r")); var sw = Stopwatch.StartNew(); Assert.Equal(8900, p.Position(2, 2000)); Assert.True(sw.ElapsedMilliseconds < 900); Assert.Equal(["FPOSRO", "FPOSRO"], s.Sent); }
    [Fact] public void Damaged_rejection_still_counts() { var (p, s) = P(("FPOSRO", "ER=1\n\r"), (" ", "R=1\n\r")); Assert.Throws<NoAnswerException>(() => p.Position(1, 500)); Assert.Equal(["FPOSRO", " "], s.Sent); }

    sealed class Script(params (string cmd, string reply)[] lines) : ILink
    {
        readonly Queue<(string cmd, string reply)> _q = new(lines); string _out = ""; public List<string> Sent = [];
        public void Open() { } public void Dispose() { }
        public void Write(string s) { Sent.Add(s); if (_q.Count > 0 && _q.Peek().cmd == s) _out += _q.Dequeue().reply; }
        public string ReadAvailable() { var o = _out; _out = ""; return o; }
    }
    static (Protocol, Script) P(params (string, string)[] l) { var s = new Script(l); return (new Protocol(s, _ => { }, 5), s); }
    [Fact] public void One_bad_settings_digit_is_outvoted() { const string good = "C=1-1-2-015-005-1505-65535\n\r"; var (p, _) = P(("SGETAL", "C=0-1-2-015-005-1505-65535\n\r"), ("SGETAL", good), ("SGETAL", good)); Assert.True(p.Settings().Reversed); }
    [Fact] public void Position_above_the_scale_is_no_position() { var (p, _) = P(("FPOSRO", "P=99999\n\r")); Assert.Throws<NoAnswerException>(() => p.Position(1, 50)); }
    [Theory] [InlineData("P=9000\n\r")] [InlineData("P=090000\n\r")] [InlineData("P=-0900\n\r")] [InlineData("P=0900O\n\r")] public void Malformed_position_is_no_position(string r) { var (p, _) = P(("FPOSRO", r)); Assert.Throws<NoAnswerException>(() => p.Position(1, 50)); }
    [Theory] [InlineData(0)] [InlineData(65536)] [InlineData(-65536)] public void Impossible_moves_are_never_sent(int n) { var (p, s) = P(); Assert.Throws<ArgumentOutOfRangeException>(() => p.StartMove(n)); Assert.Empty(s.Sent); }
    [Theory] [InlineData(100, "O00100")] [InlineData(-65535, "I65535")] public void Moves_are_written_exactly(int n, string cmd) { var (p, s) = P(); p.StartMove(n); Assert.Equal([cmd], s.Sent); }
    [Fact] public void Settings_need_the_word_done() { var (p, _) = P(("SMO003", "OK\n\r"), ("SMO003", "OK\n\r"), ("SMO003", "OK\n\r")); Assert.Throws<NoAnswerException>(() => p.Set("SMO003")); }
    [Theory] [InlineData("P=09000\n\r", false)] [InlineData("\n\r", false)] [InlineData("", false)] [InlineData("DONE\n\r", true)] [InlineData("*", true)] [InlineData("P=09000\n\r*", true)]
    public void What_counts_as_having_stopped(string reply, bool ok) { var (p, _) = P(("FQUITx", reply)); Assert.Equal(ok, p.Quit()); }
    [Fact] public void Old_finished_sign_does_not_finish_the_next_move() { var (p, _) = P(("FQUITx", "*")); p.Quit(); p.StartMove(100); Assert.False(p.TakeDone()); }
    [Fact] public void Silence_is_answered_with_one_whole_empty_command() { var (p, s) = P(); Assert.Throws<NoAnswerException>(() => p.Position(1, 30)); Assert.Equal(["FPOSRO", " ", " ", " ", " ", " ", " "], s.Sent); }
    [Fact] public void Rejection_is_answered_until_back_in_step() { var (p, s) = P(("FPOSRO", "ER=1\n\r"), (" ", ""), (" ", "ER=1\n\r")); Assert.Throws<NoAnswerException>(() => p.Position(1, 500)); Assert.Equal(["FPOSRO", " ", " "], s.Sent); }
}
