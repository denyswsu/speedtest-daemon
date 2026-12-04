using System.Diagnostics;
using System.Net.NetworkInformation;

namespace SpeedTray;

/// <summary>
/// Watches the Ethernet adapter's negotiated link speed (no admin needed). When it drops
/// below the expected speed (e.g. 1 Gbps -> 100 Mbps because of a flaky cable pair) it raises
/// <see cref="Dropped"/> so the UI can offer a reset button, or (if AutoResetLink is on)
/// restarts the adapter itself to force renegotiation.
///
/// Restarting needs admin rights, so it is done by a scheduled task registered once by
/// setup-link-reset.ps1 (elevated). The app itself stays unelevated and only triggers it.
/// </summary>
public sealed class LinkMonitor : IDisposable
{
    public const string TaskName = @"\SpeedTray\ResetEthernet";
    private static readonly TimeSpan SettleTime = TimeSpan.FromSeconds(20);

    private readonly Config _config;
    private readonly Func<bool> _testRunning;
    private readonly Action<string, string, ToolTipIcon> _notify;
    private readonly System.Windows.Forms.Timer _timer = new();
    private readonly Queue<DateTime> _recentResets = new();
    private int _lowPolls;
    private bool _lowNotified;
    private bool _capNotified;
    private bool _missingTaskNotified;
    private DateTime _snoozeUntil = DateTime.MinValue;

    public long? SpeedMbps { get; private set; }
    public bool AdapterUp { get; private set; }
    public bool ResetInProgress { get; private set; }

    /// <summary>Link speed or status changed (for tooltip refresh).</summary>
    public event Action? Changed;

    /// <summary>Link dropped below the expected speed (argument: current Mbps). Raised once per drop / snooze.</summary>
    public event Action<long>? Dropped;

    /// <summary>A reset brought the link back to the expected speed.</summary>
    public event Action? Restored;

    public static string EventsPath => Path.Combine(Config.Dir, "link-events.csv");

    public LinkMonitor(Config config, Func<bool> testRunning, Action<string, string, ToolTipIcon> notify)
    {
        _config = config;
        _testRunning = testRunning;
        _notify = notify;
        _timer.Tick += async (_, _) => await PollAsync();
        ApplyConfig();
        Read();
    }

    public void ApplyConfig()
    {
        _timer.Stop();
        _timer.Interval = Math.Max(5, _config.LinkCheckSeconds) * 1000;
        if (_config.ExpectedLinkMbps > 0) _timer.Start();
        _lowPolls = 0;
    }

    public string Describe()
    {
        if (_config.ExpectedLinkMbps <= 0) return "";
        if (ResetInProgress) return "Link: resetting…";
        if (SpeedMbps is null) return $"Link: '{_config.AdapterName}' not found";
        if (!AdapterUp) return "Link: disconnected";
        return Degraded
            ? $"Link: {FormatSpeed(SpeedMbps.Value)} (expected {FormatSpeed(_config.ExpectedLinkMbps)})"
            : $"Link: {FormatSpeed(SpeedMbps.Value)}";
    }

    /// <summary>True while the link is up but slower than expected.</summary>
    public bool Degraded => _config.ExpectedLinkMbps > 0 && IsLow;

    /// <summary>Don't show the drop popup again for this long (unless the link recovers and drops again).</summary>
    public void Snooze(TimeSpan duration)
    {
        _snoozeUntil = DateTime.Now + duration;
        _lowNotified = false; // so it re-alerts once the snooze is over if still degraded
        Log.Write($"link alert snoozed until {_snoozeUntil:HH:mm}");
    }

    public static string FormatSpeed(long mbps) =>
        mbps >= 1000 ? $"{mbps / 1000.0:0.#} Gbps" : $"{mbps} Mbps";

    private void Read()
    {
        long? speed = null;
        bool up = false;
        try
        {
            var nic = NetworkInterface.GetAllNetworkInterfaces()
                .FirstOrDefault(n => string.Equals(n.Name, _config.AdapterName, StringComparison.OrdinalIgnoreCase));
            if (nic is not null)
            {
                up = nic.OperationalStatus == OperationalStatus.Up;
                speed = nic.Speed > 0 ? nic.Speed / 1_000_000 : 0;
            }
        }
        catch (Exception ex)
        {
            Log.Write($"link read failed: {ex.Message}");
        }

        if (speed != SpeedMbps || up != AdapterUp)
        {
            if (SpeedMbps is not null)
                Log.Write($"link changed: {(AdapterUp ? FormatSpeed(SpeedMbps.Value) : "down")} -> {(up && speed is { } s ? FormatSpeed(s) : "down")}");
            SpeedMbps = speed;
            AdapterUp = up;
            Changed?.Invoke();
        }
    }

    private bool IsLow => AdapterUp && SpeedMbps is { } s && s > 0 && s < _config.ExpectedLinkMbps;

