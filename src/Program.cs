using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace UsbFocus;

static class Program
{
    [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int pid);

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
        if (args.Any(a => a is "--register" or "/regserver")) { Environment.ExitCode = AscomServer.Register(simulate ? $" --simulate --data \"{dir}\"" : ""); return; }

        // Windows adds this when imaging software starts the driver.
        bool byAscom = args.Any(a => a.TrimStart('-', '/').Equals("Embedding", StringComparison.OrdinalIgnoreCase));
        using var open = new EventWaitHandle(false, EventResetMode.AutoReset, "USB Focus Control open");
        using var mutex = new Mutex(true, "USB Focus Control", out bool first);
        // Started a second time: the running one comes to the front.
        if (!first) { AllowSetForegroundWindow(-1); open.Set(); return; }

        Directory.CreateDirectory(dir);
        var store = new Store(dir);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => store.Log("CRASH " + e.ExceptionObject);
        TaskScheduler.UnobservedTaskException += (_, e) => { store.Log("task: " + e.Exception); e.SetObserved(); };
        ThreadPool.SetMinThreads(32, 32);   // slow serial calls must never keep Stop waiting for a thread
        var fake = simulate ? new FakeController { Pos = 10000 } : null;
        (string, ILink) Link(Config c)
        {
            if (fake != null) { fake.Replug(); return ("simulator", fake); }
            var name = c.Port == "auto" ? Ports.FindUsbFocus() ?? throw new LinkLostException("No USB_Focus found. Check the USB cable, or choose its COM port in the settings.") : c.Port;
            return (name, new SerialLink(name));
        }
        using var focuser = new Focuser(store.Config, Link, store.Save, store.Log) { Warning = store.Warning };
        var users = new Users(focuser);
        var life = new Life(byAscom, MainWindow.Open, MainWindow.PutAway, () => PortBox.Choose(focuser), MainWindow.End);
        ThreadPool.RegisterWaitForSingleObject(open, (_, _) => life.UserOpened(), null, -1, false);
        store.Log($"started{(byAscom ? " by imaging software" : "")}, version {Users.Version}");
        AscomFocuser.Serve(users, life); AscomServer.Offer(store.Log);
        // A driver that the software has let go of is only noticed when memory is tidied.
        using var tick = new System.Threading.Timer(_ => { if (life.Ascoms) GC.Collect(); life.Tick(); }, null, 3000, 3000);
        MainWindow.Run(focuser, users, !byAscom, store.Log);
        AscomServer.Withdraw(); store.Log("ended"); focuser.Dispose();   // stops the motor and saves the position
        Environment.Exit(0);
    }
}
