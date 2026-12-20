# wrap_watch.ps1 - every 5 min (Task Scheduler "ManagerWrapWatch", via wrap_watch.vbs).
# When the 5-hour window has <= 20 min left and quota unused, open a manager session on /wrap.
#   -DryRun   decide and log, launch nothing
# Fires once per window (state: tools/.wrap_watch.state = resetsAt epoch it fired for).
# Never types into a live session: if a manager window is already alive, it drops
# inbox/WRAP-REQUEST.md (the manager's /manager step 2 surfaces it) and logs.
param([switch]$DryRun, [int]$Minutes = 20, [int]$MaxUsed = 95)
$root  = Split-Path -Parent $PSScriptRoot
$log   = Join-Path $PSScriptRoot 'wrap_watch.log'
$state = Join-Path $PSScriptRoot '.wrap_watch.state'
function Log($m) { Add-Content -Path $log -Value ("{0}`t{1}" -f (Get-Date -Format 'yyyy-MM-dd HH:mm'), $m) }

if (Test-Path (Join-Path $PSScriptRoot 'wrap_watch.off')) { exit 0 }
$raw = & python -I (Join-Path $PSScriptRoot 'window.py') --json 2>&1
if ($LASTEXITCODE -ne 0) { Log "unknown`t$raw"; exit 0 }          # loud in the log, never a launch
$w = $raw | ConvertFrom-Json
if ($w.age_min -gt 25) { Log "stale`tage=$($w.age_min)m"; exit 0 }
if ($w.minutes_left -gt $Minutes -or $w.used_pct -ge $MaxUsed) { exit 0 }   # the common case: silent

$key = [string][math]::Round((Get-Date).AddMinutes($w.minutes_left).ToUniversalTime().Subtract([datetime]'1970-01-01').TotalMinutes / 10)
if ((Test-Path $state) -and ((Get-Content $state -Raw).Trim() -eq $key)) { exit 0 }

# live manager? (~/.claude/sessions/<pid>.json with our cwd and a running pid)
$live = Get-ChildItem (Join-Path $HOME '.claude\sessions\*.json') -ErrorAction SilentlyContinue | ForEach-Object {
  try { $s = Get-Content $_.FullName -Raw | ConvertFrom-Json } catch { return }
  if ($s.cwd -and ($s.cwd.TrimEnd('\') -ieq $root.TrimEnd('\')) -and (Get-Process -Id $s.pid -ErrorAction SilentlyContinue)) { $s }
} | Select-Object -First 1

$why = "left=$($w.minutes_left)m used=$($w.used_pct)% acct=$($w.account)"
if ($DryRun) { Log "dry-run`twould $(if ($live) {'request'} else {'launch'})`t$why"; exit 0 }
Set-Content -Path $state -Value $key -Encoding ascii
if ($live) {
  New-Item -ItemType Directory -Force (Join-Path $root 'inbox') | Out-Null
  Set-Content -Path (Join-Path $root 'inbox\WRAP-REQUEST.md') -Encoding utf8 -Value "Run /wrap now: $why ($(Get-Date -Format 'HH:mm'))"
  Log "request`tlive manager pid $($live.pid)`t$why"
} else {
  . (Join-Path $HOME '.claude\token-open.ps1')
  $err = Open-Unpark $root '/wrap' '' '' '' $false
  if ($err) { Log "FAIL`t$err`t$why" } else { Log "launch`t$why" }
}
