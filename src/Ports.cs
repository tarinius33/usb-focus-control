namespace UsbFocus;

public static class Ports
{
    public static string[] List() { try { return System.IO.Ports.SerialPort.GetPortNames().Distinct().OrderBy(p => p.Length).ThenBy(p => p).ToArray(); } catch { return []; } }
    /// Looks the focuser up by its USB identity, so no other device (such as the mount) is ever sent anything.
    public static string? FindUsbFocus()
    {
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            var present = List();
            using var root = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\USB\VID_0461&PID_0033");
            foreach (var n in root?.GetSubKeyNames() ?? [])
            {
                using var k = root!.OpenSubKey(n + @"\Device Parameters");
                if (k?.GetValue("PortName") is string p && present.Contains(p, StringComparer.OrdinalIgnoreCase)) return p;
            }
        }
        catch { }
        return null;
    }
}
