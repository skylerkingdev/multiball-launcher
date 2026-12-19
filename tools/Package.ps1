<#
.SYNOPSIS
  Builds the files of a release into dist\v<version>\: the setup, the zip, and a list of both with their hashes.

.DESCRIPTION
  Runs tools\Publish.ps1, then puts in dist\v<version>\ (the version is the one in Directory.Build.props):
    MultiballLauncherSetup.exe   what people download
    multiball-<version>.zip      the published build: the portable zip, and what installed copies update from
    multiball-build.json         the version, the commit the build is stamped with, and each file's size and SHA-256
  Nothing is signed with the release key here and no key is needed: GitHub builds every commit on main this way
  (.github\workflows\build.yml, job "package"), and tools\Release.ps1 signs and publishes such a build.

  -SignCertificate / -SignCommand / -TimestampUrl  Authenticode-sign the programs and the setup (see Publish.ps1).
#>
param([string]$SignCertificate, [string]$SignCommand, [string]$TimestampUrl)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
# Directory.Build.props has more than one PropertyGroup: only one holds the version (the others give $null here).
$version = ([xml](Get-Content (Join-Path $root 'Directory.Build.props'))).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
if ($version -notmatch '^\d+\.\d+\.\d+$') { throw "version '$version' in Directory.Build.props is not x.y.z" }

$publishArgs = @{}
foreach ($k in 'SignCertificate', 'SignCommand', 'TimestampUrl') { if ($PSBoundParameters[$k]) { $publishArgs[$k] = $PSBoundParameters[$k] } }
& (Join-Path $PSScriptRoot 'Publish.ps1') @publishArgs

$out = Join-Path $root "dist\v$version"
if (Test-Path $out) { Remove-Item $out -Recurse -Force }
New-Item -ItemType Directory -Force $out | Out-Null
$payload = Join-Path $root 'publish\multiball'
$zip = Join-Path $out "multiball-$version.zip"
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($payload, $zip, [IO.Compression.CompressionLevel]::Optimal, $false)
$setup = Join-Path $out 'MultiballLauncherSetup.exe'
Copy-Item (Join-Path $root 'publish\MultiballLauncherSetup.exe') $setup

# The commit is read from the build itself ("0.9.52+<commit>" is stamped into every assembly), so the list says what
# was built, not what the folder happened to be at.
$stamp = [Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $payload 'multiball.dll')).ProductVersion
if ($stamp -notmatch "^$([regex]::Escape($version))\+([0-9a-f]{40})$") { throw "multiball.dll is stamped '$stamp', not '$version+<commit>': build from a git checkout" }
$list = [ordered]@{
    version = $version
    commit  = $Matches[1]
    files   = @(foreach ($file in $setup, $zip) {
        [ordered]@{ name = Split-Path $file -Leaf; size = (Get-Item $file).Length; sha256 = (Get-FileHash $file -Algorithm SHA256).Hash.ToLowerInvariant() }
    })
}
[IO.File]::WriteAllText((Join-Path $out 'multiball-build.json'), ($list | ConvertTo-Json -Depth 4), (New-Object Text.UTF8Encoding $false))
Write-Host ("release files in {0}: setup {1:0} MB, zip {2:0} MB, commit {3}" -f $out, ((Get-Item $setup).Length / 1MB), ((Get-Item $zip).Length / 1MB), $list.commit)
