namespace TemperatureTray
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Text;

    // The languages of the interface. English is the default language; the
    // Russian texts still live in labels.json (that name is kept for the
    // existing installations and for update.ps1), English in labels.en.json
    // and Simplified Chinese in labels.zh.json.
    public static class Languages
    {
        public const string English = "en";
        public const string Russian = "ru";
        public const string Chinese = "zh";

        public static bool IsValid(string code)
        {
            return code == English || code == Russian || code == Chinese;
        }

        public static string Normalize(string code)
        {
            if (string.IsNullOrEmpty(code)) { return English; }
            string value = code.Trim().ToLowerInvariant();
            return IsValid(value) ? value : English;
        }

        public static string FileName(string code)
        {
            switch (Normalize(code))
            {
                case Russian: return "labels.json";
                case Chinese: return "labels.zh.json";
                default: return "labels.en.json";
            }
        }

        // The name of the language is always written in that language, so
        // it is easy to find it in any interface.
        public static string DisplayName(string code)
        {
            switch (Normalize(code))
            {
                case Russian: return "\u0420\u0443\u0441\u0441\u043A\u0438\u0439";
                case Chinese: return "\u7B80\u4F53\u4E2D\u6587";
                default: return "English";
            }
        }
    }

    // The texts of the program.
    //
    // The texts live in UTF-8 json files next to the program, so that the
    // program itself stays free of any encoding problems. The English texts
    // here are only a fallback: if the file is missing, the program still works.
    public class Labels
    {
        private Dictionary<string, string> values = new Dictionary<string, string>();

        // The texts of the program. They are read from the file labels.json
        // in the folder of the program - the file never changes, so it can
        // stay in the read-only folder.
        public Labels(string programFolder) : this(programFolder, Languages.English) { }

        // The language: "en" reads labels.en.json, "ru" reads labels.json,
        // "zh" reads labels.zh.json. English is used for an unknown language.
        public Labels(string programFolder, string language)
        {
            // the English fallback
            Set("noData", "No data");
            Set("ssdNoAccess", "SSD not accessible");
            Set("settings", "Settings");
            Set("exit", "Exit");
            Set("sep", " | ");
            Set("tipCpu", "CPU {0} {1}");
            Set("tipSsd", "SSD {0} {1}");
            Set("tipGpu", "GPU {0} {1}");
            Set("tipGpuNamed", "GPU {0} {1} ({2})");
            Set("cpu", "CPU");
            Set("ssd", "SSD");
            Set("gpu", "GPU");
            Set("cpuLimit", "CPU overheat threshold: {0} {1}...");
            Set("cpuLimitOff", "CPU overheat threshold: off...");
            Set("ssdLimit", "SSD overheat threshold: {0} {1}...");
            Set("ssdLimitOff", "SSD overheat threshold: off...");
            Set("gpuLimit", "GPU overheat threshold: {0} {1}...");
            Set("gpuLimitOff", "GPU overheat threshold: off...");
            Set("cpuLimitPrompt", "CPU overheat threshold, {0} (0 - do not warn):");
            Set("ssdLimitPrompt", "SSD overheat threshold, {0} (0 - do not warn):");
            Set("gpuLimitPrompt", "GPU overheat threshold, {0} (0 - do not warn):");
            Set("limitDialog", "Overheat threshold");
            Set("limitInvalid", "Enter a whole number from {0} to {1}.");
            Set("limitInvalidF", "Enter 33-248 F, or 0 to turn the warning off.");
            Set("limitSaved", "Threshold saved");
            Set("holdTime", "Time until notification: {0}");
            Set("holdInstant", "Immediately");
            Set("holdInstantShort", "instantly");
            Set("hold30", "30 seconds");
            Set("hold30Short", "30 sec");
            Set("hold60", "1 minute");
            Set("hold60Short", "1 min");
            Set("hold120", "2 minutes");
            Set("hold120Short", "2 min");
            Set("hold300", "5 minutes");
            Set("hold300Short", "5 min");
            Set("unitSec", "sec");
            Set("iconStyle", "Icon style");
            Set("temperatureUnit", "Temperature units");
            Set("unitCelsius", "Degrees Celsius (C)");
            Set("unitFahrenheit", "Degrees Fahrenheit (F)");
            Set("unitSaved", "Temperature units saved");
            Set("styleLarge", "Large digits");
            Set("styleSquare", "Color tile");
            Set("styleTile", "Dark tile");
            Set("styleSaved", "Icon style saved");
            Set("help", "Help...");
            Set("helpTitle", "Help");
            Set("helpIntro", "The program is installed and works. The main things:");
            Set("helpTopicIcon", "What the icon shows");
            Set("helpTextIcon", "The digits on the icon are the CPU temperature. Hovering shows the CPU, the SSD and the GPU (if the card has a temperature sensor).");
            Set("helpTopicMenu", "What the menu does");
            Set("helpTextMenu", "Settings - the look of the icon, the temperature units, the thresholds, the time until the warning, the autostart. About - the version and the current readings. Exit - close the program.");
            Set("helpTopicHeat", "When the warning appears");
            Set("helpTextHeat", "When the temperature stays above the threshold for the set time (60 seconds by default, a tolerance of 3 degrees Celsius), a notification appears. After 120 seconds more it becomes critical: the threshold plus 10 degrees Celsius. The thresholds and the time are changed in Settings.");
            Set("helpTopicRemove", "How to remove it");
            Set("helpTextRemove", "Settings -> Apps -> Installed apps -> Temperature Tray -> Uninstall. Or the \"Uninstall Temperature Tray\" shortcut in the Start menu, or Uninstall.exe in the program folder.");
            Set("helpMore", "Open the full guide");
            Set("helpClose", "Close");
            Set("about", "About...");
            Set("aboutTitle", "About");
            Set("okButton", "OK");
            Set("cancelButton", "Cancel");
            Set("appName", "Temperature Tray");
            Set("autostart", "Start with Windows");
            Set("overlayMenu", "Show in games");
            Set("updateMenu", "Check for updates");
            Set("updateAuto", "Check for updates automatically");
            Set("updateChecking", "Checking for updates...");
            Set("updateNone", "You have the latest version ({0}).");
            Set("updateNoRelease", "No published releases found.");
            Set("updateError", "Could not check for updates.\n\n{0}");
            Set("updateFoundTitle", "Update available");
            Set("updateFound", "Version {0} is available.\nYou have version {1}.\n\nInstall the update now?");
            Set("updateInstall", "Install update");
            Set("updateLater", "Later");
            Set("updateDownloadTitle", "Updating Temperature Tray");
            Set("updateDownloading", "Downloading update {0}...");
            Set("updateInstallFailed", "The update could not be installed.\n\n{0}");
            Set("languageMenu", "Language");
            Set("langRussian", "Russian");
            Set("langEnglish", "English");
            Set("langChinese", "\u7B80\u4F53\u4E2D\u6587");
            Set("overheat", "Overheat!");
            Set("overheatText", "{0}: {1} {4} (threshold {2} {4})\nAbove the threshold for {3} min.");
            Set("criticalOverheat", "Critical overheat!");
            Set("criticalOverheatText", "{0}: {1} {4} (threshold {2} {4}, critical +{3} {4})\nCooling required!");
            Set("autostartNotInstalled", "Autostart is not installed");
            Set("autostartOn", "Autostart is on");
            Set("autostartOff", "Autostart is off");
            Set("autostartFailed", "Could not change the autostart");
            Set("aboutAutostart", "Autostart:");
            Set("aboutDataFolder", "Data folder:");
            Set("aboutDeveloper", "Developed by YuMD888 (umd888)");

            // the texts of the chosen language from the file
            string path = Path.Combine(programFolder, Languages.FileName(language));
            try
            {
                if (File.Exists(path))
                {
                    string json = File.ReadAllText(path, Encoding.UTF8);
                    Dictionary<string, string> loaded = Json.ReadStringMap(json);
                    foreach (KeyValuePair<string, string> pair in loaded)
                    {
                        if (pair.Value != null) { values[pair.Key] = pair.Value; }
                    }
                }
            }
            catch { }
        }

        private void Set(string key, string value)
        {
            values[key] = value;
        }

        public string this[string key]
        {
            get
            {
                string value;
                if (values.TryGetValue(key, out value) && value != null) { return value; }
                return "";
            }
        }

        // The text with the name of the shortcut removed: the ampersand is
        // not shown as a letter.
        public string Plain(string key)
        {
            string text = this[key];
            int amp = text.IndexOf('&');
            if (amp >= 0) { text = text.Remove(amp, 1); }
            return text;
        }
    }

    // A very small reader of json. Only what the program needs is read: a
    // flat list of "name": "text" and "name": number. No library is used, so
    // the program stays free of any extra file.
    public static class Json
    {
        // The texts of the file labels.json.
        public static Dictionary<string, string> ReadStringMap(string json)
        {
            Dictionary<string, string> result = new Dictionary<string, string>();
            if (json == null) { return result; }
            int pos = 0;
            // the opening brace of the object
            SkipToName(json, ref pos);
            while (pos < json.Length)
            {
                string name;
                if (!ReadString(json, ref pos, out name)) { break; }
                SkipSpace(json, ref pos);
                if (pos >= json.Length || json[pos] != ':') { break; }
                pos++;
                SkipSpace(json, ref pos);
                string value;
                if (pos < json.Length && json[pos] == '"')
                {
                    if (!ReadString(json, ref pos, out value)) { break; }
                }
                else
                {
                    // not a text: the value is skipped
                    value = "";
                    while (pos < json.Length && json[pos] != ',' && json[pos] != '}') { pos++; }
                }
                result[name] = value;
                SkipSpace(json, ref pos);
                if (pos < json.Length && json[pos] == ',') { pos++; }
            }
            return result;
        }

        // The numbers of the file settings.json.
        public static Dictionary<string, double> ReadNumberMap(string json)
        {
            Dictionary<string, double> result = new Dictionary<string, double>();
            if (json == null) { return result; }
            int pos = 0;
            // the opening brace of the object
            SkipToName(json, ref pos);
            while (pos < json.Length)
            {
                string name;
                if (!ReadString(json, ref pos, out name)) { break; }
                SkipSpace(json, ref pos);
                if (pos >= json.Length || json[pos] != ':') { break; }
                pos++;
                SkipSpace(json, ref pos);
                int start = pos;
                while (pos < json.Length && json[pos] != ',' && json[pos] != '}' &&
                       json[pos] != '\n' && json[pos] != '\r') { pos++; }
                string raw = json.Substring(start, pos - start).Trim();
                double value;
                if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out value))
                {
                    result[name] = value;
                }
                if (pos < json.Length && json[pos] == ',') { pos++; }
            }
            return result;
        }

        private static void SkipSpace(string json, ref int pos)
        {
            while (pos < json.Length && char.IsWhiteSpace(json[pos])) { pos++; }
        }

        // Moves the position to the next name of the object: the opening
        // brace and the commas in between are skipped.
        private static void SkipToName(string json, ref int pos)
        {
            while (pos < json.Length && json[pos] != '"') { pos++; }
        }

        // Reads a text in quotes. The escape sequences are the usual ones.
        internal static bool ReadString(string json, ref int pos, out string value)
        {
            value = "";
            SkipSpace(json, ref pos);
            if (pos >= json.Length || json[pos] != '"') { return false; }
            pos++;
            StringBuilder sb = new StringBuilder();
            while (pos < json.Length)
            {
                char c = json[pos];
                if (c == '"') { pos++; value = sb.ToString(); return true; }
                if (c == '\\' && pos + 1 < json.Length)
                {
                    pos++;
                    char e = json[pos];
                    switch (e)
                    {
                        case 'n': sb.Append('\n'); break;
                        case 't': sb.Append('\t'); break;
                        case 'r': sb.Append('\r'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'u':
                            if (pos + 4 < json.Length)
                            {
                                int code = 0;
                                bool ok = int.TryParse(json.Substring(pos + 1, 4), NumberStyles.HexNumber,
                                                       CultureInfo.InvariantCulture, out code);
                                if (ok) { sb.Append((char)code); pos += 4; }
                            }
                            break;
                        default: sb.Append(e); break;
                    }
                    pos++;
                    continue;
                }
                sb.Append(c);
                pos++;
            }
            value = sb.ToString();
            return true;
        }

        // The text of a string, with the quotes and the escape sequences.
        public static string Quote(string text)
        {
            if (text == null) { return "\"\""; }
            StringBuilder sb = new StringBuilder();
            sb.Append('"');
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '"' || c == '\\') { sb.Append('\\').Append(c); }
                else if (c == '\n') { sb.Append("\\n"); }
                else if (c == '\r') { sb.Append("\\r"); }
                else if (c == '\t') { sb.Append("\\t"); }
                else { sb.Append(c); }
            }
            sb.Append('"');
            return sb.ToString();
        }
    }

    // The units of the temperature. The sensors and all the calculations
    // stay in Celsius; the chosen unit changes only what the user sees and
    // what the threshold dialogs ask for.
    public static class TemperatureUnits
    {
        public const string Celsius = "c";
        public const string Fahrenheit = "f";

        public static bool IsValid(string code)
        {
            return code == Celsius || code == Fahrenheit;
        }

        public static bool IsFahrenheit(string code)
        {
            return code == Fahrenheit;
        }

        // The short name of the unit for the menu and the texts: "°C" or "°F".
        public static string Symbol(string code)
        {
            return code == Fahrenheit ? "\u00B0F" : "\u00B0C";
        }

        public static double ToDisplay(double celsius, string code)
        {
            if (code == Fahrenheit) { return celsius * 9.0 / 5.0 + 32.0; }
            return celsius;
        }

        public static double ToCelsius(double value, string code)
        {
            if (code == Fahrenheit) { return (value - 32.0) * 5.0 / 9.0; }
            return value;
        }

        // The reading as it is shown in the interface.
        public static int RoundForDisplay(double celsius, string code)
        {
            return (int)Math.Round(ToDisplay(celsius, code));
        }

        // A difference between two temperatures: 10 °C becomes 18 °F.
        public static int DeltaForDisplay(int celsiusDelta, string code)
        {
            if (code == Fahrenheit) { return (int)Math.Round(celsiusDelta * 9.0 / 5.0); }
            return celsiusDelta;
        }

        // The thresholds are stored in Celsius. 0 means "do not warn", so it
        // stays 0 in every unit; the other values are converted for display.
        public static int ThresholdForDisplay(int celsiusThreshold, string code)
        {
            if (celsiusThreshold <= 0) { return 0; }
            return (int)Math.Round(ToDisplay(celsiusThreshold, code));
        }

        public static int ThresholdToCelsius(int value, string code)
        {
            if (value == 0) { return 0; }
            if (code == Fahrenheit) { return (int)Math.Round(ToCelsius(value, code)); }
            return value;
        }

        // The range of a threshold in the chosen unit. In Fahrenheit 0 is
        // still allowed as "do not warn"; 33 °F is the first real threshold
        // (it is about 1 °C, while 32 °F would become the special 0 °C).
        public static int MinThresholdInput(string code)
        {
            return code == Fahrenheit ? 33 : 0;
        }

        public static int MaxThresholdInput(string code)
        {
            return code == Fahrenheit ? 248 : 120;
        }

        public static bool IsValidThresholdInput(int value, string code)
        {
            if (code == Fahrenheit)
            {
                return value == 0 || (value >= 33 && value <= 248);
            }
            return value >= 0 && value <= 120;
        }
    }

    // The settings of the program. They are written in the file settings.json
    // (UTF-8), so that the user can look at them and change them by hand.
    public class Settings
    {
        public int CpuThreshold = 80;
        public int SsdThreshold = 85;
        public int GpuThreshold = 85;
        public int CooldownMinutes = 15;
        public int HoldSeconds = 60;
        public int DipTolerance = 3;
        public int CriticalOffset = 10;
        public int CriticalSeconds = 120;
        public string IconStyle = "square";
        // the temperature line over a fullscreen game
        public bool GameOverlay = true;
        // check GitHub Releases for a newer version at startup and every day
        public bool AutoCheckUpdates = true;
        // the version the user chose to postpone; it is not offered again
        // automatically, but a manual check still shows it
        public string SkippedUpdateVersion = "";
        // the language of the interface: "en" (default), "ru" or "zh"
        public string Language = Languages.English;
        // the temperature unit of the interface: "c" (Celsius) or "f" (Fahrenheit)
        public string TemperatureUnit = TemperatureUnits.Celsius;

        private string path;

        // The settings belong to the user, so they are read from and written
        // into the data folder of the user, not into the folder of the
        // program (which can be read-only).
        public Settings(string dataFolder)
        {
            path = Path.Combine(dataFolder, "settings.json");
            try
            {
                if (File.Exists(path))
                {
                    string json = File.ReadAllText(path, Encoding.UTF8);
                    Dictionary<string, double> loaded = Json.ReadNumberMap(json);
                    CpuThreshold = Number(loaded, "cpuThreshold", CpuThreshold);
                    SsdThreshold = Number(loaded, "ssdThreshold", SsdThreshold);
                    GpuThreshold = Number(loaded, "gpuThreshold", GpuThreshold);
                    CooldownMinutes = Number(loaded, "cooldownMinutes", CooldownMinutes);
                    HoldSeconds = Number(loaded, "holdSeconds", HoldSeconds);
                    DipTolerance = Number(loaded, "dipTolerance", DipTolerance);
                    CriticalOffset = Number(loaded, "criticalOffset", CriticalOffset);
                    CriticalSeconds = Number(loaded, "criticalSeconds", CriticalSeconds);

                    // the style is a name, not a number
                    int at = json.IndexOf("\"iconStyle\"", StringComparison.Ordinal);
                    if (at >= 0)
                    {
                        int colon = json.IndexOf(':', at);
                        if (colon >= 0)
                        {
                            int pos = colon + 1;
                            string value;
                            if (Json.ReadString(json, ref pos, out value))
                            {
                                // The "classic" style was removed: its light
                                // digits read badly on a light taskbar. An old
                                // choice of it becomes "large".
                                if (value == "classic") { value = "large"; }
                                if (value == "large" || value == "square" || value == "tile")
                                {
                                    IconStyle = value;
                                }
                            }
                        }
                    }

                    // the language: "en" (default), "ru" or "zh"
                    int lang = json.IndexOf("\"language\"", StringComparison.Ordinal);
                    if (lang >= 0)
                    {
                        int colon = json.IndexOf(':', lang);
                        if (colon >= 0)
                        {
                            int pos = colon + 1;
                            string value;
                            if (Json.ReadString(json, ref pos, out value))
                            {
                                string normalized = Languages.Normalize(value);
                                Language = normalized;
                            }
                        }
                    }

                    // the temperature unit: "c" (Celsius) or "f" (Fahrenheit)
                    int unit = json.IndexOf("\"temperatureUnit\"", StringComparison.Ordinal);
                    if (unit >= 0)
                    {
                        int colon = json.IndexOf(':', unit);
                        if (colon >= 0)
                        {
                            int pos = colon + 1;
                            string value;
                            if (Json.ReadString(json, ref pos, out value))
                            {
                                if (value == "f" || value == "F") { TemperatureUnit = TemperatureUnits.Fahrenheit; }
                                else if (value == "c" || value == "C") { TemperatureUnit = TemperatureUnits.Celsius; }
                            }
                        }
                    }

                    // the overlay over games: true or false
                    int ov = json.IndexOf("\"gameOverlay\"", StringComparison.Ordinal);
                    if (ov >= 0)
                    {
                        int colon = json.IndexOf(':', ov);
                        if (colon >= 0)
                        {
                            string rest = json.Substring(colon + 1).TrimStart();
                            if (rest.StartsWith("true", StringComparison.OrdinalIgnoreCase)) { GameOverlay = true; }
                            else if (rest.StartsWith("false", StringComparison.OrdinalIgnoreCase)) { GameOverlay = false; }
                        }
                    }

                    // the automatic check of updates: true or false
                    int auto = json.IndexOf("\"autoCheckUpdates\"", StringComparison.Ordinal);
                    if (auto >= 0)
                    {
                        int colon = json.IndexOf(':', auto);
                        if (colon >= 0)
                        {
                            string rest = json.Substring(colon + 1).TrimStart();
                            if (rest.StartsWith("true", StringComparison.OrdinalIgnoreCase)) { AutoCheckUpdates = true; }
                            else if (rest.StartsWith("false", StringComparison.OrdinalIgnoreCase)) { AutoCheckUpdates = false; }
                        }
                    }

                    int skip = json.IndexOf("\"skippedUpdateVersion\"", StringComparison.Ordinal);
                    if (skip >= 0)
                    {
                        int colon = json.IndexOf(':', skip);
                        if (colon >= 0)
                        {
                            int pos = colon + 1;
                            string value;
                            if (Json.ReadString(json, ref pos, out value)) { SkippedUpdateVersion = value; }
                        }
                    }
                }
            }
            catch { }
        }

        private static int Number(Dictionary<string, double> map, string key, int fallback)
        {
            double value;
            if (!map.TryGetValue(key, out value)) { return fallback; }
            return (int)value;
        }

        public void Save()
        {
            try
            {
                // the icon style is a name, not a number: if something went
                // wrong, the default is written instead of a broken value
                if (IconStyle != "large" && IconStyle != "square" && IconStyle != "tile")
                {
                    IconStyle = "square";
                }
                Language = Languages.Normalize(Language);
                if (!TemperatureUnits.IsValid(TemperatureUnit)) { TemperatureUnit = TemperatureUnits.Celsius; }
                StringBuilder sb = new StringBuilder();
                sb.Append("{\n");
                sb.Append("  \"cpuThreshold\": ").Append(CpuThreshold.ToString(CultureInfo.InvariantCulture)).Append(",\n");
                sb.Append("  \"ssdThreshold\": ").Append(SsdThreshold.ToString(CultureInfo.InvariantCulture)).Append(",\n");
                sb.Append("  \"gpuThreshold\": ").Append(GpuThreshold.ToString(CultureInfo.InvariantCulture)).Append(",\n");
                sb.Append("  \"cooldownMinutes\": ").Append(CooldownMinutes.ToString(CultureInfo.InvariantCulture)).Append(",\n");
                sb.Append("  \"holdSeconds\": ").Append(HoldSeconds.ToString(CultureInfo.InvariantCulture)).Append(",\n");
                sb.Append("  \"dipTolerance\": ").Append(DipTolerance.ToString(CultureInfo.InvariantCulture)).Append(",\n");
                sb.Append("  \"criticalOffset\": ").Append(CriticalOffset.ToString(CultureInfo.InvariantCulture)).Append(",\n");
                sb.Append("  \"criticalSeconds\": ").Append(CriticalSeconds.ToString(CultureInfo.InvariantCulture)).Append(",\n");
                sb.Append("  \"gameOverlay\": ").Append(GameOverlay ? "true" : "false").Append(",\n");
                sb.Append("  \"autoCheckUpdates\": ").Append(AutoCheckUpdates ? "true" : "false").Append(",\n");
                sb.Append("  \"skippedUpdateVersion\": ").Append(Json.Quote(SkippedUpdateVersion ?? "")).Append(",\n");
                sb.Append("  \"language\": ").Append(Json.Quote(Language)).Append(",\n");
                sb.Append("  \"iconStyle\": ").Append(Json.Quote(IconStyle)).Append(",\n");
                sb.Append("  \"temperatureUnit\": ").Append(Json.Quote(TemperatureUnit)).Append("\n");
                sb.Append("}");
                File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
            }
            catch { }
        }
    }
}
