# Per-character policy tuning (in-game autopilot conditions: A10, search 0, full runs).
# Each mod character runs its own coordinate hill-climb (Tuner: paired test, accept only > 2 SE) on tuning seeds,
# starting from output/policy.json plus that character's current overrides in output/policy_char.json.
# Results: output/tune_char/<Character>.json (+ .log), merged by merge_char_policy.py (keeps earlier overrides).
param(
    [int]$Runs = 60,
    [int]$Iters = 80,
    [int]$Seed = 5000,
    [string]$Bin = "CI",
    [string]$Characters = "HasumiLeia,HikamiMeruru,HoshoMago,JogasakiNoah,KurobeNanoka,NatsumeAnan,NikaidoHiro,SaekiMiria,SakurabaEma,SawatariCoco,ShitoAlisa,TachibanaSherry,TonoHanna"
)
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$dll = Join-Path $here "bin/$Bin/net9.0/HeadlessSim.dll"
$dir = Join-Path $here "output/tune_char"
New-Item -ItemType Directory -Force $dir | Out-Null
python (Join-Path $here "merge_char_policy.py") --prepare $Characters
$procs = @()
foreach ($c in $Characters.Split(",")) {
    $start = Join-Path $dir "$c.start.json"
    $a = "`"$dll`" tune $c --runs $Runs --iters $Iters --seed $Seed --asc 10 --objective run --no-char-policy --policy `"$start`" --out `"$dir\$c.json`""
    $procs += Start-Process dotnet -ArgumentList $a -NoNewWindow -PassThru -RedirectStandardOutput "$dir\$c.log" -RedirectStandardError "$dir\$c.err"
}
$procs | ForEach-Object { $_.WaitForExit() }
python (Join-Path $here "merge_char_policy.py")
"done"
