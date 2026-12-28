# Prepares everything for the release page in artifacts\release\v<version>: Education-Setup.exe, Education.apk, update.json.
# The version is in Directory.Build.props, what is new in release-notes.json. Publishes nothing: see docs\RELEASING.md.
# Needs the keys in mobile\signing, which are not in the repository, the Android tools (build-mobile.ps1) and Inno Setup.
param([string]$Inno = 'C:\AI\Tools\inno\ISCC.exe')
$ErrorActionPreference = 'Stop'; $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
Push-Location $PSScriptRoot
try {
    $version = ([xml](Get-Content -Raw Directory.Build.props)).Project.PropertyGroup.Version
    $key = 'mobile\signing\update.key'; $target = "artifacts\release\v$version"
    foreach ($needed in $key, 'mobile\signing\education.keystore', 'release-notes.json', $Inno) { if (!(Test-Path -LiteralPath $needed)) { throw "Missing: $needed" } }
    if (Test-Path -LiteralPath $target) { throw "$target already exists. Raise the version for a new release." }
    if ($version -notmatch '^\d{1,4}\.\d{1,2}\.\d{1,2}$') { throw 'A version is 1.2.3, the last two parts at most 99.' }
    & .\build-mobile.ps1 -Official; if ($LASTEXITCODE) { throw 'The phone program was not built.' }
    $tools = if ($env:EDUCATION_ANDROID_TOOLS) { $env:EDUCATION_ANDROID_TOOLS } else { 'C:\AI\Tools\android' }; $v = [version]$version
    $about = & "$tools\sdk\build-tools\36.0.0\aapt2.exe" dump badging mobile\Education.apk | Select-Object -First 1
    if ($about -notlike "package: name='app.education.vocabulary' versionCode='$($v.Major * 10000 + $v.Minor * 100 + $v.Build)' versionName='$version'*") { throw "The phone package is another version: $about" }
    # Phones accept an update only with the certificate of the program they already have.
    $env:JAVA_HOME = "$tools\jdk"; $signer = & "$tools\sdk\build-tools\36.0.0\apksigner.bat" verify --print-certs mobile\Education.apk | Select-String 'SHA-1 digest: (\w+)'
    if ($LASTEXITCODE -or @($signer).Count -ne 1 -or $signer.Matches[0].Groups[1].Value -ne 'e77e9c9e95203bd4b9c6b44e99915b2fc1d1fdb6') { throw 'The phone package has another certificate.' }
    & .\build.ps1 -Official; if ($LASTEXITCODE) { throw 'The program was not built.' }
    New-Item -ItemType Directory -Force $target | Out-Null
    & $Inno /Qp "/DVersion=$version" "/DCandidate=$PSScriptRoot\artifacts\build\win-x64" "/O$PSScriptRoot\$target" installer\Education.iss
    if ($LASTEXITCODE) { throw 'The installer was not built.' }
    Copy-Item mobile\Education.apk $target
    $dotnet = & tools\find-dotnet.ps1
    & $dotnet run --project tools/Education.Maintenance/Education.Maintenance.csproj --no-restore -c Release -- update-json $version release-notes.json "$target\Education-Setup.exe" "$target\Education.apk" $key "$target\update.json"
    if ($LASTEXITCODE) { throw 'update.json was not made.' }
    Get-ChildItem $target | ForEach-Object { '{0}  {1:N1} MB' -f $_.Name, ($_.Length / 1MB) }
} finally { Pop-Location }
