param([ValidateSet('verify','run','gauntlet','snapshot')][string]$Mode='verify',
 [ValidateRange(1,100000)][int]$Runs=10,[int]$Seed=1)
$ErrorActionPreference='Stop'
$work=Join-Path $env:USERPROFILE ('.codex\visualizations\2026\12\15\01a27979-cd91-7c83-a022-29d062358c3e\verified-'+[guid]::NewGuid().ToString('N'))
$sim="$work\tools\HeadlessSim"
$src="$PSScriptRoot\..\tools\HeadlessSim"
New-Item -ItemType Directory "$sim\output","$work\tools\card_score\output" | Out-Null
Write-Host $work
$env:STS2_GAME_DATA='Z:\SteamLibrary\steamapps\common\Slay the Spire 2\data_sts2_windows_x86_64'
$env:BASELIB_DIR='Z:\SteamLibrary\steamapps\workshop\content\2868840\3737335127\BaseLib'
$env:DOTNET_CLI_HOME="$work\cli"
$env:DOTNET_CLI_TELEMETRY_OPTOUT=1
$env:NUGET_PACKAGES="$PSScriptRoot\packages"
$env:MANOSABA_BIN="$work\mod"
$start=[datetime]::UtcNow
dotnet build "$PSScriptRoot\Manosaba.csproj" --no-incremental -p:AutoSteamPath=Z:/SteamLibrary/steamapps -o "$work\mod" "-p:ModsPath=$work/staging/" "-p:BaseIntermediateOutputPath=$work/obj/" "-p:IntermediateOutputPath=$work/obj/Debug/" "-p:MSBuildProjectExtensionsPath=$work/obj/" "-p:Sts2DataDir=$env:STS2_GAME_DATA" "-p:RestoreSources=$env:NUGET_PACKAGES" -p:NuGetAudit=false *> "$work\build.log"
if($LASTEXITCODE){throw "Mod build failed. See $work\build.log"}
$dll=Get-Item "$work\mod\Manosaba.dll"
if($dll.LastWriteTimeUtc -lt $start){throw 'Stale DLL'}
$env:EXPECTED_SHA=(Get-FileHash $dll.FullName -Algorithm SHA256).Hash
$env:EXPECTED_TIME=$dll.LastWriteTimeUtc.Ticks.ToString()
$env:EXPECTED_PATH=$dll.FullName
Copy-Item "$src\*.cs","$src\*.csproj" $sim
Copy-Item "$src\output\*.json" "$sim\output"
Copy-Item "$src\..\card_score\output\cards.csv" "$work\tools\card_score\output"
$gate=@'
        var poolCheck = Boot.Pool("HasumiLeia").ToList();
        var asmCheck = AppDomain.CurrentDomain.GetAssemblies().Single(a=>a.GetName().Name=="Manosaba");
        var fileCheck = new FileInfo(asmCheck.Location);
        using var lockedDll = File.OpenRead(fileCheck.FullName);
        var digest = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(lockedDll));
        string? Expected(string key)=>Environment.GetEnvironmentVariable("EXPECTED_"+key);
        if(fileCheck.FullName!=Expected("PATH") || digest!=Expected("SHA") ||
           fileCheck.LastWriteTimeUtc.Ticks.ToString()!=Expected("TIME")) throw new Exception("Assembly mismatch");
        foreach(var (key,before,after) in new[]{("GameOfSurvival",0,0),("CeremonialSword",3,4),("ShowOff",1,2),("StrongSake",2,1)}){
            var canonical = poolCheck.Single(k=>k.GetType().Assembly==asmCheck && k.GetType().Name==key);
            if(key=="GameOfSurvival") continue;
            var testCard=canonical.ToMutable();
            decimal Value()=>key=="StrongSake"?testCard.EnergyCost.GetResolved():testCard.DynamicVars.Strength.BaseValue;
            if(Value()!=before) throw new Exception(key+" base mismatch");
            testCard.UpgradeInternal(); testCard.FinalizeUpgradeInternal();
            if(Value()!=after) throw new Exception(key+" upgrade mismatch");
        }
        File.WriteAllText(Environment.GetEnvironmentVariable("LEIA_RECORD") ?? "verified.txt",$"{fileCheck.FullName}\n{fileCheck.LastWriteTimeUtc:O}\n{digest}\nGameOfSurvival present, CeremonialSword 3/4, ShowOff 1/2, StrongSake 2/1");
        if(args[0]=="verify") return 0;
'@
$file="$sim\Program.cs"
$code=[IO.File]::ReadAllText($file)
$anchor='Boot.Init(loadMods: !args.Contains("--no-mods"));'
if($code.Split([string[]]@($anchor),[StringSplitOptions]::None).Count -ne 2){throw 'Boot anchor changed'}
[IO.File]::WriteAllText($file,$code.Replace($anchor,$anchor+"`n"+$gate))
Push-Location $sim
try {
 dotnet build HeadlessSim.csproj "-p:RestoreSources=$env:NUGET_PACKAGES" -p:NuGetAudit=false *> "$work\sim-build.log"
 if($LASTEXITCODE){throw 'Simulator build failed'}
 $env:LEIA_RECORD='verified.txt'
 if($Mode -eq 'snapshot'){
   New-Item -ItemType Directory output/baseline | Out-Null
   Copy-Item $PSCommandPath $work
   "pwsh -NoProfile -File .\Invoke-VerifiedLeia.ps1 -Mode snapshot" | Set-Content "$work/commands.txt"
   function Invoke-CheckedStage($stage,$arguments){
     $env:LEIA_RECORD="$work/$stage.verified.txt"
     $line="bin/Debug/net9.0/HeadlessSim.dll $arguments"
     "dotnet $line" | Add-Content "$work/commands.txt"
     dotnet @($line.Split(' ')) *> "$work/$stage.log"
     if($LASTEXITCODE -or !(Test-Path $env:LEIA_RECORD)){throw "$stage failed"}
   }
   Invoke-CheckedStage preflight 'verify HasumiLeia'
   Invoke-CheckedStage baseline 'run HasumiLeia --runs 240 --seed 11000 --asc 10 --search 0 --room-snapshots --policy output/policy.json --json output/baseline/HasumiLeia.json'
   if(!(Test-Path output/baseline/HasumiLeia.json)){throw 'Missing snapshots'}
   foreach($i in 0..2){
     Invoke-CheckedStage "shard$i" "gauntlet HasumiLeia --runs 6 --shard $i/3 --policy output/policy.json --snap-dir baseline --asc 10 --search 0 --anchor --snap-act-map HasumiLeia=2"
     if(!(Test-Path "output/dgauntlet_HasumiLeia_${i}of3.csv")){throw 'Missing CSV'}
   }
   return
 }
 dotnet bin/Debug/net9.0/HeadlessSim.dll $Mode HasumiLeia --runs $Runs --seed $Seed --asc 10 --search 0 --policy output/policy.json *> "$work\console.log"
 if($LASTEXITCODE -or !(Test-Path verified.txt)){throw "Verification or simulation failed. See $work\console.log"}
 Get-Content verified.txt
}finally{Pop-Location}

