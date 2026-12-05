# Stage gauntlets (act 1/2/3 snapshot decks for every character) + leave-one-out gauntlet. Keep this file ASCII.
# Output: output/stage_a1, stage_a2, stage_a3 (dgauntlet_*.csv), output/loo (loogauntlet_*.csv)
# Official dgauntlet_*.csv in output/ are restored from dgauntlet_r8 afterwards.
param([string]$Bin = "EZ", [string]$Snap = "final8_a10", [int]$LooRuns = 40)
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$out = Join-Path $here "output"
$dll = Join-Path $here "bin/$Bin/net9.0/HeadlessSim.dll"
$policy = Join-Path $out "policy.json"
$mods = "HasumiLeia,HikamiMeruru,HoshoMago,JogasakiNoah,KurobeNanoka,NatsumeAnan,NikaidoHiro,SaekiMiria,SakurabaEma,SawatariCoco,ShitoAlisa,TachibanaSherry,TonoHanna"
$all = "$mods,Ironclad,Silent,Regent,Necrobinder,Defect"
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
Get-ChildItem $out -Filter "dgauntlet_*.csv" | Remove-Item
$jobs = @()
foreach ($c in $mods.Split(",")) { for ($s = 0; $s -lt 4; $s++) { $jobs += ,"`"$dll`" gauntlet $c --runs $LooRuns --shard $s/4 --snap-dir $Snap --snap-act-all 2 --loo --asc 10 --search 0 --policy `"$policy`"" } }
$ld = Join-Path $out "loo"; New-Item -ItemType Directory -Force $ld | Out-Null
RunJobs $jobs $ld
Get-ChildItem $out -Filter "loogauntlet_*.csv" | Move-Item -Destination $ld -Force
Write-Host "$(Get-Date -Format HH:mm:ss) loo done"
foreach ($a in 1, 2, 3) {
    $d = Join-Path $out "stage_a$a"; New-Item -ItemType Directory -Force $d | Out-Null
    $jobs = @()
    foreach ($c in $all.Split(",")) { for ($s = 0; $s -lt 3; $s++) { $jobs += ,"`"$dll`" gauntlet $c --runs 6 --shard $s/3 --policy `"$policy`" --snap-dir $Snap --snap-act-all $a --asc 10 --search 0 --anchor" } }
    RunJobs $jobs $d
    Get-ChildItem $out -Filter "dgauntlet_*.csv" | Move-Item -Destination $d -Force
    Write-Host "$(Get-Date -Format HH:mm:ss) stage $a done"
}
Copy-Item (Join-Path $out "dgauntlet_r8\*.csv") $out
