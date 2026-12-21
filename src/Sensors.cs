namespace TemperatureTray
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Globalization;
    using System.IO;
    using System.Management;
    using System.Runtime.InteropServices;
    using System.Text;

    // One temperature of one device.
    public class Reading
    {
        public string Name;
        public double Value;

        public Reading(string name, double value)
        {
            Name = name;
            Value = value;
        }
    }

    // The NVML library of the NVIDIA driver. It is loaded by its full path,
    // so the old driver versions (NVSMI folder) and the modern ones (system
    // folder or driver store) are found as well.
    public class NvmlBridge
    {
        [DllImport("kernel32.dll", EntryPoint = "LoadLibraryExW", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr LoadLibraryEx(string file, IntPtr reserved, uint flags);

        [DllImport("kernel32.dll", EntryPoint = "GetProcAddress", CharSet = CharSet.Ansi, SetLastError = true)]
        public static extern IntPtr GetProcAddress(IntPtr module, string name);
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate int NvmlInitFunc();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate int NvmlShutdownFunc();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate int NvmlGetCountFunc(out uint count);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate int NvmlGetHandleFunc(uint index, out IntPtr device);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate int NvmlGetTempFunc(IntPtr device, int sensor, out uint temp);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate int NvmlGetNameFunc(IntPtr device, byte[] name, uint length);

    // The sensors of the computer.
    //
    // Everything is read with the own means of Windows:
    //   - the temperature of the CPU comes from the performance counters of
    //     the kernel (or from WMI, if they are missing)
    //   - the temperature of the disk comes from the SMART data, which
    //     Windows reads for the Storage module
    //   - the temperature of the video card comes from the driver of the card
    //     (NVML or amd-smi)
    public static class Sensors
    {
        // The state of the sources of the video card: 0 = not tried yet,
        // 1 = works, 2 = useless. A source that does not work is switched
        // off, so a machine without such a card never pays for the attempts
        // again.
        private static int nvmlState = 0;
        private static int smiState = 0;
        private static int amdState = 0;
        private static bool amdAllowed = false;
        private static bool hasAmdCard = false;
        private static bool cardsRead = false;
        private static string[] cardNames = null;
        private static IntPtr nvmlLib = IntPtr.Zero;
        private static NvmlInitFunc nvmlInit = null;
        private static NvmlShutdownFunc nvmlShutdown = null;
        private static NvmlGetCountFunc nvmlGetCount = null;
        private static NvmlGetHandleFunc nvmlGetHandle = null;
        private static NvmlGetTempFunc nvmlGetTemp = null;
        private static NvmlGetNameFunc nvmlGetName = null;
        private static readonly Dictionary<string, string> toolFiles = new Dictionary<string, string>();

        // The lowest temperature that a working processor can show. The
        // thermal zone of Windows sometimes gives a wrong low number for a
        // few seconds - 5..20 C instead of 45 - and such a reading must not
        // reach the icon. A running processor never gets colder than this.
        public const double MinCpuCelsius = 25;

        static Sensors()
        {
            try
            {
                System.Security.Principal.WindowsIdentity id = System.Security.Principal.WindowsIdentity.GetCurrent();
                System.Security.Principal.WindowsPrincipal pr = new System.Security.Principal.WindowsPrincipal(id);
                // amd-smi.exe starts a child process that asks for
                // administrator rights. Without them the tool hangs or asks
                // the user, so it is only used when the tray already runs with
                // those rights.
                amdAllowed = pr.IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
            }
            catch { amdAllowed = false; }
        }

        // The processor is an AMD one. The result is cached: the name of the
        // processor does not change while the program is running.
        private static int cpuVendorState = 0;
        private static bool IsAmdCpu()
        {
            if (cpuVendorState != 0) { return cpuVendorState == 1; }

            bool amd = false;
            try
            {
                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(
                           "SELECT Manufacturer FROM Win32_Processor"))
                using (ManagementObjectCollection rows = searcher.Get())
                {
                    foreach (ManagementObject row in rows)
                    {
                        object raw = row["Manufacturer"];
                        if (raw == null) { continue; }
                        string text = Convert.ToString(raw, CultureInfo.InvariantCulture);
                        if (text.IndexOf("AMD", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            text.IndexOf("AuthenticAMD", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            amd = true;
                            break;
                        }
                    }
                }
            }
            catch { }

            cpuVendorState = amd ? 1 : 2;
            return amd;
        }

        // Reads the sensor log of the AMD video driver once for this cycle.
        // Both the processor and the graphics reading use the same snapshot.
        public static void RefreshAdl()
        {
            Adl.Refresh();
        }

        // The last CPU reading came directly from the AMD driver. Such a
        // reading does not need the "wait for a second sample" guard that the
        // firmware thermal zone needs when it suddenly drops.
        private static bool lastCpuDirect = false;
        public static bool CpuReadingIsDirect
        {
            get { return lastCpuDirect; }
        }

        // The temperature of the system. There are two Windows ways to read it:
        //   1. Win32_PerfFormattedData_Counters_ThermalZoneInformation
        //   2. MSAcpi_ThermalZoneTemperature (root\wmi)
        // The counter is the primary source: it is fast, it needs no
        // administrator rights and the kernel keeps it up to date. The WMI
        // class needs administrator rights and on some laptops it freezes on
        // an old value, so it is only used when the counter is missing.
        //
        // On an AMD APU the firmware thermal zone can be a useless number
        // (for example 20 C at full load). The ADL sensor log of the AMD
        // display driver contains the real processor temperature, so it is
        // used first for an AMD processor.
        public static List<Reading> GetThermalZone()
        {
            List<Reading> result = new List<Reading>();
            lastCpuDirect = false;

            if (IsAmdCpu())
            {
                double direct;
                if (Adl.TryGetCpuTemperature(out direct))
                {
                    lastCpuDirect = true;
                    result.Add(new Reading("CPU", direct));
                    return result;
                }
            }

            bool counterAnswers = false;
            try
            {
                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(
                           "SELECT Name, HighPrecisionTemperature FROM Win32_PerfFormattedData_Counters_ThermalZoneInformation"))
                using (ManagementObjectCollection rows = searcher.Get())
                {
                    foreach (ManagementObject row in rows)
                    {
                        counterAnswers = true;
                        object raw = row["HighPrecisionTemperature"];
                        if (raw == null) { continue; }
                        double kelvin = Convert.ToDouble(raw, CultureInfo.InvariantCulture);
                        double celsius = Math.Round((kelvin / 10.0) - 273.15, 1);
                        // a real temperature of a running laptop is between
                        // 25 and 120 C; the counter sometimes gives a lower
                        // number for a few seconds and then it is ignored
                        if (celsius < MinCpuCelsius || celsius > 120) { continue; }
                        result.Add(new Reading(Convert.ToString(row["Name"], CultureInfo.InvariantCulture), celsius));
                    }
                }
            }
            catch { }

            if (result.Count > 0) { return result; }
            // The counter answers, but its number is not real at the moment.
            // Asking the old WMI class now would only waste time - it is a
            // fallback for the computers where the counter is missing.
            if (counterAnswers) { return result; }

            // the WMI class as a fallback
            try
            {
                ManagementScope wmiScope = new ManagementScope(@"\\.\root\wmi");
                wmiScope.Connect();
                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(
                           wmiScope, new ObjectQuery("SELECT InstanceName, CurrentTemperature FROM MSAcpi_ThermalZoneTemperature")))
                using (ManagementObjectCollection rows = searcher.Get())
                {
                    foreach (ManagementObject row in rows)
                    {
                        object raw = row["CurrentTemperature"];
                        if (raw == null) { continue; }
                        double tenths = Convert.ToDouble(raw, CultureInfo.InvariantCulture);
                        double celsius = Math.Round((tenths / 10.0) - 273.15, 1);
                        if (celsius < MinCpuCelsius || celsius > 120) { continue; }
                        result.Add(new Reading(Convert.ToString(row["InstanceName"], CultureInfo.InvariantCulture), celsius));
                    }
                }
            }
            catch { }

            return result;
        }

        // The temperature of the disk.
        //
        // The Storage module of Windows reads the SMART data of the disk -
        // the temperature, the wear and the number of the errors. Windows does
        // not publish the temperature of the disk anywhere else, and the data
        // is only there with administrator rights.
        //
        // The counters are not reachable directly: they hang under the
        // physical disk, and only the way through that relation gives them.
        public static List<Reading> GetDiskTemperature()
        {
            List<Reading> result = new List<Reading>();
            try
            {
                ManagementScope scope = new ManagementScope(@"\\.\root\Microsoft\Windows\Storage");
                scope.Connect();

                using (ManagementObjectSearcher disks = new ManagementObjectSearcher(
                           scope, new ObjectQuery("SELECT * FROM MSFT_PhysicalDisk")))
                using (ManagementObjectCollection diskRows = disks.Get())
                {
                    foreach (ManagementObject disk in diskRows)
                    {
                        string name = "";
                        object rawName = disk["FriendlyName"];
                        if (rawName != null) { name = Convert.ToString(rawName, CultureInfo.InvariantCulture); }

                        // A USB flash drive is not the internal SSD. Its
                        // reliability counter may report 0 C, and when it is
                        // enumerated before the SSD, it used to hide the real
                        // disk temperature.
                        object rawBus = disk["BusType"];
                        int busType = -1;
                        if (rawBus != null)
                        {
                            try { busType = Convert.ToInt32(rawBus, CultureInfo.InvariantCulture); }
                            catch { }
                        }
                        if (busType == 7) { continue; }

                        double temperature = 0;
                        bool found = false;
                        try
                        {
                            // The counters are reachable through the relation
                            // "MSFT_DiskToStorageReliabilityCounter".
                            using (ManagementObjectCollection links = disk.GetRelated("MSFT_DiskToStorageReliabilityCounter"))
                            {
                                foreach (ManagementObject link in links)
                                {
                                    using (ManagementObjectCollection counters = link.GetRelated("MSFT_StorageReliabilityCounter"))
                                    {
                                        foreach (ManagementObject counter in counters)
                                        {
                                            object rawTemp = counter["Temperature"];
                                            if (rawTemp == null) { continue; }
                                            temperature = Convert.ToDouble(rawTemp, CultureInfo.InvariantCulture);
                                            found = true;
                                            break;
                                        }
                                    }
                                    if (found) { break; }
                                }
                            }
                        }
                        catch { }

                        if (!found)
                        {
                            // Some drivers answer the relation directly.
                            try
                            {
                                using (ManagementObjectCollection counters = disk.GetRelated("MSFT_StorageReliabilityCounter"))
                                {
                                    foreach (ManagementObject counter in counters)
                                    {
                                        object rawTemp = counter["Temperature"];
                                        if (rawTemp == null) { continue; }
                                        temperature = Convert.ToDouble(rawTemp, CultureInfo.InvariantCulture);
                                        found = true;
                                        break;
                                    }
                                }
                            }
                            catch { }
                        }

                        if (found && temperature > 0 && temperature < 100)
                        {
                            result.Add(new Reading(name, temperature));
                        }
                    }
                }
            }
            catch { }

            return result;
        }

        // The names of the video cards. They do not change while the computer
        // is running, so they are read only once.
        public static string[] GetCardNames()
        {
            if (cardsRead) { return cardNames; }
            List<string> names = new List<string>();
            try
            {
                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(
                           "SELECT Name FROM Win32_VideoController"))
                using (ManagementObjectCollection rows = searcher.Get())
                {
                    foreach (ManagementObject row in rows)
                    {
                        object raw = row["Name"];
                        if (raw == null) { continue; }
                        string name = Convert.ToString(raw, CultureInfo.InvariantCulture);
                        if (name.Length > 0) { names.Add(name); }
                    }
                }
            }
            catch { }
            cardNames = names.ToArray();
            cardsRead = true;
            hasAmdCard = false;
            foreach (string name in cardNames)
            {
                if (name.IndexOf("amd", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf("radeon", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    hasAmdCard = true;
                    break;
                }
            }
            return cardNames;
        }

        // The file of a driver tool. The driver store is searched as well:
        // with the modern drivers the file lies there and not in the system
        // folder.
        private static string FindToolFile(string name)
        {
            if (toolFiles.ContainsKey(name)) { return toolFiles[name]; }

            string found = null;
            string win = Environment.GetEnvironmentVariable("SystemRoot");
            List<string> paths = new List<string>();
            if (!string.IsNullOrEmpty(win)) { paths.Add(Path.Combine(win, "System32", name)); }
            string pf = Environment.GetEnvironmentVariable("ProgramFiles");
            if (!string.IsNullOrEmpty(pf)) { paths.Add(Path.Combine(pf, "NVIDIA Corporation", "NVSMI", name)); }
            string pf86 = Environment.GetEnvironmentVariable("ProgramFiles(x86)");
            if (!string.IsNullOrEmpty(pf86)) { paths.Add(Path.Combine(pf86, "NVIDIA Corporation", "NVSMI", name)); }
            foreach (string p in paths)
            {
                try { if (File.Exists(p)) { found = p; break; } } catch { }
            }
            if (found == null && !string.IsNullOrEmpty(win))
            {
                try
                {
                    string store = Path.Combine(win, "System32", "DriverStore", "FileRepository");
                    if (Directory.Exists(store))
                    {
                        foreach (string d in Directory.GetDirectories(store))
                        {
                            string low = Path.GetFileName(d).ToLowerInvariant();
                            if (!low.StartsWith("nv") && !low.StartsWith("amd")) { continue; }
                            string p = Path.Combine(d, name);
                            if (File.Exists(p)) { found = p; break; }
                        }
                    }
                }
                catch { }
            }

            toolFiles[name] = found;
            return found;
        }

        // A tool of the driver is started without a window and with a time
        // limit, so a hanging tool cannot block the tray.
        private static string InvokeTool(string path, string[] args, int timeoutMs)
        {
            string output = "";
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = path;
                psi.Arguments = JoinArguments(args);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.WindowStyle = ProcessWindowStyle.Hidden;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.RedirectStandardInput = true;

                using (Process proc = new Process())
                {
                    proc.StartInfo = psi;
                    proc.Start();
                    // the input is closed at once, so a tool that waits for an
                    // answer does not hang until the time limit
                    try { proc.StandardInput.Close(); } catch { }
                    // the output is read in the background: a tool that writes
                    // a lot would fill the buffer and block itself
                    StringBuilder sb = new StringBuilder();
                    System.Threading.Thread reader = new System.Threading.Thread(delegate()
                    {
                        try { sb.Append(proc.StandardOutput.ReadToEnd()); } catch { }
                    });
                    reader.IsBackground = true;
                    reader.Start();

                    if (!proc.WaitForExit(timeoutMs))
                    {
                        try { proc.Kill(); } catch { }
                        try { proc.WaitForExit(2000); } catch { }
                        return "";
                    }
                    reader.Join(3000);
                    output = sb.ToString();
                }
            }
            catch { }
            return output;
        }

        // Windows quotes the arguments with double quotes only - a single
        // quote would be passed to the program as a normal character.
        private static string JoinArguments(string[] args)
        {
            List<string> parts = new List<string>();
            foreach (string a in args)
            {
                if (a.IndexOf(' ') >= 0 || a.IndexOf('"') >= 0)
                {
                    parts.Add("\"" + a.Replace("\"", "\\\"") + "\"");
                }
                else { parts.Add(a); }
            }
            return string.Join(" ", parts.ToArray());
        }

        private static bool InitializeNvml()
        {
            if (nvmlState == 2) { return false; }
            if (nvmlState == 1) { return true; }
            try
            {
                string dll = FindToolFile("nvml.dll");
                if (dll == null) { nvmlState = 2; return false; }

                nvmlLib = NvmlBridge.LoadLibraryEx(dll, IntPtr.Zero, 8);
                if (nvmlLib == IntPtr.Zero) { nvmlState = 2; return false; }

                IntPtr pInit = NvmlBridge.GetProcAddress(nvmlLib, "nvmlInit_v2");
                if (pInit == IntPtr.Zero) { pInit = NvmlBridge.GetProcAddress(nvmlLib, "nvmlInit"); }
                IntPtr pCount = NvmlBridge.GetProcAddress(nvmlLib, "nvmlDeviceGetCount_v2");
                if (pCount == IntPtr.Zero) { pCount = NvmlBridge.GetProcAddress(nvmlLib, "nvmlDeviceGetCount"); }
                IntPtr pHandle = NvmlBridge.GetProcAddress(nvmlLib, "nvmlDeviceGetHandleByIndex_v2");
                if (pHandle == IntPtr.Zero) { pHandle = NvmlBridge.GetProcAddress(nvmlLib, "nvmlDeviceGetHandleByIndex"); }
                IntPtr pTemp = NvmlBridge.GetProcAddress(nvmlLib, "nvmlDeviceGetTemperature");
                IntPtr pName = NvmlBridge.GetProcAddress(nvmlLib, "nvmlDeviceGetName");
                if (pInit == IntPtr.Zero || pCount == IntPtr.Zero ||
                    pHandle == IntPtr.Zero || pTemp == IntPtr.Zero)
                {
                    nvmlState = 2;
                    return false;
                }

                nvmlInit = (NvmlInitFunc)Marshal.GetDelegateForFunctionPointer(pInit, typeof(NvmlInitFunc));
                nvmlGetCount = (NvmlGetCountFunc)Marshal.GetDelegateForFunctionPointer(pCount, typeof(NvmlGetCountFunc));
                nvmlGetHandle = (NvmlGetHandleFunc)Marshal.GetDelegateForFunctionPointer(pHandle, typeof(NvmlGetHandleFunc));
                nvmlGetTemp = (NvmlGetTempFunc)Marshal.GetDelegateForFunctionPointer(pTemp, typeof(NvmlGetTempFunc));
                if (pName != IntPtr.Zero)
                {
                    nvmlGetName = (NvmlGetNameFunc)Marshal.GetDelegateForFunctionPointer(pName, typeof(NvmlGetNameFunc));
                }
                IntPtr pShutdown = NvmlBridge.GetProcAddress(nvmlLib, "nvmlShutdown");
                if (pShutdown != IntPtr.Zero)
                {
                    nvmlShutdown = (NvmlShutdownFunc)Marshal.GetDelegateForFunctionPointer(pShutdown, typeof(NvmlShutdownFunc));
                }

                if (nvmlInit() != 0) { nvmlState = 2; return false; }
                nvmlState = 1;
                return true;
            }
            catch
            {
                nvmlState = 2;
                return false;
            }
        }

        private static List<Reading> GetNvml()
        {
            List<Reading> result = new List<Reading>();
            if (!InitializeNvml()) { return result; }
            try
            {
                uint count = 0;
                if (nvmlGetCount(out count) != 0) { return result; }
                for (int i = 0; i < (int)count; i++)
                {
                    IntPtr device = IntPtr.Zero;
                    if (nvmlGetHandle((uint)i, out device) != 0) { continue; }
                    uint temp = 0;
                    // 0 = the temperature of the chip itself
                    if (nvmlGetTemp(device, 0, out temp) != 0) { continue; }
                    int c = (int)temp;
                    if (c < 5 || c > 120) { continue; }
                    string name = "";
                    if (nvmlGetName != null)
                    {
                        try
                        {
                            byte[] buf = new byte[96];
                            if (nvmlGetName(device, buf, (uint)buf.Length) == 0)
                            {
                                string text = Encoding.ASCII.GetString(buf);
                                int z = text.IndexOf('\0');
                                if (z >= 0) { text = text.Substring(0, z); }
                                name = text.Trim();
                            }
                        }
                        catch { }
                    }
                    result.Add(new Reading(name, c));
                }
            }
            catch { }
            return result;
        }

        // The fallback for the NVIDIA cards: nvidia-smi.exe is a part of the
        // driver too and it prints the temperatures as a simple list.
        private static List<Reading> GetNvidiaSmi()
        {
            List<Reading> result = new List<Reading>();
            if (smiState == 2) { return result; }
            string exe = FindToolFile("nvidia-smi.exe");
            if (exe == null) { smiState = 2; return result; }

            string output = InvokeTool(exe, new string[] {
                "--query-gpu=name,temperature.gpu", "--format=csv,noheader,nounits" }, 5000);
            if (output.Length == 0) { smiState = 2; return result; }

            string[] lines = output.Split(new string[] { "\r\n", "\n" }, StringSplitOptions.None);
            foreach (string raw in lines)
            {
                string line = raw.Trim();
                if (line.Length == 0) { continue; }
                string[] parts = line.Split(',');
                if (parts.Length < 2) { continue; }
                string name = parts[0].Trim();
                int t;
                if (!int.TryParse(parts[parts.Length - 1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out t)) { continue; }
                if (t < 5 || t > 120) { continue; }
                result.Add(new Reading(name, t));
            }
            if (result.Count == 0) { smiState = 2; return result; }
            smiState = 1;
            return result;
        }

        // The fallback for the AMD cards: amd-smi.exe is a part of the driver.
        // On Windows it does not always answer, so it is tried only with
        // administrator rights (it starts a child process that asks for them).
        private static List<Reading> GetAmdSmi()
        {
            List<Reading> result = new List<Reading>();
            if (amdState == 2) { return result; }
            if (!amdAllowed) { return result; }
            // no AMD card - the tool is not even looked for
            GetCardNames();
            if (!hasAmdCard) { return result; }
            string exe = FindToolFile("amd-smi.exe");
            if (exe == null) { amdState = 2; return result; }

            string output = InvokeTool(exe, new string[] { "metric", "-t" }, 8000);
            if (output.Length == 0) { amdState = 2; return result; }

            string text = output.Trim();
            int first = text.IndexOf('{');
            int last = text.LastIndexOf('}');
            if (first < 0 || last <= first) { amdState = 2; return result; }
            text = text.Substring(first, (last - first + 1));

            double t;
            if (!TryFindNumber(text, new string[] {
                    "temperature.edge.temperature", "temperature.hotspot.temperature",
                    "temperature.mem.temperature", "temperature.junction.temperature",
                    "temperature.temperature", "temperature", "edge.temperature" }, out t))
            {
                amdState = 2;
                return result;
            }
            if (t < 5 || t > 120) { amdState = 2; return result; }

            amdState = 1;
            result.Add(new Reading("AMD", t));
            return result;
        }

        // Looks for a number in the json of amd-smi. The json is not parsed
        // with a library, because the shape of the answer changes with every
        // version of the driver: the wanted number is simply looked for by
        // the path.
        private static bool TryFindNumber(string json, string[] paths, out double value)
        {
            value = 0;
            foreach (string path in paths)
            {
                string[] segments = path.Split('.');
                int pos = 0;
                bool ok = true;
                foreach (string segment in segments)
                {
                    string key = "\"" + segment + "\"";
                    int at = json.IndexOf(key, pos, StringComparison.Ordinal);
                    if (at < 0) { ok = false; break; }
                    int colon = json.IndexOf(':', at + key.Length);
                    if (colon < 0) { ok = false; break; }
                    pos = colon + 1;
                }
                if (!ok) { continue; }

                // the number starts after the colon
                int start = pos;
                while (start < json.Length && (json[start] == ' ' || json[start] == '"')) { start++; }
                int end = start;
                while (end < json.Length &&
                       (char.IsDigit(json[end]) || json[end] == '.' || json[end] == '-' || json[end] == '+')) { end++; }
                if (end <= start) { continue; }
                double parsed;
                if (double.TryParse(json.Substring(start, end - start), NumberStyles.Float,
                                    CultureInfo.InvariantCulture, out parsed))
                {
                    value = parsed;
                    return true;
                }
            }
            return false;
        }

        // All the cards that report a temperature.
        public static List<Reading> GetGpuTemperature()
        {
            List<Reading> result = GetNvml();
            if (result.Count > 0) { return result; }
            result = GetNvidiaSmi();
            if (result.Count > 0) { return result; }
            result = Adl.GetGpuTemperatures();
            if (result.Count > 0) { return result; }
            return GetAmdSmi();
        }

        // The card that is shown: the hottest one.
        public static Reading SelectHottest(List<Reading> list)
        {
            Reading best = null;
            if (list == null) { return null; }
            foreach (Reading g in list)
            {
                if (g == null) { continue; }
                if (best == null || g.Value > best.Value) { best = g; }
            }
            return best;
        }
    }
}
