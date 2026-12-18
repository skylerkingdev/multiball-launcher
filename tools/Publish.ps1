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
$version = ([xml](Get-Content (Join-Path $root 'Directory.Build.props'))).Project.PropertyGroup.Version
foreach ($d in $out, (Join-Path $root 'publish\single')) { if (Test-Path $d) { Remove-Item $d -Recurse -Force } }
foreach ($f in 'MultiballLauncher.exe', 'MultiballLauncherSetup.exe') { $p = Join-Path $root "publish\$f"; if (Test-Path $p) { Remove-Item $p -Force } }

# The profiles as they are in the repo, built into the app (an embedded resource): a cabinet has them before it ever
# downloads newer ones.
$bundle = Join-Path $root 'publish\profiles-bundle\multiball-profiles.json'
& $dotnet run --project (Join-Path $root 'tools\Multiball.Sign') -c $Configuration -- profiles (Join-Path $root 'profiles') $bundle
if ($LASTEXITCODE -ne 0) { throw 'building the profiles failed' }

foreach ($project in 'src\Multiball.App', 'src\Multiball.Watch') {
    & $dotnet publish (Join-Path $root $project) -c $Configuration -r win-x64 --self-contained true -o $out -nologo -v quiet -p:DebugType=none
    if ($LASTEXITCODE -ne 0) { throw "publish of $project failed" }
}
$size = (Get-ChildItem $out -Recurse -File | Measure-Object Length -Sum).Sum / 1MB
Write-Host ("published to {0} ({1:0} MB)" -f $out, $size)

& $iscc /Q "/DAppVersion=$version" "/DSourceDir=$out" "/DOutputDir=$(Join-Path $root 'publish')" (Join-Path $root 'installer\multiball.iss')
if ($LASTEXITCODE -ne 0) { throw 'building the setup failed' }
$setup = Join-Path $root 'publish\MultiballLauncherSetup.exe'
Write-Host ("setup {0} ({1:0} MB)" -f $setup, ((Get-Item $setup).Length / 1MB))
