namespace TemperatureTray
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Drawing.Drawing2D;
    using System.Drawing.Imaging;
    using System.Runtime.InteropServices;
    using System.Text;
    using System.Windows.Forms;

    // The temperature line that is shown over a fullscreen game.
    //
    // It is an ordinary window of Windows: transparent (layered), click-through
    // and not activated. Nothing is put into the game itself - no hook, no
    // library in its process - so it is safe for the anti-cheat systems.
    // In an exclusive fullscreen (the game owns the display directly) such a
    // window can not be seen; in the borderless and windowed fullscreen it
    // stays above the game.
    public sealed class GameOverlay : Form
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int X;
            public int Y;
            public POINT(int x, int y) { X = x; Y = y; }
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct BLENDFUNCTION
        {
            public byte BlendOp;
            public byte BlendFlags;
            public byte SourceConstantAlpha;
            public byte AlphaFormat;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MONITORINFO
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;
        }

        private const int WS_EX_TRANSPARENT = 0x00000020;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_LAYERED = 0x00080000;
        private const int WS_EX_NOACTIVATE = 0x08000000;
        private const int WS_EX_TOPMOST = 0x00000008;

        private const int ULW_ALPHA = 0x02;
        private const byte AC_SRC_OVER = 0x00;
        private const byte AC_SRC_ALPHA = 0x01;

        private const int SW_HIDE = 0;
        private const int SW_SHOWNOACTIVATE = 4;

        private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOMOVE = 0x0002;
        private const uint SWP_NOACTIVATE = 0x0010;

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref Size psize,
            IntPtr hdcSrc, ref POINT pptSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);
        [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr hDC);
        [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr hdc);
        [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr hDC, IntPtr hObject);
        [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr hObject);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter,
            int X, int Y, int cx, int cy, uint uFlags);
        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr hWnd, StringBuilder s, int n);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RECT r);
        [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
        [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO mi);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
        [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hwnd);

        // The colours of the digits by the level of the temperature.
        private static readonly Color NormalColor = Color.White;
        private static readonly Color WarnColor = Color.FromArgb(255, 214, 80);
        private static readonly Color HotColor = Color.FromArgb(255, 105, 95);
        private static readonly Color DotColor = Color.FromArgb(235, 235, 235);

        private bool shown;
        private string lastKey = null;

        public GameOverlay()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            Size = new Size(1, 1);
            Location = new Point(-20000, -20000);
            Text = "Temperature overlay";
        }

        // The window never takes the focus from the game.
        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW |
                              WS_EX_NOACTIVATE | WS_EX_TOPMOST;
                return cp;
            }
        }

        // The level of a sensor: "hot", "warn", "ok" or "none" - the same
        // names as the tray icon uses.
        public static Color ColorOf(string level)
        {
            if (level == "hot") { return HotColor; }
            if (level == "warn") { return WarnColor; }
            return NormalColor;
        }

        // Is the foreground window a fullscreen application (a game, a
        // video)? The window has to cover the whole monitor, and it must
        // not be the desktop or the taskbar.
        public static bool FullscreenForeground(out Rectangle monitor, out int dpi)
        {
            int processId;
            return FullscreenForeground(out monitor, out dpi, out processId);
        }

        public static bool FullscreenForeground(out Rectangle monitor, out int dpi, out int processId)
        {
            monitor = Rectangle.Empty;
            dpi = Dpi.Value;
            processId = 0;
            try
            {
                IntPtr hwnd = GetForegroundWindow();
                if (hwnd == IntPtr.Zero) { return false; }

                uint pid;
                GetWindowThreadProcessId(hwnd, out pid);
                if (pid == 0) { return false; }
                processId = (int)pid;
                try
                {
                    if (pid == (uint)System.Diagnostics.Process.GetCurrentProcess().Id) { return false; }
                }
                catch { }

                StringBuilder cls = new StringBuilder(256);
                GetClassName(hwnd, cls, 256);
                string c = cls.ToString();
                if (c == "Progman" || c == "WorkerW" ||
                    c == "Shell_TrayWnd" || c == "Shell_SecondaryTrayWnd") { return false; }

                RECT wr;
                if (!GetWindowRect(hwnd, out wr)) { return false; }
                IntPtr mon = MonitorFromWindow(hwnd, 2 /* MONITOR_DEFAULTTONEAREST */);
                if (mon == IntPtr.Zero) { return false; }
                MONITORINFO mi = new MONITORINFO();
                mi.cbSize = Marshal.SizeOf(typeof(MONITORINFO));
                if (!GetMonitorInfo(mon, ref mi)) { return false; }

                // the window covers the whole monitor (with a small tolerance)
                if (wr.Left > mi.rcMonitor.Left + 2 || wr.Top > mi.rcMonitor.Top + 2 ||
                    wr.Right < mi.rcMonitor.Right - 2 || wr.Bottom < mi.rcMonitor.Bottom - 2)
                {
                    return false;
                }

                monitor = new Rectangle(mi.rcMonitor.Left, mi.rcMonitor.Top,
                    mi.rcMonitor.Right - mi.rcMonitor.Left, mi.rcMonitor.Bottom - mi.rcMonitor.Top);
                try
                {
                    uint d = GetDpiForWindow(hwnd);
                    if (d >= 72 && d <= 480) { dpi = (int)d; }
                }
                catch { }
                return true;
            }
            catch { return false; }
        }

        // Shows the line in the left top corner of the monitor. The parts
        // (CPU, SSD, GPU) are separated by dots; every part has its colour.
        public void ShowOn(Rectangle monitor, int dpi, string[] texts, Color[] colors)
        {
            try
            {
                if (texts == null || texts.Length == 0) { HideOverlay(); return; }
                if (dpi < 72) { dpi = 96; }
                if (dpi > 480) { dpi = 480; }

                string key = BuildKey(monitor, dpi, texts, colors);
                if (key != lastKey)
                {
                    RenderAndApply(monitor, dpi, texts, colors);
                    lastKey = key;
                }
                else
                {
                    IntPtr h = Handle;
                    if (!shown)
                    {
                        ShowWindow(h, SW_SHOWNOACTIVATE);
                        shown = true;
                    }
                }
                // keep the line above the game (a game can put its own
                // window on top again)
                if (IsHandleCreated)
                {
                    SetWindowPos(Handle, HWND_TOPMOST, 0, 0, 0, 0,
                        SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
                }
            }
            catch { }
        }

        public void HideOverlay()
        {
            try
            {
                if (shown)
                {
                    if (IsHandleCreated) { ShowWindow(Handle, SW_HIDE); }
                    shown = false;
                }
            }
            catch { }
        }

        private static string BuildKey(Rectangle monitor, int dpi, string[] texts, Color[] colors)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append(monitor.Left).Append(',').Append(monitor.Top).Append(',').
               Append(monitor.Width).Append(',').Append(monitor.Height).Append('|').Append(dpi);
            for (int i = 0; i < texts.Length; i++)
            {
                sb.Append('|').Append(texts[i]).Append('#');
                if (colors != null && i < colors.Length)
                {
                    Color c = colors[i];
                    sb.Append(c.R).Append(',').Append(c.G).Append(',').Append(c.B);
                }
            }
            return sb.ToString();
        }

        // Draws the text without any background: white bold letters with a
        // dark outline and a small shadow. The picture is put into the layered
        // window and the window is placed so that the text starts at the same
        // distance from the corner of the monitor on every side.
        private void RenderAndApply(Rectangle monitor, int dpi, string[] texts, Color[] colors)
        {
            float scale = dpi / 96f;
            float em = 16f * scale;
            float gap = em * 0.32f;
            float margin = 24f * scale;
            float pad = (float)Math.Ceiling(em * 0.40f) + 2f;

            FontFamily family = new FontFamily("Segoe UI");
            StringFormat fmt = StringFormat.GenericTypographic;

            List<GraphicsPath> paths = new List<GraphicsPath>();
            List<Color> fills = new List<Color>();
            float cx = 0f;
            float minX = float.MaxValue, maxX = float.MinValue;
            float minY = float.MaxValue, maxY = float.MinValue;

            for (int i = 0; i < texts.Length; i++)
            {
                if (texts[i] == null || texts[i].Length == 0) { continue; }
                if (i > 0)
                {
                    GraphicsPath dot = new GraphicsPath();
                    dot.AddString("\u00B7", family, (int)FontStyle.Bold, em * 0.95f,
                        new PointF(cx + gap, -1f), fmt);
                    RectangleF db = dot.GetBounds();
                    paths.Add(dot);
                    fills.Add(DotColor);
                    if (db.Left < minX) { minX = db.Left; }
                    if (db.Right > maxX) { maxX = db.Right; }
                    if (db.Top < minY) { minY = db.Top; }
                    if (db.Bottom > maxY) { maxY = db.Bottom; }
                    cx = db.Right + gap;
                }

                GraphicsPath p = new GraphicsPath();
                p.AddString(texts[i], family, (int)FontStyle.Bold, em, new PointF(cx, 0f), fmt);
                RectangleF b = p.GetBounds();
                paths.Add(p);
                Color col = NormalColor;
                if (colors != null && i < colors.Length) { col = colors[i]; }
                fills.Add(col);
                if (b.Left < minX) { minX = b.Left; }
                if (b.Right > maxX) { maxX = b.Right; }
                if (b.Top < minY) { minY = b.Top; }
                if (b.Bottom > maxY) { maxY = b.Bottom; }
                cx = b.Right;
            }
            if (paths.Count == 0) { return; }

            int w = (int)Math.Ceiling(maxX - minX + pad * 2f);
            int h = (int)Math.Ceiling(maxY - minY + pad * 2f);
            if (w < 4) { w = 4; }
            if (h < 4) { h = 4; }

            int padPx = (int)Math.Round(pad);
            int marginPx = (int)Math.Round(margin);

            using (Bitmap bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.Transparent);
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.TranslateTransform(pad - minX, pad - minY);

                    // the soft dark shadow behind every part
                    float sdx = em * 0.06f;
                    float sdy = em * 0.085f;
                    using (SolidBrush shadow = new SolidBrush(Color.FromArgb(120, 0, 0, 0)))
                    {
                        foreach (GraphicsPath p in paths)
                        {
                            using (GraphicsPath sh = (GraphicsPath)p.Clone())
                            {
                                using (Matrix m = new Matrix())
                                {
                                    m.Translate(sdx, sdy);
                                    sh.Transform(m);
                                }
                                g.FillPath(shadow, sh);
                            }
                        }
                    }

                    // the dark outline of the letters
                    float penWidth = Math.Max(2f, em * 0.16f);
                    using (Pen pen = new Pen(Color.FromArgb(225, 12, 14, 18), penWidth))
                    {
                        pen.LineJoin = LineJoin.Round;
                        foreach (GraphicsPath p in paths)
                        {
                            g.DrawPath(pen, p);
                        }
                    }

                    // the letters themselves
                    for (int i = 0; i < paths.Count; i++)
                    {
                        using (SolidBrush fill = new SolidBrush(fills[i]))
                        {
                            g.FillPath(fill, paths[i]);
                        }
                    }
                }
                foreach (GraphicsPath p in paths) { p.Dispose(); }

                IntPtr hBitmap = bmp.GetHbitmap(Color.FromArgb(0));
                IntPtr screenDc = GetDC(IntPtr.Zero);
                IntPtr memDc = CreateCompatibleDC(screenDc);
                try
                {
                    IntPtr old = SelectObject(memDc, hBitmap);
                    POINT dst = new POINT(monitor.Left + marginPx - padPx, monitor.Top + marginPx - padPx);
                    Size size = new Size(w, h);
                    POINT src = new POINT(0, 0);
                    BLENDFUNCTION blend = new BLENDFUNCTION();
                    blend.BlendOp = AC_SRC_OVER;
                    blend.BlendFlags = 0;
                    blend.SourceConstantAlpha = 255;
                    blend.AlphaFormat = AC_SRC_ALPHA;

                    IntPtr hwnd = Handle;
                    UpdateLayeredWindow(hwnd, screenDc, ref dst, ref size, memDc, ref src, 0, ref blend, ULW_ALPHA);
                    SelectObject(memDc, old);
                    ShowWindow(hwnd, SW_SHOWNOACTIVATE);
                    shown = true;
                    SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0,
                        SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
                }
                finally
                {
                    DeleteObject(hBitmap);
                    DeleteDC(memDc);
                    ReleaseDC(IntPtr.Zero, screenDc);
                }
            }
        }
    }
}
