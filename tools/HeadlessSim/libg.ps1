# Event-fight gauntlet: library fight + act-2 normals on act-2 snapshot decks, per character. Keep this file ASCII.
param([string]$Bin = "ZJ", [int]$Runs = 40, [int]$Par = 6, [string]$Tag = "libg", [string]$Extra = "MANOSABA-ANOMALOUS_LIBRARY_ENCOUNTER", [string]$Policy = "policy.json", [string]$Normals = ",EXOSKELETONS_NORMAL,SPINY_TOAD_NORMAL,MYTES_NORMAL,HUNTER_KILLER_NORMAL,BOWLBUGS_NORMAL,CHOMPERS_NORMAL")
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$out = Join-Path $here "output"
$dll = Join-Path $here "bin/$Bin/net9.0/HeadlessSim.dll"
$encs = "$Extra$Normals"
$mods = "HasumiLeia,HikamiMeruru,HoshoMago,JogasakiNoah,KurobeNanoka,NatsumeAnan,NikaidoHiro,SaekiMiria,SakurabaEma,SawatariCoco,ShitoAlisa,TachibanaSherry,TonoHanna".Split(",")
$d = Join-Path $out $Tag; New-Item -ItemType Directory -Force $d | Out-Null
$procs = @()
foreach ($c in $mods) {
    while (($procs | Where-Object { -not $_.HasExited }).Count -ge $Par) { Start-Sleep 2 }
    $p = Start-Process dotnet -ArgumentList "`"$dll`" gauntlet $c --policy `"$(Join-Path $out $Policy)`" --runs $Runs --snap-dir final11_a10 --snap-act-all 2 --asc 10 --search 0 --anchor --cards ForgeSpear --only-encs $encs --csv-prefix $Tag`_" -NoNewWindow -PassThru -WorkingDirectory $d -RedirectStandardOutput "$d\$c.log" -RedirectStandardError "$d\$c.err"
    try { $p.PriorityClass = 'Idle' } catch {}
    $procs += $p
}
$procs | ForEach-Object { $_.WaitForExit() }
Get-ChildItem $out -Filter "$Tag`_*.csv" | Move-Item -Destination $d -Force
Write-Host "$(Get-Date -Format HH:mm:ss) done"
