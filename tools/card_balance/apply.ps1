# Sync an ACCEPTED card change (already in the game code and built) into the bot and the web report, for one character.
#   1) card_score.py              -> static card data (titles, text, cost) for the web report
#   2) pick values                -> merge the character's re-valued picks from a check.ps1 run into output/card_sim_values.json
#   3) play effects               -> drop stale learned effects of the changed cards, re-learn with --learn-effects runs
#   4) web scores                 -> refresh that character's run snapshots + snapshot gauntlet, then merge_dsim + build_report
# Every overwritten file is backed up under tools/card_balance/runs/<Tag>/backup first.
# Usage: powershell -File tools/card_balance/apply.ps1 -Tag <check run tag> [-Cards A,B] [-SkipWeb]
# Keep this file ASCII.
param([Parameter(Mandatory = $true)][string]$Tag, [string]$Cards = "", [switch]$SkipWeb, [int]$LearnRuns = 60)
$ErrorActionPreference = "Stop"
$run = Join-Path $PSScriptRoot "runs\$Tag"
$cfg = Get-Content "$run\config.json" -Raw | ConvertFrom-Json
if ($cfg.variant -or $cfg.override) { throw "This run tested a SIM-ONLY variant. Implement it in the game code, build, then run check.ps1 against a baseline before applying." }
$ch = $cfg.character
if (-not $Cards) { $Cards = $cfg.cards }
$sim = Resolve-Path (Join-Path $PSScriptRoot "..\HeadlessSim")
$score = Resolve-Path (Join-Path $PSScriptRoot "..\card_score")
$bak = Join-Path $run "backup"
New-Item -ItemType Directory -Force $bak | Out-Null
function Log($m) { "$(Get-Date -Format HH:mm:ss) $m" | Tee-Object -FilePath "$run\apply.log" -Append }
$it = (Get-ChildItem $run -Directory -Filter "it*" | ForEach-Object { [int]$_.Name.Substring(2) } | Measure-Object -Maximum).Maximum

Log "1/4 static card data"
Push-Location $score; python card_score.py | Select-Object -Last 1 | ForEach-Object { Log $_ }; Pop-Location

Log "2/4 pick values for $ch (from $run\values_cand_$it.json)"
Copy-Item "$sim\output\card_sim_values.json" $bak -Force
python -c "import json,sys; a=json.load(open(r'$sim\output\card_sim_values.json',encoding='utf-8')); b=json.load(open(r'$run\values_cand_$it.json',encoding='utf-8')); a['$ch']=b['$ch']; json.dump(a,open(r'$sim\output\card_sim_values.json','w',encoding='utf-8'),ensure_ascii=False,indent=1); print('merged',len(b['$ch']),'values')" | ForEach-Object { Log $_ }

Log "3/4 play effects for: $Cards"
$bin = "bin/CB/net9.0"
Set-Location $sim
Compress-Archive -Path "output\effects\*" -DestinationPath "$bak\effects.zip" -Force
python -c "import json,glob; cs=set('$Cards'.split(',')); n=0
for f in glob.glob(r'output\effects\*.json'):
    d=json.load(open(f,encoding='utf-8')); k=[x for x in d if x.split('|')[0]=='$ch' and x.split('|')[1].rstrip('+') in cs]
    for x in k: del d[x]
    n+=len(k)
    if k: json.dump(d,open(f,'w',encoding='utf-8'))
print('removed',n,'stale effect entries')" | ForEach-Object { Log $_ }
& dotnet "$bin/HeadlessSim.dll" run $ch --runs $LearnRuns --seed 31000 --asc 10 --search 0 --policy output/policy.json --learn-effects | Select-Object -Last 1 | ForEach-Object { Log $_ }

if ($SkipWeb) { Log "skip web"; exit 0 }
Log "4/4 web scores for $ch"
$snap = "final6_a10"
Copy-Item "output\$snap\$ch.json" $bak -Force
& dotnet "$bin/HeadlessSim.dll" run $ch --runs 60 --seed 11000 --asc 10 --search 0 --room-snapshots --policy output/policy.json --json "output\$snap\$ch.json" | Select-Object -Last 1 | ForEach-Object { Log $_ }
Get-ChildItem output -Filter "dgauntlet_${ch}_*.csv" | Copy-Item -Destination $bak -Force
Get-ChildItem output -Filter "dgauntlet_${ch}_*.csv" | Remove-Item
$act2 = @("JogasakiNoah", "KurobeNanoka", "HasumiLeia", "TachibanaSherry")
$map = if ($act2 -contains $ch) { "--snap-act-map $ch=2" } else { "" }
$p = @()
for ($s = 0; $s -lt 3; $s++) {
    $p += Start-Process dotnet -ArgumentList "$bin/HeadlessSim.dll gauntlet $ch --runs 6 --shard $s/3 --policy output/policy.json --snap-dir $snap --asc 10 --search 0 --anchor $map" -NoNewWindow -PassThru -RedirectStandardOutput "$run\web_g$s.log"
}
$p | ForEach-Object { $_.WaitForExit() }
$env:PERF_RUNS = $snap
Push-Location $score; python merge_dsim.py | Select-Object -Last 1 | ForEach-Object { Log $_ }; python build_report.py | Select-Object -Last 1 | ForEach-Object { Log $_ }; Pop-Location
Log "done"
