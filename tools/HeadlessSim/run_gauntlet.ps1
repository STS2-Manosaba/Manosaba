# 平行執行單卡試煉：每個角色切成多個分片，同時跑 MaxParallel 個子程序。
# 用法：powershell -File tools/HeadlessSim/run_gauntlet.ps1 [-Characters mod] [-Seeds 4] [-Shards 3] [-MaxParallel 11]
param(
    [string]$Characters = "mod",
    [int]$Seeds = 4,
    [int]$Shards = 3,
    [int]$MaxParallel = 11,
    [string]$Policy = "",
    [string]$Mode = "gauntlet",
    [string]$Extra = "",
    [string]$Bin = "G"
)
$ErrorActionPreference = "Stop"
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$dll = Join-Path $here "bin/$Bin/net9.0/HeadlessSim.dll"
if (-not (Test-Path $dll)) { throw "請先建置：dotnet build tools/HeadlessSim -o tools/HeadlessSim/bin/G/net9.0" }
$out = Join-Path $here "output"
New-Item -ItemType Directory -Force $out | Out-Null

if ($Characters -eq "mod") {
    $Characters = "HasumiLeia,HikamiMeruru,HoshoMago,JogasakiNoah,KurobeNanoka,NatsumeAnan,NikaidoHiro,SaekiMiria,SakurabaEma,SawatariCoco,ShitoAlisa,TachibanaSherry,TonoHanna"
}
$jobs = @()
foreach ($c in $Characters.Split(",")) {
    for ($s = 0; $s -lt $Shards; $s++) { $jobs += ,@($c, $s) }
}
$policyArg = if ($Policy) { "--policy `"$Policy`"" } else { "" }
$running = @()
$logDir = Join-Path $out "gauntlet_logs"
New-Item -ItemType Directory -Force $logDir | Out-Null
foreach ($j in $jobs) {
    while (($running | Where-Object { -not $_.HasExited }).Count -ge $MaxParallel) { Start-Sleep -Milliseconds 500 }
    $c = $j[0]; $s = $j[1]
    $log = Join-Path $logDir "$Mode-$c-$s.log"
    $args = "`"$dll`" $Mode $c --runs $Seeds --shard $s/$Shards $policyArg $Extra"
    $running += Start-Process -FilePath "dotnet" -ArgumentList $args -RedirectStandardOutput $log -RedirectStandardError "$log.err" -NoNewWindow -PassThru
    Write-Host "started $c shard $s/$Shards"
}
$running | ForEach-Object { $_.WaitForExit() }
$failed = $running | Where-Object { $_.ExitCode -ne 0 }
Write-Host "done: $($running.Count) jobs, $($failed.Count) failed"
