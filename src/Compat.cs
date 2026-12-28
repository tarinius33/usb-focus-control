#if NET48
// Small things that newer .NET has and .NET Framework 4.8 does not.
using System.Text;

namespace System
{
    public readonly struct Index(int value, bool fromEnd = false)
    {
        public int GetOffset(int length) => fromEnd ? length - value : value;
        public static implicit operator Index(int v) => new(v);
    }
    public readonly struct Range(Index start, Index end)
    {
        public Index Start => start; public Index End => end;
        public static Range StartAt(Index s) => new(s, new Index(0, true)); public static Range EndAt(Index e) => new(0, e);
    }
}
namespace System.Runtime.CompilerServices
{
    static class IsExternalInit { }
}
namespace UsbFocus
{
    static class Compat
    {
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern ulong GetTickCount64();
        extension(Environment) { public static long TickCount64 => (long)GetTickCount64(); }
        extension(Math) { public static int Clamp(int v, int lo, int hi) => v < lo ? lo : v > hi ? hi : v; public static double Clamp(double v, double lo, double hi) => v < lo ? lo : v > hi ? hi : v; }
        extension(double) { public static bool IsFinite(double d) => !double.IsNaN(d) && !double.IsInfinity(d); }
        extension(Encoding) { public static Encoding Latin1 => Encoding.GetEncoding(28591); }
        extension(OperatingSystem) { public static bool IsWindows() => Environment.OSVersion.Platform == PlatformID.Win32NT; }
        public static void Deconstruct<K, V>(this KeyValuePair<K, V> p, out K k, out V v) { k = p.Key; v = p.Value; }
        public static bool Contains(this string s, char c) => s.IndexOf(c) >= 0;
        public static bool StartsWith(this string s, char c) => s.Length > 0 && s[0] == c;
    }
}
#endif
