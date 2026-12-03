# Hanna final candidate: (1) full runs (2) snapshot gauntlet of the changed pool cards (3) basic gauntlet for ShyGlance, all with the same overrides.
param([string]$Spec, [string]$Tag = "final", [int]$Runs = 240, [int]$Seed = 15000)
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $here
$dll = "bin/BB/net9.0/HeadlessSim.dll"
$dir = "output/hanna_check_$Tag"
New-Item -ItemType Directory -Force $dir | Out-Null
$cards = "SlipFall,NanokaPuppet,NoahPuppet,AscensionElevator,WitchIslandCanFly,Sewing,AngelsDice,HiroPuppet,AnAnPuppet"
# back up the official round-6 dgauntlet_TonoHanna_*of3.csv (same file names) and restore afterwards
New-Item -ItemType Directory -Force "$dir/official_backup" | Out-Null
Copy-Item output/dgauntlet_TonoHanna_*of3.csv "$dir/official_backup/" -Force
$p = @()
$p += Start-Process dotnet -ArgumentList "$dll run TonoHanna --runs $Runs --seed $Seed --asc 10 --search 0 --policy output/policy.json --var-override `"$Spec`" --json $dir/run.json" -NoNewWindow -PassThru -RedirectStandardOutput "$dir/run.log"
for ($s = 0; $s -lt 3; $s++) {
    $p += Start-Process dotnet -ArgumentList "$dll gauntlet TonoHanna --runs 6 --shard $s/3 --cards $cards --snap-dir final6_a10 --asc 10 --search 0 --policy output/policy.json --var-override `"$Spec`" --ctx-tag $Tag" -NoNewWindow -PassThru -RedirectStandardOutput "$dir/g$s.log"
}
$p += Start-Process dotnet -ArgumentList "$dll gauntlet TonoHanna --runs 40 --basic --ctx-tag check-$Tag --asc 10 --search 0 --policy output/policy.json --var-override `"$Spec`"" -NoNewWindow -PassThru -RedirectStandardOutput "$dir/b.log"
$p | ForEach-Object { $_.WaitForExit() }
# move snapshot-gauntlet csvs out of the official dgauntlet_* set
Move-Item output/dgauntlet_TonoHanna_*of3.csv $dir -Force
Copy-Item "$dir/official_backup/*" output/ -Force
"done"
