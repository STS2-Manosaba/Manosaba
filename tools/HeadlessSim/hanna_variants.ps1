# Hanna 起始牌組平衡方案比較（僅模擬）：每個方案跑 (a) 完整 A10 跑局 (b) 起始牌組基礎卡試煉 40 種子
param([string]$Vars = "base;susp_hand;susp_draw;susp_nodaze;thrifty8;thrifty_draw;susp_hand,thrifty8", [int]$Runs = 120, [int]$Seed = 14000, [string]$Dir = "hanna_var")
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $here
$dll = "bin/BB/net9.0/HeadlessSim.dll"
# 注意：PowerShell 變數不分大小寫，不能寫成 $vars = $Vars.Split(...)（會被轉回 [string]）
$list = $Vars.Split(";|".ToCharArray(), [StringSplitOptions]::RemoveEmptyEntries)
New-Item -ItemType Directory -Force output/$Dir | Out-Null
$procs = @()
foreach ($v in $list) {
    # 組合方案用 + 連接（powershell -File 會把逗號拆成陣列）
    $tag = $v.Replace(",", "+")
    $cv = if ($v -eq "base") { "" } else { "--card-var " + $v.Replace("+", ",") }
    $procs += Start-Process dotnet -ArgumentList "$dll run TonoHanna --runs $Runs --seed $Seed --asc 10 --search 0 --policy output/policy.json $cv --json output/$Dir/$tag.json" -NoNewWindow -PassThru -RedirectStandardOutput "output/$Dir/$tag.run.log"
    $procs += Start-Process dotnet -ArgumentList "$dll gauntlet TonoHanna --runs 40 --basic --ctx-tag $Dir-$tag --asc 10 --search 0 --policy output/policy.json $cv" -NoNewWindow -PassThru -RedirectStandardOutput "output/$Dir/$tag.g.log"
}
$procs | ForEach-Object { $_.WaitForExit() }
"done"
