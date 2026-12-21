namespace TemperatureTray
{
    using System;
    using System.Collections.Generic;
    using System.Runtime.InteropServices;

    // The AMD Display Library (ADL) of the video driver.
    //
    // On an AMD APU the driver publishes its own sensor log. The log contains
    // the temperature of the processor itself (sensor 32) and the temperature
    // of the graphics part (sensor 8 or 28). No additional component is needed:
    // atiadlxx.dll belongs to the installed AMD display driver.
    //
    // The ADL2 interface is used with a context, so the calls do not interfere
    // with other programs in the same process.
    public static class Adl
    {
        // ADL_PMLOG_SENSORS values (adl_defines.h).
        private const int SensorTemperatureEdge = 8;
        private const int SensorTemperatureGraphics = 28;
        private const int SensorTemperatureCpu = 32;

        private const int MaxSensors = 256;
        private const int AdlOk = 0;

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate IntPtr AdlMalloc(int size);

        [DllImport("atiadlxx.dll", CallingConvention = CallingConvention.StdCall)]
        private static extern int ADL2_Main_Control_Create(AdlMalloc callback, int iEnumConnectedAdapters, out IntPtr context);

        [DllImport("atiadlxx.dll", CallingConvention = CallingConvention.StdCall)]
        private static extern int ADL2_Main_Control_Destroy(IntPtr context);

        [DllImport("atiadlxx.dll", CallingConvention = CallingConvention.StdCall)]
        private static extern int ADL2_Adapter_NumberOfAdapters_Get(IntPtr context, out int lpNumAdapters);

        [DllImport("atiadlxx.dll", CallingConvention = CallingConvention.StdCall)]
        private static extern int ADL2_Adapter_AdapterInfo_Get(IntPtr context, IntPtr lpInfo, int iInputSize);

        [DllImport("atiadlxx.dll", CallingConvention = CallingConvention.StdCall)]
        private static extern int ADL2_New_QueryPMLogData_Get(IntPtr context, int iAdapterIndex, ref ADLPMLogDataOutput lpDataOutput);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
        private struct AdapterInfo
        {
            public int iSize;
            public int iAdapterIndex;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string strUDID;
            public int iBusNumber;
            public int iDeviceNumber;
            public int iFunctionNumber;
            public int iVendorID;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string strAdapterName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string strDisplayName;
            public int iPresent;
            public int iExist;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string strDriverPath;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string strDriverPathExt;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string strPNPString;
            public int iOSDisplayIndex;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ADLSingleSensorData
        {
            public int supported;
            public int value;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ADLPMLogDataOutput
        {
            public int size;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = MaxSensors)]
            public ADLSingleSensorData[] sensors;
        }

        private class Adapter
        {
            public int Index;
            public int Bus;
            public int Device;
            public int Function;
            public string Name;
        }

        private static readonly object sync = new object();
        private static readonly AdlMalloc mallocCallback = AllocateAdl;
        private static bool initialized = false;
        private static bool available = false;
        private static IntPtr context = IntPtr.Zero;
        private static readonly List<Adapter> adapters = new List<Adapter>();
        private static double? cpuTemperature = null;
        private static List<Reading> gpuTemperatures = new List<Reading>();

        private static IntPtr AllocateAdl(int size)
        {
            if (size <= 0) { size = 1; }
            return Marshal.AllocHGlobal(size);
        }

        // Reads the current sensor log once. The result is used by both the
        // processor and the graphics card reading, so the driver is asked
        // only once per cycle.
        public static void Refresh()
        {
            lock (sync)
            {
                cpuTemperature = null;
                gpuTemperatures = new List<Reading>();
                if (initialized && !available) { return; }

                try
                {
                    if (!initialized)
                    {
                        initialized = true;
                        available = Initialize();
                        if (!available) { return; }
                    }

                    ReadSensors();
                }
                catch
                {
                    // The driver library is missing, has a different interface,
                    // or the card is unavailable. The other sensors keep working.
                    available = false;
                }
            }
        }

        private static bool Initialize()
        {
            IntPtr ctx;
            if (ADL2_Main_Control_Create(mallocCallback, 1, out ctx) != AdlOk || ctx == IntPtr.Zero)
            {
                return false;
            }
            context = ctx;

            int count;
            if (ADL2_Adapter_NumberOfAdapters_Get(context, out count) != AdlOk || count <= 0)
            {
                return false;
            }

            int size = Marshal.SizeOf(typeof(AdapterInfo));
            IntPtr buffer = Marshal.AllocHGlobal(size * count);
            try
            {
                for (int i = 0; i < count; i++)
                {
                    AdapterInfo empty = new AdapterInfo();
                    empty.iSize = size;
                    Marshal.StructureToPtr(empty, IntPtr.Add(buffer, i * size), false);
                }

                if (ADL2_Adapter_AdapterInfo_Get(context, buffer, size * count) != AdlOk)
                {
                    return false;
                }

                for (int i = 0; i < count; i++)
                {
                    AdapterInfo info = (AdapterInfo)Marshal.PtrToStructure(
                        IntPtr.Add(buffer, i * size), typeof(AdapterInfo));
                    if (info.iPresent == 0) { continue; }

                    Adapter adapter = new Adapter();
                    adapter.Index = info.iAdapterIndex;
                    adapter.Bus = info.iBusNumber;
                    adapter.Device = info.iDeviceNumber;
                    adapter.Function = info.iFunctionNumber;
                    adapter.Name = info.strAdapterName;
                    if (string.IsNullOrEmpty(adapter.Name)) { adapter.Name = info.strDisplayName; }
                    if (string.IsNullOrEmpty(adapter.Name)) { adapter.Name = "AMD"; }
                    adapters.Add(adapter);
                }
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }

            return adapters.Count > 0;
        }

        private static void ReadSensors()
        {
            List<Reading> gpus = new List<Reading>();
            HashSet<string> seen = new HashSet<string>();
            double? bestCpu = null;

            foreach (Adapter adapter in adapters)
            {
                // One physical card can appear as several display adapters.
                // Ask the driver once for the first one that answers; if that
                // one fails, the next entry with the same PCI location is still
                // tried.
                string key = adapter.Bus + ":" + adapter.Device + ":" + adapter.Function;
                if (adapter.Bus == 0 && adapter.Device == 0 && adapter.Function == 0)
                {
                    key = "idx:" + adapter.Index;
                }
                if (seen.Contains(key)) { continue; }

                ADLPMLogDataOutput data = new ADLPMLogDataOutput();
                data.size = Marshal.SizeOf(typeof(ADLPMLogDataOutput));
                data.sensors = new ADLSingleSensorData[MaxSensors];

                if (ADL2_New_QueryPMLogData_Get(context, adapter.Index, ref data) != AdlOk)
                {
                    continue;
                }
                seen.Add(key);

                int cpu = SensorValue(data, SensorTemperatureCpu);
                if (cpu > 0 && cpu < 125)
                {
                    if (!bestCpu.HasValue || cpu > bestCpu.Value) { bestCpu = cpu; }
                }

                int gpu = SensorValue(data, SensorTemperatureEdge);
                if (gpu <= 0 || gpu >= 125)
                {
                    gpu = SensorValue(data, SensorTemperatureGraphics);
                }
                if (gpu > 0 && gpu < 125)
                {
                    gpus.Add(new Reading(adapter.Name, gpu));
                }
            }

            cpuTemperature = bestCpu;
            gpuTemperatures = gpus;
        }

        private static int SensorValue(ADLPMLogDataOutput data, int index)
        {
            if (data.sensors == null || index < 0 || index >= data.sensors.Length) { return -1; }
            ADLSingleSensorData sensor = data.sensors[index];
            if (sensor.supported == 0) { return -1; }
            return sensor.value;
        }

        public static bool TryGetCpuTemperature(out double value)
        {
            lock (sync)
            {
                if (cpuTemperature.HasValue)
                {
                    value = cpuTemperature.Value;
                    return true;
                }
            }
            value = 0;
            return false;
        }

        public static List<Reading> GetGpuTemperatures()
        {
            lock (sync)
            {
                return new List<Reading>(gpuTemperatures);
            }
        }
    }
}
