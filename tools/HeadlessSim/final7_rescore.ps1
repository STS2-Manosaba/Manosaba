# Round 7 rescoring (no search, same as the in-game autopilot) with the current bot (bin DE):
# 1. A10 full runs (60 per character, search 0, room snapshots) -> output/final7_a10
# 2. Snapshot gauntlet from those decks (strong characters use act-2 decks) -> output/dgauntlet_*.csv
# 3. merge_dsim.py + build_report.py -> tools/card_score/output/Manosaba_card_strength.html
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$out = Join-Path $here "output"
$dll = Join-Path $here "bin/DE/net9.0/HeadlessSim.dll"
$policy = Join-Path $out "policy.json"
$all = "HasumiLeia,HikamiMeruru,HoshoMago,JogasakiNoah,KurobeNanoka,NatsumeAnan,NikaidoHiro,SaekiMiria,SakurabaEma,SawatariCoco,ShitoAlisa,TachibanaSherry,TonoHanna,Ironclad,Silent,Regent,Necrobinder,Defect"
$log = Join-Path $out "final7_rescore.log"
function Log($m) { "$(Get-Date -Format HH:mm:ss) $m" | Tee-Object -FilePath $log -Append }

Log "stage 1: full runs"
$dir = Join-Path $out "final7_a10"
New-Item -ItemType Directory -Force $dir | Out-Null
$procs = @()
foreach ($c in $all.Split(",")) {
    while (($procs | Where-Object { -not $_.HasExited }).Count -ge 13) { Start-Sleep -Seconds 2 }
    $a = "`"$dll`" run $c --runs 60 --seed 11000 --asc 10 --search 0 --room-snapshots --policy `"$policy`" --json `"$dir\$c.json`""
    $procs += Start-Process dotnet -ArgumentList $a -NoNewWindow -PassThru -RedirectStandardOutput "$dir\$c.log" -RedirectStandardError "$dir\$c.err"
}
$procs | ForEach-Object { $_.WaitForExit() }
Log "stage 1 done"

Log "stage 2: snapshot gauntlet"
Get-ChildItem $out -Filter "dgauntlet_*.csv" | Remove-Item
& powershell -NoProfile -File (Join-Path $here "run_gauntlet.ps1") -Characters $all -Seeds 6 -Shards 3 -MaxParallel 13 -Bin DE -Policy $policy `
    -Extra "--snap-dir final7_a10 --asc 10 --search 0 --anchor --snap-act-map JogasakiNoah=2,KurobeNanoka=2,HasumiLeia=2,TachibanaSherry=2" | Out-Null
Log "stage 2 done"

Log "stage 3: merge and report"
$env:PERF_RUNS = "final7_a10"
python (Join-Path $here "..\card_score\merge_dsim.py") | Tee-Object -FilePath $log -Append
python (Join-Path $here "..\card_score\build_report.py") | Tee-Object -FilePath $log -Append
Log "all done"
