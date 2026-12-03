# Coco pick values: starter-deck gauntlet with fans = 0 (current) vs fans = $Fans (relic LiveStreamingEquipment.TotalFanCount).
# Each side: whole Coco pool gauntlet -> revalue_char.py -> full A10 runs on two seed sets. Full runs start from 0 fans as usual;
# only the bot's pick values differ. Keep this file ASCII.
param([int]$Fans = 7, [int]$GSeeds = 10, [int]$Runs = 240, [string]$Dir = "coco_fans", [string]$Bin = "CB")
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $here
$dll = "bin/$Bin/net9.0/HeadlessSim.dll"
New-Item -ItemType Directory -Force output/$Dir | Out-Null
function Log($m) { "$(Get-Date -Format HH:mm:ss) $m" | Tee-Object -FilePath "output/$Dir/progress.log" -Append }
$sides = [ordered]@{ "f0" = ""; "f$Fans" = "--relic-state LiveStreamingEquipment|TotalFanCount=$Fans" }
Log "gauntlet"
$p = @()
foreach ($s in $sides.Keys) {
    for ($k = 0; $k -lt 3; $k++) {
        $p += Start-Process dotnet -ArgumentList "$dll gauntlet SawatariCoco --runs $GSeeds --shard $k/3 --base-filter zzz --base-count 0 --ctx-tag $Dir-$s --asc 10 --search 0 --policy output/policy.json $($sides[$s])" -NoNewWindow -PassThru -RedirectStandardOutput "output/$Dir/g_${s}_$k.log"
    }
}
$p | ForEach-Object { $_.WaitForExit() }
Log "values"
foreach ($s in $sides.Keys) {
    python revalue_char.py SawatariCoco "ctxgauntlet_$Dir-${s}0_SawatariCoco_*of3.csv" "output/$Dir/values_$s.json" | Out-File -Append "output/$Dir/values.log" -Encoding utf8
}
Log "runs"
$p = @()
foreach ($s in $sides.Keys) {
    foreach ($seed in 15000, 11000) {
        $p += Start-Process dotnet -ArgumentList "$dll run SawatariCoco --runs $Runs --seed $seed --asc 10 --search 0 --policy output/policy.json --sim-values output/$Dir/values_$s.json --json output/$Dir/${s}_$seed.json" -NoNewWindow -PassThru -RedirectStandardOutput "output/$Dir/r_${s}_$seed.log"
    }
}
$p | ForEach-Object { $_.WaitForExit() }
Log "done"
