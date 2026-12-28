using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace UsbFocus;

static class Program
{
    [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool WaitNamedPipe(string name, int ms);

    [MTAThread]
    static void Main(string[] args)
    {
        bool simulate = args.Contains("--simulate");
        string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "USB Focus Control" + (simulate ? " simulator" : ""));
        int di = Array.IndexOf(args, "--data"); if (di >= 0 && di + 1 < args.Length) dir = args[di + 1];
        // The installer asks these. They need no window and leave a running program alone.
        int ci = Array.IndexOf(args, "--check-settings"), ai = Array.IndexOf(args, "--apply-settings");
        if (ci >= 0) { try { Upgrade.Write(Upgrade.Check(dir), args[ci + 1]); } catch (Exception) { Environment.ExitCode = 1; } return; }
        if (ai >= 0) { try { Upgrade.Apply(dir, args[ai + 1] == "keep"); } catch (Exception) { Environment.ExitCode = 1; } return; }
        if (args.Any(a => a is "--unregister" or "/unregserver")) { AscomServer.Unregister(); return; }
        if (args.Any(a => a is "--register" or "/regserver")) { Environment.ExitCode = AscomServer.Register(); return; }

        if (args.Contains("--check-driver"))
        {
            // Run by the setup from a folder without the driver file, so only the registration can lead to it, as in imaging software.
            try { var d = Activator.CreateInstance(Type.GetTypeFromProgID(AscomServer.ProgId, true)!)!; var v = d.GetType().InvokeMember("DriverVersion", System.Reflection.BindingFlags.GetProperty, null, d, null); if ((string?)v != Users.Version) throw new InvalidOperationException("it is version " + v); }
            catch (Exception e) { Environment.ExitCode = 1; try { Directory.CreateDirectory(dir); new Store(dir).Log("the ASCOM driver can't be loaded: " + e); } catch (Exception) { } }
            return;
        }
        // The driver file adds this when it starts the program for imaging software.
        bool byAscom = args.Any(a => a.TrimStart('-', '/').Equals("Embedding", StringComparison.OrdinalIgnoreCase));
        EventWaitHandle open; Mutex mutex; bool first;
        // Open to this Windows account, whether or not one of the two runs as administrator.
        var me = System.Security.Principal.WindowsIdentity.GetCurrent().User; var yes = System.Security.AccessControl.AccessControlType.Allow;
        var mayOpen = new System.Security.AccessControl.EventWaitHandleSecurity(); mayOpen.AddAccessRule(new(me, System.Security.AccessControl.EventWaitHandleRights.FullControl, yes));
        var mayWait = new System.Security.AccessControl.MutexSecurity(); mayWait.AddAccessRule(new(me, System.Security.AccessControl.MutexRights.FullControl, yes));
        try { open = new EventWaitHandle(false, EventResetMode.AutoReset, "USB Focus Control open", out _, mayOpen); mutex = new Mutex(true, "USB Focus Control", out first, mayWait); }
        catch (UnauthorizedAccessException) { if (!byAscom) MessageBox.Show("USB Focus Control is already running with different rights. Close that one first.", "USB Focus Control"); return; }     // one that runs as administrator is out of reach
        if (!first && !byAscom) { AllowSetForegroundWindow(-1); open.Set(); return; }     // started a second time: the running one comes to the front
        // The one before may still be letting go of the focuser. The driver file waits, and starts another if need be.
        // One that is still answering after that is not leaving, so this copy isn't needed.
        var name = Wire.Name(simulate ? " simulator" : "");
        for (int i = 0; !first && i < 200 && (i < 15 || !WaitNamedPipe(@"\\.\pipe\" + name, 1)); i++) try { first = mutex.WaitOne(100); } catch (AbandonedMutexException) { first = true; }
        if (!first) return;

        Directory.CreateDirectory(dir);
        var store = new Store(dir);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => store.Log("CRASH " + e.ExceptionObject);
        TaskScheduler.UnobservedTaskException += (_, e) => { store.Log("task: " + e.Exception); e.SetObserved(); };
        ThreadPool.SetMinThreads(32, 32);   // slow serial calls must never keep Stop waiting for a thread
        var fake = simulate ? new FakeController { Pos = 10000 } : null;
        (string, ILink) Link(Config c)
        {
            if (fake != null) { fake.Replug(); return ("simulator", fake); }
            var port = c.Port == "auto" ? Ports.FindUsbFocus() ?? throw new LinkLostException("No USB_Focus found. Check the USB cable, or choose its COM port in the settings.") : c.Port;
            return (port, new SerialLink(port));
        }
        using var focuser = new Focuser(store.Config, Link, store.Save, store.Log) { Warning = store.Warning };
        var users = new Users(focuser);
        var life = new Life(byAscom, MainWindow.Open, MainWindow.PutAway, () => PortBox.Choose(focuser), MainWindow.End);
        ThreadPool.RegisterWaitForSingleObject(open, (_, _) => life.UserOpened(), null, -1, false);
        store.Log($"started{(byAscom ? " by imaging software" : "")}, version {Users.Version}");
        new Desk(users, life).Open(name, store.Log);
        using var tick = new System.Threading.Timer(_ => life.Tick(), null, 1000, 1000);
        MainWindow.Run(focuser, users, !byAscom, store.Log);
        store.Log("ended"); focuser.Dispose();   // stops the motor and saves the position
        Environment.Exit(MainWindow.ByUser ? Wire.ClosedByUser : 0);
    }
}
