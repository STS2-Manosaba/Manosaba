# Multiplayer A/B: each team runs the same seeds with policy A and policy B (idle priority). Keep this file ASCII.
# Usage: mp_ab.ps1 -Bin MP -A policy.json -B mp_x.json -Tag mpa -Runs 30 -Seed 100
param([string]$Bin = "MP", [string]$A = "policy.json", [string]$B = "", [string]$Tag = "mpa", [int]$Runs = 30, [int]$Seed = 100, [int]$Par = 6, [string]$ExtraA = "", [string]$ExtraB = "",
      [string]$Teams = "TachibanaSherry+JogasakiNoah;KurobeNanoka+HikamiMeruru;SawatariCoco+NikaidoHiro;TonoHanna+SakurabaEma;HasumiLeia+NatsumeAnan;ShitoAlisa+SaekiMiria;HoshoMago+JogasakiNoah")
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$out = Join-Path $here "output"
$dll = Join-Path $here "bin/$Bin/net9.0/HeadlessSim.dll"
$d = Join-Path $out $Tag; New-Item -ItemType Directory -Force $d | Out-Null
$jobs = @()
foreach ($t in $Teams.Split(";")) {
    $chars = $t.Replace("+", ",")
    foreach ($side in @("A", "B")) {
        $pol = if ($side -eq "A") { $A } else { $B }
        if ($pol -eq "") { continue }
        $jobs += [pscustomobject]@{ Team = $t; Side = $side; Chars = $chars; Pol = $pol }
    }
}
$procs = @()
foreach ($j in $jobs) {
    while (($procs | Where-Object { -not $_.HasExited }).Count -ge $Par) { Start-Sleep 2 }
    $name = "$($j.Side)_$($j.Team)"
    $p = Start-Process dotnet -ArgumentList "`"$dll`" mprun $($j.Chars) --runs $Runs --seed $Seed --asc 10 --policy `"$(Join-Path $out $j.Pol)`" --json `"$d\$name.json`" $(if ($j.Side -eq 'A') { $ExtraA } else { $ExtraB })" -NoNewWindow -PassThru -WorkingDirectory $out -RedirectStandardOutput "$d\$name.log" -RedirectStandardError "$d\$name.err"
    try { $p.PriorityClass = 'Idle' } catch {}
    $procs += $p
}
while (($procs | Where-Object { -not $_.HasExited }).Count -gt 0) { Start-Sleep 5 }
Write-Host "$(Get-Date -Format HH:mm:ss) done $Tag"
