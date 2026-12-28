# Prints the path of dotnet.exe. The SDK may be on any drive and is not always in PATH.
$found = Get-Command dotnet -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty Source
if (-not $found) {
    $found = Get-PSDrive -PSProvider FileSystem | ForEach-Object { "$($_.Root)Program Files\dotnet\dotnet.exe" } |
        Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
}
if (-not $found) { throw 'dotnet.exe not found. Install the .NET SDK version named in global.json.' }
$found
