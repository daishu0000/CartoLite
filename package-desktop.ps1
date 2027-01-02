[CmdletBinding()]
param(
    [string] $OutputDirectory = (Join-Path $PSScriptRoot 'artifacts/CartoLite-Desktop-win-x64')
)

$ErrorActionPreference = 'Stop'
$localSdk = Join-Path $PSScriptRoot '.sdk/dotnet.exe'
$dotnet = if (Test-Path -LiteralPath $localSdk) { $localSdk } else { 'dotnet' }
$project = Join-Path $PSScriptRoot 'src/CartoLite.Desktop/CartoLite.Desktop.csproj'

& $dotnet publish $project -c Release -r win-x64 --self-contained true -o $OutputDirectory
if ($LASTEXITCODE -ne 0) { throw "Publish failed with exit code $LASTEXITCODE." }

$exe = Join-Path $OutputDirectory 'CartoLite.Desktop.exe'
if (-not (Test-Path -LiteralPath $exe -PathType Leaf)) { throw "Missing executable: $exe" }
Write-Output $exe
