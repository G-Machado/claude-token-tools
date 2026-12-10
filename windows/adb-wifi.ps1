# adb-wifi.ps1 - when a listed Android device (Quest, phone) shows up over USB, switch it to
# Wi-Fi adb (tcpip 5555) and connect, so the cable can come out. tcpip mode lasts until the
# device reboots, which is exactly when it needs redoing: plug in once after each reboot.
#
# Uses the Unity adb only (mixed adb versions kill each other's server and break Unity builds).
# Never runs kill-server, always -s <id>, never touches serials that are not in the config.
#
#   adb-wifi.ps1                 watch forever (what the logon task runs; single instance)
#   adb-wifi.ps1 -Once           one pass, printed, then exit (hand test)
#   adb-wifi.ps1 -List           devices in the config and what adb sees now
#   adb-wifi.ps1 -Enable <serial|name>  /  -Disable <serial|name>
#
# Config ~/.claude/adb-wifi.json: [ { serial, name, enabled, lastIp } ]. Log ~/.claude/adb-wifi.log
# (fresh each time the watcher starts). Installed by adb-wifi-install.ps1.
param(
  [switch] $Once,
  [switch] $List,
  [string] $Enable,
  [string] $Disable,
  [int]    $Every = 10
)

$ErrorActionPreference = 'Continue'
$Adb    = 'C:\Program Files\Unity\Hub\Editor\6000.0.58f2\Editor\Data\PlaybackEngines\AndroidPlayer\SDK\platform-tools\adb.exe'
$Conf   = Join-Path $HOME '.claude\adb-wifi.json'
$Log    = Join-Path $HOME '.claude\adb-wifi.log'
$PidF   = Join-Path $HOME '.claude\adb-wifi.pid'
$Port   = 5555
$Seed   = @(
  [pscustomobject]@{ serial = '2G0YC1ZF8N03GH'; name = 'Quest 3'; enabled = $true; lastIp = '' },
  [pscustomobject]@{ serial = 'RQCX704RLCW';    name = 'A55';     enabled = $true; lastIp = '' }
)

function Say([string] $m) {
  $line = '{0} {1}' -f (Get-Date -Format 'MM-dd HH:mm:ss'), $m
  Add-Content -Path $Log -Value $line -Encoding UTF8
  if ($Once -or $List) { Write-Host $line }
}

function Load-Conf {
  if (-not (Test-Path $Conf)) { Save-Conf $Seed; return $Seed }
  $raw = Get-Content $Conf -Raw -Encoding UTF8 | ConvertFrom-Json
  return @($raw)
}
function Save-Conf($devs) { ConvertTo-Json @($devs) -Depth 3 | Set-Content -Path $Conf -Encoding UTF8 }

# stdout and stderr together, through cmd so PowerShell 5.1 does not wrap stderr lines as errors
function Adb([string] $argline) {
  $out = cmd /c "`"$Adb`" $argline 2>&1"
  return (@($out) -join "`n").Trim()
}

# id -> state, for every row of `adb devices`
function Rows {
  $map = @{}
  foreach ($l in (Adb 'devices') -split "`n") {
    if ($l -match '^(\S+)\s+(device|unauthorized|offline|no permissions.*|authorizing|recovery|sideload)\s*$') { $map[$Matches[1]] = $Matches[2] }
  }
  return $map
}

function Toast([string] $title, [string] $body) {
  Say "toast: $title - $body"
  if ($Once -or $List) { return }
  try {
    [void][Windows.UI.Notifications.ToastNotificationManager, Windows.UI.Notifications, ContentType = WindowsRuntime]
    [void][Windows.Data.Xml.Dom.XmlDocument, Windows.Data.Xml.Dom.XmlDocument, ContentType = WindowsRuntime]
    $x = New-Object Windows.Data.Xml.Dom.XmlDocument
    $t = [System.Security.SecurityElement]::Escape($title); $b = [System.Security.SecurityElement]::Escape($body)
    $x.LoadXml("<toast><visual><binding template='ToastGeneric'><text>$t</text><text>$b</text></binding></visual></toast>")
    $app = '{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}\WindowsPowerShell\v1.0\powershell.exe'
    [Windows.UI.Notifications.ToastNotificationManager]::CreateToastNotifier($app).Show([Windows.UI.Notifications.ToastNotification]::new($x))
  } catch {
    try {
      Add-Type -AssemblyName System.Windows.Forms, System.Drawing
      $n = New-Object System.Windows.Forms.NotifyIcon
      $n.Icon = [System.Drawing.SystemIcons]::Information; $n.Visible = $true
      $n.ShowBalloonTip(8000, $title, $body, 'Info'); Start-Sleep -Seconds 9; $n.Dispose()
    } catch { Say "toast failed: $($_.Exception.Message)" }
  }
}

function Find($devs, [string] $key) { $devs | Where-Object { $_.serial -eq $key -or $_.name -eq $key } | Select-Object -First 1 }

$script:backoff = @{}   # serial -> earliest next attempt
$script:pass = 0

