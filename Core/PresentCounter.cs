using System.Diagnostics;
using System.Runtime.InteropServices;

namespace GameTools.Core;

// Counts frames per process by listening to DXGI's Present events over ETW, the same source
// PresentMon uses. Works for any DXGI swapchain (D3D10/11/12, incl. OptiScaler/ReShade proxies).
// Vulkan/OpenGL games that do not present through DXGI are not seen.
//
// Starting a real-time ETW session needs admin rights or membership in "Performance Log Users".
// Without either, Start() fails and Error says why; the rest of the overlay keeps working.
public static class PresentCounter
{
    const string SessionName = "GameTools_PresentMon";
    static readonly Guid DxgiProvider = new("CA11C036-0102-4A2D-A6AD-F03CFED5D3C9");
    const ushort PresentStart = 42, PresentMpoStart = 55;

    // Present timestamps (QPC ticks) per process, newest last; pruned to the last WindowSec seconds.
    const double WindowSec = 5;
    static readonly Dictionary<uint, Queue<long>> presents = [];
    static readonly object gate = new();

    static ulong session, trace = InvalidTrace;
    static Thread? worker;
    static EventRecordCallback? callback; // kept alive while ProcessTrace runs
    static IntPtr propsBuf, logfileBuf, loggerName;

    public static bool Running { get; private set; }
    public static string? Error { get; private set; }

    public static bool Start()
    {
        if (Running) return true;
        Error = null;
        try
        {
            StopSession(); // a session left behind by a crashed run would make StartTrace fail
            int err = StartTraceW(out session, SessionName, propsBuf = BuildProperties());
            if (err != 0) { Fail(err == 5 ? "FPS needs admin" : $"StartTrace {err}"); return false; }

            var provider = DxgiProvider;
            err = EnableTraceEx2(session, ref provider, 1 /* ENABLE */, 4 /* INFORMATION */, ulong.MaxValue, 0, 0, IntPtr.Zero);
            if (err != 0) { Fail($"EnableTrace {err}"); StopSession(); return false; }

            callback = OnEvent;
            logfileBuf = BuildLogfile(callback);
            trace = OpenTraceW(logfileBuf);
            if (trace == InvalidTrace) { Fail($"OpenTrace {Marshal.GetLastWin32Error()}"); StopSession(); return false; }

            worker = new Thread(() => { ProcessTrace([trace], 1, IntPtr.Zero, IntPtr.Zero); }) { IsBackground = true, Name = "GameTools ETW" };
            worker.Start();
            Running = true;
            return true;
        }
        catch (Exception ex) { Fail(ex.Message); StopSession(); return false; }
    }

    public static void Stop()
    {
        if (trace != InvalidTrace) { CloseTrace(trace); trace = InvalidTrace; }
        StopSession();
        worker?.Join(2000);
        worker = null;
        if (logfileBuf != IntPtr.Zero) { Marshal.FreeHGlobal(logfileBuf); logfileBuf = IntPtr.Zero; }
        Running = false;
        lock (gate) presents.Clear();
    }

    public record struct Stats(double Fps, double FrameMs, double Low1Fps);

    // FPS over the second ending at the process's latest present. Anchoring on the latest event rather
    // than "now" keeps the number steady even though ETW hands events over in ~1 s batches.
    public static Stats? Get(uint pid)
    {
        long[] ts;
        lock (gate)
        {
            if (!presents.TryGetValue(pid, out var q) || q.Count < 2) return null;
            ts = q.ToArray();
        }
        double freq = Stopwatch.Frequency;
        long last = ts[^1];
        if ((Stopwatch.GetTimestamp() - last) / freq > 2.5) return null; // stopped presenting

        long oneSecAgo = last - (long)freq;
        int inLastSec = 0;
        for (int i = ts.Length - 1; i >= 0 && ts[i] > oneSecAgo; i--) inLastSec++;

        var frameMs = new double[ts.Length - 1];
        for (int i = 1; i < ts.Length; i++) frameMs[i - 1] = (ts[i] - ts[i - 1]) * 1000.0 / freq;
        Array.Sort(frameMs);
        double p99 = frameMs[Math.Min(frameMs.Length - 1, (int)(frameMs.Length * 0.99))];

        double fps = inLastSec;
        return new Stats(fps, fps > 0 ? 1000.0 / fps : 0, p99 > 0 ? 1000.0 / p99 : 0);
    }

