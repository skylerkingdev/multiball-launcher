<#
.SYNOPSIS
  Developer tool for the author's cabinet: writes a Multiball library.json from the "Tables 10.9" folders built for
  the VPX built-in frontend (VPX tables with .info files, and ExternalApps placeholder folders for Pinball FX,
  FX Classic and Midnight). Not part of the product: Multiball itself has no importer for other frontends.

.EXAMPLE
  .\tools\New-CabinetLibrary.ps1                    # writes %LOCALAPPDATA%\Multiball\library.json (refuses to overwrite)
  .\tools\New-CabinetLibrary.ps1 -Force             # overwrite (the previous file is kept as library.json.bak)
#>
param(
    [string]$TablesRoot = 'C:\vPinball\Tables 10.9',
    [string]$VpxExe = 'C:\dev\vpx-cabinet-plugins\vpx-test\VPinballX_BGFX64.exe',
    [string]$VpxPrefs = 'C:\dev\vpx-cabinet-plugins\vpx-test\prefs',
    [string]$Out = (Join-Path $env:LOCALAPPDATA 'Multiball'),
    [switch]$Force
)
$ErrorActionPreference = 'Stop'
$steam = 'C:/Program Files (x86)/Steam/steam.exe'
$common = 'C:\Program Files (x86)\Steam\steamapps\common'

function Read-Info($path) {
    if (-not (Test-Path -LiteralPath $path)) { return $null }
    try { return Get-Content -LiteralPath $path -Raw | ConvertFrom-Json } catch { Write-Warning "unreadable: $path"; return $null }
}

function New-Options($pairs) {
    @($pairs | ForEach-Object { [ordered]@{ id = $_[0]; name = $_[1]; values = [ordered]@{ Mode = $_[2] } } })
}

$fxModes = New-Options @(@('Classic','Classic','Classic'), @('Pro','Pro','Pro'), @('Practice','Practice','Practice'),
    @('Hotseat2','2 players','Hotseat_2'), @('Hotseat3','3 players','Hotseat_3'), @('Hotseat4','4 players','Hotseat_4'))
$classicModes = New-Options @(@('classic','Classic','-class'), @('hotseat2','2 players','-hotseat_2'),
    @('hotseat3','3 players','-hotseat_3'), @('hotseat4','4 players','-hotseat_4'))

$recipes = [ordered]@{
    'vpx' = [ordered]@{
        target = $VpxExe; arguments = "-PrefPath `"$VpxPrefs`" -Play `"{File}`""; startTimeout = 60; closeTimeout = 4
    }
    'pinball-fx' = [ordered]@{
        target = $steam; arguments = '-applaunch 2328760 -Table {Table} -GameMode {Mode}'
        watchProcess = 'PinballFX-Win64-Shipping.exe'; startTimeout = 120; closeTimeout = 4
        defaults = [ordered]@{ Mode = '' }; options = $fxModes
        protectedFiles = @("$common\Pinball FX\PinballFX\Mods\Cabinet\Settings.ini")
    }
    'pinball-fx-classic' = [ordered]@{
        target = $steam; arguments = '-applaunch 442120 {Mode} -table_{Code}'
        watchProcess = 'Pinball FX Classic.exe'; startTimeout = 120; closeTimeout = 4
        defaults = [ordered]@{ Mode = '' }; options = $classicModes
        protectedFiles = @("$common\Pinball FX Classic\graphics.cfg")
    }
    'pinball-fx-midnight' = [ordered]@{
        target = $steam; arguments = '-applaunch 2337640 -Table {Table} -GameMode {Mode}'
        watchProcess = 'PinballM-Win64-Shipping.exe'; startTimeout = 120; closeTimeout = 4
        defaults = [ordered]@{ Mode = '' }; options = $fxModes
        protectedFiles = @("$common\Pinball FX Midnight\PinballM\Mods\Cabinet\Settings.ini")
    }
}

