# Full-run A/B of pick-threshold variants (output/pk_*.json) vs policy.json. Keep this file ASCII.
param([string]$Bin = "ZD", [int]$Runs = 60, [string]$Seeds = "2000,3000,4000", [string]$Prefix = "pk_", [string]$Tag = "pab")
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$out = Join-Path $here "output"
foreach ($p in (Get-ChildItem $out -Filter "$Prefix*.json")) {
    $v = $p.BaseName.Substring($Prefix.Length)
    foreach ($s in $Seeds.Split(",")) {
        & powershell -NoProfile -File (Join-Path $here "validate.ps1") -Runs $Runs -Seed $s -Asc 10 -Bin $Bin -MaxParallel 12 `
            -PolicyA (Join-Path $out "policy.json") -PolicyB $p.FullName -ExtraA "--search 0" -ExtraB "--search 0" -Tag "${Tag}_${v}_$s" | Out-File (Join-Path $out "${Tag}_${v}_$s.txt") -Encoding utf8
        Write-Host "$(Get-Date -Format HH:mm:ss) $v seed $s done"
    }
}
