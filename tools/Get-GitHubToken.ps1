<#
.SYNOPSIS
  The token git's credential manager keeps for github.com: the same sign-in "git push" uses. For Release.ps1 and
  Release-Profiles.ps1; it is returned, never printed.

.DESCRIPTION
  On a console that uses UTF-8 (code page 65001), Windows PowerShell starts a program it sends input to with a byte
  order mark as the first thing on that input. "git credential fill" then sees no "protocol" line ("refusing to work
  with credential missing protocol field"), and a release stopped with "no GitHub sign-in found" after building and
  signing everything. So for this one call the console's input encoding is UTF-8 without the mark, and the question
  goes to git as plain bytes.
#>
param([Parameter(Mandatory)][string]$Git)
$ErrorActionPreference = 'Stop'
$before = $null
try {
    if ([Console]::InputEncoding.GetPreamble().Length -gt 0) {
        $before = [Console]::InputEncoding
        [Console]::InputEncoding = New-Object Text.UTF8Encoding $false
    }
} catch { $before = $null }   # no console at all: nothing adds a mark then
try {
    $start = New-Object Diagnostics.ProcessStartInfo($Git, 'credential fill')
    $start.UseShellExecute = $false
    $start.RedirectStandardInput = $true
    $start.RedirectStandardOutput = $true
    $start.CreateNoWindow = $true
    $run = [Diagnostics.Process]::Start($start)
    $ask = [Text.Encoding]::ASCII.GetBytes("protocol=https`nhost=github.com`n`n")
    $pipe = $run.StandardInput.BaseStream
    $pipe.Write($ask, 0, $ask.Length)
    $pipe.Flush()
    $pipe.Close()
    $answer = $run.StandardOutput.ReadToEnd()
    $run.WaitForExit()
} finally {
    if ($before) { try { [Console]::InputEncoding = $before } catch { } }
}
$token = ($answer -split "`r?`n" | Where-Object { $_ -like 'password=*' } | Select-Object -First 1) -replace '^password=', ''
if (-not $token) { throw 'no GitHub sign-in found for git (sign in once with "git push" or GitHub Desktop)' }
$token
