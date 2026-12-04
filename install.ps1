# Builds SpeedTray and installs it to %LOCALAPPDATA%\SpeedTray, then starts it.
# Run from a normal (non-admin) PowerShell, or SpeedTray itself will run elevated.
# For the optional "Reset to 1 Gbps" button, also run setup-link-reset.ps1 once.
# Usage (from PowerShell):  powershell -ExecutionPolicy Bypass -File install.ps1
$ErrorActionPreference = 'Stop'

$src     = Join-Path $PSScriptRoot 'SpeedTray'
$build   = Join-Path $env:TEMP 'speedtray-build'
$install = Join-Path $env:LOCALAPPDATA 'SpeedTray'

# Build from a local copy (dotnet does not like building from \\wsl.localhost paths).
Remove-Item $build -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory $build | Out-Null
Copy-Item "$src\*.cs", "$src\*.csproj" $build

Get-Process SpeedTray -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 500

dotnet publish $build -c Release -o $install
if ($LASTEXITCODE -ne 0) { throw "build failed" }

Start-Process (Join-Path $install 'SpeedTray.exe')
Write-Host "Installed to $install and started. Look for the icon in the tray (may be under the ^ overflow arrow)."
