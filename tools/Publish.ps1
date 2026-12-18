<#
.SYNOPSIS
  Builds a self-contained Multiball (app + supervisor, win-x64) into publish\multiball, and the setup
  publish\MultiballLauncherSetup.exe. No .NET install is needed to run either.

.DESCRIPTION
  publish\multiball is what installs and updates use (the release zip, also offered as the portable zip).
  MultiballLauncherSetup.exe (installer\multiball.iss, Inno Setup 7) is what people download: it asks cabinet or
  desktop, then runs "multiball.exe install" from the build it carries.
  Install the folder build by hand with:  publish\multiball\multiball.exe install [--mode cabinet|desktop] [--no-autostart]

  Code signing (Authenticode, SHA-256 with an RFC 3161 timestamp) is off unless one of these is given:
    -SignCertificate THUMBPRINT  (or $env:MULTIBALL_SIGN_CERT): a code-signing certificate with its private key in the
                                 user's or the machine's certificate store, used through signtool.exe from the Windows SDK.
    -SignCommand "CMD"           (or $env:MULTIBALL_SIGN_COMMAND): any signing command, with {file} where the file to
                                 sign goes (quote it: "{file}"), for a cloud or hardware-token signer. It must sign
                                 with SHA-256 and timestamp itself.
    -TimestampUrl URL            (or $env:MULTIBALL_SIGN_TIMESTAMP): the RFC 3161 server for -SignCertificate.
  multiball.exe and multiball-watch.exe are signed before the setup is built (and so before Release.ps1 zips them),
  then the setup itself. Each signature is checked afterwards; any failure stops the publish.
#>
param(
    [string]$Configuration = 'Release',
    [string]$SignCertificate = $env:MULTIBALL_SIGN_CERT,
    [string]$SignCommand = $env:MULTIBALL_SIGN_COMMAND,
    [string]$TimestampUrl = $(if ($env:MULTIBALL_SIGN_TIMESTAMP) { $env:MULTIBALL_SIGN_TIMESTAMP } else { 'http://timestamp.digicert.com' })
)
$ErrorActionPreference = 'Stop'

