namespace TemperatureTray
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Drawing;
    using System.Drawing.Drawing2D;
    using System.IO;
    using System.IO.Compression;
    using System.Management;
    using System.Reflection;
    using System.Runtime.InteropServices;
    using System.Text;
    using System.Windows.Forms;

    // The installer of the program.
    //
    // The installer is a single file: the whole program (the exe, the texts,
    // the scripts and the documentation) is inside it as compressed resources.
    // Nothing else is needed to install it - no library, no driver, no
    // additional program.
    //
    // The window is drawn in the same light Fluent style as the menu of the
    // program: a quiet surface, rounded corners, thin lines and a blue
    // button. Every length is multiplied by the scaling of the display, so
    // the letters stay sharp at 125 %, 150 % and 200 %.
    //
    // The task of the scheduler needs administrator rights (the data of the
    // disk is only readable with them), so the work is done by a second copy
    // of the installer that is started with those rights. The window of the
    // first copy stays open and shows how far the work has come.
    public static class Installer
    {
        // The name of the task of the scheduler.
        public const string TaskName = "Temperature Tray";

        // Where the path of the installation is remembered.
        private const string RegistryPath = @"Software\TemperatureTray";

        // The name of the program in the list of the installed programs
        // (Programs and Features in the Control Panel). The key has the
        // shape of a GUID, the way the programs of Windows do it.
        public const string UninstallKeyName = "{8C3E1A47-6B2D-4F19-9E55-2D7A0B4C81F3}";
        private const string UninstallKeyPath =
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\" + UninstallKeyName;

        // The name of the program, the way it is shown in the list of the
        // installed programs and in the properties of the files.
        public const string ProductName = "Temperature Tray";

        // The name of the file of the installer inside the folder of the
        // program. It is needed for the uninstaller of the list of the
        // installed programs.
        public const string SetupFileName = "TemperatureTray-Setup.exe";

        // The name of the separate uninstaller that lies in the folder of
        // the program. It is started from the list of the installed programs
        // and from the menu "Start".
        public const string UninstallFileName = "Uninstall.exe";

        // The name of the resource with the list of the files.
        private const string ManifestResource = "payload.manifest";

        // The beginning of the name of the resources with the files.
        private const string PayloadPrefix = "payload.";

        [STAThread]
        public static void Main(string[] args)
        {
            // The program draws itself - that has to be said before the
            // first window exists.
            Dpi.Enable();

            string mode = null;
            string target = null;
            string result = null;
            string dataFolder = null;
            string language = null;
            bool autostart = true;
            bool runNow = true;

            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (a.StartsWith("--mode=", StringComparison.OrdinalIgnoreCase))
                {
                    mode = Unquote(a.Substring(7));
                }
                else if (a.StartsWith("--target=", StringComparison.OrdinalIgnoreCase))
                {
                    target = Unquote(a.Substring(9));
                }
                else if (a.StartsWith("--data=", StringComparison.OrdinalIgnoreCase))
                {
                    dataFolder = Unquote(a.Substring(7));
                }
                else if (a.StartsWith("--result=", StringComparison.OrdinalIgnoreCase))
                {
                    result = Unquote(a.Substring(9));
                }
                else if (a.StartsWith("--language=", StringComparison.OrdinalIgnoreCase))
                {
                    language = Unquote(a.Substring(11));
                }
                else if (string.Compare(a, "--no-autostart", StringComparison.OrdinalIgnoreCase) == 0)
                {
                    autostart = false;
                }
                else if (string.Compare(a, "--no-run", StringComparison.OrdinalIgnoreCase) == 0)
                {
                    runNow = false;
                }
            }

            // The work of the installer is done by a second copy of it: this
            // one only shows the window.
            if (mode == "install" || mode == "uninstall")
            {
                if (string.IsNullOrEmpty(dataFolder)) { dataFolder = DataFolder(); }

                // The work needs the rights of the administrator: the folder
                // of the program is protected from writing, the task of the
                // scheduler and the key of the installed programs live in the
                // branch of the machine. When the copy was started without
                // those rights (for example from the list of the installed
                // programs), it asks for them and waits for the second copy.
                if (!IsAdministrator())
                {
                    Environment.Exit(RunElevated(args, dataFolder));
                }

                Environment.Exit(RunWork(mode, target, dataFolder, autostart, runNow, result, language));
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            // The scaling of the display is needed for the sizes of the
            // window and of the pictures.
            Dpi.Detect();

            try
            {
                Application.Run(new SetupWindow());
            }
            catch (Exception ex)
            {
                // The installer is a window program: without this the error
                // would go nowhere and the window would simply not appear.
                WriteCrash(ex);
            }
        }

        // Writes the error into a file, so that it can be read.
        private static void WriteCrash(Exception ex)
        {
            try
            {
                string path = Path.Combine(Path.GetTempPath(), "TemperatureTraySetup-crash.txt");
                File.WriteAllText(path, ex.ToString(), new UTF8Encoding(false));
            }
            catch { }
        }

        // Starts the same file again with the rights of the administrator and
        // waits for it. The code of the end of the second copy is returned.
        private static int RunElevated(string[] args, string dataFolder)
        {
            try
            {
                string self = Assembly.GetExecutingAssembly().Location;
                List<string> pass = new List<string>();
                foreach (string a in args) { pass.Add(QuoteArg(a)); }
                // The folder of the data belongs to the user who sits at the
                // machine, not to the administrator who was typed in.
                if (!string.IsNullOrEmpty(dataFolder) &&
                    !HasArgument(args, "--data="))
                {
                    pass.Add(QuoteArg("--data=" + dataFolder));
                }

                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = self;
                psi.Arguments = string.Join(" ", pass.ToArray());
                psi.WorkingDirectory = Path.GetDirectoryName(self);
                psi.UseShellExecute = true;
                psi.Verb = "runas";
                using (Process p = Process.Start(psi))
                {
                    p.WaitForExit(10 * 60 * 1000);
                    return p.ExitCode;
                }
            }
            catch (Exception ex)
            {
                WriteCrash(ex);
                return 1;
            }
        }

        // Is one of the arguments the given one?
        private static bool HasArgument(string[] args, string name)
        {
            foreach (string a in args)
            {
                if (a != null && a.StartsWith(name, StringComparison.OrdinalIgnoreCase)) { return true; }
            }
            return false;
        }

        // ------------------------------------------------------------------
        // the work of the installer
        // ------------------------------------------------------------------

        // Writes the files, registers the task and starts the program.
        // Returns 0 when everything worked.
        private static int RunWork(string mode, string target, string dataFolder, bool autostart, bool runNow, string result, string language)
        {
            try
            {
                // The root of a disk is never a folder of the program: the
                // removal of it would delete the whole disk.
                if (!string.IsNullOrEmpty(target))
                {
                    string root = "";
                    try { root = Path.GetPathRoot(target); } catch { }
                    if (!string.IsNullOrEmpty(root) &&
                        string.Equals(target.TrimEnd('\\'), root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                    {
                        throw new Exception("The root of a disk is not a folder for the program.");
                    }
                }

                if (mode == "uninstall")
                {
                    Report(result, "progress", "removing");
                    DeleteTask();
                    StopProgram(target);
                    RemoveShortcuts();
                    RemoveUninstallEntry();
                    RemoveFolder(target);
                    RemoveDataFolder(dataFolder);
                    RemoveDataFolder(Paths.LegacyDataFolder());
                    ForgetInstallPath();
                    // The installer itself can lie in the folder of the
                    // program. Windows keeps the file open while it runs, so
                    // it is renamed and deleted a moment later.
                    DeleteSelf(target);
                }
                else
                {
                    if (string.IsNullOrEmpty(target)) { throw new Exception("The target folder is empty."); }
                    Report(result, "progress", "preparing");

                    // The copy of the program that is running has to go
                    // first - the file of the program cannot be written while
                    // it is in use.
                    StopProgram(target);
                    if (IsDefaultPath(target)) { StopProgram(LegacyPath()); }

                    Report(result, "progress", "copying");
                    ExtractPayload(target);
                    CopyInstaller(target);
                    RemoveLegacyInstaller(target);
                    MigrateOldData(target, dataFolder);
                    CopySettings(dataFolder);
                    ApplyLanguage(dataFolder, language);
                    RememberInstallPath(target);

                    if (autostart)
                    {
                        Report(result, "progress", "task");
                        RegisterTask(target);
                    }
                    else
                    {
                        DeleteTask();
                    }

                    Report(result, "progress", "shortcuts");
                    CreateShortcuts(target);
                    WriteUninstallEntry(target);
                    if (IsDefaultPath(target)) { RemoveFolder(LegacyPath()); }

                    if (runNow)
                    {
                        Report(result, "progress", "starting");
                        StartProgram(target);
                    }
                }
                Report(result, "done", "ok");
                return 0;
            }
            catch (Exception ex)
            {
                Report(result, "done", "error:" + ex.Message);
                return 1;
            }
        }

        // The removal for the separate uninstaller (Uninstall.exe): the same
        // work as the mode "uninstall" of the installer.
        public static int RunUninstall(string target, string dataFolder, string result)
        {
            return RunWork("uninstall", target, dataFolder, false, false, result, null);
        }

        // Writes a line into the file with the state of the work. The window
        // reads it and shows the message.
        private static void Report(string result, string kind, string text)
        {
            if (string.IsNullOrEmpty(result)) { return; }
            try
            {
                string line = kind + "\t" + text + "\n";
                File.AppendAllText(result, line, new UTF8Encoding(false));
            }
            catch { }
        }

        // ------------------------------------------------------------------
        // the files of the program
        // ------------------------------------------------------------------

        // Writes the files of the program into the folder. They are inside
        // the installer as compressed resources.
        //
        // The settings are not written into the folder of the program: they
        // belong to the user, so they go into his own folder. The icon of the
        // notification area is made by the program itself and is left out.
        private static void ExtractPayload(string target)
        {
            string[] names = ManifestNames();
            foreach (string name in names)
            {
                if (string.Compare(name, "settings.json", StringComparison.OrdinalIgnoreCase) == 0)
                {
                    continue;
                }
                if (string.Compare(name, "sensor.ico", StringComparison.OrdinalIgnoreCase) == 0)
                {
                    continue;
                }
                byte[] data = ReadResource(PayloadPrefix + IdOf(name));
                string path = Path.Combine(target, name);
                string folder = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(folder) && !Directory.Exists(folder))
                {
                    Directory.CreateDirectory(folder);
                }
                File.WriteAllBytes(path, data);
            }
        }

        // Writes the settings of the package into the folder of the data of
        // the user - but only when there are none yet, so that the settings
        // of the user are not lost by an update.
        private static void CopySettings(string dataFolder)
        {
            try
            {
                if (string.IsNullOrEmpty(dataFolder)) { return; }
                if (!Directory.Exists(dataFolder)) { Directory.CreateDirectory(dataFolder); }

                string path = Path.Combine(dataFolder, "settings.json");
                if (File.Exists(path)) { return; }

                foreach (string line in ManifestLines())
                {
                    string[] parts = line.Split('\t');
                    if (parts.Length < 2) { continue; }
                    if (string.Compare(parts[1].Trim(), "settings.json",
                        StringComparison.OrdinalIgnoreCase) != 0) { continue; }
                    byte[] data = ReadResource(PayloadPrefix + parts[0].Trim());
                    File.WriteAllBytes(path, data);
                    return;
                }
            }
            catch { }
        }

        // The language chosen in the installer becomes the language of the
        // program. Only an explicit choice is applied: an old command line
        // without --language keeps the settings of an existing user, while
        // the packaged defaults are English.
        private static void ApplyLanguage(string dataFolder, string language)
        {
            if (string.IsNullOrEmpty(language) || string.IsNullOrEmpty(dataFolder)) { return; }
            try
            {
                Settings settings = new Settings(dataFolder);
                settings.Language = Languages.Normalize(language);
                settings.Save();
            }
            catch { }
        }

        // The data of the user (the log, the pid file, the settings, the
        // icon of the notification area) belongs to the user and lives in
        // his own folder. The old versions kept it in the folder of the
        // program: the files are moved there, so that the settings of the
        // user are not lost.
        private static void MigrateOldData(string target, string dataFolder)
        {
            string[] names = new string[] {
                "settings.json", "sensor.ico", "sensor-tray.log", "sensor-tray.pid" };
            try
            {
                if (!string.IsNullOrEmpty(dataFolder) && !Directory.Exists(dataFolder))
                {
                    Directory.CreateDirectory(dataFolder);
                }
            }
            catch { }

            // Since version 1.6.0 the data folder is called TemperatureTray.
            // Copy the settings and the tray icon from the previous folder,
            // then remove the old copy so that an uninstall leaves nothing
            // personal behind.
            try
            {
                if (!string.IsNullOrEmpty(dataFolder) &&
                    Paths.Normalize(dataFolder).Equals(Paths.Normalize(Paths.DataFolder()), StringComparison.OrdinalIgnoreCase))
                {
                    string legacyData = Paths.LegacyDataFolder();
                    if (Directory.Exists(legacyData))
                    {
                        bool ready = true;
                        string[] oldNames = new string[] { "settings.json", "sensor.ico", "sensor-tray.log" };
                        foreach (string oldName in oldNames)
                        {
                            try
                            {
                                string oldFile = Path.Combine(legacyData, oldName);
                                string newFile = Path.Combine(dataFolder, oldName);
                                if (File.Exists(oldFile) && !File.Exists(newFile))
                                {
                                    File.Copy(oldFile, newFile, true);
                                }
                            }
                            catch { ready = false; }
                        }
                        if (ready) { try { Directory.Delete(legacyData, true); } catch { } }
                    }
                }
            }
            catch { }

            foreach (string name in names)
            {
                try
                {
                    string oldPath = Path.Combine(target, name);
                    if (!File.Exists(oldPath)) { continue; }
                    if (!string.IsNullOrEmpty(dataFolder))
                    {
                        string newPath = Path.Combine(dataFolder, name);
                        if (!File.Exists(newPath))
                        {
                            File.Copy(oldPath, newPath, true);
                        }
                    }
                    // the file does not belong into the folder of the program
                    File.Delete(oldPath);
                }
                catch { }
            }
        }

        // A copy of the installer is put into the folder of the program.
        //
        // The list of the installed programs needs a file that removes the
        // program. It is this copy - so that the removal works even when the
        // original installer is long gone.
        private static void CopyInstaller(string target)
        {
            try
            {
                string self = "";
                try { self = Assembly.GetExecutingAssembly().Location; } catch { }
                if (string.IsNullOrEmpty(self) || !File.Exists(self)) { return; }

                string copy = Path.Combine(target, SetupFileName);
                // the installer already lies in the folder of the program
                if (string.Equals(Path.GetFullPath(self), Path.GetFullPath(copy),
                    StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
                File.Copy(self, copy, true);
            }
            catch { }
        }

        // Older versions were called Temperature Monitor and kept their
        // installer under the old file name. It is no longer needed after
        // an upgrade and could be confused with the new installer.
        private static void RemoveLegacyInstaller(string target)
        {
            try
            {
                string legacy = Path.Combine(target, "TemperatureMonitor-Setup.exe");
                if (File.Exists(legacy)) { File.Delete(legacy); }
            }
            catch { }
        }

        // The names of all the files of the program, in the order they are
        // written.
        private static string[] ManifestNames()        {
            List<string> result = new List<string>();
            foreach (string line in ManifestLines())
            {
                string[] parts = line.Split('\t');
                if (parts.Length < 2) { continue; }
                result.Add(parts[1]);
            }
            if (result.Count == 0) { throw new Exception("The files of the program are missing."); }
            return result.ToArray();
        }

        // The number of the resource of the file with this name.
        private static string IdOf(string name)
        {
            foreach (string line in ManifestLines())
            {
                string[] parts = line.Split('\t');
                if (parts.Length < 2) { continue; }
                if (string.Compare(parts[1], name, StringComparison.OrdinalIgnoreCase) == 0)
                {
                    return parts[0].Trim();
                }
            }
            return "0";
        }

        // The lines of the list of the files.
        private static string[] ManifestLines()
        {
            Assembly asm = Assembly.GetExecutingAssembly();
            using (Stream ms = asm.GetManifestResourceStream(ManifestResource))
            {
                if (ms == null) { return new string[0]; }
                StreamReader reader = new StreamReader(ms, new UTF8Encoding(false));
                string text = reader.ReadToEnd();
                return text.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            }
        }

        // The bytes of one file of the program. They are compressed, so the
        // installer stays small.
        private static byte[] ReadResource(string name)
        {
            Assembly asm = Assembly.GetExecutingAssembly();
            using (Stream ms = asm.GetManifestResourceStream(name))
            {
                if (ms == null) { throw new Exception("A file of the program is missing: " + name); }
                using (MemoryStream outStream = new MemoryStream())
                {
                    using (GZipStream gz = new GZipStream(ms, CompressionMode.Decompress))
                    {
                        byte[] buffer = new byte[16384];
                        int read;
                        while ((read = gz.Read(buffer, 0, buffer.Length)) > 0)
                        {
                            outStream.Write(buffer, 0, read);
                        }
                    }
                    return outStream.ToArray();
                }
            }
        }

        // The texts of the installer. They are read from the payload file of
        // the requested language: labels.en.json (default), labels.json
        // (Russian) or labels.zh.json (Simplified Chinese).
        public static Dictionary<string, string> LoadLabels()
        {
            return LoadLabels(Languages.English);
        }

        public static Dictionary<string, string> LoadLabels(string language)
        {
            Dictionary<string, string> result = new Dictionary<string, string>();
            string wanted = Path.GetFileName(Languages.FileName(language));
            try
            {
                foreach (string line in ManifestLines())
                {
                    string[] parts = line.Split('\t');
                    if (parts.Length < 2) { continue; }
                    if (string.Compare(parts[1].Trim(), wanted, StringComparison.OrdinalIgnoreCase) != 0) { continue; }
                    byte[] data = ReadResource(PayloadPrefix + parts[0].Trim());
                    string json = new UTF8Encoding(false).GetString(data);
                    Dictionary<string, string> map = Json.ReadStringMap(json);
                    foreach (KeyValuePair<string, string> pair in map)
                    {
                        result[pair.Key] = pair.Value;
                    }
                    break;
                }
            }
            catch { }
            return result;
        }

        // ------------------------------------------------------------------
        // the task of the scheduler
        // ------------------------------------------------------------------

        // The user who is sitting at the machine. It is not always the one
        // who typed the name in the prompt of the rights: the task has to
        // belong to the user of the session.
        public static string InteractiveUser()
        {
            try
            {
                ManagementObjectSearcher searcher =
                    new ManagementObjectSearcher("SELECT * FROM Win32_Process WHERE Name='explorer.exe'");
                foreach (ManagementObject p in searcher.Get())
                {
                    try
                    {
                        object[] args = new object[] { 0, null };
                        uint code = (uint)p.InvokeMethod("GetOwner", args);
                        if (code == 0 && args[1] != null)
                        {
                            string domain = args[2] == null ? "" : args[2].ToString();
                            string user = args[1].ToString();
                            if (domain.Length > 0) { return domain + "\\" + user; }
                            return user;
                        }
                    }
                    catch { }
                }
            }
            catch { }
            try
            {
                return System.Security.Principal.WindowsIdentity.GetCurrent().Name;
            }
            catch { }
            return Environment.UserName;
        }

        // Writes the task that starts the program at every logon. The task
        // runs with administrator rights, so the data of the disk can be read
        // without a prompt at every logon.
        public static void RegisterTask(string target)
        {
            string exe = Path.Combine(target, "TemperatureTray.exe");
            if (!File.Exists(exe)) { throw new Exception("TemperatureTray.exe was not found in the folder."); }

            string user = InteractiveUser();
            string xml = TaskXml(target, exe, user);

            string file = Path.Combine(Path.GetTempPath(), "TemperatureTrayTask.xml");
            File.WriteAllText(file, xml, Encoding.Unicode);

            string output;
            int code = RunTool("schtasks.exe",
                "/Create /TN \"" + TaskName + "\" /XML \"" + file + "\" /F", out output);
            try { File.Delete(file); } catch { }

            if (code != 0)
            {
                throw new Exception("The task could not be registered: " + FirstLine(output));
            }
        }

        // Removes the task of the scheduler. The old tasks of the first
        // versions are removed as well - they pointed at scripts that do not
        // exist any more.
        public static void DeleteTask()
        {
            string output;
            RunTool("schtasks.exe", "/Delete /TN \"" + TaskName + "\" /F", out output);
            string[] old = new string[] {
                "Temperature Server", "Temperature Log Cleanup",
                "LHM Server", "LHM Tray", "LHM Log Cleanup" };
            foreach (string name in old)
            {
                RunTool("schtasks.exe", "/Delete /TN \"" + name + "\" /F", out output);
            }
        }

        // The task as XML. It is written into a file and given to
        // schtasks.exe - that way the task is written by Windows itself.
        private static string TaskXml(string target, string exe, string user)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("<?xml version=\"1.0\" encoding=\"UTF-16\"?>\n");
            sb.Append("<Task version=\"1.3\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">\n");
            sb.Append("  <RegistrationInfo>\n");
            sb.Append("    <Description>Tray icon with live temperature (admin)</Description>\n");
            sb.Append("    <URI>\\" + Escape(TaskName) + "</URI>\n");
            sb.Append("  </RegistrationInfo>\n");
            sb.Append("  <Triggers>\n");
            sb.Append("    <LogonTrigger>\n");
            sb.Append("      <Enabled>true</Enabled>\n");
            sb.Append("      <UserId>" + Escape(user) + "</UserId>\n");
            sb.Append("      <Delay>PT10S</Delay>\n");
            sb.Append("    </LogonTrigger>\n");
            sb.Append("  </Triggers>\n");
            sb.Append("  <Principals>\n");
            sb.Append("    <Principal id=\"Author\">\n");
            sb.Append("      <UserId>" + Escape(user) + "</UserId>\n");
            sb.Append("      <LogonType>InteractiveToken</LogonType>\n");
            sb.Append("      <RunLevel>HighestAvailable</RunLevel>\n");
            sb.Append("    </Principal>\n");
            sb.Append("  </Principals>\n");
            sb.Append("  <Settings>\n");
            sb.Append("    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>\n");
            sb.Append("    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>\n");
            sb.Append("    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>\n");
            sb.Append("    <AllowHardTerminate>true</AllowHardTerminate>\n");
            sb.Append("    <StartWhenAvailable>true</StartWhenAvailable>\n");
            sb.Append("    <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>\n");
            sb.Append("    <IdleSettings><StopOnIdleEnd>false</StopOnIdleEnd><RestartOnIdle>false</RestartOnIdle></IdleSettings>\n");
            sb.Append("    <AllowStartOnDemand>true</AllowStartOnDemand>\n");
            sb.Append("    <Enabled>true</Enabled>\n");
            sb.Append("    <Hidden>false</Hidden>\n");
            sb.Append("    <RunOnlyIfIdle>false</RunOnlyIfIdle>\n");
            sb.Append("    <WakeToRun>false</WakeToRun>\n");
            sb.Append("    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>\n");
            sb.Append("    <Priority>7</Priority>\n");
            sb.Append("    <RestartOnFailure><Interval>PT1M</Interval><Count>3</Count></RestartOnFailure>\n");
            sb.Append("  </Settings>\n");
            sb.Append("  <Actions Context=\"Author\">\n");
            sb.Append("    <Exec>\n");
            sb.Append("      <Command>" + Escape(exe) + "</Command>\n");
            sb.Append("      <Arguments>--replace</Arguments>\n");
            sb.Append("      <WorkingDirectory>" + Escape(target) + "</WorkingDirectory>\n");
            sb.Append("    </Exec>\n");
            sb.Append("  </Actions>\n");
            sb.Append("</Task>\n");
            return sb.ToString();
        }

        // The characters that have a meaning in XML.
        private static string Escape(string value)
        {
            if (value == null) { return ""; }
            return value.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
        }

        // ------------------------------------------------------------------
        // the program itself
        // ------------------------------------------------------------------

        // Starts the program of the installed copy. The copy of the tray that
        // is already running is stopped first, so that the new one can take
        // its place.
        public static void StartProgram(string target)
        {
            string exe = Path.Combine(target, "TemperatureTray.exe");
            if (!File.Exists(exe)) { throw new Exception("TemperatureTray.exe was not found in the folder."); }
            System.Threading.Thread.Sleep(600);

            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = exe;
            psi.Arguments = "--replace";
            psi.WorkingDirectory = target;
            psi.UseShellExecute = false;
            Process.Start(psi);
        }

        // Stops the tray that is running. When a folder is given, only the
        // copies of that folder are stopped.
        public static void StopProgram(string folder)
        {
            Process[] all;
            try { all = Process.GetProcessesByName("TemperatureTray"); }
            catch { return; }

            foreach (Process p in all)
            {
                try
                {
                    if (!string.IsNullOrEmpty(folder))
                    {
                        string path = "";
                        try { path = p.MainModule.FileName; } catch { }
                        if (path.Length == 0) { continue; }
                        if (!path.StartsWith(folder, StringComparison.OrdinalIgnoreCase)) { continue; }
                    }
                    p.Kill();
                    p.WaitForExit(5000);
                }
                catch { }
                finally { try { p.Dispose(); } catch { } }
            }
        }

        // Removes the folder of the installation.
        public static void RemoveFolder(string target)
        {
            if (string.IsNullOrEmpty(target) || !Directory.Exists(target)) { return; }
            try
            {
                foreach (string file in Directory.GetFiles(target))
                {
                    try { File.Delete(file); } catch { }
                }
                foreach (string dir in Directory.GetDirectories(target))
                {
                    try { Directory.Delete(dir, true); } catch { }
                }
                try { Directory.Delete(target, true); } catch { }
            }
            catch { }
        }

        // ------------------------------------------------------------------
        // the folder of the data of the user
        // ------------------------------------------------------------------

        // The folder with the settings, the log and the icon of the user.
        public static string DataFolder()
        {
            return Paths.DataFolder();
        }

        // Removes the data of the user. Only the folder that belongs to this
        // program is touched, and only when it is really in the folder of the
        // local data - never somewhere else.
        public static void RemoveDataFolder(string dataFolder)
        {
            try
            {
                if (string.IsNullOrEmpty(dataFolder)) { return; }
                if (!Directory.Exists(dataFolder)) { return; }

                string local = "";
                try { local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData); }
                catch { }
                if (string.IsNullOrEmpty(local)) { return; }

                string parent = Path.GetDirectoryName(dataFolder.TrimEnd('\\'));
                if (!string.Equals(parent, local.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
                string folderName = Path.GetFileName(dataFolder.TrimEnd('\\'));
                if (!string.Equals(folderName, Paths.DataFolderName, StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(folderName, Paths.LegacyDataFolderName, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }

                // the tray is stopped before, but it may write one more time
                try
                {
                    foreach (string file in Directory.GetFiles(dataFolder))
                    {
                        try { File.Delete(file); } catch { }
                    }
                    Directory.Delete(dataFolder, true);
                }
                catch { }
            }
            catch { }
        }

        // ------------------------------------------------------------------
        // the shortcuts in the menu "Start"
        // ------------------------------------------------------------------

        // The folder of the common menu "Start", where the shortcuts of the
        // programs for all users are.
        private static string StartMenuFolder()
        {
            string programs = "";
            try { programs = Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms); }
            catch { }
            if (string.IsNullOrEmpty(programs)) { return ""; }
            return Path.Combine(programs, "Temperature Tray");
        }

        // Removes the old Start-menu folder left by Temperature Monitor.
        // Only the exact folder that the previous versions created is
        // touched, and never the current one.
        private static void RemoveLegacyShortcuts()
        {
            try
            {
                string programs = "";
                try { programs = Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms); }
                catch { }
                if (string.IsNullOrEmpty(programs)) { return; }
                string legacy = Path.Combine(programs, "Temperature Monitor");
                string current = Path.Combine(programs, "Temperature Tray");
                if (string.Equals(Path.GetFullPath(legacy), Path.GetFullPath(current),
                    StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
                if (!Directory.Exists(legacy)) { return; }
                foreach (string file in Directory.GetFiles(legacy))
                {
                    try { File.Delete(file); } catch { }
                }
                try { Directory.Delete(legacy, true); } catch { }
            }
            catch { }
        }

        // The shortcut in the menu "Start". It is made with the object
        // WScript.Shell of Windows itself, so that no extra library is
        // needed.
        private static void CreateShortcuts(string target)
        {
            try
            {
                string folder = StartMenuFolder();
                if (string.IsNullOrEmpty(folder)) { return; }
                RemoveLegacyShortcuts();
                if (!Directory.Exists(folder)) { Directory.CreateDirectory(folder); }

                string exe = Path.Combine(target, "TemperatureTray.exe");
                if (!File.Exists(exe)) { return; }

                string link = Path.Combine(folder, "Temperature Tray.lnk");
                MakeShortcut(link, exe, target,
                    "Temperature Tray - CPU, SSD and GPU temperatures in the system tray",
                    exe + ",0");

                // the shortcut of the removal, the way the programs of
                // Windows do it: the separate uninstaller when it is there,
                // the installer itself otherwise
                string uninstaller = Path.Combine(target, UninstallFileName);
                string setup = Path.Combine(target, SetupFileName);
                if (File.Exists(uninstaller))
                {
                    MakeShortcut(Path.Combine(folder, "Uninstall Temperature Tray.lnk"),
                        uninstaller, target,
                        "Remove Temperature Tray from this computer",
                        exe + ",0",
                        "--target=\"" + target + "\"");
                }
                else if (File.Exists(setup))
                {
                    MakeShortcut(Path.Combine(folder, "Uninstall Temperature Tray.lnk"),
                        setup, target,
                        "Remove Temperature Tray from this computer",
                        exe + ",0",
                        "--mode=uninstall --target=\"" + target + "\"");
                }
            }
            catch { }
        }

        // Removes the shortcuts of the program from the menu "Start".
        private static void RemoveShortcuts()
        {
            try
            {
                string folder = StartMenuFolder();
                if (string.IsNullOrEmpty(folder)) { return; }
                if (!Directory.Exists(folder)) { return; }
                foreach (string file in Directory.GetFiles(folder))
                {
                    try { File.Delete(file); } catch { }
                }
                try { Directory.Delete(folder, true); } catch { }
            }
            catch { }
        }

        // Makes one shortcut file (.lnk). The object WScript.Shell is used
        // through the late binding, so that no library has to be shipped.
        private static void MakeShortcut(string link, string target, string workDir,
            string description, string icon)
        {
            MakeShortcut(link, target, workDir, description, icon, "");
        }

        private static void MakeShortcut(string link, string target, string workDir,
            string description, string icon, string arguments)
        {
            try
            {
                Type shellType = Type.GetTypeFromProgID("WScript.Shell");
                if (shellType == null) { return; }
                object shell = Activator.CreateInstance(shellType);
                try
                {
                    object shortcut = shellType.InvokeMember("CreateShortcut",
                        BindingFlags.InvokeMethod, null, shell, new object[] { link });
                    if (shortcut == null) { return; }
                    Type linkType = shortcut.GetType();
                    linkType.InvokeMember("TargetPath", BindingFlags.SetProperty, null,
                        shortcut, new object[] { target });
                    linkType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null,
                        shortcut, new object[] { workDir });
                    if (!string.IsNullOrEmpty(arguments))
                    {
                        linkType.InvokeMember("Arguments", BindingFlags.SetProperty, null,
                            shortcut, new object[] { arguments });
                    }
                    if (!string.IsNullOrEmpty(description))
                    {
                        linkType.InvokeMember("Description", BindingFlags.SetProperty, null,
                            shortcut, new object[] { description });
                    }
                    if (!string.IsNullOrEmpty(icon))
                    {
                        linkType.InvokeMember("IconLocation", BindingFlags.SetProperty, null,
                            shortcut, new object[] { icon });
                    }
                    linkType.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
                }
                finally
                {
                    try { Marshal.ReleaseComObject(shell); } catch { }
                }
            }
            catch { }
        }

        // ------------------------------------------------------------------
        // the list of the installed programs
        // ------------------------------------------------------------------

        // The version of the program, as it is written in the file of the
        // installer.
        private static string ProgramVersion()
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
            catch { return "1.0"; }
        }

        // Writes the entry of the program into the list of the installed
        // programs of Windows. The key is in the branch of the machine, so
        // that the entry is shown for every user.
        private static void WriteUninstallEntry(string target)
        {
            try
            {
                Microsoft.Win32.RegistryKey key =
                    Microsoft.Win32.Registry.LocalMachine.CreateSubKey(UninstallKeyPath);
                if (key == null) { return; }
                try
                {
                    string exe = Path.Combine(target, "TemperatureTray.exe");
                    string setup = Path.Combine(target, SetupFileName);
                    string uninstaller = Path.Combine(target, UninstallFileName);

                    // The removal is done by the separate uninstaller when
                    // it is there, by the installer itself otherwise.
                    string uninstallCommand;
                    string quietCommand;
                    if (File.Exists(uninstaller))
                    {
                        uninstallCommand = "\"" + uninstaller + "\" --target=\"" + target + "\"";
                        quietCommand = "\"" + uninstaller + "\" --target=\"" + target + "\" --quiet";
                    }
                    else
                    {
                        uninstallCommand = "\"" + setup + "\" --mode=uninstall --target=\"" + target + "\"";
                        quietCommand = uninstallCommand;
                    }

                    key.SetValue("DisplayName", ProductName, Microsoft.Win32.RegistryValueKind.String);
                    key.SetValue("DisplayVersion", ProgramVersion(), Microsoft.Win32.RegistryValueKind.String);
                    key.SetValue("Publisher", "umd888_lab", Microsoft.Win32.RegistryValueKind.String);
                    key.SetValue("InstallLocation", target, Microsoft.Win32.RegistryValueKind.String);
                    key.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"),
                        Microsoft.Win32.RegistryValueKind.String);
                    key.SetValue("DisplayIcon", exe, Microsoft.Win32.RegistryValueKind.String);
                    key.SetValue("UninstallString", uninstallCommand,
                        Microsoft.Win32.RegistryValueKind.String);
                    key.SetValue("QuietUninstallString", quietCommand,
                        Microsoft.Win32.RegistryValueKind.String);
                    // the size of the program in kilobytes
                    int size = 0;
                    try
                    {
                        if (Directory.Exists(target))
                        {
                            foreach (string file in Directory.GetFiles(target))
                            {
                                try { size += (int)(new FileInfo(file).Length / 1024); } catch { }
                            }
                        }
                    }
                    catch { }
                    key.SetValue("EstimatedSize", size, Microsoft.Win32.RegistryValueKind.DWord);
                    // the program can not be changed and repaired through the
                    // list of the installed programs
                    key.SetValue("NoModify", 1, Microsoft.Win32.RegistryValueKind.DWord);
                    key.SetValue("NoRepair", 1, Microsoft.Win32.RegistryValueKind.DWord);
                }
                finally { key.Close(); }
            }
            catch { }
        }

        // Removes the entry of the program from the list of the installed
        // programs.
        private static void RemoveUninstallEntry()
        {
            try
            {
                Microsoft.Win32.Registry.LocalMachine.DeleteSubKeyTree(UninstallKeyPath);
            }
            catch { }
        }

        // ------------------------------------------------------------------
        // the removal of the installer itself
        // ------------------------------------------------------------------

        // When the installer lies in the folder of the program, it can not be
        // deleted while it runs: Windows keeps the file open. The file is
        // renamed at once and deleted by a command a moment later, when this
        // program has ended.
        private static void DeleteSelf(string target)
        {
            try
            {
                string self = "";
                try { self = Assembly.GetExecutingAssembly().Location; } catch { }
                if (string.IsNullOrEmpty(self)) { return; }
                if (string.IsNullOrEmpty(target)) { return; }

                string folder = Path.GetDirectoryName(self);
                if (!string.Equals(folder.TrimEnd('\\'), target.TrimEnd('\\'),
                    StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
                if (!File.Exists(self)) { return; }

                string moved = self + ".old";
                try { File.Move(self, moved); } catch { return; }

                // The command waits a moment, so that this program has ended
                // and the file is free. It removes the renamed installer and
                // the folder of the program with it.
                string cmd = "/c ping -n 5 127.0.0.1 > nul & del /f /q \"" + moved
                    + "\" & rmdir /s /q \"" + target + "\"";
                string system = Environment.GetFolderPath(Environment.SpecialFolder.System);
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = Path.Combine(system, "cmd.exe");
                psi.Arguments = cmd;
                // The working folder must not be inside the folder that is
                // being removed: Windows can not delete a folder that is
                // the working folder of a process, and an empty folder
                // would stay behind.
                psi.WorkingDirectory = system;
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.WindowStyle = ProcessWindowStyle.Hidden;
                Process.Start(psi);
            }
            catch { }
        }

        // ------------------------------------------------------------------
        // where the program is installed
        // ------------------------------------------------------------------

        private static void RememberInstallPath(string target)
        {
            try
            {
                Microsoft.Win32.RegistryKey key =
                    Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RegistryPath);
                key.SetValue("InstallPath", target);
                key.Close();
            }
            catch { }
        }

        private static void ForgetInstallPath()
        {
            try
            {
                Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(RegistryPath);
            }
            catch { }
        }

        // The folder of the last installation.
        public static string InstalledPath()
        {
            try
            {
                Microsoft.Win32.RegistryKey key =
                    Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RegistryPath);
                if (key != null)
                {
                    string value = key.GetValue("InstallPath") as string;
                    key.Close();
                    if (!string.IsNullOrEmpty(value)) { return value; }
                }
            }
            catch { }

            // the entry of the list of the installed programs knows the place
            // too - it is written into the branch of the machine
            try
            {
                Microsoft.Win32.RegistryKey key =
                    Microsoft.Win32.Registry.LocalMachine.OpenSubKey(UninstallKeyPath);
                if (key != null)
                {
                    string value = key.GetValue("InstallLocation") as string;
                    key.Close();
                    if (!string.IsNullOrEmpty(value)) { return value; }
                }
            }
            catch { }
            return "";
        }

        // The folder that is offered by default: the programs of Windows.
        // It is the place where the programs of all the users are kept, and
        // Windows protects it from writing - that is why the installer asks
        // for the rights of the administrator.
        public static string DefaultPath()
        {
            string programFiles = "";
            try { programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles); }
            catch { }
            if (string.IsNullOrEmpty(programFiles))
            {
                programFiles = Environment.GetEnvironmentVariable("ProgramFiles");
            }
            if (string.IsNullOrEmpty(programFiles)) { programFiles = @"C:\Program Files"; }
            return Path.Combine(programFiles, Paths.DataFolderName);
        }

        // The default folder of versions up to 1.5.4. It is used only to
        // stop and remove the old copy when updating to the new name.
        public static string LegacyPath()
        {
            string programFiles = "";
            try { programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles); }
            catch { }
            if (string.IsNullOrEmpty(programFiles))
            {
                programFiles = Environment.GetEnvironmentVariable("ProgramFiles");
            }
            if (string.IsNullOrEmpty(programFiles)) { programFiles = @"C:\Program Files"; }
            return Path.Combine(programFiles, Paths.LegacyDataFolderName);
        }

        public static bool IsDefaultPath(string path)
        {
            return Paths.Normalize(path).Equals(Paths.Normalize(DefaultPath()), StringComparison.OrdinalIgnoreCase);
        }

        // Is the program started with administrator rights?
        public static bool IsAdministrator()
        {
            try
            {
                System.Security.Principal.WindowsIdentity id =
                    System.Security.Principal.WindowsIdentity.GetCurrent();
                System.Security.Principal.WindowsPrincipal principal =
                    new System.Security.Principal.WindowsPrincipal(id);
                return principal.IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
            }
            catch { return false; }
        }

        // ------------------------------------------------------------------
        // small helpers
        // ------------------------------------------------------------------

        // Runs a program and waits for it. The code of the end is returned,
        // the text of the program is written into output.
        public static int RunTool(string file, string arguments, out string output)
        {
            output = "";
            try
            {
                StringBuilder text = new StringBuilder();
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = file;
                psi.Arguments = arguments;
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.StandardOutputEncoding = Encoding.Default;
                psi.StandardErrorEncoding = Encoding.Default;

                using (Process p = Process.Start(psi))
                {
                    System.Diagnostics.DataReceivedEventHandler onText = delegate(
                        object sender, System.Diagnostics.DataReceivedEventArgs e)
                    {
                        if (e.Data == null) { return; }
                        lock (text) { text.AppendLine(e.Data); }
                    };
                    p.OutputDataReceived += onText;
                    p.ErrorDataReceived += onText;
                    p.BeginOutputReadLine();
                    p.BeginErrorReadLine();

                    p.WaitForExit(60000);
                    // the second wait lets the reader finish the last lines
                    p.WaitForExit();
                    output = text.ToString();
                    return p.ExitCode;
                }
            }
            catch (Exception ex)
            {
                output = ex.Message;
                return -1;
            }
        }

        private static string FirstLine(string text)
        {
            if (text == null) { return ""; }
            string[] lines = text.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            return lines.Length > 0 ? lines[0].Trim() : "";
        }

        // The path in quotes, for the command line.
        public static string Quote(string value)
        {
            if (value == null) { return "\"\""; }
            return "\"" + value + "\"";
        }

        // One argument of the command line. An argument with a space is put
        // in quotes again, and the backslashes before the closing quote are
        // doubled. Without it the second copy would get a broken path like
        // "--target=C:\Program Files\TemperatureMonitor".
        public static string QuoteArg(string value)
        {
            if (value == null) { return "\"\""; }
            if (value.IndexOf(' ') < 0 && value.IndexOf('\t') < 0 && value.IndexOf('"') < 0)
            {
                return value;
            }
            int back = 0;
            for (int i = value.Length - 1; i >= 0 && value[i] == '\\'; i--) { back++; }
            return "\"" + value + new string('\\', back) + "\"";
        }

        // The path without the quotes around it. Windows leaves the quotes
        // in the argument when the value comes from the command line.
        public static string Unquote(string value)
        {
            if (value == null) { return ""; }
            string text = value.Trim();
            if (text.Length >= 2 && text.StartsWith("\"", StringComparison.Ordinal)
                && text.EndsWith("\"", StringComparison.Ordinal))
            {
                text = text.Substring(1, text.Length - 2);
            }
            return text;
        }
    }

    // ----------------------------------------------------------------------
    // The functions of Windows that the installer needs.
    // ----------------------------------------------------------------------

    // The calls to Windows itself.
    public static class Win
    {
        private const int WmNcLButtonDown = 0xA1;
        private const int HtCaption = 2;

        [DllImport("user32.dll")]
        private static extern bool ReleaseCapture();

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        // The window follows the mouse. It is done by Windows itself, so the
        // window moves with the pointer and not a pixel behind it.
        public static void Drag(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) { return; }
            try
            {
                ReleaseCapture();
                SendMessage(hwnd, WmNcLButtonDown, new IntPtr(HtCaption), IntPtr.Zero);
            }
            catch { }
        }
    }

    // ----------------------------------------------------------------------
    // The window of the installer.
    // ----------------------------------------------------------------------

    // A check box in the Fluent look: a small rounded square with a white
    // tick in the accent colour. The ordinary check box of Windows Forms is
    // drawn by the old style and looks foreign among the light surface and
    // the rounded buttons.
    public sealed class FluentCheckBox : CheckBox
    {
        public FluentCheckBox()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw |
                     ControlStyles.SupportsTransparentBackColor, true);
            SetStyle(ControlStyles.Opaque, false);
            BackColor = Color.Transparent;
            Cursor = Cursors.Hand;
        }

        protected override void OnCheckedChanged(EventArgs e)
        {
            base.OnCheckedChanged(e);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            // the colour of the window under the control
            Color behind = Color.FromArgb(249, 249, 249);
            Control c = Parent;
            while (c != null)
            {
                if (c.BackColor.A != 0) { behind = c.BackColor; break; }
                c = c.Parent;
            }
            using (SolidBrush b = new SolidBrush(behind))
            {
                g.FillRectangle(b, ClientRectangle);
            }

            int size = Dpi.Px(16);
            if (size > Height - 2) { size = Height - 2; }
            int top = (Height - size) / 2;
            Rectangle box = new Rectangle(0, top, size - 1, size - 1);
            using (GraphicsPath path = FluentMenuRenderer.RoundedPath(box, Dpi.Px(3)))
            {
                if (Checked)
                {
                    using (SolidBrush b = new SolidBrush(FluentMenuRenderer.Accent))
                    {
                        g.FillPath(b, path);
                    }
                    using (Pen pen = new Pen(Color.White, Dpi.Pf(1.8f)))
                    {
                        pen.StartCap = LineCap.Round;
                        pen.EndCap = LineCap.Round;
                        int cx = box.Left + (box.Width / 2);
                        int cy = box.Top + (box.Height / 2);
                        int d = box.Width / 4;
                        g.DrawLines(pen, new Point[] {
                            new Point(cx - d, cy),
                            new Point(cx - (d / 3), cy + (d * 3 / 4)),
                            new Point(cx + d, cy - d) });
                    }
                }
                else
                {
                    using (SolidBrush b = new SolidBrush(Color.White))
                    {
                        g.FillPath(b, path);
                    }
                    using (Pen pen = new Pen(Color.FromArgb(150, 150, 150), 1f))
                    {
                        g.DrawPath(pen, path);
                    }
                }
            }

            int left = size + Dpi.Px(8);
            Rectangle textRect = new Rectangle(left, 0, Width - left, Height);
            TextRenderer.DrawText(g, Text, Font, textRect,
                Enabled ? ForeColor : FluentMenuRenderer.TextMuted,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
                TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine |
                TextFormatFlags.EndEllipsis);
        }
    }

    // The look is the same as the menu of the program: a light surface,
    // rounded corners, thin lines and one quiet blue button.
    public sealed class SetupWindow : Form
    {
        private readonly TextBox folderBox;
        private readonly CheckBox boxAutostart;
        private readonly CheckBox boxRunNow;
        private readonly Label statusLabel;
        private readonly Label titleLabel;
        private readonly Label subLabel;
        private readonly Label folderLabel;
        private readonly Label languageLabel;
        private readonly ComboBox languageBox;
        private readonly PictureBox mark;
        private readonly Button buttonInstall;
        private readonly Button buttonRemove;
        private readonly Button buttonCancel;
        private readonly FluentButton buttonBrowse;
        private readonly CloseGlyph buttonClose;
        private readonly System.Windows.Forms.Timer timer;
        private readonly System.Windows.Forms.Timer closer;

        private Dictionary<string, string> texts;
        private string language = Languages.English;
        private string resultFile;
        private string workerMode;
        private bool busy;

        public SetupWindow()
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;
            ShowInTaskbar = true;
            MaximizeBox = false;
            MinimizeBox = false;
            KeyPreview = true;

            int width = 470;
            int height = 332;
            ClientSize = new Size(Dpi.Px(width), Dpi.Px(height));
            BackColor = FluentMenuRenderer.Surface;
            ForeColor = FluentMenuRenderer.Text;
            Font = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
            DoubleBuffered = true;
            // The icon of the window in the task bar and in the list of the
            // windows: the same mark as the program.
            try { Icon = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            texts = Installer.LoadLabels(language);
            // The title of the window: it is shown in the task bar and in the
            // list of the windows.
            Text = TextOf("setupTitle", "Temperature Tray Setup");

            // --- the head with the mark of the program -----------------------------
            mark = new PictureBox();
            mark.Location = new Point(Dpi.Px(22), Dpi.Px(20));
            mark.Size = new Size(Dpi.Px(44), Dpi.Px(44));
            mark.SizeMode = PictureBoxSizeMode.Zoom;
            try
            {
                Bitmap picture = TempIcon.BuildAppBitmap(Dpi.Px(44));
                if (picture != null) { mark.Image = picture; }
            }
            catch { }
            Controls.Add(mark);

            titleLabel = new Label();
            titleLabel.Text = TextOf("setupTitle", "Temperature Tray Setup");
            titleLabel.Font = new Font("Segoe UI", 11F, FontStyle.Regular, GraphicsUnit.Point);
            titleLabel.ForeColor = FluentMenuRenderer.TextStrong;
            titleLabel.AutoSize = false;
            titleLabel.Location = new Point(Dpi.Px(80), Dpi.Px(24));
            titleLabel.Size = new Size(Dpi.Px(width - 130), Dpi.Px(22));
            titleLabel.BackColor = Color.Transparent;
            titleLabel.MouseDown += delegate { DragWindow(); };
            Controls.Add(titleLabel);

            subLabel = new Label();
            subLabel.Text = TextOf("setupSubtitle", "CPU, SSD and GPU temperatures in your system tray");
            subLabel.Font = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
            subLabel.ForeColor = FluentMenuRenderer.TextMuted;
            subLabel.AutoSize = false;
            subLabel.Location = new Point(Dpi.Px(80), Dpi.Px(48));
            subLabel.Size = new Size(Dpi.Px(width - 130), Dpi.Px(18));
            subLabel.BackColor = Color.Transparent;
            subLabel.MouseDown += delegate { DragWindow(); };
            Controls.Add(subLabel);

            buttonClose = new CloseGlyph();
            buttonClose.Location = new Point(Dpi.Px(width - 46), Dpi.Px(20));
            buttonClose.Size = new Size(Dpi.Px(28), Dpi.Px(28));
            buttonClose.Click += delegate { if (!busy) { Close(); } };
            Controls.Add(buttonClose);

            // --- the language of the installer and of the program ---------------
            languageLabel = new Label();
            languageLabel.Text = TextOf("setupLanguage", "Installer language:");
            languageLabel.Font = CaptionFont(language);
            languageLabel.ForeColor = FluentMenuRenderer.Text;
            languageLabel.AutoSize = false;
            languageLabel.Location = new Point(Dpi.Px(22), Dpi.Px(95));
            languageLabel.Size = new Size(Dpi.Px(140), Dpi.Px(20));
            languageLabel.BackColor = Color.Transparent;
            Controls.Add(languageLabel);

            languageBox = new ComboBox();
            languageBox.DropDownStyle = ComboBoxStyle.DropDownList;
            languageBox.FlatStyle = FlatStyle.Flat;
            languageBox.Font = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
            languageBox.Location = new Point(Dpi.Px(170), Dpi.Px(89));
            languageBox.Size = new Size(Dpi.Px(width - 22 - 170), Dpi.Px(28));
            // The names are written in their own language, so they can be
            // found regardless of the currently selected interface.
            languageBox.Items.Add(Languages.DisplayName(Languages.English));
            languageBox.Items.Add(Languages.DisplayName(Languages.Russian));
            languageBox.Items.Add(Languages.DisplayName(Languages.Chinese));
            languageBox.SelectedIndex = 0;
            languageBox.AccessibleName = languageLabel.Text;
            languageBox.SelectedIndexChanged += OnLanguageChanged;
            Controls.Add(languageBox);

            // --- the folder of the installation -------------------------------------
            folderLabel = new Label();
            folderLabel.Text = TextOf("setupFolder", "Folder of the installation:");
            folderLabel.Font = CaptionFont(language);
            folderLabel.ForeColor = FluentMenuRenderer.Text;
            folderLabel.AutoSize = false;
            folderLabel.Location = new Point(Dpi.Px(22), Dpi.Px(128));
            folderLabel.Size = new Size(Dpi.Px(width - 44), Dpi.Px(18));
            folderLabel.BackColor = Color.Transparent;
            Controls.Add(folderLabel);

            folderBox = new TextBox();
            folderBox.Text = DefaultFolder();
            folderBox.Location = new Point(Dpi.Px(22), Dpi.Px(150));
            folderBox.Size = new Size(Dpi.Px(width - 44 - 96), Dpi.Px(24));
            folderBox.Font = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
            folderBox.BorderStyle = BorderStyle.FixedSingle;
            // A folder typed by hand must turn the Remove button on or off
            // the same way as a folder chosen with the Browse button.
            folderBox.TextChanged += delegate { if (!busy) { UpdateButtons(); } };
            Controls.Add(folderBox);


            buttonBrowse = new FluentButton();
            buttonBrowse.Text = TextOf("setupBrowse", "Browse...");
            // The same height as the buttons at the bottom, so that all the
            // buttons of the window look alike.
            buttonBrowse.Location = new Point(Dpi.Px(width - 22 - 88), Dpi.Px(147));
            buttonBrowse.Size = new Size(Dpi.Px(88), Dpi.Px(30));
            buttonBrowse.CornerRadius = Dpi.Px(4);
            buttonBrowse.LineColor = FluentMenuRenderer.Border;
            buttonBrowse.BackColor = FluentMenuRenderer.Surface;
            buttonBrowse.ForeColor = FluentMenuRenderer.Text;
            buttonBrowse.Cursor = Cursors.Hand;
            buttonBrowse.Click += OnBrowse;
            Controls.Add(buttonBrowse);

            // --- the options --------------------------------------------------------
            boxAutostart = new FluentCheckBox();
            boxAutostart.Text = TextOf("setupAutostart", "Start together with Windows");
            boxAutostart.Checked = true;
            boxAutostart.AutoSize = false;
            boxAutostart.Location = new Point(Dpi.Px(22), Dpi.Px(188));
            boxAutostart.Size = new Size(Dpi.Px(width - 44), Dpi.Px(22));
            boxAutostart.ForeColor = FluentMenuRenderer.Text;
            boxAutostart.BackColor = Color.Transparent;
            Controls.Add(boxAutostart);

            boxRunNow = new FluentCheckBox();
            boxRunNow.Text = TextOf("setupRunNow", "Start the program now");
            boxRunNow.Checked = true;
            boxRunNow.AutoSize = false;
            boxRunNow.Location = new Point(Dpi.Px(22), Dpi.Px(214));
            boxRunNow.Size = new Size(Dpi.Px(width - 44), Dpi.Px(22));
            boxRunNow.ForeColor = FluentMenuRenderer.Text;
            boxRunNow.BackColor = Color.Transparent;
            Controls.Add(boxRunNow);

            statusLabel = new Label();
            statusLabel.Text = "";
            statusLabel.Font = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
            statusLabel.ForeColor = FluentMenuRenderer.TextMuted;
            statusLabel.AutoSize = false;
            statusLabel.Location = new Point(Dpi.Px(22), Dpi.Px(242));
            statusLabel.Size = new Size(Dpi.Px(width - 44), Dpi.Px(24));
            statusLabel.BackColor = Color.Transparent;
            Controls.Add(statusLabel);

            // --- the buttons --------------------------------------------------------
            buttonInstall = MakeButton(TextOf("setupInstall", "Install"), true);
            buttonInstall.Size = new Size(Dpi.Px(104), Dpi.Px(30));
            buttonInstall.Location = new Point(Dpi.Px(width - 22 - 104), Dpi.Px(height - 50));
            buttonInstall.Click += OnInstall;
            Controls.Add(buttonInstall);

            buttonRemove = MakeButton(TextOf("setupRemove", "Remove"), false);
            buttonRemove.Size = new Size(Dpi.Px(96), Dpi.Px(30));
            buttonRemove.Location = new Point(Dpi.Px(width - 22 - 104 - 8 - 96), Dpi.Px(height - 50));
            buttonRemove.Click += OnRemove;
            Controls.Add(buttonRemove);

            buttonCancel = MakeButton(TextOf("setupCancel", "Cancel"), false);
            buttonCancel.Size = new Size(Dpi.Px(88), Dpi.Px(30));
            buttonCancel.Location = new Point(Dpi.Px(width - 22 - 104 - 8 - 96 - 8 - 88), Dpi.Px(height - 50));
            buttonCancel.DialogResult = DialogResult.Cancel;
            buttonCancel.Click += delegate { if (!busy) { Close(); } };
            Controls.Add(buttonCancel);

            AcceptButton = buttonInstall;
            CancelButton = buttonCancel;

            timer = new System.Windows.Forms.Timer();
            timer.Interval = 150;
            timer.Tick += OnTick;

            closer = new System.Windows.Forms.Timer();
            closer.Interval = 1400;
            closer.Tick += delegate { closer.Stop(); Close(); };

            UpdateButtons();
        }

        // The folder that is written into the box: the place of the last
        // installation, or the usual one.
        private static string DefaultFolder()
        {
            string installed = Installer.InstalledPath();
            if (!string.IsNullOrEmpty(installed) && Directory.Exists(installed))
            {
                // The default folder of the old name is not reused: the new
                // installer moves the program into TemperatureTray.
                if (Paths.Normalize(installed).Equals(Paths.Normalize(Installer.LegacyPath()),
                    StringComparison.OrdinalIgnoreCase))
                {
                    return Installer.DefaultPath();
                }
                return installed;
            }
            return Installer.DefaultPath();
        }

        // A button of the window: flat, quiet, with a thin border.
        private static Button MakeButton(string text, bool primary)
        {
            FluentButton b = new FluentButton();
            b.Text = text;
            b.CornerRadius = Dpi.Px(4);
            b.LineColor = primary ? FluentMenuRenderer.Accent : FluentMenuRenderer.Border;
            b.BackColor = primary ? FluentMenuRenderer.Accent : FluentMenuRenderer.Surface;
            b.ForeColor = primary ? Color.White : FluentMenuRenderer.Text;
            b.Cursor = Cursors.Hand;
            b.UseVisualStyleBackColor = false;
            return b;
        }

        // The text of the installer from the file of the chosen language.
        private string TextOf(string key, string fallback)
        {
            string value;
            if (texts != null && texts.TryGetValue(key, out value) && !string.IsNullOrEmpty(value))
            {
                return value;
            }
            return fallback;
        }

        // The text with one value put into the place of {0}.
        private string TextOf(string key, string fallback, string arg)
        {
            string text = TextOf(key, fallback);
            int at = text.IndexOf("{0}", StringComparison.Ordinal);
            if (at < 0) { return text; }
            return text.Substring(0, at) + arg + text.Substring(at + 3);
        }

        // The user has chosen another language in the drop-down list: load
        // its texts and update every caption of the window at once.
        private void OnLanguageChanged(object sender, EventArgs e)
        {
            if (busy || languageBox.SelectedIndex < 0) { return; }
            string code;
            if (languageBox.SelectedIndex == 1) { code = Languages.Russian; }
            else if (languageBox.SelectedIndex == 2) { code = Languages.Chinese; }
            else { code = Languages.English; }
            if (code == language) { return; }
            language = code;
            texts = Installer.LoadLabels(language);
            ApplyTexts();
        }

        // Puts the texts of the current language into all the controls.
        private void ApplyTexts()
        {
            Text = TextOf("setupTitle", "Temperature Tray Setup");
            titleLabel.Text = TextOf("setupTitle", "Temperature Tray Setup");
            subLabel.Text = TextOf("setupSubtitle", "CPU, SSD and GPU temperatures in your system tray");
            languageLabel.Text = TextOf("setupLanguage", "Installer language:");
            languageBox.AccessibleName = languageLabel.Text;
            folderLabel.Text = TextOf("setupFolder", "Folder of the installation:");
            Font caption = CaptionFont(language);
            languageLabel.Font = caption;
            folderLabel.Font = caption;
            buttonBrowse.Text = TextOf("setupBrowse", "Browse...");
            boxAutostart.Text = TextOf("setupAutostart", "Start together with Windows");
            boxRunNow.Text = TextOf("setupRunNow", "Start the program now");
            buttonInstall.Text = TextOf("setupInstall", "Install");
            buttonRemove.Text = TextOf("setupRemove", "Remove");
            buttonCancel.Text = TextOf("setupCancel", "Cancel");
            if (!busy)
            {
                statusLabel.ForeColor = FluentMenuRenderer.TextMuted;
                statusLabel.Text = "";
            }
            Invalidate();
        }

        // The two section captions are bold. Chinese uses its own bold face:
        // Segoe UI Bold has no CJK glyphs, and synthetic bolding of the
        // fallback font breaks the shapes of the characters.
        private static Font CaptionFont(string language)
        {
            if (Languages.Normalize(language) == Languages.Chinese)
            {
                return new Font("Microsoft YaHei UI", 9F, FontStyle.Bold, GraphicsUnit.Point);
            }
            return new Font("Segoe UI", 9F, FontStyle.Bold, GraphicsUnit.Point);
        }

        private void OnBrowse(object sender, EventArgs e)
        {
            try
            {
                FolderBrowserDialog dialog = new FolderBrowserDialog();
                dialog.Description = TextOf("setupFolder", "Folder of the installation:");
                dialog.SelectedPath = folderBox.Text;
                dialog.ShowNewFolderButton = true;
                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    folderBox.Text = dialog.SelectedPath;
                }
                dialog.Dispose();
            }
            catch { }
            UpdateButtons();
        }

        private void UpdateButtons()
        {
            bool hasProgram = false;
            try
            {
                hasProgram = File.Exists(Path.Combine(folderBox.Text.Trim(), "TemperatureTray.exe"));
            }
            catch { }
            buttonRemove.Enabled = !busy && hasProgram;
            // While the work is going on the whole form is blocked: a
            // second press of any button would start a second copy of the
            // worker and two copies would write into the same folder.
            buttonInstall.Enabled = !busy;
            buttonCancel.Enabled = !busy;
            buttonBrowse.Enabled = !busy;
            folderBox.Enabled = !busy;
            boxAutostart.Enabled = !busy;
            boxRunNow.Enabled = !busy;
            languageLabel.Enabled = !busy;
            languageBox.Enabled = !busy;
        }

        private void OnInstall(object sender, EventArgs e)
        {
            string target = folderBox.Text.Trim();
            if (target.Length == 0)
            {
                statusLabel.ForeColor = FluentMenuRenderer.Text;
                statusLabel.Text = TextOf("setupNoFolder", "Choose the folder of the installation.");
                return;
            }
            StartWorker("install", target);
        }

        private void OnRemove(object sender, EventArgs e)
        {
            string target = folderBox.Text.Trim();
            FluentConfirm confirm = new FluentConfirm(
                TextOf("setupAskRemove", "Remove the program and its task?"),
                TextOf("setupRemove", "Remove"), TextOf("setupCancel", "Cancel"));
            if (confirm.ShowDialog(this) != DialogResult.OK) { return; }
            StartWorker("uninstall", target);
        }

        // Starts the second copy of the installer, which does the work with
        // administrator rights.
        private void StartWorker(string mode, string target)
        {
            // The path without a trailing backslash: inside the quotes of
            // the command line a backslash before the quote would break the
            // argument.
            string clean = target;
            try
            {
                clean = Path.GetFullPath(target);
                if (clean.Length > 3) { clean = clean.TrimEnd('\\'); }
            }
            catch { clean = target; }

            // The root of a disk is not a folder for the program: its removal
            // would mean the deletion of the whole disk.
            string root = "";
            try { root = Path.GetPathRoot(clean); } catch { }
            if (!string.IsNullOrEmpty(root) &&
                string.Equals(clean.TrimEnd('\\'), root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
            {
                statusLabel.ForeColor = Color.FromArgb(190, 50, 50);
                statusLabel.Text = TextOf("setupBadFolder", "Choose a folder, not the root of a disk.");
                return;
            }

            resultFile = Path.Combine(Path.GetTempPath(),
                "TemperatureTraySetup-" + Guid.NewGuid().ToString("N") + ".txt");

            string arguments = "--mode=" + mode
                + " --target=" + Installer.Quote(clean)
                + " --data=" + Installer.Quote(Installer.DataFolder())
                + " --result=" + Installer.Quote(resultFile)
                + " --language=" + Installer.Quote(language);
            if (!boxAutostart.Checked) { arguments += " --no-autostart"; }
            if (!boxRunNow.Checked) { arguments += " --no-run"; }

            workerMode = mode;
            busy = true;
            UpdateButtons();
            statusLabel.ForeColor = FluentMenuRenderer.TextMuted;
            statusLabel.Text = TextOf("setupWaitAdmin", "Waiting for the rights of the administrator...");

            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = Application.ExecutablePath;
                psi.Arguments = arguments;
                psi.WorkingDirectory = Path.GetDirectoryName(Application.ExecutablePath);
                psi.UseShellExecute = true;
                if (!Installer.IsAdministrator())
                {
                    psi.Verb = "runas";
                }
                Process.Start(psi);
                timer.Start();
            }
            catch (Exception ex)
            {
                busy = false;
                UpdateButtons();
                statusLabel.ForeColor = Color.FromArgb(190, 50, 50);
                statusLabel.Text = TextOf("setupError", "Error: {0}", ex.Message);
            }
        }

        // Reads the file with the state of the work and shows what it says.
        private void OnTick(object sender, EventArgs e)
        {
            string[] lines;
            try
            {
                lines = File.ReadAllLines(resultFile, Encoding.UTF8);
            }
            catch { return; }

            bool done = false;
            string error = null;
            foreach (string line in lines)
            {
                int tab = line.IndexOf('\t');
                if (tab < 0) { continue; }
                string kind = line.Substring(0, tab);
                string value = line.Substring(tab + 1).Trim();
                if (kind == "progress")
                {
                    statusLabel.ForeColor = FluentMenuRenderer.TextMuted;
                    statusLabel.Text = StepText(value);
                }
                else if (kind == "done")
                {
                    done = true;
                    if (value != "ok") { error = value; }
                }
            }

            if (!done) { return; }
            timer.Stop();
            busy = false;
            // The file with the state is not needed any more.
            try { File.Delete(resultFile); } catch { }

            if (error == null)
            {
                statusLabel.ForeColor = FluentMenuRenderer.TextMuted;
                statusLabel.Text = workerMode == "uninstall"
                    ? TextOf("setupRemoved", "The program is removed.")
                    : TextOf("setupDone", "The program is installed.");
                closer.Start();
            }
            else
            {
                string message = error.StartsWith("error:", StringComparison.OrdinalIgnoreCase)
                    ? error.Substring(6) : error;
                statusLabel.ForeColor = Color.FromArgb(190, 50, 50);
                statusLabel.Text = TextOf("setupError", "Error: {0}", message);
                UpdateButtons();
            }
        }

        // The text of a step of the work.
        private string StepText(string step)
        {
            if (step == "preparing") { return TextOf("setupStepPrepare", "Preparing..."); }
            if (step == "copying") { return TextOf("setupStepCopy", "Copying the files..."); }
            if (step == "task") { return TextOf("setupStepTask", "Setting up the autostart..."); }
            if (step == "shortcuts") { return TextOf("setupStepShortcuts", "Creating the shortcuts..."); }
            if (step == "starting") { return TextOf("setupStepStart", "Starting the program..."); }
            if (step == "removing") { return TextOf("setupStepRemove", "Removing the program..."); }
            return step;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (GraphicsPath p = FluentMenuRenderer.RoundedPath(
                       new Rectangle(0, 0, Width - 1, Height - 1), Dpi.Px(8)))
            using (Pen pen = new Pen(FluentMenuRenderer.Border, 1f))
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                e.Graphics.DrawPath(pen, p);
            }
            // the thin line under the head
            using (Pen pen = new Pen(FluentMenuRenderer.Line, 1f))
            {
                int y = Dpi.Px(78);
                e.Graphics.DrawLine(pen, Dpi.Px(22), y, Width - Dpi.Px(22), y);
            }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            FluentCorners.Round(Handle);
        }

        // The window can be moved by its head.
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left) { DragWindow(); }
        }

        internal void DragWindow()
        {
            Win.Drag(Handle);
        }
    }

    // The cross that closes the window. It is drawn, not a picture.
    public sealed class CloseGlyph : Control
    {
        public CloseGlyph()
        {
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint
                | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            // The plain control does not know a transparent background - it
            // has to be told before the colour is set.
            SetStyle(ControlStyles.SupportsTransparentBackColor, true);
            SetStyle(ControlStyles.Opaque, false);
            BackColor = Color.Transparent;
            Cursor = Cursors.Hand;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            int size = Math.Min(Width, Height);
            int left = (Width - size) / 2;
            int top = (Height - size) / 2;
            int inset = size / 4;
            Color color = Enabled ? FluentMenuRenderer.Arrow : FluentMenuRenderer.TextMuted;
            using (Pen pen = new Pen(color, 1.2f))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                e.Graphics.DrawLine(pen, left + inset, top + inset, left + size - inset, top + size - inset);
                e.Graphics.DrawLine(pen, left + size - inset, top + inset, left + inset, top + size - inset);
            }
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            BackColor = FluentMenuRenderer.AccentSoft;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            BackColor = Color.Transparent;
            Invalidate();
        }
    }

    // A small window that asks a question. The look is the same as the
    // window of the installer.
    public sealed class FluentConfirm : Form
    {
        private readonly FluentButton ok;
        private readonly FluentButton cancel;

        public FluentConfirm(string question, string okText, string cancelText)
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            MaximizeBox = false;
            MinimizeBox = false;
            ClientSize = new Size(Dpi.Px(360), Dpi.Px(148));
            BackColor = FluentMenuRenderer.Surface;
            Font = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point);

            Label title = new Label();
            title.Text = question;
            title.ForeColor = FluentMenuRenderer.TextStrong;
            title.AutoSize = false;
            title.Location = new Point(Dpi.Px(22), Dpi.Px(22));
            title.Size = new Size(Dpi.Px(316), Dpi.Px(44));
            title.BackColor = Color.Transparent;
            Controls.Add(title);

            ok = new FluentButton();
            ok.Text = okText;
            ok.Location = new Point(Dpi.Px(170), Dpi.Px(96));
            ok.Size = new Size(Dpi.Px(80), Dpi.Px(30));
            ok.CornerRadius = Dpi.Px(4);
            ok.BackColor = FluentMenuRenderer.Accent;
            ok.ForeColor = Color.White;
            ok.UseVisualStyleBackColor = false;
            ok.Cursor = Cursors.Hand;
            ok.Click += delegate { DialogResult = DialogResult.OK; Close(); };
            Controls.Add(ok);

            cancel = new FluentButton();
            cancel.Text = cancelText;
            cancel.Location = new Point(Dpi.Px(258), Dpi.Px(96));
            cancel.Size = new Size(Dpi.Px(80), Dpi.Px(30));
            cancel.CornerRadius = Dpi.Px(4);
            cancel.BackColor = FluentMenuRenderer.Surface;
            cancel.ForeColor = FluentMenuRenderer.Text;
            cancel.UseVisualStyleBackColor = false;
            cancel.Cursor = Cursors.Hand;
            cancel.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };
            Controls.Add(cancel);

            AcceptButton = ok;
            CancelButton = cancel;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (GraphicsPath p = FluentMenuRenderer.RoundedPath(
                       new Rectangle(0, 0, Width - 1, Height - 1), Dpi.Px(8)))
            using (Pen pen = new Pen(FluentMenuRenderer.Border, 1f))
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                e.Graphics.DrawPath(pen, p);
            }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            FluentCorners.Round(Handle);
        }
    }
}
