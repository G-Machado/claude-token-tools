# Invoke a TokenChat button by its visible name (UIA InvokePattern). Temporary helper for the -28 check.
param([string]$Name, [string]$Help)
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$p = Get-Process TokenChat.App | Select-Object -First 1
$root = [System.Windows.Automation.AutomationElement]::RootElement
$win = $root.FindFirst([System.Windows.Automation.TreeScope]::Children,
    (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty, $p.Id)))
if (-not $win) { Write-Error "no TokenChat window"; exit 2 }
$cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, $Name)
$all = $win.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond)
if ($all.Count -eq 0) { Write-Error "no element named '$Name'"; exit 3 }
foreach ($e in $all) {
    if ($Help -and -not ($e.Current.HelpText -like "*$Help*")) { continue }
    $ip = $null
    if ($e.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref]$ip)) { $ip.Invoke(); "invoked $Name ($($e.Current.ControlType.ProgrammaticName))"; exit 0 }
    $tp = $null
    if ($e.TryGetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern, [ref]$tp)) { $tp.Toggle(); "toggled $Name -> $($tp.Current.ToggleState)"; exit 0 }
}
Write-Error "'$Name' found ($($all.Count)) but not invokable"; exit 4
