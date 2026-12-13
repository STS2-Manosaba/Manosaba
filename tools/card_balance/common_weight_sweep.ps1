# Common-card weight sweep (sim only): for each character x weight, run full A10 runs with
# MANOSABA_SIM_COMMON_WEIGHTS=<Character>=<w>. Same seeds for every weight (paired comparison).
# Report: python tools/card_balance/common_weight_report.py <OutDir>
# Keep this file ASCII.
param(
    [string]$Characters = "HasumiLeia,HikamiMeruru,JogasakiNoah,KurobeNanoka,NatsumeAnan,NikaidoHiro,SaekiMiria,SakurabaEma,SawatariCoco,ShitoAlisa,TachibanaSherry",
    [string]$Weights = "1.0,0.6,0.4,0.25,0.1",
    [int]$Runs = 480,
    [int]$Seed = 15000,
    [int]$Parallel = 10,
    [string]$Tag = "common_weights_all"
)
$ErrorActionPreference = "Stop"
$sim = Resolve-Path (Join-Path $PSScriptRoot "..\HeadlessSim")
$out = Join-Path $PSScriptRoot "runs\$Tag"
New-Item -ItemType Directory -Force $out | Out-Null
Set-Location $sim
$bin = "bin/CW/net9.0"
dotnet build . -o $bin -v q -nologo | Out-Null

$jobs = @()
foreach ($c in $Characters.Split(",")) { foreach ($w in $Weights.Split(",")) { $jobs += ,@($c, $w) } }
$running = @()
foreach ($j in $jobs) {
    $c = $j[0]; $w = $j[1]
    $json = "$out\${c}_w$w.json"
    if (Test-Path $json) { continue }
    while (($running | Where-Object { -not $_.HasExited }).Count -ge $Parallel) { Start-Sleep -Seconds 5 }
    $cmd = "/c set MANOSABA_BIN=&& set `"MANOSABA_SIM_COMMON_WEIGHTS=$c=$w`"&& dotnet $bin/HeadlessSim.dll run $c --runs $Runs --seed $Seed --asc 10 --search 0 --policy output/policy.json --json `"$json`" > `"$out\${c}_w$w.log`" 2>&1"
    $running += Start-Process cmd -ArgumentList $cmd -WorkingDirectory $sim -NoNewWindow -PassThru
    "$(Get-Date -Format HH:mm:ss) start $c w=$w" | Out-File -Append "$out\progress.log" -Encoding ascii
}
$running | ForEach-Object { $_.WaitForExit() }
"$(Get-Date -Format HH:mm:ss) done" | Out-File -Append "$out\progress.log" -Encoding ascii
