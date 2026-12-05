# Fixed-deck A/B for the drawback_rule cards (FinalCountdown / Justice / BookOfGreatOldOnes), plain and upgraded. Keep this file ASCII.
# Output: output/db_{A,B}_{n,u}/dgauntlet_*.csv ; then: python power_ab_report.py output/db_A_n output/db_B_n all
param([string]$Bin = "FC", [int]$Runs = 30, [string]$PolicyB = "output/policy_drawback.json", [string]$Tag = "db", [switch]$SkipA, [string]$Only = "")
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$out = Join-Path $here "output"
$dll = Join-Path $here "bin/$Bin/net9.0/HeadlessSim.dll"
$jobs = @(@("ShitoAlisa", "FinalCountdown"), @("HoshoMago", "Justice"), @("NatsumeAnan", "BookOfGreatOldOnes"))
if ($Only) { $jobs = @($jobs | Where-Object { $_[0] -eq $Only }) }
Set-Location $here
New-Item -ItemType Directory -Force (Join-Path $out "dgauntlet_hold") | Out-Null
Get-ChildItem $out -Filter "dgauntlet_*.csv" | Move-Item -Destination (Join-Path $out "dgauntlet_hold") -Force
foreach ($pol in @(@("A", "output/policy.json"), @("B", $PolicyB))) {
    if ($SkipA -and $pol[0] -eq "A") { continue }
    foreach ($u in @(@("n", ""), @("u", "--upgraded"))) {
        $procs = @()
        foreach ($j in $jobs) {
            for ($s = 0; $s -lt 1; $s++) {
                $a = "`"$dll`" gauntlet $($j[0]) --runs $Runs --cards $($j[1]) --snap-dir final8_a10 --asc 10 --search 0 --policy $($pol[1]) $($u[1])"
                $procs += Start-Process dotnet -ArgumentList $a -NoNewWindow -PassThru -RedirectStandardOutput "$out\db_$($j[0])_$s.log" -RedirectStandardError "$out\db_$($j[0])_$s.err"
            }
        }
        $procs | ForEach-Object { $_.WaitForExit() }
        $d = Join-Path $out "$($Tag)_$($pol[0])_$($u[0])"; New-Item -ItemType Directory -Force $d | Out-Null
        Get-ChildItem $out -Filter "dgauntlet_*.csv" | Move-Item -Destination $d -Force
    }
}
Get-ChildItem (Join-Path $out "dgauntlet_hold") -Filter "*.csv" | Move-Item -Destination $out -Force
foreach ($u in "n", "u") { python power_ab_report.py "$out\db_A_$u" "$out\$($Tag)_B_$u" all }
