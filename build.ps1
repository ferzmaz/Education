# Checks the sources and builds a candidate in artifacts\build\win-x64.
# The installed program (app\) and the learner's data (data\) are not touched: install.ps1 updates the program.
# -SkipTests builds only for a look. install.ps1 refuses such a candidate because it has no manifest.
# -Official marks the program of the release page: only that one replaces itself with the Update button. Used by release.ps1.
param([switch]$SkipTests, [switch]$Zip, [switch]$Official)
$ErrorActionPreference = 'Stop'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$dotnet = & "$PSScriptRoot\tools\find-dotnet.ps1"
$candidate = Join-Path $PSScriptRoot 'artifacts\build\win-x64'
Push-Location $PSScriptRoot
try {
    # Start clean so that files or approval of an earlier build cannot end up in the program.
    foreach ($old in "$candidate.manifest.json", $candidate) { if (Test-Path -LiteralPath $old) { Remove-Item -LiteralPath $old -Recurse -Force } }
    & $dotnet restore Education.slnx --packages .nuget --locked-mode
    if ($LASTEXITCODE -ne 0) { throw 'Dependency restore failed.' }
    if (-not $SkipTests) {
        & $dotnet run --project tests/Education.Tests/Education.Tests.csproj --no-restore -c Release
        if ($LASTEXITCODE -ne 0) { throw 'Tests failed.' }
    }
    & $dotnet publish src/Education.Desktop/Education.Desktop.csproj --no-restore -c Release -o $candidate "-p:Official=$($Official.ToString().ToLower())"
    if ($LASTEXITCODE -ne 0) { throw 'Publish failed.' }
    if (-not $SkipTests) {
        # Start exactly these files with their own test data. Test windows appear for about half a minute.
        $data = Join-Path $PSScriptRoot ('artifacts\ui-check\' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
        if (Test-Path -LiteralPath $data) { throw "The test data folder already exists: $data" }
        $check = Start-Process -FilePath "$candidate\Education.exe" -ArgumentList '--smoke', '--data', "`"$data`"" -PassThru
        $null = $check.Handle # Without it the exit code is lost.
        if (-not $check.WaitForExit(300000)) { throw "The interface check did not finish, test process $($check.Id)." }
        if ($check.ExitCode -ne 0 -or -not (Select-String -LiteralPath "$data\ui-smoke.txt" -Pattern '^PASS' -Quiet)) { throw "The interface check failed with code $($check.ExitCode): $data" }
        & $dotnet run --project tools/Education.Maintenance/Education.Maintenance.csproj --no-restore -c Release -- manifest $candidate
        if ($LASTEXITCODE -ne 0) { throw 'The manifest was not written.' }
        Write-Host "Interface check passed: $data"
    }
    if ($Zip) {
        $stage = Join-Path $PSScriptRoot 'artifacts\build\zip'
        if (Test-Path -LiteralPath $stage) { Remove-Item -LiteralPath $stage -Recurse -Force }
        New-Item -ItemType Directory -Force -Path $stage | Out-Null
        Copy-Item -LiteralPath $candidate -Destination (Join-Path $stage 'app') -Recurse
        Copy-Item -LiteralPath README.md, PLAN.md, VERIFICATION.md -Destination $stage
        Compress-Archive -Path (Join-Path $stage '*') -DestinationPath artifacts/Education-win-x64.zip -Force
        Remove-Item -LiteralPath $stage -Recurse -Force
    }
    Write-Host "Candidate: $candidate"
    if (-not $SkipTests) { Write-Host 'To update the installed program, exit Education and run install.ps1.' }
} finally { Pop-Location }
