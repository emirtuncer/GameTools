using System.Runtime.InteropServices;

namespace GameTools.Core;

// System-wide CPU load and RAM use, sampled by delta between calls.
public static class SystemStats
{
    [StructLayout(LayoutKind.Sequential)]
    struct MEMORYSTATUSEX
    {
        public uint Length, MemoryLoad;
        public ulong TotalPhys, AvailPhys, TotalPageFile, AvailPageFile, TotalVirtual, AvailVirtual, AvailExtendedVirtual;
    }

    [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);

    static long lastIdle, lastKernel, lastUser;

    // Percent of all cores busy since the previous call (null on the first call).
    public static int? CpuPercent()
    {
        if (!GetSystemTimes(out long idle, out long kernel, out long user)) return null;
        long dIdle = idle - lastIdle, dTotal = (kernel - lastKernel) + (user - lastUser); // kernel time includes idle
        bool first = lastKernel == 0;
        lastIdle = idle; lastKernel = kernel; lastUser = user;
        if (first || dTotal <= 0) return null;
        return (int)Math.Clamp(Math.Round(100.0 * (dTotal - dIdle) / dTotal), 0, 100);
    }

    static int lastPid;
    static TimeSpan lastProcCpu;
    static long lastProcTick;

    // One process's CPU (percent of all cores, null on the first call for that pid) and working set.
    // Null when the process can't be opened (exited, or protected by anti-cheat).
    public static (int? CpuPercent, double MemGb)? Process(int pid)
    {
        try
        {
            using var p = System.Diagnostics.Process.GetProcessById(pid);
            var cpu = p.TotalProcessorTime;
            long now = Environment.TickCount64;
            int? pct = null;
            if (pid == lastPid && now > lastProcTick)
                pct = (int)Math.Clamp(Math.Round(100.0 * (cpu - lastProcCpu).TotalMilliseconds / ((now - lastProcTick) * Environment.ProcessorCount)), 0, 100);
            lastPid = pid; lastProcCpu = cpu; lastProcTick = now;
            return (pct, p.WorkingSet64 / 1073741824.0);
        }
        catch { return null; }
    }

    public static (double UsedGb, double TotalGb)? Ram()
    {
        var m = new MEMORYSTATUSEX { Length = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        if (!GlobalMemoryStatusEx(ref m)) return null;
        return ((m.TotalPhys - m.AvailPhys) / 1073741824.0, m.TotalPhys / 1073741824.0);
    }
}
