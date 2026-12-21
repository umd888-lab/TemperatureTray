namespace TemperatureTray
{

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// A button with rounded corners.
//
// The ordinary button of Windows Forms is always a rectangle. Here the
// button draws itself: a rounded rectangle with the text in the middle.
// The radius of the corners grows with the scaling of the display, so
// that the button looks the same as the window around it.
public sealed class FluentButton : Button
{
    // The radius of the corners in pixels. It is set when the button is
    // made, from the scaling of the display.
    private int radius = 4;

    // The colour of the line around the button. If it is empty, there is
    // no line at all.
    private Color line = Color.Empty;

    public FluentButton()
    {
        // The button draws everything itself, so Windows Forms must not
        // draw the frame of the ordinary button under it.
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        // The ordinary button of Windows Forms is opaque: it tells the
        // window that the place under the button is already painted and
        // must not be erased. But the window does not paint the places
        // under its children, so a little of the old picture stays there.
        // Where another blue control had been a moment ago, a blue line
        // showed up in the corner of the button. The button asks to be
        // erased first, and the line is gone.
        SetStyle(ControlStyles.Opaque, false);
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
    }

    // The radius of the corners.
    public int CornerRadius
    {
        get { return radius; }
        set { radius = value; Invalidate(); }
    }

    // The colour of the thin line around the button.
    public Color LineColor
    {
        get { return line; }
        set { line = value; Invalidate(); }
    }

    // The colour that is behind the button - the colour of the window it
    // stands on. The corners outside of the rounded shape show it.
    private Color BackgroundBehind()
    {
        Control c = Parent;
        while (c != null)
        {
            if (c.BackColor.A != 0) { return c.BackColor; }
            c = c.Parent;
        }
        return SystemColors.Control;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
        if (r.Width < 3 || r.Height < 3) { return; }

        int rad = radius;
        if (rad > r.Height / 2) { rad = r.Height / 2; }
        if (rad < 0) { rad = 0; }

        // The whole area of the button is filled with the colour of the
        // window first. Without it the smoothed edge of the rounded shape
        // would be mixed with whatever was left in the buffer, and a few
        // dark pixels would show up in the corners.
        using (SolidBrush b = new SolidBrush(BackgroundBehind()))
        {
            g.FillRectangle(b, ClientRectangle);
        }

        // The button is filled with its own colour. The corners outside of
        // the rounded shape stay empty, so the window shows through them.
        using (GraphicsPath p = FluentMenuRenderer.RoundedPath(r, rad))
        using (SolidBrush b = new SolidBrush(BackColor))
        {
            g.FillPath(b, p);
        }

        // A thin line around the button, following the rounded corners.
        if (line != Color.Empty)
        {
            using (GraphicsPath p = FluentMenuRenderer.RoundedPath(r, rad))
            using (Pen pen = new Pen(line, 1f))
            {
                g.DrawPath(pen, p);
            }
        }

        // The text of the button, in the middle.
        TextRenderer.DrawText(g, Text, Font, r, ForeColor,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
            TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }
}

// The colors of the menu - a quiet, light Fluent surface.
public sealed class FluentColorTable : ProfessionalColorTable
{
    public override Color ToolStripDropDownBackground { get { return Color.FromArgb(249, 249, 249); } }
    public override Color MenuBorder { get { return Color.FromArgb(228, 228, 228); } }
    // The frame around the item under the cursor is not wanted: the soft blue
    // background is enough.
    public override Color MenuItemBorder { get { return Color.FromArgb(233, 240, 250); } }
    public override Color MenuItemSelected { get { return Color.FromArgb(233, 240, 250); } }
    public override Color MenuItemSelectedGradientBegin { get { return Color.FromArgb(233, 240, 250); } }
    public override Color MenuItemSelectedGradientEnd { get { return Color.FromArgb(233, 240, 250); } }
    public override Color MenuItemPressedGradientBegin { get { return Color.FromArgb(240, 245, 251); } }
    public override Color MenuItemPressedGradientEnd { get { return Color.FromArgb(240, 245, 251); } }
    public override Color ImageMarginGradientBegin { get { return Color.FromArgb(249, 249, 249); } }
    public override Color ImageMarginGradientMiddle { get { return Color.FromArgb(249, 249, 249); } }
    public override Color ImageMarginGradientEnd { get { return Color.FromArgb(249, 249, 249); } }
    public override Color SeparatorDark { get { return Color.FromArgb(235, 235, 235); } }
    public override Color SeparatorLight { get { return Color.FromArgb(249, 249, 249); } }
    public override Color ToolStripBorder { get { return Color.FromArgb(228, 228, 228); } }
}

// The renderer of the menu.
public sealed class FluentMenuRenderer : ToolStripProfessionalRenderer
{
    // The width of the empty column in front of the picture of an item. The
    // mark of a chosen item goes into it. The column grows with the scaling
    // of the display, so that the mark does not sit on the picture.
    public static int CheckGap { get { return Dpi.Px(4); } }

    public static readonly Color Surface = Color.FromArgb(249, 249, 249);
    public static readonly Color Border = Color.FromArgb(228, 228, 228);
    public static readonly Color Text = Color.FromArgb(43, 43, 43);
    // The quiet text is dark enough to be read well on the light surface
    // (contrast about 5:1 at 9 pt).
    public static readonly Color TextMuted = Color.FromArgb(110, 110, 110);
    public static readonly Color TextStrong = Color.FromArgb(31, 31, 31);
    public static readonly Color Accent = Color.FromArgb(0, 95, 184);
    public static readonly Color AccentSoft = Color.FromArgb(233, 240, 250);
    public static readonly Color Line = Color.FromArgb(235, 235, 235);
    public static readonly Color Arrow = Color.FromArgb(120, 120, 120);

    public FluentMenuRenderer() : base(new FluentColorTable()) { }

    // A rectangle with rounded corners.
    public static GraphicsPath RoundedPath(Rectangle r, int radius) {
        GraphicsPath p = new GraphicsPath();
        int d = radius * 2;
        if (r.Width < d) d = r.Width;
        if (r.Height < d) d = r.Height;
        if (d <= 0) { p.AddRectangle(r); return p; }
        p.AddArc(r.Left, r.Top, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Top, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    public static GraphicsPath RoundedPathF(RectangleF r, float radius) {
        GraphicsPath p = new GraphicsPath();
        float d = radius * 2f;
        if (r.Width < d) d = r.Width;
        if (r.Height < d) d = r.Height;
        if (d <= 0f) { p.AddRectangle(r); return p; }
        p.AddArc(r.Left, r.Top, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Top, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    // The surface of the menu: light, with rounded corners.
    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) {
        Rectangle r = e.ToolStrip.ClientRectangle;
        if (r.Width < 2 || r.Height < 2) return;
        using (GraphicsPath p = RoundedPath(new Rectangle(0, 0, r.Width, r.Height), Dpi.Px(8)))
        using (SolidBrush b = new SolidBrush(Surface)) {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.FillPath(b, p);
        }
    }

    // A thin line around the menu, following the rounded corners.
    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e) {
        Rectangle r = e.ToolStrip.ClientRectangle;
        if (r.Width < 4 || r.Height < 4) return;
        using (GraphicsPath p = RoundedPath(new Rectangle(0, 0, r.Width - 1, r.Height - 1), Dpi.Px(8)))
        using (Pen pen = new Pen(Border, 1f)) {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.DrawPath(pen, p);
        }
    }

    // The item under the cursor gets a soft blue background.
    //
    // The place of the item is the origin of the drawing: the bounds of the
    // item are the ones of the menu, but here everything is counted from the
    // left upper corner of the item.
    //
    // The frame around the item is not wanted. Windows Forms draws it in the
    // same method, so the frame is covered by the soft blue background.
    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e) {
        if (!e.Item.Enabled || !e.Item.Selected) return;
        // the soft blue rectangle has the same gap on all four sides
        int dx = Dpi.Px(2);
        int dy = Dpi.Px(2);
        Rectangle h = new Rectangle(dx, dy, e.Item.Width - (2 * dx), e.Item.Height - (2 * dy));
        if (h.Width < 4 || h.Height < 4) return;
        using (GraphicsPath p = RoundedPath(h, Dpi.Px(4)))
        using (SolidBrush b = new SolidBrush(AccentSoft)) {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.FillPath(b, p);
        }
    }

    // The blue frame around the item under the cursor is not wanted: the
    // soft blue background is enough. The frame is drawn by Windows Forms
    // itself, in the colour "MenuItemBorder" of the colour table.
    protected override void OnRenderItemBackground(ToolStripItemRenderEventArgs e) {
        // The background of the item is drawn by OnRenderMenuItemBackground.
        // The method of the base class would draw the frame of the item.
    }

    // The text: dark, blue when the item is under the cursor.
    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e) {
        ToolStripItem item = e.Item;
        Color color = Text;
        // The status line is a disabled item, but it has to be read well: it
        // shows the state of the sensors.
        bool isStatus = (item.Name == "status");
        if (item is ToolStripLabel || isStatus) color = TextStrong;
        if (!item.Enabled && !isStatus) color = TextMuted;
        else if (item.Selected) color = Accent;
        string text = e.Text;
        // The ampersand of the shortcut is not shown as a letter.
        int amp = text.IndexOf('&');
        if (amp >= 0) text = text.Remove(amp, 1);
        TextRenderer.DrawText(e.Graphics, text, item.Font, e.TextRectangle, color,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
            TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine |
            TextFormatFlags.EndEllipsis);
    }

    // A thin separator with a small indent. The drawing is counted from the
    // left upper corner of the separator itself (as for any item), so only
    // its own size is used here.
    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e) {
        int y = e.Item.Height / 2;
        int x1 = Dpi.Px(10);
        int x2 = e.Item.Width - Dpi.Px(10);
        if (x2 <= x1) return;
        using (Pen pen = new Pen(Line, 1f)) {
            e.Graphics.DrawLine(pen, x1, y, x2, y);
        }
    }

    // A small chevron instead of the arrow of the old menu.
    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e) {
        // Only the items with a submenu get the chevron.
        if (!(e.Item is ToolStripDropDownItem)) { return; }
        Rectangle r = e.ArrowRectangle;
        int cx = r.Left + (r.Width / 2);
        int cy = r.Top + (r.Height / 2);
        int dx = Dpi.Px(2);
        int dy = Dpi.Px(4);
        using (Pen pen = new Pen(Arrow, Dpi.Pf(1.4f))) {
            pen.StartCap = LineCap.Round;
            pen.EndCap = LineCap.Round;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.DrawLines(pen, new Point[] {
                new Point(cx - dx, cy - dy), new Point(cx + dx, cy), new Point(cx - dx, cy + dy) });
        }
    }

    // The mark of a chosen item: a small blue tick.
    //
    // Windows Forms would draw a square with a tick in it and would hide
    // the picture of the item. The mark is therefore drawn by hand: the
    // picture is drawn first, the mark afterwards.
    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e) {
        // nothing - the mark is drawn together with the picture
    }

    // The picture of an item. It is drawn by hand, so that nothing can be
    // put over it and the mark of a chosen item can be drawn next to it.
    protected override void OnRenderItemImage(ToolStripItemImageRenderEventArgs e) {
        Image img = e.Item.Image;
        if (img == null) { return; }
        Rectangle r = e.ImageRectangle;
        // The picture is already in the size in which it is shown, so it is
        // copied as it is: every line stays sharp. It is never enlarged.
        e.Graphics.DrawImageUnscaled(img, r.Left, r.Top);
        // The mark is drawn after the picture, so that it cannot be covered.
        // It stands in the empty column on the left of the picture.
        ToolStripMenuItem mi = e.Item as ToolStripMenuItem;
        if (mi != null && mi.Checked) {
            int cx = r.Left + (CheckGap / 2);
            DrawTick(e.Graphics, r, cx);
        }
    }

    // A small blue tick.
    private static void DrawTick(Graphics g, Rectangle area, int cx) {
        int cy = area.Top + (area.Height / 2);
        int d = Dpi.Px(2);
        using (Pen pen = new Pen(Accent, Dpi.Pf(1.5f))) {
            pen.StartCap = LineCap.Round;
            pen.EndCap = LineCap.Round;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.DrawLines(pen, new Point[] {
                new Point(cx - d, cy), new Point(cx - (d / 3), cy + (d * 3 / 4)), new Point(cx + d, cy - d) });
        }
    }
}