    static void OnEvent(IntPtr record)
    {
        // EVENT_RECORD starts with EVENT_HEADER: ProcessId @12, TimeStamp @16, ProviderId @24, EventDescriptor.Id @40
        ushort id = (ushort)Marshal.ReadInt16(record, 40);
        if (id != PresentStart && id != PresentMpoStart) return;
        if (Marshal.PtrToStructure<Guid>(record + 24) != DxgiProvider) return;
        uint pid = (uint)Marshal.ReadInt32(record, 12);
        long ts = Marshal.ReadInt64(record, 16);
        long cutoff = ts - (long)(WindowSec * Stopwatch.Frequency);
        lock (gate)
        {
            if (!presents.TryGetValue(pid, out var q)) presents[pid] = q = new Queue<long>();
            q.Enqueue(ts);
            while (q.Count > 0 && q.Peek() < cutoff) q.Dequeue();
            // Drop processes that stopped presenting so the table does not grow forever.
            if (presents.Count > 32)
                foreach (var k in presents.Where(p => p.Value.Count == 0 || p.Value.Last() < cutoff).Select(p => p.Key).ToList())
                    presents.Remove(k);
        }
    }

    static void Fail(string message) { Error = message; Debug.WriteLine("PresentCounter: " + message); }

    static void StopSession()
    {
        var buf = BuildProperties();
        try { ControlTraceW(0, SessionName, buf, 1 /* STOP */); } finally { Marshal.FreeHGlobal(buf); }
        if (propsBuf != IntPtr.Zero) { Marshal.FreeHGlobal(propsBuf); propsBuf = IntPtr.Zero; }
        session = 0;
    }

    // ---- ETW structures, laid out by hand (x64) --------------------------------------------

    const int PropsSize = 120;           // sizeof(EVENT_TRACE_PROPERTIES)
    const int NameChars = 1024;

    static IntPtr BuildProperties()
    {
        int total = PropsSize + NameChars * 2;
        IntPtr p = Marshal.AllocHGlobal(total);
        for (int i = 0; i < total; i++) Marshal.WriteByte(p, i, 0);
        Marshal.WriteInt32(p, 0, total);          // Wnode.BufferSize
        Marshal.WriteInt32(p, 40, 1);             // Wnode.ClientContext = QPC timestamps
        Marshal.WriteInt32(p, 44, 0x00020000);    // Wnode.Flags = WNODE_FLAG_TRACED_GUID
        Marshal.WriteInt32(p, 48, 64);            // BufferSize (KB)
        Marshal.WriteInt32(p, 52, 4);             // MinimumBuffers
        Marshal.WriteInt32(p, 56, 32);            // MaximumBuffers
        Marshal.WriteInt32(p, 64, 0x00000100);    // LogFileMode = EVENT_TRACE_REAL_TIME_MODE
        Marshal.WriteInt32(p, 68, 1);             // FlushTimer = 1 s
        Marshal.WriteInt32(p, 116, PropsSize);    // LoggerNameOffset
        return p;
    }

    static IntPtr BuildLogfile(EventRecordCallback cb)
    {
        const int size = 448;                     // sizeof(EVENT_TRACE_LOGFILEW)
        IntPtr p = Marshal.AllocHGlobal(size);
        for (int i = 0; i < size; i++) Marshal.WriteByte(p, i, 0);
        if (loggerName == IntPtr.Zero) loggerName = Marshal.StringToHGlobalUni(SessionName);
        Marshal.WriteIntPtr(p, 8, loggerName);    // LoggerName
        Marshal.WriteInt32(p, 28, 0x00000100 | 0x10000000); // ProcessTraceMode = REAL_TIME | EVENT_RECORD
        Marshal.WriteIntPtr(p, 424, Marshal.GetFunctionPointerForDelegate(cb)); // EventRecordCallback
        return p;
    }

    const ulong InvalidTrace = ulong.MaxValue;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void EventRecordCallback(IntPtr record);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] static extern int StartTraceW(out ulong handle, string name, IntPtr props);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] static extern int ControlTraceW(ulong handle, string name, IntPtr props, uint code);
    [DllImport("advapi32.dll")] static extern int EnableTraceEx2(ulong handle, ref Guid provider, uint control, byte level,
        ulong matchAny, ulong matchAll, uint timeout, IntPtr parameters);
    [DllImport("advapi32.dll", SetLastError = true)] static extern ulong OpenTraceW(IntPtr logfile);
    [DllImport("advapi32.dll")] static extern int ProcessTrace(ulong[] handles, uint count, IntPtr start, IntPtr end);
    [DllImport("advapi32.dll")] static extern int CloseTrace(ulong handle);
}
