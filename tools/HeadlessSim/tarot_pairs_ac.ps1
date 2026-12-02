# Mago 塔羅「牌組內有搭檔才加強」的配對試煉：每張條件卡在「基準牌組先帶齊搭檔」的情境下試煉，
# 輸出 output/ctxgauntlet_T_<卡名><張數>_HoshoMago_0of1.csv，由 card_score/merge_sim.py 讀取。
# 用法：powershell -File tools/HeadlessSim/tarot_pairs.ps1
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $here
$dll = "bin/AC/net9.0/HeadlessSim.dll"
# 卡名 = 搭檔 regex（類別名完全比對）；張數 = 搭檔數
$jobs = [ordered]@{
  "TheFool"          = @("^TheWorld$", 1)
  "TheEmpress"       = @("^TheEmperor$", 1)
  "TheEmperor"       = @("^TheEmpress$", 1)
  "TheLovers"        = @("^TheDevil$", 1)
  "TheChariot"       = @("^Strength$", 1)
  "TheHermit"        = @("^(TheMoon|TheHighPriestess)$", 2)
  "WheelOfFortune"   = @("^TheHangedMan$", 1)
  "Justice"          = @("^Temperance$", 1)
  "Temperance"       = @("^Justice$", 1)
  "Death"            = @("^TheMagician$", 1)
  "TheTower"         = @("^Death$", 1)
  "TheStar"          = @("^(TheSun|TheMoon)$", 2)
  "TheMoon"          = @("^(TheSun|TheStar)$", 2)
  "TheSun"           = @("^(TheMoon|TheStar)$", 2)
  "Judgement"        = @("^(TheHierophant|TheHighPriestess|Justice)$", 3)
  "TheMagician"      = @("^(The|Death$|Strength$|Justice$|Temperance$|Judgement$|WheelOfFortune$)", 3)
}
$procs = @()
foreach ($card in $jobs.Keys) {
  $f, $n = $jobs[$card]
  while (($procs | Where-Object { -not $_.HasExited }).Count -ge 13) { Start-Sleep -Seconds 2 }
  $a = "$dll gauntlet HoshoMago --seeds 4 --cards $card --base-filter `"$f`" --base-count $n --ctx-tag T_$card --search 5 --policy output/policy.json"
  $procs += Start-Process dotnet -ArgumentList $a -NoNewWindow -PassThru -RedirectStandardOutput "output/tarot_$card.log" -RedirectStandardError "output/tarot_$card.err"
}
$procs | ForEach-Object { $_.WaitForExit() }