// The simple line icons of the menu.
//
// The icons are drawn as vectors: the drawing happens in the units of a
// 16 x 16 picture and the whole picture is scaled to the real size of the
// display. So the lines stay thin and the edges stay sharp at every scaling
// (16 pixels at 100 %, 20 at 125 %, 24 at 150 %, 32 at 200 %).
public static class FluentIcons
{
    private static readonly Color Ink = Color.FromArgb(96, 96, 96);

    // The size of the pictures in pixels. It is set once at the start of the
    // program, from the scaling of the display.
    private static int size = 16;

    // The empty column on the left of every picture. The mark of a chosen
    // item is drawn in it, so it never covers the picture.
    private static int gutter = 12;

    public static int Size { get { return size; } }
    public static int Gutter { get { return gutter; } }

    public static void Configure(int pixels) {
        if (pixels < 8) { pixels = 8; }
        if (pixels > 96) { pixels = 96; }
        size = pixels;
        // the column of the check mark: as narrow as the mark needs
        gutter = Dpi.Px(4);
    }

    // A blank picture with the empty column on the left.
    //
    // The picture is as wide as the column plus the square of the icon, so
    // that all the pictures of a menu have the same size and the text of
    // every item starts at the same place.
    private static Bitmap Canvas() {
        Bitmap b = new Bitmap(gutter + size, size, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(b)) {
            g.Clear(Color.Transparent);
        }
        return b;
    }

