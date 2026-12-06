# Round 10 rescoring with the current bot (bin TR). Keep this file ASCII.
# 1. A10 full runs (60 per character, room snapshots) -> output/final10_a10
# 2. Snapshot gauntlet (strong characters act-2 decks) + Coco act-2 gauntlet + starter-card gauntlets
# 3. Upgraded snapshot gauntlet (mod characters) -> upgrade_gaps.py / upgrade_p.py
# 4. merge_dsim.py + build_report.py
# 5. Pick values with the new play logic: starter-deck pool gauntlet per mod character -> output/card_sim_values_r10.json
#    (NOT copied over card_sim_values.json; adopt after an A/B)
param([string]$Bin = "TR")
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$out = Join-Path $here "output"
$dll = Join-Path $here "bin/$Bin/net9.0/HeadlessSim.dll"
$policy = Join-Path $out "policy.json"
$mods = "HasumiLeia,HikamiMeruru,HoshoMago,JogasakiNoah,KurobeNanoka,NatsumeAnan,NikaidoHiro,SaekiMiria,SakurabaEma,SawatariCoco,ShitoAlisa,TachibanaSherry,TonoHanna"
$all = "$mods,Ironclad,Silent,Regent,Necrobinder,Defect"
$act2 = "--snap-act-map JogasakiNoah=2,KurobeNanoka=2,HasumiLeia=2,TachibanaSherry=2"
$log = Join-Path $out "final10_rescore.log"
function Log($m) { "$(Get-Date -Format HH:mm:ss) $m" | Tee-Object -FilePath $log -Append }
function RunJobs($jobs, $dir) {
    $procs = @(); $i = 0
    foreach ($a in $jobs) {
        while (($procs | Where-Object { -not $_.HasExited }).Count -ge 13) { Start-Sleep -Seconds 2 }
        $procs += Start-Process dotnet -ArgumentList $a -NoNewWindow -PassThru -RedirectStandardOutput "$dir\job$i.log" -RedirectStandardError "$dir\job$i.err"
        $i++
    }
    $procs | ForEach-Object { $_.WaitForExit() }
}
Set-Location $here

Log "stage 1: full runs"
$dir = Join-Path $out "final10_a10"
New-Item -ItemType Directory -Force $dir | Out-Null
$jobs = @()
foreach ($c in $all.Split(",")) { $jobs += ,"`"$dll`" run $c --runs 60 --seed 12000 --asc 10 --search 0 --room-snapshots --policy `"$policy`" --json `"$dir\$c.json`"" }
RunJobs $jobs $dir
Log "stage 1 done"

Log "stage 2: snapshot gauntlets"
New-Item -ItemType Directory -Force (Join-Path $out "dgauntlet_r9") | Out-Null
Get-ChildItem $out -Filter "dgauntlet_*.csv" | Remove-Item
New-Item -ItemType Directory -Force (Join-Path $out "bgauntlet_r9") | Out-Null
Get-ChildItem $out -Filter "bgauntlet_*.csv" | Move-Item -Destination (Join-Path $out "bgauntlet_r9") -Force
$x = Join-Path $out "extra10"; New-Item -ItemType Directory -Force $x | Out-Null
$jobs = @()
foreach ($c in $all.Split(",")) { for ($s = 0; $s -lt 3; $s++) { $jobs += ,"`"$dll`" gauntlet $c --runs 6 --shard $s/3 --policy `"$policy`" --snap-dir final10_a10 --asc 10 --search 0 --anchor $act2" } }
for ($s = 0; $s -lt 6; $s++) { $jobs += ,"`"$dll`" gauntlet SawatariCoco --runs 6 --seed 100 --shard $s/6 --policy `"$policy`" --snap-dir final10_a10 --snap-act-map SawatariCoco=2 --asc 10 --search 0 --anchor" }
foreach ($c in $all.Split(",")) {
    $st = if ($c -eq "SawatariCoco") { "--relic-state `"LiveStreamingEquipment|TotalFanCount=7`"" } else { "" }
    $jobs += ,"`"$dll`" gauntlet $c --runs 40 --basic --policy `"$policy`" --asc 10 --search 0 $st"
}
RunJobs $jobs $x
New-Item -ItemType Directory -Force (Join-Path $out "dgauntlet_r10") | Out-Null
Get-ChildItem $out -Filter "dgauntlet_*.csv" | Copy-Item -Destination (Join-Path $out "dgauntlet_r10") -Force
Log "stage 2 done"

Log "stage 3: upgraded gauntlet"
$ua = Join-Path $out "upg10_A"; $ub = Join-Path $out "upg10_B"
New-Item -ItemType Directory -Force $ua, $ub | Out-Null
Get-ChildItem $out -Filter "dgauntlet_*of3.csv" | Where-Object { $mods.Split(",") -contains ($_.Name -replace '^dgauntlet_(.+)_\dof3\.csv$', '$1') } | Copy-Item -Destination $ua -Force
Get-ChildItem $out -Filter "dgauntlet_*.csv" | Remove-Item
$jobs = @()
foreach ($c in $mods.Split(",")) { for ($s = 0; $s -lt 3; $s++) { $jobs += ,"`"$dll`" gauntlet $c --runs 6 --shard $s/3 --policy `"$policy`" --snap-dir final10_a10 --asc 10 --search 0 --anchor --upgraded $act2" } }
RunJobs $jobs $x
Get-ChildItem $out -Filter "dgauntlet_*.csv" | Move-Item -Destination $ub -Force
Copy-Item (Join-Path $out "dgauntlet_r10\*.csv") $out
python upgrade_gaps.py $ua $ub | Tee-Object -FilePath $log -Append
python upgrade_p.py (Join-Path $out "final10_a10") | Tee-Object -FilePath $log -Append
Log "stage 3 done"

Log "stage 4: merge and report"
$env:PERF_RUNS = "final10_a10"
python (Join-Path $here "..\card_score\merge_dsim.py") | Tee-Object -FilePath $log -Append
python (Join-Path $here "..\card_score\build_report.py") | Tee-Object -FilePath $log -Append
Log "stage 4 done"

Log "stage 5: pick values (starter-deck pool gauntlet)"
$pv = Join-Path $out "pickvals10"; New-Item -ItemType Directory -Force $pv | Out-Null
$jobs = @()
foreach ($c in $mods.Split(",")) {
    $st = if ($c -eq "SawatariCoco") { "--relic-state `"LiveStreamingEquipment|TotalFanCount=7`"" } else { "" }
    for ($s = 0; $s -lt 3; $s++) { $jobs += ,"`"$dll`" gauntlet $c --runs 10 --shard $s/3 --base-filter zzz --base-count 0 --ctx-tag pv10 --asc 10 --search 0 --policy `"$policy`" $st" }
}
RunJobs $jobs $pv
Get-ChildItem $out -Filter "ctxgauntlet_pv10*" | Move-Item -Destination $pv -Force
$src = Join-Path $out "card_sim_values.json"
$dst = Join-Path $out "card_sim_values_r10.json"
Copy-Item $src $dst -Force
foreach ($c in $mods.Split(",")) { python revalue_char.py $c "$pv\ctxgauntlet_pv10*_${c}_*of3.csv" $dst $dst | Tee-Object -FilePath $log -Append }
Log "all done"
