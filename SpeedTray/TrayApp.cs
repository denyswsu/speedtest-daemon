using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace SpeedTray;

public sealed class TrayApp : ApplicationContext
{
    private enum Health { Unknown, Ok, Slow, Failed }

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValue = "SpeedTray";

    private readonly Config _config;
    private readonly NotifyIcon _tray;
    private readonly System.Windows.Forms.Timer _timer = new();
    private readonly ToolStripMenuItem _statusItem = new("No test yet") { Enabled = false };
    private readonly ToolStripMenuItem _runNowItem;
    private readonly ToolStripMenuItem _autostartItem;
    private IntPtr _iconHandle = IntPtr.Zero;
    private Icon? _ownedIcon;

    // Loader animation shown while a test runs. Frames are rendered once and reused.
    private const int SpinFrameCount = 12;
    private readonly List<(Icon Icon, IntPtr Handle)> _spinFrames = new();
    private readonly System.Windows.Forms.Timer _spinTimer = new() { Interval = 90 };
    private int _spinIndex;
    private bool _running;
    private Health _health = Health.Unknown;
    private SpeedResult? _last;
    private Health _lastHealth = Health.Unknown;
    private DateTime _nextTestAt;
    private readonly ToolStripMenuItem _nextItem = new("Next test: -") { Enabled = false };

    public TrayApp(Config config)
    {
        _config = config;

        _runNowItem = new ToolStripMenuItem("Run test now", null, async (_, _) => await RunTestAsync());
        _autostartItem = new ToolStripMenuItem("Start with Windows", null, (_, _) => ToggleAutostart())
        {
            Checked = IsAutostartEnabled(),
        };

        var menu = new ContextMenuStrip();
        menu.Items.Add(_statusItem);
        menu.Items.Add(_nextItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_runNowItem);
        menu.Items.Add("Settings...", null, (_, _) => OpenSettings());
        menu.Items.Add("Open history (CSV)", null, (_, _) => OpenPath(Log.HistoryPath));
        menu.Items.Add("Open last result in browser", null, (_, _) =>
        {
            if (_last?.ResultUrl is { } u) OpenPath(u);
        });
        menu.Items.Add("Open data folder", null, (_, _) => OpenPath(Config.Dir));
        menu.Items.Add(_autostartItem);
        menu.Items.Add("Show test popup", null, (_, _) =>
            Notify("Test popup", "This is how a speed alert will look.", ToolTipIcon.Warning));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => ExitThread());

        _tray = new NotifyIcon
        {
            ContextMenuStrip = menu,
            Visible = true,
            Text = "SpeedTray - waiting for first test",
        };
        _tray.DoubleClick += async (_, _) => await RunTestAsync();
        SetIcon("…", Color.Gray);

        // First run: enable autostart by default (user can untick it in the menu).
        if (!File.Exists(Log.HistoryPath) && !IsAutostartEnabled())
        {
            SetAutostart(true);
            _autostartItem.Checked = true;
        }