    // The drawing is done in the units of a 16 x 16 picture and is scaled to
    // the real size of the display. The lines are scaled with it, so they
    // stay thin and their edges stay sharp at every scaling (16 pixels at
    // 100 %, 20 at 125 %, 24 at 150 %, 32 at 200 %).
    private static Graphics Draw(Bitmap b) {
        Graphics g = Graphics.FromImage(b);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        g.InterpolationMode = InterpolationMode.HighQualityBilinear;
        float k = size / 16f;
        // The square of the icon stands in the empty column.
        g.TranslateTransform(gutter, 0f);
        g.ScaleTransform(k, k);
        return g;
    }

    private static Pen Stroke(Color c, float w) {
        Pen pen = new Pen(c, w);
        pen.StartCap = LineCap.Round;
        pen.EndCap = LineCap.Round;
        pen.LineJoin = LineJoin.Round;
        return pen;
    }

    // A filled circle - the state of the readings. It is drawn solid, so
    // that the line of the status is read at a glance.
    public static Bitmap Ring(Color c) {
        Bitmap b = Canvas();
        using (Graphics g = Draw(b))
        using (SolidBrush brush = new SolidBrush(c)) {
            g.FillEllipse(brush, 3.4f, 3.4f, 9.2f, 9.2f);
        }
        return b;
    }

    // Three lines - the list of the readings.
    public static Bitmap List() {
        Bitmap b = Canvas();
        using (Graphics g = Draw(b))
        using (Pen pen = Stroke(Ink, 1.4f)) {
            g.DrawLine(pen, 3.5f, 4.5f, 12.5f, 4.5f);
            g.DrawLine(pen, 3.5f, 8f, 12.5f, 8f);
            g.DrawLine(pen, 3.5f, 11.5f, 12.5f, 11.5f);
        }
        return b;
    }

    // A gear - the settings.
    public static Bitmap Gear() {
        Bitmap b = Canvas();
        using (Graphics g = Draw(b))
        using (Pen pen = Stroke(Ink, 1.3f)) {
            g.DrawEllipse(pen, 5.2f, 5.2f, 5.6f, 5.6f);
            for (int i = 0; i < 8; i++) {
                double a = i * Math.PI / 4.0;
                double c = Math.Cos(a);
                double s = Math.Sin(a);
                g.DrawLine(pen, (float)(8.0 + (c * 4.3)), (float)(8.0 + (s * 4.3)),
                                 (float)(8.0 + (c * 6.3)), (float)(8.0 + (s * 6.3)));
            }
        }
        return b;
    }

    // Two squares - the look of the icon.
    public static Bitmap Screen() {
        Bitmap b = Canvas();
        using (Graphics g = Draw(b))
        using (Pen pen = Stroke(Ink, 1.3f)) {
            using (GraphicsPath p = FluentMenuRenderer.RoundedPathF(new RectangleF(2.6f, 2.6f, 10.8f, 10.8f), 2.2f)) {
                g.DrawPath(pen, p);
            }
            g.DrawRectangle(pen, 6f, 6f, 4f, 4f);
        }
        return b;
    }

    // A globe - the language of the interface.
    public static Bitmap Globe() {
        Bitmap b = Canvas();
        using (Graphics g = Draw(b))
        using (Pen pen = Stroke(Ink, 1.3f)) {
            g.DrawEllipse(pen, 3f, 3f, 10f, 10f);
            g.DrawEllipse(pen, 6.4f, 3f, 3.2f, 10f);
            g.DrawLine(pen, 3f, 8f, 13f, 8f);
        }
        return b;
    }

