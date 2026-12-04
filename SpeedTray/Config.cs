using System.Text.Json;

namespace SpeedTray;

public sealed class Config
{
    /// <summary>Minutes between automatic tests.</summary>
    public int IntervalMinutes { get; set; } = 30;

    /// <summary>Alert when download drops below this (Mbps). 0 disables.</summary>
    public double MinDownloadMbps { get; set; } = 50;

    /// <summary>Alert when upload drops below this (Mbps). 0 disables.</summary>
    public double MinUploadMbps { get; set; } = 0;

    /// <summary>Show a popup after every slow/failed test, not only when the state first changes.</summary>
    public bool NotifyEveryBadTest { get; set; } = true;

    /// <summary>Show SpeedTray's own on-screen popup (works even when Windows notifications are off).</summary>
    public bool ShowPopup { get; set; } = true;

    /// <summary>Auto-close slow/failed popups after N seconds. 0 = stay until dismissed.</summary>
    public int PopupAutoCloseSeconds { get; set; } = 0;

    /// <summary>Play a Windows warning sound with slow/failed alerts.</summary>
    public bool PlaySound { get; set; } = true;

    /// <summary>Also send a standard Windows notification (hidden when notifications/DND are off).</summary>
    public bool WindowsNotifications { get; set; } = false;

    /// <summary>Delay before first test after app start, so the network is up after boot.</summary>
    public int StartupDelaySeconds { get; set; } = 60;

    /// <summary>Optional Ookla server id. 0 = automatic selection.</summary>
    public int ServerId { get; set; } = 0;

    /// <summary>Network adapter (connection name, as in Get-NetAdapter) whose link speed is watched.</summary>
    public string AdapterName { get; set; } = "Ethernet";

    /// <summary>Expected negotiated link speed in Mbps. Below this the link counts as dropped. 0 = don't watch.</summary>
    public int ExpectedLinkMbps { get; set; } = 1000;

    /// <summary>
    /// Restart the adapter automatically when the link drops (cuts the network for ~5-10 s).
    /// Off = show a popup with a "Reset" button instead. Either way the reset needs
    /// setup-link-reset.ps1 run once as admin.
    /// </summary>
    public bool AutoResetLink { get; set; } = false;

    /// <summary>How often to check the link speed (seconds). Cheap: no traffic is generated.</summary>
    public int LinkCheckSeconds { get; set; } = 30;

    /// <summary>Stop auto-resetting after this many resets within an hour (cable likely broken).</summary>
    public int MaxLinkResetsPerHour { get; set; } = 3;

    /// <summary>Set once the user accepted the Ookla license via the in-app prompt.</summary>
    public bool OoklaLicenseAccepted { get; set; } = false;

    public static string Dir { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SpeedTray");

    public static string FilePath => Path.Combine(Dir, "config.json");

    private static readonly JsonSerializerOptions Opts = new() { WriteIndented = true };

    public static Config Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<Config>(File.ReadAllText(FilePath)) ?? new Config();
        }
        catch (Exception ex)
        {
            Log.Write($"config load failed, using defaults: {ex.Message}");
        }
        var c = new Config();
        c.Save();
        return c;
    }

    public void Save()
    {
        Directory.CreateDirectory(Dir);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Opts));
    }
}

public static class Log
{
    private static readonly object Gate = new();
    public static string FilePath => Path.Combine(Config.Dir, "speedtray.log");
    public static string HistoryPath => Path.Combine(Config.Dir, "history.csv");

    public static void Write(string msg)
    {
        lock (Gate)
        {
            try
            {
                Directory.CreateDirectory(Config.Dir);
                var fi = new FileInfo(FilePath);
                if (fi.Exists && fi.Length > 1_000_000)
                    File.Move(FilePath, FilePath + ".old", overwrite: true);
                File.AppendAllText(FilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {msg}{Environment.NewLine}");
            }
            catch { /* logging must never crash the app */ }
        }
    }

    public static void History(SpeedResult r)
    {
        lock (Gate)
        {
            try
            {
                bool header = !File.Exists(HistoryPath);
                using var w = File.AppendText(HistoryPath);
                if (header) w.WriteLine("timestamp,download_mbps,upload_mbps,ping_ms,jitter_ms,packet_loss,server,error");
                string Esc(string? s) => "\"" + (s ?? "").Replace("\"", "\"\"") + "\"";
                var ic = System.Globalization.CultureInfo.InvariantCulture;
                w.WriteLine(string.Join(",",
                    r.Timestamp.ToString("yyyy-MM-dd HH:mm:ss"),
                    r.DownloadMbps.ToString("F2", ic),
                    r.UploadMbps.ToString("F2", ic),
                    r.PingMs.ToString("F1", ic),
                    r.JitterMs.ToString("F1", ic),
                    r.PacketLoss?.ToString("F1", ic) ?? "",
                    Esc(r.Server),
                    Esc(r.Error)));
            }
            catch (Exception ex) { Write($"history write failed: {ex.Message}"); }
        }
    }
}
