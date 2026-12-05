# Power-card play A/B on fixed snapshot decks (removes pick/path divergence).
# Usage: powershell -File power_ab.ps1 -Bin EO -PolicyA output/off_pturns.json -PolicyB output/policy.json -Tag pturns
param([string]$Bin = "EO", [string]$PolicyA, [string]$PolicyB, [string]$Tag = "pab", [int]$Seeds = 6, [string]$CardsFile = "power_cards.txt", [string]$Extra2 = "")
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$out = Join-Path $here "output"
$cards = (Get-Content (Join-Path $out $CardsFile) -Raw).Trim()
$all = "HasumiLeia,HikamiMeruru,HoshoMago,JogasakiNoah,KurobeNanoka,NatsumeAnan,NikaidoHiro,SaekiMiria,SakurabaEma,SawatariCoco,ShitoAlisa,TachibanaSherry,TonoHanna"
$extra = "--snap-dir final8_a10 --asc 10 --search 0 --anchor --cards $cards --snap-act-map JogasakiNoah=2,KurobeNanoka=2,HasumiLeia=2,TachibanaSherry=2 $Extra2"
foreach ($side in @(@("A", $PolicyA), @("B", $PolicyB))) {
    Get-ChildItem $out -Filter "dgauntlet_*.csv" | Remove-Item
    & powershell -NoProfile -File (Join-Path $here "run_gauntlet.ps1") -Characters $all -Seeds $Seeds -Shards 3 -MaxParallel 13 -Bin $Bin -Policy $side[1] -Extra $extra | Out-Null
    $d = Join-Path $out "$Tag`_$($side[0])"
    New-Item -ItemType Directory -Force $d | Out-Null
    Get-ChildItem $out -Filter "dgauntlet_*.csv" | Move-Item -Destination $d -Force
    Write-Host "$(Get-Date -Format HH:mm:ss) side $($side[0]) done"
}
Copy-Item (Join-Path $out "dgauntlet_r8\*.csv") $out
