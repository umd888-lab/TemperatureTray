namespace TemperatureTray
{
    using System;
    using System.Drawing;
    using System.Drawing.Drawing2D;
    using System.Windows.Forms;
    using System.Threading;

    // A small message/confirmation window in the same style as the other
    // windows. The primary button returns DialogResult.OK; the optional
    // secondary button returns DialogResult.Cancel.
    public sealed class FluentUpdatePrompt : Form
    {
        private readonly Label titleLabel;
        private readonly Label messageLabel;
        private readonly FluentButton primary;
        private readonly FluentButton secondary;
        private readonly Font titleFont;
        private readonly Font messageFont;

        public FluentUpdatePrompt()
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;
            ShowInTaskbar = false;
            TopMost = true;
            BackColor = FluentMenuRenderer.Surface;
            Font = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
            titleFont = new Font("Segoe UI", 12F, FontStyle.Regular, GraphicsUnit.Point);
            messageFont = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point);

            titleLabel = new Label();
            titleLabel.AutoSize = true;
            titleLabel.UseMnemonic = false;
            titleLabel.ForeColor = FluentMenuRenderer.TextStrong;
            titleLabel.Font = titleFont;
            Controls.Add(titleLabel);

            messageLabel = new Label();
            messageLabel.AutoSize = false;
            messageLabel.UseMnemonic = false;
            messageLabel.ForeColor = FluentMenuRenderer.Text;
            messageLabel.Font = messageFont;
            Controls.Add(messageLabel);

            primary = new FluentButton();
            primary.CornerRadius = Dpi.Px(4);
            primary.ForeColor = Color.White;
            primary.BackColor = FluentMenuRenderer.Accent;
            primary.Font = messageFont;
            primary.Cursor = Cursors.Hand;
            primary.DialogResult = DialogResult.OK;
            primary.Click += delegate { Close(); };
            Controls.Add(primary);

            secondary = new FluentButton();
            secondary.CornerRadius = Dpi.Px(4);
            secondary.ForeColor = FluentMenuRenderer.Text;
            secondary.BackColor = FluentMenuRenderer.Surface;
            secondary.LineColor = FluentMenuRenderer.Border;
            secondary.Font = messageFont;
            secondary.Cursor = Cursors.Hand;
            secondary.DialogResult = DialogResult.Cancel;
            secondary.Click += delegate { Close(); };
            Controls.Add(secondary);

            AcceptButton = primary;
            CancelButton = secondary;
        }

        public void SetContent(string title, string message, string primaryText,
            string secondaryText)
        {
            Text = title ?? "";
            titleLabel.Text = title ?? "";
            messageLabel.Text = message ?? "";
            primary.Text = primaryText ?? "";
            secondary.Text = secondaryText ?? "";
            secondary.Visible = !string.IsNullOrEmpty(secondaryText);
            if (!secondary.Visible) { CancelButton = primary; }
            LayoutDialog();
        }

        private void LayoutDialog()
        {
            int pad = Dpi.Px(24);
            int width = Dpi.Px(460);
            int inner = width - pad * 2;
            int titleHeight = Math.Max(Dpi.Px(24),
                TextRenderer.MeasureText(titleLabel.Text ?? "", titleFont,
                    new Size(inner, int.MaxValue), TextFormatFlags.NoPadding).Height);
            int messageHeight = Math.Max(Dpi.Px(20),
                TextRenderer.MeasureText(messageLabel.Text ?? "", messageFont,
                    new Size(inner, int.MaxValue),
                    TextFormatFlags.WordBreak | TextFormatFlags.NoPadding).Height);

            titleLabel.Location = new Point(pad, pad);
            titleLabel.MaximumSize = new Size(inner, 0);
            messageLabel.Location = new Point(pad, pad + titleHeight + Dpi.Px(8));
            messageLabel.Size = new Size(inner, messageHeight + Dpi.Px(2));

            int buttonHeight = Dpi.Px(32);
            int primaryWidth = Dpi.Px(160);
            int secondaryWidth = Dpi.Px(100);
            int gap = Dpi.Px(12);
            int top = messageLabel.Bottom + Dpi.Px(18);
            int primaryX = width - pad - primaryWidth;
            primary.Location = new Point(primaryX, top);
            primary.Size = new Size(primaryWidth, buttonHeight);
            if (secondary.Visible)
            {
                secondary.Location = new Point(primaryX - gap - secondaryWidth, top);
                secondary.Size = new Size(secondaryWidth, buttonHeight);
            }
            ClientSize = new Size(width, top + buttonHeight + pad);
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
            Activate();
        }

        protected override void SetVisibleCore(bool value)
        {
            base.SetVisibleCore(value);
            if (value)
            {
                try { FluentCorners.Round(Handle); } catch { }
            }
        }
    }

    // Runs a short operation on a background thread behind a small window
    // with a marquee progress bar. The user cannot close the window while the
    // operation is running; the operation has its own network timeouts.
    public sealed class FluentProgress : Form
    {
        private readonly Label titleLabel;
        private readonly Label messageLabel;
        private readonly ProgressBar bar;
        private readonly Font titleFont;
        private readonly Font messageFont;
        private readonly Func<object> work;
        private bool closingAllowed;

        public object Result;
        public Exception Error;

        public FluentProgress(string title, string message, Func<object> work)
        {
            this.work = work;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;
            ShowInTaskbar = false;
            TopMost = true;
            BackColor = FluentMenuRenderer.Surface;
            Font = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
            titleFont = new Font("Segoe UI", 12F, FontStyle.Regular, GraphicsUnit.Point);
            messageFont = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point);

            titleLabel = new Label();
            titleLabel.AutoSize = true;
            titleLabel.UseMnemonic = false;
            titleLabel.ForeColor = FluentMenuRenderer.TextStrong;
            titleLabel.Font = titleFont;
            titleLabel.Text = title ?? "";
            Controls.Add(titleLabel);

            messageLabel = new Label();
            messageLabel.AutoSize = false;
            messageLabel.UseMnemonic = false;
            messageLabel.ForeColor = FluentMenuRenderer.Text;
            messageLabel.Font = messageFont;
            messageLabel.Text = message ?? "";
            Controls.Add(messageLabel);

            bar = new ProgressBar();
            bar.Style = ProgressBarStyle.Marquee;
            bar.MarqueeAnimationSpeed = 30;
            Controls.Add(bar);

            LayoutDialog();
        }

        public object Run()
        {
            ShowDialog();
            return Result;
        }

        private void LayoutDialog()
        {
            int pad = Dpi.Px(24);
            int width = Dpi.Px(460);
            int inner = width - pad * 2;
            int titleHeight = Math.Max(Dpi.Px(24),
                TextRenderer.MeasureText(titleLabel.Text ?? "", titleFont,
                    new Size(inner, int.MaxValue), TextFormatFlags.NoPadding).Height);
            int messageHeight = Math.Max(Dpi.Px(20),
                TextRenderer.MeasureText(messageLabel.Text ?? "", messageFont,
                    new Size(inner, int.MaxValue),
                    TextFormatFlags.WordBreak | TextFormatFlags.NoPadding).Height);

            titleLabel.Location = new Point(pad, pad);
            titleLabel.MaximumSize = new Size(inner, 0);
            messageLabel.Location = new Point(pad, pad + titleHeight + Dpi.Px(8));
            messageLabel.Size = new Size(inner, messageHeight + Dpi.Px(2));
            int barTop = messageLabel.Bottom + Dpi.Px(18);
            // The progress bar has a fixed height on Windows; the width is
            // what is set here.
            bar.Location = new Point(pad, barTop);
            bar.Size = new Size(inner, Dpi.Px(18));
            ClientSize = new Size(width, barTop + Dpi.Px(18) + pad);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Thread thread = new Thread(RunWork);
            thread.IsBackground = true;
            thread.Start();
        }

        private void RunWork()
        {
            try
            {
                Result = work != null ? work() : null;
            }
            catch (Exception ex)
            {
                Error = ex;
            }
            try
            {
                BeginInvoke(new Action(delegate
                {
                    closingAllowed = true;
                    Close();
                }));
            }
            catch { }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!closingAllowed) { e.Cancel = true; }
            base.OnFormClosing(e);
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

        protected override void SetVisibleCore(bool value)
        {
            base.SetVisibleCore(value);
            if (value)
            {
                try { FluentCorners.Round(Handle); } catch { }
            }
        }
    }
}
