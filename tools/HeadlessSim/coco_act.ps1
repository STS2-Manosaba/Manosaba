# Coco act-aware pick values: starter-deck pool gauntlet at the typical fan count of each act (act1 ~7, act2 ~22, act3 ~37;
# act-boss medians 14 / 30 / 43), re-valued per act -> output/<Dir>/act_values.json {SawatariCoco: {card: [a1, a2, a3]}}.
# The bot picks with the mean over the remaining acts. Then A/B: full runs with vs without the act values. Keep this file ASCII.
param([int]$GSeeds = 10, [int]$Runs = 240, [string]$Dir = "coco_act", [string]$Bin = "CC", [string]$FanList = "7,22,37")
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $here
$dll = "bin/$Bin/net9.0/HeadlessSim.dll"
$fans = $FanList.Split(",")
New-Item -ItemType Directory -Force output/$Dir | Out-Null
function Log($m) { "$(Get-Date -Format HH:mm:ss) $m" | Tee-Object -FilePath "output/$Dir/progress.log" -Append }
Log "gauntlet at fans $FanList"
$p = @()
foreach ($f in $fans) {
    for ($k = 0; $k -lt 3; $k++) {
        $p += Start-Process dotnet -ArgumentList "$dll gauntlet SawatariCoco --runs $GSeeds --shard $k/3 --base-filter zzz --base-count 0 --ctx-tag $Dir-f$f --asc 10 --search 0 --policy output/policy.json --relic-state `"LiveStreamingEquipment|TotalFanCount=$f`"" -NoNewWindow -PassThru -RedirectStandardOutput "output/$Dir/g_f${f}_$k.log"
    }
}
$p | ForEach-Object { $_.WaitForExit() }
Log "values"
foreach ($f in $fans) {
    python revalue_char.py SawatariCoco "ctxgauntlet_$Dir-f${f}0_SawatariCoco_*of3.csv" "output/$Dir/values_f$f.json" | Out-File -Append "output/$Dir/values.log" -Encoding utf8
}
$files = ($fans | ForEach-Object { "output/$Dir/values_f$_.json" }) -join ","
python -c "import json; fs='$files'.split(','); vs=[json.load(open(f,encoding='utf-8'))['SawatariCoco'] for f in fs]; ks=sorted(set().union(*vs)); out={'SawatariCoco':{k:[v.get(k,1.0) for v in vs] for k in ks}}; json.dump(out,open('output/$Dir/act_values.json','w',encoding='utf-8'),ensure_ascii=False,indent=1); print(len(ks),'cards')" | Out-File -Append "output/$Dir/values.log" -Encoding utf8
Log "runs"
$p = @()
foreach ($seed in 15000, 11000) {
    $p += Start-Process dotnet -ArgumentList "$dll run SawatariCoco --runs $Runs --seed $seed --asc 10 --search 0 --policy output/policy.json --no-act-values --json output/$Dir/A_$seed.json" -NoNewWindow -PassThru -RedirectStandardOutput "output/$Dir/rA_$seed.log"
    $p += Start-Process dotnet -ArgumentList "$dll run SawatariCoco --runs $Runs --seed $seed --asc 10 --search 0 --policy output/policy.json --act-values output/$Dir/act_values.json --json output/$Dir/B_$seed.json" -NoNewWindow -PassThru -RedirectStandardOutput "output/$Dir/rB_$seed.log"
}
$p | ForEach-Object { $_.WaitForExit() }
Log "done"
