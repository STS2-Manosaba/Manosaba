# Re-check and sync EVERY affected character after a change that touches all of them:
# a common (shared) card change, a common-card weight / exclusion change (CommonCardWeights.cs / CommonCardExclusions.cs),
# or a bot rule change. For each character: check.ps1 (re-value picks, candidate vs baseline runs) then apply.ps1
# (sync pick values, play effects and that character's web data). Finally writes runs/<Prefix>_summary.md.
#
# Usage (from repo root, AFTER the change is built and AFTER snapshot.ps1 saved the pre-change build):
#   powershell -File tools/card_balance/apply_all.ps1 -Baseline <snapshot name> -Prefix <tag prefix> [-Cards A,B] [-Quick]
#              [-Characters TonoHanna,ShitoAlisa] [-NoApply]
# Default characters: every Manosaba character that can get common cards (HoshoMago cannot, so it is skipped).
# Time: about 2-2.5 h per character (Quick: about 1 h). Keep this file ASCII.
param(
    [Parameter(Mandatory = $true)][string]$Baseline,
    [Parameter(Mandatory = $true)][string]$Prefix,
    [string]$Cards = "",
    [string]$Characters = "",
    [switch]$Quick,
    [switch]$NoApply
)
$ErrorActionPreference = "Stop"
# Python prints Chinese: without this it crashes on a console that is not UTF-8 (Japanese, Korean, ... Windows)
$env:PYTHONUTF8 = "1"
[Console]::OutputEncoding = [Text.Encoding]::UTF8
$here = $PSScriptRoot
$all = @("NikaidoHiro", "TonoHanna", "TachibanaSherry", "SawatariCoco", "ShitoAlisa", "HasumiLeia", "HikamiMeruru",
         "JogasakiNoah", "KurobeNanoka", "NatsumeAnan", "SaekiMiria", "SakurabaEma")
$chars = if ($Characters) { $Characters.Split(",") } else { $all }
$summary = Join-Path $here "runs\${Prefix}_summary.md"
"# $Prefix : baseline $Baseline$(if ($Cards) { ", cards $Cards" })`n" | Out-File $summary -Encoding utf8
foreach ($ch in $chars) {
    $tag = "${Prefix}_$ch"
    "$(Get-Date -Format 'MM/dd HH:mm') check $ch"
    $a = @("-File", "$here\check.ps1", "-Character", $ch, "-Baseline", $Baseline, "-Tag", $tag)
    if ($Cards) { $a += @("-Cards", $Cards) }
    if ($Quick) { $a += "-Quick" }
    & powershell @a | Select-Object -Last 1
    $rep = Join-Path $here "runs\$tag\report.md"
    if (Test-Path $rep) {
        "## $ch`n" | Out-File $summary -Append -Encoding utf8
        Get-Content $rep -Encoding utf8 | Where-Object { $_ -match '^(\||- )' } |
            Out-File $summary -Append -Encoding utf8
        "" | Out-File $summary -Append -Encoding utf8
    } else { "## $ch : check FAILED (no report.md)`n" | Out-File $summary -Append -Encoding utf8; continue }
    if (-not $NoApply) {
        "$(Get-Date -Format 'MM/dd HH:mm') apply $ch"
        & powershell -File "$here\apply.ps1" -Tag $tag | Select-Object -Last 1
    }
}
"$(Get-Date -Format 'MM/dd HH:mm') done -> $summary"
