# Builds bin\RareLauncher.exe and bin\RareLauncher-Setup.exe. -Test also builds and runs the tests.
# The C# compiler comes with Windows. The installer needs NSIS.
param([switch]$Test)
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
New-Item -ItemType Directory -Force bin, work | Out-Null

$framework = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$makensis = @("$env:USERPROFILE\RareSniffer-Tools\nsis\Bin\makensis.exe", "${env:ProgramFiles(x86)}\NSIS\makensis.exe", "$env:ProgramFiles\NSIS\makensis.exe") |
    Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
if (!$makensis) { throw 'NSIS is missing. Install it from https://nsis.sourceforge.io' }

$references = 'System.dll', 'System.Core.dll', 'System.Web.Extensions.dll', 'System.Xaml.dll', 'WPF\WindowsBase.dll',
    'WPF\PresentationCore.dll', 'WPF\PresentationFramework.dll', 'WPF\UIAutomationTypes.dll', 'WPF\UIAutomationClient.dll' |
    ForEach-Object { "/r:$framework\$_" }
$resources = @('/resource:catalog.json,catalog.json')
$resources += Get-ChildItem src\*.xaml | ForEach-Object { "/resource:src\$($_.Name),$($_.Name)" }
$resources += Get-ChildItem icons\*.png | ForEach-Object { "/resource:icons\$($_.Name),icons/$($_.Name)" }

function Invoke-Compiler([string[]]$Options) {
    & "$framework\csc.exe" /nologo /codepage:65001 /optimize+ /warnaserror+ /platform:x64 $Options
    if ($LASTEXITCODE) { throw 'Compilation failed.' }
}
function New-Installer([hashtable]$Values) {
    $defines = $Values.GetEnumerator() | ForEach-Object { "/D$($_.Key)=$($_.Value)" }
    & $makensis /V2 /WX $defines installer\app.nsi
    if ($LASTEXITCODE) { throw 'The installer could not be built.' }
}
function Get-Stage([string]$Name, [string[]]$Files) {
    $stage = "$PSScriptRoot\work\$Name"
    if (Test-Path -LiteralPath $stage) { Remove-Item -LiteralPath $stage -Recurse -Force }
    New-Item -ItemType Directory $stage | Out-Null
    Copy-Item $Files $stage
    return $stage
}

Invoke-Compiler (@('/target:winexe', '/out:bin\RareLauncher.exe', '/win32icon:design\RareLauncher.ico', '/win32manifest:src\app.manifest') +
    $references + $resources + 'src\*.cs')
$version = [Diagnostics.FileVersionInfo]::GetVersionInfo("$PSScriptRoot\bin\RareLauncher.exe").FileVersion -replace '\.0$'
New-Installer @{
    NAME = 'Rare Launcher'; ID = 'RareLauncher'; EXE = 'RareLauncher.exe'; VERSION = $version; DATA = 'RareLauncher'
    SRC = Get-Stage 'launcher' 'bin\RareLauncher.exe'; ICON = "$PSScriptRoot\design\RareLauncher.ico"
    OUTFILE = "$PSScriptRoot\bin\RareLauncher-Setup.exe"
}
Write-Output "Rare Launcher $version is ready in bin\"

if ($Test) {
    # A harmless stand-in app, installed and removed for real by the tests.
    Invoke-Compiler @('/target:winexe', '/out:work\RareTest.exe', 'tests\RareTest.cs')
    foreach ($v in '1.0.0', '1.1.0') {
        New-Installer @{
            NAME = 'Rare Test'; ID = 'RareTest'; EXE = 'RareTest.exe'; VERSION = $v
            SRC = Get-Stage "test-$v" 'work\RareTest.exe', 'README.md'; ICON = "$PSScriptRoot\design\RareLauncher.ico"
            OUTFILE = "$PSScriptRoot\work\RareTest-Setup-$v.exe"
        }
    }
    Invoke-Compiler (@('/target:exe', '/out:work\Tests.exe', '/main:Tests', '/win32manifest:src\app.manifest') + $references + $resources + 'src\*.cs' + 'tests\Tests.cs')
    & work\Tests.exe
    if ($LASTEXITCODE) { throw 'Tests failed.' }
}
