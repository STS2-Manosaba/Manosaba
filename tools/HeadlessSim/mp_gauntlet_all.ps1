# P3: team card trials for every mod character, sharded, idle priority. Skips shards whose log ends with SHARD DONE (resume). Keep this file ASCII.
param([string]$Bin = "MX", [int]$Runs = 40, [int]$Seed = 1, [int]$Shards = 8, [int]$Act = 1, [string]$Dir = "mpsnap", [string]$Tag = "mpg_a1", [int]$Par = 6, [string]$Chars = "")
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$out = Join-Path $here "output"
$dll = Join-Path $here "bin/$Bin/net9.0/HeadlessSim.dll"
$d = Join-Path $out $Tag; New-Item -ItemType Directory -Force $d | Out-Null
$mods = if ($Chars) { $Chars.Split(",") } else { "HasumiLeia,HikamiMeruru,HoshoMago,JogasakiNoah,KurobeNanoka,NatsumeAnan,NikaidoHiro,SaekiMiria,SakurabaEma,SawatariCoco,ShitoAlisa,TachibanaSherry,TonoHanna".Split(",") }
$procs = @()
foreach ($c in $mods) {
    for ($s = 0; $s -lt $Shards; $s++) {
        $name = "$c`_$s`of$Shards"
        # resume: a shard is done when its log has the "done" marker line
        if ((Test-Path "$d\$name.log") -and (Select-String -Path "$d\$name.log" -Pattern "^SHARD DONE" -Quiet)) { continue }
        while (($procs | Where-Object { -not $_.HasExited }).Count -ge $Par) { Start-Sleep 5 }
        $cmd = "`"$dll`" mpgauntlet $c --team-dir $Dir --snap-act $Act --runs $Runs --seed $Seed --asc 10 --policy `"$(Join-Path $out 'policy.json')`" --shard $s/$Shards --csv-prefix $Tag/g_"
        $p = Start-Process dotnet -ArgumentList $cmd -NoNewWindow -PassThru -WorkingDirectory $out -RedirectStandardOutput "$d\$name.log" -RedirectStandardError "$d\$name.err"
        try { $p.PriorityClass = 'Idle' } catch {}
        $procs += $p
    }
}
while (($procs | Where-Object { -not $_.HasExited }).Count -gt 0) { Start-Sleep 5 }
Write-Host "$(Get-Date -Format HH:mm:ss) done $Tag"
