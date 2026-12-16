# Run-level card values: midscan (card added mid-run at a per-seed floor, paired with the same seed without it)
# for every pool card of every mod character, sharded, idle priority. Resumes: finished shards end with SHARD DONE,
# unfinished shards keep their completed cards. Keep this file ASCII.
# Usage: midscan_all.ps1 -Bin MP5 -Runs 120 -Seed 1 -Shards 6 -Tag midscan_a1 [-Chars A,B] [-Cards X,Y] [-Par 0]
param([string]$Bin = "MP5", [int]$Runs = 120, [int]$Seed = 1, [int]$Shards = 6, [string]$Tag = "midscan_a1",
      [string]$Chars = "", [string]$Cards = "", [string]$AddFloor = "2-35", [int]$Par = 0, [string]$Policy = "policy.json")
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$out = Join-Path $here "output"
if ($Par -le 0) { $Par = [Math]::Max(2, [Environment]::ProcessorCount - 1) }
$dll = Join-Path $here "bin/$Bin/net9.0/HeadlessSim.dll"
$d = Join-Path $out $Tag; New-Item -ItemType Directory -Force $d | Out-Null
$mods = if ($Chars) { $Chars.Split(",") } else { "HasumiLeia,HikamiMeruru,HoshoMago,JogasakiNoah,KurobeNanoka,NatsumeAnan,NikaidoHiro,SaekiMiria,SakurabaEma,SawatariCoco,ShitoAlisa,TachibanaSherry,TonoHanna".Split(",") }
$cardArg = if ($Cards) { "--cards $Cards" } else { "" }
$procs = @()
foreach ($c in $mods) {
    for ($s = 0; $s -lt $Shards; $s++) {
        $name = "$c`_$s`of$Shards"
        if ((Test-Path "$d\$name.log") -and (Select-String -Path "$d\$name.log" -Pattern "^SHARD DONE" -Quiet)) { continue }
        while (($procs | Where-Object { -not $_.HasExited }).Count -ge $Par) { Start-Sleep 5 }
        $cmd = "`"$dll`" midscan $c --runs $Runs --seed $Seed --asc 10 --policy `"$(Join-Path $out $Policy)`" --add-floor $AddFloor --shard $s/$Shards --csv-prefix $Tag $cardArg"
        $p = Start-Process dotnet -ArgumentList $cmd -NoNewWindow -PassThru -WorkingDirectory $out -RedirectStandardOutput "$d\$name.log" -RedirectStandardError "$d\$name.err"
        try { $p.PriorityClass = 'Idle' } catch {}
        $procs += $p
    }
}
while (($procs | Where-Object { -not $_.HasExited }).Count -gt 0) { Start-Sleep 5 }
Write-Host "$(Get-Date -Format HH:mm:ss) done $Tag"
