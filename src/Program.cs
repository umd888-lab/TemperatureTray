namespace TemperatureTray
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Globalization;
    using System.IO;
    using System.Reflection;
    using System.Runtime.InteropServices;
    using System.Text;
    using System.Threading;
    using System.Windows.Forms;

    // The tray icon with the temperature of the CPU and the SSD.
    //
    // The icon shows the CPU temperature as digits. Hovering shows the CPU
    // and the SSD temperature, clicking opens the menu.
    //
    // Everything happens in this one process: the sensors are read in a
    // background thread, so the icon never freezes, and there is no server
    // and no port.
    //
    // The SMART data of the disk (the SSD temperature) is only readable with
    // administrator rights. The scheduled task starts the tray with them, so
    // no UAC prompt appears at logon. Started by hand, the tray raises itself
    // once - if that is refused, it still works and shows the CPU temperature
    // only.
    public static class Program
    {
        // The version of the program. It is taken from the file of the exe,
        // so that the window "About" and the properties of the file always
        // show the same number.
        public static string AppVersion
        {
            get
            {
                try
                {
                    Assembly asm = Assembly.GetExecutingAssembly();
                    AssemblyInformationalVersionAttribute info =
                        (AssemblyInformationalVersionAttribute)Attribute.GetCustomAttribute(
                            asm, typeof(AssemblyInformationalVersionAttribute));
                    if (info != null && !string.IsNullOrEmpty(info.InformationalVersion))
                    {
                        return info.InformationalVersion;
                    }
                    return asm.GetName().Version.ToString();
                }
                catch { return "1.9.0"; }
            }
        }
        public const string AppId = "Temperature.Monitor";

        // A second id for the tests: the shell groups the icons of the
        // notification area by this id, so two programs with the same id
        // share one icon.
        private static string appId = AppId;

        // The identity of the program: without it, Windows shows every
        // notification as "Windows PowerShell".
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SetCurrentProcessExplicitAppUserModelID(string appID);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyIcon(IntPtr hIcon);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindow(string className, string windowName);

        [DllImport("user32.dll")]
        private static extern uint GetDpiForWindow(IntPtr hwnd);

        [DllImport("user32.dll")]
        private static extern int GetSystemMetricsForDpi(int index, uint dpi);

        // The parts of the program.
        private static string root;
        // The folder of the data of the user: %LOCALAPPDATA%\TemperatureMonitor
        private static string dataRoot;
        private static Labels labels;
        private static Settings settings;
        private static NotifyIcon icon;
        private static ContextMenuStrip menu;

        // The switch --replace: the tray that is already running is stopped
        // and this one takes its place.
        private static bool replace;

        // the readings of the sensors - the collector thread writes them, the
        // user interface reads them
        private static readonly object cacheLock = new object();
        private static double? cpuValue = null;
        // A sudden drop of the CPU temperature that waits for one more
        // reading before it is believed: the thermal zone of Windows
        // sometimes gives a wrong low number for a few seconds.
        private static double? cpuPending = null;
        private static double? ssdValue = null;
        private static double? gpuValue = null;
        private static string gpuName = null;
        private static string[] gpuCards = new string[0];

        // the temperature line over a fullscreen game (it is created only
        // when it is really needed)
        private static GameOverlay gameOverlay = null;
        private static FpsMonitor fpsMonitor = null;
        private static int fpsLoggedPid = 0;

        // Update checking. The network work runs on a background thread; this
        // invisible control brings the result back to the UI thread.
        private static Control uiInvoker = null;
        private static DateTime nextUpdateCheckUtc = DateTime.MinValue;
        private static bool updateCheckRunning = false;
        private static bool updatePromptOpen = false;
        private static bool updateInstallRunning = false;
        private static UpdateService.UpdateCheckResult pendingAutoUpdate = null;

        // the icon of the notification area
        private static int dpi = 96;
        private static int iconSize = 16;
        private static int[] iconSizes = new int[] { 16, 20, 24, 32 };
        private static string iconKey = null;
        private static bool ownIcon = false;

        // the state of the autostart
        private static bool autostartEnabled = false;
        private static bool autostartKnown = false;
        // the handler of the left click of the icon is added only once (the
        // menu is built again when the language is changed)
        private static bool mouseClickBound = false;

        // the state of the overheat warning
        private static readonly Dictionary<string, OverheatState> overheat = new Dictionary<string, OverheatState>();
        private static readonly Dictionary<string, NotifyState> notified = new Dictionary<string, NotifyState>();

        // the log
        private static bool hadData = false;
        private static int? lastCpu = null;
        private static int? lastSsd = null;
        private static int? lastGpu = null;
        private static DateTime? lastLogTime = null;

        // the items of the menu
        private static ToolStripMenuItem itemStatus;
        private static ToolStripMenuItem itemSettings;
        private static ToolStripMenuItem itemStyle;
        private static ToolStripMenuItem itemUnit;
        private static ToolStripMenuItem itemCpuLimit;
        private static ToolStripMenuItem itemSsdLimit;
        private static ToolStripMenuItem itemGpuLimit;
        private static ToolStripMenuItem itemHold;
        private static ToolStripMenuItem itemAutostart;
        private static ToolStripMenuItem itemOverlay;
        private static ToolStripMenuItem itemUpdates;
        private static ToolStripMenuItem itemAutoUpdates;
        private static ToolStripMenuItem itemLanguage;
        private static ToolStripMenuItem itemHelp;
        private static ToolStripMenuItem itemAbout;

        // the state of one device for the overheat warning
        private class OverheatState
        {
            public DateTime? Since = null;
            public double Peak = 0;
            public DateTime? CriticalSince = null;
            public double CriticalPeak = 0;
        }

        // what was already shown for one device
        private class NotifyState
        {
            public DateTime? WarnTime = null;
            public DateTime? CritTime = null;
            public double CritValue = 0;
        }

        [STAThread]
        public static void Main(string[] args)
        {
            // The program tells Windows that it draws itself.
            //
            // This has to happen before the first window exists, so it is the
            // very first thing. Without it Windows draws the whole program in
            // the small size (96 pixels per inch) and stretches the finished
            // window afterwards: the letters get a coloured fringe and the
            // icons become soft.
            bool dpiAware = Dpi.Enable();

            root = GetFolder();
            // The data of the user belongs to the user: the program folder
            // can be read-only (C:\Program Files), the data folder can not.
            dataRoot = Paths.EnsureDataFolder();
            Log.Init(dataRoot);
            Log.Write("Tray starting, PID=" + ProcessId());
            Log.Write("Program folder: " + root);
            Log.Write("Data folder: " + dataRoot);
            MigrateOldData();

            // The switch --no-elevate starts the tray without administrator
            // rights. It is used for the tests and for the computers where
            // the user does not want to give the rights.
            bool noElevate = false;
            for (int i = 0; i < args.Length; i++)
            {
                if (string.Compare(args[i], "--no-elevate", StringComparison.OrdinalIgnoreCase) == 0)
                {
                    noElevate = true;
                }
                // The switch --replace takes the place of the tray that is
                // already running: the old process is stopped first.
                //
                // The scheduled task starts the program with this switch, so
                // that a new copy always replaces an old one - even when
                // the old one runs with administrator rights and can not be
                // stopped by hand.
                if (string.Compare(args[i], "--replace", StringComparison.OrdinalIgnoreCase) == 0)
                {
                    replace = true;
                }
                // The shell groups the icons of the notification area by the
                // application id. Two programs with the same id share one
                // icon, so the id can be changed for the tests.
                if (args[i].StartsWith("--appid=", StringComparison.OrdinalIgnoreCase))
                {
                    appId = args[i].Substring(8);
                }
                // The switch --make-icon writes the icon of the program file
                // and stops. It is used while the program is built: the icon
                // is put into the exe afterwards, so that the program has a
                // sharp icon in every size.
                if (args[i].StartsWith("--make-icon=", StringComparison.OrdinalIgnoreCase))
                {
                    MakeIconFile(args[i].Substring(12));
                    return;
                }
            }
            Log.Write("DPI aware: " + (dpiAware ? "yes" : "no"));

            // --- administrator rights ------------------------------------------------
            // The disk data is only readable as administrator. The scheduled
            // task already runs with those rights, so nothing happens there.
            // Started by hand, the tray raises itself once - and if the user
            // refuses, it keeps working with the CPU temperature only.
            if (!IsAdministrator() && !noElevate)
            {
                Log.Write("Not elevated - relaunching with RunAs");
                if (RelaunchElevated()) { return; }
                Log.Write("The elevation was refused - the SSD temperature stays empty");
            }
            else if (noElevate)
            {
                Log.Write("Started without administrator rights (--no-elevate)");
            }
            else
            {
                Log.Write("Running with administrator rights");
            }

            // The mutex is the lock of the program: only one tray at a time.
            //
            // It is opened with the ownership, so a fresh start gets it at
            // once. If it already exists, the program tries to take it: an
            // existing but free mutex is taken, a busy one means that
            // another tray is running.
            bool createdNew;
            Mutex mutex = new Mutex(true, "Local\\TemperatureTraySingleton", out createdNew);
            bool taken = createdNew;
            if (!taken)
            {
                try
                {
                    taken = mutex.WaitOne(0);
                }
                catch (AbandonedMutexException)
                {
                    // the previous owner died without leaving the mutex: it
                    // belongs to this thread now
                    taken = true;
                }
            }

            if (!taken)
            {
                // Another tray is running. It is only replaced when the
                // program itself was updated: the file of the program is
                // then newer than the start of the running process, so the
                // running one is an old version.
                //
                // This is the only way to replace a tray that runs with
                // administrator rights from a normal session: the new copy
                // is started by the scheduled task, so it has the rights to
                // stop the old one.
                string reason = null;
                if (replace)
                {
                    reason = "the switch --replace";
                }
                else
                {
                    string older = RunningTrayIsOlder();
                    if (older != null) { reason = older; }
                }

                if (reason != null)
                {
                    Log.Write("Replacing the running tray: " + reason);
                    StopRunningTray();
                    // The old process needs a moment to leave the mutex.
                    for (int attempt = 0; attempt < 40; attempt++)
                    {
                        Thread.Sleep(250);
                        try
                        {
                            taken = mutex.WaitOne(0);
                        }
                        catch (AbandonedMutexException)
                        {
                            taken = true;
                        }
                        if (taken) { break; }
                    }
                }
            }

            if (!taken)
            {
                mutex.Dispose();
                Log.Write("Another tray is already running - exiting");
                return;
            }
            using (mutex)
            {
                try
                {
                    WritePidFile();
                    Run();
                }
                catch (Exception ex)
                {
                    Log.Write("ERROR: " + ex.Message);
                }
                finally
                {
                    RemovePidFile();
                    try { mutex.ReleaseMutex(); } catch { }
                }
            }
        }

        // The trays that are running.
        //
        // The name of the process is the name of the program file, so every
        // copy of the program is found - no matter in which folder it was
        // installed. The pid file is not enough for that: it lives in the
        // folder of the copy that wrote it, so a copy in another folder
        // would not be found.
        private static System.Diagnostics.Process[] RunningTrays()
        {
            List<System.Diagnostics.Process> result = new List<System.Diagnostics.Process>();
            try
            {
                System.Diagnostics.Process[] all =
                    System.Diagnostics.Process.GetProcessesByName("TemperatureTray");
                int me = ProcessId();
                foreach (System.Diagnostics.Process p in all)
                {
                    try
                    {
                        if (p.Id == me) { continue; }
                        result.Add(p);
                    }
                    catch { }
                }
            }
            catch { }
            return result.ToArray();
        }

        // Checks whether the tray that is already running was started from
        // an older version of the program.
        //
        // The file of the program is compared with the moment the running
        // process was started: if the file was changed after that moment,
        // the running copy is an old one and has to be replaced.
        //
        // The text of the reason is returned, or null when the running tray
        // is up to date (or when it can not be checked).
        private static string RunningTrayIsOlder()
        {
            try
            {
                string exe = Assembly.GetEntryAssembly().Location;
                DateTime changed = File.GetLastWriteTime(exe);

                System.Diagnostics.Process[] all = RunningTrays();
                foreach (System.Diagnostics.Process old in all)
                {
                    try
                    {
                        DateTime started = old.StartTime;
                        if (changed > started.AddSeconds(2))
                        {
                            return "the running tray was started from an older version of the program";
                        }
                    }
                    catch { }
                    finally { try { old.Dispose(); } catch { } }
                }
            }
            catch { }
            return null;
        }

        // Stops the tray that is already running, so that this one can take
        // its place.
        //
        // Every copy of the program is stopped, no matter in which folder it
        // was installed: the new copy replaces the old one wherever it is.
        private static void StopRunningTray()
        {
            System.Diagnostics.Process[] all = RunningTrays();
            if (all.Length == 0)
            {
                Log.Write("There is no other tray to stop");
                return;
            }

            foreach (System.Diagnostics.Process old in all)
            {
                try
                {
                    int procId = old.Id;
                    Log.Write("Stopping the running tray, PID=" + procId);
                    try
                    {
                        old.Kill();
                        old.WaitForExit(5000);
                        Log.Write("The old tray was stopped");
                    }
                    catch (Exception ex)
                    {
                        Log.Write("The old tray could not be stopped: " + ex.Message);
                    }
                }
                catch { }
                finally { try { old.Dispose(); } catch { } }
            }
        }

        // Writes the icon of the program file with every size Windows asks
        // for. The build puts this file into the exe, so the program has a
        // sharp icon in the list of files and in the large view.
        private static void MakeIconFile(string path)
        {
            try
            {
                int[] sizes = new int[] { 16, 20, 24, 32, 40, 48, 64, 96, 128, 256 };
                File.WriteAllBytes(path, TempIcon.BuildAppBytes(sizes));
                Log.Write("The icon file was written: " + path);
            }
            catch (Exception ex)
            {
                Log.Write("The icon file could not be written: " + ex.Message);
            }
        }

        // The pid is published in a file, so that the helper scripts can
        // find the tray even when the command line of an elevated process
        // is not readable from the current session.
        private static void WritePidFile()
        {
            try
            {
                File.WriteAllText(Paths.DataFile("sensor-tray.pid"),
                    ProcessId().ToString(CultureInfo.InvariantCulture), Encoding.ASCII);
            }
            catch { }
        }

        private static void RemovePidFile()
        {
            try
            {
                string path = Paths.DataFile("sensor-tray.pid");
                // only the own file is removed: another installation may
                // have written it in the meantime
                string text = File.ReadAllText(path, Encoding.ASCII).Trim();
                int procId = 0;
                if (int.TryParse(text, out procId) && procId == ProcessId())
                {
                    File.Delete(path);
                }
            }
            catch { }
        }

        // The folder of the program: the folder of the file, not the working
        // directory - the program is started from different places.
        private static string GetFolder()
        {
            return Paths.ProgramFolder();
        }

        // The old versions kept the settings, the log and the icon of the
        // notification area in the folder of the program. Now they belong to
        // the user, in his own folder. On the first start the files are moved
        // there, so that the settings of the user are not lost.
        private static void MigrateOldData()
        {
            if (string.IsNullOrEmpty(root) || string.IsNullOrEmpty(dataRoot)) { return; }
            if (Paths.Normalize(root).Equals(Paths.Normalize(dataRoot), StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
            string[] names = new string[] { "settings.json", "sensor.ico", "sensor-tray.log", "sensor-tray.pid" };
            foreach (string name in names)
            {
                try
                {
                    string oldPath = Path.Combine(root, name);
                    string newPath = Path.Combine(dataRoot, name);
                    if (!File.Exists(oldPath)) { continue; }
                    if (File.Exists(newPath))
                    {
                        // the new file is newer - the old one is not needed
                        continue;
                    }
                    File.Copy(oldPath, newPath, true);
                    Log.Write("The old file was moved to the data folder: " + name);
                }
                catch (Exception ex)
                {
                    Log.Write("The old file could not be moved: " + name + " - " + ex.Message);
                }
            }
        }

        private static int ProcessId()
        {
            try { return System.Diagnostics.Process.GetCurrentProcess().Id; }
            catch { return 0; }
        }

        public static bool IsAdministrator()
        {
            try
            {
                System.Security.Principal.WindowsIdentity id = System.Security.Principal.WindowsIdentity.GetCurrent();
                System.Security.Principal.WindowsPrincipal principal =
                    new System.Security.Principal.WindowsPrincipal(id);
                return principal.IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
            }
            catch { return false; }
        }

        // Starts the program again with administrator rights. The program
        // itself is a window application, so no console window appears.
        private static bool RelaunchElevated()
        {
            try
            {
                string exe = Assembly.GetEntryAssembly().Location;
                System.Diagnostics.ProcessStartInfo psi = new System.Diagnostics.ProcessStartInfo();
                psi.FileName = exe;
                psi.Verb = "runas";
                psi.UseShellExecute = true;
                // The switches are passed on, so that the copy with the
                // rights does the same as the one that started it.
                List<string> pass = new List<string>();
                if (replace) { pass.Add("--replace"); }
                if (!string.IsNullOrEmpty(appId) && appId != AppId)
                {
                    pass.Add("--appid=" + appId);
                }
                if (pass.Count > 0)
                {
                    psi.Arguments = string.Join(" ", pass.ToArray());
                }
                System.Diagnostics.Process.Start(psi);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static void Run()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            settings = new Settings(dataRoot);
            labels = new Labels(root, settings.Language);

            // The scaling of the display is read from the notification area:
            // that is the place where the icon of the program is shown.
            Dpi.Detect();
            dpi = Dpi.Value;
            iconSize = Dpi.TrayIconSize();
            Log.Write("Display scaling: " + dpi + " %, notification area icon: " + iconSize + " x " + iconSize + " px");

            // The repair of the autostart task: it has to start the program
            // with the switch --replace, so that a new copy takes the place
            // of an old one. Only the copy with administrator rights can
            // write the task, so the repair is done in the background and
            // only when the rights are there.
            if (IsAdministrator())
            {
                string exePath = null;
                try { exePath = Assembly.GetEntryAssembly().Location; } catch { }
                if (!string.IsNullOrEmpty(exePath))
                {
                    Thread repair = new Thread(new ThreadStart(delegate()
                    {
                        try { Autostart.EnsureReplaceArgument(exePath); } catch { }
                    }));
                    repair.IsBackground = true;
                    repair.Start();
                }
            }

            // The pictures of the menu are drawn in the size they are shown:
            // 16 pixels at 100 %, 20 at 125 %, 24 at 150 %, 32 at 200 %.
            FluentIcons.Configure(Dpi.Px(16));

            // The file with the icon of the program holds every size the
            // shell could ask for, so that the icon is sharp everywhere.
            List<int> sizes = new List<int>();
            sizes.Add(16); sizes.Add(20); sizes.Add(24); sizes.Add(32);
            sizes.Add(40); sizes.Add(48); sizes.Add(64);
            sizes.Add(iconSize);
            sizes.Sort();
            List<int> unique = new List<int>();
            foreach (int s in sizes) { if (!unique.Contains(s)) { unique.Add(s); } }
            iconSizes = unique.ToArray();

            // The identity of the program: without it, Windows shows every
            // notification under the name of the program.
            //
            // This has to happen BEFORE the icon of the notification area is
            // created. If the icon is there first, the shell keeps the old
            // identity of the window and puts the name of the program in
            // front of the text of the tooltip ("Temperature - CPU 40 C").
            string icoPath = Paths.DataFile("sensor.ico");
            try
            {
                File.WriteAllBytes(icoPath, TempIcon.BuildNotificationBytes(iconSizes, settings.IconStyle));

                // The name of the program is written into the registry, so
                // that the notifications of the program show it instead of
                // the name of the file.
                try
                {
                    Microsoft.Win32.RegistryKey idKey =
                        Microsoft.Win32.Registry.CurrentUser.CreateSubKey(
                            "Software\\Classes\\AppUserModelId\\" + appId);
                    if (idKey != null)
                    {
                        idKey.SetValue("DisplayName", labels["appName"]);
                        idKey.SetValue("IconUri", icoPath);
                        idKey.Close();
                    }
                }
                catch { }

                SetCurrentProcessExplicitAppUserModelID(appId);
                Log.Write("AppUserModelID set: " + appId);
            }
            catch (Exception ex)
            {
                Log.Write("AppUserModelID failed: " + ex.Message);
            }

            // The icon of the notification area.
            // Without Visible = true the icon stays invisible: Windows Forms
            // does not show it by itself.
            icon = new NotifyIcon();
            icon.Text = "Temp";
            icon.Visible = true;

            BuildMenu();

            // A previous copy may have been stopped while it was counting
            // frames; its ETW session must not stay in the system.
            FpsMonitor.ClearStaleSession();

            // The invisible control is the way a background thread returns
            // the result of an update check to the UI thread.
            uiInvoker = new Control();
            try { uiInvoker.CreateControl(); } catch { }
            nextUpdateCheckUtc = DateTime.UtcNow.AddSeconds(15);

            // The readings of the sensors are collected in a background
            // thread, so the icon never freezes.
            Thread collector = new Thread(new ThreadStart(CollectorLoop));
            collector.IsBackground = true;
            collector.Start();

            // The icon is repainted every second: the readings come from the
            // cache.
            System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
            timer.Interval = 1000;
            timer.Tick += delegate { UpdateIcons(false); UpdateOverlay(); UpdateTimerTick(); };
            timer.Start();

            UpdateIcons(true);
            UpdateOverlay();
            PromoteIcon();

            Application.Run();
            StopFpsMonitor();
            if (uiInvoker != null)
            {
                try { uiInvoker.Dispose(); } catch { }
                uiInvoker = null;
            }
        }

        // The menu of the tray.
        private static void BuildMenu()
        {
            menu = new ContextMenuStrip();
            // The Fluent look: a light surface, rounded corners, thin
            // separators, simple line icons and a quiet blue highlight.
            FluentMenu.Apply(menu);

            // --- status line --------------------------------------------------------
            // The current readings are the first thing the user wants to know.
            // The item is not clickable - it only shows the state.
            //
            // A disabled ToolStripMenuItem is used instead of a ToolStripLabel:
            // a label is centred by Windows Forms, and its picture would
            // stand in the middle of the menu, not in the column of the icons
            // of the other items. A menu item takes part in the usual layout,
            // so the circle stands exactly in that column.
            itemStatus = new ToolStripMenuItem();
            itemStatus.Name = "status";
            FluentMenu.SetItemImage(itemStatus, FluentIcons.Ring(Color.FromArgb(16, 124, 16)));
            itemStatus.Font = new Font("Segoe UI", 9F, FontStyle.Bold);
            itemStatus.ForeColor = Color.FromArgb(31, 31, 31);
            itemStatus.Enabled = false;
            itemStatus.AutoToolTip = false;
            menu.Items.Add(itemStatus);
            // ToolStripItemCollection has no Add(string): a separator must be
            // a real ToolStripSeparator object, otherwise the line silently
            // does not appear
            menu.Items.Add(new ToolStripSeparator());

            // --- settings submenu ----------------------------------------------------
            itemSettings = new ToolStripMenuItem(labels["settings"]);
            FluentMenu.SetItemImage(itemSettings, FluentIcons.Gear());

            // the appearance of the icon
            itemStyle = new ToolStripMenuItem(labels["iconStyle"]);
            string[] styleOrder = new string[] { "large", "square", "tile" };
            foreach (string key in styleOrder)
            {
                string styleName = labels["style" + char.ToUpperInvariant(key[0]) + key.Substring(1)];
                ToolStripMenuItem item = new ToolStripMenuItem(styleName);
                item.Tag = key;
                item.Checked = (settings.IconStyle == key);
                Bitmap preview = MakeStylePreview(key);
                if (preview != null)
                {
                    // The preview gets a column of its own on the left, so
                    // that the check mark of the chosen style does not cover
                    // it.
                    FluentMenu.SetItemImageWithColumn(item, preview);
                }
                else
                {
                    FluentMenu.SetItemImage(item, FluentIcons.Screen());
                }
                string chosen = key;
                item.Click += delegate
                {
                    SetIconStyle(chosen);
                };
                itemStyle.DropDownItems.Add(item);
            }
            itemSettings.DropDownItems.Add(itemStyle);

            // the unit of the temperatures: Celsius or Fahrenheit
            itemUnit = new ToolStripMenuItem(labels["temperatureUnit"]);
            FluentMenu.SetItemImage(itemUnit, FluentIcons.Thermometer());
            string[] unitCodes = new string[] { TemperatureUnits.Celsius, TemperatureUnits.Fahrenheit };
            for (int i = 0; i < unitCodes.Length; i++)
            {
                string code = unitCodes[i];
                string name = code == TemperatureUnits.Celsius ? labels["unitCelsius"] : labels["unitFahrenheit"];
                ToolStripMenuItem item = new ToolStripMenuItem(name);
                item.Tag = code;
                item.Checked = (settings.TemperatureUnit == code);
                FluentMenu.SetItemImage(item, FluentIcons.Thermometer());
                string chosen = code;
                item.Click += delegate { SetTemperatureUnit(chosen); };
                itemUnit.DropDownItems.Add(item);
            }
            itemSettings.DropDownItems.Add(itemUnit);

            // The groups of the settings are separated by thin lines: the
            // look, the warning, the autostart.
            itemSettings.DropDownItems.Add(new ToolStripSeparator());

            // the thresholds - the current value is part of the text of the item
            itemCpuLimit = new ToolStripMenuItem(labels["cpuLimit"]);
            FluentMenu.SetItemImage(itemCpuLimit, FluentIcons.Thermometer());
            itemSsdLimit = new ToolStripMenuItem(labels["ssdLimit"]);
            FluentMenu.SetItemImage(itemSsdLimit, FluentIcons.Thermometer());
            // The GPU threshold is only useful when the card reports a
            // temperature, so the item is hidden until a sensor is found.
            // "Available" is used and not "Visible": an item of a drop-down
            // menu only gets its visible flag when the menu is shown the
            // first time, so the flag of a hidden item would stay false and
            // the item would never appear.
            itemGpuLimit = new ToolStripMenuItem(labels["gpuLimit"]);
            FluentMenu.SetItemImage(itemGpuLimit, FluentIcons.Thermometer());
            itemGpuLimit.Available = false;

            itemCpuLimit.Click += delegate { AskThreshold("cpu"); };
            itemSsdLimit.Click += delegate { AskThreshold("ssd"); };
            itemGpuLimit.Click += delegate { AskThreshold("gpu"); };

            // how long the temperature has to stay over the threshold
            itemHold = new ToolStripMenuItem(labels["holdTime"]);
            FluentMenu.SetItemImage(itemHold, FluentIcons.Clock());
            int[] holdValues = new int[] { 0, 30, 60, 120, 300 };
            string[] holdTexts = new string[] {
                labels["holdInstant"], labels["hold30"], labels["hold60"],
                labels["hold120"], labels["hold300"] };
            for (int i = 0; i < holdValues.Length; i++)
            {
                ToolStripMenuItem item = new ToolStripMenuItem(holdTexts[i]);
                item.Tag = holdValues[i];
                item.Checked = (settings.HoldSeconds == holdValues[i]);
                // The column on the left stays empty, so that the check mark
                // of the chosen time does not cover anything.
                FluentMenu.SetItemImage(item, FluentIcons.Clock());
                int seconds = holdValues[i];
                item.Click += delegate
                {
                    settings.HoldSeconds = seconds;
                    settings.Save();
                    Log.Write("Overheat hold time set to " + seconds + " s");
                    overheat.Clear();
                    notified.Clear();
                    UpdateMenuState();
                    icon.Text = labels["limitSaved"];
                };
                itemHold.DropDownItems.Add(item);
            }
            itemSettings.DropDownItems.Add(itemHold);

            // the thresholds themselves
            itemSettings.DropDownItems.Add(itemCpuLimit);
            itemSettings.DropDownItems.Add(itemSsdLimit);
            itemSettings.DropDownItems.Add(itemGpuLimit);
            itemSettings.DropDownItems.Add(new ToolStripSeparator());

            // autostart: the tray starts with Windows
            itemAutostart = new ToolStripMenuItem(labels["autostart"]);
            // The column on the left stays empty, so that the check mark
            // does not cover the picture.
            FluentMenu.SetItemImage(itemAutostart, FluentIcons.Autostart());
            itemAutostart.Click += OnAutostart;
            itemSettings.DropDownItems.Add(itemAutostart);

            // the temperature line over a fullscreen game
            itemOverlay = new ToolStripMenuItem(labels["overlayMenu"]);
            FluentMenu.SetItemImage(itemOverlay, FluentIcons.Screen());
            itemOverlay.Click += OnOverlayToggle;
            itemSettings.DropDownItems.Add(itemOverlay);

            // the daily check of GitHub Releases for a newer version
            itemAutoUpdates = new ToolStripMenuItem(labels["updateAuto"]);
            FluentMenu.SetItemImage(itemAutoUpdates, FluentIcons.Globe());
            itemAutoUpdates.Click += OnAutoUpdateToggle;
            itemSettings.DropDownItems.Add(itemAutoUpdates);

            // the language of the interface: English, Russian or Chinese
            itemSettings.DropDownItems.Add(new ToolStripSeparator());
            itemLanguage = new ToolStripMenuItem(labels["languageMenu"]);
            FluentMenu.SetItemImage(itemLanguage, FluentIcons.Globe());
            string[] langCodes = new string[] { "en", "ru", "zh" };
            for (int i = 0; i < langCodes.Length; i++)
            {
                string code = langCodes[i];
                string name;
                if (code == "ru") { name = labels["langRussian"]; }
                else if (code == "zh") { name = labels["langChinese"]; }
                else { name = labels["langEnglish"]; }
                ToolStripMenuItem item = new ToolStripMenuItem(name);
                item.Tag = code;
                item.Checked = (settings.Language == code);
                FluentMenu.SetItemImage(item, FluentIcons.Globe());
                string chosen = code;
                item.Click += delegate { SetLanguage(chosen); };
                itemLanguage.DropDownItems.Add(item);
            }
            itemSettings.DropDownItems.Add(itemLanguage);

            menu.Items.Add(itemSettings);

            itemUpdates = new ToolStripMenuItem(labels["updateMenu"]);
            FluentMenu.SetItemImage(itemUpdates, FluentIcons.Globe());
            itemUpdates.Click += OnCheckUpdates;
            menu.Items.Add(itemUpdates);

            itemHelp = new ToolStripMenuItem(labels["help"]);
            FluentMenu.SetItemImage(itemHelp, FluentIcons.Document());
            itemHelp.Click += OnHelp;
            menu.Items.Add(itemHelp);

            itemAbout = new ToolStripMenuItem(labels["about"]);
            FluentMenu.SetItemImage(itemAbout, FluentIcons.Info());
            itemAbout.Click += OnAbout;
            menu.Items.Add(itemAbout);

            ToolStripMenuItem itemExit = new ToolStripMenuItem(labels["exit"]);
            FluentMenu.SetItemImage(itemExit, FluentIcons.Exit());
            itemExit.Click += delegate { Application.Exit(); };
            menu.Items.Add(itemExit);

            // The look of every submenu.
            FluentMenu.ApplyAll(menu);

            // Every item gets a name for the screen readers.
            SetAccessibleNames(menu);

            icon.ContextMenuStrip = menu;
            if (!mouseClickBound)
            {
                mouseClickBound = true;
                icon.MouseClick += delegate(object sender, MouseEventArgs e)
                {
                    // A left click does not open the menu on its own (Windows
                    // shows it only on a right click), so it is opened here.
                    // The handler is added once: the menu is rebuilt when the
                    // language is changed.
                    if (e.Button == MouseButtons.Left)
                    {
                        menu.Show(Cursor.Position);
                    }
                };
            }
        }

        // The switch of the language. The texts are read from labels.en.json
        // (English), labels.json (Russian) or labels.zh.json (Chinese); the
        // menu is built again in the chosen language.
        private static void SetLanguage(string code)
        {
            if (!Languages.IsValid(code)) { return; }
            if (settings.Language == code) { UpdateMenuState(); return; }
            settings.Language = code;
            settings.Save();
            labels = new Labels(root, code);
            Log.Write("Language set to " + code);
            BuildMenu();
            UpdateMenuState();
            UpdateIcons(true);
            UpdateOverlay();
        }

        // The switch of the temperature unit. The readings and the thresholds
        // are shown in the chosen unit; inside the program they stay in
        // Celsius, so the overheat logic still compares the same numbers.
        private static void SetTemperatureUnit(string code)
        {
            if (!TemperatureUnits.IsValid(code)) { return; }
            if (settings.TemperatureUnit == code) { UpdateMenuState(); return; }
            settings.TemperatureUnit = code;
            settings.Save();
            Log.Write("Temperature unit set to " + code);
            UpdateMenuState();
            UpdateIcons(true);
            UpdateOverlay();
            icon.Text = labels["unitSaved"];
        }

        private static void SetAccessibleNames(ToolStrip strip)
        {
            foreach (ToolStripItem item in strip.Items)
            {
                if (item is ToolStripSeparator) { continue; }
                try { item.AccessibleName = labels.Plain(item.Text); } catch { }
                ToolStripDropDownItem dropdown = item as ToolStripDropDownItem;
                if (dropdown != null && dropdown.HasDropDownItems)
                {
                    SetAccessibleNames(dropdown.DropDown);
                }
            }
        }

        // A small picture of the real icon in front of every style: the user
        // sees what the tray will look like before choosing.
        //
        // The picture is drawn in the size the shell really uses for the
        // icon, so the preview is exact and not a scaled copy.
        private static Bitmap MakeStylePreview(string style)
        {
            try
            {
                int size = iconSize;
                if (size < 16) { size = 16; }
                if (size > 64) { size = 64; }
                byte[] bytes = TempIcon.BuildBytes("42", "ok", new int[] { size }, style);
                using (MemoryStream ms = new MemoryStream(bytes))
                {
                    using (Icon ico = new Icon(ms))
                    {
                        return ico.ToBitmap();
                    }
                }
            }
            catch
            {
                return null;
            }
        }

        private static void SetIconStyle(string style)
        {
            if (style != "large" && style != "square" && style != "tile")
            {
                Log.Write("Unknown icon style '" + style + "' - ignored");
                return;
            }
            foreach (ToolStripItem sibling in itemStyle.DropDownItems)
            {
                ToolStripMenuItem menuItem = sibling as ToolStripMenuItem;
                if (menuItem != null) { menuItem.Checked = (string)menuItem.Tag == style; }
            }
            settings.IconStyle = style;
            settings.Save();
            Log.Write("Icon style set to " + style);
            // the style is part of the cache key, but reset it anyway so that
            // the next update always redraws the icon
            iconKey = null;
            try
            {
                string icoPath = Paths.DataFile("sensor.ico");
                File.WriteAllBytes(icoPath, TempIcon.BuildNotificationBytes(iconSizes, style));
            }
            catch { }
            UpdateIcons(true);
            icon.Text = labels["styleSaved"];
        }

        // The background collector: the sensors are read here, so that the
        // icon never freezes.
        private static void CollectorLoop()
        {
            // The names of the video cards are read once: they do not change
            // while the computer is running. The query is slow, so it is done
            // here, in the background, and not in the thread of the menu.
            string[] cards = Sensors.GetCardNames();
            lock (cacheLock) { gpuCards = cards; }

            while (true)
            {
                // One ADL sensor query gives both the processor and the
                // graphics temperature on an AMD APU.
                Sensors.RefreshAdl();

                // Every sensor is stored right after it was read, so a slow
                // source (a driver tool that hangs) never delays the other
                // values.
                try
                {
                    List<Reading> zones = Sensors.GetThermalZone();
                    if (zones.Count > 0)
                    {
                        double value = zones[0].Value;
                        lock (cacheLock)
                        {
                            // A fall of more than 15 degrees between two
                            // readings is not taken at once: the thermal zone
                            // of Windows sometimes gives a wrong low number
                            // for a few seconds. The new value is shown only
                            // when the next reading confirms it.
                            if (!Sensors.CpuReadingIsDirect && cpuValue.HasValue && value < cpuValue.Value - 15)
                            {
                                if (cpuPending.HasValue && Math.Abs(value - cpuPending.Value) <= 3)
                                {
                                    cpuValue = value;
                                    cpuPending = null;
                                }
                                else
                                {
                                    cpuPending = value;
                                }
                            }
                            else
                            {
                                cpuValue = value;
                                cpuPending = null;
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    Log.Write("The CPU sensor failed: " + ex.Message);
                }
                try
                {
                    List<Reading> disks = Sensors.GetDiskTemperature();
                    if (disks.Count > 0)
                    {
                        lock (cacheLock) { ssdValue = disks[0].Value; }
                    }
                }
                catch (Exception ex)
                {
                    Log.Write("The disk sensor failed: " + ex.Message);
                }
                try
                {
                    Reading best = Sensors.SelectHottest(Sensors.GetGpuTemperature());
                    lock (cacheLock)
                    {
                        if (best != null)
                        {
                            gpuValue = best.Value;
                            gpuName = best.Name;
                        }
                        else
                        {
                            gpuValue = null;
                            gpuName = null;
                        }
                    }
                }
                catch (Exception ex)
                {
                    Log.Write("The video card sensor failed: " + ex.Message);
                }

                Thread.Sleep(3000);
            }
        }

        // The icon and the menu are updated with the values of the cache.
        private static void UpdateIcons(bool force)
        {
            // a forced update (after a style change) must repaint the icon
            // even if the temperature has not moved
            if (force) { iconKey = null; }

            double? cpu;
            double? ssd;
            double? gpu;
            string name;
            string[] cards;
            lock (cacheLock)
            {
                cpu = cpuValue;
                ssd = ssdValue;
                gpu = gpuValue;
                name = gpuName;
                cards = gpuCards;
            }

            try { UpdateMenuState(); } catch { }

            if (!cpu.HasValue && !ssd.HasValue && !gpu.HasValue)
            {
                icon.Text = labels["noData"];
                SetTempIcon("--", "none");
                if (hadData)
                {
                    Log.Write("The sensors do not answer");
                    hadData = false;
                }
                return;
            }

            if (cpu.HasValue)
            {
                SetTempIcon(TemperatureUnits.RoundForDisplay(cpu.Value, settings.TemperatureUnit).ToString(CultureInfo.InvariantCulture),
                    TempIcon.LevelOf(cpu, settings.CpuThreshold));
            }
            else if (gpu.HasValue)
            {
                // The CPU sensor does not answer, but the card does - the
                // icon shows the temperature of the card instead of an old
                // value
                SetTempIcon(TemperatureUnits.RoundForDisplay(gpu.Value, settings.TemperatureUnit).ToString(CultureInfo.InvariantCulture),
                    TempIcon.LevelOf(gpu, settings.GpuThreshold));
            }
            else if (ssd.HasValue)
            {
                // Neither the CPU nor a card with a sensor answers (for
                // example the thermal zone of Windows is wrong for a while
                // at startup) - the icon shows the disk instead of a dash.
                SetTempIcon(TemperatureUnits.RoundForDisplay(ssd.Value, settings.TemperatureUnit).ToString(CultureInfo.InvariantCulture),
                    TempIcon.LevelOf(ssd, settings.SsdThreshold));
            }

            // The tooltip shows the current temperatures.
            string tip = GetTipText(cpu, ssd, gpu);
            if (tip.Length > 63) { tip = tip.Substring(0, 63); }
            icon.Text = tip;

            // log only meaningful events, not every poll - otherwise the log
            // grows to ~40k lines (45 MB) per month. A line is written when a
            // value moves by 2 C or more, plus a heartbeat every 5 minutes so
            // the log always shows the tool is alive.
            int? cpuInt = cpu.HasValue ? (int)Math.Round(cpu.Value) : (int?)null;
            int? ssdInt = ssd.HasValue ? (int)Math.Round(ssd.Value) : (int?)null;
            int? gpuInt = gpu.HasValue ? (int)Math.Round(gpu.Value) : (int?)null;
            DateTime now = DateTime.Now;
            bool moved = false;
            if (cpuInt.HasValue && lastCpu.HasValue && Math.Abs(cpuInt.Value - lastCpu.Value) >= 2) { moved = true; }
            if (ssdInt.HasValue && lastSsd.HasValue && Math.Abs(ssdInt.Value - lastSsd.Value) >= 2) { moved = true; }
            if (gpuInt.HasValue && lastGpu.HasValue && Math.Abs(gpuInt.Value - lastGpu.Value) >= 2) { moved = true; }
            bool beat = !lastLogTime.HasValue || ((now - lastLogTime.Value).TotalMinutes >= 5);

            if (!hadData)
            {
                Log.Write("Readings: " + tip);
                hadData = true;
            }
            else if (moved || beat)
            {
                Log.Write("Update: " + tip);
            }
            lastCpu = cpuInt;
            lastSsd = ssdInt;
            lastGpu = gpuInt;
            lastLogTime = now;

            // overheat warnings
            if (cpu.HasValue) { TestOverheat("cpu", cpu.Value, settings.CpuThreshold, labels["cpu"]); }
            if (ssd.HasValue) { TestOverheat("ssd", ssd.Value, settings.SsdThreshold, labels["ssd"]); }
            if (gpu.HasValue) { TestOverheat("gpu", gpu.Value, settings.GpuThreshold, labels["gpu"]); }
        }

        // The tooltip shows the CPU, the SSD and - if the card has a
        // temperature sensor - the GPU. The line of the GPU is added only
        // when there is a real value: a card without a sensor never gets a
        // line.
        private static string GetTipText(double? cpu, double? ssd, double? gpu)
        {
            List<string> parts = new List<string>();
            if (cpu.HasValue)
            {
                parts.Add(FormatReading("tipCpu", cpu.Value));
            }
            if (ssd.HasValue)
            {
                parts.Add(FormatReading("tipSsd", ssd.Value));
            }
            if (gpu.HasValue)
            {
                parts.Add(FormatReading("tipGpu", gpu.Value));
            }
            return string.Join(labels["sep"], parts.ToArray());
        }

        // One reading in the unit chosen by the user, for example "CPU 41 °C".
        private static string FormatReading(string labelKey, double celsius)
        {
            return string.Format(CultureInfo.InvariantCulture, labels[labelKey],
                TemperatureUnits.RoundForDisplay(celsius, settings.TemperatureUnit),
                TemperatureUnits.Symbol(settings.TemperatureUnit));
        }

        // The name of the video card is the last part of the translated text.
        private static string FormatGpuReading(double celsius, string name)
        {
            return string.Format(CultureInfo.InvariantCulture, labels["tipGpuNamed"],
                TemperatureUnits.RoundForDisplay(celsius, settings.TemperatureUnit),
                TemperatureUnits.Symbol(settings.TemperatureUnit), name);
        }

        // The menu shows the current readings and the current thresholds.
        private static void UpdateMenuState()
        {
            double? cpu;
            double? ssd;
            double? gpu;
            string name;
            string[] cards;
            lock (cacheLock)
            {
                cpu = cpuValue;
                ssd = ssdValue;
                gpu = gpuValue;
                name = gpuName;
                cards = gpuCards;
            }

            List<string> parts = new List<string>();
            if (cpu.HasValue)
            {
                parts.Add(FormatReading("tipCpu", cpu.Value));
            }
            if (ssd.HasValue)
            {
                parts.Add(FormatReading("tipSsd", ssd.Value));
            }
            if (gpu.HasValue)
            {
                parts.Add(FormatReading("tipGpu", gpu.Value));
            }
            if (parts.Count > 0)
            {
                itemStatus.Text = string.Join(labels["sep"], parts.ToArray());
                itemStatus.Image = FluentIcons.Ring(StatusColor(cpu, ssd, gpu));
            }
            else
            {
                itemStatus.Text = labels["noData"];
                itemStatus.Image = FluentIcons.Ring(Color.FromArgb(196, 43, 28));
            }

            // the thresholds
            string unitSymbol = TemperatureUnits.Symbol(settings.TemperatureUnit);
            if (settings.CpuThreshold > 0)
            {
                itemCpuLimit.Text = string.Format(CultureInfo.InvariantCulture, labels["cpuLimit"],
                    TemperatureUnits.ThresholdForDisplay(settings.CpuThreshold, settings.TemperatureUnit), unitSymbol);
            }
            else
            {
                itemCpuLimit.Text = labels["cpuLimitOff"];
            }
            if (settings.SsdThreshold > 0)
            {
                itemSsdLimit.Text = string.Format(CultureInfo.InvariantCulture, labels["ssdLimit"],
                    TemperatureUnits.ThresholdForDisplay(settings.SsdThreshold, settings.TemperatureUnit), unitSymbol);
            }
            else
            {
                itemSsdLimit.Text = labels["ssdLimitOff"];
            }

            // The GPU threshold shows up only when the card has a temperature
            // sensor.
            bool hasGpu = gpu.HasValue;
            itemGpuLimit.Available = hasGpu;
            if (hasGpu)
            {
                if (settings.GpuThreshold > 0)
                {
                    itemGpuLimit.Text = string.Format(CultureInfo.InvariantCulture, labels["gpuLimit"],
                        TemperatureUnits.ThresholdForDisplay(settings.GpuThreshold, settings.TemperatureUnit), unitSymbol);
                }
                else
                {
                    itemGpuLimit.Text = labels["gpuLimitOff"];
                }
            }

            // The autostart: the check mark shows whether the tray starts with
            // Windows. The state is read only once - it cannot change by
            // itself while the tray is running, and the reading takes a
            // moment.
            if (!autostartKnown)
            {
                bool? state = Autostart.GetState();
                if (state.HasValue)
                {
                    autostartEnabled = state.Value;
                    autostartKnown = true;
                }
            }
            itemAutostart.Checked = autostartEnabled;
            itemOverlay.Checked = settings.GameOverlay;
            itemAutoUpdates.Checked = settings.AutoCheckUpdates;
            // the chosen language is marked with a check mark
            foreach (ToolStripItem item in itemLanguage.DropDownItems)
            {
                ToolStripMenuItem langItem = item as ToolStripMenuItem;
                if (langItem == null) { continue; }
                langItem.Checked = (string)langItem.Tag == settings.Language;
            }
            // the chosen temperature unit is marked with a check mark
            foreach (ToolStripItem item in itemUnit.DropDownItems)
            {
                ToolStripMenuItem unitItem = item as ToolStripMenuItem;
                if (unitItem == null) { continue; }
                unitItem.Checked = (string)unitItem.Tag == settings.TemperatureUnit;
            }
            if (autostartKnown)
            {
                // The check mark alone shows whether the autostart is on.
                itemAutostart.Text = labels["autostart"];
            }
            else
            {
                // the task is not registered at all: there is nothing to
                // switch on
                itemAutostart.Text = labels["autostartNotInstalled"];
                itemAutostart.Available = false;
            }

            // The time until the warning appears: the current value is part
            // of the text of the item.
            int sec = settings.HoldSeconds;
            string shortText;
            if (sec == 0) { shortText = labels["holdInstantShort"]; }
            else if (sec == 30) { shortText = labels["hold30Short"]; }
            else if (sec == 60) { shortText = labels["hold60Short"]; }
            else if (sec == 120) { shortText = labels["hold120Short"]; }
            else if (sec == 300) { shortText = labels["hold300Short"]; }
            else { shortText = sec.ToString(CultureInfo.InvariantCulture) + " " + labels["unitSec"]; }
            itemHold.Text = string.Format(CultureInfo.InvariantCulture, labels["holdTime"], shortText);
            // the chosen time is marked with a check mark
            foreach (ToolStripItem item in itemHold.DropDownItems)
            {
                ToolStripMenuItem menuItem = item as ToolStripMenuItem;
                if (menuItem == null) { continue; }
                int tag = 0;
                object raw = menuItem.Tag;
                if (raw != null) { int.TryParse(raw.ToString(), out tag); }
                menuItem.Checked = (tag == sec);
            }
        }

        // The colour of the dot of the status line: green is normal, amber
        // means "close to the threshold", red means "above the threshold".
        // The dot follows the same thresholds as the colour of the icon.
        private static Color StatusColor(double? cpu, double? ssd, double? gpu)
        {
            int rank = Rank(TempIcon.LevelOf(cpu, settings.CpuThreshold));
            rank = Math.Max(rank, Rank(TempIcon.LevelOf(ssd, settings.SsdThreshold)));
            rank = Math.Max(rank, Rank(TempIcon.LevelOf(gpu, settings.GpuThreshold)));
            if (rank >= 2) { return Color.FromArgb(196, 43, 28); }
            if (rank == 1) { return Color.FromArgb(170, 100, 0); }
            return Color.FromArgb(16, 124, 16);
        }

        private static int Rank(string level)
        {
            if (level == "hot") { return 2; }
            if (level == "warn") { return 1; }
            return 0;
        }

        // The switch of the temperature line over a fullscreen game.
        private static void OnOverlayToggle(object sender, EventArgs e)
        {
            settings.GameOverlay = !settings.GameOverlay;
            settings.Save();
            Log.Write("Game overlay is now " + (settings.GameOverlay ? "on" : "off"));
            UpdateMenuState();
            UpdateOverlay();
        }

        // The temperature and FPS line over a fullscreen game. The readings
        // are taken from the cache; the line is shown only while a fullscreen
        // application is in the foreground and the option is on.
        private static void UpdateOverlay()
        {
            try
            {
                if (!settings.GameOverlay)
                {
                    StopFpsMonitor();
                    if (gameOverlay != null) { gameOverlay.HideOverlay(); }
                    return;
                }
                Rectangle monitor;
                int dpi;
                int processId;
                if (!GameOverlay.FullscreenForeground(out monitor, out dpi, out processId))
                {
                    if (fpsMonitor != null)
                    {
                        try { fpsMonitor.TargetPid = 0; } catch { }
                    }
                    if (gameOverlay != null) { gameOverlay.HideOverlay(); }
                    return;
                }
                EnsureFpsMonitor(processId);
                double? cpu;
                double? ssd;
                double? gpu;
                lock (cacheLock)
                {
                    cpu = cpuValue;
                    ssd = ssdValue;
                    gpu = gpuValue;
                }

                List<string> texts = new List<string>();
                List<Color> colors = new List<Color>();
                if (cpu.HasValue)
                {
                    texts.Add(FormatReading("tipCpu", cpu.Value));
                    colors.Add(GameOverlay.ColorOf(TempIcon.LevelOf(cpu, settings.CpuThreshold)));
                }
                if (ssd.HasValue)
                {
                    texts.Add(FormatReading("tipSsd", ssd.Value));
                    colors.Add(GameOverlay.ColorOf(TempIcon.LevelOf(ssd, settings.SsdThreshold)));
                }
                if (gpu.HasValue)
                {
                    texts.Add(FormatReading("tipGpu", gpu.Value));
                    colors.Add(GameOverlay.ColorOf(TempIcon.LevelOf(gpu, settings.GpuThreshold)));
                }

                double fps = 0;
                bool fpsAvailable = false;
                if (fpsMonitor != null)
                {
                    fps = fpsMonitor.SampleFps();
                    fpsAvailable = fpsMonitor.Available;
                }
                if (fpsAvailable && fps >= 1.0)
                {
                    int roundedFps = (int)Math.Round(fps);
                    texts.Add("FPS " + roundedFps.ToString(CultureInfo.InvariantCulture));
                    if (fpsLoggedPid != processId)
                    {
                        Log.Write("FPS overlay: " + roundedFps + " (PID " + processId + ")");
                        fpsLoggedPid = processId;
                    }
                }
                else
                {
                    texts.Add("FPS \u2014");
                }
                colors.Add(GameOverlay.ColorOf("ok"));

                if (texts.Count == 0)
                {
                    if (gameOverlay != null) { gameOverlay.HideOverlay(); }
                    return;
                }
                if (gameOverlay == null) { gameOverlay = new GameOverlay(); }
                gameOverlay.ShowOn(monitor, dpi, texts.ToArray(), colors.ToArray());
            }
            catch (Exception ex)
            {
                Log.Write("The overlay failed: " + ex.Message);
            }
        }

        // Starts the ETW counter on the first fullscreen game. It stays
        // inactive until a game process is set, so it costs nothing while
        // the tray only shows temperatures.
        private static void EnsureFpsMonitor(int processId)
        {
            if (processId <= 0) { return; }
            if (fpsMonitor == null)
            {
                FpsMonitor created = new FpsMonitor();
                fpsMonitor = created;
                created.Start();
                if (!created.Available)
                {
                    Log.Write("FPS monitor is not available: " + created.LastError);
                }
            }
            try { fpsMonitor.TargetPid = processId; } catch { }
        }

        private static void StopFpsMonitor()
        {
            if (fpsMonitor == null) { return; }
            try
            {
                fpsMonitor.TargetPid = 0;
                fpsMonitor.Dispose();
            }
            catch { }
            fpsMonitor = null;
        }

        // --- checking the GitHub repository for a newer release ---------------

        private static void OnCheckUpdates(object sender, EventArgs e)
        {
            BeginManualUpdateCheck();
        }

        private static void OnAutoUpdateToggle(object sender, EventArgs e)
        {
            settings.AutoCheckUpdates = !settings.AutoCheckUpdates;
            settings.Save();
            Log.Write("Automatic update check is now " + (settings.AutoCheckUpdates ? "on" : "off"));
            if (settings.AutoCheckUpdates)
            {
                pendingAutoUpdate = null;
                nextUpdateCheckUtc = DateTime.UtcNow;
            }
            UpdateMenuState();
        }

        private static void UpdateTimerTick()
        {
            MaybeAutoUpdateCheck();
            if (pendingAutoUpdate != null && !settings.AutoCheckUpdates)
            {
                pendingAutoUpdate = null;
            }
            if (pendingAutoUpdate != null && !updatePromptOpen && !updateInstallRunning &&
                !ShouldDeferAutoPrompt())
            {
                UpdateService.UpdateCheckResult pending = pendingAutoUpdate;
                pendingAutoUpdate = null;
                if (pending.Update != null &&
                    pending.Update.VersionString != settings.SkippedUpdateVersion)
                {
                    ShowUpdatePrompt(pending.Update, false);
                }
            }
        }

        // The automatic check runs 15 seconds after startup and then once a
        // day. It is silent when there is nothing new; a found update waits
        // until no game is fullscreen and no dialog is open.
        private static void MaybeAutoUpdateCheck()
        {
            if (!settings.AutoCheckUpdates) { return; }
            if (updateCheckRunning || updatePromptOpen || updateInstallRunning) { return; }
            if (DateTime.UtcNow < nextUpdateCheckUtc) { return; }
            nextUpdateCheckUtc = DateTime.UtcNow.AddHours(24);
            updateCheckRunning = true;

            Thread thread = new Thread(delegate()
            {
                UpdateService.UpdateCheckResult result;
                try { result = UpdateService.CheckForUpdate(AppVersion); }
                catch (Exception ex)
                {
                    result = new UpdateService.UpdateCheckResult();
                    result.Error = ex.Message;
                }
                try
                {
                    Control invoker = uiInvoker;
                    if (invoker != null && invoker.IsHandleCreated)
                    {
                        invoker.BeginInvoke(new Action(delegate
                        {
                            CompleteAutoUpdateCheck(result);
                        }));
                    }
                    else
                    {
                        updateCheckRunning = false;
                    }
                }
                catch { updateCheckRunning = false; }
            });
            thread.IsBackground = true;
            thread.Name = "TemperatureTray update check";
            thread.Start();
        }

        private static void CompleteAutoUpdateCheck(UpdateService.UpdateCheckResult result)
        {
            updateCheckRunning = false;
            if (!settings.AutoCheckUpdates) { return; }
            if (result == null) { return; }
            if (result.Error != null)
            {
                Log.Write("Update check failed: " + result.Error);
                return;
            }
            if (result.NoRelease)
            {
                Log.Write("Update check: no published releases");
                return;
            }
            if (!result.HasUpdate)
            {
                Log.Write("Update check: no newer release (current " + AppVersion + ")");
                return;
            }

            Log.Write("Update available: " + result.Update.VersionString +
                " (current " + AppVersion + ")");
            if (result.Update.VersionString == settings.SkippedUpdateVersion) { return; }
            if (ShouldDeferAutoPrompt())
            {
                pendingAutoUpdate = result;
                return;
            }
            ShowUpdatePrompt(result.Update, false);
        }

        // The update window must not cover a fullscreen game or another
        // window of the program (About, Help, threshold dialog).
        private static bool ShouldDeferAutoPrompt()
        {
            try
            {
                foreach (Form form in Application.OpenForms)
                {
                    if (form == gameOverlay) { continue; }
                    if (form.Visible) { return true; }
                }
                Rectangle monitor;
                int dpi;
                if (GameOverlay.FullscreenForeground(out monitor, out dpi)) { return true; }
            }
            catch { }
            return false;
        }

        private static void BeginManualUpdateCheck()
        {
            if (updateCheckRunning || updatePromptOpen || updateInstallRunning) { return; }
            updateCheckRunning = true;
            UpdateService.UpdateCheckResult result = null;
            Exception error = null;
            try
            {
                using (FluentProgress progress = new FluentProgress(labels["appName"],
                    labels["updateChecking"], delegate
                    {
                        return (object)UpdateService.CheckForUpdate(AppVersion);
                    }))
                {
                    progress.Run();
                    result = progress.Result as UpdateService.UpdateCheckResult;
                    error = progress.Error;
                }
            }
            catch (Exception ex) { error = ex; }
            updateCheckRunning = false;

            if (error != null)
            {
                ShowUpdateNotice(string.Format(CultureInfo.InvariantCulture,
                    labels["updateError"], error.Message));
                return;
            }
            if (result == null)
            {
                ShowUpdateNotice(labels["updateNoRelease"]);
                return;
            }
            if (result.Error != null)
            {
                ShowUpdateNotice(string.Format(CultureInfo.InvariantCulture,
                    labels["updateError"], result.Error));
                return;
            }
            if (result.NoRelease)
            {
                ShowUpdateNotice(labels["updateNoRelease"]);
                return;
            }
            if (!result.HasUpdate)
            {
                ShowUpdateNotice(string.Format(CultureInfo.InvariantCulture,
                    labels["updateNone"], AppVersion));
                return;
            }
            Log.Write("Update available (manual): " + result.Update.VersionString);
            ShowUpdatePrompt(result.Update, true);
        }

        private static void ShowUpdateNotice(string message)
        {
            if (updatePromptOpen || updateInstallRunning) { return; }
            updatePromptOpen = true;
            try
            {
                using (FluentUpdatePrompt dlg = new FluentUpdatePrompt())
                {
                    dlg.SetContent(labels["appName"], message, labels["okButton"], null);
                    dlg.ShowDialog();
                }
            }
            catch { }
            finally { updatePromptOpen = false; }
        }

        private static void ShowUpdatePrompt(UpdateService.UpdateInfo update, bool manual)
        {
            if (updatePromptOpen || updateInstallRunning) { return; }
            updatePromptOpen = true;
            bool install = false;
            try
            {
                string message = string.Format(CultureInfo.InvariantCulture,
                    labels["updateFound"], update.VersionString, AppVersion);
                using (FluentUpdatePrompt dlg = new FluentUpdatePrompt())
                {
                    dlg.SetContent(labels["updateFoundTitle"], message,
                        labels["updateInstall"], labels["updateLater"]);
                    install = dlg.ShowDialog() == DialogResult.OK;
                }
            }
            catch { }
            finally { updatePromptOpen = false; }

            if (!install)
            {
                settings.SkippedUpdateVersion = update.VersionString;
                settings.Save();
                Log.Write("Update " + update.VersionString + " postponed");
                return;
            }
            Log.Write("Update " + update.VersionString + " accepted");
            BeginUpdateInstall(update);
        }

        private static void BeginUpdateInstall(UpdateService.UpdateInfo update)
        {
            if (updateInstallRunning) { return; }
            updateInstallRunning = true;
            Exception error = null;
            try
            {
                using (FluentProgress progress = new FluentProgress(
                    labels["updateDownloadTitle"],
                    string.Format(CultureInfo.InvariantCulture,
                        labels["updateDownloading"], update.VersionString),
                    delegate
                    {
                        string installer = UpdateService.DownloadInstaller(update);
                        Log.Write("Update installer downloaded: " + installer);
                        UpdateService.StartInstaller(installer, root, dataRoot, settings.Language);
                        Log.Write("Update installer started for " + update.VersionString);
                        return (object)installer;
                    }))
                {
                    progress.Run();
                    error = progress.Error;
                }
            }
            catch (Exception ex) { error = ex; }
            updateInstallRunning = false;

            if (error != null)
            {
                Log.Write("Update install failed: " + error.Message);
                ShowUpdateNotice(string.Format(CultureInfo.InvariantCulture,
                    labels["updateInstallFailed"], error.Message));
            }
        }

        // The icon of the notification area. The icon is rebuilt only when the
        // text or the color changes.
        private static void SetTempIcon(string text, string level)
        {
            string key = text + "|" + level + "|" + settings.IconStyle;
            if (iconKey == key) { return; }
            try
            {
                Icon fresh = TempIcon.BuildIcon(text, level, iconSize, settings.IconStyle);
                Icon old = icon.Icon;
                icon.Icon = fresh;
                // only the icons created by the program are disposed - the
                // first icon of Windows is a shared instance
                if (ownIcon && old != null) { try { old.Dispose(); } catch { } }
                ownIcon = true;
                iconKey = key;
            }
            catch (Exception ex)
            {
                Log.Write("Icon error: " + ex.Message);
            }
        }

        // --- the overheat warning ---------------------------------------------------
        // A temperature spike alone is not a problem: a game or a heavy build
        // can push the CPU over the threshold for a few seconds. The warning
        // is shown only when the temperature STAYS over the threshold for a
        // while.
        //
        // Level 1 - overheat:      above the threshold for HoldSeconds
        // Level 2 - critical:      above threshold + CriticalOffset for
        //                           CriticalSeconds
        //
        // The timer is "sticky": a small dip below the threshold (within
        // DipTolerance C) does not reset it, so a temperature hovering around
        // the threshold is still treated as continuous. A real cooldown
        // (threshold - DipTolerance) resets everything.
        private static void TestOverheat(string key, double value, int threshold, string deviceLabel)
        {
            if (threshold <= 0)
            {
                ResetOverheatState(key);
                return;
            }

            DateTime now = DateTime.Now;
            double dip = settings.DipTolerance;
            double holdSeconds = settings.HoldSeconds;
            double criticalOffset = settings.CriticalOffset;
            double criticalSeconds = settings.CriticalSeconds;

            // --- real cooldown: everything is reset ------------------------------------
            if (value <= (threshold - dip))
            {
                ResetOverheatState(key);
                return;
            }

            OverheatState state;
            if (!overheat.TryGetValue(key, out state))
            {
                state = new OverheatState();
                state.Peak = value;
                state.CriticalPeak = value;
                overheat[key] = state;
            }
            NotifyState note;
            if (!notified.TryGetValue(key, out note))
            {
                note = new NotifyState();
                notified[key] = note;
            }

            // --- level 1 timer ---------------------------------------------------------
            if (value >= threshold)
            {
                if (!state.Since.HasValue) { state.Since = now; }
                if (value > state.Peak) { state.Peak = value; }
            }
            else if (!state.Since.HasValue)
            {
                // below the threshold and no timer running - nothing to do
                return;
            }
            // else: inside the dip tolerance band - the timer keeps running
            // (sticky)

            // --- level 2 timer ---------------------------------------------------------
            double criticalAt = threshold + criticalOffset;
            if (value >= criticalAt)
            {
                if (!state.CriticalSince.HasValue) { state.CriticalSince = now; }
                if (value > state.CriticalPeak) { state.CriticalPeak = value; }
            }
            else if (state.CriticalSince.HasValue && value <= (criticalAt - dip))
            {
                // cooled out of the critical zone
                state.CriticalSince = null;
                state.CriticalPeak = value;
            }

            // --- level 2: critical -----------------------------------------------------
            if (state.CriticalSince.HasValue)
            {
                double critElapsed = (now - state.CriticalSince.Value).TotalSeconds;
                if (critElapsed >= criticalSeconds)
                {
                    // repeats only after the cooldown, so a long critical episode
                    // is reported again but not every poll
                    bool repeatOk = !note.CritTime.HasValue ||
                        (((now - note.CritTime.Value).TotalMinutes) >= settings.CooldownMinutes);
                    if (repeatOk)
                    {
                        note.CritValue = state.CriticalPeak;
                        note.CritTime = now;
                        int rounded = TemperatureUnits.RoundForDisplay(state.CriticalPeak, settings.TemperatureUnit);
                        int shownThreshold = TemperatureUnits.ThresholdForDisplay(threshold, settings.TemperatureUnit);
                        int shownOffset = TemperatureUnits.DeltaForDisplay((int)criticalOffset, settings.TemperatureUnit);
                        string unitSymbol = TemperatureUnits.Symbol(settings.TemperatureUnit);
                        string title = deviceLabel + ": " + labels["criticalOverheat"];
                        string text = labels["criticalOverheatText"];
                        try
                        {
                            text = string.Format(CultureInfo.InvariantCulture, text,
                                deviceLabel, rounded, shownThreshold, shownOffset, unitSymbol);
                        }
                        catch { }
                        try
                        {
                            // the time the notice stays on the screen, in
                            // milliseconds
                            icon.ShowBalloonTip(30000, title, text, ToolTipIcon.Error);
                        }
                        catch { }
                        Log.Write("CRITICAL OVERHEAT: " + deviceLabel + " " + rounded + " " + unitSymbol + " (limit " +
                            shownThreshold + " " + unitSymbol + ", +" + shownOffset + " " + unitSymbol + ", held " +
                            Math.Round(critElapsed / 60.0, 1) + " min)");
                    }
                }
            }

            // --- level 1: overheat -----------------------------------------------------
            // Once per episode. If the temperature goes even higher, the
            // critical level takes over - a second plain balloon on top of it
            // would only be noise.
            bool inCriticalZone = state.CriticalSince.HasValue;
            if (state.Since.HasValue && !inCriticalZone && !note.WarnTime.HasValue)
            {
                double elapsed = (now - state.Since.Value).TotalSeconds;
                if (elapsed >= holdSeconds)
                {
                    note.WarnTime = now;
                    int rounded = TemperatureUnits.RoundForDisplay(state.Peak, settings.TemperatureUnit);
                    int shownThreshold = TemperatureUnits.ThresholdForDisplay(threshold, settings.TemperatureUnit);
                    string unitSymbol = TemperatureUnits.Symbol(settings.TemperatureUnit);
                    double mins = Math.Round(elapsed / 60.0, 1);
                    string title = deviceLabel + ": " + labels["overheat"];
                    string text = labels["overheatText"];
                    try
                    {
                        text = string.Format(CultureInfo.InvariantCulture, text,
                            deviceLabel, rounded, shownThreshold, mins, unitSymbol);
                    }
                    catch { }
                    try
                    {
                        // the time the notice stays on the screen, in
                        // milliseconds
                        icon.ShowBalloonTip(30000, title, text, ToolTipIcon.Warning);
                    }
                    catch { }
                    Log.Write("OVERHEAT: " + deviceLabel + " " + rounded + " " + unitSymbol + " (limit " +
                        shownThreshold + " " + unitSymbol + ", held " + mins + " min)");
                }
            }
        }

        private static void ResetOverheatState(string key)
        {
            overheat.Remove(key);
            notified.Remove(key);
        }

        // --- the actions of the menu ---------------------------------------------------
        // The threshold of one device is asked in a small window.
        private static void AskThreshold(string device)
        {
            int currentCelsius;
            string promptKey;
            if (device == "cpu")
            {
                currentCelsius = settings.CpuThreshold;
                promptKey = "cpuLimitPrompt";
            }
            else if (device == "ssd")
            {
                currentCelsius = settings.SsdThreshold;
                promptKey = "ssdLimitPrompt";
            }
            else
            {
                currentCelsius = settings.GpuThreshold;
                promptKey = "gpuLimitPrompt";
            }

            // The threshold is stored in Celsius, but the dialog shows and
            // accepts it in the unit chosen by the user.
            string unit = settings.TemperatureUnit;
            string unitSymbol = TemperatureUnits.Symbol(unit);
            int current = TemperatureUnits.ThresholdForDisplay(currentCelsius, unit);
            string prompt = string.Format(CultureInfo.InvariantCulture, labels[promptKey], unitSymbol);
            int value;
            if (!AskNumber(prompt, current, unit, out value)) { return; }

            int celsius = TemperatureUnits.ThresholdToCelsius(value, unit);
            if (device == "cpu") { settings.CpuThreshold = celsius; }
            else if (device == "ssd") { settings.SsdThreshold = celsius; }
            else { settings.GpuThreshold = celsius; }
            settings.Save();
            Log.Write((device.ToUpperInvariant()) + " overheat threshold set to " + value + " " + unitSymbol +
                " (" + celsius + " C)");
            overheat.Remove(device);
            notified.Remove(device);
            UpdateMenuState();
            icon.Text = labels["limitSaved"];
        }

        // The window that asks for the number.
        private static bool AskNumber(string prompt, int current, string unitCode, out int value)
        {
            value = current;
            try
            {
                using (FluentPrompt dlg = new FluentPrompt())
                {
                    dlg.SetTitle(prompt);
                    dlg.SetButtons(labels["okButton"], labels["cancelButton"]);
                    dlg.SetValue(current.ToString(CultureInfo.InvariantCulture));
                    // The number is checked inside the window: a wrong value
                    // does not close it silently - the reason is shown.
                    int parsed = current;
                    bool fahrenheit = TemperatureUnits.IsFahrenheit(unitCode);
                    string invalid = fahrenheit ? labels["limitInvalidF"] : labels["limitInvalid"];
                    if (string.IsNullOrEmpty(invalid))
                    {
                        invalid = fahrenheit
                            ? "Enter 33-248 F, or 0 to turn the warning off."
                            : "Enter a whole number from {0} to {1}.";
                    }
                    if (!fahrenheit)
                    {
                        invalid = string.Format(CultureInfo.InvariantCulture, invalid,
                            TemperatureUnits.MinThresholdInput(unitCode), TemperatureUnits.MaxThresholdInput(unitCode));
                    }
                    dlg.Verify = delegate(string text)
                    {
                        int v;
                        if (int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out v)
                            && TemperatureUnits.IsValidThresholdInput(v, unitCode))
                        {
                            parsed = v;
                            return "";
                        }
                        return invalid;
                    };
                    if (dlg.ShowDialog() != DialogResult.OK) { return false; }
                    value = parsed;
                    return true;
                }
            }
            catch
            {
                return false;
            }
        }

        // The autostart is switched on and off.
        private static void OnAutostart(object sender, EventArgs e)
        {
            bool wanted = !autostartEnabled;
            bool ok = Autostart.SetState(wanted);
            if (ok)
            {
                autostartEnabled = wanted;
                autostartKnown = true;
                Log.Write("Autostart is now " + (wanted ? "on" : "off"));
            }
            else
            {
                Log.Write("The autostart could not be changed");
            }
            UpdateMenuState();
            icon.Text = ok
                ? (wanted ? labels["autostartOn"] : labels["autostartOff"])
                : labels["autostartFailed"];
        }

        // The guide: a short help inside the program, in the same style as
        // the rest of it. The full text of the instructions is in the file of
        // the program - the button of the window opens it.
        private static void OnHelp(object sender, EventArgs e)
        {
            try
            {
                using (FluentHelp dlg = new FluentHelp())
                {
                    dlg.SetTitle(labels["helpTitle"]);
                    dlg.SetCloseText(labels["helpClose"]);
                    dlg.SetMoreText(labels["helpMore"]);
                    dlg.SetIntro(labels["helpIntro"]);
                    dlg.AddTopic(labels["helpTopicIcon"], labels["helpTextIcon"]);
                    dlg.AddTopic(labels["helpTopicMenu"], labels["helpTextMenu"]);
                    dlg.AddTopic(labels["helpTopicHeat"], labels["helpTextHeat"]);
                    dlg.AddTopic(labels["helpTopicRemove"], labels["helpTextRemove"]);
                    dlg.OpenFullText += delegate { OpenGuide(); };
                    dlg.ShowDialog();
                }
            }
            catch { }
        }

        // The full text of the instructions in the program that is the
        // default for .txt files on this computer.
        private static void OpenGuide()
        {
            string guide = Path.Combine(root, "INSTRUCTIONS.txt");
            if (!File.Exists(guide)) { guide = Path.Combine(root, "README.md"); }
            try
            {
                System.Diagnostics.ProcessStartInfo psi = new System.Diagnostics.ProcessStartInfo();
                psi.FileName = guide;
                psi.UseShellExecute = true;
                System.Diagnostics.Process.Start(psi);
            }
            catch { }
        }

        // The window "About": the version, the folder of the program, the
        // sensors that are read and the thresholds.
        private static void OnAbout(object sender, EventArgs e)
        {
            try
            {
                double? cpu;
                double? ssd;
                double? gpu;
                string name;
                lock (cacheLock)
                {
                    cpu = cpuValue;
                    ssd = ssdValue;
                    gpu = gpuValue;
                    name = gpuName;
                }

                List<string> lines = new List<string>();
                lines.Add(string.Format(CultureInfo.InvariantCulture, labels["aboutVersion"], AppVersion));
                lines.Add("");
                lines.Add(labels["aboutFolder"]);
                lines.Add(root);
                lines.Add("");
                lines.Add(labels["aboutDataFolder"]);
                lines.Add(dataRoot);
                lines.Add("");

                string cpuText = labels["noData"];
                if (cpu.HasValue)
                {
                    cpuText = FormatReading("tipCpu", cpu.Value);
                }
                string ssdText = labels["ssdNoAccess"];
                if (ssd.HasValue)
                {
                    ssdText = FormatReading("tipSsd", ssd.Value);
                }
                string gpuText = labels["aboutGpuNone"];
                if (gpu.HasValue)
                {
                    if (!string.IsNullOrEmpty(name))
                    {
                        gpuText = FormatGpuReading(gpu.Value, name);
                    }
                    else
                    {
                        gpuText = FormatReading("tipGpu", gpu.Value);
                    }
                }

                lines.Add(labels["aboutSensors"]);
                lines.Add("  " + cpuText);
                lines.Add("  " + ssdText);
                lines.Add("  " + gpuText);
                lines.Add("");

                lines.Add(labels["aboutAdmin"]);
                lines.Add("  " + (IsAdministrator() ? labels["aboutAdminYes"] : labels["aboutAdminNo"]));
                lines.Add("");

                // the autostart: whether the program starts with Windows
                string autoText = labels["autostartNotInstalled"];
                if (autostartKnown)
                {
                    autoText = autostartEnabled ? labels["autostartOn"] : labels["autostartOff"];
                }
                lines.Add(labels["aboutAutostart"]);
                lines.Add("  " + autoText);
                lines.Add("");

                lines.Add(labels["aboutThresholds"]);
                List<string> thr = new List<string>();
                string unitSymbol = TemperatureUnits.Symbol(settings.TemperatureUnit);
                if (settings.CpuThreshold > 0) { thr.Add("CPU " + TemperatureUnits.ThresholdForDisplay(settings.CpuThreshold, settings.TemperatureUnit) + " " + unitSymbol); }
                if (settings.SsdThreshold > 0) { thr.Add("SSD " + TemperatureUnits.ThresholdForDisplay(settings.SsdThreshold, settings.TemperatureUnit) + " " + unitSymbol); }
                if (settings.GpuThreshold > 0) { thr.Add("GPU " + TemperatureUnits.ThresholdForDisplay(settings.GpuThreshold, settings.TemperatureUnit) + " " + unitSymbol); }
                if (thr.Count == 0) { thr.Add("-"); }
                lines.Add("  " + string.Join(labels["sep"], thr.ToArray()));

                // the author of the program
                string developer = labels["aboutDeveloper"];

                using (FluentAbout dlg = new FluentAbout())
                {
                    dlg.SetTitle(labels["aboutTitle"]);
                    dlg.SetCloseText(labels["aboutClose"]);
                    dlg.SetUpdateText(labels["updateMenu"]);
                    dlg.UpdateCheckRequested += delegate { BeginManualUpdateCheck(); };
                    dlg.SetInfo(string.Join(Environment.NewLine, lines.ToArray()), developer);
                    dlg.ShowDialog();
                }
            }
            catch { }
        }

        // --- keep the icon in the visible part of the notification area ---------------
        // Windows 11 hides new notification icons behind the overflow chevron
        // and stores the "always show" flag per icon under
        // HKCU\Control Panel\NotifyIconSettings\<hash>. The hash depends on
        // the executable path, so it is different on every machine - look it
        // up here instead of hardcoding it. This makes the tray portable to
        // other PCs.
        private static void PromoteIcon()
        {
            try
            {
                Microsoft.Win32.RegistryKey baseKey =
                    Microsoft.Win32.Registry.CurrentUser.OpenSubKey("Control Panel\\NotifyIconSettings");
                if (baseKey == null) { return; }
                foreach (string name in baseKey.GetSubKeyNames())
                {
                    Microsoft.Win32.RegistryKey key = baseKey.OpenSubKey(name);
                    if (key == null) { continue; }
                    object path = key.GetValue("ExecutablePath");
                    int promoted = 0;
                    object isPromoted = key.GetValue("IsPromoted");
                    if (isPromoted != null) { promoted = Convert.ToInt32(isPromoted); }
                    key.Close();

                    if (path == null) { continue; }
                    string exePath = Convert.ToString(path);
                    // only the icon of this program
                    string own = Path.GetFileName(Application.ExecutablePath).ToLowerInvariant();
                    if (!exePath.ToLowerInvariant().EndsWith(own)) { continue; }
                    if (promoted == 1) { continue; }

                    Microsoft.Win32.RegistryKey write = baseKey.OpenSubKey(name, true);
                    if (write == null) { continue; }
                    write.SetValue("IsPromoted", 1, Microsoft.Win32.RegistryValueKind.DWord);
                    write.Close();
                    Log.Write("Promoted icon visible: " + name);
                }
                baseKey.Close();
            }
            catch { }
        }
    }
}
