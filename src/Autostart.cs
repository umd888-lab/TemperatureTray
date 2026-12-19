namespace TemperatureTray
{
    using System;
    using System.Diagnostics;
    using System.IO;
    using System.Runtime.InteropServices;
    using System.Text;

    // The autostart of the program.
    //
    // The tray is started by the scheduled task "Temperature Tray" at every
    // logon. The user can switch that autostart on and off from the menu.
    //
    // The task is read through the COM interface of the scheduler
    // (Schedule.Service): the cmdlet Get-ScheduledTask needs about a second,
    // which would freeze the menu. The COM interface answers in a few
    // milliseconds.
    public static class Autostart
    {
        public const string TaskName = "Temperature Tray";

        // $true  - the task is registered and enabled
        // $false - the task is registered, but disabled
        // $null  - the task is not registered at all
        public static bool? GetState()
        {
            try
            {
                Type serviceType = Type.GetTypeFromProgID("Schedule.Service");
                if (serviceType == null) { return null; }
                object service = Activator.CreateInstance(serviceType);
                try
                {
                    serviceType.InvokeMember("Connect", System.Reflection.BindingFlags.InvokeMethod,
                        null, service, null);
                    object folder = serviceType.InvokeMember("GetFolder", System.Reflection.BindingFlags.InvokeMethod,
                        null, service, new object[] { "\\" });
                    // GetFolder throws when the folder does not exist
                    object task = null;
                    try
                    {
                        task = serviceType.InvokeMember("GetTask", System.Reflection.BindingFlags.InvokeMethod,
                            null, folder, new object[] { TaskName });
                    }
                    catch { return null; }
                    if (task == null) { return null; }
                    object enabled = serviceType.InvokeMember("Enabled", System.Reflection.BindingFlags.GetProperty,
                        null, task, null);
                    return Convert.ToBoolean(enabled);
                }
                finally
                {
                    try { Marshal.ReleaseComObject(service); } catch { }
                }
            }
            catch
            {
                return null;
            }
        }

        // Makes sure that the task starts the program with the switch
        // --replace: the program then takes the place of a tray that is
        // already running instead of leaving it alone.
        //
        // This is the repair of an installation that was made with an older
        // version of install-autostart.ps1. It needs administrator rights,
        // so it is only done when the program runs with them.
        public static bool EnsureReplaceArgument(string exePath)
        {
            try
            {
                Type serviceType = Type.GetTypeFromProgID("Schedule.Service");
                if (serviceType == null) { return false; }
                object service = Activator.CreateInstance(serviceType);
                try
                {
                    serviceType.InvokeMember("Connect", System.Reflection.BindingFlags.InvokeMethod,
                        null, service, null);
                    object folder = serviceType.InvokeMember("GetFolder", System.Reflection.BindingFlags.InvokeMethod,
                        null, service, new object[] { "\\" });
                    object task = null;
                    try
                    {
                        task = serviceType.InvokeMember("GetTask", System.Reflection.BindingFlags.InvokeMethod,
                            null, folder, new object[] { TaskName });
                    }
                    catch { return false; }
                    if (task == null) { return false; }

                    object definition = serviceType.InvokeMember("Definition",
                        System.Reflection.BindingFlags.GetProperty, null, task, null);
                    object actions = serviceType.InvokeMember("Actions",
                        System.Reflection.BindingFlags.GetProperty, null, definition, null);
                    int count = (int)serviceType.InvokeMember("Count",
                        System.Reflection.BindingFlags.GetProperty, null, actions, null);

                    bool changed = false;
                    for (int i = 1; i <= count; i++)
                    {
                        object action = serviceType.InvokeMember("Item",
                            System.Reflection.BindingFlags.GetProperty, null, actions, new object[] { i });
                        string path = (string)serviceType.InvokeMember("Path",
                            System.Reflection.BindingFlags.GetProperty, null, action, null);
                        string arguments = (string)serviceType.InvokeMember("Arguments",
                            System.Reflection.BindingFlags.GetProperty, null, action, null);
                        if (arguments == null) { arguments = ""; }
                        if (path == null) { continue; }
                        if (!string.Equals(path, exePath, StringComparison.OrdinalIgnoreCase)) { continue; }
                        if (arguments.IndexOf("--replace", StringComparison.OrdinalIgnoreCase) >= 0) { continue; }
                        changed = true;
                    }
                    if (!changed) { return true; }
                }
                finally
                {
                    try { Marshal.ReleaseComObject(service); } catch { }
                }

                // The task is written again with the new argument. The
                // cmdlets are used here: they are the only way that works
                // without the COM libraries of the scheduler.
                string dir = Path.GetDirectoryName(exePath);
                string command =
                    "Set-ScheduledTask -TaskName '" + TaskName + "' -Action " +
                    "(New-ScheduledTaskAction -Execute '" + Quote(exePath) + "' -Argument '--replace' " +
                    "-WorkingDirectory '" + Quote(dir) + "')";

                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = "powershell.exe";
                psi.Arguments = "-NoProfile -ExecutionPolicy Bypass -Command \"" + command + "\"";
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.WindowStyle = ProcessWindowStyle.Hidden;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;

                using (Process proc = new Process())
                {
                    proc.StartInfo = psi;
                    proc.Start();
                    string errors = proc.StandardError.ReadToEnd();
                    proc.WaitForExit(15000);
                    if (proc.ExitCode == 0)
                    {
                        Log.Write("The task now starts the program with --replace");
                        return true;
                    }
                    Log.Write("The task could not be repaired: " + errors.Trim());
                    return false;
                }
            }
            catch (Exception ex)
            {
                Log.Write("The task could not be repaired: " + ex.Message);
                return false;
            }
        }

        // Puts a value in single quotes for the command line of PowerShell.
        private static string Quote(string value)
        {
            if (value == null) { return ""; }
            return value.Replace("'", "''");
        }

        // Switches the autostart on or off.
        public static bool SetState(bool enabled)
        {
            // The cmdlets are used here: they are the only way that works
            // from a program without the COM libraries of the scheduler.
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = "powershell.exe";
                psi.Arguments = "-NoProfile -ExecutionPolicy Bypass -Command \"" +
                    (enabled
                        ? "Enable-ScheduledTask -TaskName '" + TaskName + "'"
                        : "Disable-ScheduledTask -TaskName '" + TaskName + "'") +
                    " | Out-Null\"";
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.WindowStyle = ProcessWindowStyle.Hidden;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;

                using (Process proc = new Process())
                {
                    proc.StartInfo = psi;
                    proc.Start();
                    string errors = proc.StandardError.ReadToEnd();
                    proc.WaitForExit(15000);
                    if (proc.ExitCode == 0) { return true; }
                    Log.Write("The autostart change failed: " + errors.Trim());
                    return false;
                }
            }
            catch (Exception ex)
            {
                Log.Write("The autostart change failed: " + ex.Message);
                return false;
            }
        }
    }

    // The log of the program. It gets a line every few seconds, so it is
    // kept small.
    public static class Log
    {
        private static string path;

        // The log belongs to the user, so it is written into the data folder
        // of the user and not into the folder of the program.
        public static void Init(string dataFolder)
        {
            path = Path.Combine(dataFolder, "sensor-tray.log");
        }

        public static void Write(string message)
        {
            if (path == null) { return; }
            try
            {
                if (File.Exists(path) && new FileInfo(path).Length > 262144)
                {
                    File.WriteAllText(path, "");
                }
                string line = "[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "] " + message +
                    Environment.NewLine;
                File.AppendAllText(path, line, Encoding.UTF8);
            }
            catch { }
        }
    }
}
