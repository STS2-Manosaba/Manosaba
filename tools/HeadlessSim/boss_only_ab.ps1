# One boss, solo snapshot decks before that act's boss, several policies; prints baseline win rate per char/policy. Keep this file ASCII.
# Usage: boss_only_ab.ps1 -Bin NT -Enc THE_INSATIABLE_BOSS -Act 2 -Policies "policy.json,mp_x.json" -Runs 40 -Tag bo_sand
param([string]$Bin = "NT", [string]$Enc = "THE_INSATIABLE_BOSS", [int]$Act = 2, [string]$Policies = "policy.json", [int]$Runs = 40, [int]$Seed = 1,
      [string]$Tag = "bo", [string]$Extra = "", [int]$Par = 8, [string]$Snap = "snap_a10",
      [string]$Chars = "HasumiLeia,HikamiMeruru,HoshoMago,JogasakiNoah,KurobeNanoka,NatsumeAnan,NikaidoHiro,SaekiMiria,SakurabaEma,SawatariCoco,ShitoAlisa,TachibanaSherry,TonoHanna")
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$out = Join-Path $here "output"
$dll = Join-Path $here "bin/$Bin/net9.0/HeadlessSim.dll"
$d = Join-Path $out $Tag; New-Item -ItemType Directory -Force $d | Out-Null
$procs = @()
foreach ($pol in $Policies.Split(",")) {
    foreach ($c in $Chars.Split(",")) {
        $name = "$($pol.Replace('.json',''))__$c"
        while (($procs | Where-Object { -not $_.HasExited }).Count -ge $Par) { Start-Sleep 2 }
        $ex = $Extra.Replace("{C}", $c)   # {C} in -Extra = this character (per-process output files)
        $cmd = "`"$dll`" gauntlet $c --snap-dir $Snap --snap-act-all $Act --only-encs $Enc --cards NONE --runs $Runs --seed $Seed --asc 10 --policy `"$(Join-Path $out $pol)`" --csv-prefix $Tag/x_$name`_ $ex"
        $p = Start-Process dotnet -ArgumentList $cmd -NoNewWindow -PassThru -WorkingDirectory $out -RedirectStandardOutput "$d\$name.log" -RedirectStandardError "$d\$name.err"
        try { $p.PriorityClass = 'Idle' } catch {}
        $procs += $p
    }
}
while (($procs | Where-Object { -not $_.HasExited }).Count -gt 0) { Start-Sleep 5 }
Write-Host "$(Get-Date -Format HH:mm:ss) done $Tag"
