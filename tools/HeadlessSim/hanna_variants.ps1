# Hanna 起始牌組平衡方案比較（僅模擬）：每個方案跑 (a) 完整 A10 跑局 120 局 (b) 起始牌組基礎卡試煉 40 種子
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $here
$dll = "bin/BB/net9.0/HeadlessSim.dll"
$vars = @("base", "susp_hand", "susp_draw", "susp_nodaze", "thrifty8", "thrifty_draw", "susp_hand,thrifty8")
New-Item -ItemType Directory -Force output/hanna_var | Out-Null
$procs = @()
foreach ($v in $vars) {
    $tag = $v.Replace(",", "+")
    $cv = if ($v -eq "base") { "" } else { "--card-var $v" }
    $procs += Start-Process dotnet -ArgumentList "$dll run TonoHanna --runs 120 --seed 14000 --asc 10 --search 0 --policy output/policy.json $cv --json output/hanna_var/$tag.json" -NoNewWindow -PassThru -RedirectStandardOutput "output/hanna_var/$tag.run.log"
    $procs += Start-Process dotnet -ArgumentList "$dll gauntlet TonoHanna --runs 40 --basic --ctx-tag $tag --asc 10 --search 0 --policy output/policy.json $cv" -NoNewWindow -PassThru -RedirectStandardOutput "output/hanna_var/$tag.g.log"
}
$procs | ForEach-Object { $_.WaitForExit() }
"done"
