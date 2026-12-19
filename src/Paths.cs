namespace TemperatureTray
{
    using System;
    using System.IO;

    // The folders of the program.
    //
    // The program itself is installed into a folder that Windows protects
    // from writing (C:\Program Files). Everything that changes while the
    // program runs - the settings, the log, the number of the process and
    // the icon of the notification area - belongs to the user, and it is
    // kept in his own folder under LOCALAPPDATA.
    //
    // This is the way the programs of Windows do it: the files of the
    // program are written once by the installer, and the data is written by
    // the user into a place that belongs to him. It is also the only way that
    // works when the program is installed for all users.
    public static class Paths
    {
        // The name of the folder with the data of the user.
        public const string DataFolderName = "TemperatureTray";

        // The data folder used by the previous name of the program.
        public const string LegacyDataFolderName = "TemperatureMonitor";

        // The folder of the program: the folder of the file, not the working
        // directory - the program is started from different places.
        public static string ProgramFolder()
        {
            try
            {
                string exe = System.Reflection.Assembly.GetEntryAssembly().Location;
                string folder = Path.GetDirectoryName(exe);
                if (!string.IsNullOrEmpty(folder)) { return folder; }
            }
            catch { }
            return AppDomain.CurrentDomain.BaseDirectory;
        }

        // The folder of the data of the user. Nothing is written there yet.
        public static string DataFolder()
        {
            string local = "";
            try { local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData); }
            catch { }
            if (string.IsNullOrEmpty(local)) { local = ProgramFolder(); }
            return Path.Combine(local, DataFolderName);
        }

        // The folder of the data of the user. It is created if it does not
        // exist yet.
        public static string EnsureDataFolder()
        {
            string folder = DataFolder();
            try
            {
                if (!Directory.Exists(folder)) { Directory.CreateDirectory(folder); }
                CopyLegacyData(folder);
            }
            catch { }
            return folder;
        }

        // The application was called Temperature Monitor before version
        // 1.6.0. Its settings and tray icon are copied once into the new
        // folder, so an update keeps the user's preferences.
        private static void CopyLegacyData(string folder)
        {
            try
            {
                string legacy = LegacyDataFolder();
                if (Normalize(folder).Equals(Normalize(legacy), StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
                if (!Directory.Exists(legacy)) { return; }
                string[] names = new string[] { "settings.json", "sensor.ico", "sensor-tray.log" };
                foreach (string name in names)
                {
                    string oldPath = Path.Combine(legacy, name);
                    string newPath = Path.Combine(folder, name);
                    try
                    {
                        if (File.Exists(oldPath) && !File.Exists(newPath))
                        {
                            File.Copy(oldPath, newPath, true);
                        }
                    }
                    catch { }
                }
            }
            catch { }
        }

        // The data folder that previous versions used.
        public static string LegacyDataFolder()
        {
            string local = "";
            try { local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData); }
            catch { }
            if (string.IsNullOrEmpty(local)) { local = ProgramFolder(); }
            return Path.Combine(local, LegacyDataFolderName);
        }

        // The path of a file in the folder of the data of the user.
        public static string DataFile(string name)
        {
            return Path.Combine(DataFolder(), name);
        }

        // The same path without the last part - used to compare folders.
        public static string Normalize(string path)
        {
            if (string.IsNullOrEmpty(path)) { return ""; }
            string text = path.Trim().TrimEnd('\\');
            try { text = Path.GetFullPath(text).TrimEnd('\\'); }
            catch { }
            return text;
        }

        // Is the given path inside the given folder?
        public static bool IsInside(string path, string folder)
        {
            string a = Normalize(path);
            string b = Normalize(folder);
            if (a.Length == 0 || b.Length == 0) { return false; }
            return a.StartsWith(b + "\\", StringComparison.OrdinalIgnoreCase);
        }
    }
}
