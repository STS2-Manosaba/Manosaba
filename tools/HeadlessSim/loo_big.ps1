# Larger leave-one-out gauntlet for synergy learning: act-2 elite + boss snapshot decks. Keep this file ASCII.
# Output: output/<Tag>/loogauntlet_*.csv
param([string]$Bin = "FA", [string]$Snap = "final8_a10", [int]$Runs = 120, [string]$Tag = "loo2")
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$out = Join-Path $here "output"
$dll = Join-Path $here "bin/$Bin/net9.0/HeadlessSim.dll"
$policy = Join-Path $out "policy.json"
$mods = "HasumiLeia,HikamiMeruru,HoshoMago,JogasakiNoah,KurobeNanoka,NatsumeAnan,NikaidoHiro,SaekiMiria,SakurabaEma,SawatariCoco,ShitoAlisa,TachibanaSherry,TonoHanna"
$d = Join-Path $out $Tag; New-Item -ItemType Directory -Force $d | Out-Null
Set-Location $here
$procs = @(); $i = 0
foreach ($c in $mods.Split(",")) {
    for ($s = 0; $s -lt 4; $s++) {
        while (($procs | Where-Object { -not $_.HasExited }).Count -ge 13) { Start-Sleep -Seconds 2 }
        $a = "`"$dll`" gauntlet $c --runs $Runs --seed 500 --shard $s/4 --snap-dir $Snap --snap-act-all 2 --snap-rooms Elite,Boss --loo --asc 10 --search 0 --policy `"$policy`""
        $procs += Start-Process dotnet -ArgumentList $a -NoNewWindow -PassThru -RedirectStandardOutput "$d\job$i.log" -RedirectStandardError "$d\job$i.err"
        $i++
    }
}
$procs | ForEach-Object { $_.WaitForExit() }
Get-ChildItem $out -Filter "loogauntlet_*.csv" | Move-Item -Destination $d -Force
Write-Host "$(Get-Date -Format HH:mm:ss) done"
