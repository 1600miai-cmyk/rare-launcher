# Replaces an app's installer by the same one with the Rare window in front.
#   .\tools\wrap.ps1 rare-cutter 21.18 C:\path\RareCut-Setup-v21.18.exe C:\path\RareCutter.ico
param(
    [Parameter(Mandatory)][string]$App,
    [Parameter(Mandatory)][string]$Version,
    [Parameter(Mandatory)][string]$Installer,
    [Parameter(Mandatory)][string]$Icon
)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\installer.ps1"
$entry = (Get-Content -Raw -Encoding UTF8 "$launcher\catalog.json" | ConvertFrom-Json).apps | Where-Object id -eq $App
if (!$entry) { throw "Unknown app: $App. Add it to catalog.json." }
$Installer = (Resolve-Path -LiteralPath $Installer).Path
$Icon = (Resolve-Path -LiteralPath $Icon).Path
$engine = "$Installer.engine"
Move-Item -LiteralPath $Installer -Destination $engine -Force
try { New-StyledInstaller $entry $Version $engine $Icon $Installer }
catch { Move-Item -LiteralPath $engine -Destination $Installer -Force; throw }
Remove-Item -LiteralPath $engine
Write-Output "$(Split-Path $Installer -Leaf) now has the Rare window."
