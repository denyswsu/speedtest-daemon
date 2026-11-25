using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json;

namespace SpeedTray;

public sealed record SpeedResult(
    DateTime Timestamp,
    double DownloadMbps,
    double UploadMbps,
    double PingMs,
    double JitterMs,
    double? PacketLoss,
    string? Server,
    string? ResultUrl,
    string? Error)
{
    public bool Ok => Error is null;
}

/// <summary>Runs the official Ookla Speedtest CLI and parses its JSON output.</summary>
public static class SpeedTester
{
    private const string CliZipUrl = "https://install.speedtest.net/app/cli/ookla-speedtest-1.2.0-win64.zip";
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(3);

    public static string CliPath => Path.Combine(Config.Dir, "speedtest.exe");

    public static async Task EnsureCliAsync()
    {
        if (File.Exists(CliPath)) return;
        Log.Write("downloading Ookla CLI");
        Directory.CreateDirectory(Config.Dir);
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(2) };
        var bytes = await http.GetByteArrayAsync(CliZipUrl);
        using var zip = new ZipArchive(new MemoryStream(bytes));
        var entry = zip.GetEntry("speedtest.exe") ?? throw new InvalidOperationException("speedtest.exe not in archive");
        entry.ExtractToFile(CliPath, overwrite: true);
        Log.Write("Ookla CLI installed");
    }

    public static async Task<SpeedResult> RunAsync(int serverId, CancellationToken ct = default)
    {
        var now = DateTime.Now;
        try
        {
            await EnsureCliAsync();

            var psi = new ProcessStartInfo(CliPath)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            foreach (var a in new[] { "--accept-license", "--accept-gdpr", "--format=json", "--progress=no" })
                psi.ArgumentList.Add(a);
            if (serverId > 0) psi.ArgumentList.Add($"--server-id={serverId}");

            using var p = Process.Start(psi) ?? throw new InvalidOperationException("failed to start speedtest.exe");
            var stdoutTask = p.StandardOutput.ReadToEndAsync();
            var stderrTask = p.StandardError.ReadToEndAsync();

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(Timeout);
            try
            {
                await p.WaitForExitAsync(cts.Token);
            }
            catch (OperationCanceledException)
            {
                try { p.Kill(entireProcessTree: true); } catch { }
                return Fail(now, "speedtest timed out");
            }

            var stdout = await stdoutTask;
            var stderr = await stderrTask;
            return Parse(now, stdout, stderr, p.ExitCode);
        }
        catch (Exception ex)
        {
            return Fail(now, ex.Message);
        }
    }

    private static SpeedResult Fail(DateTime ts, string error) =>
        new(ts, 0, 0, 0, 0, null, null, null, error);

    private static SpeedResult Parse(DateTime ts, string stdout, string stderr, int exitCode)
    {
        // Output may contain several JSON lines (log lines + result). Pick the "result" one.
        string? lastError = null;
        foreach (var line in (stdout + "\n" + stderr).Split('\n'))
        {
            var t = line.Trim();
            if (!t.StartsWith('{')) { if (t.Length > 0) lastError ??= t; continue; }
            try
            {
                using var doc = JsonDocument.Parse(t);
                var root = doc.RootElement;
                var type = root.TryGetProperty("type", out var ty) ? ty.GetString() : null;
                if (type == "result")
                {
                    double Mbps(string k) => root.GetProperty(k).GetProperty("bandwidth").GetDouble() * 8 / 1_000_000;
                    var ping = root.GetProperty("ping");
                    double? loss = root.TryGetProperty("packetLoss", out var pl) && pl.ValueKind == JsonValueKind.Number
                        ? pl.GetDouble() : null;
                    string? server = null;
                    if (root.TryGetProperty("server", out var s))
                        server = $"{s.GetProperty("name").GetString()} - {s.GetProperty("location").GetString()}";
                    string? url = root.TryGetProperty("result", out var res) && res.TryGetProperty("url", out var u)
                        ? u.GetString() : null;
                    return new SpeedResult(ts, Mbps("download"), Mbps("upload"),
                        ping.GetProperty("latency").GetDouble(),
                        ping.TryGetProperty("jitter", out var j) ? j.GetDouble() : 0,
                        loss, server, url, null);
                }
                if (type == "log" && root.TryGetProperty("level", out var lv) && lv.GetString() == "error")
                    lastError = root.GetProperty("message").GetString();
            }
            catch (JsonException) { lastError ??= t; }
        }
        return Fail(ts, lastError ?? $"speedtest exited with code {exitCode} and no result");
    }
}
