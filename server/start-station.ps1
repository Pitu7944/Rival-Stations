# Rival Stations — Station Server launcher.
# Runs the game headless as the shared-world server. The host machine cannot
# play on this Steam account while the server runs (Accomplice-style caveat).
#
#   start-station.ps1                     # default station, port 27700
#   start-station.ps1 -Config C:\Stations\arcadia.json
param(
    [string]$Config = "",                # path or inline JSON
    [string]$DataDir = "C:\Stations\Arcadia-7",
    [string]$GameDir = "C:\Program Files (x86)\Steam\steamapps\common\Probably Stolen",
    [int]$Port = 27700
)

$ErrorActionPreference = "Stop"
$exe = Join-Path $GameDir "Probably Stolen.exe"
if (-not (Test-Path $exe)) { throw "Probably Stolen.exe not found at '$exe'" }

New-Item -ItemType Directory -Force -Path $DataDir | Out-Null

# config: inline JSON beats file beats defaults
$cfgJson = if ($Config -and (Test-Path $Config)) { Get-Content $Config -Raw }
           elseif ($Config) { $Config }
           else { '{ "port": ' + $Port + ', "name": "Arcadia-7", "password": "", "maxPlayers": 8 }' }

$args = @("-batchmode", "-nographics", "--rs-server",
          "--rs-config=$cfgJson",
          "--rs-data=$DataDir")

Write-Host "Starting station server on port $Port (data: $DataDir)..."
Write-Host "NOTE: Steam will ask to confirm custom launch arguments; accept it."
& $exe @args
