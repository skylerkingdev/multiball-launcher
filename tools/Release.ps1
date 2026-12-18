<#
.SYNOPSIS
  Builds, zips and signs a Multiball Launcher release (the version in Directory.Build.props), and publishes it.

.DESCRIPTION
  dist\v<version>\ gets multiball-<version>.zip (the published build) and multiball-release.json (its size, SHA-256
  and the release key's signature over them). Cabinets install only releases signed with the key whose public half is
  built into them (src\Multiball.Core\Updates.cs); the private key is keys\update-signing.pem, never committed.

  -GitHub    publishes the release on GitHub as tag v<version> on the pushed HEAD (needs a clean, pushed main;
             signs in with the GitHub credentials git already uses). Cabinets on "early" take it at their next check
             (every 6 hours, or Check now in the companion), "stable" ones after 2 days. Delete a bad release on GitHub
             within those 2 days and stable cabinets never see it.
  -Feed DIR  copies the release into a folder feed instead (tests: settings.json "updateFeed": DIR).

.EXAMPLE
  tools\Release.ps1 -Notes "Self-updates", "Faster wheel" -GitHub
#>
param([string[]]$Notes = @(), [switch]$GitHub, [string]$Feed)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$dotnet = (Get-Command dotnet -ErrorAction SilentlyContinue).Source
if (-not $dotnet) { $dotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe' }
$version = ([xml](Get-Content (Join-Path $root 'Directory.Build.props'))).Project.PropertyGroup.Version
if ($version -notmatch '^\d+\.\d+\.\d+$') { throw "version '$version' in Directory.Build.props is not x.y.z" }
$keys = Join-Path $root 'keys'
if (-not (Test-Path (Join-Path $keys 'update-signing.pem'))) { throw "no release key in $keys (update-signing.pem): restore it from your backup" }

$git = $null
if ($GitHub) {
    $git = (Get-Command git -ErrorAction SilentlyContinue).Source
    if (-not $git) { $git = (Get-ChildItem "$env:LOCALAPPDATA\GitHubDesktop" -Recurse -Filter git.exe -ErrorAction SilentlyContinue | Sort-Object FullName -Descending | Select-Object -First 1).FullName }
    if (-not $git) { throw 'git not found' }
    Push-Location $root
    try {
        if (& $git status --porcelain) { throw 'commit everything first: a release is built from the pushed HEAD' }
        & $git fetch -q origin
        $head = (& $git rev-parse HEAD).Trim()
        if ($head -ne (& $git rev-parse origin/main).Trim()) { throw 'push first: HEAD is not origin/main' }
    } finally { Pop-Location }
}

& (Join-Path $PSScriptRoot 'Publish.ps1')
$out = Join-Path $root "dist\v$version"
if (Test-Path $out) { Remove-Item $out -Recurse -Force }
New-Item -ItemType Directory -Force $out | Out-Null
$zip = Join-Path $out "multiball-$version.zip"
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory((Join-Path $root 'publish\multiball'), $zip, [IO.Compression.CompressionLevel]::Optimal, $false)
$notesFile = Join-Path $out 'notes.txt'
[IO.File]::WriteAllLines($notesFile, [string[]]$Notes)
$manifest = Join-Path $out 'multiball-release.json'
& $dotnet run --project (Join-Path $root 'tools\Multiball.Sign') -c Release -- sign $keys $zip $version $manifest $notesFile
if ($LASTEXITCODE -ne 0) { throw 'signing failed' }
Remove-Item $notesFile
Write-Host ("signed {0} ({1:0} MB)" -f $zip, ((Get-Item $zip).Length / 1MB))

if ($Feed) {
    $dest = Join-Path $Feed "v$version"
    New-Item -ItemType Directory -Force $dest | Out-Null
    Copy-Item $zip, $manifest $dest -Force
    Write-Host "copied to the feed $dest"
}

if ($GitHub) {
    # The token git's credential manager keeps for github.com (the same sign-in git push uses).
    $cred = "protocol=https`nhost=github.com`n`n" | & $git credential fill
    $token = ($cred | Where-Object { $_ -like 'password=*' }) -replace '^password=', ''
    if (-not $token) { throw 'no GitHub sign-in found for git' }
    $repo = 'skylerkingdev/multiball-launcher'
    $h = @{ Authorization = "Bearer $token"; Accept = 'application/vnd.github+json'; 'User-Agent' = 'multiball-release' }
    $intro = "**Download ``MultiballLauncherSetup.exe`` below and run it.** It installs for your Windows user (no admin): " +
             "Start menu shortcuts for cabinet mode, desktop mode and the companion, an entry in Settings > Apps, and " +
             "updates by itself.`n`nOr ``MultiballLauncher-$version-portable.zip``: unzip it and run ``multiball.exe``, " +
             "nothing installed. (``multiball-$version.zip`` and ``multiball-release.json`` are what installed copies update from.)" +
             "`n`nWindows may say it protected your PC the first time (the download is not code-signed): More info, then Run anyway.`n`n## What changed`n"
    $body = @{ tag_name = "v$version"; target_commitish = $head; name = "Multiball Launcher $version"
               body = $intro + (($Notes | ForEach-Object { "- $_" }) -join "`n"); draft = $false; prerelease = $false } | ConvertTo-Json
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
    # As UTF-8 bytes: Windows PowerShell would send a string in the system code page.
    $rel = Invoke-RestMethod -Method Post -Uri "https://api.github.com/repos/$repo/releases" -Headers $h -Body ([Text.Encoding]::UTF8.GetBytes($body)) -ContentType 'application/json; charset=utf-8'
    $setup = Join-Path $root 'publish\MultiballLauncherSetup.exe'
    $portable = Join-Path $out "MultiballLauncher-$version-portable.zip"
    Copy-Item $zip $portable -Force # the same build: the update zip under a name people can tell apart
    foreach ($file in $setup, $portable, $zip, $manifest) {
        $name = Split-Path $file -Leaf
        $type = if ($name -like '*.zip') { 'application/zip' } elseif ($name -like '*.exe') { 'application/vnd.microsoft.portable-executable' } else { 'application/json' }
        $url = $rel.upload_url -replace '\{.*\}$', "?name=$name"
        Invoke-RestMethod -Method Post -Uri $url -Headers $h -InFile $file -ContentType $type | Out-Null
        Write-Host "uploaded $name"
    }
    Write-Host "published $($rel.html_url)"
}
