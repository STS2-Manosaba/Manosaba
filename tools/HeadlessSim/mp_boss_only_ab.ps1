# Multiplayer: one boss, team snapshots (output/<Dir>/<Char>.json) before that act's boss, several policies. Keep this file ASCII.
# Usage: mp_boss_only_ab.ps1 -Bin NY -Enc TEST_SUBJECT_BOSS -Act 3 -Policies "policy.json,mp_x.json" -Runs 30 -Tag mbo_x
param([string]$Bin = "NY", [string]$Enc = "TEST_SUBJECT_BOSS", [int]$Act = 3, [string]$Policies = "policy.json", [int]$Runs = 30, [int]$Seed = 1,
      [string]$Tag = "mbo", [string]$Extra = "", [int]$Par = 8, [string]$Dir = "mpsnap",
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
        $cmd = "`"$dll`" mpgauntlet $c --team-dir $Dir --snap-act $Act --only-encs $Enc --cards NONE --runs $Runs --seed $Seed --asc 10 --policy `"$(Join-Path $out $pol)`" --csv-prefix $Tag/x_$name`_ $Extra"
        $p = Start-Process dotnet -ArgumentList $cmd -NoNewWindow -PassThru -WorkingDirectory $out -RedirectStandardOutput "$d\$name.log" -RedirectStandardError "$d\$name.err"
        try { $p.PriorityClass = 'Idle' } catch {}
        $procs += $p
    }
}
while (($procs | Where-Object { -not $_.HasExited }).Count -gt 0) { Start-Sleep 5 }
Write-Host "$(Get-Date -Format HH:mm:ss) done $Tag"
