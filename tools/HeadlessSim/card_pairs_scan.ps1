# Run-level check of chosen (character, card) pairs: `card` mode adds the card to the starting deck and pairs it with the
# no-card baseline on the same seeds. Finds popular picks whose run-level value is negative (fight-level values miss
# run-level effects such as FutureOfPotions' 5% self-kill). Keep this file ASCII.
# Usage: card_pairs_scan.ps1 -Bin SM -Pairs "HasumiLeia:FinalAttack,KurobeNanoka:Bullseye" -Runs 40 -Seed 42000 -Tag cps1
param([string]$Bin = "SM", [string]$Pairs = "", [string]$Policy = "policy.json", [int]$Runs = 40, [int]$Seed = 42000,
      [string]$Tag = "cps", [int]$Par = 13)
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$out = Join-Path $here "output"
$dll = Join-Path $here "bin/$Bin/net9.0/HeadlessSim.dll"
$d = Join-Path $out $Tag; New-Item -ItemType Directory -Force $d | Out-Null
$procs = @()
foreach ($pc in $Pairs.Split(",")) {
    $c, $card = $pc.Split(":")
    while (($procs | Where-Object { -not $_.HasExited }).Count -ge $Par) { Start-Sleep 2 }
    $cmd = "`"$dll`" card $c --card $card --runs $Runs --seed $Seed --asc 10 --policy `"$(Join-Path $out $Policy)`""
    $p = Start-Process dotnet -ArgumentList $cmd -NoNewWindow -PassThru -WorkingDirectory $out -RedirectStandardOutput "$d\$c`__$card.log" -RedirectStandardError "$d\$c`__$card.err"
    try { $p.PriorityClass = 'Idle' } catch {}
    $procs += $p
}
while (($procs | Where-Object { -not $_.HasExited }).Count -gt 0) { Start-Sleep 5 }
Write-Host "$(Get-Date -Format HH:mm:ss) done $Tag"
