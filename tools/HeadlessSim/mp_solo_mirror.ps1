# Baseline for team clear rates: each mod character solo (1 player) and mirror pair (same character x2), same seeds as mp_pairs.ps1. Keep this file ASCII.
# Usage: mp_solo_mirror.ps1 -Bin NK -Runs 20 -Seed 300 -Tag mpp_a1
param([string]$Bin = "NK", [int]$Runs = 20, [int]$Seed = 300, [string]$Tag = "mpp_a1", [int]$Par = 6, [string]$Policy = "policy.json", [string]$Extra = "")
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$out = Join-Path $here "output"
$dll = Join-Path $here "bin/$Bin/net9.0/HeadlessSim.dll"
$d = Join-Path $out $Tag; New-Item -ItemType Directory -Force $d | Out-Null
$chars = "HasumiLeia,HikamiMeruru,HoshoMago,JogasakiNoah,KurobeNanoka,NatsumeAnan,NikaidoHiro,SaekiMiria,SakurabaEma,SawatariCoco,ShitoAlisa,TachibanaSherry,TonoHanna".Split(",")
$jobs = @()
foreach ($c in $chars) { $jobs += ,@("solo_$c", $c) }
foreach ($c in $chars) { $jobs += ,@("$c+$c", "$c,$c") }
$procs = @()
foreach ($j in $jobs) {
    $name = $j[0]
    if (Test-Path "$d\$name.json") { continue }
    while (($procs | Where-Object { -not $_.HasExited }).Count -ge $Par) { Start-Sleep 5 }
    $cmd = "`"$dll`" mprun $($j[1]) --runs $Runs --seed $Seed --asc 10 --policy `"$(Join-Path $out $Policy)`" --json `"$d\$name.json`" $Extra"
    $p = Start-Process dotnet -ArgumentList $cmd -NoNewWindow -PassThru -WorkingDirectory $out -RedirectStandardOutput "$d\$name.log" -RedirectStandardError "$d\$name.err"
    try { $p.PriorityClass = 'Idle' } catch {}
    $procs += $p
}
while (($procs | Where-Object { -not $_.HasExited }).Count -gt 0) { Start-Sleep 5 }
Write-Host "$(Get-Date -Format HH:mm:ss) done solo_mirror $Tag"
