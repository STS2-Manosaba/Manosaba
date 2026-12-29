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
# The bot picks cards by output/pick_run_values.json (value of a card measured in full runs, tools/card_values). For a changed card that
# table still holds the value from BEFORE the change, so both sides play with a copy without the changed cards (changed_cards.py finds them
# from the snapshot's commit, plus -Cards); their re-valued pick value from step 1 counts instead.
#
# First of all bot_check.py lets the bot play the cards for a few minutes. Cards that it does not seem to understand stop the script
# (exit code 3, "STOPPED" in progress.log, reasons in bot_check.md) before the long part; -SkipBotCheck goes on anyway.
# -Apply: continue with apply.ps1 without asking when the result is inconspicuous (report.json "auto"); only with the developer's consent.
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
    [int]$Seed = 15000,
    [string]$GExtra = "",
    [int]$Shards = 0,
    [string]$CandPolicy = "",
    [switch]$SkipBotCheck,
    [switch]$Apply
)
$ErrorActionPreference = "Stop"
# Python prints Chinese: without this it crashes on a console that is not UTF-8 (Japanese, Korean, ... Windows)
$env:PYTHONUTF8 = "1"
[Console]::OutputEncoding = [Text.Encoding]::UTF8
# long runs must not slow the computer down: everything started from here inherits the Idle priority
try { (Get-Process -Id $PID).PriorityClass = 'Idle' } catch {}
$sim = Resolve-Path (Join-Path $PSScriptRoot "..\HeadlessSim")
Set-Location $sim
if ($Quick) { $Iters = 1; $Runs = 120; $GSeeds = 6 }
if (-not $Baseline -and -not $Variant -and -not $Override -and -not $CandPolicy) { throw "Need -Baseline (pre-change snapshot) or a sim-only -Variant/-Override to compare." }
if ($Apply -and ($Variant -or $Override -or $CandPolicy -or -not $Cards)) { throw "-Apply needs -Cards and works only for changes that are in the game code (no -Variant, -Override, -CandPolicy)" }
if (-not $Tag) { $Tag = "$Character-$(Get-Date -Format MMdd-HHmm)" }
$run = Join-Path $PSScriptRoot "runs\$Tag"
New-Item -ItemType Directory -Force $run | Out-Null
# Windows can refuse WaitForExit ("Access is denied") when a process ends at that very moment: then wait by its id
function Wait-All($ps) { foreach ($x in $ps) { try { $x.WaitForExit() } catch { Wait-Process -Id $x.Id -ErrorAction SilentlyContinue } } }
function Log($m) { $t = "$(Get-Date -Format HH:mm:ss) $m"; $t; [IO.File]::AppendAllText("$run\progress.log", "$t`r`n") }   # UTF-8
trap { Log "FAILED: $_"; exit 1 }   # so that a waiting agent sees it in the log

# own HeadlessSim build so running sims elsewhere do not lock it
$bin = "bin/CB/net9.0"
Log "build HeadlessSim -> $bin"
dotnet build . -o $bin -nologo | Select-String " error " | ForEach-Object { Log $_.Line }
if ($LASTEXITCODE -ne 0) { throw "HeadlessSim did not build" }
$dll = "$bin/HeadlessSim.dll"
# shards per side scale with the cores (2 sides run at once; every run is deterministic per seed/card, so the split changes no result)
if ($Shards -le 0) { $Shards = [Math]::Max(3, [Math]::Floor([Environment]::ProcessorCount / 2) - 1) }

