# Sync an ACCEPTED card change (already in the game code and built) into the bot and the web report, for one character.
#   1) card_score.py              -> static card data (titles, text, cost) for the web report
#   2) pick values                -> merge the character's re-valued picks from a check.ps1 run into output/card_sim_values.json
#   3) play effects               -> drop stale learned effects of the changed cards, re-learn with --learn-effects runs
#   4) web scores                 -> refresh that character's 240 runs (act-1 / win rate + snapshots), snapshot gauntlet of its pool,
#                                    basic-card gauntlet of its starter cards, then merge_dsim + build_report (other characters keep their data)
# Every overwritten file is backed up under tools/card_balance/runs/<Tag>/backup first.
# Usage: powershell -File tools/card_balance/apply.ps1 -Tag <check run tag> [-Cards A,B] [-SkipWeb]
#        powershell -File tools/card_balance/apply.ps1 -Character <Char> [-Values <pick values json>]   (no check run: rebuild web data;
#        pick values are merged only when -Values is given; play effects are relearned only for -Cards)
# Keep this file ASCII.
param([string]$Tag = "", [string]$Character = "", [string]$Values = "", [string]$Cards = "", [switch]$SkipWeb, [int]$LearnRuns = 60, [string]$Bin = "CB")
$ErrorActionPreference = "Stop"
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
$sim = Resolve-Path (Join-Path $PSScriptRoot "..\HeadlessSim")
$score = Resolve-Path (Join-Path $PSScriptRoot "..\card_score")
$bak = Join-Path $run "backup"
New-Item -ItemType Directory -Force $bak | Out-Null
function Log($m) { "$(Get-Date -Format HH:mm:ss) $m" | Tee-Object -FilePath "$run\apply.log" -Append }
if ($Tag -and -not $Values) {
    $it = (Get-ChildItem $run -Directory -Filter "it*" | ForEach-Object { [int]$_.Name.Substring(2) } | Measure-Object -Maximum).Maximum
    $Values = "$run\values_cand_$it.json"
}

Log "1/4 static card data"
Push-Location $score; python card_score.py | Select-Object -Last 1 | ForEach-Object { Log $_ }; Pop-Location

if ($Values) {
    Log "2/4 pick values for $ch (from $Values)"
    Copy-Item "$sim\output\card_sim_values.json" $bak -Force
    python -c "import json,sys; a=json.load(open(r'$sim\output\card_sim_values.json',encoding='utf-8')); b=json.load(open(r'$Values',encoding='utf-8')); a['$ch']=b['$ch']; json.dump(a,open(r'$sim\output\card_sim_values.json','w',encoding='utf-8'),ensure_ascii=False,indent=1); print('merged',len(b['$ch']),'values')" | ForEach-Object { Log $_ }
} else { Log "2/4 pick values: skipped (no -Values)" }

