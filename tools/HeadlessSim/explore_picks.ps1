# Exploration runs for learning card pick values: A10, search 0, pick_explore = $Explore (random card-reward choice).
# Output: output/explore_picks/<Character>_<shard>.json (RunResult.Offers holds every reward decision).
param(
    [int]$Runs = 100,
    [int]$Shards = 3,
    [double]$Explore = 0.35,
    [int]$Seed = 30000,
    [string]$Bin = "DA",
    [int]$MaxParallel = 13
)
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$dll = Join-Path $here "bin/$Bin/net9.0/HeadlessSim.dll"
$dir = Join-Path $here "output/explore_picks"
New-Item -ItemType Directory -Force $dir | Out-Null
$pol = Join-Path $dir "policy_explore.json"
python -c "import json;d=json.load(open(r'$here\output\policy.json'));d['pick_explore']=$Explore;json.dump(d,open(r'$pol','w'))"
$chars = "HasumiLeia,HikamiMeruru,HoshoMago,JogasakiNoah,KurobeNanoka,NatsumeAnan,NikaidoHiro,SaekiMiria,SakurabaEma,SawatariCoco,ShitoAlisa,TachibanaSherry,TonoHanna".Split(",")
$procs = @()
foreach ($c in $chars) {
    for ($s = 0; $s -lt $Shards; $s++) {
        while (($procs | Where-Object { -not $_.HasExited }).Count -ge $MaxParallel) { Start-Sleep -Seconds 2 }
        $seed = $Seed + $s * $Runs
        $a = "`"$dll`" run $c --runs $Runs --seed $seed --asc 10 --policy `"$pol`" --json `"$dir\${c}_$s.json`""
        $procs += Start-Process dotnet -ArgumentList $a -NoNewWindow -PassThru -RedirectStandardOutput "$dir\${c}_$s.log" -RedirectStandardError "$dir\${c}_$s.err"
    }
}
$procs | ForEach-Object { $_.WaitForExit() }
"done"
