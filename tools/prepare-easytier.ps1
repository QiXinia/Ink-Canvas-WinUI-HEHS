#Requires -Version 7.0
<#
.SYNOPSIS
Prepare a version-pinned, user-local EasyTier CLI. Does not start a network, service, or driver.
.DESCRIPTION
With -ForTests this prepares an isolated workspace copy, also containing the
core executable required for the two-node loopback test. No installation is performed.
#>
[CmdletBinding()]
param(
    [string]$Archive,
    [switch]$ForTests
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
if (-not $IsWindows) { throw 'This helper targets Windows x64.' }
$root = Split-Path -Parent $PSScriptRoot
$pin = Get-Content -Raw -Encoding utf8 -LiteralPath (Join-Path $root 'shared/plugins/easytier-win-x64.json') | ConvertFrom-Json
if ($pin.version -notmatch '\A\d+\.\d+\.\d+\z' -or $pin.platform -ne 'windows-x86_64') { throw 'Invalid release pin.' }
$expected = "https://github.com/EasyTier/EasyTier/releases/download/v$($pin.version)/easytier-windows-x86_64-v$($pin.version).zip"
if ($pin.url -cne $expected -or $pin.sha256 -notmatch '\A[0-9a-f]{64}\z') { throw 'Unexpected EasyTier release.' }
$base = if ($ForTests) { Join-Path $root 'artifacts' } else { Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'InkCanvas/EasyTier' }
$leaf = if ($ForTests) { 'qa-easytier-' + $pin.version.Replace('.', '') } else { $pin.version }
$destination = Join-Path $base $leaf
$files = @('easytier-cli.exe', 'Packet.dll', 'wintun.dll')
if ($ForTests) { $files += 'easytier-core.exe' }
function Assert-EasyTierDigest([string]$FileName, [string]$Hash) {
    if ($Hash -notmatch '\A[0-9a-f]{64}\z' -or (Get-FileHash -LiteralPath $FileName -Algorithm SHA256).Hash -ne $Hash) {
        throw "EasyTier SHA-256 mismatch for $(Split-Path -Leaf $FileName)"
    }
}
function Assert-EasyTierPath([string]$PathToCheck) {
    if ((Test-Path -LiteralPath $PathToCheck) -and
        ((Get-Item -Force -LiteralPath $PathToCheck).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw "Refusing a redirected path: $PathToCheck"
    }
}

$download = $null
$work = $null
try {
    if (-not $Archive) {
        $download = [IO.Path]::GetTempFileName()
        Invoke-WebRequest -Uri $expected -OutFile $download -TimeoutSec 180
        $Archive = $download
    }
    $Archive = (Resolve-Path -LiteralPath $Archive).Path
    Assert-EasyTierDigest $Archive $pin.sha256
    Assert-EasyTierPath $base
    Assert-EasyTierPath $destination
    [void][IO.Directory]::CreateDirectory($base)
    $work = Join-Path $base ('.verify-' + [guid]::NewGuid().ToString('N'))
    [void][IO.Directory]::CreateDirectory($work)
    $archiveFile = [IO.Compression.ZipFile]::OpenRead($Archive)
    try {
        foreach ($file in $files) {
            $entries = @($archiveFile.Entries | Where-Object { $_.Name -ceq $file })
            if ($entries.Count -ne 1 -or $entries[0].Length -gt 64MB) { throw "Invalid release asset: $file" }
            $path = Join-Path $work $file
            [IO.Compression.ZipFileExtensions]::ExtractToFile($entries[0], $path, $false)
            Assert-EasyTierDigest $path $pin.files.$file
            $target = Join-Path $destination $file
            Assert-EasyTierPath $target
            if (Test-Path -LiteralPath $target) { Assert-EasyTierDigest $target $pin.files.$file }
        }
    }
    finally { $archiveFile.Dispose() }
    [void][IO.Directory]::CreateDirectory($destination)
    foreach ($file in $files) {
        $target = Join-Path $destination $file
        if (-not (Test-Path -LiteralPath $target)) { [IO.File]::Move((Join-Path $work $file), $target) }
        Assert-EasyTierDigest $target $pin.files.$file
    }
    Write-Output "Verified EasyTier $($pin.version) in $destination"
}
finally {
    if ($work -and (Test-Path -LiteralPath $work)) {
        foreach ($file in $files) {
            $candidate = Join-Path $work $file
            if (Test-Path -LiteralPath $candidate) { Remove-Item -LiteralPath $candidate -Force }
        }
        [IO.Directory]::Delete($work, $false)
    }
    if ($download -and (Test-Path -LiteralPath $download)) { Remove-Item -LiteralPath $download -Force }
}