    // A thermometer - the thresholds.
    public static Bitmap Thermometer() {
        Bitmap b = Canvas();
        using (Graphics g = Draw(b))
        using (Pen pen = Stroke(Ink, 1.4f)) {
            g.DrawLine(pen, 8f, 3.5f, 8f, 10f);
            g.DrawEllipse(pen, 5.4f, 9.4f, 5.2f, 5.2f);
        }
        return b;
    }

    // A clock - the time until the warning.
    public static Bitmap Clock() {
        Bitmap b = Canvas();
        using (Graphics g = Draw(b))
        using (Pen pen = Stroke(Ink, 1.4f)) {
            g.DrawEllipse(pen, 3f, 3f, 10f, 10f);
            g.DrawLine(pen, 8f, 8f, 8f, 4.8f);
            g.DrawLine(pen, 8f, 8f, 10.6f, 9.4f);
        }
        return b;
    }

    // A sheet of paper - the instructions.
    public static Bitmap Document() {
        Bitmap b = Canvas();
        using (Graphics g = Draw(b))
        using (Pen pen = Stroke(Ink, 1.3f)) {
            using (GraphicsPath p = FluentMenuRenderer.RoundedPathF(new RectangleF(4f, 2.6f, 8f, 10.8f), 1.4f)) {
                g.DrawPath(pen, p);
            }
            g.DrawLine(pen, 6f, 6f, 10f, 6f);
            g.DrawLine(pen, 6f, 8.6f, 10f, 8.6f);
        }
        return b;
    }

    // A circle with a dot in the middle - the info about the program.
    public static Bitmap Info() {
        Bitmap b = Canvas();
        using (Graphics g = Draw(b))
        using (Pen pen = Stroke(Ink, 1.3f))
        using (SolidBrush dot = new SolidBrush(Ink)) {
            g.DrawEllipse(pen, 3f, 3f, 10f, 10f);
            g.DrawLine(pen, 8f, 7.2f, 8f, 10.8f);
            g.FillEllipse(dot, 7.3f, 4.6f, 1.4f, 1.4f);
        }
        return b;
    }

    // A circular arrow - the autostart.
    public static Bitmap Autostart() {
        Bitmap b = Canvas();
        using (Graphics g = Draw(b))
        using (Pen pen = Stroke(Ink, 1.4f)) {
            // an open circle with an arrow at the end
            g.DrawArc(pen, 3.2f, 3.2f, 9.6f, 9.6f, 40f, 285f);
            g.DrawLines(pen, new PointF[] {
                new PointF(9.4f, 2.9f), new PointF(11.9f, 5.4f), new PointF(8.5f, 6.1f) });
        }
        return b;
    }

    // An arrow out of the frame - the exit.
    public static Bitmap Exit() {
        Bitmap b = Canvas();
        using (Graphics g = Draw(b))
        using (Pen pen = Stroke(Ink, 1.4f)) {
            g.DrawLine(pen, 3.5f, 8f, 11f, 8f);
            g.DrawLines(pen, new PointF[] {
                new PointF(8f, 5f), new PointF(11f, 8f), new PointF(8f, 11f) });
        }
        return b;
    }
}

// The rounded corners of a window.
//
// The region of Windows Forms is a hard mask of one bit per pixel: the
// rounded corner becomes a staircase of big blocks. Windows 11 draws such
// a window itself and smooths the edge, so the corner is given to the
// Desktop Window Manager instead of the region.
//
// The attribute DWMWCP_ROUND (33) is new in Windows 11. On older systems
// the call fails and nothing is changed - the menu then keeps its square
// corners, which is what Windows 10 does anyway.
public static class FluentCorners
{
    // the value of the attribute DWMWCP_ROUND
    private const int DwmWindowCornerPreference = 33;
    // the value that means "a big round corner"
    private const int DwmWindowCornerRound = 2;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    // The corners of the window are rounded by Windows itself.
    // $true - Windows 11 has rounded the corners.
    public static bool Round(IntPtr hwnd) {
        if (hwnd == IntPtr.Zero) { return false; }
        try {
            int pref = DwmWindowCornerRound;
            int hr = DwmSetWindowAttribute(hwnd, DwmWindowCornerPreference, ref pref, sizeof(int));
            return (hr == 0);
        } catch {
            return false;
        }
    }
}

// Puts the Fluent look on a menu and keeps its rounded corners.
public static class FluentMenu
{
    // The window of every menu that has already been rounded, with the
    // handle it was rounded for. The window of a menu is created when the
    // menu is opened the first time, and it can be created again later.
    private static readonly Dictionary<ToolStrip, IntPtr> Rounded = new Dictionary<ToolStrip, IntPtr>();

    public static void Apply(ToolStrip strip) {
        if (strip == null) return;
        // Setting the renderer is enough: Windows Forms switches the mode to
        // "Custom" on its own. Setting the mode by hand is refused while the
        // menu still has the renderer of the system.
        strip.Renderer = new FluentMenuRenderer();
        strip.BackColor = FluentMenuRenderer.Surface;
        strip.ForeColor = FluentMenuRenderer.Text;
        strip.Font = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
        // The size of the pictures in the menu follows the scaling of the
        // display: 16 pixels at 100 %, 20 at 125 %, 24 at 150 %.
        //
        // The pictures are drawn in exactly this size (see FluentIcons), so
        // Windows Forms does not have to enlarge them - that is what makes
        // them blurry. The width also holds the empty column on the left,
        // in which the mark of a chosen item is drawn.
        int icon = Dpi.Px(16);
        int gap = Dpi.Px(4);
        strip.ImageScalingSize = new Size(gap + icon, icon);
        strip.Padding = new Padding(1, Dpi.Px(4), 1, Dpi.Px(4));
        strip.LayoutCompleted += OnLayoutCompleted;
        ToolStripDropDown dd = strip as ToolStripDropDown;
        if (dd != null) { dd.Opening += OnOpening; }
    }

