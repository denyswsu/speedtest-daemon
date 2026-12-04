# SpeedTray

SpeedTray is a small Windows tray app that tests your internet speed on a schedule and alerts you when it drops. It measures with the official Ookla Speedtest CLI. It also watches your Ethernet link and tells you when the link falls back from gigabit to 100 Mbps, which a flaky cable often causes. It can fix the link with one click.

The app is about 200 KB, has no background services, uses no paid APIs and needs no admin rights to run.

## Features

### Scheduled speed tests

- A test runs every N minutes (30 by default). The first test runs 60 s after launch, which gives the network time to come up after boot.
- The **tray icon** shows the latest download speed in Mbps:

  | Icon | Meaning |
  |---|---|
  | green circle with a number | speed OK |
  | orange circle with a number | below your download or upload threshold |
  | red circle with **X** | the test failed (probably no internet) |
  | blue circle with a spinning arc | test in progress |
  | purple dot in the corner | the Ethernet link is slower than expected (see [Ethernet link watchdog](#ethernet-link-watchdog)) |

- **Hover** over the icon to see download, upload and ping, the time of the last test, the time of the next test, and the current Ethernet link speed.
- Every result is appended to `history.csv`.

### Alerts that ignore Do Not Disturb

- After a slow or failed test, SpeedTray shows **its own popup** in the bottom-right corner. It is not a Windows notification, so it appears even when notifications or Do Not Disturb are off.
  - It doesn't take keyboard focus, and it stays until you dismiss it. You can set it to close after N seconds instead.
  - It has **Test again** and **Dismiss** buttons.
  - When the speed recovers, a short popup says so and closes by itself.
- A Windows warning sound plays with each alert. You can turn it off.
- In Settings you can choose to be alerted after every bad test (the default) or only when the speed first drops.
- Standard Windows notifications are available as an extra and are off by default.

### Ethernet link watchdog

SpeedTray checks the Ethernet link speed every 30 s. When the link drops from 1 Gbps to 100 Mbps, it shows a popup with a **Reset to 1 Gbps** button. [Details below.](#ethernet-link-watchdog-1)

### Tray menu

Right-click the icon. Double-click it to run a test.

- Run test now
- Reset network adapter now
- Settings…
- Open history (CSV)
- Open last result in browser
- Open link events (CSV)
- Open data folder
- Start with Windows (checkbox)
- Show test popup
- Exit

The menu also shows the time of the last result, the time of the next test and the current link speed.

## Requirements

- Windows 10 or 11.
- The [.NET 9 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/9.0). You need the .NET 9 **SDK** only to build from source, and `install.ps1` builds from source.
- The Ookla Speedtest CLI. SpeedTray downloads it into the data folder on the first test. It is free for personal, non-commercial use, and SpeedTray asks you to accept Ookla's license on first launch.

## Install

Open a **normal (non-admin) PowerShell** window and run the install script from the repo folder:

```powershell
powershell -ExecutionPolicy Bypass -File .\install.ps1
# or, if the repo lives in WSL:
powershell -ExecutionPolicy Bypass -File \\wsl.localhost\<distro>\home\<user>\speedtest-daemon\install.ps1
```

The script:

1. Builds the app into `%LOCALAPPDATA%\SpeedTray\`.
2. Starts it. On first launch, SpeedTray asks you to accept Ookla's license and turns on **Start with Windows** (`HKCU\...\Run`, no admin needed).

Rerun the same command to update. It stops the running copy, rebuilds and restarts.

Install from a non-admin window. Otherwise SpeedTray itself would start with admin rights.

On Windows 11 the icon may appear under the `^` overflow arrow. Drag it onto the taskbar to keep it visible.

### Optional: enable the adapter reset

This step is needed only if you want the **Reset to 1 Gbps** button to work. It asks for admin rights once:

```powershell
powershell -ExecutionPolicy Bypass -File .\setup-link-reset.ps1
# for a differently named adapter:
powershell -ExecutionPolicy Bypass -File .\setup-link-reset.ps1 -Adapter "Ethernet 2"
```

To check that it works, choose **Reset network adapter now** in the tray menu. The network drops for about 10 s. No UAC prompt should appear.

## Ethernet link watchdog

### Why

A damaged cable or a loose self-made crimp can make a gigabit link fall back to 100 Mbps. Gigabit needs all four wire pairs, while 100 Mbps runs on two of them (pins 1, 2, 3 and 6). When one of the other pairs (pins 4, 5, 7 and 8) loses contact, the network card drops to 100 Mbps. It stays there until the link is renegotiated, for example by unplugging and replugging the cable. Everything keeps working, only slower, so the drop is easy to miss.

### What SpeedTray does

- It reads the adapter's negotiated link speed every 30 s. This needs no admin rights and generates no traffic.
- When the link stays below the expected speed (1000 Mbps by default) for two checks in a row, about a minute:
  - A **purple popup** appears with these buttons:
    - **Reset to 1 Gbps** restarts the adapter, which forces a renegotiation.
    - **Remind in 1 h** snoozes the alert. If the link recovers and drops again, you get a fresh alert.
    - **Dismiss** closes the popup.
  - The tray icon gets a **purple dot** until the link is back to full speed.
- After a reset:
  - If it worked, a short "Ethernet link restored" popup appears, and SpeedTray re-runs the speed test if the last one was slow.
  - If it didn't help, a popup says so. In that case the cable or plug needs fixing.
- Every drop and reset is written to `link-events.csv`. Use it to see how often the cable fails.

### A reset is not seamless

While the adapter restarts, the network is **fully down for about 5–10 s**. You have no connection at all during that time, not even 100 Mbps. Calls, games and VPNs will drop or freeze, while downloads and web pages usually just pause. That is why the reset is manual by default.

If you prefer, turn on **Reset adapter automatically on link drop** in Settings. Automatic resets have these limits:

- SpeedTray never resets the adapter while a speed test is running.
- It makes at most 3 automatic resets per hour (configurable). After that it pauses and shows a "cable needs attention" popup.

The reset is a workaround. Re-terminating or replacing the cable is the real fix.

### How the reset works without admin prompts

Restarting a network adapter needs admin rights, but SpeedTray runs unelevated. `setup-link-reset.ps1` registers the scheduled task `\SpeedTray\ResetEthernet` once, with highest privileges. The task runs `Restart-NetAdapter -Name '<adapter>'`, and SpeedTray only triggers it with `schtasks /run`.

- The adapter name is written into the task's own command line, not into a script in a user-writable folder. Nothing can change what the task runs as admin.
- The trade-off: any program running as your user could trigger the task, which would briefly reset the adapter.
- To remove the task, run `setup-link-reset.ps1 -Remove`.

Without the task, the watchdog still detects drops and alerts you. The Reset button then tells you to run the setup script.

## Configuration

Use **Settings…** in the tray menu, or edit `%LOCALAPPDATA%\SpeedTray\config.json`. Restart SpeedTray after editing the file by hand.

| key | default | meaning |
|---|---|---|
| `IntervalMinutes` | 30 | minutes between tests |
| `MinDownloadMbps` | 50 | alert when download is below this (0 = off) |
| `MinUploadMbps` | 0 | alert when upload is below this (0 = off) |
| `NotifyEveryBadTest` | true | alert after every slow or failed test (false = only when the state changes) |
| `ShowPopup` | true | show SpeedTray's own on-screen popup |
| `PopupAutoCloseSeconds` | 0 | auto-close slow or failed popups after N seconds (0 = stay until dismissed) |
| `PlaySound` | true | play a warning sound with alerts |
| `WindowsNotifications` | false | also send a standard Windows notification |
| `StartupDelaySeconds` | 60 | delay before the first test after launch |
| `ServerId` | 0 | Ookla server id (0 = automatic) |
| `AdapterName` | Ethernet | adapter whose link speed is watched (name as shown by `Get-NetAdapter`) |
| `ExpectedLinkMbps` | 1000 | the link counts as dropped below this speed (0 = don't watch the link) |
| `AutoResetLink` | false | reset the adapter automatically on a link drop (false = popup with a Reset button) |
| `LinkCheckSeconds` | 30 | how often the link speed is checked |
| `MaxLinkResetsPerHour` | 3 | maximum automatic resets per hour before SpeedTray pauses and alerts |

Each speed test uses as much bandwidth as the line allows, which can be hundreds of MB on a fast connection. Keep the interval reasonable on metered connections. The link check costs nothing.

## Files

All files are in `%LOCALAPPDATA%\SpeedTray\`:

| file | contents |
|---|---|
| `SpeedTray.exe` | the app |
| `config.json` | settings |
| `history.csv` | every speed test: time, download, upload, ping, jitter, packet loss, server, error |
| `link-events.csv` | link drops and adapter resets: time, adapter, event, speed before and after, result |
| `speedtray.log` | app log (rotated at 1 MB) |
| `speedtest.exe` | the Ookla CLI, downloaded on first use |

## Troubleshooting

- **The icon isn't visible.** Look under the `^` arrow in the taskbar and drag the icon out.
- **There's no popup.** Check that **Show on-screen popup** is ticked in Settings, then use **Show test popup** in the tray menu to preview it.
- **The Reset button says the task isn't set up.** Run `setup-link-reset.ps1` once (see [Install](#optional-enable-the-adapter-reset)).
- **The link watchdog shows "'Ethernet' not found".** Your adapter has a different name. Run `Get-NetAdapter`, then set **Network adapter to watch** in Settings and rerun `setup-link-reset.ps1 -Adapter "<name>"`.
- **Your link is normally slower than 1 Gbps**, for example with a 100 Mbps router. Set **Expected link speed** to your normal speed, or to 0 to turn off link watching.
- **A test fails right after boot.** Increase `StartupDelaySeconds`.
- **Something else.** Look in `speedtray.log`.

## Build from source

```powershell
dotnet publish SpeedTray -c Release -o out
```

This produces a framework-dependent single-file `out\SpeedTray.exe` that needs the .NET 9 Desktop Runtime. `install.ps1` does the same thing, but it builds from a temp copy, because `dotnet` is unreliable with `\\wsl.localhost` paths.

| file | purpose |
|---|---|
| `SpeedTray/Program.cs` | entry point, single-instance mutex, Ookla license prompt |
| `SpeedTray/TrayApp.cs` | tray icon and menu, scheduling, alert logic, icon rendering, autostart |
| `SpeedTray/SpeedTester.cs` | downloads and runs the Ookla CLI and parses its JSON output |
| `SpeedTray/LinkMonitor.cs` | Ethernet link speed watchdog and adapter reset through the scheduled task |
| `SpeedTray/AlertForm.cs` | the on-screen popup |
| `SpeedTray/SettingsForm.cs` | the settings dialog |
| `SpeedTray/Config.cs` | settings (`config.json`), log and history files |
| `install.ps1` | build, install to `%LOCALAPPDATA%` and start |
| `setup-link-reset.ps1` | registers or removes the elevated adapter-reset task (run once) |

## Uninstall

1. In the tray menu, untick **Start with Windows**, then choose **Exit**. If the app is already closed, delete the `SpeedTray` value under `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`.
2. If you set up the adapter reset, run `setup-link-reset.ps1 -Remove`.
3. Delete `%LOCALAPPDATA%\SpeedTray`.

## License

SpeedTray is released under the MIT License (see `LICENSE`). The Ookla Speedtest CLI is not part of this repository. SpeedTray downloads it at runtime, and it is subject to Ookla's own terms: free for personal, non-commercial use only.