    private async Task PollAsync()
    {
        if (ResetInProgress) return;
        Read();

        if (!IsLow)
        {
            if (_lowPolls > 0 || _lowNotified)
                Log.Write("link back at expected speed");
            _lowPolls = 0;
            _lowNotified = false;
            _snoozeUntil = DateTime.MinValue; // a fresh drop later deserves a fresh alert
            return;
        }

        _lowPolls++;
        if (_lowPolls == 1)
            WriteEvent("drop", SpeedMbps, null, "");
        if (_lowPolls < 2) return; // require two consecutive low polls to ignore blips

        if (_config.AutoResetLink)
        {
            if (_testRunning()) return; // try again next poll, don't disturb a running test
            await ResetAsync(manual: false);
            return;
        }

        // Default: tell the user and let them decide when to reset (a reset cuts the network for ~5-10 s).
        if (!_lowNotified && DateTime.Now >= _snoozeUntil)
        {
            _lowNotified = true;
            Dropped?.Invoke(SpeedMbps!.Value);
        }
    }

    /// <summary>Restarts the adapter through the scheduled task. Returns true if the link came back at the expected speed.</summary>
    public async Task<bool> ResetAsync(bool manual)
    {
        if (ResetInProgress) return false;

        var now = DateTime.Now;
        while (_recentResets.Count > 0 && now - _recentResets.Peek() > TimeSpan.FromHours(1))
            _recentResets.Dequeue();
        if (_recentResets.Count == 0) _capNotified = false;

        if (!manual && _recentResets.Count >= Math.Max(1, _config.MaxLinkResetsPerHour))
        {
            if (!_capNotified)
            {
                Log.Write($"link reset cap reached ({_recentResets.Count} in the last hour)");
                WriteEvent("cap-reached", SpeedMbps, null, "");
                _notify("Ethernet cable needs attention",
                    $"{_config.AdapterName} keeps dropping to {FormatSpeed(SpeedMbps ?? 0)}. Auto-reset tried {_recentResets.Count}× in the last hour; pausing until then.\nCheck/re-crimp the cable (pins 4,5,7,8).",
                    ToolTipIcon.Error);
                _capNotified = true;
            }
            return false;
        }

        long? before = SpeedMbps;
        ResetInProgress = true;
        Changed?.Invoke();
        try
        {
            Log.Write($"resetting adapter '{_config.AdapterName}' ({(manual ? "manual" : "auto")}), link {(before is { } b ? FormatSpeed(b) : "?")}");
            var (ok, output) = await RunSchtasksAsync("/run", "/tn", TaskName);
            if (!ok)
            {
                Log.Write($"schtasks /run failed: {output}");
                WriteEvent("reset-failed", before, null, output);
                if (!_missingTaskNotified || manual)
                {
                    _notify("Can't reset network adapter",
                        "The reset task isn't set up (or failed). Run setup-link-reset.ps1 once to enable auto-reset.",
                        ToolTipIcon.Error);
                    _missingTaskNotified = true;
                }
                return false;
            }

            _recentResets.Enqueue(now);
            await Task.Delay(SettleTime);
        }
        finally
        {
            ResetInProgress = false;
        }

        Read();
        Changed?.Invoke();
        _lowPolls = 0;
        bool restored = AdapterUp && SpeedMbps >= _config.ExpectedLinkMbps;
        Log.Write($"after reset: link {(AdapterUp && SpeedMbps is { } a ? FormatSpeed(a) : "down")} restored={restored}");
        WriteEvent(manual ? "manual-reset" : "auto-reset", before, AdapterUp ? SpeedMbps : null, restored ? "restored" : "still low");

        if (restored)
        {
            _notify("Ethernet link restored",
                $"{_config.AdapterName} was at {FormatSpeed(before ?? 0)}, reset brought it back to {FormatSpeed(SpeedMbps!.Value)}.",
                ToolTipIcon.Info);
            Restored?.Invoke();
        }
        else if (manual)
        {
            _notify("Reset didn't help",
                AdapterUp && SpeedMbps is { } now2
                    ? $"{_config.AdapterName} is still at {FormatSpeed(now2)}. The cable or plug likely needs re-crimping (pins 4,5,7,8)."
                    : $"{_config.AdapterName} hasn't reconnected yet. Give it a few more seconds.",
                ToolTipIcon.Error);
        }
        return restored;
    }

    private static async Task<(bool ok, string output)> RunSchtasksAsync(params string[] args)
    {
        try
        {
            var psi = new ProcessStartInfo("schtasks.exe")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            foreach (var a in args) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi)!;
            var output = (await p.StandardOutput.ReadToEndAsync()) + (await p.StandardError.ReadToEndAsync());
            await p.WaitForExitAsync();
            return (p.ExitCode == 0, output.Trim());
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    private void WriteEvent(string evt, long? before, long? after, string note)
    {
        try
        {
            bool header = !File.Exists(EventsPath);
            using var w = File.AppendText(EventsPath);
            if (header) w.WriteLine("timestamp,adapter,event,link_before_mbps,link_after_mbps,note");
            w.WriteLine(string.Join(",",
                DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                _config.AdapterName,
                evt,
                before?.ToString() ?? "",
                after?.ToString() ?? "",
                "\"" + note.Replace("\"", "\"\"").Replace("\r", " ").Replace("\n", " ") + "\""));
        }
        catch (Exception ex) { Log.Write($"link event write failed: {ex.Message}"); }
    }

    public void Dispose()
    {
        _timer.Stop();
        _timer.Dispose();
    }
}
