<#
.SYNOPSIS
  Builds a self-contained Multiball (app + supervisor, win-x64) into publish\multiball. No .NET install is needed to
  run it. Install it with:  publish\multiball\multiball.exe install [--no-autostart]
#>
param([string]$Configuration = 'Release')
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$out = Join-Path $root 'publish\multiball'
$dotnet = (Get-Command dotnet -ErrorAction SilentlyContinue).Source
if (-not $dotnet) { $dotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe' }
if (Test-Path $out) { Remove-Item $out -Recurse -Force }
foreach ($project in 'src\Multiball.App', 'src\Multiball.Watch') {
    & $dotnet publish (Join-Path $root $project) -c $Configuration -r win-x64 --self-contained true -o $out -nologo -v quiet -p:DebugType=none
    if ($LASTEXITCODE -ne 0) { throw "publish of $project failed" }
}
# The profiles as they are in the repo, built in: a cabinet has them before it ever downloads newer ones.
& $dotnet run --project (Join-Path $root 'tools\Multiball.Sign') -c $Configuration -- profiles (Join-Path $root 'profiles') (Join-Path $out 'profiles\multiball-profiles.json')
if ($LASTEXITCODE -ne 0) { throw 'building the profiles failed' }
$size = (Get-ChildItem $out -Recurse -File | Measure-Object Length -Sum).Sum / 1MB
Write-Host ("published to {0} ({1:0} MB)" -f $out, $size)