# Table folders name the DMD still "(FullDMD)"; Popper's media folders use PlayField, BackGlass and Menu (full DMD).
$tableMedia = [ordered]@{ pattern = '{Folder}\medias\({Type}) *'; types = [ordered]@{ Dmd = 'FullDMD' } }
$popper = 'C:\vPinball\PinUPSystem\POPMedia'
$popperVpx = [ordered]@{ pattern = "$popper\Visual Pinball X\{Type}\{FileName}.*"; types = [ordered]@{ Playfield = 'PlayField'; Backglass = 'BackGlass'; Dmd = 'Menu' } }
# Stills are captured for VPX only (the user's choice for this cabinet); FX tables keep their own media.
$lists = @(
    [ordered]@{ id = 'vpx'; name = 'Visual Pinball'; recipe = 'vpx'; capture = $true; captureDelay = 12
        sources = @([ordered]@{ folder = (Join-Path $TablesRoot 'VPX'); pattern = '*.vpx'; exclude = @('medias', 'medias-off') })
        mediaRules = @($tableMedia, $popperVpx) }
    [ordered]@{ id = 'pinball-fx'; name = 'Pinball FX'; recipe = 'pinball-fx'; capture = $false; mediaRules = @($tableMedia) }
    [ordered]@{ id = 'pinball-fx-classic'; name = 'Pinball FX Classic'; recipe = 'pinball-fx-classic'; capture = $false; mediaRules = @($tableMedia) }
    [ordered]@{ id = 'pinball-fx-midnight'; name = 'Pinball FX Midnight'; recipe = 'pinball-fx-midnight'; capture = $false; mediaRules = @($tableMedia) }
)

$games = New-Object System.Collections.ArrayList
# VPX: the folder source finds the files; pre-create the entries to carry title, manufacturer, year and era tags.
foreach ($vpx in Get-ChildItem -LiteralPath (Join-Path $TablesRoot 'VPX') -Recurse -Filter *.vpx) {
    $info = Read-Info ([IO.Path]::ChangeExtension($vpx.FullName, '.info'))
    $g = [ordered]@{ id = "vpx:$($vpx.FullName)"; list = 'vpx'; name = $vpx.BaseName; file = $vpx.FullName; tags = @() }
    if ($info) {
        if ($info.Info.Title) { $g.name = $info.Info.Title }
        if ($info.Info.Manufacturer) { $g.manufacturer = $info.Info.Manufacturer }
        if ($info.Info.Year) { $g.year = [int]$info.Info.Year }
        if ($info.User.Tags) { $g.tags = @($info.User.Tags | Where-Object { $_ -ne 'VPX' }) }
    }
    [void]$games.Add($g)
}
# Pinball FX family: one game per placeholder folder, launched by its table value.
$fxFolders = @{ 'Pinball FX' = 'pinball-fx'; 'Pinball FX Classic' = 'pinball-fx-classic'; 'Pinball FX Midnight' = 'pinball-fx-midnight' }
foreach ($folder in $fxFolders.Keys) {
    foreach ($infoFile in Get-ChildItem -LiteralPath (Join-Path $TablesRoot $folder) -Recurse -Filter *.info) {
        $info = Read-Info $infoFile.FullName
        if (-not $info -or -not $info.ExternalApp) { continue }
        $values = [ordered]@{ Folder = $infoFile.DirectoryName }
        if ($info.ExternalApp.Table) { $values.Table = [string]$info.ExternalApp.Table }
        if ($info.ExternalApp.Name) { $values.Code = [string]$info.ExternalApp.Name }
        $key = if ($values.Table) { $values.Table } else { $values.Code }
        $g = [ordered]@{ id = "$($fxFolders[$folder]):$key"; list = $fxFolders[$folder]; name = $info.Info.Title; values = $values; tags = @() }
        if ($info.Info.Manufacturer) { $g.manufacturer = $info.Info.Manufacturer }
        if ($info.Info.Year) { $g.year = [int]$info.Info.Year }
        [void]$games.Add($g)
    }
}

$playlists = @(
    [ordered]@{ id = 'vpx-dmd'; name = 'DMD era'; list = 'vpx'; tag = 'DMD' }
    [ordered]@{ id = 'vpx-ss'; name = 'Solid state'; list = 'vpx'; tag = 'SS' }
    [ordered]@{ id = 'vpx-em'; name = 'Electro-mechanical'; list = 'vpx'; tag = 'EM' }
)

$library = [ordered]@{ schemaVersion = 1; recipes = $recipes; lists = $lists; games = $games; playlists = $playlists }
$path = Join-Path $Out 'library.json'
if ((Test-Path $path) -and -not $Force) { throw "$path exists; use -Force to replace it (a .bak copy is kept)" }
New-Item -ItemType Directory -Force $Out | Out-Null
if (Test-Path $path) { Copy-Item $path "$path.bak" -Force }
[IO.File]::WriteAllText($path, ($library | ConvertTo-Json -Depth 10), (New-Object Text.UTF8Encoding $false))
$byList = $games | Group-Object { $_.list } | ForEach-Object { "$($_.Name) $($_.Count)" }
Write-Host "wrote $path ($($games.Count) games: $($byList -join ', '))"