    // The same look for every submenu.
    public static void ApplyAll(ToolStrip strip) {
        if (strip == null) return;
        Apply(strip);
        foreach (ToolStripItem item in strip.Items) {
            ToolStripDropDownItem ddi = item as ToolStripDropDownItem;
            if (ddi != null && ddi.HasDropDownItems) {
                ApplyAll(ddi.DropDown);
            }
        }
        PadItems(strip);
    }

    // The outer air of the list: the first item gets a margin above itself
    // and the last one below itself. Together with the small padding of the
    // list the space from the border to the content is the same above,
    // below and on the sides.
    private static void PadItems(ToolStrip strip) {
        if (strip == null || strip.Items.Count == 0) return;
        int gap = Dpi.Px(3);
        ToolStripItem first = strip.Items[0];
        ToolStripItem last = strip.Items[strip.Items.Count - 1];
        first.Margin = new Padding(first.Margin.Left, gap, first.Margin.Right, first.Margin.Bottom);
        last.Margin = new Padding(last.Margin.Left, last.Margin.Top, last.Margin.Right, gap);
    }

    // The small picture in front of a menu item.
    //
    // The picture is drawn in the size of the display (see FluentIcons) and
    // is used as it is: "None" means that Windows Forms does not touch it.
    // Any other mode would enlarge or shrink the picture and make it soft.
    public static void SetItemImage(ToolStripItem item, Image img) {
        if (item == null || img == null) return;
        item.Image = img;
        item.ImageScaling = ToolStripItemImageScaling.None;
    }

    // The picture of an item with a column of its own on the left. The empty
    // column holds the check mark: in Windows Forms the mark and the picture
    // would share the same place and cover each other.
    //
    // The picture is kept in its own size ("None"): the usual scaling would
    // shrink it to 16 x 16 and the empty column would be gone.
    public static Image WithCheckColumn(Image img) {
        if (img == null) return null;
        int gap = FluentMenuRenderer.CheckGap;
        int w = img.Width + gap;
        int h = img.Height;
        Bitmap b = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(b)) {
            g.Clear(Color.Transparent);
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            // The picture is copied as it is: it is already in the size in
            // which it is shown and must not be made soft by a scaling.
            g.DrawImageUnscaled(img, gap, 0);
        }
        return b;
    }

    // The same, but the picture is scaled to the size of the menu.
    public static void SetItemImageWithColumn(ToolStripItem item, Image img) {
        if (item == null || img == null) return;
        item.Image = WithCheckColumn(img);
        item.ImageScaling = ToolStripItemImageScaling.None;
    }

    private static void OnLayoutCompleted(object sender, EventArgs e) {
        UpdateCorners(sender as ToolStrip);
    }

    private static void OnOpening(object sender, System.ComponentModel.CancelEventArgs e) {
        UpdateCorners(sender as ToolStrip);
    }

    // The rounded corners of the menu.
    //
    // The region of Windows Forms is a hard mask of one bit per pixel, so a
    // rounded corner drawn with it becomes a staircase of big blocks. That
    // looks rough, and the menu of Windows 11 has smooth corners.
    //
    // The Desktop Window Manager can round the window itself and smooths the
    // edge while doing it. The region is therefore not used any more: it
    // would cut the smooth corner away again.
    //
    // The window of the menu is created when the menu is opened the first
    // time, and it can be created again later. The rounding is therefore
    // done again for every new window of the menu.
    public static void UpdateCorners(ToolStrip strip) {
        if (strip == null) return;
        try {
            // The old region has to go, otherwise the hard mask stays.
            if (strip.Region != null) {
                strip.Region = null;
            }
            // The window of the menu is a drop-down, so the handle is the one
            // of the drop-down itself.
            IntPtr hwnd = strip.Handle;
            if (hwnd == IntPtr.Zero) { return; }
            IntPtr last;
            if (Rounded.TryGetValue(strip, out last) && last == hwnd) { return; }
            Rounded[strip] = hwnd;
            FluentCorners.Round(hwnd);
        } catch { }
    }
}

// The window "About": a light surface, rounded corners, a quiet blue button.
public sealed class FluentAbout : Form
{
    private readonly RichTextBox info;
    private readonly Label signatureLabel;
    private readonly FluentButton close;
    private readonly FluentButton checkUpdates;
    private readonly Font regular;
    private readonly Font bold;

    // Raised when the user clicks "Check for updates" in the About window.
    public event EventHandler UpdateCheckRequested;

    // The empty space around the whole content of the window: the same on
    // every side - above, below, on the left and on the right.
    private const int Pad = 24;

