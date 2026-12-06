# A/B: current late values (policy.json) vs late_values_ld11.json at late_pick_w 1/2/3. Keep this file ASCII.
param([string]$Bin = "ZD", [int]$Runs = 60, [string]$Seeds = "2000,3000,4000", [string]$Ws = "1,2,3", [string]$Lv = "late_values_ld11.json")
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$out = Join-Path $here "output"
foreach ($w in $Ws.Split(",")) {
    foreach ($s in $Seeds.Split(",")) {
        & powershell -NoProfile -File (Join-Path $here "validate.ps1") -Runs $Runs -Seed $s -Asc 10 -Bin $Bin -MaxParallel 12 `
            -PolicyA (Join-Path $out "policy.json") -PolicyB (Join-Path $out "pl_w$w.json") `
            -ExtraA "--search 0" -ExtraB "--search 0 --late-values $(Join-Path $out $Lv)" -Tag "lab_w${w}_$s" | Out-File (Join-Path $out "lab_w${w}_$s.txt") -Encoding utf8
        Write-Host "$(Get-Date -Format HH:mm:ss) w$w seed $s done"
    }
}
