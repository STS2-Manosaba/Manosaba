# Hanna card-pool balance variants (sim only, via --var-override). Full A10 runs per variant; output/<Dir>/base.json = current game build, same seeds.
# Keep this file ASCII: Windows PowerShell 5.1 reads BOM-less UTF-8 as ANSI and can swallow the next line.
param([int]$Runs = 240, [int]$Seed = 15000, [string]$Dir = "hanna_pool1", [int]$Batch = 1)
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $here
$dll = "bin/BB/net9.0/HeadlessSim.dll"
$plan = [ordered]@{
    "elev"   = "AscensionElevator.BaseMultiplier=3"
    "fly"    = "WitchIslandCanFly.Block=11"
    "sew"    = "Sewing.Block=9"
    "angel"  = "AngelsDice.BlockMultiplier=3"
    "slip"   = "SlipFall.Damage=6"
    "nanoka" = "NanokaPuppet.CalculationBase=9"
}
$all = ($plan.Values -join ";")
$plan["all"] = $all
if ($Batch -eq 3) {
    $core = "$all;ShyGlance.Damage=6;HiroPuppet.Damage=8"
    $plan = [ordered]@{
        "core+nx3"       = "$core;NanokaPuppet.ExtraDamage=3"
        "core+noah9"     = "$core;NoahPuppet.Block=9"
        "core+nx3+noah9" = "$core;NanokaPuppet.ExtraDamage=3;NoahPuppet.Block=9"
        "all+shy6+nx3"   = "$all;ShyGlance.Damage=6;NanokaPuppet.ExtraDamage=3"
    }
}
if ($Batch -eq 2) {
    $plan = [ordered]@{
        "shy5"          = "ShyGlance.Damage=5"
        "shy6"          = "ShyGlance.Damage=6"
        "all+shy5"      = "$all;ShyGlance.Damage=5"
        "all+shy6"      = "$all;ShyGlance.Damage=6"
        "all+hiro8"     = "$all;HiroPuppet.Damage=8"
        "all+shy6+hiro8" = "$all;ShyGlance.Damage=6;HiroPuppet.Damage=8"
    }
}
New-Item -ItemType Directory -Force output/$Dir | Out-Null
$procs = @()
foreach ($tag in $plan.Keys) {
    $spec = $plan[$tag]
    $procs += Start-Process dotnet -ArgumentList "$dll run TonoHanna --runs $Runs --seed $Seed --asc 10 --search 0 --policy output/policy.json --var-override `"$spec`" --json output/$Dir/$tag.json" -NoNewWindow -PassThru -RedirectStandardOutput "output/$Dir/$tag.run.log"
}
$procs | ForEach-Object { $_.WaitForExit() }
"done"
