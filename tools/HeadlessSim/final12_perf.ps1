# A10 full runs with the current bot for the report's "A10 performance" table only. Keep this file ASCII.
# 240 runs per character (4 x 60, seeds 12000/13000/14000/15000) -> output/final12_a10/<char>.json,
# then perf_update.py rewrites sim.json meta.perf (card scores untouched) and build_report.py rebuilds the page.
param([string]$Bin = "UQ")
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$out = Join-Path $here "output"
$dll = Join-Path $here "bin/$Bin/net9.0/HeadlessSim.dll"
$policy = Join-Path $out "policy.json"
$all = "HasumiLeia,HikamiMeruru,HoshoMago,JogasakiNoah,KurobeNanoka,NatsumeAnan,NikaidoHiro,SaekiMiria,SakurabaEma,SawatariCoco,ShitoAlisa,TachibanaSherry,TonoHanna,Ironclad,Silent,Regent,Necrobinder,Defect"
if (-not $env:MANOSABA_BIN) { $env:MANOSABA_BIN = Join-Path $here "bin\modsnap_NM" }
$dir = Join-Path $out "final12_a10"
$parts = Join-Path $dir "parts"
New-Item -ItemType Directory -Force $parts | Out-Null
Set-Location $here
$procs = @(); $i = 0
foreach ($c in $all.Split(",")) {
    foreach ($s in 12000, 13000, 14000, 15000) {
        while (($procs | Where-Object { -not $_.HasExited }).Count -ge 24) { Start-Sleep -Seconds 2 }
        $a = "`"$dll`" run $c --runs 60 --seed $s --asc 10 --search 0 --policy `"$policy`" --json `"$parts\${c}_$s.json`""
        $p = Start-Process dotnet -ArgumentList $a -NoNewWindow -PassThru -RedirectStandardOutput "$parts\job$i.log" -RedirectStandardError "$parts\job$i.err"
        try { $p.PriorityClass = 'Idle' } catch {}
        $procs += $p; $i++
    }
}
$procs | ForEach-Object { $_.WaitForExit() }
$env:PYTHONIOENCODING = "utf-8"
python (Join-Path $here "perf_update.py") $dir
python (Join-Path $here "..\card_score\build_report.py")
