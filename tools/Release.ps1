<#
.SYNOPSIS
  Builds, zips and signs a Multiball Launcher release (the version in Directory.Build.props), and publishes it.

.DESCRIPTION
  dist\v<version>\ gets multiball-<version>.zip (the published build) and multiball-release.json (its size, SHA-256
  and the release key's signature over them). Cabinets install only releases signed with the key whose public half is
  built into them (src\Multiball.Core\Updates.cs); the private key is keys\update-signing.pem, never committed.

  The tests (tests\Multiball.Tests) run first; a failure stops the release before anything is built or signed.

  -GitHub    publishes the release on GitHub as tag v<version> on the pushed HEAD (needs a clean, pushed main;
             signs in with the GitHub credentials git already uses). Cabinets on "early" take it at their next check
             (every 6 hours, or Check now in the companion), "stable" ones after 2 days. Delete a bad release on GitHub
             within those 2 days and stable cabinets never see it.
  -Feed DIR  copies the release into a folder feed instead (tests: settings.json "updateFeed": DIR).
  -SignCertificate / -SignCommand / -TimestampUrl  Authenticode-sign the programs and the setup (see Publish.ps1;
             the same environment variables work too). Off when none is given.

.EXAMPLE
  tools\Release.ps1 -Notes "Self-updates", "Faster wheel" -GitHub
#>
param([string[]]$Notes = @(), [switch]$GitHub, [string]$Feed, [string]$SignCertificate, [string]$SignCommand, [string]$TimestampUrl)
$ErrorActionPreference = 'Stop'

# The top of the release page: one obvious download for people who just want it, the rest folded away. GitHub
# lists assets alphabetically and always adds "Source code", so the page text has to say which file is the one.
function Get-ReleaseIntro([string]$repo, [string]$version) {
    $setupUrl = "https://github.com/$repo/releases/download/v$version/MultiballLauncherSetup.exe"
    return "## [Download Multiball Launcher $version for Windows]($setupUrl)`n`n" +
        "Run it, then open **Multiball Launcher (cabinet)** or **(desktop)** from the Start menu. It installs for " +
        "your Windows user and keeps itself up to date.`n`n" +
        "Windows may say it protected your PC (the download is not code-signed): click **More info**, then **Run anyway**.`n`n" +
        "<details><summary>Other files</summary>`n`n" +
        "- ``MultiballLauncherSetup.exe``: the download above.`n" +
        "- ``multiball-$version.zip``: the portable version. Unzip it and run ``multiball.exe``; nothing is installed and it does not update itself. Installed copies also update from this file.`n" +
        "- ``multiball-release.json``: the signature installed copies check before updating.`n" +
        "- Source code: for developers.`n`n</details>`n`n## What changed`n"
}
function Get-AssetLabel([string]$name) {
    if ($name -like '*.exe') { return "$name (setup: recommended)" }
    if ($name -like '*.zip') { return "$name (portable: no install)" }
    return "$name (update signature)"
}
$root = Split-Path $PSScriptRoot -Parent
$dotnet = (Get-Command dotnet -ErrorAction SilentlyContinue).Source
if (-not $dotnet) { $dotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe' }
# Directory.Build.props has more than one PropertyGroup: only one holds the version (the others give $null here).
$version = ([xml](Get-Content (Join-Path $root 'Directory.Build.props'))).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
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

# No release without passing tests: they run before anything is built or signed.
& $dotnet test (Join-Path $root 'tests\Multiball.Tests') -c Release -nologo
if ($LASTEXITCODE -ne 0) { throw 'the tests failed: nothing was built or signed' }

$publishArgs = @{}
foreach ($k in 'SignCertificate', 'SignCommand', 'TimestampUrl') { if ($PSBoundParameters[$k]) { $publishArgs[$k] = $PSBoundParameters[$k] } }
& (Join-Path $PSScriptRoot 'Publish.ps1') @publishArgs
$out = Join-Path $root "dist\v$version"
if (Test-Path $out) { Remove-Item $out -Recurse -Force }
New-Item -ItemType Directory -Force $out | Out-Null
$zip = Join-Path $out "multiball-$version.zip"
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory((Join-Path $root 'publish\multiball'), $zip, [IO.Compression.CompressionLevel]::Optimal, $false)
# One bullet per note. Notes given as one block of lines are split; their own headings and "- " marks are dropped
# (this script writes the "What changed" heading and the bullets itself).
$Notes = @($Notes | ForEach-Object { $_ -split "`r?`n" } | ForEach-Object { ($_.Trim() -replace '^[-*]\s+', '').Trim() } |
    Where-Object { $_ -and $_ -notmatch '^#' })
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
    $intro = Get-ReleaseIntro $repo $version
    $body = @{ tag_name = "v$version"; target_commitish = $head; name = "Multiball Launcher $version"
               body = $intro + (($Notes | ForEach-Object { "- $_" }) -join "`n"); draft = $false; prerelease = $false } | ConvertTo-Json
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
    # As UTF-8 bytes: Windows PowerShell would send a string in the system code page.
    $rel = Invoke-RestMethod -Method Post -Uri "https://api.github.com/repos/$repo/releases" -Headers $h -Body ([Text.Encoding]::UTF8.GetBytes($body)) -ContentType 'application/json; charset=utf-8'
    $setup = Join-Path $root 'publish\MultiballLauncherSetup.exe'
    foreach ($file in $setup, $zip, $manifest) {
        $name = Split-Path $file -Leaf
        $type = if ($name -like '*.zip') { 'application/zip' } elseif ($name -like '*.exe') { 'application/vnd.microsoft.portable-executable' } else { 'application/json' }
        # The label is what the release page shows; the file name stays, since installed copies look for multiball-<version>.zip.
        $label = Get-AssetLabel $name
        $url = $rel.upload_url -replace '\{.*\}$', "?name=$name&label=$([uri]::EscapeDataString($label))"
        Invoke-RestMethod -Method Post -Uri $url -Headers $h -InFile $file -ContentType $type | Out-Null
        Write-Host "uploaded $name"
    }
    Write-Host "published $($rel.html_url)"
}
