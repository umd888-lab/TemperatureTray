namespace TemperatureTray
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.IO;
    using System.Reflection;
    using System.Text;
    using System.Windows.Forms;

    // The separate uninstaller: Uninstall.exe lies in the folder of the
    // program. It asks for the rights of the administrator, asks for a
    // confirmation and removes the program, its task and its data.
    //
    // Usage:
    //   Uninstall.exe                 remove the program from this folder
    //   Uninstall.exe --target=DIR    remove the program from the given folder
    //   Uninstall.exe --quiet         remove without the question
    public static class UninstallProgram
    {
        [STAThread]
        public static int Main(string[] args)
        {
            Dpi.Enable();

            string target = "";
            string dataFolder = "";
            string result = "";
            bool quiet = false;
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (a.StartsWith("--target=", StringComparison.OrdinalIgnoreCase))
                {
                    target = Installer.Unquote(a.Substring(9));
                }
                else if (a.StartsWith("--data=", StringComparison.OrdinalIgnoreCase))
                {
                    dataFolder = Installer.Unquote(a.Substring(7));
                }
                else if (a.StartsWith("--result=", StringComparison.OrdinalIgnoreCase))
                {
                    result = Installer.Unquote(a.Substring(9));
                }
                else if (string.Compare(a, "--quiet", StringComparison.OrdinalIgnoreCase) == 0 ||
                         string.Compare(a, "--silent", StringComparison.OrdinalIgnoreCase) == 0)
                {
                    quiet = true;
                }
            }

            if (string.IsNullOrEmpty(target))
            {
                try { target = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location); }
                catch { }
            }
            if (string.IsNullOrEmpty(dataFolder)) { dataFolder = Installer.DataFolder(); }

            Dictionary<string, string> labels = LoadLabels(target, dataFolder);

            // The folder is removed only when the program is really there: a
            // copy of this file in a strange folder must not erase it.
            bool found = false;
            try { found = File.Exists(Path.Combine(target, "TemperatureTray.exe")); }
            catch { }
            if (!found)
            {
                if (!quiet)
                {
                    string text = Text(labels, "uninstNoProgram", "Temperature Monitor was not found in the folder: {0}");
                    MessageBox.Show(text.Replace("{0}", target), "Temperature Monitor",
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                return 2;
            }

            // The rights of the administrator are needed: the folder of the
            // program, the task of the scheduler and the key of the installed
            // programs are protected by Windows.
            if (!Installer.IsAdministrator())
            {
                return RelaunchElevated(args, target, dataFolder);
            }

            if (!quiet)
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Dpi.Detect();
                FluentConfirm confirm = new FluentConfirm(
                    Text(labels, "setupAskRemove", "Remove the program and its task?"),
                    Text(labels, "setupRemove", "Remove"),
                    Text(labels, "setupCancel", "Cancel"));
                confirm.StartPosition = FormStartPosition.CenterScreen;
                confirm.TopMost = true;
                if (confirm.ShowDialog() != DialogResult.OK) { return 0; }
            }

            // The work writes its state into a file; it is needed only to
            // show the reason when something failed.
            bool ownResult = string.IsNullOrEmpty(result);
            if (ownResult)
            {
                result = Path.Combine(Path.GetTempPath(),
                    "TemperatureMonitorUninstall-" + Guid.NewGuid().ToString("N") + ".txt");
            }

            int code = Installer.RunUninstall(target, dataFolder, result);

            string error = "";
            if (code != 0) { error = ReadError(result); }
            if (ownResult) { try { File.Delete(result); } catch { } }

            if (code != 0)
            {
                if (string.IsNullOrEmpty(error)) { error = "?"; }
                string text = Text(labels, "setupError", "Error: {0}").Replace("{0}", error);
                MessageBox.Show(text, "Temperature Monitor", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            return code;
        }

        private static bool HasArgument(string[] args, string name)
        {
            foreach (string a in args)
            {
                if (a != null && a.StartsWith(name, StringComparison.OrdinalIgnoreCase)) { return true; }
            }
            return false;
        }

        // Starts the same file again with the rights of the administrator
        // and waits for it.
        private static int RelaunchElevated(string[] args, string target, string dataFolder)
        {
            try
            {
                string self = Assembly.GetExecutingAssembly().Location;
                List<string> pass = new List<string>();
                foreach (string a in args) { pass.Add(Installer.QuoteArg(a)); }
                if (!HasArgument(args, "--target=") && !string.IsNullOrEmpty(target))
                {
                    pass.Add(Installer.QuoteArg("--target=" + target));
                }
                if (!HasArgument(args, "--data=") && !string.IsNullOrEmpty(dataFolder))
                {
                    pass.Add(Installer.QuoteArg("--data=" + dataFolder));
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
            catch
            {
                // the user refused the rights of the administrator
                return 1;
            }
        }

        // The texts of the uninstaller in the language chosen for the program
        // (settings.json in its data folder); English is the fallback.
        private static Dictionary<string, string> LoadLabels(string target, string dataFolder)
        {
            try
            {
                string language = Languages.English;
                try { language = new Settings(dataFolder).Language; }
                catch { }
                string path = Path.Combine(target, Languages.FileName(language));
                if (!File.Exists(path)) { path = Path.Combine(target, "labels.en.json"); }
                if (File.Exists(path))
                {
                    string json = File.ReadAllText(path, Encoding.UTF8);
                    return Json.ReadStringMap(json);
                }
            }
            catch { }
            return new Dictionary<string, string>();
        }

        private static string Text(Dictionary<string, string> labels, string key, string fallback)
        {
            string value;
            if (labels != null && labels.TryGetValue(key, out value) && !string.IsNullOrEmpty(value))
            {
                return value;
            }
            return fallback;
        }

        // The text of the error from the file of the state of the work.
        private static string ReadError(string result)
        {
            try
            {
                foreach (string line in File.ReadAllLines(result, Encoding.UTF8))
                {
                    int tab = line.IndexOf('\t');
                    if (tab < 0) { continue; }
                    if (line.Substring(0, tab) != "done") { continue; }
                    string value = line.Substring(tab + 1).Trim();
                    if (value.StartsWith("error:", StringComparison.OrdinalIgnoreCase)) { return value.Substring(6); }
                    if (value != "ok") { return value; }
                }
            }
            catch { }
            return "";
        }
    }
}
