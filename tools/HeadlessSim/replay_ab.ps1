# Replay a player's recorded fights (replay_extract.py spec) under several policies and print a side-by-side table.
# Usage: powershell -File replay_ab.ps1 -Bin ST -Spec output/replay_meruru.json -Policies "policy,mer_both,mer_v2" -Runs 10 [-Floors 6,9,17]
param(
    [string]$Bin = "ST",
    [string]$Spec = "output/replay_meruru.json",
    [string]$Policies = "policy",
    [int]$Runs = 10,
    [int]$Seed = 1,
    [string]$Floors = "",
    [string]$Tag = "replay"
)
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
if (-not $env:MANOSABA_BIN) { $env:MANOSABA_BIN = Join-Path $here "bin\modsnap_NM" }
$dll = Join-Path $here "bin/$Bin/net9.0/HeadlessSim.dll"
$procs = @()
foreach ($p in $Policies.Split(",")) {
    $fl = if ($Floors) { "--floors $Floors" } else { "" }
    $a = "`"$dll`" replay x --spec `"$Spec`" --runs $Runs --seed $Seed $fl --policy `"$here/output/$p.json`""
    $out = Join-Path $here "output/${Tag}_$p.log"
    $pr = Start-Process dotnet -ArgumentList $a -NoNewWindow -PassThru -RedirectStandardOutput $out -RedirectStandardError "$out.err"
    try { $pr.PriorityClass = 'Idle' } catch {}
    $procs += $pr
}
$procs | ForEach-Object { $_.WaitForExit() }
python (Join-Path $here "replay_table.py") $Tag $Policies
