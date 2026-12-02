# A10 full runs with the round-4 bot (bin AX): mahou hold, floating, Coco sets, draw-energy, pile-aware.
# Same seeds as final3_a10 (11000) for direct comparison; room snapshots feed the snapshot gauntlet.
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$out = Join-Path $here "output"
$dll = Join-Path $here "bin/AX/net9.0/HeadlessSim.dll"
$policy = Join-Path $out "policy.json"
$all = "HasumiLeia,HikamiMeruru,HoshoMago,JogasakiNoah,KurobeNanoka,NatsumeAnan,NikaidoHiro,SaekiMiria,SakurabaEma,SawatariCoco,ShitoAlisa,TachibanaSherry,TonoHanna,Ironclad,Silent,Regent,Necrobinder,Defect"
$dir = Join-Path $out "final4_a10"
New-Item -ItemType Directory -Force $dir | Out-Null
$procs = @()
foreach ($c in $all.Split(",")) {
    while (($procs | Where-Object { -not $_.HasExited }).Count -ge 13) { Start-Sleep -Seconds 2 }
    $a = "`"$dll`" run $c --runs 30 --seed 11000 --asc 10 --search 5 --room-snapshots --boss-trace --policy `"$policy`" --json `"$dir\$c.json`""
    $procs += Start-Process dotnet -ArgumentList $a -NoNewWindow -PassThru -RedirectStandardOutput "$dir\$c.log" -RedirectStandardError "$dir\$c.err"
}
$procs | ForEach-Object { $_.WaitForExit() }
