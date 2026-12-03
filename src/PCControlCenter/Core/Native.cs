using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;

namespace PCControlCenter.Core
{
    public static class Admin
    {
        public static bool IsAdmin
        {
            get { using (var id = WindowsIdentity.GetCurrent()) return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator); }
        }
        /// <summary>Relaunch this app elevated (UAC prompt). Returns false if the user cancelled.</summary>
        public static bool RestartElevated(string args = "")
        {
            try
            {
                var psi = new ProcessStartInfo(Environment.ProcessPath) { UseShellExecute = true, Verb = "runas", Arguments = args };
                Process.Start(psi); return true;
            }
            catch (Exception ex) { Logger.Warn("Elevation cancelled/failed: " + ex.Message); return false; }
        }
    }

    public static class Native
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct MEMORYSTATUSEX
        {
            public uint dwLength, dwMemoryLoad; public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
        }
        [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);
        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr h, int flags, StringBuilder sb, ref int size);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHEmptyRecycleBin(IntPtr hwnd, string root, uint flags);
        [StructLayout(LayoutKind.Sequential, Pack = 1)] struct SHQUERYRBINFO { public int cbSize; public long i64Size; public long i64NumItems; }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHQueryRecycleBin(string root, ref SHQUERYRBINFO info);
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int val, int size);
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hwnd, int idx);
        [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr hwnd, int idx, int val);

        [StructLayout(LayoutKind.Sequential)]
        struct PERFORMANCE_INFORMATION { public int cb; public UIntPtr CommitTotal, CommitLimit, CommitPeak, PhysicalTotal, PhysicalAvailable, SystemCache, KernelTotal, KernelPaged, KernelNonpaged, PageSize; public int HandleCount, ProcessCount, ThreadCount; }
        [DllImport("psapi.dll", SetLastError = true)] static extern bool GetPerformanceInfo(out PERFORMANCE_INFORMATION pi, int size);
        public class PerfInfo { public double CommitUsed, CommitLimit, Cache, KernelPaged, KernelNonpaged; public int Handles, Processes, Threads; }
        public static PerfInfo Perf()
        {
            var pi = new PERFORMANCE_INFORMATION { cb = Marshal.SizeOf<PERFORMANCE_INFORMATION>() };
            if (!GetPerformanceInfo(out pi, pi.cb)) return null; double ps = (double)pi.PageSize;
            return new PerfInfo { CommitUsed = (double)pi.CommitTotal * ps, CommitLimit = (double)pi.CommitLimit * ps, Cache = (double)pi.SystemCache * ps, KernelPaged = (double)pi.KernelPaged * ps, KernelNonpaged = (double)pi.KernelNonpaged * ps, Handles = pi.HandleCount, Processes = pi.ProcessCount, Threads = pi.ThreadCount };
        }
        public static (ulong total, ulong avail, uint load) Memory()
        {
            var m = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
            GlobalMemoryStatusEx(ref m); return (m.ullTotalPhys, m.ullAvailPhys, m.dwMemoryLoad);
        }
        public static string ProcessPath(int pid)
        {
            IntPtr h = OpenProcess(0x1000, false, pid); // PROCESS_QUERY_LIMITED_INFORMATION
            if (h == IntPtr.Zero) return null;
            try { var sb = new StringBuilder(1024); int n = sb.Capacity; return QueryFullProcessImageName(h, 0, sb, ref n) ? sb.ToString() : null; }
            finally { CloseHandle(h); }
        }
        public static (long bytes, long items) RecycleBinInfo()
        {
            var i = new SHQUERYRBINFO { cbSize = Marshal.SizeOf<SHQUERYRBINFO>() };
            return SHQueryRecycleBin(null, ref i) == 0 ? (i.i64Size, i.i64NumItems) : (0, 0);
        }
        public static bool EmptyRecycleBin() => SHEmptyRecycleBin(IntPtr.Zero, null, 0x1 | 0x2 | 0x4) == 0; // no confirm/progress/sound
        /// <summary>Windows 11 Mica backdrop + dark/light title bar. Silently ignored on unsupported builds.</summary>
        public static void ApplyBackdrop(IntPtr hwnd, bool dark)
        {
            try
            {
                int d = dark ? 1 : 0; DwmSetWindowAttribute(hwnd, 20, ref d, 4);
                int mica = 2; DwmSetWindowAttribute(hwnd, 38, ref mica, 4);
            }
            catch { }
        }
        [DllImport("dwmapi.dll")] static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref MARGINS m);
        [StructLayout(LayoutKind.Sequential)] struct MARGINS { public int l, r, t, b; }
        public static void ExtendFrame(IntPtr hwnd) { try { var m = new MARGINS { l = -1, r = -1, t = -1, b = -1 }; DwmExtendFrameIntoClientArea(hwnd, ref m); } catch { } }
        public static void MakeClickThrough(IntPtr hwnd)
        {
            int ex = GetWindowLong(hwnd, -20); SetWindowLong(hwnd, -20, ex | 0x20 | 0x80000 | 0x80); // transparent|layered|toolwindow
        }
    }
}

namespace PCControlCenter.Core
{
    public static class CpuTimes
    {
        [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
        static long _i, _k, _u; static bool _init;
        /// <summary>Locale-independent total CPU load 0..100 (works even when performance counters are unavailable).</summary>
        public static double Load()
        {
            if (!GetSystemTimes(out long i, out long k, out long u)) return double.NaN;
            double r = double.NaN;
            if (_init) { double tot = (k - _k) + (u - _u), idle = i - _i; if (tot > 0) r = Math.Max(0, Math.Min(100, (tot - idle) / tot * 100)); }
            _i = i; _k = k; _u = u; _init = true; return r;
        }
    }
}
