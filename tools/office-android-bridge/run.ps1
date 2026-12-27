#requires -Version 7.0
[CmdletBinding()]
param(
    [ValidateSet('smoke', 'full')][string]$Suite = 'smoke',
    [switch]$UseProjectCache,
    [switch]$Offline
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$cache = Join-Path $root '.android-cache'
$suite = $Suite.ToLowerInvariant()
$previous = @{}
foreach ($key in 'JAVA_HOME', 'ANDROID_HOME', 'GRADLE_USER_HOME', 'ANDROID_USER_HOME') {
    $previous[$key] = [Environment]::GetEnvironmentVariable($key, 'Process')
}
Push-Location -LiteralPath $root
try {
    $python = (Get-Command 'python.exe' -CommandType Application | Select-Object -First 1).Source
    $node = (Get-Command 'node.exe' -CommandType Application | Select-Object -First 1).Source
    $gradle = Join-Path $root 'android/gradlew.bat'
    $options = @('-p', 'android', '--no-daemon', '--max-workers=3', '--console=plain',
        '--init-script', (Join-Path $PSScriptRoot 'bridge.init.gradle'),
        "-PinkBridgeSuite=$suite", "-PinkBridgeNode=$node")
    if ($UseProjectCache) {
        $jdk = Get-ChildItem -LiteralPath $cache -Directory -Filter 'jdk-17*' |
            Where-Object { Test-Path -LiteralPath (Join-Path $_.FullName 'bin/java.exe') } |
            Select-Object -First 1
        if (-not $jdk) { throw 'No local JDK 17 in .android-cache.' }
        $env:JAVA_HOME = $jdk.FullName
        $env:ANDROID_HOME = (Resolve-Path -LiteralPath (Join-Path $cache 'sdk')).Path
        $env:GRADLE_USER_HOME = Join-Path $cache 'gradle-home'
        $env:ANDROID_USER_HOME = Join-Path $cache 'android-home'
        $gradle = (Resolve-Path -LiteralPath (Join-Path $cache 'gradle-8.11.1/bin/gradle.bat')).Path
        $sdk = (Resolve-Path -LiteralPath (Join-Path $cache 'robolectric')).Path
        $options += "-ProbolectricSdkDir=$sdk"
    }
    if ($Offline) { $options += '--offline' }
    $adapter = & $node tools/office-android-bridge/source.mjs
    if ($LASTEXITCODE -ne 0 -or $adapter -notmatch '^[a-f0-9]{64}$') { throw 'Missing Android source digest' }
    & $python -B tools/office-android-bridge/cases.py prepare $suite
    if ($LASTEXITCODE -ne 0) { throw 'Synthetic Office corpus validation failed' }
    $archive = Get-FileHash -Algorithm SHA256 -LiteralPath "artifacts/current-android-office-bridge/$suite/inputs.zip"
    $options += "-PinkBridgeAdapter=$adapter", "-PinkBridgeSamples=$($archive.Hash.ToLowerInvariant())"
    & $gradle @options ':app:testDebugUnitTest' '--tests' 'hehs.inkcanvas.qiqi.OfficeEdge*Test'
    if ($LASTEXITCODE -ne 0) { throw "Office Kotlin bridge verification failed ($LASTEXITCODE)" }
    $current = & $node tools/office-android-bridge/source.mjs
    if ($LASTEXITCODE -ne 0 -or $current -cne $adapter) { throw 'Android Office sources changed during testing' }
    & $python -B tools/office-android-bridge/cases.py verify $suite
    if ($LASTEXITCODE -ne 0) { throw 'Independent Office PDF verification failed' }
} finally {
    foreach ($key in $previous.Keys) {
        [Environment]::SetEnvironmentVariable($key, $previous[$key], 'Process')
    }
    Pop-Location
}
