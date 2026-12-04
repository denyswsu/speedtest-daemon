namespace SpeedTray;

public sealed class SettingsForm : Form
{
    private readonly Config _config;
    private readonly NumericUpDown _interval = new() { Minimum = 1, Maximum = 1440, Width = 90 };
    private readonly NumericUpDown _minDown = new() { Minimum = 0, Maximum = 100000, DecimalPlaces = 1, Width = 90 };
    private readonly NumericUpDown _minUp = new() { Minimum = 0, Maximum = 100000, DecimalPlaces = 1, Width = 90 };
    private readonly CheckBox _everyTime = new() { Text = "Popup after every slow test (off = only when speed first drops)", AutoSize = true };
    private readonly CheckBox _popup = new() { Text = "Show on-screen popup (bottom-right)", AutoSize = true };
    private readonly NumericUpDown _autoClose = new() { Minimum = 0, Maximum = 3600, Width = 90 };
    private readonly CheckBox _sound = new() { Text = "Play warning sound", AutoSize = true };
    private readonly CheckBox _winNotif = new() { Text = "Also send Windows notification", AutoSize = true };
    private readonly TextBox _adapter = new() { Width = 90 };
    private readonly NumericUpDown _expectedLink = new() { Minimum = 0, Maximum = 100000, Width = 90 };
    private readonly CheckBox _autoReset = new() { Text = "Reset adapter automatically on link drop (cuts network ~5-10 s; off = popup with Reset button)", AutoSize = true };
    private readonly NumericUpDown _serverId = new() { Minimum = 0, Maximum = 10_000_000, Width = 90 };

    public SettingsForm(Config config)
    {
        _config = config;
        Text = "SpeedTray settings";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(12);
        TopMost = true;

        _interval.Value = Math.Clamp(config.IntervalMinutes, 1, 1440);
        _minDown.Value = (decimal)config.MinDownloadMbps;
        _minUp.Value = (decimal)config.MinUploadMbps;
        _serverId.Value = config.ServerId;
        _everyTime.Checked = config.NotifyEveryBadTest;
        _popup.Checked = config.ShowPopup;
        _autoClose.Value = Math.Clamp(config.PopupAutoCloseSeconds, 0, 3600);
        _sound.Checked = config.PlaySound;
        _winNotif.Checked = config.WindowsNotifications;
        _adapter.Text = config.AdapterName;
        _expectedLink.Value = Math.Clamp(config.ExpectedLinkMbps, 0, 100000);
        _autoReset.Checked = config.AutoResetLink;

        var grid = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Fill };
        void Row(string label, Control c)
        {
            grid.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 6, 12, 3) });
            grid.Controls.Add(c);
        }
        Row("Test every (minutes):", _interval);
        Row("Alert if download below (Mbps, 0 = off):", _minDown);
        Row("Alert if upload below (Mbps, 0 = off):", _minUp);
        Row("Ookla server id (0 = auto):", _serverId);
        Row("Close slow-speed popup after (seconds, 0 = never):", _autoClose);
        Row("Network adapter to watch:", _adapter);
        Row("Expected link speed (Mbps, 0 = don't watch):", _expectedLink);
        foreach (var cb in new Control[] { _everyTime, _popup, _sound, _winNotif, _autoReset })
        {
            grid.Controls.Add(cb);
            grid.SetColumnSpan(cb, 2);
        }

        var ok = new Button { Text = "Save", DialogResult = DialogResult.OK, AutoSize = true };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(ok);
        grid.Controls.Add(buttons);
        grid.SetColumnSpan(buttons, 2);

        Controls.Add(grid);
        AcceptButton = ok;
        CancelButton = cancel;
        ok.Click += (_, _) => Commit();
    }

    private void Commit()
    {
        _config.IntervalMinutes = (int)_interval.Value;
        _config.MinDownloadMbps = (double)_minDown.Value;
        _config.MinUploadMbps = (double)_minUp.Value;
        _config.ServerId = (int)_serverId.Value;
        _config.NotifyEveryBadTest = _everyTime.Checked;
        _config.ShowPopup = _popup.Checked;
        _config.PopupAutoCloseSeconds = (int)_autoClose.Value;
        _config.PlaySound = _sound.Checked;
        _config.WindowsNotifications = _winNotif.Checked;
        _config.AdapterName = string.IsNullOrWhiteSpace(_adapter.Text) ? "Ethernet" : _adapter.Text.Trim();
        _config.ExpectedLinkMbps = (int)_expectedLink.Value;
        _config.AutoResetLink = _autoReset.Checked;
    }
}