function Wifi-Ip([string] $serial) {
  $o = Adb "-s $serial shell ip -f inet addr show wlan0"
  if ($o -match 'inet (\d+\.\d+\.\d+\.\d+)/') { return $Matches[1] }
  return $null
}

function Switch-Device($d, $rows) {
  $s = $d.serial
  if ($rows[$s] -eq 'unauthorized') { Toast "$($d.name): allow USB debugging" "Accept the USB debugging prompt on the $($d.name), then replug if nothing happens."; return $false }
  if ($rows[$s] -ne 'device') { Say "$s state '$($rows[$s])', waiting"; return $true }
  $ip = Wifi-Ip $s
  if (-not $ip) { Toast "$($d.name) is not on Wi-Fi" "No wlan0 address; connect it to Wi-Fi and it will switch on the next pass."; return $false }
  Say "$s usb, wlan0 $ip -> tcpip $Port"
  Say ("tcpip: " + (Adb "-s $s tcpip $Port"))
  # adbd restarts in tcpip mode; give it a moment before connecting
  for ($i = 0; $i -lt 8; $i++) { Start-Sleep -Seconds 1; if ((Rows)[$s] -eq 'device') { break } }
  Start-Sleep -Seconds 1
  $id = "${ip}:$Port"
  Say ("connect: " + (Adb "connect $id"))
  for ($i = 0; $i -lt 5; $i++) { if ((Rows)[$id] -eq 'device') { break }; Start-Sleep -Seconds 1 }
  if ((Rows)[$id] -ne 'device') { Toast "$($d.name): Wi-Fi adb failed" "adb connect $id did not come up. Same network as the PC?"; return $false }
  $d.lastIp = $ip
  Toast "$($d.name) on Wi-Fi adb" "$id - the cable can come out."
  return $true
}

function Pass {
  $script:pass++
  $devs = Load-Conf
  $rows = Rows
  $changed = $false
  foreach ($d in $devs) {
    if (-not $d.enabled) { continue }
    $s = $d.serial
    $wifiUp = @($rows.Keys | Where-Object { $_ -match ":$Port$" -and $rows[$_] -eq 'device' -and $_ -eq "$($d.lastIp):$Port" }).Count -gt 0
    if ($rows.ContainsKey($s) -and -not $wifiUp) {
      if ($script:backoff[$s] -and (Get-Date) -lt $script:backoff[$s]) { continue }
      $before = $d.lastIp
      $ok = Switch-Device $d $rows
      if (-not $ok) { $script:backoff[$s] = (Get-Date).AddMinutes(5) } else { $script:backoff.Remove($s) }
      if ($d.lastIp -ne $before) { $changed = $true }
    }
    elseif (-not $rows.ContainsKey($s) -and $d.lastIp -and -not $wifiUp -and ($Once -or $script:pass % 6 -eq 1)) {
      # no cable, no Wi-Fi row: the PC rebooted or the device slept; tcpip may still be on (about once a minute)
      $id = "$($d.lastIp):$Port"
      if ($rows[$id] -eq 'offline') { [void](Adb "disconnect $id") }
      $o = Adb "connect $id"
      if ((Rows)[$id] -eq 'device') { Say "$s reconnected at $id" }
      elseif ($Once) { Say "$s not reachable at $id ($o)" }
    }
  }
  if ($changed) { Save-Conf $devs }
}

# ---- entry points ----
if (-not (Test-Path $Adb)) { Write-Host "Unity adb not found: $Adb"; exit 1 }

if ($Enable -or $Disable) {
  $devs = Load-Conf; $key = if ($Enable) { $Enable } else { $Disable }
  $d = Find $devs $key
  if (-not $d) { Write-Host "no device '$key' in $Conf"; exit 1 }
  $d.enabled = [bool]$Enable; Save-Conf $devs
  Write-Host ("{0} ({1}) {2}" -f $d.name, $d.serial, $(if ($Enable) { 'enabled' } else { 'disabled' })); exit 0
}

if ($List) {
  $rows = Rows
  foreach ($d in Load-Conf) {
    $w = if ($d.lastIp) { "$($d.lastIp):$Port = $($rows["$($d.lastIp):$Port"])" } else { 'no ip yet' }
    Write-Host ("{0,-8} {1,-15} {2,-8} usb={3,-12} wifi {4}" -f $d.name, $d.serial, $(if ($d.enabled) { 'on' } else { 'off' }), $rows[$d.serial], $w)
  }
  exit 0
}

if ($Once) { Say "one pass"; Pass; exit 0 }

$created = $false
$mutex = New-Object System.Threading.Mutex($true, 'Local\ClaudeAdbWifi', [ref]$created)
if (-not $created) { exit 0 }
Set-Content -Path $Log -Value ('{0} watcher start pid {1}, every {2}s' -f (Get-Date -Format 'MM-dd HH:mm:ss'), $PID, $Every) -Encoding UTF8
Set-Content -Path $PidF -Value $PID
[void](Load-Conf)
while ($true) {
  try { Pass } catch { Say "pass error: $($_.Exception.Message)" }
  Start-Sleep -Seconds $Every
}
