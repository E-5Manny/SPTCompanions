<#
.SYNOPSIS
  Builds the Companions server mod and client plugin and packages an install-ready zip.

.EXAMPLE
  .\build.ps1 -GamePath "C:\Games\SPT"
  .\build.ps1 -GamePath "C:\Games\SPT" -Install   # also copies both parts into your game folder
#>
param(
    [Parameter(Mandatory = $true)][string]$GamePath,
    [string]$ServerFolder = "SPT_Runtime",
    # WTT-ServerCommonLib.dll, when it isn't in the game folder's server mods
    [string]$WttServerLib = "",
    [switch]$Install
)

$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$modFolder = "e4manny-rhea-companion"
$version = "1.1.0"
$spt = "spt5.0"

if (-not (Test-Path (Join-Path $GamePath "GameAssembly.dll"))) {
    throw "Couldn't find GameAssembly.dll under '$GamePath'. Point -GamePath at your SPT 5.0 game folder."
}

Write-Host "Building server mod..." -ForegroundColor Cyan
# SptPath is where the server project finds WTT-ServerCommonLib, which it is compiled against
$serverArgs = @("-p:SptPath=$GamePath", "-p:SptServerFolder=$ServerFolder")
if ($WttServerLib) { $serverArgs += "-p:WttServerLib=$WttServerLib" }
dotnet build "$root\Server\SPTCompanions.Server.csproj" -c Release @serverArgs
if ($LASTEXITCODE -ne 0) { throw "Server build failed" }

Write-Host "Building client plugin..." -ForegroundColor Cyan
dotnet build "$root\Client\SPTCompanions.Client.csproj" -c Release
if ($LASTEXITCODE -ne 0) { throw "Client build failed" }

# Stage the release layout
$stage = Join-Path $root "Release\stage"
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
$serverOut = Join-Path $stage "$ServerFolder\user\mods\$modFolder"
$clientOut = Join-Path $stage "BepInEx\plugins\$modFolder"
New-Item -ItemType Directory -Force -Path $serverOut, $clientOut | Out-Null

Copy-Item "$root\Server\bin\Release\$modFolder\SPTCompanions.Server.dll" $serverOut
# Her places and quest items in the maps, read from the mod's folder by WTT-ServerCommonLib
Copy-Item "$root\Server\db" $serverOut -Recurse
# Her own head, which isn't in the repository. The manifest only goes with it: naming a bundle that isn't there is an error
$head = "heads\mw4_valen_default_head_eft_head.bundle"
if (Test-Path "$root\Server\bundles\$head") {
    New-Item -ItemType Directory -Force -Path "$serverOut\bundles\heads" | Out-Null
    Copy-Item "$root\Server\bundles\$head" "$serverOut\bundles\$head"
    Copy-Item "$root\Server\bundles.json" $serverOut
} else {
    Write-Warning "Server\bundles\$head isn't there: this build has Rhea masked"
}
# The README and licences go in the mod's own folder, so extracting into the game folder leaves nothing loose at its root
Copy-Item "$root\README.md", "$root\LICENSE", "$root\THIRD-PARTY-NOTICES.md" $serverOut
Copy-Item "$root\Client\bin\Release\SPTCompanions.Client.dll" $clientOut

$zip = Join-Path $root "Release\$modFolder-$version-$spt.zip"
if (Test-Path $zip) { Remove-Item $zip -Force }
Compress-Archive -Path (Join-Path $stage "*") -DestinationPath $zip
Write-Host "Created $zip" -ForegroundColor Green

if ($Install) {
    Copy-Item (Join-Path $stage "*") $GamePath -Recurse -Force
    Write-Host "Installed into $GamePath" -ForegroundColor Green
}
