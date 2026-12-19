# One way to release every app: same checks, same tag (vX.Y.Z), same files on GitHub.
#   .\tools\publish.ps1 rare-cutter C:\path\to\rare-cutter            builds and checks, sends nothing
#   .\tools\publish.ps1 rare-cutter C:\path\to\rare-cutter -Publish   also publishes the release
# Each app is described in tools\projects.json.
param(
    [Parameter(Mandatory)][string]$App,
    [string]$Path,
    [switch]$Publish
)
$ErrorActionPreference = 'Stop'
$owner = '1600miai-cmyk'
if (!$Path) { $Path = Split-Path $PSScriptRoot }

function Find-Tool([string]$Name, [string[]]$Places) {
    $known = $Places | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
    if ($known) { return $known }
    $command = Get-Command $Name -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($command) { return $command.Source }
}
function Invoke-Git {
    $output = & $git $args
    if ($LASTEXITCODE) { throw "git $($args[0]) failed." }
    return $output
}

$project = (Get-Content -Raw -Encoding UTF8 "$PSScriptRoot\projects.json" | ConvertFrom-Json).$App
if (!$project) { throw "Unknown app: $App. Add it to tools\projects.json." }
$git = Find-Tool 'git.exe' "$env:ProgramFiles\Git\cmd\git.exe"
$gh = Find-Tool 'gh.exe' "$env:USERPROFILE\RareSniffer-Tools\gh\bin\gh.exe", "$env:ProgramFiles\GitHub CLI\gh.exe"
if (!$env:ISCC) { $env:ISCC = Find-Tool 'ISCC.exe' "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe" }
if (!$env:NSIS) { $env:NSIS = Find-Tool 'makensis.exe' "$env:USERPROFILE\RareSniffer-Tools\nsis\Bin\makensis.exe", "${env:ProgramFiles(x86)}\NSIS\makensis.exe" }
if (!$git) { throw 'Git is missing.' }
if (($project.build -match 'NSIS') -and !$env:NSIS) { throw 'NSIS is missing.' }
if ($Publish -and !$gh) { throw 'GitHub CLI is missing.' }
if (($project.build -match 'ISCC') -and !$env:ISCC) { throw 'Inno Setup 6 is missing. Install it from https://jrsoftware.org/isdl.php' }

Push-Location -LiteralPath $Path
try {
    # 1. The folder is the right one, saved, and up to date with GitHub.
    $remote = Invoke-Git config remote.origin.url
    if ($remote -notmatch "github\.com[/:]$owner/$($project.repo)(\.git)?$") { throw "This folder is not $owner/$($project.repo)." }
    if ((Invoke-Git rev-parse --abbrev-ref HEAD) -ne 'main') { throw 'Switch to the main branch first.' }
    if (Invoke-Git status --porcelain) { throw 'Some changes are not committed.' }
    $null = Invoke-Git fetch --quiet origin
    $behind = [int](Invoke-Git rev-list --count HEAD..origin/main)
    if ($behind) { throw "GitHub has $behind commit(s) missing here." }

    # 2. The version is new, and the launcher will recognise the installer.
    $match = [regex]::Match((Get-Content -Raw -Encoding UTF8 $project.versionFile), $project.versionPattern)
    if (!$match.Success) { throw "No version found in $($project.versionFile)." }
    $version = $match.Groups[1].Value
    $tag = "v$version"
    if (Invoke-Git ls-remote --tags origin "refs/tags/$tag") { throw "$tag is already published. Change the version first." }
    $listed = (Get-Content -Raw -Encoding UTF8 "$PSScriptRoot\..\catalog.json" | ConvertFrom-Json).apps | Where-Object id -eq $App
    if ($listed -and ($listed.installer -ne $project.installer -or $listed.repo -ne $project.repo)) {
        throw 'catalog.json and tools\projects.json disagree on the installer or the repository.'
    }

    # 3. Build, from nothing older than this run.
    $installer = Join-Path $project.output ($project.installer -replace '\{version\}', $version)
    if (Test-Path -LiteralPath $installer) { Remove-Item -LiteralPath $installer }
    foreach ($step in $project.build) {
        Write-Host "> $step"
        & powershell.exe -NoProfile -ExecutionPolicy Bypass -Command "`$ErrorActionPreference='Stop'; $step; exit `$LASTEXITCODE"
        if ($LASTEXITCODE) { throw "Build step failed: $step" }
    }
    if (!(Test-Path -LiteralPath $installer)) { throw "The build did not create $installer." }
    if ($project.icon) { & "$PSScriptRoot\wrap.ps1" $App $version $installer $project.icon }   # the window every Rare app shares
    $hash = (Get-FileHash -LiteralPath $installer -Algorithm SHA256).Hash.ToLower()
    $sums = Join-Path $project.output 'SHA256SUMS.txt'
    [IO.File]::WriteAllText((Join-Path (Get-Location) $sums), "$hash  $(Split-Path $installer -Leaf)`n")
    Write-Host "$($project.title) $version · $([math]::Round((Get-Item $installer).Length / 1MB, 1)) MB · $hash"
    if (!$Publish) { Write-Host "$tag is ready. Nothing was sent. Add -Publish to release it."; return }

    # 4. Send a draft, compare what GitHub received, and only then make it public.
    $commit = Invoke-Git rev-parse HEAD
    $null = Invoke-Git push origin HEAD:main
    $notes = "**$($project.title) $version** for Windows.`n`n" +
        "Install it with [Rare Launcher](https://github.com/$owner/rare-launcher/releases/latest), or download the **Setup** file below.`nAlready installed? Update it from the launcher."
    & $gh release create $tag --draft (@($installer, $sums) + $project.extras) --repo "$owner/$($project.repo)" --target $commit --title "$($project.title) $version" --notes $notes
    if ($LASTEXITCODE) { throw 'GitHub refused the release.' }
    $assets = (& $gh release view $tag --repo "$owner/$($project.repo)" --json assets | ConvertFrom-Json).assets
    $sent = $assets | Where-Object name -eq (Split-Path $installer -Leaf)
    if ($sent.digest -ne "sha256:$hash") { throw "The installer on GitHub differs from the one built here. $tag stays a draft." }
    & $gh release edit $tag --repo "$owner/$($project.repo)" --draft=false --latest
    if ($LASTEXITCODE) { throw "$tag is still a draft on GitHub." }
    Write-Host "$tag is published. The launcher offers it at its next check."
} finally { Pop-Location }
