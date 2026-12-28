# Updates app\ from the candidate made by build.ps1. First exit Education: Settings > Exit application.
# Keeps a verified database snapshot and the whole previous program in artifacts\updates\<time>. Never writes to data\.
param([string]$Candidate = 'artifacts\build\win-x64')
$ErrorActionPreference = 'Stop'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$dotnet = & "$PSScriptRoot\tools\find-dotnet.ps1"
Push-Location $PSScriptRoot
try {
    & $dotnet run --project tools/Education.Maintenance/Education.Maintenance.csproj --no-restore -c Release -- install . $Candidate
    exit $LASTEXITCODE
} finally { Pop-Location }
