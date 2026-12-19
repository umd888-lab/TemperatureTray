namespace TemperatureTray
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Drawing.Drawing2D;
    using System.Drawing.Imaging;
    using System.IO;
    using System.Reflection;

    // The picture of the notification area.
    //
    // The shell draws the icon at a size that depends on the display scaling
    // (16 px at 100 %, 20 px at 125 %, 24 px at 150 %, 32 px at 200 %). The
    // shell scales the icon it gets from the application, so a 16x16 picture
    // would be stretched to 20 px and would look blurry.
    //
    // Therefore the size is taken from the scaling of the shell itself and
    // the icon is drawn exactly in that size - the shell then draws it 1:1
    // and the digits stay sharp. The multi-resolution .ico file (used for the
    // notifications) holds all the usual sizes as well.
    public static class TempIcon
    {
        // The digits are drawn 30 % larger than in the very first version.
        public const double DigitGrowth = 1.30;

        // Two palettes. The pale one is bright and was used for the classic
        // look, it works on the dark taskbar but almost disappears on the
        // light one. The deep one is darker and keeps a readable contrast on
        // both taskbars.
        private static readonly Dictionary<string, Color> PalettePale = new Dictionary<string, Color>();
        private static readonly Dictionary<string, Color> PaletteDeep = new Dictionary<string, Color>();

        // The background of the "tile" style.
        private static readonly Color TileColor = Color.FromArgb(42, 42, 42);

        static TempIcon()
        {
            PalettePale["ok"] = Color.FromArgb(90, 200, 120);
            PalettePale["warn"] = Color.FromArgb(235, 190, 60);
            PalettePale["hot"] = Color.FromArgb(240, 80, 70);
            PalettePale["none"] = Color.FromArgb(120, 120, 120);

            PaletteDeep["ok"] = Color.FromArgb(0, 150, 60);
            PaletteDeep["warn"] = Color.FromArgb(170, 100, 0);
            PaletteDeep["hot"] = Color.FromArgb(200, 40, 40);
            PaletteDeep["none"] = Color.FromArgb(100, 100, 100);
        }

        // The level decides the colour only - the exact shade depends on the
        // style. The thresholds are the user's ones: the colour turns warm
        // ten degrees before the threshold and hot at the threshold. A
        // threshold of 0 means "do not warn" - the colour stays normal.
        public static string LevelOf(double? value, int threshold)
        {
            if (!value.HasValue || value.Value < 0) { return "none"; }
            if (threshold > 0)
            {
                if (value.Value >= threshold) { return "hot"; }
                if (value.Value >= threshold - 10) { return "warn"; }
            }
            return "ok";
        }

        // The pixels of the bitmap as they are stored inside a .ico file:
        // the rows are flipped, because LockBits gives top-down rows and a
        // DIB inside an .ico is stored bottom-up.
        internal static byte[] DibBytes(Bitmap bmp)
        {
            int w = bmp.Width;
            int h = bmp.Height;
            Rectangle rect = new Rectangle(0, 0, w, h);
            BitmapData data = bmp.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                int stride = data.Stride;
                byte[] src = new byte[stride * h];
                System.Runtime.InteropServices.Marshal.Copy(data.Scan0, src, 0, src.Length);
                byte[] dst = new byte[src.Length];
                for (int y = 0; y < h; y++)
                {
                    Array.Copy(src, y * stride, dst, (h - 1 - y) * stride, stride);
                }
                return dst;
            }
            finally
            {
                bmp.UnlockBits(data);
            }
        }

        // The rectangle that contains the really painted pixels of a bitmap.
        //
        // The advance width of the text includes the side bearings of the
        // font and is therefore much wider than the digits themselves - only
        // the real pixels decide whether the number fits into the icon.
        private struct InkBounds
        {
            public int MinX;
            public int MinY;
            public int W;
            public int H;
            public bool Found;
        }

        private static InkBounds GetInkBounds(Bitmap bmp)
        {
            int w = bmp.Width;
            int h = bmp.Height;
            Rectangle rect = new Rectangle(0, 0, w, h);
            BitmapData data = bmp.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            InkBounds ink = new InkBounds();
            ink.MinX = w; ink.MinY = h; ink.W = 0; ink.H = 0; ink.Found = false;
            try
            {
                int stride = data.Stride;
                byte[] bytes = new byte[stride * h];
                System.Runtime.InteropServices.Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
                int minX = w, maxX = -1, minY = h, maxY = -1;
                for (int y = 0; y < h; y++)
                {
                    int row = y * stride;
                    for (int x = 0; x < w; x++)
                    {
                        // BGRA - the alpha channel is the last byte of a pixel
                        if (bytes[row + (x * 4) + 3] > 16)
                        {
                            if (x < minX) { minX = x; }
                            if (x > maxX) { maxX = x; }
                            if (y < minY) { minY = y; }
                            if (y > maxY) { maxY = y; }
                        }
                    }
                }
                if (maxX >= 0)
                {
                    ink.MinX = minX; ink.MinY = minY;
                    ink.W = maxX - minX + 1; ink.H = maxY - minY + 1;
                    ink.Found = true;
                }
            }
            finally
            {
                bmp.UnlockBits(data);
            }
            return ink;
        }

        // The digits on a transparent canvas. The canvas is bigger than the
        // icon, so the pixels of the digits can never be cut off while they
        // are measured.
        private static Bitmap DrawDigits(string digits, double fontSize, int canvasSize, Brush brush)
        {
            Bitmap bmp = new Bitmap(canvasSize, canvasSize, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.Transparent);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;

                // The format is created explicitly: the default one wraps the
                // text into two lines as soon as it does not fit, and the
                // digits then end up in the corner of the icon instead of in
                // the middle.
                using (StringFormat sf = new StringFormat())
                {
                    sf.Alignment = StringAlignment.Center;
                    sf.LineAlignment = StringAlignment.Center;
                    sf.FormatFlags = StringFormatFlags.NoWrap;
                    sf.Trimming = StringTrimming.None;

                    using (Font font = new Font("Segoe UI", (float)fontSize, FontStyle.Bold, GraphicsUnit.Pixel))
                    {
                        RectangleF rect = new RectangleF(0, 0, canvasSize, canvasSize);
                        g.DrawString(digits, font, brush, rect, sf);
                    }
                }
            }
            return bmp;
        }

        // Fills a rounded square into the bitmap.
        //
        // The square is bigger than the icon: it reaches over the edge on
        // every side and the part outside is cut off by the edge of the icon.
        // So the visible square is bigger than the icon itself.
        //
        // Every pixel is covered with 16 sample points, so all four corners
        // come out exactly the same. Drawn with GDI+, the arcs land on the
        // pixel grid and the rounding of a corner depended on where it
        // landed.
        private static void FillRoundBadge(Bitmap bmp, Color color, int bleed, int radius)
        {
            int w = bmp.Width;
            int h = bmp.Height;
            double r = radius;
            double l = -bleed;
            double t = -bleed;
            double rr = w + bleed;
            double bb = h + bleed;
            double r2 = r * r;
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    int hits = 0;
                    for (int sy = 0; sy < 4; sy++)
                    {
                        for (int sx = 0; sx < 4; sx++)
                        {
                            double px = x + ((sx + 0.5) / 4.0);
                            double py = y + ((sy + 0.5) / 4.0);
                            // the centre of the arc of the corner the point is in
                            double cx = px;
                            double cy = py;
                            if (px < (l + r)) { cx = l + r; }
                            else if (px > (rr - r)) { cx = rr - r; }
                            if (py < (t + r)) { cy = t + r; }
                            else if (py > (bb - r)) { cy = bb - r; }
                            double dx = px - cx;
                            double dy = py - cy;
                            if (((dx * dx) + (dy * dy)) <= r2) { hits++; }
                        }
                    }
                    if (hits > 0)
                    {
                        int alpha = (int)Math.Round(255.0 * hits / 16.0);
                        bmp.SetPixel(x, y, Color.FromArgb(alpha, color.R, color.G, color.B));
                    }
                }
            }
        }

        // The .ico file with the given sizes.
        //
        //   text   - the digits on the icon
        //   level  - ok, warn, hot or none (the colour)
        //   sizes  - the sizes of the pictures inside the file
        //   style  - large, classic, square or tile
        public static byte[] BuildBytes(string text, string level, int[] sizes, string style)
        {
            string digits = "";
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if ((c >= '0' && c <= '9') || c == '-') { digits += c; }
            }
            if (digits.Length == 0) { digits = "--"; }
            int n = digits.Length;

            // the smaller the size, the more room the digits need
            double ratio;
            if (n <= 1) { ratio = 1.00; }
            else if (n == 2) { ratio = 0.95; }
            else if (n == 3) { ratio = 0.72; }
            else { ratio = 0.60; }

            if (!PalettePale.ContainsKey(level)) { level = "none"; }

            // --- the look is chosen in the tray menu --------------------------------
            //   large   - bright digits in the deep palette, no background; the
            //             digits use the whole icon and read well on a light taskbar
            //   square  - rounded square in the temperature colour, white digits
            //   tile    - dark rounded square, bright digits
            // The old "classic" style is gone and is drawn as "large".
            if (style == "classic") { style = "large"; }
            Color? bgColor = null;
            Color digitColor = PalettePale[level];
            double growth = DigitGrowth;
            bool tile = false;
            if (style == "large")
            {
                digitColor = PaletteDeep[level];
                growth = 0;
            }
            else if (style == "square")
            {
                bgColor = PaletteDeep[level];
                digitColor = Color.White;
                growth = 0;
                tile = true;
            }
            else if (style == "tile")
            {
                bgColor = TileColor;
                digitColor = PalettePale[level];
                growth = 0;
                tile = true;
            }

            List<byte[]> frames = new List<byte[]>();
            List<int> frameSizes = new List<int>();

            using (SolidBrush brush = new SolidBrush(digitColor))
            {
                foreach (int size in sizes)
                {
                    // the canvas is three times the icon size: the digits are
                    // drawn there, measured and afterwards copied into the
                    // icon, so that they are centered by their real pixels and
                    // never clipped
                    int canvas = size * 3;

                    // The square the digits have to stay in. A tile keeps one
                    // pixel of air on every side, otherwise the digits would
                    // touch the background.
                    int limit = size - 1;
                    if (tile)
                    {
                        int margin = 1;
                        limit = size - (2 * margin);
                    }
                    if (limit < 6) { limit = 6; }

                    // 1) the font size of the original drawing - the base for
                    //    the growth
                    double startSize = size * 1.5;
                    if (growth > 0)
                    {
                        double baseSize = size * ratio;
                        using (Bitmap measBmp = new Bitmap(8, 8))
                        {
                            using (Graphics meas = Graphics.FromImage(measBmp))
                            using (StringFormat sfm = new StringFormat())
                            {
                                sfm.FormatFlags = StringFormatFlags.NoWrap;
                                for (int i = 0; i < 30; i++)
                                {
                                    float mWidth;
                                    float mHeight;
                                    using (Font font = new Font("Segoe UI", (float)baseSize, FontStyle.Bold, GraphicsUnit.Pixel))
                                    {
                                        SizeF m = meas.MeasureString(digits, font, PointF.Empty, sfm);
                                        mWidth = m.Width;
                                        mHeight = m.Height;
                                    }
                                    if (mWidth <= (size - 1) && mHeight <= (size - 1)) { break; }
                                    baseSize = baseSize - 0.5;
                                    if (baseSize < 5) { break; }
                                }
                            }
                        }
                        startSize = baseSize * growth;
                    }

                    // 2) shrink the font until the really painted pixels fit.
                    //    One probe is drawn at the nominal size and scaled to
                    //    the limit - without that estimate the search starts
                    //    far too big on large icon sizes and runs out of steps
                    //    before it reaches a fitting size.
                    double fontSize = startSize;
                    Bitmap probe = DrawDigits(digits, size, canvas, brush);
                    InkBounds probeInk = GetInkBounds(probe);
                    if (probeInk.Found)
                    {
                        double sw = (double)limit / (double)probeInk.W;
                        double sh = (double)limit / (double)probeInk.H;
                        double est = size * Math.Min(sw, sh) * 0.99;
                        if (est < fontSize) { fontSize = est; }
                    }
                    probe.Dispose();
                    if (fontSize < 5) { fontSize = 5; }

                    Bitmap bestCanvas = null;
                    InkBounds bestInk = new InkBounds();
                    // The first fitting size is kept as a reserve: if there is
                    // no size with an even leftover, this one is used.
                    Bitmap firstCanvas = null;
                    InkBounds firstInk = new InkBounds();
                    // Keep looking a little further for a size that leaves
                    // an even gap on all four sides (some glyph pairs need
                    // more than a few 0.25 px steps to change their parity).
                    for (int i = 0; i < 200; i++)
                    {
                        Bitmap test = DrawDigits(digits, fontSize, canvas, brush);
                        InkBounds ink = GetInkBounds(test);
                        if (!ink.Found) { test.Dispose(); break; }
                        if (ink.W <= limit && ink.H <= limit)
                        {
                            // The digits sit in the middle of the badge, so
                            // the gap on the left and on the right (and on
                            // the top and at the bottom) has to be the same.
                            // That is only possible when the free space in
                            // both directions is even - with an odd number
                            // one of the two gaps is always a pixel bigger.
                            // If the first fitting size gives such a half
                            // pixel shift, the font is made a little smaller
                            // until both gaps are exactly equal.
                            bool evenWidth = ((size - ink.W) % 2) == 0;
                            bool evenHeight = ((size - ink.H) % 2) == 0;
                            if (evenWidth && evenHeight)
                            {
                                bestCanvas = test;
                                bestInk = ink;
                                break;
                            }
                            if (firstCanvas == null)
                            {
                                firstCanvas = test;
                                firstInk = ink;
                            }
                            else { test.Dispose(); }
                        }
                        else { test.Dispose(); }
                        fontSize = fontSize - 0.25;
                        if (fontSize < 5) { break; }
                    }
                    if (bestCanvas == null)
                    {
                        if (firstCanvas != null)
                        {
                            bestCanvas = firstCanvas;
                            bestInk = firstInk;
                        }
                        else
                        {
                            // nothing fitted: draw smaller, but never bigger
                            // than the limit
                            fontSize = size * 0.6;
                            if (fontSize > limit) { fontSize = limit; }
                            bestCanvas = DrawDigits(digits, fontSize, canvas, brush);
                            bestInk = GetInkBounds(bestCanvas);
                        }
                    }

                    // 3) draw the background and copy the digits, centered by
                    //    their pixels
                    Bitmap bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
                    using (Graphics g = Graphics.FromImage(bmp))
                    {
                        g.Clear(Color.Transparent);
                        if (bgColor.HasValue)
                        {
                            // The badge of the style "square" is 20 % bigger
                            // than the icon: it reaches a tenth over the edge
                            // on every side and the edge of the icon cuts the
                            // overflow off. The visible square is therefore
                            // bigger and fills the whole slot, and all four
                            // corners are exactly the same.
                            int bleed = 0;
                            int radius = 0;
                            if (style == "square")
                            {
                                bleed = (int)Math.Round(size * 0.1);
                                radius = (int)Math.Round(size * 0.45);
                            }
                            else if (style == "tile")
                            {
                                radius = (int)Math.Round(size * 0.2);
                            }
                            if (radius < 2) { radius = 2; }
                            FillRoundBadge(bmp, bgColor.Value, bleed, radius);
                            // the digits are drawn in the middle of the badge,
                            // so the margin around them stays the same on
                            // every side
                            CopyInk(g, bmp, bestCanvas, bestInk, size);
                        }
                        else
                        {
                            g.InterpolationMode = InterpolationMode.NearestNeighbor;
                            g.PixelOffsetMode = PixelOffsetMode.Half;
                            CopyInk(g, bmp, bestCanvas, bestInk, size);
                        }
                    }
                    bestCanvas.Dispose();

                    frames.Add(DibBytes(bmp));
                    frameSizes.Add(size);
                    bmp.Dispose();
                }
            }

            return BuildIco(frames, frameSizes);
        }

        // Copies the painted pixels of the digits into the icon, centered by
        // their real pixels.
        private static void CopyInk(Graphics g, Bitmap bmp, Bitmap canvas, InkBounds ink, int size)
        {
            if (!ink.Found) { return; }
            int dx = (int)Math.Floor((size - ink.W) / 2.0);
            int dy = (int)Math.Floor((size - ink.H) / 2.0);
            Rectangle dst = new Rectangle(dx, dy, ink.W, ink.H);
            Rectangle src = new Rectangle(ink.MinX, ink.MinY, ink.W, ink.H);
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(canvas, dst, src, GraphicsUnit.Pixel);
        }

        // The .ico file: the directory, the entries and the pictures.
        //
        // A picture is either a normal picture (the pixels and the mask) or a
        // PNG file. Windows understands PNG in an .ico file and the file is
        // then much smaller - that is used for the big sizes.
        private static byte[] BuildIco(List<byte[]> frames, List<int> sizes)
        {
            List<bool> png = new List<bool>();
            for (int i = 0; i < frames.Count; i++) { png.Add(false); }
            return BuildIco(frames, sizes, png);
        }

        private static byte[] BuildIco(List<byte[]> frames, List<int> sizes, List<bool> isPng)
        {
            int count = sizes.Count;
            using (MemoryStream ms = new MemoryStream())
            using (BinaryWriter bw = new BinaryWriter(ms))
            {
                bw.Write((UInt16)0);              // reserved
                bw.Write((UInt16)1);              // type: icon
                bw.Write((UInt16)count);

                int[] maskStride = new int[count];
                int[] total = new int[count];
                int offset = 6 + (16 * count);
                for (int i = 0; i < count; i++)
                {
                    maskStride[i] = ((sizes[i] + 31) & ~31) / 8;
                    if (isPng[i])
                    {
                        total[i] = frames[i].Length;
                    }
                    else
                    {
                        total[i] = 40 + frames[i].Length + (maskStride[i] * sizes[i]);
                    }
                    offset += total[i];
                }

                // ICONDIRENTRY: width, height, colours, reserved, planes,
                // bitcount, size, offset
                int pos = 6;
                for (int i = 0; i < count; i++)
                {
                    int dim = 0;
                    if (sizes[i] < 256) { dim = sizes[i]; }
                    bw.Write((Byte)dim);
                    bw.Write((Byte)dim);
                    bw.Write((Byte)0);
                    bw.Write((Byte)0);
                    // A picture in PNG has no colour depth - zero tells
                    // Windows that the picture is a PNG file.
                    if (isPng[i])
                    {
                        bw.Write((UInt16)0);
                        bw.Write((UInt16)0);
                    }
                    else
                    {
                        bw.Write((UInt16)1);
                        bw.Write((UInt16)32);
                    }
                    bw.Write((UInt32)total[i]);
                    bw.Write((UInt32)(pos + (16 * count)));
                    pos += total[i];
                }

                // the pictures: BITMAPINFOHEADER (the height is doubled for
                // the mask), the BGRA pixels and an empty AND mask
                for (int i = 0; i < count; i++)
                {
                    byte[] bytes = frames[i];
                    if (isPng[i])
                    {
                        bw.Write(bytes);
                        continue;
                    }
                    bw.Write((UInt32)40);            // biSize
                    bw.Write((Int32)sizes[i]);       // biWidth
                    bw.Write((Int32)(sizes[i] * 2)); // biHeight (XOR + AND)
                    bw.Write((UInt16)1);             // biPlanes
                    bw.Write((UInt16)32);            // biBitCount
                    bw.Write((UInt32)0);             // biCompression: BI_RGB
                    bw.Write((UInt32)bytes.Length);  // biSizeImage
                    bw.Write((Int32)0);
                    bw.Write((Int32)0);
                    bw.Write((UInt32)0);
                    bw.Write((UInt32)0);
                    bw.Write(bytes);
                    bw.Write(new byte[maskStride[i] * sizes[i]]);
                }

                bw.Flush();
                return ms.ToArray();
            }
        }

        // The picture as a PNG file.
        private static byte[] PngBytes(Bitmap bmp)
        {
            using (MemoryStream ms = new MemoryStream())
            {
                bmp.Save(ms, ImageFormat.Png);
                return ms.ToArray();
            }
        }

        // The icon of the notification area: only the size of the shell.
        public static Icon BuildIcon(string text, string level, int size, string style)
        {
            byte[] bytes = BuildBytes(text, level, new int[] { size }, style);
            using (MemoryStream ms = new MemoryStream(bytes))
            {
                return new Icon(ms);
            }
        }

        // The .ico file of the notifications: all the usual sizes.
        public static byte[] BuildNotificationBytes(int[] sizes, string style)
        {
            return BuildBytes("45", "ok", sizes, style);
        }

        // The icon of the program file itself. Every frame is made from the
        // coloured thermometer mark and stored as a PNG: the pictures keep
        // every detail and are much smaller than uncompressed bitmaps.
        //
        // The shipped build/app.ico is prepared from the supplied original
        // image by build/make_app_icon.py: its transparent margins are
        // trimmed, the master is resampled with Lanczos in premultiplied
        // alpha and the .ico is packed at all the usual sizes. This method
        // is kept for the --make-icon builder helper.
        public static byte[] BuildAppBytes(int[] sizes)
        {
            List<byte[]> frames = new List<byte[]>();
            List<int> frameSizes = new List<int>();
            List<bool> isPng = new List<bool>();

            foreach (int size in sizes)
            {
                Bitmap bmp = BuildAppBitmap(size);

                // from 64 pixels on the picture is stored as PNG
                if (size >= 64)
                {
                    frames.Add(PngBytes(bmp));
                    isPng.Add(true);
                }
                else
                {
                    frames.Add(DibBytes(bmp));
                    isPng.Add(false);
                }
                frameSizes.Add(size);
                bmp.Dispose();
            }

            return BuildIco(frames, frameSizes, isPng);
        }

        // The mark of the program as a picture. The optimized master is
        // embedded into the program as the resource "AppIcon.png" (128 px);
        // the windows ask for it at 32 or 44 logical pixels, so the small
        // copy is enough and does not make the exe larger than necessary.
        // Every requested size is resampled from the master.
        public static Bitmap BuildAppBitmap(int size)
        {
            if (size < 8) { size = 8; }
            if (size > 512) { size = 512; }
            try
            {
                using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("AppIcon.png"))
                {
                    if (stream != null)
                    {
                        using (Image source = Image.FromStream(stream))
                        {
                            if (source.Width == size && source.Height == size)
                            {
                                return new Bitmap(source);
                            }
                            Bitmap resized = new Bitmap(size, size, PixelFormat.Format32bppArgb);
                            using (Graphics g = Graphics.FromImage(resized))
                            {
                                g.Clear(Color.Transparent);
                                g.CompositingQuality = CompositingQuality.HighQuality;
                                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                                g.SmoothingMode = SmoothingMode.HighQuality;
                                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                                using (ImageAttributes attributes = new ImageAttributes())
                                {
                                    attributes.SetWrapMode(WrapMode.TileFlipXY);
                                    g.DrawImage(source, new Rectangle(0, 0, size, size),
                                        0, 0, source.Width, source.Height, GraphicsUnit.Pixel, attributes);
                                }
                            }
                            return resized;
                        }
                    }
                }
            }
            catch { }
            return BuildLegacyAppBitmap(size);
        }

        // The old drawn mark: a flat blue squircle with "°CPU". It is only a
        // fallback for builds that were made without the embedded resource.
        private static Bitmap BuildLegacyAppBitmap(int size)
        {
            if (size < 8) { size = 8; }
            if (size > 512) { size = 512; }

            Bitmap bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            FillSquircle(bmp, Color.FromArgb(0, 103, 192));

            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                using (Bitmap mark = DrawAppWordmark(size))
                {
                    if (mark != null) { g.DrawImageUnscaled(mark, 0, 0); }
                }
            }
            return bmp;
        }

        // Fills the whole bitmap with a superellipse (a squircle) - the shape
        // of the modern application icons. Every pixel is covered with 4 x 4
        // sample points, so all four corners are exactly the same and the
        // edge is smooth at every size.
        private static void FillSquircle(Bitmap bmp, Color color)
        {
            int w = bmp.Width;
            int h = bmp.Height;
            double cx = w / 2.0;
            double cy = h / 2.0;
            double a = w / 2.0;
            double b = h / 2.0;
            const double power = 4.6;
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    int hits = 0;
                    for (int sy = 0; sy < 4; sy++)
                    {
                        for (int sx = 0; sx < 4; sx++)
                        {
                            double px = x + ((sx + 0.5) / 4.0);
                            double py = y + ((sy + 0.5) / 4.0);
                            double u = Math.Abs(px - cx) / a;
                            double v = Math.Abs(py - cy) / b;
                            if (Math.Pow(u, power) + Math.Pow(v, power) <= 1.0) { hits++; }
                        }
                    }
                    if (hits > 0)
                    {
                        int alpha = (int)Math.Round(255.0 * hits / 16.0);
                        bmp.SetPixel(x, y, Color.FromArgb(alpha, color.R, color.G, color.B));
                    }
                }
            }
        }

        // The wordmark of the program: "°CPU" in white.
        //
        // The degree sign is drawn as a ring and not taken from the font: the
        // font blurs it in small sizes, while the ring stays sharp in every
        // size. The ring is aligned by height with the wordmark: its centre is
        // on the middle of the height of the letters.
        //
        // In the small sizes (the list of files, the header of the window)
        // only "°C" is drawn - the whole word would not be readable there.
        private static Bitmap DrawAppWordmark(int size)
        {
            // the smallest sizes (the list of files at 100 %) have no room for
            // the ring: only one big letter stays readable there
            bool tiny = size < 22;
            bool small = size < 48;
            string text = small ? "C" : "CPU";

            float maxTextWidth = size * (tiny ? 0.62f : (small ? 0.46f : 0.66f));

            // The letters are drawn on a separate canvas: the real pixels of
            // the text are needed to put the circle in the right place.
            Bitmap canvas = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            Font font = null;
            float fontSize = size * (tiny ? 0.82f : (small ? 0.60f : 0.44f));
            Bitmap result = null;
            try
            {
                using (Graphics g = Graphics.FromImage(canvas))
                {
                    g.Clear(Color.Transparent);
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;

                    using (StringFormat sf = new StringFormat())
                    {
                        sf.Alignment = StringAlignment.Center;
                        sf.LineAlignment = StringAlignment.Center;
                        sf.FormatFlags = StringFormatFlags.NoWrap;
                        sf.Trimming = StringTrimming.None;

                        // The font is made smaller until the letters fit.
                        for (int i = 0; i < 6; i++)
                        {
                            if (font != null) { font.Dispose(); font = null; }
                            font = new Font("Segoe UI", fontSize, FontStyle.Bold, GraphicsUnit.Pixel);
                            SizeF measured = g.MeasureString(text, font, int.MaxValue, StringFormat.GenericTypographic);
                            if (measured.Width <= maxTextWidth || fontSize <= 6f) { break; }
                            fontSize = fontSize * maxTextWidth / measured.Width;
                        }

                        RectangleF rect = new RectangleF(0, 0, size, size);
                        g.DrawString(text, font, Brushes.White, rect, sf);
                    }
                }

                InkBounds ink = GetInkBounds(canvas);
                if (!ink.Found) { return null; }

                // The ring of the degree sign is in the middle of the height
                // of the letters - aligned by height with the wordmark.
                float ringSize = tiny ? 0f : ink.H * 0.42f;
                float gap = tiny ? 0f : ink.H * 0.20f;
                float penWidth = ringSize > 0f ? Math.Max(1f, ringSize * 0.26f) : 0f;
                if (penWidth > ringSize * 0.45f) { penWidth = ringSize * 0.45f; }

                // The ring and the letters together are put into the middle.
                float groupLeft = ink.MinX - gap - ringSize;
                float groupRight = ink.MinX + ink.W;
                float shift = (size - (groupRight - groupLeft)) / 2f - groupLeft;

                result = new Bitmap(size, size, PixelFormat.Format32bppArgb);
                using (Graphics g = Graphics.FromImage(result))
                {
                    g.Clear(Color.Transparent);
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.InterpolationMode = InterpolationMode.NearestNeighbor;
                    // The letters and the ring are moved together: the whole
                    // group is in the middle of the square.
                    int move = (int)Math.Round(shift);
                    g.DrawImageUnscaled(canvas, move, 0);

                    if (ringSize > 0f)
                    {
                        float ringLeft = ink.MinX - gap - ringSize + shift;
                        float ringTop = ink.MinY + (ink.H - ringSize) / 2f;
                        float inset = penWidth / 2f;
                        using (Pen pen = new Pen(Color.White, penWidth))
                        {
                            g.DrawEllipse(pen, ringLeft + inset, ringTop + inset,
                                ringSize - penWidth, ringSize - penWidth);
                        }
                    }
                }
            }
            finally
            {
                if (font != null) { font.Dispose(); }
                canvas.Dispose();
            }
            return result;
        }
    }
}
