# Sync an ACCEPTED card change (already in the game code and built) into the bot and the web report, for one character.
#   1) card_score.py              -> static card data (titles, text, cost) for the web report
#   2) pick values                -> merge the character's re-valued picks from a check.ps1 run into output/card_sim_values.json, then measure
#                                    this character's cards in full runs with random picks (tools/card_values) -> output/pick_run_values.json
#                                    (what the bot picks by) and card_score/output/pick_stats.json (the web's main score)
#   3) play effects               -> drop stale learned effects of the changed cards, re-learn with --learn-effects runs
#   4) web scores                 -> refresh that character's 240 runs (act-1 / win rate + snapshots), snapshot gauntlet of its pool,
#                                    basic-card gauntlet of its starter cards, then merge_dsim + build_report (other characters keep their data)
#   5) multiplayer             -> two-player strength of the changed cards and clear rates of this character with every teammate (team_update.py),
#                                    four-player strength derived from it. -PartyRuns 0: skip; the web page then marks the cards as outdated
# Every overwritten file is backed up under tools/card_balance/runs/<Tag>/backup first.
# Usage: powershell -File tools/card_balance/apply.ps1 -Tag <check run tag> [-Cards A,B] [-SkipWeb]
#        powershell -File tools/card_balance/apply.ps1 -Character <Char> [-Values <pick values json>]   (no check run: rebuild web data;
#        pick values are merged only when -Values is given; play effects are relearned only for -Cards)
#        -ExploreRuns 0: keep the present table (it was just measured for all characters); default 1800 runs
# Keep this file ASCII.
param([string]$Tag = "", [string]$Character = "", [string]$Values = "", [string]$Cards = "", [switch]$SkipWeb, [int]$LearnRuns = 60, [int]$ExploreRuns = 1800, [int]$PartyRuns = 100, [string]$Bin = "CB")
$ErrorActionPreference = "Stop"
# Python prints Chinese: without this it crashes on a console that is not UTF-8 (Japanese, Korean, ... Windows)
$env:PYTHONUTF8 = "1"
[Console]::OutputEncoding = [Text.Encoding]::UTF8
if ($Tag) {
    $run = Join-Path $PSScriptRoot "runs\$Tag"
    $cfg = Get-Content "$run\config.json" -Raw | ConvertFrom-Json
    if ($cfg.variant -or $cfg.override) { throw "This run tested a SIM-ONLY variant. Implement it in the game code, build, then run check.ps1 against a baseline before applying." }
    $ch = $cfg.character
    if (-not $Cards) { $Cards = $cfg.cards }
} else {
    if (-not $Character) { throw "Need -Tag (a check.ps1 run) or -Character." }
    $ch = $Character
    $run = Join-Path $PSScriptRoot "runs\apply-$ch-$(Get-Date -Format MMdd-HHmm)"
    New-Item -ItemType Directory -Force $run | Out-Null
}
# long runs must not slow the computer down: everything started from here inherits the Idle priority
try { (Get-Process -Id $PID).PriorityClass = 'Idle' } catch {}
$sim = Resolve-Path (Join-Path $PSScriptRoot "..\HeadlessSim")
$score = Resolve-Path (Join-Path $PSScriptRoot "..\card_score")
$bak = Join-Path $run "backup"
New-Item -ItemType Directory -Force $bak | Out-Null
# Windows can refuse WaitForExit ("Access is denied") when a process ends at that very moment: then wait by its id
function Wait-All($ps) { foreach ($x in $ps) { try { $x.WaitForExit() } catch { Wait-Process -Id $x.Id -ErrorAction SilentlyContinue } } }
function Log($m) { $t = "$(Get-Date -Format HH:mm:ss) $m"; $t; [IO.File]::AppendAllText("$run\apply.log", "$t`r`n") }   # UTF-8
trap { Log "FAILED: $_"; exit 1 }   # so that a waiting agent sees it in the log
# run a python script, log its last line, and STOP when it fails (its output is in py.log)
function Py {
    $o = & python @args
    $rc = $LASTEXITCODE
    $o | Out-File "$run\py.log" -Append -Encoding utf8
    if ($rc -ne 0) { throw "python $($args -join ' ') failed, see $run\py.log" }
    $o | Select-Object -Last 1 | ForEach-Object { Log $_ }
}
if ($Tag -and -not $Values) {
    $it = (Get-ChildItem $run -Directory -Filter "it*" | ForEach-Object { [int]$_.Name.Substring(2) } | Measure-Object -Maximum).Maximum
    $Values = "$run\values_cand_$it.json"
}

