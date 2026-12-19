namespace TemperatureTray
{
    using System;
    using System.Runtime.InteropServices;

    // The scaling of the display.
    //
    // A program that knows nothing about the scaling is drawn by Windows in
    // the small size (96 pixels per inch) and the finished window is then
    // stretched with a bitmap filter. Every letter gets a coloured fringe and
    // every icon becomes soft - and the more the scaling is, the worse it
    // looks.
    //
    // The program therefore tells Windows that it draws itself. The call has
    // to happen before the first window is created, so it is the first thing
    // the program does.
    //
    // After that everything is measured in the real pixels of the display:
    // the pictures of the menu are drawn in the size they are shown and are
    // never enlarged from a smaller picture.
    public static class Dpi
    {
        // The value of PER_MONITOR_AWARE_V2: the program draws itself for
        // every monitor it is shown on.
        private static readonly IntPtr PerMonitorAwareV2 = new IntPtr(-4);

        // The value of PROCESS_PER_MONITOR_DPI_AWARE (the way of Windows 8.1)
        private const int PerMonitorAware = 2;

        [DllImport("user32.dll")]
        private static extern bool SetProcessDpiAwarenessContext(IntPtr value);

        [DllImport("shcore.dll")]
        private static extern int SetProcessDpiAwareness(int awareness);

        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [DllImport("user32.dll")]
        private static extern uint GetDpiForWindow(IntPtr hwnd);

        [DllImport("user32.dll")]
        private static extern int GetSystemMetricsForDpi(int index, uint dpi);

        [DllImport("user32.dll")]
        private static extern uint GetDpiForSystem();

        [DllImport("user32.dll")]
        private static extern IntPtr FindWindow(string className, string windowName);

        // The scaling of the display the program works on: 96 at 100 %,
        // 120 at 125 %, 144 at 150 %, 192 at 200 %.
        public static int Value = 96;

        // The factor between the pixels of the screen and the pixels of the
        // program: 1.0 at 100 %, 1.25 at 125 %.
        public static double Factor = 1.0;

        // The program tells Windows that it draws itself.
        //
        // The call is only accepted before the first window is created. If it
        // fails - for example because the settings are already fixed - the
        // program simply goes on with the old behaviour.
        public static bool Enable()
        {
            try
            {
                if (SetProcessDpiAwarenessContext(PerMonitorAwareV2)) { return true; }
            }
            catch { }
            try
            {
                if (SetProcessDpiAwareness(PerMonitorAware) == 0) { return true; }
            }
            catch { }
            try
            {
                return SetProcessDPIAware();
            }
            catch
            {
                return false;
            }
        }

        // The scaling of the display with the notification area.
        public static void Detect()
        {
            int value = 0;
            try
            {
                IntPtr tray = FindWindow("Shell_TrayWnd", null);
                if (tray != IntPtr.Zero)
                {
                    uint d = GetDpiForWindow(tray);
                    if (d > 0) { value = (int)d; }
                }
            }
            catch { }
            if (value <= 0)
            {
                try
                {
                    uint d = GetDpiForSystem();
                    if (d > 0) { value = (int)d; }
                }
                catch { }
            }
            Set(value);
        }

        // The scaling is set by hand.
        public static void Set(int dpi)
        {
            if (dpi < 72) { dpi = 96; }
            if (dpi > 480) { dpi = 480; }
            Value = dpi;
            Factor = dpi / 96.0;
        }

        // A length of the program (in the small units of 96 pixels per inch)
        // as a real number of pixels.
        public static int Px(int logical)
        {
            return (int)Math.Round(logical * Factor);
        }

        // The same for a length that may not be a whole number.
        public static float Pf(float logical)
        {
            return (float)Math.Round(logical * Factor, 3);
        }

        // The size of the small icons of the notification area at the given
        // scaling: 16 pixels at 100 %, 20 at 125 %, 24 at 150 %.
        public static int TrayIconSize()
        {
            try
            {
                int size = GetSystemMetricsForDpi(49, (uint)Value);
                if (size >= 16 && size <= 64) { return size; }
            }
            catch { }
            int guess = Px(16);
            if (guess < 16) { guess = 16; }
            if (guess > 64) { guess = 64; }
            return guess;
        }
    }
}
