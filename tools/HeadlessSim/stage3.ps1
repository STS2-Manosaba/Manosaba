# 第二階段（依序執行，避免同時搶 CPU）：
#   1. 用最新 bot 重新產生全部卡牌評分（mod 13 + 原版 5，搜尋 5；Hanna 人偶沿用情境試煉覆寫）
#   2. A0 完整三幕：mod 13 + 原版 5，各 30 局，搜尋 5（新種子 11000）
#   3. A10 完整三幕：同上，--asc 10（同一組種子，可與 A0 直接比較）
# 用法：powershell -File tools/HeadlessSim/stage2.ps1
$ErrorActionPreference = "Continue"
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$out = Join-Path $here "output"
$dll = Join-Path $here "bin/Q/net9.0/HeadlessSim.dll"
$policy = Join-Path $out "policy.json"
$mod = "HasumiLeia,HikamiMeruru,HoshoMago,JogasakiNoah,KurobeNanoka,NatsumeAnan,NikaidoHiro,SaekiMiria,SakurabaEma,SawatariCoco,ShitoAlisa,TachibanaSherry,TonoHanna"
$vanilla = "Ironclad,Silent,Regent,Necrobinder,Defect"
$all = "$mod,$vanilla"

function Log($m) { $t = Get-Date -Format "HH:mm:ss"; "$t $m" | Tee-Object -FilePath (Join-Path $out "stage3.log") -Append }

# 2./3. 完整三幕
function RunAll($asc, $tag) {
    $dir = Join-Path $out $tag
    New-Item -ItemType Directory -Force $dir | Out-Null
    $procs = @()
    foreach ($c in $all.Split(",")) {
        while (($procs | Where-Object { -not $_.HasExited }).Count -ge 13) { Start-Sleep -Seconds 2 }
        $a = "`"$dll`" run $c --runs 30 --seed 11000 --asc $asc --search 5 --policy `"$policy`" --json `"$dir\$c.json`""
        $procs += Start-Process dotnet -ArgumentList $a -NoNewWindow -PassThru -RedirectStandardOutput "$dir\$c.log" -RedirectStandardError "$dir\$c.err"
    }
    $procs | ForEach-Object { $_.WaitForExit() }
}
Log "stage 2: A0 start"; RunAll 0 "final2_a0"; Log "stage 2: A0 done"
Log "stage 3: A10 start"; RunAll 10 "final2_a10"; Log "stage 3: A10 done"
