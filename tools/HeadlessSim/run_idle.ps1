# Run pick_ab.ps1 at Idle priority (children inherit). Keep this file ASCII.
param([string]$ArgLine)
$p = Start-Process powershell -ArgumentList "-NoProfile -File pick_ab.ps1 $ArgLine" -NoNewWindow -PassThru -WorkingDirectory $PSScriptRoot
$p.PriorityClass = 'Idle'
$p.WaitForExit()