# The signing command, with {file} for the file, or $null when signing is off.
$signWith = $null
if ($SignCommand) {
    if ($SignCommand -notmatch '\{file\}') { throw 'the signing command needs {file} where the file to sign goes' }
    $signWith = $SignCommand
} elseif ($SignCertificate) {
    $signtool = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\signtool.exe" -ErrorAction SilentlyContinue |
        Sort-Object FullName | Select-Object -Last 1
    if (-not $signtool) { throw 'signtool.exe not found: install the Windows SDK (signing tools for desktop apps)' }
    $thumb = $SignCertificate -replace '[^0-9A-Fa-f]', ''
    $signWith = "`"$($signtool.FullName)`" sign /fd sha256 /tr `"$TimestampUrl`" /td sha256 /sha1 $thumb `"{file}`""
}
function Invoke-Sign([string]$file) {
    if (-not $signWith) { return }
    $cmd = $signWith.Replace('{file}', $file)
    # cmd.exe gets the command line exactly as written here. Called with "&", Windows PowerShell puts quotes of its
    # own around an argument with a space outside quotes (signtool's path under Program Files), and cmd.exe then
    # finds no program: '""C:\Program' is not recognized.
    $run = Start-Process -FilePath $env:ComSpec -ArgumentList "/d /s /c `"$cmd`"" -NoNewWindow -Wait -PassThru
    if ($run.ExitCode -ne 0) { throw "signing $file failed (exit code $($run.ExitCode))" }
    $sig = Get-AuthenticodeSignature $file
    if ($sig.Status -ne 'Valid') { throw "signing $file failed: the signature is $($sig.Status) ($($sig.StatusMessage))" }
    if (-not $sig.TimeStamperCertificate) { throw "signing $file failed: the signature has no timestamp" }
    Write-Host "signed $(Split-Path $file -Leaf) ($($sig.SignerCertificate.Subject))"
}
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
foreach ($d in $out, (Join-Path $root 'publish\single')) { if (Test-Path $d) { Remove-Item $d -Recurse -Force } }
foreach ($f in 'MultiballLauncher.exe', 'MultiballLauncherSetup.exe') { $p = Join-Path $root "publish\$f"; if (Test-Path $p) { Remove-Item $p -Force } }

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
# Multiball Launcher's own, THIRD-PARTY-NOTICES.txt is NOTICE.md followed by the notice files that the packages of
# this very build carry for the software inside them (.NET, ASP.NET Core, Skia and what Skia uses), unchanged.
# Which packages those are is read from what the publish just restored (obj\project.assets.json), not listed here:
# a package update brings its own notice file along.
$utf8 = New-Object Text.UTF8Encoding $false
function Get-WindowsText([string]$file) { [IO.File]::ReadAllText($file) -replace "`r?`n", "`r`n" }
[IO.File]::WriteAllText((Join-Path $out 'LICENSE.txt'), (Get-WindowsText (Join-Path $root 'LICENSE')), $utf8)
$carried = [ordered]@{}   # a notice file's hash -> its bytes and the packages that carry it (many carry the same one)
foreach ($project in 'src\Multiball.App', 'src\Multiball.Watch') {
    $assets = Get-Content (Join-Path $root "$project\obj\project.assets.json") -Raw | ConvertFrom-Json
    $packages = @($assets.libraries.PSObject.Properties | Where-Object { $_.Value.type -eq 'package' } | ForEach-Object { $_.Name })
    # The runtime itself (self-contained): "Microsoft.NETCore.App.Runtime.win-x64", version "[10.0.15, 10.0.15]".
    foreach ($framework in $assets.project.frameworks.PSObject.Properties) {
        foreach ($d in @($framework.Value.downloadDependencies)) {
            if ($d) { $packages += "$($d.name)/$(($d.version -replace '[\[\]\s]', '') -replace ',.*$', '')" }
        }
    }
    foreach ($package in $packages | Sort-Object -Unique) {
        $dir = $assets.packageFolders.PSObject.Properties.Name | ForEach-Object { Join-Path $_ $package.ToLowerInvariant() } |
            Where-Object { Test-Path $_ } | Select-Object -First 1
        if (-not $dir) { throw "package $package is not in the package folders: its notices cannot be added" }
        foreach ($file in Get-ChildItem $dir -File -Filter 'THIRD-PARTY-NOTICES*') {
            $hash = (Get-FileHash $file.FullName -Algorithm SHA256).Hash
            if (-not $carried.Contains($hash)) { $carried[$hash] = @{ Bytes = [IO.File]::ReadAllBytes($file.FullName); Packages = @() } }
            $name = $package.Replace('/', ' ')
            if ($carried[$hash].Packages -notcontains $name) { $carried[$hash].Packages += $name }
        }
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
Write-Host ("licences: LICENSE.txt, THIRD-PARTY-NOTICES.txt ({0} notice files of {1} packages)" -f $carried.Count, $named.Count)

$size = (Get-ChildItem $out -Recurse -File | Measure-Object Length -Sum).Sum / 1MB
Write-Host ("published to {0} ({1:0} MB)" -f $out, $size)
foreach ($exe in 'multiball.exe', 'multiball-watch.exe') { Invoke-Sign (Join-Path $out $exe) }

$isccArgs = @('/Q', "/DAppVersion=$version", "/DSourceDir=$out", "/DOutputDir=$(Join-Path $root 'publish')")
if ($signWith) {
    # Inno Setup signs the setup itself through a named sign tool: $f is the file (quoted by Inno), $q a quote.
    $isccArgs += "/Smbsign=$($signWith.Replace('"{file}"', '$f').Replace('{file}', '$f').Replace('"', '$q'))"
    $isccArgs += '/DSignTool=mbsign'
}
& $iscc @isccArgs (Join-Path $root 'installer\multiball.iss')
if ($LASTEXITCODE -ne 0) { throw 'building the setup failed' }
$setup = Join-Path $root 'publish\MultiballLauncherSetup.exe'
if ($signWith) {
    $sig = Get-AuthenticodeSignature $setup
    if ($sig.Status -ne 'Valid' -or -not $sig.TimeStamperCertificate) { throw "the setup is not signed and timestamped: $($sig.Status) ($($sig.StatusMessage))" }
    Write-Host "signed $(Split-Path $setup -Leaf) ($($sig.SignerCertificate.Subject))"
}
Write-Host ("setup {0} ({1:0} MB)" -f $setup, ((Get-Item $setup).Length / 1MB))
