# Combat-weight sweep on act-2 snapshot decks (falls back to act 1 when a character has few act-2 snapshots).
# Base deck rows of a one-card gauntlet = the snapshot deck itself. Keep this file ASCII.
param([string]$Bin = "ZD", [int]$Seeds = 12, [string]$Prefix = "pc_", [string]$Act = "2", [string]$Tag = "cs", [int]$Search = 0)
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$out = Join-Path $here "output"
$dll = Join-Path $here "bin/$Bin/net9.0/HeadlessSim.dll"
$mods = "HasumiLeia,HikamiMeruru,HoshoMago,JogasakiNoah,KurobeNanoka,NatsumeAnan,NikaidoHiro,SaekiMiria,SakurabaEma,SawatariCoco,ShitoAlisa,TachibanaSherry,TonoHanna".Split(",")
$d = Join-Path $out "$Tag"; New-Item -ItemType Directory -Force $d | Out-Null
foreach ($p in (Get-ChildItem $out -Filter "$Prefix*.json")) {
    $v = $p.BaseName.Substring($Prefix.Length)
    $procs = @()
    foreach ($c in $mods) {
        while (($procs | Where-Object { -not $_.HasExited }).Count -ge 12) { Start-Sleep 2 }
        $procs += Start-Process dotnet -ArgumentList "`"$dll`" gauntlet $c --runs $Seeds --policy `"$($p.FullName)`" --snap-dir final11_a10 --snap-act-all $Act --asc 10 --search $Search --anchor --cards ForgeSpear --csv-prefix $Tag-$v`_" -NoNewWindow -PassThru -WorkingDirectory $d -RedirectStandardOutput "$d\$v-$c.log" -RedirectStandardError "$d\$v-$c.err"
    }
    $procs | ForEach-Object { $_.WaitForExit() }
    Get-ChildItem $out -Filter "$Tag-$v`_*.csv" | Move-Item -Destination $d -Force
    Write-Host "$(Get-Date -Format HH:mm:ss) $v done"
}
