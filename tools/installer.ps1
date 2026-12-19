# Puts the same window in front of any app's installer. Used by build.ps1 and tools\wrap.ps1.
$launcher = Split-Path $PSScriptRoot
$framework = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$makensis = @("$env:USERPROFILE\RareSniffer-Tools\nsis\Bin\makensis.exe", "${env:ProgramFiles(x86)}\NSIS\makensis.exe", "$env:ProgramFiles\NSIS\makensis.exe") |
    Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
$references = 'System.dll', 'System.Core.dll', 'System.Web.Extensions.dll', 'System.Xaml.dll', 'WPF\WindowsBase.dll',
    'WPF\PresentationCore.dll', 'WPF\PresentationFramework.dll', 'WPF\UIAutomationTypes.dll', 'WPF\UIAutomationClient.dll' |
    ForEach-Object { "/r:$framework\$_" }

function Invoke-Compiler([string[]]$Options) {
    & "$framework\csc.exe" /nologo /codepage:65001 /optimize+ /warnaserror+ /platform:x64 $Options
    if ($LASTEXITCODE) { throw 'Compilation failed.' }
}

# $App has the same fields as an entry of catalog.json. $Engine is the finished NSIS or Inno Setup installer.
function New-StyledInstaller($App, [string]$Version, [string]$Engine, [string]$Icon, [string]$Output, [switch]$OwnUninstall) {
    $work = "$launcher\work\$($App.id)-styled"
    New-Item -ItemType Directory -Force $work | Out-Null
    $entry = @{ id = $App.id; name = $App.name; type = $App.type; uninstallKey = $App.uninstallKey; exe = $App.exe; windows = [int]$App.windows }
    if ($App.background) { $entry.background = $App.background }
    [IO.File]::WriteAllText("$work\setup.json", (@{ version = $Version; app = $entry } | ConvertTo-Json))
    $full = (@($Version.Split('.')) + '0', '0' | Select-Object -First 4) -join '.'
    $shared = 'Catalog', 'Chrome', 'GitHub', 'LocalApps', 'Motion', 'PanelWindow', 'Scramble', 'Shared', 'Spring' | ForEach-Object { "$launcher\src\$_.cs" }
    $common = @('/target:winexe', "/win32icon:$Icon", "/win32manifest:$launcher\src\app.manifest", "/resource:$work\setup.json,setup.json",
        "/resource:$launcher\src\Theme.xaml,Theme.xaml", "/resource:$launcher\src\Panel.xaml,Panel.xaml") + $references + $shared + "$launcher\setup\*.cs"
    $about = {
        param($Title)
        $file = "$work\About.cs"
        [IO.File]::WriteAllText($file, "using System.Reflection;`n[assembly: AssemblyVersion(""$full"")]`n[assembly: AssemblyTitle(""$Title"")]`n[assembly: AssemblyProduct(""$($App.name)"")]`n" +
            "[assembly: System.Runtime.Versioning.TargetFramework("".NETFramework,Version=v4.8"", FrameworkDisplayName = "".NET Framework 4.8"")]`n")
        $file
    }
    $extra = @("/resource:$Engine,engine.exe")
    if (!$OwnUninstall) {
        Invoke-Compiler (@("/out:$work\remove.exe") + $common + (& $about "Uninstall $($App.name)"))
        $extra += "/resource:$work\remove.exe,remove.exe"
    }
    Invoke-Compiler (@("/out:$Output") + $extra + $common + (& $about "$($App.name) Setup"))
}
