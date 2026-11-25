using System.Runtime.InteropServices;

namespace GameTools.Core;

// Minimal binding to NVIDIA's NVML (nvml.dll ships with every NVIDIA driver in System32).
// Every call is optional: on a non-NVIDIA machine Init() returns false and the overlay hides GPU rows.
public static class Nvml
{
    const string Dll = "nvml.dll";

    [StructLayout(LayoutKind.Sequential)] struct Utilization { public uint Gpu, Memory; }
    [StructLayout(LayoutKind.Sequential)] struct Memory { public ulong Total, Free, Used; }

    [DllImport(Dll, EntryPoint = "nvmlInit_v2")] static extern int Init_();
    [DllImport(Dll, EntryPoint = "nvmlShutdown")] static extern int Shutdown_();
    [DllImport(Dll, EntryPoint = "nvmlDeviceGetHandleByIndex_v2")] static extern int GetHandle(uint index, out IntPtr device);
    [DllImport(Dll, EntryPoint = "nvmlDeviceGetUtilizationRates")] static extern int GetUtil(IntPtr device, out Utilization u);
    [DllImport(Dll, EntryPoint = "nvmlDeviceGetPowerUsage")] static extern int GetPower(IntPtr device, out uint milliwatts);
    [DllImport(Dll, EntryPoint = "nvmlDeviceGetEnforcedPowerLimit")] static extern int GetPowerLimit(IntPtr device, out uint milliwatts);
    [DllImport(Dll, EntryPoint = "nvmlDeviceGetTemperature")] static extern int GetTemp(IntPtr device, int sensor, out uint celsius);
    [DllImport(Dll, EntryPoint = "nvmlDeviceGetMemoryInfo")] static extern int GetMem(IntPtr device, out Memory m);
    [DllImport(Dll, EntryPoint = "nvmlDeviceGetClockInfo")] static extern int GetClock(IntPtr device, int type, out uint mhz);
    [DllImport(Dll, EntryPoint = "nvmlDeviceGetFanSpeed")] static extern int GetFan(IntPtr device, out uint percent);

    static IntPtr device;
    static bool ready;

    public static bool Init()
    {
        if (ready) return true;
        try
        {
            if (Init_() != 0) return false;
            if (GetHandle(0, out device) != 0) { Shutdown_(); return false; }
            ready = true;
        }
        catch (DllNotFoundException) { }
        catch (EntryPointNotFoundException) { }
        return ready;
    }

    public static void Shutdown()
    {
        if (!ready) return;
        ready = false;
        try { Shutdown_(); } catch { }
    }

    public record struct Sample(int? Util, double? PowerW, double? PowerLimitW, int? TempC,
        double? VramUsedGb, double? VramTotalGb, int? ClockMhz, int? FanPct);

    public static Sample Read()
    {
        if (!ready) return default;
        int? util = GetUtil(device, out var u) == 0 ? (int)u.Gpu : null;
        double? power = GetPower(device, out uint mw) == 0 ? mw / 1000.0 : null;
        double? limit = GetPowerLimit(device, out uint lmw) == 0 ? lmw / 1000.0 : null;
        int? temp = GetTemp(device, 0, out uint t) == 0 ? (int)t : null;
        double? used = null, total = null;
        if (GetMem(device, out var m) == 0) { used = m.Used / 1073741824.0; total = m.Total / 1073741824.0; }
        int? clock = GetClock(device, 0, out uint c) == 0 ? (int)c : null;
        int? fan = GetFan(device, out uint f) == 0 ? (int)f : null;
        return new Sample(util, power, limit, temp, used, total, clock, fan);
    }
}
