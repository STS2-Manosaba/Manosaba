# Hanna effect-redesign variants with re-valuation loop (sim only).
# Each variant: for $Iters rounds { starter gauntlet of the whole Hanna pool with the variant -> new pick values -> full runs with those values }.
# Variants are card-var codes joined by '+'; "base" = current game build. Keep this file ASCII.
# -MaxParallel limits concurrent sim processes; every process runs at Idle priority so the desktop stays responsive.
param([string]$Vars = "base|diw_draw2|sew_tutor|fly_energy|devil_dmg|angel_draw|diw_draw2+sew_tutor+fly_energy+devil_dmg+angel_draw",
      [int]$Runs = 240, [int]$Seed = 15000, [int]$GSeeds = 10, [int]$Iters = 2, [string]$Dir = "hanna_rd1", [string]$Bin = "BE",
      [int]$MaxParallel = 12, [int]$StartIter = 1)
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $here
$dll = "bin/$Bin/net9.0/HeadlessSim.dll"
$list = $Vars.Split("|", [StringSplitOptions]::RemoveEmptyEntries)
New-Item -ItemType Directory -Force output/$Dir | Out-Null
function Log($m) { "$(Get-Date -Format HH:mm:ss) $m" | Tee-Object -FilePath "output/$Dir/progress.log" -Append }

# variant syntax: codes[#Card=cost;Card=cost]  e.g. diw_draw1+leia_vuln2#DreamsInjuredWings=0
function Get-CardArgs($v) {
    if ($v -eq "base") { return "" }
    $parts = $v.Split("#")
    $a = if ($parts[0]) { "--card-var $($parts[0])" } else { "" }
    if ($parts.Count -gt 1) { $a += " --cost-override `"$($parts[1])`"" }
    return $a
}

# run a list of @(args, log) jobs with at most $MaxParallel at once, Idle priority
function Run-Jobs($jobs) {
    $running = @()
    foreach ($j in $jobs) {
        while (@($running | Where-Object { -not $_.HasExited }).Count -ge $MaxParallel) { Start-Sleep -Seconds 5 }
        $p = Start-Process dotnet -ArgumentList "$dll $($j[0])" -NoNewWindow -PassThru -RedirectStandardOutput $j[1]
        try { $p.PriorityClass = "Idle" } catch {}
        $running += $p
    }
    $running | ForEach-Object { $_.WaitForExit() }
}

for ($it = $StartIter; $it -le $Iters; $it++) {
    Log "iter $it gauntlet"
    $jobs = @()
    foreach ($v in $list) {
        $cv = Get-CardArgs $v
        $sv = if ($it -eq 1) { "" } else { "--sim-values output/$Dir/values_${v}_$($it - 1).json" }
        for ($s = 0; $s -lt 3; $s++) {
            $jobs += , @("gauntlet TonoHanna --runs $GSeeds --shard $s/3 --base-filter zzz --base-count 0 --ctx-tag $Dir-$v-$it --asc 10 --search 0 --policy output/policy.json $cv $sv", "output/$Dir/g_${v}_${it}_$s.log")
        }
    }
    Run-Jobs $jobs
    Log "iter $it values"
    foreach ($v in $list) {
        python revalue_char.py TonoHanna "ctxgauntlet_$Dir-$v-${it}0_TonoHanna_*of3.csv" "output/$Dir/values_${v}_$it.json" | Out-File -Append "output/$Dir/values.log" -Encoding utf8
    }
    Log "iter $it runs"
    New-Item -ItemType Directory -Force output/$Dir/it$it | Out-Null
    $jobs = @()
    foreach ($v in $list) {
        $cv = Get-CardArgs $v
        $jobs += , @("run TonoHanna --runs $Runs --seed $Seed --asc 10 --search 0 --policy output/policy.json $cv --sim-values output/$Dir/values_${v}_$it.json --json output/$Dir/it$it/$v.json", "output/$Dir/r_${v}_$it.log")
    }
    Run-Jobs $jobs
}
Log "done"