    public FluentAbout() {
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterScreen;
        ShowInTaskbar = false;
        MaximizeBox = false;
        MinimizeBox = false;
        // The title of the window itself: it is used by the tools that look
        // for the windows of the program and it is shown in the list of the
        // windows of the task manager.
        Text = "About";
        // The size of the window follows the scaling of the display: the
        // letters are bigger at 125 % and 150 %, so the window has to grow
        // with them, otherwise the text does not fit into it.
        ClientSize = new Size(Dpi.Px(460), Dpi.Px(410));
        BackColor = FluentMenuRenderer.Surface;
        Font = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
        regular = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
        bold = new Font("Segoe UI", 9F, FontStyle.Bold, GraphicsUnit.Point);

        Label title = new Label();
        title.Text = "About";
        title.Font = new Font("Segoe UI", 12F, FontStyle.Regular, GraphicsUnit.Point);
        title.ForeColor = FluentMenuRenderer.TextStrong;
        title.AutoSize = true;
        title.Location = new Point(Dpi.Px(68), Dpi.Px(Pad + 6));
        Controls.Add(title);

        // The mark of the program in the corner of the window.
        PictureBox logo = new PictureBox();
        logo.Location = new Point(Dpi.Px(Pad), Dpi.Px(Pad));
        logo.Size = new Size(Dpi.Px(32), Dpi.Px(32));
        logo.SizeMode = PictureBoxSizeMode.Zoom;
        try { logo.Image = TempIcon.BuildAppBitmap(Dpi.Px(32)); }
        catch { }
        Controls.Add(logo);

        info = new RichTextBox();
        info.BorderStyle = BorderStyle.None;
        info.ReadOnly = true;
        info.DetectUrls = false;
        info.WordWrap = true;
        info.BackColor = FluentMenuRenderer.Surface;
        info.ForeColor = FluentMenuRenderer.Text;
        info.Font = regular;
        info.Location = new Point(Dpi.Px(Pad), Dpi.Px(Pad + 32 + 8));
        info.Size = new Size(Dpi.Px(412), Dpi.Px(286));
        info.TabStop = false;
        Controls.Add(info);

        // The author's signature is a separate Label rather than a part of
        // the RichTextBox: RichEdit does not have the emoji/flag fallback
        // glyphs and shows empty boxes for them. A Label is painted through
        // TextRenderer (GDI), which finds the symbols in Segoe UI Emoji and
        // keeps the whole line in the bold face.
        signatureLabel = new Label();
        signatureLabel.AutoSize = false;
        signatureLabel.UseMnemonic = false;
        signatureLabel.BackColor = FluentMenuRenderer.Surface;
        signatureLabel.ForeColor = FluentMenuRenderer.TextStrong;
        signatureLabel.Font = bold;
        signatureLabel.TextAlign = ContentAlignment.MiddleLeft;
        signatureLabel.Location = new Point(Dpi.Px(Pad), Dpi.Px(360));
        signatureLabel.Size = new Size(Dpi.Px(412), Dpi.Px(20));
        signatureLabel.TabStop = false;
        signatureLabel.Visible = false;
        Controls.Add(signatureLabel);

        close = new FluentButton();
        close.Text = "Close";
        close.DialogResult = DialogResult.OK;
        close.CornerRadius = Dpi.Px(4);
        close.ForeColor = Color.White;
        close.BackColor = FluentMenuRenderer.Accent;
        close.Font = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
        close.Size = new Size(Dpi.Px(104), Dpi.Px(32));
        close.Location = new Point(Dpi.Px(332), Dpi.Px(356));
        close.Cursor = Cursors.Hand;
        close.MouseEnter += OnCloseEnter;
        close.MouseLeave += OnCloseLeave;
        Controls.Add(close);

        checkUpdates = new FluentButton();
        checkUpdates.Text = "Check for updates";
        checkUpdates.CornerRadius = Dpi.Px(4);
        checkUpdates.ForeColor = FluentMenuRenderer.Text;
        checkUpdates.BackColor = FluentMenuRenderer.Surface;
        checkUpdates.LineColor = FluentMenuRenderer.Border;
        checkUpdates.Font = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
        checkUpdates.Size = new Size(Dpi.Px(160), Dpi.Px(32));
        checkUpdates.Location = new Point(Dpi.Px(156), Dpi.Px(356));
        checkUpdates.Cursor = Cursors.Hand;
        checkUpdates.Click += delegate
        {
            EventHandler handler = UpdateCheckRequested;
            if (handler != null) { handler(this, EventArgs.Empty); }
        };
        Controls.Add(checkUpdates);

        AcceptButton = close;
        CancelButton = close;
    }

    // The button gets a little darker under the cursor.
    private void OnCloseEnter(object sender, EventArgs e) {
        close.BackColor = Color.FromArgb(0, 78, 152);
    }

    private void OnCloseLeave(object sender, EventArgs e) {
        close.BackColor = FluentMenuRenderer.Accent;
    }

    // The text of the window: the headings of the sections are bold, the
    // values under them are plain. A heading is a line without a leading
    // space that ends with a colon. The optional signature (the author's
    // line) is shown below the text, after an empty line, in bold.
    public void SetInfo(string text) {
        SetInfo(text, null);
    }

