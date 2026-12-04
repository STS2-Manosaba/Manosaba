# Round 7 supplement (same steps as tools/card_balance/apply.ps1, missing from final6/final7_rescore.ps1):
# 1. Coco act-2 boss snapshot gauntlet (6 shards, seed 100 -> dgauntlet_SawatariCoco_*of6.csv)
# 2. Starter-card gauntlet (+1/-1 copy on the A10 starter deck) for every character; Coco starts at 7 fans
# 3. merge_dsim.py + build_report.py
# Keep this file ASCII.
param([int]$WaitPid = 0)
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$out = Join-Path $here "output"
$dll = Join-Path $here "bin/DE/net9.0/HeadlessSim.dll"
$policy = Join-Path $out "policy.json"
$all = "HasumiLeia,HikamiMeruru,HoshoMago,JogasakiNoah,KurobeNanoka,NatsumeAnan,NikaidoHiro,SaekiMiria,SakurabaEma,SawatariCoco,ShitoAlisa,TachibanaSherry,TonoHanna,Ironclad,Silent,Regent,Necrobinder,Defect"
$log = Join-Path $out "final7_rescore.log"
function Log($m) { "$(Get-Date -Format HH:mm:ss) $m" | Tee-Object -FilePath $log -Append }
if ($WaitPid -gt 0) { Wait-Process -Id $WaitPid -ErrorAction SilentlyContinue }
Set-Location $here

Log "extra 1: Coco act-2 snapshot gauntlet + starter-card gauntlets"
$dir = Join-Path $out "extra7"
New-Item -ItemType Directory -Force $dir | Out-Null
$jobs = @()
for ($s = 0; $s -lt 6; $s++) {
    $jobs += ,"`"$dll`" gauntlet SawatariCoco --runs 6 --seed 100 --shard $s/6 --policy `"$policy`" --snap-dir final7_a10 --snap-act-map SawatariCoco=2 --asc 10 --search 0 --anchor"
}
New-Item -ItemType Directory -Force (Join-Path $out "bgauntlet_r6") | Out-Null
Get-ChildItem $out -Filter "bgauntlet_*.csv" | Move-Item -Destination (Join-Path $out "bgauntlet_r6") -Force
foreach ($c in $all.Split(",")) {
    $st = if ($c -eq "SawatariCoco") { "--relic-state `"LiveStreamingEquipment|TotalFanCount=7`"" } else { "" }
    $jobs += ,"`"$dll`" gauntlet $c --runs 40 --basic --policy `"$policy`" --asc 10 --search 0 $st"
}
$procs = @(); $i = 0
foreach ($a in $jobs) {
    while (($procs | Where-Object { -not $_.HasExited }).Count -ge 13) { Start-Sleep -Seconds 2 }
    $procs += Start-Process dotnet -ArgumentList $a -NoNewWindow -PassThru -RedirectStandardOutput "$dir\job$i.log" -RedirectStandardError "$dir\job$i.err"
    $i++
}
$procs | ForEach-Object { $_.WaitForExit() }
Log "extra 1 done"

Log "extra 2: merge and report"
$env:PERF_RUNS = "final7_a10"
python (Join-Path $here "..\card_score\merge_dsim.py") | Tee-Object -FilePath $log -Append
python (Join-Path $here "..\card_score\build_report.py") | Tee-Object -FilePath $log -Append
Log "extra done"
