namespace SpeedTray;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        using var mutex = new Mutex(true, @"Local\SpeedTray.SingleInstance", out bool first);
        if (!first) return; // already running

        ApplicationConfiguration.Initialize();
        Application.ThreadException += (_, e) => Log.Write($"UI exception: {e.Exception}");
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Write($"unhandled: {e.ExceptionObject}");

        var config = Config.Load();
        if (!config.OoklaLicenseAccepted)
        {
            var answer = MessageBox.Show(
                "SpeedTray measures your connection with the official Ookla Speedtest CLI (free for personal, non-commercial use).\n\n" +
                "By clicking Yes you accept Ookla's terms:\n" +
                "  EULA:     https://www.speedtest.net/about/eula\n" +
                "  Terms:    https://www.speedtest.net/about/terms\n" +
                "  Privacy:  https://www.speedtest.net/about/privacy\n\n" +
                "Accept and continue?",
                "SpeedTray - Ookla license", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
            if (answer != DialogResult.Yes) return;
            config.OoklaLicenseAccepted = true;
            config.Save();
        }

        Log.Write("SpeedTray started");
        Application.Run(new TrayApp(config));
        Log.Write("SpeedTray exited");
    }
}