    public void SetInfo(string text, string signature) {
        info.Clear();
        string[] lines = (text ?? "").Split(new string[] { "\r\n", "\n" }, StringSplitOptions.None);
        // The first line is the title of the window's content ("Version 1.1"):
        // it is bold as the headings of the sections are.
        bool first = true;
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i];
            bool heading = line.Length > 0 && !char.IsWhiteSpace(line[0]) &&
                (line.TrimEnd().EndsWith(":", StringComparison.Ordinal) || first);
            if (line.Length > 0) { first = false; }
            int start = info.TextLength;
            info.AppendText(line);
            // The font of every line is set explicitly: a selected text keeps
            // its font, and the following lines would inherit the bold one.
            info.Select(start, line.Length);
            info.SelectionFont = heading ? bold : regular;
            info.SelectionColor = heading ? FluentMenuRenderer.TextStrong : FluentMenuRenderer.Text;
            if (i < lines.Length - 1) { info.AppendText("\n"); }
        }
        info.Select(info.TextLength, 0);
        info.SelectionFont = regular;
        info.SelectionColor = FluentMenuRenderer.Text;

        // The window grows with the text: the lines about the autostart and
        // the thresholds must not be cut off at the bottom. The height is
        // measured, so that the long paths are counted with the second line
        // as well.
        int textTop = Dpi.Px(Pad + 32 + 8);
        int gap = Dpi.Px(16);
        int buttonHeight = Dpi.Px(32);
        int bottom = Dpi.Px(Pad);
        int textWidth = info.Size.Width;

        int textHeight = Dpi.Px(286);
        try
        {
            Size measured = TextRenderer.MeasureText(text ?? "", regular,
                new Size(textWidth, int.MaxValue),
                TextFormatFlags.WordBreak | TextFormatFlags.NoPadding);
            if (measured.Height > 0) { textHeight = measured.Height + Dpi.Px(8); }
        }
        catch { }

        // The signature sits under the information block, in bold. Its
        // height is measured with the bold face, because the emoji and the
        // longer English/Russian lines are wider than the regular text.
        int signatureGap = Dpi.Px(14);
        int signatureHeight = 0;
        bool hasSignature = !string.IsNullOrEmpty(signature);
        signatureLabel.Visible = hasSignature;
        if (hasSignature)
        {
            signatureLabel.Text = signature;
            // Chinese characters need a CJK bold face. Segoe UI Bold has no
            // such glyphs, and the synthetic fallback breaks their shapes.
            if (HasCjk(signature))
            {
                try { signatureLabel.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold, GraphicsUnit.Point); }
                catch { signatureLabel.Font = bold; }
            }
            else
            {
                signatureLabel.Font = bold;
            }
            try
            {
                Size measuredSignature = TextRenderer.MeasureText(signature, signatureLabel.Font,
                    new Size(textWidth, int.MaxValue),
                    TextFormatFlags.WordBreak | TextFormatFlags.NoPadding);
                signatureHeight = Math.Max(Dpi.Px(18), measuredSignature.Height);
            }
            catch { signatureHeight = Dpi.Px(20); }
        }
        else
        {
            signatureLabel.Text = "";
        }
        int signatureBlock = hasSignature ? signatureGap + signatureHeight : 0;

        int wanted = textTop + textHeight + signatureBlock + gap + buttonHeight + bottom;

        // The window must not become taller than the screen: when the text
        // is too long, the box with the text gets scroll bars, so that
        // everything can still be read.
        int maxHeight = Screen.PrimaryScreen.WorkingArea.Height - Dpi.Px(40);
        if (wanted > maxHeight)
        {
            wanted = maxHeight;
            textHeight = wanted - textTop - signatureBlock - gap - buttonHeight - bottom;
            info.ScrollBars = RichTextBoxScrollBars.Vertical;
        }

        // The height of the window is exactly the content and the same
        // margin above, below, on the left and on the right.
        ClientSize = new Size(ClientSize.Width, wanted);
        info.Size = new Size(info.Size.Width, textHeight);
        signatureLabel.Location = new Point(Dpi.Px(Pad), textTop + textHeight + signatureGap);
        signatureLabel.Size = new Size(textWidth, signatureHeight);
        close.Location = new Point(close.Location.X, textTop + textHeight + signatureBlock + gap);
        checkUpdates.Location = new Point(checkUpdates.Location.X, close.Location.Y);
    }

    private static bool HasCjk(string text)
    {
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if ((c >= 0x3400 && c <= 0x9FFF) || (c >= 0xF900 && c <= 0xFAFF)) { return true; }
        }
        return false;
    }

    public void SetTitle(string text) {
        Text = text;
        foreach (Control c in Controls) {
            Label l = c as Label;
            if (l != null && l.Font.Size == 12F) { l.Text = text; }
        }
    }

    public void SetCloseText(string text) {
        close.Text = text;
    }

    public void SetUpdateText(string text) {
        checkUpdates.Text = text;
    }

    protected override void OnPaint(PaintEventArgs e) {
        base.OnPaint(e);
        // The corners of the window are cut off, so it gets rounded corners.
        using (GraphicsPath p = FluentMenuRenderer.RoundedPath(
                   new Rectangle(0, 0, Width - 1, Height - 1), Dpi.Px(8)))
        using (Pen pen = new Pen(FluentMenuRenderer.Border, 1f)) {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.DrawPath(pen, p);
        }
    }

    protected override void OnShown(EventArgs e) {
        base.OnShown(e);
        // The window can be closed with the escape key.
        BeginInvoke(new Action(delegate { close.Focus(); }));
    }

    protected override void SetVisibleCore(bool value) {
        base.SetVisibleCore(value);
        if (value) {
            // The corners are rounded by Windows itself (a smooth edge),
            // not by a region of Windows Forms (a staircase of blocks).
            FluentCorners.Round(Handle);
        }
    }
}

// The window "Help": a short guide inside the program.
//
// The look is the same as the other windows: a light surface, rounded
// corners, a quiet blue button and thin lines. The guide is short - the
// full text of the instructions is in the file of the program, and the
// button below opens it.
public sealed class FluentHelp : Form
{
    private readonly RichTextBox body;
    private readonly FluentButton close;
    private readonly FluentButton more;
    private readonly Font regular;
    private readonly Font strong;

    // The line over the buttons: it follows the height of the text.
    private int lineY = 370;

    // The program asks for the full text of the instructions.
    public event EventHandler OpenFullText;

    public FluentHelp() {
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterScreen;
        ShowInTaskbar = false;
        MaximizeBox = false;
        MinimizeBox = false;
        // The title of the window itself: it is used by the tools that look
        // for the windows of the program.
        Text = "Help";
        ClientSize = new Size(Dpi.Px(520), Dpi.Px(440));
        BackColor = FluentMenuRenderer.Surface;
        Font = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point);

        regular = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
        strong = new Font("Segoe UI", 9F, FontStyle.Bold, GraphicsUnit.Point);

        Label title = new Label();
        title.Text = "Help";
        title.Font = new Font("Segoe UI", 12F, FontStyle.Regular, GraphicsUnit.Point);
        title.ForeColor = FluentMenuRenderer.TextStrong;
        title.AutoSize = true;
        title.Location = new Point(Dpi.Px(24), Dpi.Px(18));
        Controls.Add(title);

        body = new RichTextBox();
        body.BorderStyle = BorderStyle.None;
        body.BackColor = FluentMenuRenderer.Surface;
        body.ForeColor = FluentMenuRenderer.Text;
        body.Font = regular;
        body.Location = new Point(Dpi.Px(24), Dpi.Px(64));
        body.Size = new Size(Dpi.Px(472), Dpi.Px(292));
        body.ScrollBars = RichTextBoxScrollBars.Vertical;
        body.WordWrap = true;
        body.DetectUrls = false;
        body.ReadOnly = true;
        body.TabStop = false;
        Controls.Add(body);

