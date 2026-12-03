# Card balance check: compare a CANDIDATE against a BASELINE for one character, with pick-value re-valuation.
#
#   candidate = current Manosaba build (+ optional sim-only -Variant / -Override)
#   baseline  = -Baseline <name> (snapshot.ps1 copy of the pre-change dll), or the current build without the variant
#
# Each side, for -Iters rounds:
#   1) starter-deck gauntlet of the whole character pool  -> new pick values for that character (revalue_char.py)
#   2) full A10 runs using those pick values               -> act-1 clear rate, win rate, score
# Round 1 also runs the basic-card gauntlet (+1/-1 copy of every starter card).
# Then report.py writes report.md / report.json in the run folder.
#
# Usage examples (from repo root):
#   powershell -File tools/card_balance/check.ps1 -Character TonoHanna -Cards Suspicion,Thrifty -Baseline before_hanna
#   powershell -File tools/card_balance/check.ps1 -Character TonoHanna -Cards AngelsDice -Variant angel_energy -Quick
# Keep this file ASCII (Windows PowerShell 5.1 reads BOM-less UTF-8 as ANSI).
param(
    [Parameter(Mandatory = $true)][string]$Character,
    [string]$Cards = "",
    [string]$Baseline = "",
    [string]$Variant = "",
    [string]$Override = "",
    [string]$Tag = "",
    [switch]$Quick,
    [int]$Iters = 2,
    [int]$Runs = 240,
    [int]$GSeeds = 10,
    [int]$BSeeds = 20,
    [int]$Seed = 15000
)
$ErrorActionPreference = "Stop"
$sim = Resolve-Path (Join-Path $PSScriptRoot "..\HeadlessSim")
Set-Location $sim
if ($Quick) { $Iters = 1; $Runs = 120; $GSeeds = 6 }
if (-not $Baseline -and -not $Variant -and -not $Override) { throw "Need -Baseline (pre-change snapshot) or a sim-only -Variant/-Override to compare." }
if (-not $Tag) { $Tag = "$Character-$(Get-Date -Format MMdd-HHmm)" }
$run = Join-Path $PSScriptRoot "runs\$Tag"
New-Item -ItemType Directory -Force $run | Out-Null
function Log($m) { "$(Get-Date -Format HH:mm:ss) $m" | Tee-Object -FilePath "$run\progress.log" -Append }

# own HeadlessSim build so running sims elsewhere do not lock it
$bin = "bin/CB/net9.0"
Log "build HeadlessSim -> $bin"
dotnet build . -o $bin 2>&1 | Select-String " error |Build succeeded" | ForEach-Object { Log $_.Line }
$dll = "$bin/HeadlessSim.dll"

# starter-deck gauntlets start every relic fresh; characters whose cards scale with run-long state get a typical
# early-run value instead (Coco: ~7 fans; A/B 2026-12-04 +0.87+-0.75, kept because it is closer to real play)
$startState = @{ "SawatariCoco" = "--relic-state `"LiveStreamingEquipment|TotalFanCount=7`"" }
$gArgs = if ($startState.ContainsKey($Character)) { $startState[$Character] } else { "" }
$candArgs = ""
if ($Variant) { $candArgs += " --card-var $Variant" }
if ($Override) { $candArgs += " --var-override `"$Override`"" }
$sides = [ordered]@{ "cand" = $candArgs; "base" = "" }
$baseBin = ""
if ($Baseline) {
    $baseBin = Join-Path $PSScriptRoot "baselines\$Baseline"
    if (-not (Test-Path "$baseBin\Manosaba.dll")) { throw "baseline not found: $baseBin (run snapshot.ps1 first)" }
}
@{ character = $Character; cards = $Cards; baseline = $Baseline; variant = $Variant; override = $Override; iters = $Iters; runs = $Runs; gseeds = $GSeeds; seed = $Seed } |
    ConvertTo-Json | Out-File "$run\config.json" -Encoding ascii

function Start-Sim($side, $argline, $log) {
    # cmd sets MANOSABA_BIN per process (baseline side only) and redirects output to the log file
    $envset = if ($side -eq "base" -and $baseBin) { "set `"MANOSABA_BIN=$baseBin`"&& " } else { "set MANOSABA_BIN=&& " }
    $cmd = "/c $envset dotnet $dll $argline > `"$log`" 2>&1"
    return Start-Process cmd -ArgumentList $cmd -WorkingDirectory $sim -NoNewWindow -PassThru
}

for ($it = 1; $it -le $Iters; $it++) {
    Log "iter $it : pool gauntlet ($GSeeds seeds x 3 shards per side)"
    $p = @()
    foreach ($side in $sides.Keys) {
        $sv = if ($it -eq 1) { "" } else { "--sim-values `"$run\values_${side}_$($it - 1).json`"" }
        for ($s = 0; $s -lt 3; $s++) {
            $p += Start-Sim $side "gauntlet $Character --runs $GSeeds --shard $s/3 --base-filter zzz --base-count 0 --ctx-tag cb_$Tag-$side-$it --asc 10 --search 0 --policy output/policy.json $gArgs $($sides[$side]) $sv" "$run\g_${side}_${it}_$s.log"
        }
        if ($it -eq 1) {
            $p += Start-Sim $side "gauntlet $Character --runs $BSeeds --basic --ctx-tag cb_$Tag-$side --asc 10 --search 0 --policy output/policy.json $gArgs $($sides[$side])" "$run\b_$side.log"
        }
    }
    $p | ForEach-Object { $_.WaitForExit() }
    Get-ChildItem output -Filter "ctxgauntlet_cb_$Tag-*" | Move-Item -Destination $run -Force
    Get-ChildItem output -Filter "vgauntlet_cb_$Tag-*" | Move-Item -Destination $run -Force
    Log "iter $it : re-value picks"
    foreach ($side in $sides.Keys) {
        python revalue_char.py $Character "$run\ctxgauntlet_cb_$Tag-$side-${it}0_${Character}_*of3.csv" "$run\values_${side}_$it.json" | Out-File -Append "$run\values.log" -Encoding utf8
    }
    Log "iter $it : full runs ($Runs per side)"
    New-Item -ItemType Directory -Force "$run\it$it" | Out-Null
    $p = @()
    foreach ($side in $sides.Keys) {
        $p += Start-Sim $side "run $Character --runs $Runs --seed $Seed --asc 10 --search 0 --policy output/policy.json $($sides[$side]) --sim-values `"$run\values_${side}_$it.json`" --json `"$run\it$it\$side.json`"" "$run\r_${side}_$it.log"
    }
    $p | ForEach-Object { $_.WaitForExit() }
}
Log "report"
python (Join-Path $PSScriptRoot "report.py") $run | Tee-Object -FilePath "$run\report.txt"
Log "done -> $run\report.md"
