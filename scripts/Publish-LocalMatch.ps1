param([string]$Destination = 'artifacts/OasisShogi-LocalMatch', [switch]$Register, [switch]$SelfContained, [switch]$Package)
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$output = [IO.Path]::GetFullPath((Join-Path $repo $Destination))
if (-not $output.StartsWith($repo + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) { throw 'Output must be inside OasisShogi' }
if($Package -and (Test-Path -LiteralPath $output)){throw 'Package output already exists; choose a fresh directory'}
dotnet publish (Join-Path $repo 'OasisShogi.csproj') -c Release -r win-x64 --self-contained $SelfContained.IsPresent.ToString().ToLowerInvariant() --artifacts-path (Join-Path $repo 'artifacts/local-match-publish-build') -m:1 -o $output -v quiet
if ($LASTEXITCODE -ne 0) { throw 'Publish failed' }
foreach ($file in @('local-app.json', 'OasisShogi.exe', 'OasisShogi.LocalMatch.dll', 'GameOasis.Shared.Gui.dll')) {
    if (-not (Test-Path -LiteralPath (Join-Path $output $file))) { throw "Missing $file" }
}
if ($Package) {
    if (Get-ChildItem -LiteralPath $output -Recurse -File | Where-Object { $_.Name -like '*.local.json' -or $_.Extension -eq '.log' }) { throw 'Private files must not be packaged' }
    if(Test-Path -LiteralPath ($output+'.zip')){throw 'Archive already exists'}
    $readme=@'
OasisShogi Local Match __VERSION__ / Windows x64

1. Extract every file from this ZIP into a folder.
2. Update Game Oasis to v4.6.0 or later.
3. In the lobby, choose Local Application Registration and select local-app.json.
4. Open the Shogi Local Match card. Select engines / entries and tournament rules, then START.

To start without the lobby: run Start-LocalMatch.cmd.
The .NET runtime is included in the self-contained release package.
Rules and records are saved under LocalAppData/OasisShogi/LocalMatch, outside this folder.
No account passwords or private settings are included.
'@
    [IO.File]::WriteAllText((Join-Path $output 'START-HERE.txt'),$readme.Replace('__VERSION__', 'v' + ([xml](Get-Content -Raw -LiteralPath (Join-Path $repo 'OasisShogi.csproj'))).Project.PropertyGroup.Version))
    [IO.File]::WriteAllText((Join-Path $output 'Start-LocalMatch.cmd'),"@echo off`r`n`"%~dp0OasisShogi.exe`" --local-match`r`n")
    Compress-Archive -Path (Join-Path $output '*') -DestinationPath ($output+'.zip') -CompressionLevel Optimal
    $hash=(Get-FileHash -LiteralPath ($output+'.zip') -Algorithm SHA256).Hash.ToLowerInvariant()
    [IO.File]::WriteAllText($output+'.zip.sha256',"$hash  $([IO.Path]::GetFileName($output)).zip`n")
}
if ($Register) {
    $start = [Diagnostics.ProcessStartInfo]::new((Join-Path $output 'OasisShogi.exe'))
    $start.UseShellExecute = $false
    $start.ArgumentList.Add('--register-with-game-oasis')
    $process = [Diagnostics.Process]::Start($start)
    try { $process.WaitForExit(); if ($process.ExitCode -ne 0) { throw 'Registration failed' } }
    finally { $process.Dispose() }
}
Write-Output "LOCAL_MATCH_OUTPUT=$output"