        more = new FluentButton();
        more.Text = "";
        more.LineColor = FluentMenuRenderer.Border;
        more.CornerRadius = Dpi.Px(4);
        more.BackColor = FluentMenuRenderer.Surface;
        more.ForeColor = FluentMenuRenderer.Accent;
        more.Font = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
        more.Size = new Size(Dpi.Px(224), Dpi.Px(32));
        more.Location = new Point(Dpi.Px(24), Dpi.Px(384));
        more.Cursor = Cursors.Hand;
        more.MouseEnter += delegate { more.BackColor = FluentMenuRenderer.AccentSoft; };
        more.MouseLeave += delegate { more.BackColor = FluentMenuRenderer.Surface; };
        more.Click += OnMore;
        Controls.Add(more);

        close = new FluentButton();
        close.Text = "Close";
        close.DialogResult = DialogResult.OK;
        close.CornerRadius = Dpi.Px(4);
        close.ForeColor = Color.White;
        close.BackColor = FluentMenuRenderer.Accent;
        close.Font = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
        close.Size = new Size(Dpi.Px(104), Dpi.Px(32));
        close.Location = new Point(Dpi.Px(392), Dpi.Px(384));
        close.Cursor = Cursors.Hand;
        close.MouseEnter += delegate { close.BackColor = Color.FromArgb(0, 78, 152); };
        close.MouseLeave += delegate { close.BackColor = FluentMenuRenderer.Accent; };
        Controls.Add(close);

        AcceptButton = close;
        CancelButton = close;
    }

    public void SetTitle(string text) {
        Text = text;
        foreach (Control c in Controls)
        {
            Label l = c as Label;
            if (l != null && l.Font.Size == 12F) { l.Text = text; }
        }
    }

    public void SetCloseText(string text) {
        close.Text = text;
    }

    public void SetMoreText(string text) {
        more.Text = text;
    }

    // The first line of the guide: it is written in a quiet colour, so that
    // the text of the points stands out.
    public void SetIntro(string text) {
        if (string.IsNullOrEmpty(text)) { return; }
        int start = body.TextLength;
        body.AppendText(text + "\r\n\r\n");
        body.Select(start, text.Length);
        body.SelectionFont = regular;
        body.SelectionColor = FluentMenuRenderer.TextMuted;
        body.Select(body.TextLength, 0);
        Fit();
    }

    // A point of the guide: the name of it is written in bold, the text
    // under it is plain.
    public void AddTopic(string heading, string text) {
        if (string.IsNullOrEmpty(heading)) { return; }
        int headStart = body.TextLength;
        body.AppendText(heading + "\r\n");
        body.Select(headStart, heading.Length);
        body.SelectionFont = strong;
        body.SelectionColor = FluentMenuRenderer.TextStrong;

        if (!string.IsNullOrEmpty(text))
        {
            int textStart = body.TextLength;
            body.AppendText(text + "\r\n\r\n");
            body.Select(textStart, text.Length);
            body.SelectionFont = regular;
            body.SelectionColor = FluentMenuRenderer.Text;
        }
        body.Select(body.TextLength, 0);
        Fit();
    }

    // The window grows with the text, so that every point of the guide is
    // seen without scrolling. When the text is too long for the screen, the
    // box with the text gets a scroll bar instead.
    private void Fit() {
        try
        {
            int wanted = body.GetPreferredSize(new Size(body.Width, 0)).Height + Dpi.Px(4);

            int textTop = Dpi.Px(64);
            int buttonHeight = Dpi.Px(32);
            int bottom = Dpi.Px(24);
            int row = buttonHeight + bottom + Dpi.Px(14);   // the row of the buttons

            int client = textTop + wanted + row;
            int maxHeight = Screen.PrimaryScreen.WorkingArea.Height - Dpi.Px(40);

            if (client > maxHeight)
            {
                client = maxHeight;
                wanted = client - textTop - row;
            }
            if (client > ClientSize.Height)
            {
                ClientSize = new Size(ClientSize.Width, client);
            }
            body.Size = new Size(body.Width, wanted);

            // the buttons and the line over them follow the text
            int buttonsTop = ClientSize.Height - row;
            lineY = buttonsTop - Dpi.Px(12);
            more.Location = new Point(Dpi.Px(24), buttonsTop);
            close.Location = new Point(ClientSize.Width - Dpi.Px(24) - Dpi.Px(104), buttonsTop);
        }
        catch { }
    }

    private void OnMore(object sender, EventArgs e) {
        EventHandler handler = OpenFullText;
        if (handler != null) { handler(this, EventArgs.Empty); }
    }

    protected override void OnPaint(PaintEventArgs e) {
        base.OnPaint(e);
        // The corners of the window are cut off, so it gets rounded corners.
        using (GraphicsPath p = FluentMenuRenderer.RoundedPath(
                   new Rectangle(0, 0, Width - 1, Height - 1), Dpi.Px(8)))
        using (Pen pen = new Pen(FluentMenuRenderer.Border, 1f)) {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.DrawPath(pen, p);
        }
        // Thin lines: one under the title, one over the buttons. They
        // separate the parts of the window without shouting.
        using (Pen pen = new Pen(FluentMenuRenderer.Line, 1f)) {
            e.Graphics.DrawLine(pen, Dpi.Px(24), Dpi.Px(52), Width - Dpi.Px(24), Dpi.Px(52));
            e.Graphics.DrawLine(pen, Dpi.Px(24), lineY, Width - Dpi.Px(24), lineY);
        }
    }

    protected override void OnShown(EventArgs e) {
        base.OnShown(e);
        BeginInvoke(new Action(delegate { close.Focus(); }));
    }

    protected override void SetVisibleCore(bool value) {
        base.SetVisibleCore(value);
        if (value) {
            // The corners are rounded by Windows itself (a smooth edge),
            // not by a region of Windows Forms (a staircase of blocks).
            FluentCorners.Round(Handle);
        }
    }
}

}