$bin = "bin/$Bin/net9.0"   # -Bin: HeadlessSim build to use (pass a fresh one so the current bot rules apply)
Set-Location $sim
if (-not $Cards) { Log "3/4 play effects: skipped (no -Cards)" } else {
Log "3/4 play effects for: $Cards"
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
python merge_effects.py | Select-Object -Last 1 | ForEach-Object { Log $_ }
}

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
& dotnet "$bin/HeadlessSim.dll" run $ch --runs 240 --seed 11000 --asc 10 --search 0 --room-snapshots --policy output/policy.json --json "output\$snap\$ch.json" | Select-Object -Last 1 | ForEach-Object { Log $_ }
Get-ChildItem output -Filter "dgauntlet_${ch}_*.csv" | Copy-Item -Destination $bak -Force
Get-ChildItem output -Filter "dgauntlet_${ch}_*.csv" | Remove-Item
Get-ChildItem output -Filter "bgauntlet_${ch}_*.csv" | Copy-Item -Destination $bak -Force
Get-ChildItem output -Filter "bgauntlet_${ch}_*.csv" | Remove-Item
$act2 = @("JogasakiNoah", "KurobeNanoka", "HasumiLeia", "TachibanaSherry")
$map = if ($act2 -contains $ch) { "--snap-act-map $ch=2" } else { "" }
$p = @()
for ($s = 0; $s -lt 3; $s++) {
    $p += Start-Process dotnet -ArgumentList "$bin/HeadlessSim.dll gauntlet $ch --runs 6 --shard $s/3 --policy output/policy.json --snap-dir $snap --asc 10 --search 0 --anchor $map" -NoNewWindow -PassThru -RedirectStandardOutput "$run\web_g$s.log"
}
# characters whose cards scale with run-long accumulation (Coco: fan count on Live Streaming Equipment, ~14 fans at the
# act-1 boss, ~30 at the act-2 boss): also test on act-2 boss snapshots (act-2 elites/boss + act-3 fights) and merge both.
# Separate seed names (S100+) and 6 shards (file names *_Nof6) keep these rows apart from the act-1 rows (*_Nof3).
$accumulate = @("SawatariCoco")
if ($accumulate -contains $ch) {
    for ($s = 0; $s -lt 6; $s++) {
        $p += Start-Process dotnet -ArgumentList "$bin/HeadlessSim.dll gauntlet $ch --runs 6 --seed 100 --shard $s/6 --policy output/policy.json --snap-dir $snap --snap-act-map $ch=2 --asc 10 --search 0 --anchor" -NoNewWindow -PassThru -RedirectStandardOutput "$run\web_g2_$s.log"
    }
}
# starter (Basic) cards: +1 / -1 copy of each starter card on the A10 starter deck -> bgauntlet_<ch>_0of1.csv
$startState = @{ "SawatariCoco" = "--relic-state `"LiveStreamingEquipment|TotalFanCount=7`"" }   # same as check.ps1
$gArgs = if ($startState.ContainsKey($ch)) { $startState[$ch] } else { "" }
$p += Start-Process dotnet -ArgumentList "$bin/HeadlessSim.dll gauntlet $ch --runs 40 --basic --policy output/policy.json --asc 10 --search 0 $gArgs" -NoNewWindow -PassThru -RedirectStandardOutput "$run\web_basic.log"
$p | ForEach-Object { $_.WaitForExit() }
# upgrade gap for this character: same snapshot gauntlet with every tested card added UPGRADED (--upgraded);
# keep the normal (A) files for merge_dsim, compare against the upgraded (B) run, merge into upgrade_gaps*.json
Log "upgrade gap gauntlet for $ch"
$ua = Join-Path $run "upgA"; $ub = Join-Path $run "upgB"
New-Item -ItemType Directory -Force $ua, $ub | Out-Null
Get-ChildItem output -Filter "dgauntlet_${ch}_*of3.csv" | Copy-Item -Destination $ua -Force
$p = @()
for ($s = 0; $s -lt 3; $s++) {
    $p += Start-Process dotnet -ArgumentList "$bin/HeadlessSim.dll gauntlet $ch --runs 6 --shard $s/3 --policy output/policy.json --snap-dir $snap --asc 10 --search 0 --anchor --upgraded $map" -NoNewWindow -PassThru -RedirectStandardOutput "$run\web_u$s.log"
}
$p | ForEach-Object { $_.WaitForExit() }
Get-ChildItem output -Filter "dgauntlet_${ch}_*of3.csv" | Move-Item -Destination $ub -Force
Get-ChildItem $ua -Filter "*.csv" | Copy-Item -Destination output -Force
Copy-Item "output\upgrade_gaps*.json" $bak -Force -ErrorAction SilentlyContinue
python upgrade_gaps.py $ua $ub --merge | Select-Object -First 1 | ForEach-Object { Log $_ }
python upgrade_p.py "output\$snap" | ForEach-Object { Log $_ }
# run-level strength (the web's main score): every pool card of this character added mid-run (floors 2-35), full A10 runs,
# 120 seeds per card, paired with the same seed without it -> output/midscan_a1/midscan_<ch>_*.csv -> merge_midscan.py
Log "run-level card scan for $ch"
$ms = "output\midscan_a1"
New-Item -ItemType Directory -Force $ms | Out-Null
Get-ChildItem $ms -Filter "midscan_${ch}_*.csv" -ErrorAction SilentlyContinue | Copy-Item -Destination $bak -Force
Get-ChildItem $ms -Filter "midscan_${ch}_*.csv" -ErrorAction SilentlyContinue | Remove-Item
$msShards = [Math]::Max(3, [Environment]::ProcessorCount - 1)
$p = @()
for ($s = 0; $s -lt $msShards; $s++) {
    $p += Start-Process dotnet -ArgumentList "$bin/HeadlessSim.dll midscan $ch --runs 120 --seed 1 --asc 10 --policy output/policy.json --add-floor 2-35 --shard $s/$msShards --csv-prefix midscan_a1" -NoNewWindow -PassThru -RedirectStandardOutput "$run\web_ms$s.log"
}
foreach ($x in $p) { try { $x.PriorityClass = 'Idle' } catch {} }
$p | ForEach-Object { $_.WaitForExit() }
$env:PERF_RUNS = $snap
Push-Location $score; python merge_midscan.py | Select-Object -Last 1 | ForEach-Object { Log $_ }; python merge_dsim.py | Select-Object -Last 1 | ForEach-Object { Log $_ }; python build_report.py | Select-Object -Last 1 | ForEach-Object { Log $_ }; Pop-Location
Log "done"
