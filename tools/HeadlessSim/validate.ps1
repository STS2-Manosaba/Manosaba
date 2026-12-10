# 完整一局 A/B 驗證：同種子下比較兩組 policy（可選擇是否使用 play_bias）。
# 用法：powershell -File validate.ps1 -Runs 30 -Seed 2000 -PolicyA "" -PolicyB output/policy.json [-NoBiasA] [-NoBiasB]
param(
    [int]$Runs = 30,
    [int]$Seed = 2000,
    [string]$PolicyA = "",
    [string]$PolicyB = "",
    [switch]$NoBiasA,
    [switch]$NoBiasB,
    [string]$Tag = "val",
    [int]$MaxParallel = 13,
    [int]$Asc = 0,
    [string]$ExtraA = "",
    [string]$ExtraB = "",
    [string]$Bin = "G",
    [string]$BinB = "",
    [string]$Only = ""
)
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$dll = Join-Path $here "bin/$Bin/net9.0/HeadlessSim.dll"
$o = Join-Path $here "output/$Tag"
New-Item -ItemType Directory -Force $o | Out-Null
$empty = Join-Path $o "empty.json"
Set-Content $empty "{}" -Encoding ascii
if (-not $PolicyA) { $PolicyA = $empty }
if (-not $PolicyB) { $PolicyB = $empty }
$chars = "HasumiLeia,HikamiMeruru,HoshoMago,JogasakiNoah,KurobeNanoka,NatsumeAnan,NikaidoHiro,SaekiMiria,SakurabaEma,SawatariCoco,ShitoAlisa,TachibanaSherry,TonoHanna".Split(",")
if ($Only) { $chars = $Only.Split(",") }
$jobs = @()
foreach ($c in $chars) {
    $jobs += ,@("A", $c, $PolicyA, $NoBiasA.IsPresent)
    $jobs += ,@("B", $c, $PolicyB, $NoBiasB.IsPresent)
}
$running = @()
foreach ($j in $jobs) {
    while (($running | Where-Object { -not $_.HasExited }).Count -ge $MaxParallel) { Start-Sleep -Milliseconds 500 }
    $nb = if ($j[3]) { "--no-bias" } else { "" }
    $nb += " " + $(if ($j[0] -eq "A") { $ExtraA } else { $ExtraB })
    $d = if ($j[0] -eq "B" -and $BinB) { Join-Path $here "bin/$BinB/net9.0/HeadlessSim.dll" } else { $dll }
    $a = "`"$d`" run $($j[1]) --runs $Runs --seed $Seed --asc $Asc --policy `"$($j[2])`" $nb --json `"$o\$($j[0])_$($j[1]).json`""
    $p = Start-Process dotnet -ArgumentList $a -NoNewWindow -PassThru -RedirectStandardOutput "$o\$($j[0])_$($j[1]).log" -RedirectStandardError "$o\$($j[0])_$($j[1]).err"
    try { $p.PriorityClass = 'Idle' } catch {}
    $running += $p
}
$running | ForEach-Object { $_.WaitForExit() }
$env:PYTHONIOENCODING = "utf-8"
python (Join-Path $here "validate_report.py") $o
