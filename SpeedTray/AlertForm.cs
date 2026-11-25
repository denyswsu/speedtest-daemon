namespace SpeedTray;

/// <summary>
/// Self-drawn always-on-top popup in the bottom-right corner. Independent of Windows
/// notification settings / Do Not Disturb, and does not steal keyboard focus.
/// </summary>
public sealed class AlertForm : Form
{
    public enum Kind { Warning, Error, Info }

    private static AlertForm? _current;
    private readonly System.Windows.Forms.Timer _closeTimer = new();

    public event EventHandler? RunAgainClicked;

    private AlertForm(string title, string message, Kind kind, int autoCloseSeconds)
    {
        var accent = kind switch
        {
            Kind.Warning => Color.DarkOrange,
            Kind.Error => Color.Firebrick,
            _ => Color.SeaGreen,
        };

        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        BackColor = Color.FromArgb(32, 32, 32);
        ForeColor = Color.White;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96F, 96F);
        ClientSize = new Size(340, 130);
        Padding = new Padding(0);

        var bar = new Panel { Dock = DockStyle.Left, Width = 8, BackColor = accent };

        var titleLbl = new Label
        {
            Text = title,
            Font = new Font("Segoe UI", 12f, FontStyle.Bold),
            ForeColor = accent == Color.Firebrick ? Color.FromArgb(255, 110, 110) : accent == Color.DarkOrange ? Color.Orange : Color.MediumSeaGreen,
            AutoSize = false,
            Location = new Point(20, 10),
            Size = new Size(280, 26),
        };
        var msgLbl = new Label
        {
            Text = message,
            Font = new Font("Segoe UI", 9.5f),
            AutoSize = false,
            Location = new Point(20, 38),
            Size = new Size(310, 54),
        };
        var close = new Label
        {
            Text = "✕",
            Font = new Font("Segoe UI", 11f),
            ForeColor = Color.Gray,
            AutoSize = true,
            Location = new Point(312, 8),
            Cursor = Cursors.Hand,
        };
        close.Click += (_, _) => Close();

        var runAgain = new Button
        {
            Text = "Test again",
            FlatStyle = FlatStyle.Flat,
            ForeColor = Color.White,
            BackColor = Color.FromArgb(55, 55, 55),
            Location = new Point(20, 96),
            Size = new Size(100, 26),
            Cursor = Cursors.Hand,
        };
        runAgain.FlatAppearance.BorderColor = Color.FromArgb(80, 80, 80);
        runAgain.Click += (_, _) => { RunAgainClicked?.Invoke(this, EventArgs.Empty); Close(); };

        var dismiss = new Button
        {
            Text = "Dismiss",
            FlatStyle = FlatStyle.Flat,
            ForeColor = Color.White,
            BackColor = Color.FromArgb(55, 55, 55),
            Location = new Point(128, 96),
            Size = new Size(80, 26),
            Cursor = Cursors.Hand,
        };
        dismiss.FlatAppearance.BorderColor = Color.FromArgb(80, 80, 80);
        dismiss.Click += (_, _) => Close();

        Controls.AddRange(new Control[] { titleLbl, msgLbl, close, runAgain, dismiss, bar });

        if (autoCloseSeconds > 0)
        {
            _closeTimer.Interval = autoCloseSeconds * 1000;
            _closeTimer.Tick += (_, _) => Close();
            _closeTimer.Start();
        }
    }

    // Show without taking focus from whatever the user is doing.
    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            const int WS_EX_TOOLWINDOW = 0x80, WS_EX_TOPMOST = 0x8, WS_EX_NOACTIVATE = 0x08000000;
            var cp = base.CreateParams;
            cp.ExStyle |= WS_EX_TOOLWINDOW | WS_EX_TOPMOST | WS_EX_NOACTIVATE;
            return cp;
        }
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        var wa = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1280, 720);
        Location = new Point(wa.Right - Width - 12, wa.Bottom - Height - 12);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var pen = new Pen(Color.FromArgb(70, 70, 70));
        e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _closeTimer.Stop();
        _closeTimer.Dispose();
        if (_current == this) _current = null;
        base.OnFormClosed(e);
    }

    /// <summary>Shows a popup, replacing any popup that is still open.</summary>
    public static AlertForm Show(string title, string message, Kind kind, int autoCloseSeconds)
    {
        _current?.Close();
        var f = new AlertForm(title, message, kind, autoCloseSeconds);
        _current = f;
        f.Show();
        return f;
    }

    public static void CloseCurrent() => _current?.Close();
}
