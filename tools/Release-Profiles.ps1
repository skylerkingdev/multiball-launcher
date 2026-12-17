<#
.SYNOPSIS
  Publishes the repo's profiles\ folder to cabinets, without an app release.

.DESCRIPTION
  Builds multiball-profiles.json from profiles\ (one folder per game: profile.json, and tables.json for games whose
  tables are codes), signs it with the release key (multiball-profiles.sig.json) and puts both on the GitHub release
  tagged "profiles" (a pre-release, so it is never "Latest"), replacing what was there. Cabinets check it along with
  their update check (every 6 hours, or Check now): games that follow a profile get its new tables, and its new launch
  setup if theirs was never changed.

  Change a profile, commit and push, then run this. -Feed DIR copies the bundle to a folder instead (tests:
  settings.json "profilesFeed": DIR).

.EXAMPLE
  tools\Release-Profiles.ps1 -GitHub
#>
param([switch]$GitHub, [string]$Feed)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$dotnet = (Get-Command dotnet -ErrorAction SilentlyContinue).Source
if (-not $dotnet) { $dotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe' }
$keys = Join-Path $root 'keys'
if (-not (Test-Path (Join-Path $keys 'update-signing.pem'))) { throw "no release key in $keys (update-signing.pem): restore it from your backup" }

$git = $null
if ($GitHub) {
    $git = (Get-Command git -ErrorAction SilentlyContinue).Source
    if (-not $git) { $git = (Get-ChildItem "$env:LOCALAPPDATA\GitHubDesktop" -Recurse -Filter git.exe -ErrorAction SilentlyContinue | Sort-Object FullName -Descending | Select-Object -First 1).FullName }
    if (-not $git) { throw 'git not found' }
    Push-Location $root
    try {
        if (& $git status --porcelain -- profiles) { throw 'commit the profiles first: what is published must be in the repo' }
        & $git fetch -q origin
        if ((& $git rev-parse HEAD).Trim() -ne (& $git rev-parse origin/main).Trim()) { throw 'push first: HEAD is not origin/main' }
    } finally { Pop-Location }
}

$out = Join-Path $root 'dist\profiles'
if (Test-Path $out) { Remove-Item $out -Recurse -Force }
New-Item -ItemType Directory -Force $out | Out-Null
$bundle = Join-Path $out 'multiball-profiles.json'
$sig = Join-Path $out 'multiball-profiles.sig.json'
& $dotnet run --project (Join-Path $root 'tools\Multiball.Sign') -c Release -- profiles (Join-Path $root 'profiles') $bundle
if ($LASTEXITCODE -ne 0) { throw 'building the profiles failed' }
& $dotnet run --project (Join-Path $root 'tools\Multiball.Sign') -c Release -- sign-profiles $keys $bundle $sig
if ($LASTEXITCODE -ne 0) { throw 'signing the profiles failed' }
Write-Host "signed $bundle"

if ($Feed) {
    New-Item -ItemType Directory -Force $Feed | Out-Null
    Copy-Item $bundle, $sig $Feed -Force
    Write-Host "copied to the feed $Feed"
}

if ($GitHub) {
    $cred = "protocol=https`nhost=github.com`n`n" | & $git credential fill
    $token = ($cred | Where-Object { $_ -like 'password=*' }) -replace '^password=', ''
    if (-not $token) { throw 'no GitHub sign-in found for git' }
    $repo = 'skylerkingdev/multiball-launcher'
    $h = @{ Authorization = "Bearer $token"; Accept = 'application/vnd.github+json'; 'User-Agent' = 'multiball-release' }
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
    $rel = $null
    try { $rel = Invoke-RestMethod -Uri "https://api.github.com/repos/$repo/releases/tags/profiles" -Headers $h } catch { if ($_.Exception.Response.StatusCode.value__ -ne 404) { throw } }
    if (-not $rel) {
        $body = @{ tag_name = 'profiles'; target_commitish = 'main'; name = 'Game profiles'; prerelease = $true
                   body = 'The game profiles Multiball Launcher cabinets follow (built from the profiles folder). Updated in place.' } | ConvertTo-Json
        $rel = Invoke-RestMethod -Method Post -Uri "https://api.github.com/repos/$repo/releases" -Headers $h -Body $body -ContentType 'application/json'
    }
    foreach ($a in $rel.assets) { Invoke-RestMethod -Method Delete -Uri "https://api.github.com/repos/$repo/releases/assets/$($a.id)" -Headers $h | Out-Null }
    # The bundle first: a cabinet reading the signature before both are up finds no matching bundle and tries later.
    foreach ($file in $bundle, $sig) {
        $name = Split-Path $file -Leaf
        $url = $rel.upload_url -replace '\{.*\}$', "?name=$name"
        Invoke-RestMethod -Method Post -Uri $url -Headers $h -InFile $file -ContentType 'application/json' | Out-Null
        Write-Host "uploaded $name"
    }
    Write-Host "published $($rel.html_url)"
}
