# Collect late-game deck snapshots for weak characters: A0 full runs with --room-snapshots (search 0),
# so merge_snaps.py has act-2 boss decks for the act-2 snapshot gauntlet.
param(
    [string]$Characters = "TonoHanna,SakurabaEma,HikamiMeruru,HoshoMago,ShitoAlisa",
    [int]$Runs = 60,
    [int]$Seed = 30000,
    [string]$Bin = "BG",
    [string]$Tag = "late_a0"
)
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$dll = Join-Path $here "bin/$Bin/net9.0/HeadlessSim.dll"
$policy = Join-Path $here "output/policy_relicB.json"
$dir = Join-Path $here "output/$Tag"
New-Item -ItemType Directory -Force $dir | Out-Null
$procs = @()
foreach ($c in $Characters.Split(",")) {
    foreach ($half in 0, 1) {
        $s = $Seed + $half * $Runs
        $a = "`"$dll`" run $c --runs $Runs --seed $s --asc 0 --room-snapshots --policy `"$policy`" --json `"$dir\${c}_$half.json`""
        $procs += Start-Process dotnet -ArgumentList $a -NoNewWindow -PassThru -RedirectStandardOutput "$dir\${c}_$half.log" -RedirectStandardError "$dir\${c}_$half.err"
    }
}
$procs | Wait-Process
"done"
