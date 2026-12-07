# Rival Stations build — wraps the working csproj.
# Output: src/bin/Release/RivalStations.dll (single file, no reference copies).
# Deploy: copies RivalStations.dll + manifest.xml to <game>/Mods/rival-stations/
param(
    [string]$GameDir = "C:\Program Files (x86)\Steam\steamapps\common\Probably Stolen"
)

$ErrorActionPreference = "Stop"
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$modRoot = Split-Path -Parent $here

dotnet build (Join-Path $here "RivalStations.csproj") -c Release
if ($LASTEXITCODE -ne 0) { throw "build failed" }

$dll = Join-Path $here "bin\Release\RivalStations.dll"
if (-not (Test-Path $dll)) { throw "dll not found at $dll" }

$dest = Join-Path $GameDir "Mods\rival-stations"
New-Item -ItemType Directory -Force -Path $dest | Out-Null
Copy-Item $dll $dest -Force
Copy-Item (Join-Path $modRoot "manifest.xml") $dest -Force
Write-Host "deployed -> $dest"
Write-Host "enable in game: Mods menu -> Rival Stations -> Activate -> restart"
