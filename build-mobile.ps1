# Builds the phone program: mobile\Education.apk. Needs the Android tools, see docs\BUILDING.md.
# The signing key in mobile\signing must be kept: Android installs an update only when it is signed with the same key.
# -Emulator builds the same program for the test emulator (x86-64) into artifacts\mobile-emulator instead.
# -Official: see build.ps1.
param([switch]$Emulator, [switch]$Official, [string]$Packages = "$PSScriptRoot\.nuget")
$ErrorActionPreference = 'Stop'; $tools = if ($env:EDUCATION_ANDROID_TOOLS) { $env:EDUCATION_ANDROID_TOOLS } else { 'C:\AI\Tools\android' }
$env:DOTNET_ROOT = "$tools\dotnet"; $env:DOTNET_MULTILEVEL_LOOKUP = '0'; $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'; $env:DOTNET_CLI_UI_LANGUAGE = 'en'; $env:JAVA_HOME = "$tools\jdk"; $env:ANDROID_HOME = "$tools\sdk"
$dotnet = "$tools\dotnet\dotnet.exe"; $project = "$PSScriptRoot\src\Education.Mobile\Education.Mobile.csproj"; $signing = "$PSScriptRoot\mobile\signing"; $key = "$signing\education.keystore"; $secret = "$signing\password.txt"
if (!(Test-Path $key)) {
    New-Item -ItemType Directory -Force $signing | Out-Null; $bytes = New-Object byte[] 24; [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes); [IO.File]::WriteAllText($secret, [BitConverter]::ToString($bytes).Replace('-', '').ToLower())
    $ErrorActionPreference = 'Continue'; & "$tools\jdk\bin\keytool.exe" -genkeypair -keystore $key -storetype PKCS12 -alias education -keyalg RSA -keysize 3072 -validity 18250 -dname 'CN=Education' -storepass:file $secret 2>&1 | ForEach-Object { "$_" }; $ErrorActionPreference = 'Stop'
    if (!(Test-Path $key)) { throw 'The signing key was not created.' }
}
$env:EDUCATION_SIGNING = [IO.File]::ReadAllText($secret).Trim()
$abis = if ($Emulator) { 'android-x64' } else { '' }; # Empty: the phone processors named in the project.
 $out = if ($Emulator) { "$PSScriptRoot\artifacts\mobile-emulator" } else { "$PSScriptRoot\artifacts\mobile-build" }
# Start clean: after a failed build an unsigned package may look finished.
foreach ($old in $out, "$PSScriptRoot\src\Education.Mobile\bin", "$PSScriptRoot\src\Education.Mobile\obj") { if (Test-Path $old) { Remove-Item $old -Recurse -Force } }
$ErrorActionPreference = 'Continue'
& $dotnet publish $project -c Release -o $out "-p:PhoneAbis=$abis" "-p:Official=$($Official.ToString().ToLower())" "-p:AndroidSdkDirectory=$tools\sdk" "-p:JavaSdkDirectory=$tools\jdk" "-p:RestorePackagesPath=$Packages" -p:AndroidKeyStore=true "-p:AndroidSigningKeyStore=$key" -p:AndroidSigningKeyAlias=education -p:AndroidSigningKeyPass=env:EDUCATION_SIGNING -p:AndroidSigningStorePass=env:EDUCATION_SIGNING
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
$apk = Get-ChildItem $out -Filter '*-Signed.apk' | Select-Object -First 1; if (!$apk) { throw 'No signed package.' }
& "$tools\jdk\bin\java.exe" -jar "$tools\sdk\build-tools\36.0.0\lib\apksigner.jar" verify $apk.FullName
if ($LASTEXITCODE -ne 0) { throw 'The package signature is not valid.' }
if ($Emulator) { "Emulator package: $($apk.FullName)" } else { Copy-Item $apk.FullName "$PSScriptRoot\mobile\Education.apk" -Force; "Phone package: $PSScriptRoot\mobile\Education.apk, $([Math]::Round($apk.Length / 1MB, 1)) MB" }
