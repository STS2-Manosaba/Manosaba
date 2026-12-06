# Round 11: late-game pick values with --loss-depth. Keep this file ASCII.
# 1. A10 full runs with the current bot -> output/final11_a10 (room snapshots)
# 2. Snapshot gauntlets with --loss-depth: act-1 boss decks (early) and act-2 boss decks (late),
#    plus act-3 boss decks for the strong characters -> output/ld11_a1, ld11_a2, ld11_a3
# late_values.py then compares early vs late per card.
param([string]$Bin = "ZC", [int]$Seeds = 6, [string]$Stages = "1,2")
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$out = Join-Path $here "output"
$dll = Join-Path $here "bin/$Bin/net9.0/HeadlessSim.dll"
$policy = Join-Path $out "policy.json"
$mods = "HasumiLeia,HikamiMeruru,HoshoMago,JogasakiNoah,KurobeNanoka,NatsumeAnan,NikaidoHiro,SaekiMiria,SakurabaEma,SawatariCoco,ShitoAlisa,TachibanaSherry,TonoHanna"
$all = "$mods,Ironclad,Silent,Regent,Necrobinder,Defect"
$strong = "JogasakiNoah,KurobeNanoka,TachibanaSherry,SawatariCoco,NatsumeAnan,SaekiMiria"
$log = Join-Path $out "late11.log"
function Log($m) { "$(Get-Date -Format HH:mm:ss) $m" | Out-File -FilePath $log -Append -Encoding ascii; Write-Host $m }
function RunJobs($jobs, $dir) {
    $procs = @(); $i = 0
    foreach ($a in $jobs) {
        while (($procs | Where-Object { -not $_.HasExited }).Count -ge 12) { Start-Sleep -Seconds 2 }
        $procs += Start-Process dotnet -ArgumentList $a -NoNewWindow -PassThru -WorkingDirectory $dir -RedirectStandardOutput "$dir\job$i.log" -RedirectStandardError "$dir\job$i.err"
        $i++
    }
    $procs | ForEach-Object { $_.WaitForExit() }
}
Set-Location $here
$st = $Stages.Split(",")

if ($st -contains "1") {
    Log "stage 1: full runs"
    $dir = Join-Path $out "final11_a10"
    New-Item -ItemType Directory -Force $dir | Out-Null
    $jobs = @()
    foreach ($c in $all.Split(",")) { $jobs += ,"`"$dll`" run $c --runs 60 --seed 12000 --asc 10 --search 0 --room-snapshots --policy `"$policy`" --json `"$dir\$c.json`"" }
    RunJobs $jobs $dir
    Log "stage 1 done"
}

function SnapStage($act, $chars, $tag) {
    Log "snapshot gauntlet act $act ($tag)"
    $d = Join-Path $out $tag
    New-Item -ItemType Directory -Force $d | Out-Null
    Get-ChildItem $out -Filter "dgauntlet_*.csv" | Remove-Item
    $jobs = @()
    foreach ($c in $chars.Split(",")) { for ($s = 0; $s -lt 3; $s++) { $jobs += ,"`"$dll`" gauntlet $c --runs $Seeds --shard $s/3 --policy `"$policy`" --snap-dir final11_a10 --snap-act-all $act --asc 10 --search 0 --loss-depth" } }
    RunJobs $jobs $d
    Get-ChildItem $out -Filter "dgauntlet_*.csv" | Move-Item -Destination $d -Force
    Log "act $act done"
}
if ($st -contains "2") {
    SnapStage 1 $mods "ld11_a1"
    SnapStage 2 $mods "ld11_a2"
    SnapStage 3 $strong "ld11_a3"
    Copy-Item (Join-Path $out "dgauntlet_r8\*.csv") $out
}
Log "all done"
