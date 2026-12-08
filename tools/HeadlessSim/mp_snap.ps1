# P3 team snapshots: for every mod character, multiplayer runs with K random teammates and room snapshots (idle priority). Keep this file ASCII.
param([string]$Bin = "MX", [int]$Runs = 60, [int]$Seed = 1000, [int]$Mates = 1, [string]$Dir = "mpsnap", [int]$Par = 6)
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$out = Join-Path $here "output"
$dll = Join-Path $here "bin/$Bin/net9.0/HeadlessSim.dll"
$d = Join-Path $out $Dir; New-Item -ItemType Directory -Force $d | Out-Null
$mods = "HasumiLeia,HikamiMeruru,HoshoMago,JogasakiNoah,KurobeNanoka,NatsumeAnan,NikaidoHiro,SaekiMiria,SakurabaEma,SawatariCoco,ShitoAlisa,TachibanaSherry,TonoHanna".Split(",")
$procs = @()
foreach ($c in $mods) {
    while (($procs | Where-Object { -not $_.HasExited }).Count -ge $Par) { Start-Sleep 2 }
    $p = Start-Process dotnet -ArgumentList "`"$dll`" mprun $c --random-mates $Mates --runs $Runs --seed $Seed --asc 10 --policy `"$(Join-Path $out 'policy.json')`" --room-snapshots --json `"$d\$c.json`"" -NoNewWindow -PassThru -WorkingDirectory $out -RedirectStandardOutput "$d\$c.log" -RedirectStandardError "$d\$c.err"
    try { $p.PriorityClass = 'Idle' } catch {}
    $procs += $p
}
$procs | ForEach-Object { $_.WaitForExit() }
Write-Host "$(Get-Date -Format HH:mm:ss) done $Dir"
