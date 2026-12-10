# Boss turn traces: a few teams plus each member solo, same seeds, --boss-trace. Keep this file ASCII.
param([string]$Bin = "NR", [int]$Runs = 30, [int]$Seed = 1800, [string]$Tag = "mpt_boss", [int]$Par = 8,
      [string]$Teams = "TachibanaSherry+JogasakiNoah;HasumiLeia+NatsumeAnan;SawatariCoco+NikaidoHiro;KurobeNanoka+HoshoMago")
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$out = Join-Path $here "output"
$dll = Join-Path $here "bin/$Bin/net9.0/HeadlessSim.dll"
$d = Join-Path $out $Tag; New-Item -ItemType Directory -Force $d | Out-Null
$jobs = @()
foreach ($t in $Teams.Split(";")) {
    $jobs += [pscustomobject]@{ Name = "team_$t"; Chars = $t.Replace("+", ",") }
    foreach ($c in $t.Split("+")) { $jobs += [pscustomobject]@{ Name = "solo_$c"; Chars = $c } }
}
$procs = @()
foreach ($j in $jobs) {
    if (Test-Path "$d\$($j.Name).json") { continue }
    while (($procs | Where-Object { -not $_.HasExited }).Count -ge $Par) { Start-Sleep 2 }
    $p = Start-Process dotnet -ArgumentList "`"$dll`" mprun $($j.Chars) --runs $Runs --seed $Seed --asc 10 --boss-trace --policy `"$(Join-Path $out 'policy.json')`" --json `"$d\$($j.Name).json`"" -NoNewWindow -PassThru -WorkingDirectory $out -RedirectStandardOutput "$d\$($j.Name).log" -RedirectStandardError "$d\$($j.Name).err"
    try { $p.PriorityClass = 'Idle' } catch {}
    $procs += $p
}
while (($procs | Where-Object { -not $_.HasExited }).Count -gt 0) { Start-Sleep 5 }
Write-Host "$(Get-Date -Format HH:mm:ss) done $Tag"