# the simulator must hold the present bot rules
Push-Location $sim; dotnet build . -o "bin/$Bin/net9.0" -nologo | Select-String " error " | ForEach-Object { Log $_.Line }; $rc = $LASTEXITCODE; Pop-Location
if ($rc -ne 0) { throw "HeadlessSim did not build" }

Log "1/4 static card data"
Push-Location $sim; & dotnet "bin/$Bin/net9.0/HeadlessSim.dll" cardvars "$score\output\card_vars.json" | Select-Object -Last 1 | ForEach-Object { Log $_ }; $rc = $LASTEXITCODE; Pop-Location
if ($rc -ne 0) { throw "cardvars failed" }
Push-Location $score; Py card_score.py; Pop-Location

if ($Values) {
    Log "2/4 pick values for $ch (from $Values)"
    Copy-Item "$sim\output\card_sim_values.json" $bak -Force
    python -c "import json,sys; a=json.load(open(r'$sim\output\card_sim_values.json',encoding='utf-8')); b=json.load(open(r'$Values',encoding='utf-8')); a['$ch']=b['$ch']; json.dump(a,open(r'$sim\output\card_sim_values.json','w',encoding='utf-8'),ensure_ascii=False,indent=1); print('merged',len(b['$ch']),'values')" | ForEach-Object { Log $_ }
} else { Log "2/4 pick values: skipped (no -Values)" }

# measured pick values: full runs of this character with 30% random card choices, then a refit of its rows. The changed cards start without
# their old value. The seed block comes from the clock, so a repeated apply adds new information instead of the same runs.
$cv = Resolve-Path (Join-Path $PSScriptRoot "..\card_values")
Copy-Item "$sim\output\pick_run_values.json" $bak -Force
if (Test-Path "$score\output\pick_stats.json") { Copy-Item "$score\output\pick_stats.json" $bak -Force }
$ctag = "apply_$(Split-Path $run -Leaf)"
$cseed = 4000000 + [int]((Get-Date).DayOfYear * 1440 + (Get-Date).Hour * 60 + (Get-Date).Minute) * 1000
# the check of this very mod build already played half or all of these runs: continue with them
$dll = Join-Path $PSScriptRoot "..\..\Manosaba\.godot\mono\temp\bin\Debug\Manosaba.dll"
if ($Tag -and $cfg.dll -and $cfg.dll -eq (Get-FileHash $dll).Hash -and (Test-Path "$sim\output\explore_check_$Tag")) { $ctag = "check_$Tag"; Log "continuing the runs of the check" }
elseif ($Tag) { Log "the mod was built from other code after the check: its random-pick runs are not used, all $ExploreRuns runs are played again" }
if ($ExploreRuns -gt 0) {
Log "2/4 measure the cards of $ch in full runs ($ExploreRuns runs, resumes if repeated)"
python "$cv\explore.py" --tag $ctag --chars $ch --runs $ExploreRuns --seed $cseed --drop "$Cards" | ForEach-Object { Log $_ }
if ($LASTEXITCODE -ne 0) { throw "explore.py failed" }
python "$cv\fit.py" --tag $ctag --chars $ch --changed "$Cards" --write | Tee-Object -FilePath "$run\fit.txt" | Select-String "CHANGED|WARNING|check|random choices|written" | ForEach-Object { Log $_.Line }
if ($LASTEXITCODE -ne 0) { throw "fit.py failed, see $run\fit.txt" }
} else { Log "2/4 card values in full runs: skipped (-ExploreRuns 0), present table kept" }

