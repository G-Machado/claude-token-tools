# adb-wifi-install.ps1 - register the auto Wi-Fi adb watcher at logon.
#
#   .\adb-wifi-install.ps1             copy adb-wifi.ps1/.vbs to ~/.claude, register, start now
#   .\adb-wifi-install.ps1 -Status     task state + the watcher's last log lines
#   .\adb-wifi-install.ps1 -Uninstall  stop the watcher, unregister, delete the copies (config kept)
#   .\adb-wifi-install.ps1 -Uninstall -Purge   ... and delete ~/.claude/adb-wifi.json too
param([switch] $Uninstall, [switch] $Purge, [switch] $Status)

$ErrorActionPreference = 'Stop'
$TaskName = 'ClaudeAdbWifi'
$Dir  = Join-Path $HOME '.claude'
$Ps1  = Join-Path $Dir 'adb-wifi.ps1'
$Vbs  = Join-Path $Dir 'adb-wifi.vbs'
$PidF = Join-Path $Dir 'adb-wifi.pid'
$Log  = Join-Path $Dir 'adb-wifi.log'

function Stop-Watcher {
  if (-not (Test-Path $PidF)) { return }
  $id = [int](Get-Content $PidF -TotalCount 1)
  $p = Get-Process -Id $id -ErrorAction SilentlyContinue
  if ($p -and $p.ProcessName -eq 'powershell') { Stop-Process -Id $id -Force; Write-Host "stopped watcher pid $id" }
  Remove-Item $PidF -ErrorAction SilentlyContinue
}

if ($Status) {
  $t = Get-ScheduledTask -TaskName $TaskName -ErrorAction SilentlyContinue
  if ($t) { Write-Host ("task: {0} ({1})" -f $t.TaskName, $t.State) } else { Write-Host 'task: not registered' }
  if (Test-Path $Log) { Get-Content $Log -Tail 10 | ForEach-Object { Write-Host "  $_" } }
  return
}

if ($Uninstall) {
  Stop-Watcher
  Unregister-ScheduledTask -TaskName $TaskName -Confirm:$false -ErrorAction SilentlyContinue
  Remove-Item $Ps1, $Vbs -ErrorAction SilentlyContinue
  if ($Purge) { Remove-Item (Join-Path $Dir 'adb-wifi.json'), $Log -ErrorAction SilentlyContinue }
  Write-Host "removed $TaskName"
  return
}

Copy-Item (Join-Path $PSScriptRoot 'adb-wifi.ps1') $Ps1 -Force
Copy-Item (Join-Path $PSScriptRoot 'adb-wifi.vbs') $Vbs -Force

$action   = New-ScheduledTaskAction -Execute 'wscript.exe' -Argument ('"{0}"' -f $Vbs)
$trigger  = New-ScheduledTaskTrigger -AtLogOn -User "$env:USERDOMAIN\$env:USERNAME"
$settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries `
              -MultipleInstances IgnoreNew -ExecutionTimeLimit ([TimeSpan]::Zero) -Hidden
Register-ScheduledTask -TaskName $TaskName -Action $action -Trigger $trigger -Settings $settings `
  -Description 'Switches listed Android devices to Wi-Fi adb when they appear over USB (adb-wifi.ps1)' `
  -Force | Out-Null

Stop-Watcher
Start-ScheduledTask -TaskName $TaskName
Write-Host "registered $TaskName (at logon) and started it"
Write-Host "  status   : .\adb-wifi-install.ps1 -Status"
Write-Host "  devices  : powershell -File ~\.claude\adb-wifi.ps1 -List   (-Enable/-Disable <name>)"
Write-Host "  uninstall: .\adb-wifi-install.ps1 -Uninstall"
