<#
.SYNOPSIS
  Signs a Multiball Launcher release (the version in Directory.Build.props) and publishes it.

.DESCRIPTION
  dist\v<version>\ gets the setup, multiball-<version>.zip (the published build) and multiball-release.json (the
  zip's size, SHA-256 and the release key's signature over them). Cabinets install only releases signed with the key
  whose public half is built into them (src\Multiball.Core\Updates.cs); the private key is keys\update-signing.pem.
  It is never committed and never leaves this PC: the build can come from GitHub, the signature is always made here.

  -GitHub    publishes the release on GitHub as tag v<version> on the pushed HEAD (needs a clean, pushed main;
             signs in with the GitHub credentials git already uses). Cabinets on "early" take it at their next check
             (every 6 hours, or Check now in the companion), "stable" ones after 2 days. Delete a bad release on GitHub
             within those 2 days and stable cabinets never see it.
  -Feed DIR  copies the release into a folder feed instead (tests: settings.json "updateFeed": DIR).
  -Build CI | Local   where the setup and the zip are built. The default is CI with -GitHub and Local without.
             CI:    the build GitHub made of the pushed HEAD (.github\workflows\build.yml, job "package", after the
                    tests passed there). It is downloaded and checked against its own list of hashes and against the
                    commit. A commit GitHub has not built, or no longer keeps, is built now; this waits for it.
             Local: built on this PC with tools\Package.ps1 (needs Inno Setup 7), after the tests passed here.
  -SignCertificate / -SignCommand / -TimestampUrl  Authenticode-sign the programs and the setup (see Publish.ps1;
             the same environment variables work too). Off when none is given. Only with -Build Local.

.EXAMPLE
  tools\Release.ps1 -Notes "Self-updates", "Faster wheel" -GitHub
#>
param([string[]]$Notes = @(), [switch]$GitHub, [string]$Feed, [ValidateSet('CI', 'Local')][string]$Build,
      [string]$SignCertificate, [string]$SignCommand, [string]$TimestampUrl)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'   # Windows PowerShell's progress bar makes a download many times slower
$repo = 'skylerkingdev/multiball-launcher'
if (-not $Build) { $Build = if ($GitHub) { 'CI' } else { 'Local' } }
$publishArgs = @{}
foreach ($k in 'SignCertificate', 'SignCommand', 'TimestampUrl') { if ($PSBoundParameters[$k]) { $publishArgs[$k] = $PSBoundParameters[$k] } }
if ($Build -eq 'CI' -and $publishArgs.Count) { throw 'code signing needs -Build Local: the build GitHub makes is not code-signed' }