$bin = "bin/$Bin/net9.0"   # -Bin: name of the simulator build folder (built above)
Set-Location $sim
if (-not $Cards) { Log "3/4 play effects: skipped (no -Cards)" } else {
Log "3/4 play effects for: $Cards"
# fresh clone: output/effects is not in git; start it from its committed sum
if (-not (Test-Path "output\effects\*.json")) { New-Item -ItemType Directory -Force "output\effects" | Out-Null; Copy-Item "output\card_effects.json" "output\effects\fx_base.json"; Log "output/effects created from card_effects.json" }
Compress-Archive -Path "output\effects\*" -DestinationPath "$bak\effects.zip" -Force
python -c "import json,glob; cs=set('$Cards'.split(',')); n=0
for f in glob.glob(r'output\effects\*.json'):
    d=json.load(open(f,encoding='utf-8')); k=[x for x in d if x.split('|')[0]=='$ch' and x.split('|')[1].rstrip('+') in cs]
    for x in k: del d[x]
    n+=len(k)
    if k: json.dump(d,open(f,'w',encoding='utf-8'))
print('removed',n,'stale effect entries')" | ForEach-Object { Log $_ }
& dotnet "$bin/HeadlessSim.dll" run $ch --runs $LearnRuns --seed 31000 --asc 10 --search 0 --policy output/policy.json --learn-effects | Select-Object -Last 1 | ForEach-Object { Log $_ }
# merge output/effects into output/card_effects.json (embedded in the mod; rebuild the mod afterwards)
Py merge_effects.py
}

# two players: measured again for the changed cards; four players follow from it. Before the web page is built
foreach ($f in "pick_stats_mp.json", "pick_stats_4p.json", "party.json") { if (Test-Path "$score\output\$f") { Copy-Item "$score\output\$f" $bak -Force } }
Copy-Item "$sim\output\pick_run_values_mp.json" $bak -Force -ErrorAction SilentlyContinue
if ($PartyRuns -gt 0) {
    Log "multiplayer: $ch with every teammate ($PartyRuns runs a pair for the changed cards, 40 for the clear rates)"
    python (Join-Path $PSScriptRoot "team_update.py") --chars $ch --cards "$Cards" --tag "apply_$(Split-Path $run -Leaf)" --runs $PartyRuns | Tee-Object -FilePath "$run\team.txt" | Select-String "NEW|too few|written|four players|FAILED|two players" | ForEach-Object { Log $_.Line }
    if ($LASTEXITCODE -ne 0) { throw "team_update.py failed, see $run\team.txt" }
} else { Log "multiplayer: skipped (-PartyRuns 0)" }

if ($SkipWeb) { Log "skip web"; exit 0 }
Log "4/4 web scores for $ch"
# latest full-rescore run folder (output/finalN_a10 with the largest N); the web report reads the same one
$snap = (Get-ChildItem output -Directory | Where-Object { $_.Name -match '^final(\d+)_a10$' } |
    Sort-Object { [int]($_.Name -replace '^final(\d+)_a10$', '$1') } | Select-Object -Last 1).Name
