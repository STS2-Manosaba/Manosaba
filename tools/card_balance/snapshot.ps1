# Save the CURRENT built Manosaba.dll as a named baseline, BEFORE editing cards.
# Usage: powershell -File tools/card_balance/snapshot.ps1 -Name before_hanna
# check.ps1 -Baseline <Name> then compares the edited build against it (HeadlessSim loads it via MANOSABA_BIN).
param([Parameter(Mandatory = $true)][string]$Name)
$root = Resolve-Path (Join-Path $PSScriptRoot "..\..")
$src = Join-Path $root "Manosaba\.godot\mono\temp\bin\Debug"
$dst = Join-Path $PSScriptRoot "baselines\$Name"
New-Item -ItemType Directory -Force $dst | Out-Null
Copy-Item (Join-Path $src "*") $dst -Force
$head = git -C $root rev-parse --short HEAD
$dirty = (git -C $root status --porcelain -- Manosaba | Measure-Object).Count
"{`"name`":`"$Name`",`"commit`":`"$head`",`"dirty_files`":$dirty,`"time`":`"$(Get-Date -Format s)`"}" | Out-File (Join-Path $dst "baseline.json") -Encoding ascii
"baseline '$Name' saved from $src (commit $head, $dirty uncommitted mod files)"
