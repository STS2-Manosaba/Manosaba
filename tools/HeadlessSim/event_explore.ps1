# Event exploration: full A10 runs with learned event values OFF (random event options) -> output/<Tag>/<Char>.json
# Then: python event_values.py "output/<Tag>/*.json" --ctx --ctx-only   (adds HP-bucket context values)
param([string]$Bin = "EX", [string]$Tag = "evexp", [int]$Runs = 300, [int]$Seed = 41000, [int]$MaxParallel = 13)
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$o = Join-Path $here "output\$Tag"
New-Item -ItemType Directory -Force $o | Out-Null
$dll = Join-Path $here "bin/$Bin/net9.0/HeadlessSim.dll"
$chars = "HasumiLeia,HikamiMeruru,HoshoMago,JogasakiNoah,KurobeNanoka,NatsumeAnan,NikaidoHiro,SaekiMiria,SakurabaEma,SawatariCoco,ShitoAlisa,TachibanaSherry,TonoHanna".Split(",")
$p = @()
foreach ($c in $chars) {
    while (($p | Where-Object { -not $_.HasExited }).Count -ge $MaxParallel) { Start-Sleep -Milliseconds 500 }
    $a = "`"$dll`" run $c --runs $Runs --seed $Seed --asc 10 --search 0 --policy output/policy.json --no-event-values --json `"$o\$c.json`""
    $p += Start-Process dotnet -ArgumentList $a -NoNewWindow -PassThru -RedirectStandardOutput "$o\$c.log" -RedirectStandardError "$o\$c.err"
}
$p | ForEach-Object { $_.WaitForExit() }
Write-Host "$(Get-Date -Format HH:mm:ss) exploration done"