# fresh clone: the run folders are not in git (too large). Create one; the 240 runs below write this character's file,
# and merge_dsim keeps the other characters' act-1 / win rates from the committed sim.json.
if (-not $snap) { $snap = "final1_a10"; New-Item -ItemType Directory -Force "output\$snap" | Out-Null; Log "no finalN_a10 folder: created $snap" }
Log "web data folder: $snap"
if (Test-Path "output\$snap\$ch.json") { Copy-Item "output\$snap\$ch.json" $bak -Force }
# 240 runs (60 runs = +-6% on the act-1 rate shown on the web; 240 runs = +-3%)
# in shards of consecutive seeds (same result as one process), merged back in seed order
$p = @()
for ($s = 0; $s -lt 8; $s++) {
    $p += Start-Process dotnet -ArgumentList "$bin/HeadlessSim.dll run $ch --runs 30 --seed $(11000 + 30 * $s) --asc 10 --search 0 --room-snapshots --policy output/policy.json --json `"$run\web_r_$s.json`"" -NoNewWindow -PassThru -RedirectStandardOutput "$run\web_r_$s.log"
}
foreach ($x in $p) { try { $x.PriorityClass = 'Idle' } catch {} }
Wait-All $p
python (Join-Path $PSScriptRoot "merge_runs.py") "output\$snap\$ch.json" "$run\web_r_*.json" | ForEach-Object { Log $_ }
if ($LASTEXITCODE -ne 0) { throw "the 240 web runs failed, see $run\web_r_*.log" }
Get-ChildItem output -Filter "dgauntlet_${ch}_*.csv" | Copy-Item -Destination $bak -Force
Get-ChildItem output -Filter "dgauntlet_${ch}_*.csv" | Remove-Item
Get-ChildItem output -Filter "bgauntlet_${ch}_*.csv" | Copy-Item -Destination $bak -Force
Get-ChildItem output -Filter "bgauntlet_${ch}_*.csv" | Remove-Item
$act2 = @("JogasakiNoah", "KurobeNanoka", "HasumiLeia", "TachibanaSherry")
$map = if ($act2 -contains $ch) { "--snap-act-map $ch=2" } else { "" }
$p = @()
for ($s = 0; $s -lt 9; $s++) {
    $p += Start-Process dotnet -ArgumentList "$bin/HeadlessSim.dll gauntlet $ch --runs 6 --shard $s/9 --policy output/policy.json --snap-dir $snap --asc 10 --search 0 --anchor $map" -NoNewWindow -PassThru -RedirectStandardOutput "$run\web_g$s.log"
}
# characters whose cards scale with run-long accumulation (Coco: fan count on Live Streaming Equipment, ~14 fans at the
# act-1 boss, ~30 at the act-2 boss): also test on act-2 boss snapshots (act-2 elites/boss + act-3 fights) and merge both.
# Separate seed names (S100+) and 6 shards (file names *_Nof6) keep these rows apart from the act-1 rows (*_Nof9).
$accumulate = @("SawatariCoco")
if ($accumulate -contains $ch) {
    for ($s = 0; $s -lt 6; $s++) {
        $p += Start-Process dotnet -ArgumentList "$bin/HeadlessSim.dll gauntlet $ch --runs 6 --seed 100 --shard $s/6 --policy output/policy.json --snap-dir $snap --snap-act-map $ch=2 --asc 10 --search 0 --anchor" -NoNewWindow -PassThru -RedirectStandardOutput "$run\web_g2_$s.log"
    }
}
# starter (Basic) cards: +1 / -1 copy of each starter card on the A10 starter deck -> bgauntlet_<ch>_*of5.csv
$startState = @{ "SawatariCoco" = "--relic-state `"LiveStreamingEquipment|TotalFanCount=7`"" }   # same as check.ps1
$gArgs = if ($startState.ContainsKey($ch)) { $startState[$ch] } else { "" }
for ($s = 0; $s -lt 5; $s++) {
    $p += Start-Process dotnet -ArgumentList "$bin/HeadlessSim.dll gauntlet $ch --runs 40 --basic --shard $s/5 --policy output/policy.json --asc 10 --search 0 $gArgs" -NoNewWindow -PassThru -RedirectStandardOutput "$run\web_basic_$s.log"
}
foreach ($x in $p) { try { $x.PriorityClass = 'Idle' } catch {} }
Wait-All $p
if (@(Get-ChildItem output -Filter "dgauntlet_${ch}_*of9.csv").Count -ne 9 -or @(Get-ChildItem output -Filter "bgauntlet_${ch}_*of5.csv").Count -ne 5) { throw "a gauntlet shard gave no file, see $run\web_g*.log and web_basic_*.log" }
# upgrade gap for this character: same snapshot gauntlet with every tested card added UPGRADED (--upgraded);
# keep the normal (A) files for merge_dsim, compare against the upgraded (B) run, merge into upgrade_gaps*.json
Log "upgrade gap gauntlet for $ch"
$ua = Join-Path $run "upgA"; $ub = Join-Path $run "upgB"
New-Item -ItemType Directory -Force $ua, $ub | Out-Null
Get-ChildItem output -Filter "dgauntlet_${ch}_*of9.csv" | Copy-Item -Destination $ua -Force
$p = @()
for ($s = 0; $s -lt 9; $s++) {
    $p += Start-Process dotnet -ArgumentList "$bin/HeadlessSim.dll gauntlet $ch --runs 6 --shard $s/9 --policy output/policy.json --snap-dir $snap --asc 10 --search 0 --anchor --upgraded $map" -NoNewWindow -PassThru -RedirectStandardOutput "$run\web_u$s.log"
}
Wait-All $p
Get-ChildItem output -Filter "dgauntlet_${ch}_*of9.csv" | Move-Item -Destination $ub -Force
Get-ChildItem $ua -Filter "*.csv" | Copy-Item -Destination output -Force
if (@(Get-ChildItem $ub -Filter "*.csv").Count -ne 9) { throw "an upgraded gauntlet shard gave no file, see $run\web_u*.log" }
Copy-Item "output\upgrade_gaps*.json" $bak -Force -ErrorAction SilentlyContinue
Py upgrade_gaps.py $ua $ub --merge
Py upgrade_p.py "output\$snap"
# run-level strength (the web's main score) comes from pick_stats.json (step 2). Cards that are never offered as a reward (generated,
# event or multiplayer cards) have no row there: they are added mid-run (floors 2-35, 120 paired seeds) as before.
$rest = python "$cv\not_offered.py" $ch
if ($rest) {
    Log "run-level scan of cards that are never offered: $rest"
    $ms = "output\midscan_a1"
    New-Item -ItemType Directory -Force $ms | Out-Null
    Get-ChildItem $ms -Filter "midscan_${ch}_*.csv" -ErrorAction SilentlyContinue | Copy-Item -Destination $bak -Force
    Get-ChildItem $ms -Filter "midscan_${ch}_*.csv" -ErrorAction SilentlyContinue | Remove-Item
    # 4 blocks of 30 seeds x card shards, each into its own folder, then renamed into one place
    $msShards = [Math]::Min($rest.Split(",").Count, [Math]::Max(1, [Math]::Floor([Environment]::ProcessorCount / 4)))
    $p = @()
    for ($k = 0; $k -lt 4; $k++) {
        for ($s = 0; $s -lt $msShards; $s++) {
            $p += Start-Process dotnet -ArgumentList "$bin/HeadlessSim.dll midscan $ch --cards $rest --runs 30 --seed $(1 + 30 * $k) --asc 10 --policy output/policy.json --add-floor 2-35 --shard $s/$msShards --csv-prefix midscan_tmp_${ch}_$k" -NoNewWindow -PassThru -RedirectStandardOutput "$run\web_ms${k}_$s.log"
        }
    }
    foreach ($x in $p) { try { $x.PriorityClass = 'Idle' } catch {} }
    Wait-All $p
    for ($k = 0; $k -lt 4; $k++) {
        $t = "output\midscan_tmp_${ch}_$k"
        if (Test-Path $t) {
            Get-ChildItem $t -Filter "midscan_*.csv" | ForEach-Object { Move-Item $_.FullName (Join-Path $ms "midscan_${ch}_s${k}_$($_.Name)") -Force }
            Remove-Item $t -Recurse -Force
        }
    }
}
$env:PERF_RUNS = $snap
Push-Location $score; Py merge_midscan.py; Py merge_dsim.py; Py build_report.py; Py build_v2.py; Pop-Location
Log "done"
