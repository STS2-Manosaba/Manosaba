# Upgrade gap: snapshot gauntlet of every pool card, added un-upgraded (A) vs upgraded (B), same decks/seeds/policy.
# Output: output/<Tag>_A, output/<Tag>_B (dgauntlet_*.csv). Restores output/dgauntlet_r7 copies afterwards.
# Usage: powershell -File upgrade_ab.ps1 -Bin ES [-Tag upg] [-Seeds 6]
param([string]$Bin = "ES", [string]$Tag = "upg", [int]$Seeds = 6, [string]$Policy = "output/policy.json")
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$out = Join-Path $here "output"
$all = "HasumiLeia,HikamiMeruru,HoshoMago,JogasakiNoah,KurobeNanoka,NatsumeAnan,NikaidoHiro,SaekiMiria,SakurabaEma,SawatariCoco,ShitoAlisa,TachibanaSherry,TonoHanna"
$base = "--snap-dir final7_a10 --asc 10 --search 0 --anchor --snap-act-map JogasakiNoah=2,KurobeNanoka=2,HasumiLeia=2,TachibanaSherry=2"
foreach ($side in @(@("A", ""), @("B", "--upgraded"))) {
    Get-ChildItem $out -Filter "dgauntlet_*.csv" | Remove-Item
    & powershell -NoProfile -File (Join-Path $here "run_gauntlet.ps1") -Characters $all -Seeds $Seeds -Shards 3 -MaxParallel 13 -Bin $Bin -Policy $Policy -Extra "$base $($side[1])" | Out-Null
    $d = Join-Path $out "$Tag`_$($side[0])"
    New-Item -ItemType Directory -Force $d | Out-Null
    Get-ChildItem $out -Filter "dgauntlet_*.csv" | Move-Item -Destination $d -Force
    Write-Host "$(Get-Date -Format HH:mm:ss) side $($side[0]) done"
}
Copy-Item (Join-Path $out "dgauntlet_r7\*.csv") $out
