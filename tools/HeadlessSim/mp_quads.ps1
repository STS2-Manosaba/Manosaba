# 4-player team clear rates: balanced team list from mp_quads.py, full A10 runs per team (idle priority).
# Skips teams with a finished json (resume). Keep this file ASCII.
# Usage: mp_quads.ps1 -Bin MP4 -Blocks 6 -Runs 20 -Seed 400 -Tag mpq_a1
param([string]$Bin = "MP4", [int]$Blocks = 6, [int]$Runs = 20, [int]$Seed = 400, [string]$Tag = "mpq_a1",
      [int]$Par = 0, [string]$Policy = "policy.json", [string]$Extra = "")
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
if ($Par -le 0) { $Par = [Math]::Max(2, [Environment]::ProcessorCount - 1) }
$out = Join-Path $here "output\$Tag"
New-Item -ItemType Directory -Force $out | Out-Null
$list = Join-Path $out "teams.txt"
if (-not (Test-Path $list)) { python (Join-Path $here "mp_quads.py") $Blocks $list }
$dll = Join-Path $here "bin/$Bin/net9.0/HeadlessSim.dll"
$procs = @()
foreach ($t in (Get-Content $list)) {
    if (-not $t) { continue }
    $name = ($t.Split(",") | ForEach-Object { $_.Substring(0, 4) }) -join "_"
    if (Test-Path "$out\$name.json") { continue }
    while (($procs | Where-Object { -not $_.HasExited }).Count -ge $Par) { Start-Sleep 2 }
    $cmd = "`"$dll`" mprun $t --runs $Runs --seed $Seed --asc 10 --search 0 --policy `"$(Join-Path $here "output\$Policy")`" --json `"$out\$name.json`" $Extra"
    $p = Start-Process dotnet -ArgumentList $cmd -NoNewWindow -PassThru -WorkingDirectory $here -RedirectStandardOutput "$out\$name.log" -RedirectStandardError "$out\$name.err"
    try { $p.PriorityClass = 'Idle' } catch {}
    $procs += $p
}
$procs | ForEach-Object { $_.WaitForExit() }
"$(Get-Date -Format HH:mm:ss) done $Tag"
