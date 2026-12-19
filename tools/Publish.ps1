<#
.SYNOPSIS
  Builds a self-contained Multiball (app + supervisor, win-x64) into publish\multiball, and the setup
  publish\MultiballLauncherSetup.exe. No .NET install is needed to run either.

.DESCRIPTION
  publish\multiball is what installs and updates use (the release zip, also offered as the portable zip).
  MultiballLauncherSetup.exe (installer\multiball.iss, Inno Setup 7) is what people download: it asks cabinet or
  desktop, then runs "multiball.exe install" from the build it carries.
  Install the folder build by hand with:  publish\multiball\multiball.exe install [--mode cabinet|desktop] [--no-autostart]
#>
param([string]$Configuration = 'Release')
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$out = Join-Path $root 'publish\multiball'
$dotnet = (Get-Command dotnet -ErrorAction SilentlyContinue).Source
if (-not $dotnet) { $dotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe' }
$iscc = @("$env:LOCALAPPDATA\Programs\Inno Setup 7\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 7\ISCC.exe", "$env:ProgramFiles\Inno Setup 7\ISCC.exe") |
    Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw 'Inno Setup 7 is needed to build the setup (ISCC.exe): https://jrsoftware.org/isdl.php' }
# Directory.Build.props has more than one PropertyGroup: only one holds the version (the others give $null here).
$version = ([xml](Get-Content (Join-Path $root 'Directory.Build.props'))).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
if ($version -notmatch '^\d+\.\d+\.\d+$') { throw "version '$version' in Directory.Build.props is not x.y.z" }
if (Test-Path $out) { Remove-Item $out -Recurse -Force }
$setup = Join-Path $root 'publish\MultiballLauncherSetup.exe'
if (Test-Path $setup) { Remove-Item $setup -Force }

# The profiles as they are in the repo, built into the app (an embedded resource): a cabinet has them before it ever
# downloads newer ones.
$bundle = Join-Path $root 'publish\profiles-bundle\multiball-profiles.json'
& $dotnet run --project (Join-Path $root 'tools\Multiball.Sign') -c $Configuration -- profiles (Join-Path $root 'profiles') $bundle
if ($LASTEXITCODE -ne 0) { throw 'building the profiles failed' }

foreach ($project in 'src\Multiball.App', 'src\Multiball.Watch') {
    & $dotnet publish (Join-Path $root $project) -c $Configuration -r win-x64 --self-contained true -o $out -nologo -v quiet -p:DebugType=embedded
    if ($LASTEXITCODE -ne 0) { throw "publish of $project failed" }
}