# The build GitHub made of a commit on main: the files of the "release-build" artifact of the build workflow's run
# for that commit, downloaded into $into. Starts a run when there is none (or its files are no longer kept), waits
# for one that is running, and stops when it failed.
function Get-CiBuild([hashtable]$h, [string]$head, [string]$into) {
    $api = "https://api.github.com/repos/$repo"
    $stale = @(); $asked = $false; $said = ''; $artifact = $null; $run = $null
    $giveUp = (Get-Date).AddMinutes(45)
    while (-not $artifact) {
        $runs = @((Invoke-RestMethod -Uri "$api/actions/workflows/build.yml/runs?head_sha=$head&per_page=30" -Headers $h).workflow_runs |
            Where-Object { $_.head_branch -eq 'main' -and $stale -notcontains $_.id } | Sort-Object run_number -Descending)
        $run = $runs | Select-Object -First 1
        $start = $null
        if (-not $run) { if (-not $asked) { $start = 'GitHub has no build of this commit yet' } }
        elseif ($run.status -ne 'completed') {
            $now = "waiting for GitHub's build #$($run.run_number) ($($run.status)): $($run.html_url)"
            if ($now -ne $said) { Write-Host $now; $said = $now }
        }
        elseif ($run.conclusion -ne 'success') { throw "GitHub's build of this commit did not pass ($($run.conclusion)): $($run.html_url). Nothing was signed. Run it again there, or fix it, then start over." }
        else {
            $artifact = (Invoke-RestMethod -Uri "$api/actions/runs/$($run.id)/artifacts" -Headers $h).artifacts |
                Where-Object { $_.name -eq 'release-build' -and -not $_.expired } | Select-Object -First 1
            if (-not $artifact) {
                if ($asked) { throw "GitHub's build #$($run.run_number) has no release-build files: $($run.html_url)" }
                $start = "GitHub no longer keeps the build of this commit (build #$($run.run_number))"
                $stale += $run.id
            }
        }
        if ($start) {
            $ask = [Text.Encoding]::UTF8.GetBytes('{"ref":"main"}')
            Invoke-RestMethod -Method Post -Uri "$api/actions/workflows/build.yml/dispatches" -Headers $h -Body $ask -ContentType 'application/json' | Out-Null
            Write-Host "$start`: started one (about 10 minutes)"
            $asked = $true
        }
        if (-not $artifact) {
            if ((Get-Date) -gt $giveUp) { throw "gave up waiting for GitHub's build after 45 minutes: https://github.com/$repo/actions/workflows/build.yml" }
            Start-Sleep -Seconds 20
        }
    }
    $temp = Join-Path ([IO.Path]::GetTempPath()) "multiball-ci-$($run.id)"
    if (Test-Path $temp) { Remove-Item $temp -Recurse -Force }
    New-Item -ItemType Directory -Force $temp | Out-Null
    try {
        $archive = Join-Path $temp 'release-build.zip'
        Invoke-WebRequest -Uri $artifact.archive_download_url -Headers $h -OutFile $archive -UseBasicParsing
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        [IO.Compression.ZipFile]::ExtractToDirectory($archive, (Join-Path $temp 'files'))
        $listFile = Get-ChildItem (Join-Path $temp 'files') -Recurse -File -Filter 'multiball-build.json' | Select-Object -First 1
        if (-not $listFile) { throw "GitHub's build #$($run.run_number) has no multiball-build.json" }
        $list = Get-Content $listFile.FullName -Raw | ConvertFrom-Json
        # The build must be this version of this commit, and each file what its own list says.
        if ($list.version -ne $version) { throw "GitHub's build is version $($list.version), not $version" }
        if ($list.commit -ne $head) { throw "GitHub's build is of commit $($list.commit), not of HEAD ($head)" }
        $names = @($list.files | ForEach-Object { $_.name })
        foreach ($need in 'MultiballLauncherSetup.exe', "multiball-$version.zip") { if ($names -notcontains $need) { throw "GitHub's build has no $need" } }
        foreach ($f in $list.files) {
            if ($f.name -ne [IO.Path]::GetFileName($f.name)) { throw "GitHub's build lists a path, not a file name: $($f.name)" }
            $file = Join-Path $listFile.DirectoryName $f.name
            if (-not (Test-Path -LiteralPath $file)) { throw "GitHub's build lists $($f.name) but does not have it" }
            if ((Get-Item -LiteralPath $file).Length -ne $f.size -or (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -ne $f.sha256) { throw "$($f.name) from GitHub is not the file its list describes" }
            Copy-Item -LiteralPath $file (Join-Path $into $f.name)
        }
        # And the program inside the zip is stamped with the same version and commit.
        $zipFile = [IO.Compression.ZipFile]::OpenRead((Join-Path $into "multiball-$version.zip"))
        try {
            $dll = Join-Path $temp 'multiball.dll'
            [IO.Compression.ZipFileExtensions]::ExtractToFile($zipFile.GetEntry('multiball.dll'), $dll, $true)
        } finally { $zipFile.Dispose() }
        $stamp = [Diagnostics.FileVersionInfo]::GetVersionInfo($dll).ProductVersion
        if ($stamp -ne "$version+$head") { throw "multiball.dll in GitHub's build is stamped '$stamp', not '$version+$head'" }
    } finally { Remove-Item $temp -Recurse -Force -ErrorAction SilentlyContinue }
    Write-Host "took GitHub's build #$($run.run_number) of $($head.Substring(0, 7)): $($run.html_url)"
}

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

$git = $null; $head = $null; $h = $null
if ($GitHub -or $Build -eq 'CI') {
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
    # The token git's credential manager keeps for github.com (the same sign-in git push uses).
    $token = & (Join-Path $PSScriptRoot 'Get-GitHubToken.ps1') $git
    $h = @{ Authorization = "Bearer $token"; Accept = 'application/vnd.github+json'; 'User-Agent' = 'multiball-release' }
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
}

$out = Join-Path $root "dist\v$version"
if ($Build -eq 'CI') {
    # No release without passing tests: GitHub builds the release files only after the tests passed there.
    if (Test-Path $out) { Remove-Item $out -Recurse -Force }
    New-Item -ItemType Directory -Force $out | Out-Null
    Get-CiBuild $h $head $out
} else {
    # No release without passing tests: they run before anything is built or signed.
    & $dotnet test (Join-Path $root 'tests\Multiball.Tests') -c Release -nologo
    if ($LASTEXITCODE -ne 0) { throw 'the tests failed: nothing was built or signed' }
    & (Join-Path $PSScriptRoot 'Package.ps1') @publishArgs
}
$zip = Join-Path $out "multiball-$version.zip"
$setup = Join-Path $out 'MultiballLauncherSetup.exe'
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
    $intro = Get-ReleaseIntro $repo $version
    $body = @{ tag_name = "v$version"; target_commitish = $head; name = "Multiball Launcher $version"
               body = $intro + (($Notes | ForEach-Object { "- $_" }) -join "`n"); draft = $false; prerelease = $false } | ConvertTo-Json
    # As UTF-8 bytes: Windows PowerShell would send a string in the system code page.
    $rel = Invoke-RestMethod -Method Post -Uri "https://api.github.com/repos/$repo/releases" -Headers $h -Body ([Text.Encoding]::UTF8.GetBytes($body)) -ContentType 'application/json; charset=utf-8'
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
