namespace TemperatureTray
{
    using System;
    using System.Drawing;
    using System.Drawing.Drawing2D;
    using System.Windows.Forms;

    // A small window that asks for a number. The look is the same as the
    // menu: a light surface, rounded corners and a quiet blue button.
    public sealed class FluentPrompt : Form
    {
        private readonly TextBox input;
        private readonly FluentButton ok;
        private readonly Label title;
        private readonly Label error;

        // The check of the entered text: it returns the text of the error or
        // an empty line when the value is good. If it is not set, the window
        // accepts anything.
        public Func<string, string> Verify;

        public FluentPrompt()
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;
            ShowInTaskbar = false;
            MaximizeBox = false;
            MinimizeBox = false;
            // The window grows with the scaling of the display, so that the
            // bigger letters still fit into it.
            ClientSize = new Size(Dpi.Px(360), Dpi.Px(180));
            BackColor = FluentMenuRenderer.Surface;
            Font = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point);

            title = new Label();
            title.Text = "";
            title.Font = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
            title.ForeColor = FluentMenuRenderer.TextStrong;
            title.AutoSize = false;
            title.Location = new Point(Dpi.Px(22), Dpi.Px(20));
            title.Size = new Size(Dpi.Px(316), Dpi.Px(40));
            Controls.Add(title);

            input = new TextBox();
            input.Location = new Point(Dpi.Px(22), Dpi.Px(68));
            input.Size = new Size(Dpi.Px(316), Dpi.Px(24));
            input.Font = new Font("Segoe UI", 10F, FontStyle.Regular, GraphicsUnit.Point);
            input.BorderStyle = BorderStyle.FixedSingle;
            input.TextChanged += delegate { error.Visible = false; };
            Controls.Add(input);

            // The red line under the box: the reason why the value was not
            // taken. It is empty and hidden until the check says no.
            error = new Label();
            error.Text = "";
            error.ForeColor = Color.FromArgb(190, 50, 50);
            error.BackColor = Color.Transparent;
            error.AutoSize = false;
            error.Visible = false;
            error.Location = new Point(Dpi.Px(22), Dpi.Px(98));
            error.Size = new Size(Dpi.Px(316), Dpi.Px(18));
            Controls.Add(error);

            ok = new FluentButton();
            ok.Text = "";
            ok.Location = new Point(Dpi.Px(170), Dpi.Px(126));
            ok.Size = new Size(Dpi.Px(80), Dpi.Px(30));
            ok.CornerRadius = Dpi.Px(4);
            ok.BackColor = FluentMenuRenderer.Accent;
            ok.ForeColor = Color.White;
            ok.Cursor = Cursors.Hand;
            ok.Click += OnOk;
            Controls.Add(ok);

            FluentButton cancel = new FluentButton();
            cancel.Text = "";
            cancel.Location = new Point(Dpi.Px(258), Dpi.Px(126));
            cancel.Size = new Size(Dpi.Px(80), Dpi.Px(30));
            cancel.CornerRadius = Dpi.Px(4);
            cancel.BackColor = FluentMenuRenderer.Surface;
            cancel.ForeColor = FluentMenuRenderer.Text;
            cancel.Cursor = Cursors.Hand;
            cancel.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };
            Controls.Add(cancel);

            AcceptButton = ok;
            CancelButton = cancel;
        }

        public void SetTitle(string text)
        {
            title.Text = text;
        }

        public void SetButtons(string okText, string cancelText)
        {
            ok.Text = okText;
            foreach (Control c in Controls)
            {
                Button b = c as Button;
                if (b != null && b != ok) { b.Text = cancelText; }
            }
        }

        public void SetValue(string value)
        {
            input.Text = value;
            input.SelectAll();
        }

        // The text that was entered.
        public string InputText
        {
            get { return input.Text; }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (GraphicsPath p = FluentMenuRenderer.RoundedPath(
                       new Rectangle(0, 0, Width - 1, Height - 1), Dpi.Px(8)))
            using (Pen pen = new Pen(FluentMenuRenderer.Border, 1f))
            {
                e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                e.Graphics.DrawPath(pen, p);
            }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            BeginInvoke(new Action(delegate { input.Focus(); }));
        }

        protected override void SetVisibleCore(bool value)
        {
            base.SetVisibleCore(value);
            if (value)
            {
                FluentCorners.Round(Handle);
            }
        }

        private void OnOk(object sender, EventArgs e)
        {
            if (Verify != null)
            {
                string message = Verify(input.Text);
                if (!string.IsNullOrEmpty(message))
                {
                    error.Text = message;
                    error.Visible = true;
                    input.Focus();
                    return;
                }
            }
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
