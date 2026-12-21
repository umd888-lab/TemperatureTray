namespace TemperatureTray
{
    using System;
    using System.Diagnostics;
    using System.Runtime.InteropServices;
    using System.Threading;

    // Counts the frames of the foreground game through the Present events of
    // the graphics driver (ETW). Nothing is loaded into the game process and
    // no hook is installed, so the overlay stays compatible with anti-cheat
    // systems. Event Tracing for Windows requires administrator rights - the
    // tray already has them because it also reads the SSD SMART data.
    public sealed class FpsMonitor : IDisposable
    {
        private static readonly string SessionName =
            "TemperatureTrayFps-" + Process.GetCurrentProcess().SessionId;
        private const int RingSize = 512;

        private const uint ErrorSuccess = 0;
        private const uint ErrorAlreadyExists = 183;
        private const uint EventTraceControlStop = 1;
        private const uint ProviderEnable = 1;
        private const uint ProviderDisable = 0;
        private const byte TraceLevelInformation = 4;
        private const uint RealTimeMode = 0x00000100;
        private const uint ProcessModeEventRecord = 0x10000000;
        private const uint ProcessModeRawTimestamp = 0x00001000;
        private const uint WnodeFlagTracedGuid = 0x00020000;
        private const uint FilterTypeEventId = 0x80000200;
        private const uint TraceParametersVersion = 2;

        private static readonly Guid KernelProvider =
            new Guid("802ec45a-1e99-4b83-9920-87c98277ba9d");
        private static readonly Guid DxgiProvider =
            new Guid("ca11c036-0102-4a2d-a6ad-f03cfed5d3c9");

        private const ushort KernelPresentEvent = 184;
        private const ushort DxgiPresentEvent = 42;
        private const ushort FlipTask = 14;
        private const byte FlipOpcode = 1;
        private const ulong KernelPresentKeyword = 0x0000000008000000UL;
        private const ulong FlipKeyword = 0x0000040000000000UL;

        private static readonly bool UseKernelPresent = RtlBuild() >= 22000;

        [StructLayout(LayoutKind.Sequential)]
        private struct WnodeHeader
        {
            public uint BufferSize;
            public uint ProviderId;
            public ulong HistoricalContext;
            public ulong TimeStamp;
            public Guid Guid;
            public uint ClientContext;
            public uint Flags;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct EventTraceProperties
        {
            public WnodeHeader Wnode;
            public uint BufferSize;
            public uint MinimumBuffers;
            public uint MaximumBuffers;
            public uint MaximumFileSize;
            public uint LogFileMode;
            public uint FlushTimer;
            public uint EnableFlags;
            public int AgeLimit;
            public uint NumberOfBuffers;
            public uint FreeBuffers;
            public uint EventsLost;
            public uint BuffersWritten;
            public uint LogBuffersLost;
            public uint RealTimeBuffersLost;
            public IntPtr LoggerThreadId;
            public uint LogFileNameOffset;
            public uint LoggerNameOffset;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 1024)]
            public string LoggerName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 1024)]
            public string LogFileName;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct EventHeader
        {
            public ushort Size;
            public ushort HeaderType;
            public ushort Flags;
            public ushort EventProperty;
            public uint ThreadId;
            public uint ProcessId;
            public long TimeStamp;
            public Guid ProviderId;
            public ushort Id;
            public byte Version;
            public byte Channel;
            public byte Level;
            public byte Opcode;
            public ushort Task;
            public ulong Keyword;
            public uint KernelTime;
            public uint UserTime;
            public Guid ActivityId;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct EventRecord
        {
            public EventHeader EventHeader;
        }

        [StructLayout(LayoutKind.Explicit, Size = 448)]
        private struct EventTraceLogfile
        {
            [FieldOffset(8)] public IntPtr LoggerName;
            [FieldOffset(28)] public uint ProcessTraceMode;
            [FieldOffset(400)] public IntPtr BufferCallback;
            [FieldOffset(424)] public IntPtr EventRecordCallback;
            [FieldOffset(440)] public IntPtr Context;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct EventFilterDescriptor
        {
            public ulong Ptr;
            public uint Size;
            public uint Type;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct EnableTraceParameters
        {
            public uint Version;
            public uint EnableProperty;
            public uint ControlFlags;
            public Guid SourceId;
            public IntPtr EnableFilterDesc;
            public uint FilterDescCount;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct OsVersionInfo
        {
            public uint Size;
            public uint MajorVersion;
            public uint MinorVersion;
            public uint BuildNumber;
            public uint PlatformId;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string CsdVersion;
            public ushort ServicePackMajor;
            public ushort ServicePackMinor;
            public ushort SuiteMask;
            public byte ProductType;
            public byte Reserved;
        }

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate void EventRecordCallback([In] ref EventRecord record);

        [DllImport("ntdll.dll")]
        private static extern int RtlGetVersion(ref OsVersionInfo versionInfo);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
        private static extern uint StartTrace(out ulong sessionHandle, string sessionName,
            ref EventTraceProperties properties);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
        private static extern uint ControlTrace(ulong traceHandle, string instanceName,
            ref EventTraceProperties properties, uint controlCode);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
        private static extern ulong OpenTrace(ref EventTraceLogfile logfile);

        [DllImport("advapi32.dll")]
        private static extern uint ProcessTrace(ulong[] handles, uint count,
            IntPtr startTime, IntPtr endTime);

        [DllImport("advapi32.dll")]
        private static extern uint CloseTrace(ulong traceHandle);

        [DllImport("advapi32.dll")]
        private static extern uint EnableTraceEx2(ulong sessionHandle, ref Guid providerId,
            uint controlCode, byte level, ulong matchAnyKeyword, ulong matchAllKeyword,
            uint timeout, IntPtr enableParameters);

        private readonly object sync = new object();
        private readonly object frameLock = new object();
        private readonly long[] frameTimes = new long[RingSize];

        private ulong sessionHandle;
        private ulong traceHandle;
        private Thread processor;
        private EventRecordCallback callback;
        private volatile int targetPid;
        private int frameHead;
        private int framesFilled;
        private bool started;
        private bool failed;
        private bool providersEnabled;
        private volatile bool dxgiSeen;
        private string lastError = "";

        public FpsMonitor()
        {
            callback = OnEvent;
        }

        // 0 pauses the provider; a positive value is the process of the
        // foreground fullscreen window.
        public int TargetPid
        {
            get { return targetPid; }
            set
            {
                if (value < 0) { value = 0; }
                lock (sync)
                {
                    if (value == targetPid) { return; }
                    targetPid = value;
                    ResetFrames();
                    dxgiSeen = false;
                    if (!started) { return; }
                    if (value > 0) { EnableProviders(); }
                    else { DisableProviders(); }
                }
            }
        }

        public bool Available
        {
            get { lock (sync) { return started && !failed; } }
        }

        public string LastError
        {
            get { lock (sync) { return lastError; } }
        }

        // Starts the ETW session. It is cheap enough to call from the UI
        // thread and is called only once, when the first game is found.
        public void Start()
        {
            lock (sync)
            {
                if (started || failed) { return; }
                try
                {
                    ClearStaleSession();
                    EventTraceProperties properties = BuildProperties();
                    uint rc = StartTrace(out sessionHandle, SessionName, ref properties);
                    if (rc == ErrorAlreadyExists)
                    {
                        ClearStaleSession();
                        properties = BuildProperties();
                        rc = StartTrace(out sessionHandle, SessionName, ref properties);
                    }
                    if (rc != ErrorSuccess)
                    {
                        Fail("StartTrace", rc);
                        return;
                    }

                    IntPtr namePointer = Marshal.StringToHGlobalUni(SessionName);
                    try
                    {
                        EventTraceLogfile logfile = new EventTraceLogfile();
                        logfile.LoggerName = namePointer;
                        logfile.ProcessTraceMode = RealTimeMode | ProcessModeEventRecord |
                                                   ProcessModeRawTimestamp;
                        logfile.EventRecordCallback =
                            Marshal.GetFunctionPointerForDelegate(callback);
                        traceHandle = OpenTrace(ref logfile);
                    }
                    finally
                    {
                        Marshal.FreeHGlobal(namePointer);
                    }
                    if (traceHandle == 0 || traceHandle == ulong.MaxValue)
                    {
                        StopSession();
                        Fail("OpenTrace", 0);
                        return;
                    }

                    started = true;
                    processor = new Thread(ProcessEvents);
                    processor.IsBackground = true;
                    processor.Name = "TemperatureTray FPS";
                    processor.Start();
                    if (targetPid > 0) { EnableProviders(); }
                    Log.Write("FPS monitor started (Windows " +
                        (UseKernelPresent ? "11" : "10") + " path)");
                }
                catch (Exception ex)
                {
                    Fail("startup", 0);
                    Log.Write("FPS monitor startup failed: " + ex.Message);
                }
            }
        }

        public void Stop()
        {
            lock (sync)
            {
                if (!started && sessionHandle == 0) { return; }
                targetPid = 0;
                ResetFrames();
                if (started)
                {
                    DisableProviders();
                    if (traceHandle != 0) { CloseTrace(traceHandle); }
                    if (processor != null && processor.IsAlive)
                    {
                        processor.Join(2000);
                    }
                }
                StopSession();
                traceHandle = 0;
                processor = null;
                started = false;
                providersEnabled = false;
                dxgiSeen = false;
            }
        }

        public void Dispose()
        {
            Stop();
        }

        // Frames per second over the last second. Zero means that there is no
        // fresh data yet (the overlay shows a dash).
        public double SampleFps()
        {
            lock (frameLock)
            {
                if (framesFilled < 2) { return 0; }
                long newest = frameTimes[(frameHead - 1 + RingSize) % RingSize];
                long now = Stopwatch.GetTimestamp();
                if (now - newest > 4 * Stopwatch.Frequency) { return 0; }

                long cutoff = newest - Stopwatch.Frequency;
                long oldest = newest;
                int count = 1;
                for (int i = 2; i <= framesFilled; i++)
                {
                    long t = frameTimes[(frameHead - i + RingSize) % RingSize];
                    if (t < cutoff) { break; }
                    oldest = t;
                    count++;
                }
                double seconds = (double)(newest - oldest) / Stopwatch.Frequency;
                if (seconds <= 0) { return 0; }
                return (count - 1) / seconds;
            }
        }

        // Removes a session left behind by a previous copy that was killed
        // while it was showing the FPS (for example during an update).
        public static void ClearStaleSession()
        {
            try
            {
                EventTraceProperties properties = BuildProperties();
                ControlTrace(0, SessionName, ref properties, EventTraceControlStop);
            }
            catch { }
        }

        private void ProcessEvents()
        {
            try
            {
                uint rc = ProcessTrace(new ulong[] { traceHandle }, 1, IntPtr.Zero, IntPtr.Zero);
                if (rc != ErrorSuccess)
                {
                    Log.Write("FPS ProcessTrace returned " + rc);
                }
            }
            catch (Exception ex)
            {
                Log.Write("FPS ProcessTrace failed: " + ex.Message);
            }
        }

        private void OnEvent(ref EventRecord record)
        {
            EventHeader header = record.EventHeader;
            int target = targetPid;
            if (target <= 0 || header.ProcessId != (uint)target) { return; }

            bool frame = false;
            if (UseKernelPresent)
            {
                frame = (header.ProviderId == KernelProvider &&
                         header.Id == KernelPresentEvent);
            }
            else
            {
                if (header.ProviderId == DxgiProvider &&
                    header.Id == DxgiPresentEvent)
                {
                    dxgiSeen = true;
                    frame = true;
                }
                else if (header.ProviderId == KernelProvider &&
                         header.Task == FlipTask && header.Opcode == FlipOpcode &&
                         !dxgiSeen)
                {
                    frame = true;
                }
            }
            if (!frame) { return; }

            lock (frameLock)
            {
                frameTimes[frameHead] = header.TimeStamp;
                frameHead = (frameHead + 1) % RingSize;
                if (framesFilled < RingSize) { framesFilled++; }
            }
        }

        private void ResetFrames()
        {
            lock (frameLock)
            {
                frameHead = 0;
                framesFilled = 0;
            }
        }

        private void EnableProviders()
        {
            if (providersEnabled || !started) { return; }
            if (UseKernelPresent)
            {
                if (!EnableProvider(KernelProvider, KernelPresentEvent, KernelPresentKeyword))
                {
                    return;
                }
            }
            else
            {
                if (!EnableProvider(DxgiProvider, DxgiPresentEvent, 0)) { return; }
                if (!EnableProvider(KernelProvider, 0, FlipKeyword)) { return; }
            }
            providersEnabled = true;
        }

        private bool EnableProvider(Guid provider, ushort eventId, ulong keyword)
        {
            // An event-id filter keeps the high-volume DxgKrnl/DXGI events
            // out of the session. If the provider does not accept it, enable
            // without the filter; the callback checks the ids anyway.
            if (eventId != 0)
            {
                IntPtr eventFilter = IntPtr.Zero;
                IntPtr descriptor = IntPtr.Zero;
                IntPtr parameters = IntPtr.Zero;
                try
                {
                    eventFilter = Marshal.AllocHGlobal(6);
                    descriptor = Marshal.AllocHGlobal(
                        Marshal.SizeOf(typeof(EventFilterDescriptor)));
                    parameters = Marshal.AllocHGlobal(
                        Marshal.SizeOf(typeof(EnableTraceParameters)));

                    Marshal.WriteByte(eventFilter, 0, 1);
                    Marshal.WriteByte(eventFilter, 1, 0);
                    Marshal.WriteInt16(eventFilter, 2, 1);
                    Marshal.WriteInt16(eventFilter, 4, (short)eventId);

                    EventFilterDescriptor filter = new EventFilterDescriptor();
                    filter.Ptr = (ulong)eventFilter.ToInt64();
                    filter.Size = 6;
                    filter.Type = FilterTypeEventId;
                    Marshal.StructureToPtr(filter, descriptor, false);

                    EnableTraceParameters enable = new EnableTraceParameters();
                    enable.Version = TraceParametersVersion;
                    enable.EnableFilterDesc = descriptor;
                    enable.FilterDescCount = 1;
                    Marshal.StructureToPtr(enable, parameters, false);

                    uint rc = EnableTraceEx2(sessionHandle, ref provider, ProviderEnable,
                        TraceLevelInformation, keyword, 0, 0, parameters);
                    if (rc == ErrorSuccess) { return true; }
                }
                catch { }
                finally
                {
                    if (parameters != IntPtr.Zero) { Marshal.FreeHGlobal(parameters); }
                    if (descriptor != IntPtr.Zero) { Marshal.FreeHGlobal(descriptor); }
                    if (eventFilter != IntPtr.Zero) { Marshal.FreeHGlobal(eventFilter); }
                }
            }

            uint fallback = EnableTraceEx2(sessionHandle, ref provider, ProviderEnable,
                TraceLevelInformation, keyword, 0, 0, IntPtr.Zero);
            if (fallback != ErrorSuccess)
            {
                lastError = "EnableTraceEx2 0x" + fallback.ToString("X");
                Log.Write("FPS provider " + provider + " failed: 0x" +
                    fallback.ToString("X"));
                return false;
            }
            return true;
        }

        private void DisableProviders()
        {
            if (!providersEnabled) { return; }
            try
            {
                Guid kernel = KernelProvider;
                Guid dxgi = DxgiProvider;
                EnableTraceEx2(sessionHandle, ref kernel, ProviderDisable, 0, 0, 0, 0, IntPtr.Zero);
                EnableTraceEx2(sessionHandle, ref dxgi, ProviderDisable, 0, 0, 0, 0, IntPtr.Zero);
            }
            catch { }
            providersEnabled = false;
        }

        private void StopSession()
        {
            if (sessionHandle == 0) { return; }
            try
            {
                EventTraceProperties properties = BuildProperties();
                ControlTrace(sessionHandle, null, ref properties, EventTraceControlStop);
            }
            catch { }
            sessionHandle = 0;
        }

        private void Fail(string operation, uint code)
        {
            failed = true;
            lastError = operation + (code != 0 ? " 0x" + code.ToString("X") : " failed");
            Log.Write("FPS monitor unavailable: " + lastError);
        }

        private static EventTraceProperties BuildProperties()
        {
            EventTraceProperties properties = new EventTraceProperties();
            properties.Wnode.BufferSize = (uint)Marshal.SizeOf(typeof(EventTraceProperties));
            properties.Wnode.Flags = WnodeFlagTracedGuid;
            properties.Wnode.ClientContext = 1;
            properties.BufferSize = 8;
            properties.MinimumBuffers = 8;
            properties.MaximumBuffers = 16;
            properties.LogFileMode = RealTimeMode;
            properties.FlushTimer = 1;
            properties.LoggerNameOffset = (uint)Marshal.OffsetOf(
                typeof(EventTraceProperties), "LoggerName").ToInt64();
            properties.LoggerName = SessionName;
            return properties;
        }

        private static int RtlBuild()
        {
            try
            {
                OsVersionInfo info = new OsVersionInfo();
                info.Size = (uint)Marshal.SizeOf(typeof(OsVersionInfo));
                if (RtlGetVersion(ref info) == 0)
                {
                    return (int)info.BuildNumber;
                }
            }
            catch { }
            return Environment.OSVersion.Version.Build;
        }
    }
}