# The licences go with the build, so with the setup, the portable zip and every installed copy: LICENSE.txt is
# Multiball Launcher's own, THIRD-PARTY-NOTICES.txt is NOTICE.md followed by the notice files that the packages in
# this very build carry for the software inside them (.NET, ASP.NET Core, Skia and what Skia uses), unchanged.
#
# Which packages are in the build is read from the build, not listed here and not taken from what was restored: a
# package is in the build when at least one of its files is in the output, byte for byte. A package that was restored
# but has no file there (one for another system, or one whose file lost to a newer one of the runtime) is not
# shipped, so it is not in NOTICE.md and its notice file is not added. NOTICE.md is checked against exactly that:
# the publish stops when it leaves out a package that is in the build, or names one that is not.
$utf8 = New-Object Text.UTF8Encoding $false
function Get-WindowsText([string]$file) { [IO.File]::ReadAllText($file) -replace "`r?`n", "`r`n" }
function Test-InBuild([string]$file) {
    $built = Join-Path $out (Split-Path $file -Leaf)
    return (Test-Path -LiteralPath $built) -and (Get-Item -LiteralPath $built).Length -eq (Get-Item -LiteralPath $file).Length -and
        (Get-FileHash -LiteralPath $built -Algorithm SHA256).Hash -eq (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash
}
[IO.File]::WriteAllText((Join-Path $out 'LICENSE.txt'), (Get-WindowsText (Join-Path $root 'LICENSE')), $utf8)
$noticeText = [IO.File]::ReadAllText((Join-Path $root 'NOTICE.md'))
$inBuild = [ordered]@{}   # "Name Version" -> the package's folder, for the packages in the build
$notInBuild = @()         # "Name Version" of restored packages with no file in the build
foreach ($project in 'src\Multiball.App', 'src\Multiball.Watch') {
    $assets = Get-Content (Join-Path $root "$project\obj\project.assets.json") -Raw | ConvertFrom-Json
    $target = $assets.targets.PSObject.Properties | Where-Object { $_.Name -like '*/win-x64' } | Select-Object -First 1
    if (-not $target) { throw "$project was not restored for win-x64" }
    # each package with the files it would put in a win-x64 build
    $candidates = @()
    foreach ($lib in $target.Value.PSObject.Properties | Where-Object { $_.Value.type -eq 'package' }) {
        $files = @()
        foreach ($kind in 'runtime', 'native') {
            if ($lib.Value.$kind) { $files += @($lib.Value.$kind.PSObject.Properties.Name | Where-Object { $_ -notmatch '/_\._$' }) }
        }
        $candidates += @{ Package = $lib.Name; Files = $files }
    }
    # The runtime itself (self-contained): "Microsoft.NETCore.App.Runtime.win-x64", its version as "[x.y.z, x.y.z]".
    foreach ($framework in $assets.project.frameworks.PSObject.Properties) {
        foreach ($d in @($framework.Value.downloadDependencies)) {
            if ($d) { $candidates += @{ Package = "$($d.name)/$(($d.version -replace '[\[\]\s]', '') -replace ',.*$', '')"; Files = $null } }
        }
    }
    foreach ($candidate in $candidates) {
        $name = $candidate.Package.Replace('/', ' ')
        if ($inBuild.Contains($name)) { continue }
        $dir = $assets.packageFolders.PSObject.Properties.Name | ForEach-Object { Join-Path $_ $candidate.Package.ToLowerInvariant() } |
            Where-Object { Test-Path $_ } | Select-Object -First 1
        if (-not $dir) { throw "package $($candidate.Package) is not in the package folders: its licence cannot be checked" }
        $files = if ($null -ne $candidate.Files) { @($candidate.Files | ForEach-Object { Join-Path $dir ($_ -replace '/', '\') }) }
                 else { @(Get-ChildItem $dir -Recurse -File -Include *.dll, *.exe | ForEach-Object { $_.FullName }) }
        $found = $false
        foreach ($file in $files) { if (Test-InBuild $file) { $found = $true; break } }
        if ($found) { $inBuild[$name] = $dir; $notInBuild = @($notInBuild | Where-Object { $_ -ne $name }) }
        elseif ($notInBuild -notcontains $name) { $notInBuild += $name }
    }
}
foreach ($name in $inBuild.Keys) {
    # the runtime packs are named in NOTICE.md by the framework they are (Microsoft.NETCore.App), the rest by name and version
    $as = if ($name -match '^(Microsoft\.\w+\.App)\.Runtime\.win-x64 ') { $Matches[1] } else { $name }
    if (-not $noticeText.Contains($as)) { throw "$name is in the build but NOTICE.md does not name it ('$as'): add it with its licence and copyright line" }
}
foreach ($name in $notInBuild) {
    if ($noticeText.Contains($name)) { throw "NOTICE.md names $name, which has no file in the build: take it out" }
}
$carried = [ordered]@{}   # a notice file's hash -> its bytes and the packages that carry it (many carry the same one)
foreach ($name in $inBuild.Keys) {
    foreach ($file in Get-ChildItem $inBuild[$name] -File -Filter 'THIRD-PARTY-NOTICES*') {
        $hash = (Get-FileHash $file.FullName -Algorithm SHA256).Hash
        if (-not $carried.Contains($hash)) { $carried[$hash] = @{ Bytes = [IO.File]::ReadAllBytes($file.FullName); Packages = @() } }
        $carried[$hash].Packages += $name
    }
}
$named = @($carried.Values | ForEach-Object { $_.Packages })
foreach ($needed in 'Microsoft.NETCore.App.Runtime.win-x64', 'Microsoft.AspNetCore.App.Runtime.win-x64', 'SkiaSharp.NativeAssets.Win32') {
    if (-not ($named | Where-Object { $_ -like "$needed *" })) { throw "$needed has no THIRD-PARTY-NOTICES file any more: see where its notices went and update NOTICE.md and this script" }
}
$notices = New-Object IO.MemoryStream
function Add-Notice([byte[]]$bytes) { $notices.Write($bytes, 0, $bytes.Length) }
Add-Notice $utf8.GetBytes((Get-WindowsText (Join-Path $root 'NOTICE.md')))
$rule = '=' * 100
foreach ($notice in $carried.Values) {
    Add-Notice $utf8.GetBytes("`r`n`r`n$rule`r`nThe notice file of: $($notice.Packages -join ', ')`r`n$rule`r`n`r`n")
    $bytes = $notice.Bytes
    if ($bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF) { $bytes = $bytes[3..($bytes.Length - 1)] }
    Add-Notice $bytes
}
[IO.File]::WriteAllBytes((Join-Path $out 'THIRD-PARTY-NOTICES.txt'), $notices.ToArray())
Write-Host ("licences: LICENSE.txt, THIRD-PARTY-NOTICES.txt ({0} packages in the build, {1} notice files of {2} of them; restored but not in the build: {3})" -f
    $inBuild.Count, $carried.Count, $named.Count, $(if ($notInBuild) { $notInBuild -join ', ' } else { 'none' }))

$size = (Get-ChildItem $out -Recurse -File | Measure-Object Length -Sum).Sum / 1MB
Write-Host ("published to {0} ({1:0} MB)" -f $out, $size)

& $iscc '/Q' "/DAppVersion=$version" "/DSourceDir=$out" "/DOutputDir=$(Join-Path $root 'publish')" (Join-Path $root 'installer\multiball.iss')
if ($LASTEXITCODE -ne 0) { throw 'building the setup failed' }
Write-Host ("setup {0} ({1:0} MB)" -f $setup, ((Get-Item $setup).Length / 1MB))
