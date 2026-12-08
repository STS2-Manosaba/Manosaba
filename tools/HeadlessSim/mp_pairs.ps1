# Team clear rates: every pair of the 13 mod characters plays full A10 runs (idle priority). Skips pairs with a finished json (resume). Keep this file ASCII.
# Usage: mp_pairs.ps1 -Bin NJ -Runs 20 -Seed 300 -Tag mpp_a1 [-Extra "--mp-mates"]
param([string]$Bin = "NJ", [int]$Runs = 20, [int]$Seed = 300, [string]$Tag = "mpp_a1", [int]$Par = 6, [string]$Policy = "policy.json", [string]$Extra = "")
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$out = Join-Path $here "output"
$dll = Join-Path $here "bin/$Bin/net9.0/HeadlessSim.dll"
$d = Join-Path $out $Tag; New-Item -ItemType Directory -Force $d | Out-Null
$chars = "HasumiLeia,HikamiMeruru,HoshoMago,JogasakiNoah,KurobeNanoka,NatsumeAnan,NikaidoHiro,SaekiMiria,SakurabaEma,SawatariCoco,ShitoAlisa,TachibanaSherry,TonoHanna".Split(",")
$procs = @()
for ($i = 0; $i -lt $chars.Count; $i++) {
    for ($j = $i + 1; $j -lt $chars.Count; $j++) {
        $name = "$($chars[$i])+$($chars[$j])"
        if (Test-Path "$d\$name.json") { continue }
        while (($procs | Where-Object { -not $_.HasExited }).Count -ge $Par) { Start-Sleep 5 }
        $cmd = "`"$dll`" mprun $($chars[$i]),$($chars[$j]) --runs $Runs --seed $Seed --asc 10 --policy `"$(Join-Path $out $Policy)`" --json `"$d\$name.json`" $Extra"
        $p = Start-Process dotnet -ArgumentList $cmd -NoNewWindow -PassThru -WorkingDirectory $out -RedirectStandardOutput "$d\$name.log" -RedirectStandardError "$d\$name.err"
        try { $p.PriorityClass = 'Idle' } catch {}
        $procs += $p
    }
}
while (($procs | Where-Object { -not $_.HasExited }).Count -gt 0) { Start-Sleep 5 }
Write-Host "$(Get-Date -Format HH:mm:ss) done $Tag"
