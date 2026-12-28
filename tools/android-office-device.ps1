#requires -Version 7.0
[CmdletBinding(DefaultParameterSetName = 'Build')]
param(
    [ValidateSet('smoke', 'full')]
    [string]$Suite = 'smoke',
    [switch]$UseProjectCache,
    [switch]$Offline,
    [Parameter(Mandatory, ParameterSetName = 'Run')][switch]$RunDevice,
    [Parameter(Mandatory, ParameterSetName = 'Run')]
    [ValidatePattern('^[a-zA-Z0-9][a-zA-Z0-9_.:-]{0,95}$')][string]$Serial,
    [Parameter(ParameterSetName = 'Run')][ValidateRange(0, 145)][int]$First = 0,
    [Parameter(ParameterSetName = 'Run')][ValidateRange(0, 146)][int]$Count = 0,
    [Parameter(ParameterSetName = 'Run')][ValidateRange(1, 16)][int]$BatchSize = 8,
    [Parameter(ParameterSetName = 'Run')][ValidateRange(60, 3600)][int]$TimeoutSeconds = 900
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$root = Split-Path -Parent $PSScriptRoot
$cache = Join-Path $root '.android-cache'
$suite = $Suite.ToLowerInvariant()
$target = 'hehs.inkcanvas.qiqi.officeprobe'
$hostApk = Join-Path $root 'android/app/build/outputs/apk/officeProbe/app-officeProbe.apk'
$tests = Join-Path $root 'android/app/build/outputs/apk/androidTest/officeProbe/app-officeProbe-androidTest.apk'

function Assert-OfficeDeviceStep([string]$Operation) {
    if ($LASTEXITCODE -ne 0) { throw "$Operation failed ($LASTEXITCODE)" }
}

function Test-OfficeDeviceApk([string]$File, [string]$Package) {
    & (Join-Path $buildTools 'apksigner.bat') verify --verbose $File
    Assert-OfficeDeviceStep 'APK signature'
    $info = & (Join-Path $buildTools 'aapt.exe') dump badging $File
    Assert-OfficeDeviceStep 'APK metadata'
    if (-not ($info[0].StartsWith("package: name='$Package' "))) {
        throw 'Expected the isolated Office test package'
    }
    if ($info -match '^(uses-permission|launchable-activity):') {
        throw 'The Office test packages must have no requested permissions or launcher activities'
    }
    $manifest = (& (Join-Path $buildTools 'aapt.exe') dump xmltree $File AndroidManifest.xml) -join [Environment]::NewLine
    Assert-OfficeDeviceStep 'APK manifest'
    if ($Package -eq $target) {
        if (-not $manifest.Contains('hehs.inkcanvas.qiqi.OfficeProbeActivity') -or $manifest.Contains('MainActivity')) {
            throw 'Unexpected host activity'
        }
    } else {
        if (-not $manifest.Contains('hehs.inkcanvas.qiqi.OfficeDeviceRunner') -or
            $manifest -notmatch 'targetPackage[^\r\n]*="hehs\.inkcanvas\.qiqi\.officeprobe"') {
            throw 'Unexpected instrumentation target'
        }
    }
}

$previous = @{}
foreach ($key in 'JAVA_HOME', 'ANDROID_HOME', 'GRADLE_USER_HOME', 'ANDROID_USER_HOME') {
    $previous[$key] = [Environment]::GetEnvironmentVariable($key, 'Process')
}
Push-Location -LiteralPath $root
try {
    $gradle = Join-Path $root 'android/gradlew.bat'
    $python = (Get-Command 'python.exe' -CommandType Application | Select-Object -First 1).Source
    $options = @('-p', 'android', '--no-daemon', '--max-workers=3', '--console=plain',
        "-PofficeDeviceSuite=$suite", "-PofficePython=$python")
    if ($Offline) { $options += '--offline' }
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
    }
    $sdk = if ($env:ANDROID_HOME) { $env:ANDROID_HOME } else { $env:ANDROID_SDK_ROOT }
    if (-not $sdk) { throw 'Set ANDROID_HOME or use -UseProjectCache.' }
    $buildTools = Join-Path $sdk 'build-tools/35.0.0'
    $options += ':app:assembleOfficeProbe', ':app:assembleOfficeProbeAndroidTest', ':app:lintOfficeProbe',
        ':app:testDebugUnitTest', '--tests', '*OfficeDeviceMetricsTest'
    & $gradle @options
    $buildExit = $LASTEXITCODE
    if (Test-Path -LiteralPath $hostApk) { & (Join-Path $PSScriptRoot 'prune-builds.ps1') }
    if ($buildExit -ne 0) { throw "Office device build failed ($buildExit)" }
    Test-OfficeDeviceApk $hostApk $target
    Test-OfficeDeviceApk $tests "$target.test"
    & $python -B tools/check-mobile-packages.py --office-only $hostApk
    Assert-OfficeDeviceStep 'Office renderer assets'
    & $python -B tools/android-office-cases.py $suite --audit
    Assert-OfficeDeviceStep 'Test fixture isolation'
    & node tools/android-office-wasm.mjs
    Assert-OfficeDeviceStep 'WASM conversion and XML text markers'
    & $python -B tools/android-office-report.py --self-test
    Assert-OfficeDeviceStep 'Instrumentation report parser'
    if ($RunDevice) {
        $adb = (Resolve-Path -LiteralPath (Join-Path $sdk 'platform-tools/adb.exe')).Path
        $total = if ($suite -eq 'smoke') { 8 } else { 146 }
        if ($First -ge $total -or $First + $Count -gt $total) { throw 'Case range exceeds this test suite' }
        $state = & $adb -s $Serial get-state
        Assert-OfficeDeviceStep 'Device connection'
        if ($state -ne 'device') { throw 'Selected Android device is not ready.' }
        foreach ($apk in $hostApk, $tests) {
            & $adb -s $Serial install -r -t $apk
            Assert-OfficeDeviceStep 'Isolated test install'
        }
        & $python -B tools/android-office-report.py --suite $suite --adb $adb --serial $Serial --first $First --count $Count --batch $BatchSize --timeout $TimeoutSeconds
        Assert-OfficeDeviceStep 'Android WebView verification'
    } else {
        Write-Output "Built isolated host $hostApk"
        Write-Output "Built instrumentation $tests"
        Write-Output 'Build checks complete. No device was contacted.'
    }
} finally {
    foreach ($key in $previous.Keys) { [Environment]::SetEnvironmentVariable($key, $previous[$key], 'Process') }
    Pop-Location
}
