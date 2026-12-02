param([string]$Runtime = 'win-x64')
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$project = Join-Path $repo 'connectors/CsaConnector/OasisShogi.CsaConnector.csproj'
[xml]$projectXml = Get-Content -Raw -LiteralPath $project
$version = [string]$projectXml.Project.PropertyGroup.Version
$name = "CSA-Connector-v$version-$Runtime"
$destination = Join-Path $repo "artifacts/$name"
if (Test-Path -LiteralPath $destination) { throw "Output already exists: $destination" }
dotnet publish $project -c Release -r $Runtime --self-contained true -o $destination
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed' }
if (Get-ChildItem -LiteralPath $destination -Recurse -Filter '*.local.json') { throw 'Personal configuration must not be packaged' }
$zip = "$destination.zip"
if (Test-Path -LiteralPath $zip) { throw "Archive already exists: $zip" }
Compress-Archive -Path (Join-Path $destination '*') -DestinationPath $zip
$digest = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant()
Set-Content -LiteralPath "$zip.sha256" -Value "$digest  $name.zip" -Encoding ascii
Write-Output $zip
