# One encounter with starter decks (no snapshot), several policies; logs print the baseline win rate. Keep this file ASCII.
# Usage: starter_enc_ab.ps1 -Bin OF -Enc SLITHERING_STRANGLER_NORMAL -Policies "policy.json,x.json" -Runs 100 -Tag se_x
param([string]$Bin = "OF", [string]$Enc = "SLITHERING_STRANGLER_NORMAL", [string]$Policies = "policy.json", [int]$Runs = 100, [int]$Seed = 1,
      [string]$Tag = "se", [int]$Par = 8,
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
        $cmd = "`"$dll`" gauntlet $c --only-encs $Enc --cards NONE --runs $Runs --seed $Seed --asc 10 --policy `"$(Join-Path $out $pol)`" --csv-prefix $Tag/x_$name`_"
        $p = Start-Process dotnet -ArgumentList $cmd -NoNewWindow -PassThru -WorkingDirectory $out -RedirectStandardOutput "$d\$name.log" -RedirectStandardError "$d\$name.err"
        try { $p.PriorityClass = 'Idle' } catch {}
        $procs += $p
    }
}
while (($procs | Where-Object { -not $_.HasExited }).Count -gt 0) { Start-Sleep 5 }
Write-Host "$(Get-Date -Format HH:mm:ss) done $Tag"
