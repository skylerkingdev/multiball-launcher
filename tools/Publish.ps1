<#
.SYNOPSIS
  Builds a self-contained Multiball (app + supervisor, win-x64) into publish\multiball, and the one-file download
  publish\MultiballLauncher.exe. No .NET install is needed to run either.

.DESCRIPTION
  publish\multiball is what installs and updates use (the release zip). MultiballLauncher.exe is the same app in one
  file, for people downloading it: it runs as it is, and its "Install on this PC" (System menu) or
  "MultiballLauncher.exe install" fetches the matching signed release and installs that.
  Install the folder build with:  publish\multiball\multiball.exe install [--no-autostart]
#>
param([string]$Configuration = 'Release')
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$out = Join-Path $root 'publish\multiball'
$single = Join-Path $root 'publish\single'
$dotnet = (Get-Command dotnet -ErrorAction SilentlyContinue).Source
if (-not $dotnet) { $dotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe' }
foreach ($d in $out, $single) { if (Test-Path $d) { Remove-Item $d -Recurse -Force } }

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

& $dotnet publish (Join-Path $root 'src\Multiball.App') -c $Configuration -r win-x64 --self-contained true -o $single -nologo -v quiet `
    -p:DebugType=none -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true
if ($LASTEXITCODE -ne 0) { throw 'one-file publish failed' }
$exe = Join-Path $root 'publish\MultiballLauncher.exe'
Copy-Item (Join-Path $single 'multiball.exe') $exe -Force
$extra = @(Get-ChildItem $single -File | Where-Object { $_.Name -ne 'multiball.exe' -and $_.Extension -ne '.pdb' } | ForEach-Object Name)
if ($extra) { Write-Warning "the one-file build left files beside it (not in MultiballLauncher.exe): $($extra -join ', ')" }
Write-Host ("one-file download {0} ({1:0} MB)" -f $exe, ((Get-Item $exe).Length / 1MB))