        // First test after a startup delay so the network is ready after boot.
        _timer.Tick += async (_, _) =>
        {
            ScheduleNext(TimeSpan.FromMinutes(Math.Max(1, _config.IntervalMinutes)));
            await RunTestAsync();
        };
        ScheduleNext(TimeSpan.FromSeconds(Math.Max(1, _config.StartupDelaySeconds)));
        Log.Write($"first test in {_config.StartupDelaySeconds}s, then every {_config.IntervalMinutes} min");
    }

    private async Task RunTestAsync()
    {
        if (_running) return;
        _running = true;
        _runNowItem.Enabled = false;
        _runNowItem.Text = "Testing...";
        StartSpinner();
        UpdateTooltip();
        try
        {
            var r = await SpeedTester.RunAsync(_config.ServerId);
            StopSpinner();
            _last = r;
            Log.History(r);
            Apply(r);
        }
        catch (Exception ex)
        {
            Log.Write($"test crashed: {ex}");
        }
        finally
        {
            // If something threw before the result was shown, don't leave the spinner running.
            if (StopSpinner()) SetIcon("?", Color.Gray);
            _running = false;
            _runNowItem.Enabled = true;
            _runNowItem.Text = "Run test now";
            UpdateTooltip();
        }
    }

    private void ScheduleNext(TimeSpan delay)
    {
        _timer.Stop();
        _timer.Interval = (int)Math.Max(1000, delay.TotalMilliseconds);
        _nextTestAt = DateTime.Now + delay;
        _timer.Start();
        UpdateTooltip();
    }

    /// <summary>Hover text: last result, its age, and when the next test runs.</summary>
    private void UpdateTooltip()
    {
        var next = _nextTestAt.Date == DateTime.Today ? $"{_nextTestAt:HH:mm}" : $"{_nextTestAt:ddd HH:mm}";
        _nextItem.Text = $"Next test: {next}";

        string text;
        if (_running)
            text = $"SpeedTray - testing now...\nNext test: {next}";
        else if (_last is null)
            text = $"SpeedTray - no test yet\nFirst test: {next}";
        else if (!_last.Ok)
            text = $"Last test FAILED ({_last.Timestamp:HH:mm})\n{Trim(_last.Error, 50)}\nNext test: {next}";
        else
        {
            var r = _last;
            var head = _lastHealth == Health.Slow ? "BELOW THRESHOLD\n" : "";
            text = $"{head}↓ {r.DownloadMbps:F1} Mbps  ↑ {r.UploadMbps:F1} Mbps\n" +
                   $"Ping {r.PingMs:F0} ms  ·  tested {r.Timestamp:HH:mm}\n" +
                   $"Next test: {next}";
        }
        SetTooltip(text);
    }

    private void Apply(SpeedResult r, bool notify = true)
    {
        Health newHealth;
        string? reason = null;
        if (!r.Ok)
        {
            newHealth = Health.Failed;
            reason = r.Error;
            _statusItem.Text = $"{r.Timestamp:HH:mm}  test failed";
            SetIcon("X", Color.Firebrick);
        }
        else
        {
            var problems = new List<string>();
            if (_config.MinDownloadMbps > 0 && r.DownloadMbps < _config.MinDownloadMbps)
                problems.Add($"download {r.DownloadMbps:F1} < {_config.MinDownloadMbps:0.#} Mbps");
            if (_config.MinUploadMbps > 0 && r.UploadMbps < _config.MinUploadMbps)
                problems.Add($"upload {r.UploadMbps:F1} < {_config.MinUploadMbps:0.#} Mbps");
            newHealth = problems.Count > 0 ? Health.Slow : Health.Ok;
            reason = string.Join(", ", problems);

            var summary = $"↓ {r.DownloadMbps:F1}  ↑ {r.UploadMbps:F1} Mbps  ping {r.PingMs:F0} ms";
            _statusItem.Text = $"{r.Timestamp:HH:mm}  {summary}";
            SetIcon(FormatIconNumber(r.DownloadMbps), newHealth == Health.Ok ? Color.SeaGreen : Color.DarkOrange);
        }

        Log.Write(r.Ok
            ? $"result down={r.DownloadMbps:F2} up={r.UploadMbps:F2} ping={r.PingMs:F1} health={newHealth}"
            : $"result FAILED: {r.Error} health={newHealth}");

        _lastHealth = newHealth;
        UpdateTooltip();

        // Popup after a bad test: every time (default) or only when the state changes.
        var prev = _health;
        bool changed = newHealth != prev;
        _health = newHealth;
        if (!notify) return;
        bool repeat = _config.NotifyEveryBadTest;
        if (newHealth == Health.Slow && (changed || repeat))
            Notify(changed ? "Internet speed dropped" : "Internet speed still low",
                $"{reason}\nPing {r.PingMs:F0} ms  ·  next test {_nextTestAt:HH:mm}", ToolTipIcon.Warning);
        else if (newHealth == Health.Failed && (changed || repeat))
            Notify("Speed test failed", $"Possibly no internet connection.\n{Trim(reason, 120)}", ToolTipIcon.Error);
        else if (newHealth == Health.Ok && prev is Health.Slow or Health.Failed)
            Notify("Internet speed back to normal",
                $"↓ {r.DownloadMbps:F1} Mbps  ↑ {r.UploadMbps:F1} Mbps", ToolTipIcon.Info);
    }

    private void Notify(string title, string text, ToolTipIcon icon)
    {
        Log.Write($"notify: {title} - {text}");

        if (_config.ShowPopup)
        {
            var kind = icon switch
            {
                ToolTipIcon.Error => AlertForm.Kind.Error,
                ToolTipIcon.Warning => AlertForm.Kind.Warning,
                _ => AlertForm.Kind.Info,
            };
            // Problems stay on screen until dismissed (unless configured); "back to normal" fades out.
            int autoClose = kind == AlertForm.Kind.Info ? 20 : _config.PopupAutoCloseSeconds;
            var popup = AlertForm.Show(title, text, kind, autoClose);
            popup.RunAgainClicked += async (_, _) => await RunTestAsync();
        }

        if (_config.PlaySound)
        {
            if (icon == ToolTipIcon.Error) System.Media.SystemSounds.Hand.Play();
            else if (icon == ToolTipIcon.Warning) System.Media.SystemSounds.Exclamation.Play();
        }

        if (_config.WindowsNotifications)
            _tray.ShowBalloonTip(10_000, title, text, icon);
    }

    private void OpenSettings()
    {
        using var f = new SettingsForm(_config);
        if (f.ShowDialog() != DialogResult.OK) return;
        _config.Save();
        // Restart timer with new interval (next test one full interval from now).
        ScheduleNext(TimeSpan.FromMinutes(Math.Max(1, _config.IntervalMinutes)));
        // Re-colour the icon against the new thresholds without popping a notification.
        if (_last is { } r && !_running) Apply(r, notify: false);
        Log.Write($"settings saved: interval={_config.IntervalMinutes} minDown={_config.MinDownloadMbps} minUp={_config.MinUploadMbps}");
    }

    // ---------- icon ----------

    private static string FormatIconNumber(double mbps) => mbps switch
    {
        >= 1000 => $"{mbps / 1000:0.#}G",
        >= 100 => $"{mbps:0}",
        >= 10 => $"{mbps:0}",
        _ => $"{mbps:0.#}",
    };

    private const int IconSize = 32;

    private static IntPtr RenderIcon(Action<Graphics> draw)
    {
        using var bmp = new Bitmap(IconSize, IconSize);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.Clear(Color.Transparent);
            draw(g);
        }
        return bmp.GetHicon();
    }

    private void SetIcon(string text, Color bg)
    {
        var newHandle = RenderIcon(g =>
        {
            using (var b = new SolidBrush(bg))
                g.FillEllipse(b, 0, 0, IconSize - 1, IconSize - 1);

            float fontSize = text.Length switch { <= 2 => 15f, 3 => 12f, _ => 9.5f };
            using var font = new Font("Segoe UI", fontSize, FontStyle.Bold, GraphicsUnit.Pixel);
            var sz = g.MeasureString(text, font);
            g.DrawString(text, font, Brushes.White, (IconSize - sz.Width) / 2f, (IconSize - sz.Height) / 2f);
        });

        var newIcon = Icon.FromHandle(newHandle);
        _tray.Icon = newIcon;
        // Free the previous result icon (spinner frames are cached and freed on exit).
        _ownedIcon?.Dispose();
        if (_iconHandle != IntPtr.Zero) DestroyIcon(_iconHandle); // avoid GDI handle leak
        _ownedIcon = newIcon;
        _iconHandle = newHandle;
    }

    private void StartSpinner()
    {
        if (_spinFrames.Count == 0)
        {
            var bg = Color.FromArgb(0, 120, 215); // Windows accent blue
            for (int i = 0; i < SpinFrameCount; i++)
            {
                float start = i * 360f / SpinFrameCount - 90f;
                var h = RenderIcon(g =>
                {
                    using (var b = new SolidBrush(bg))
                        g.FillEllipse(b, 0, 0, IconSize - 1, IconSize - 1);
                    var rect = new RectangleF(7, 7, IconSize - 15, IconSize - 15);
                    using (var track = new Pen(Color.FromArgb(90, Color.White), 3.5f))
                        g.DrawEllipse(track, rect);
                    using var arc = new Pen(Color.White, 3.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                    g.DrawArc(arc, rect, start, 100f);
                });
                _spinFrames.Add((Icon.FromHandle(h), h));
            }
            _spinTimer.Tick += (_, _) =>
            {
                _spinIndex = (_spinIndex + 1) % _spinFrames.Count;
                _tray.Icon = _spinFrames[_spinIndex].Icon;
            };
        }
        _spinIndex = 0;
        _tray.Icon = _spinFrames[0].Icon;
        _spinTimer.Start();
    }

    /// <summary>Stops the loader animation. Returns true if it was running.</summary>
    private bool StopSpinner()
    {
        if (!_spinTimer.Enabled) return false;
        _spinTimer.Stop();
        return true;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    private void SetTooltip(string text) => _tray.Text = Trim(text, 127)!; // NotifyIcon limit is 127 chars

    private static string? Trim(string? s, int max) => s is null || s.Length <= max ? s : s[..(max - 1)] + "…";

    // ---------- autostart ----------

    private static bool IsAutostartEnabled()
    {
        using var k = Registry.CurrentUser.OpenSubKey(RunKey);
        return k?.GetValue(RunValue) is string;
    }

    private static void SetAutostart(bool on)
    {
        using var k = Registry.CurrentUser.CreateSubKey(RunKey);
        if (on) k.SetValue(RunValue, $"\"{Environment.ProcessPath}\"");
        else k.DeleteValue(RunValue, throwOnMissingValue: false);
        Log.Write($"autostart {(on ? "enabled" : "disabled")}: {Environment.ProcessPath}");
    }

    private void ToggleAutostart()
    {
        SetAutostart(!_autostartItem.Checked);
        _autostartItem.Checked = IsAutostartEnabled();
    }

    private static void OpenPath(string path)
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception ex) { Log.Write($"open failed {path}: {ex.Message}"); }
    }

    protected override void ExitThreadCore()
    {
        _timer.Stop();
        _tray.Visible = false;
        _tray.Dispose();
        _spinTimer.Stop();
        _ownedIcon?.Dispose();
        if (_iconHandle != IntPtr.Zero) DestroyIcon(_iconHandle);
        foreach (var (icon, h) in _spinFrames) { icon.Dispose(); DestroyIcon(h); }
        base.ExitThreadCore();
    }
}