# starter-deck gauntlets start every relic fresh; characters whose cards scale with run-long state get a typical
# early-run value instead (Coco: ~7 fans; A/B 2026-12-04 +0.87+-0.75, kept because it is closer to real play)
$startState = @{ "SawatariCoco" = "--relic-state `"LiveStreamingEquipment|TotalFanCount=7`"" }
$gArgs = if ($startState.ContainsKey($Character)) { $startState[$Character] } else { "" }
$candArgs = ""
if ($Variant) { $candArgs += " --card-var $Variant" }
if ($Override) { $candArgs += " --var-override `"$Override`"" }
$sides = [ordered]@{ "cand" = $candArgs; "base" = "" }
# -GExtra: extra gauntlet-only args for the candidate side (e.g. --loss-depth A/B of the scoring method)
$gx = @{ "cand" = $GExtra; "base" = "" }
# -CandPolicy: bot policy file (relative to HeadlessSim) for the candidate side only, to A/B a play-rule change with re-valued picks
$pol = @{ "cand" = $(if ($CandPolicy) { $CandPolicy } else { "output/policy.json" }); "base" = "output/policy.json" }
$baseBin = ""
if ($Baseline) {
    $baseBin = Join-Path $PSScriptRoot "baselines\$Baseline"
    if (-not (Test-Path "$baseBin\Manosaba.dll")) { throw "baseline not found: $baseBin (run snapshot.ps1 first)" }
}
if ((Test-Path "$run\config.json") -and (Test-Path "$sim\output\explore_check_$Tag")) {
    $old = Get-Content "$run\config.json" -Raw | ConvertFrom-Json
    if ($old.dll -ne (Get-FileHash (Join-Path $PSScriptRoot "..\..\Manosaba\.godot\mono\temp\bin\Debug\Manosaba.dll")).Hash -or $old.cards -ne $Cards -or $old.variant -ne $Variant -or $old.override -ne $Override) { throw "Tag $Tag belongs to another build of the mod or other cards: use a new -Tag" }
    Log "same tag as before: the random-pick runs of the first check are continued"
}
$dllHash = (Get-FileHash (Join-Path $PSScriptRoot "..\..\Manosaba\.godot\mono\temp\bin\Debug\Manosaba.dll")).Hash
@{ dll = $dllHash; character = $Character; cards = $Cards; baseline = $Baseline; variant = $Variant; override = $Override; iters = $Iters; runs = $Runs; gseeds = $GSeeds; seed = $Seed } |
    ConvertTo-Json | Out-File "$run\config.json" -Encoding ascii

# changed cards: their measured value is out of date -> both sides use a pick table without them
$found = python (Join-Path $PSScriptRoot "changed_cards.py") --character $Character --baseline "$Baseline" --cards "$Cards" --table "$run\table.json"
if ($LASTEXITCODE -ne 0) { throw "changed_cards.py failed: $found" }
$found | ForEach-Object { Log $_ }
$tab = "--pick-run-values `"$run\table.json`""

if ($Cards -and -not $SkipBotCheck) {
    Log "does the bot know how to play $Cards ? (about 5 minutes)"
    $bx = $candArgs.Replace('"', '').Trim()
    $o = python (Join-Path $PSScriptRoot "bot_check.py") --character $Character --cards "$Cards" --out "$run" --bin "$bin" "--extra=$bx"
    $rc = $LASTEXITCODE
    $o | ForEach-Object { Log $_ }
    if ($rc -eq 3) { Log "STOPPED before the long simulations -> $run\bot_check.md"; exit 3 }
    if ($rc -ne 0) { throw "bot_check.py failed" }
}

function Start-Sim($side, $argline, $log) {
    # cmd sets MANOSABA_BIN per process (baseline side only) and redirects output to the log file
    $envset = if ($side -eq "base" -and $baseBin) { "set `"MANOSABA_BIN=$baseBin`"&& " } else { "set MANOSABA_BIN=&& " }
    $cmd = "/c $envset dotnet $dll $argline > `"$log`" 2>&1"
    return Start-Process cmd -ArgumentList $cmd -WorkingDirectory $sim -NoNewWindow -PassThru
}

for ($it = 1; $it -le $Iters; $it++) {
    Log "iter $it : pool gauntlet ($GSeeds seeds x $Shards shards per side), 5 to 17 minutes without further messages"
    $p = @()
    foreach ($side in $sides.Keys) {
        $sv = if ($it -eq 1) { "" } else { "--sim-values `"$run\values_${side}_$($it - 1).json`"" }
        for ($s = 0; $s -lt $Shards; $s++) {
            $p += Start-Sim $side "gauntlet $Character --runs $GSeeds --shard $s/$Shards --base-filter zzz --base-count 0 --ctx-tag cb_$Tag-$side-$it --asc 10 --search 0 --policy $($pol[$side]) $gArgs $($sides[$side]) $($gx[$side]) $sv" "$run\g_${side}_${it}_$s.log"
        }
        if ($it -eq 1) {
            for ($s = 0; $s -lt 5; $s++) { $p += Start-Sim $side "gauntlet $Character --runs $BSeeds --basic --shard $s/5 --ctx-tag cb_$Tag-$side --asc 10 --search 0 --policy $($pol[$side]) $gArgs $($sides[$side]) $($gx[$side])" "$run\b_${side}_$s.log" }
        }
    }
    Wait-All $p
    Get-ChildItem output -Filter "ctxgauntlet_cb_$Tag-*" | Move-Item -Destination $run -Force
    Get-ChildItem output -Filter "vgauntlet_cb_$Tag-*" | Move-Item -Destination $run -Force
    Log "iter $it : re-value picks"
    foreach ($side in $sides.Keys) {
        python revalue_char.py $Character "$run\ctxgauntlet_cb_$Tag-$side-${it}0_${Character}_*of$Shards.csv" "$run\values_${side}_$it.json" | Out-File -Append "$run\values.log" -Encoding utf8
    }
    Log "iter $it : full runs ($Runs per side)"
    New-Item -ItemType Directory -Force "$run\it$it" | Out-Null
    $p = @()
    foreach ($side in $sides.Keys) {
        # consecutive seed blocks per shard, merged back in seed order below
        $per = [Math]::Ceiling($Runs / $Shards)
        for ($s = 0; $s -lt $Shards; $s++) {
            $n = [Math]::Min($per, $Runs - $s * $per)
            if ($n -le 0) { break }
            $p += Start-Sim $side "run $Character --runs $n --seed $($Seed + $s * $per) --asc 10 --search 0 --policy $($pol[$side]) $($sides[$side]) $tab --sim-values `"$run\values_${side}_$it.json`" --json `"$run\it$it\${side}_$s.json`"" "$run\r_${side}_${it}_$s.log"
        }
    }
    Wait-All $p
    foreach ($side in $sides.Keys) { python (Join-Path $PSScriptRoot "merge_runs.py") "$run\it$it\$side.json" "$run\it$it\${side}_*.json" }
}
# run-level strength of the changed cards, measured like the main score of the web page (tools/card_values): full runs of the candidate in
# which 30% of the card rewards are answered at random. apply.ps1 continues with these runs when the mod was not rebuilt with other code.
if ($Cards) {
    $cv = Resolve-Path (Join-Path $PSScriptRoot "..\card_values")
    $er = if ($Quick) { 900 } else { 1800 }
    $cseed = 4000000 + [int]((Get-Date).DayOfYear * 1440 + (Get-Date).Hour * 60 + (Get-Date).Minute) * 1000
    $extra = $candArgs.Replace('"', '').Trim()
    Log "strength of $Cards in full runs ($er runs with random card choices), 5 to 25 minutes"
    python "$cv\explore.py" --tag "check_$Tag" --chars $Character --runs $er --seed $cseed --drop "$Cards" "--extra=$extra" --sim-values "$run\values_cand_$Iters.json" | ForEach-Object { Log $_ }
    if ($LASTEXITCODE -ne 0) { throw "explore.py failed" }
    python "$cv\fit.py" --tag "check_$Tag" --chars $Character --changed "$Cards" "--extra=$extra" --sim-values "$run\values_cand_$Iters.json" --json "$run\fit.json" --log "$run\fit.txt"
    if ($LASTEXITCODE -ne 0) { throw "fit.py failed, see $run\fit.txt" }
    # cards that are never offered as a reward (generated, given by events): added mid-run instead (floors 2-35), 240 paired seeds, both sides
    $fit = Get-Content "$run\fit.json" -Raw -Encoding UTF8 | ConvertFrom-Json
    $rest = @($Cards.Split(",") | Where-Object { -not $fit."$Character|$_" })
    if ($rest) {
        $rc = $rest -join ","
        Log "run-level scan of $rc (240 seeds per card per side)"
        $p = @()
        $mb = [Math]::Min(8, [Math]::Max(2, [Math]::Floor([Environment]::ProcessorCount / 2)))
        $per = [Math]::Ceiling(240 / $mb)
        foreach ($side in $sides.Keys) {
            for ($s = 0; $s -lt $mb; $s++) {
                $p += Start-Sim $side "midscan $Character --cards $rc --runs $per --seed $(1 + $s * $per) --asc 10 --policy $($pol[$side]) --add-floor 2-35 --csv-prefix cb_$Tag-ms-$side-$s $($sides[$side]) $tab --sim-values `"$run\values_${side}_$Iters.json`"" "$run\ms_${side}_$s.log"
            }
        }
        Wait-All $p
        foreach ($side in $sides.Keys) {
            New-Item -ItemType Directory -Force "$run\midscan_$side" | Out-Null
            Get-ChildItem output -Directory -Filter "cb_$Tag-ms-$side-*" | ForEach-Object {
                Get-ChildItem $_.FullName -Filter "*.csv" | ForEach-Object { Move-Item $_.FullName "$run\midscan_$side\$($_.Directory.Name)_$($_.Name)" -Force }
                Remove-Item $_.FullName -Recurse -Force
            }
        }
    }
}
Log "report"
python (Join-Path $PSScriptRoot "report.py") $run
if ($LASTEXITCODE -ne 0) { throw "report.py failed" }
if (-not $Apply) { Log "done -> $run\report.md" } else {
    Log "report -> $run\report.md"
    $auto = (Get-Content "$run\report.json" -Raw -Encoding UTF8 | ConvertFrom-Json).auto
    if ($auto.ok) {
        Log "inconspicuous result: continuing with apply.ps1 (progress in apply.log)"
        powershell -File (Join-Path $PSScriptRoot "apply.ps1") -Tag $Tag
        if ($LASTEXITCODE -ne 0) { throw "apply.ps1 failed, see $run\apply.log" }
        Log "done -> applied. Rebuild the mod; the web page was updated on this computer only"
    } else {
        Log "done -> NOT applied, the developer has to decide:"
        $auto.why | ForEach-Object { Log "  $_" }
    }
}
