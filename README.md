# SpeedTray

A small Windows tray app. It runs an internet speed test with the official Ookla Speedtest CLI on a schedule and alerts you when the speed drops.

- The tray icon shows the latest download speed in Mbps. It is green when OK, orange when below your threshold and red with an X when the test fails or you are offline.
- While a test runs, the icon is a blue circle with a spinning white arc.
- Hover over the icon to see download, upload, ping, the time of the last test and the time of the next one.
- An alert appears after every test that is below the threshold or fails, and once when the speed recovers. In Settings you can switch it to alert only when the speed first drops.
  - The alert is SpeedTray's own popup in the bottom-right corner, so it shows even when Windows notifications or Do Not Disturb are off. It does not take focus, and it stays until you dismiss it. It has "Test again" and "Dismiss" buttons.
  - A Windows warning sound plays with each alert. You can turn it off.
  - Standard Windows notifications are optional and off by default.
  - To preview the popup, choose "Show test popup" in the tray menu.
- The right-click menu has: Run test now, Settings, Open history (CSV), Open last result in browser, Open data folder, Start with Windows and Exit. Double-click the icon to run a test.
- The app starts with Windows through `HKCU\...\Run`, so it needs no admin rights. It turns this on at first launch, and you can turn it off from the menu.
- The first test runs 60 s after launch so the network has time to come up after boot.

## Requirements

- The .NET 9 Desktop Runtime. The SDK is needed only to build.
- The Ookla Speedtest CLI. The app downloads it into the data folder on the first test. It is free for personal, non-commercial use, and the app asks you to accept Ookla's license on first launch.

## Install

From Windows PowerShell:

```powershell
powershell -ExecutionPolicy Bypass -File \\wsl.localhost\<distro>\home\<user>\speedtest-daemon\install.ps1
```

The script builds the app into `%LOCALAPPDATA%\SpeedTray\` and starts it. On Windows 11 the icon may appear under the `^` overflow arrow. Drag it to the taskbar to keep it visible.

## Configuration

Use the Settings item in the tray menu, or edit `%LOCALAPPDATA%\SpeedTray\config.json`:

| key | default | meaning |
|---|---|---|
| `IntervalMinutes` | 30 | minutes between tests |
| `MinDownloadMbps` | 50 | alert threshold for download (0 = off) |
| `MinUploadMbps` | 0 | alert threshold for upload (0 = off) |
| `NotifyEveryBadTest` | true | notify after every slow or failed test (false = only when the state changes) |
| `ShowPopup` | true | show SpeedTray's own on-screen popup |
| `PopupAutoCloseSeconds` | 0 | auto-close slow or failed popups after N seconds (0 = stay until dismissed) |
| `PlaySound` | true | play a warning sound with alerts |
| `WindowsNotifications` | false | also send a standard Windows notification |
| `StartupDelaySeconds` | 60 | delay before the first test after launch |
| `ServerId` | 0 | Ookla server id (0 = automatic) |

Each test uses as much bandwidth as the line allows, which can be hundreds of MB on a fast connection. Keep the interval reasonable on metered connections.

## Files

All files are in `%LOCALAPPDATA%\SpeedTray\`:

- `history.csv`: every test result
- `speedtray.log`: the app log
- `config.json`: the settings
- `speedtest.exe`: the Ookla CLI

## Uninstall

1. Untick Start with Windows in the tray menu, then choose Exit. If the app is already closed, delete the `SpeedTray` value under `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`.
2. Delete `%LOCALAPPDATA%\SpeedTray`.

## License

SpeedTray is released under the MIT License (see `LICENSE`). The Ookla Speedtest CLI is not part of this repository. SpeedTray downloads it at runtime, and it is subject to Ookla's own terms: free for personal, non-commercial use only.
