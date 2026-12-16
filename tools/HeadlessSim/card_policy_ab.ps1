# Card-forced policy A/B: every run starts with -Card in the deck (`card` mode), one process per character x policy.
# Compares the "+card" summary lines across policies (same seeds). Keep this file ASCII.
# Usage: card_policy_ab.ps1 -Bin SL -Card FutureOfPotions -Policies "policy.json,fop1.json" -Runs 40 -Seed 40000 -Tag cpa_fop
param([string]$Bin = "SL", [string]$Card = "FutureOfPotions", [string]$Policies = "policy.json", [int]$Runs = 40, [int]$Seed = 40000,
      [string]$Tag = "cpa", [int]$Par = 13, [string]$Extra = "",
      [string]$Chars = "HasumiLeia,HoshoMago,JogasakiNoah,KurobeNanoka,NatsumeAnan,NikaidoHiro,SaekiMiria,SakurabaEma,SawatariCoco,ShitoAlisa,TachibanaSherry,TonoHanna")
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$out = Join-Path $here "output"
$dll = Join-Path $here "bin/$Bin/net9.0/HeadlessSim.dll"
$d = Join-Path $out $Tag; New-Item -ItemType Directory -Force $d | Out-Null
$procs = @()
foreach ($pol in $Policies.Split(",")) {
    foreach ($c in $Chars.Split(",")) {
        $name = "$($pol.Replace('.json',''))__$c"
        while (($procs | Where-Object { -not $_.HasExited }).Count -ge $Par) { Start-Sleep 2 }
        $cmd = "`"$dll`" card $c --card $Card --runs $Runs --seed $Seed --asc 10 --policy `"$(Join-Path $out $pol)`" $Extra"
        $p = Start-Process dotnet -ArgumentList $cmd -NoNewWindow -PassThru -WorkingDirectory $out -RedirectStandardOutput "$d\$name.log" -RedirectStandardError "$d\$name.err"
        try { $p.PriorityClass = 'Idle' } catch {}
        $procs += $p
    }
}
while (($procs | Where-Object { -not $_.HasExited }).Count -gt 0) { Start-Sleep 5 }
Write-Host "$(Get-Date -Format HH:mm:ss) done $Tag"
