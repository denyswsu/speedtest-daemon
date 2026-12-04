# One-time setup (asks for admin once): registers a scheduled task that restarts the
# given network adapter. SpeedTray runs unelevated and triggers this task when the
# Ethernet link drops below the expected speed (e.g. 1 Gbps -> 100 Mbps).
#
# Usage:
#   powershell -ExecutionPolicy Bypass -File setup-link-reset.ps1                 # adapter "Ethernet"
#   powershell -ExecutionPolicy Bypass -File setup-link-reset.ps1 -Adapter "Ethernet 2"
#   powershell -ExecutionPolicy Bypass -File setup-link-reset.ps1 -Remove
param(
    [string]$Adapter = 'Ethernet',
    [switch]$Remove
)
$ErrorActionPreference = 'Stop'
$taskPath = '\SpeedTray\'
$taskName = 'ResetEthernet'

$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole(
    [Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $isAdmin) {
    # Re-launch elevated (single UAC prompt) with the same arguments.
    $argList = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$PSCommandPath`"", '-Adapter', "`"$Adapter`"")
    if ($Remove) { $argList += '-Remove' }
    $p = Start-Process powershell.exe -Verb RunAs -ArgumentList $argList -Wait -PassThru
    exit $p.ExitCode
}

try {
    if ($Remove) {
        Unregister-ScheduledTask -TaskPath $taskPath -TaskName $taskName -Confirm:$false -ErrorAction SilentlyContinue
        Write-Host "Removed scheduled task $taskPath$taskName."
    }
    else {
        # The adapter name is baked into the task's command line, so only allow plain names
        # (no quotes or shell metacharacters) and require that the adapter really exists.
        if ($Adapter -notmatch '^[\w\s\-\.\(\)#]+$') { throw "Adapter name '$Adapter' contains unsupported characters." }
        $nic = Get-NetAdapter -Name $Adapter -ErrorAction SilentlyContinue
        if (-not $nic) { throw "No network adapter named '$Adapter'. Available: $((Get-NetAdapter).Name -join ', ')" }

        # The command is inline (not a script file) on purpose: a script in a user-writable
        # folder could be edited by any process to run as admin.
        $cmd = "Restart-NetAdapter -Name '$Adapter' -Confirm:`$false"
        $action = New-ScheduledTaskAction -Execute 'powershell.exe' `
            -Argument "-NoProfile -NonInteractive -WindowStyle Hidden -Command `"$cmd`""
        # S4U = runs in the background without a window; Highest = elevated, so no UAC prompt each time.
        $principal = New-ScheduledTaskPrincipal -UserId "$env:USERDOMAIN\$env:USERNAME" -LogonType S4U -RunLevel Highest
        $settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries `
            -ExecutionTimeLimit (New-TimeSpan -Minutes 2) -MultipleInstances IgnoreNew
        Register-ScheduledTask -TaskPath $taskPath -TaskName $taskName -Action $action -Principal $principal `
            -Settings $settings -Description "SpeedTray: restart network adapter '$Adapter' to renegotiate link speed" `
            -Force | Out-Null
        Write-Host "Registered scheduled task $taskPath$taskName for adapter '$Adapter' ($($nic.InterfaceDescription))."
    }
}
catch {
    Write-Host "ERROR: $_" -ForegroundColor Red
    Read-Host 'Press Enter to close'
    exit 1
}
Start-Sleep -Seconds 3
